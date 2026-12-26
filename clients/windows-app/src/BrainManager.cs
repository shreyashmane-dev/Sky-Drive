using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FreefallWin
{
    public class FreefallSettings
    {
        public string Provider = "gemini:gemini-3-flash-preview";
        // Base URL for the provider above when it is a server the user runs
        // or names themselves (Ollama, LM Studio, any OpenAI-compatible
        // endpoint): passed to the brain as FREEFALL_<VENDOR>_BASE_URL and
        // saved under [base_urls] in config.toml. Empty = the provider's
        // own default endpoint (all cloud and subscription plugs).
        public string BaseUrl = "";
        public string Decider = "local";
        public string Stt = "off";
        public int MaxEdge = 1280;
        public double Fps = 4.0;
        public int JpegQuality = 70;
        public string RiskCheck = "mutating";
        public bool Confirmations = true;
        public int MaxSeconds = 120;
        public bool SpeakReplies = true;
        // Voice/companion customization (persisted in ~/.freefall/win-prefs.json).
        public const int MinSilenceMs = 400;
        public const int MaxSilenceMs = 4000;
        public const int DefaultSilenceMs = 1200; // wait out mid-sentence pauses
        public int SilenceMs = DefaultSilenceMs; // quiet ms before the whole utterance is sent
        public int SttTimeoutMs = 9000;    // per cloud STT request timeout
        public double DropScale = 1.0;     // companion drop size (0.7 - 1.6)
        public bool DropBreathing = true;  // gentle breathing at rest
        // Planner intelligence: fast | balanced | smart | max. Maps to the
        // brain's reasoning effort, thinking budget and turn/token limits.
        public string Intelligence = "smart";
        // Appearance: "dark" (default) or "light" (white), plus accent preset
        // (orange/sky/green/purple/pink). Both live in win-prefs.json.
        public string Theme = "dark";
        public string Accent = "orange";
    }

    public class BrainManager : IDisposable
    {
        public readonly string RepoRoot;
        public readonly string PythonExe;
        public readonly string RustClientExe;
        public readonly string ConfigPath;

        private Process _brainProc;
        private readonly object _lock = new object();
        private string _settingsSig = "";
        public int ActivePort { get; private set; }
        public string ActiveBrainUrl { get; private set; }
        public string OwnerToken { get; private set; }
        public event Action<string> LogLine;

        public BrainManager(string repoRoot)
        {
            RepoRoot = repoRoot;
            string venvPy = Path.Combine(repoRoot, ".venv", "Scripts", "python.exe");
            PythonExe = File.Exists(venvPy) ? venvPy : "python";
            RustClientExe = Path.Combine(repoRoot, "clients", "target", "release", "freefall-windows.exe");
            ConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "freefall", "config.toml");
            ActivePort = 18780;
        }

        private static bool IsRepoRoot(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            return File.Exists(Path.Combine(dir, "pyproject.toml")) && Directory.Exists(Path.Combine(dir, "src", "freefall"));
        }

        private static string RepoPointerPath
        {
            get { return Path.Combine(HistoryStore.DataDir, "win-repo-root.txt"); }
        }

        public static string FindRepoRoot()
        {
            // 1. Walk up from exe directory
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6; i++)
            {
                if (IsRepoRoot(dir))
                {
                    try
                    {
                        Directory.CreateDirectory(HistoryStore.DataDir);
                        File.WriteAllText(RepoPointerPath, dir, new UTF8Encoding(false));
                    }
                    catch { }
                    return dir;
                }
                DirectoryInfo parent = Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            // 2. Saved repo root pointer (allows Freefall.exe to be copied anywhere, e.g. Downloads or Desktop)
            try
            {
                if (File.Exists(RepoPointerPath))
                {
                    string saved = File.ReadAllText(RepoPointerPath, Encoding.UTF8).Trim();
                    if (IsRepoRoot(saved)) return saved;
                }
            }
            catch { }
            // 3. Current working directory
            string cwd = Directory.GetCurrentDirectory();
            if (IsRepoRoot(cwd)) return cwd;
            // 4. Fallback well-known checkout path
            if (IsRepoRoot(@"D:\Projects\freefall"))
            {
                try
                {
                    Directory.CreateDirectory(HistoryStore.DataDir);
                    File.WriteAllText(RepoPointerPath, @"D:\Projects\freefall", new UTF8Encoding(false));
                }
                catch { }
                return @"D:\Projects\freefall";
            }
            return cwd;
        }

        private static string PrefsPath
        {
            get { return Path.Combine(HistoryStore.DataDir, "win-prefs.json"); }
        }

        private static bool LoadSpeakReplies()
        {
            return PrefBool("speak_replies", true);
        }

        private static void SaveSpeakReplies(bool on)
        {
            SavePrefs(new Dictionary<string, object> { { "speak_replies", on } });
        }

        private static Dictionary<string, object> LoadPrefs()
        {
            try
            {
                if (File.Exists(PrefsPath))
                {
                    string raw = File.ReadAllText(PrefsPath, Encoding.UTF8);
                    var d = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
                    if (d != null) return d;
                }
            }
            catch { }
            return new Dictionary<string, object>();
        }

        /// <summary>Merges `patch` into win-prefs.json so saving one pref keeps the rest.</summary>
        private static void SavePrefs(Dictionary<string, object> patch)
        {
            try
            {
                var all = LoadPrefs();
                foreach (KeyValuePair<string, object> kv in patch) all[kv.Key] = kv.Value;
                Directory.CreateDirectory(HistoryStore.DataDir);
                string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(all);
                File.WriteAllText(PrefsPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static bool PrefBool(string key, bool fallback)
        {
            try
            {
                var p = LoadPrefs();
                if (p.ContainsKey(key)) return Convert.ToBoolean(p[key]);
            }
            catch { }
            return fallback;
        }

        private static double PrefNum(string key, double fallback)
        {
            try
            {
                var p = LoadPrefs();
                if (p.ContainsKey(key)) return Convert.ToDouble(p[key], CultureInfo.InvariantCulture);
            }
            catch { }
            return fallback;
        }

        private static string PrefStr(string key, string fallback)
        {
            try
            {
                var p = LoadPrefs();
                if (p.ContainsKey(key))
                {
                    string v = Convert.ToString(p[key]);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
            }
            catch { }
            return fallback;
        }

        public FreefallSettings LoadSettings()
        {
            var s = new FreefallSettings();
            s.SpeakReplies = LoadSpeakReplies();
            // Version 1 stored 400 ms, which sent at the first short breath
            // mid-sentence. Migrate that old default once to the longer pause
            // while keeping any value the user chose above it.
            double savedSilence = PrefNum("silence_ms", double.NaN);
            int prefsVersion = (int)PrefNum("prefs_version", 1);
            if (double.IsNaN(savedSilence) || (prefsVersion < 2 && savedSilence <= FreefallSettings.MinSilenceMs))
                s.SilenceMs = FreefallSettings.DefaultSilenceMs;
            else
                s.SilenceMs = (int)Math.Max(FreefallSettings.MinSilenceMs,
                    Math.Min(FreefallSettings.MaxSilenceMs, savedSilence));
            s.SttTimeoutMs = (int)Math.Max(3000, Math.Min(30000, PrefNum("stt_timeout_ms", 9000)));
            s.DropScale = Math.Max(0.7, Math.Min(1.6, PrefNum("drop_scale", 1.0)));
            s.DropBreathing = PrefBool("drop_breathing", true);
            s.Theme = PrefStr("theme", "dark") == "light" ? "light" : "dark";
            string accent = (PrefStr("accent", "orange") ?? "").Trim().ToLowerInvariant();
            bool knownAccent = false;
            foreach (string a in UiTheme.AccentKeys) { if (a == accent) { knownAccent = true; break; } }
            s.Accent = knownAccent ? accent : "orange";
            s.BaseUrl = PrefStr("provider_base_url", "") ?? "";
            s.Intelligence = NormalizeIntelligence(PrefStr("intelligence", ""));
            if (!File.Exists(ConfigPath)) return s;
            try
            {
                string[] lines = File.ReadAllLines(ConfigPath, Encoding.UTF8);
                string section = "";
                string configuredThinking = "";
                string configuredEffort = "";
                var baseUrls = new Dictionary<string, string>();
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    int hash = val.IndexOf(" #");
                    if (hash >= 0 && !val.StartsWith("\"")) val = val.Substring(0, hash).Trim();
                    val = val.Trim('"');
                    if (section == "base_urls")
                    {
                        baseUrls[key.ToLowerInvariant()] = val;
                        continue;
                    }
                    if (section.Length > 0) continue;
                    switch (key)
                    {
                        case "provider": if (val.Length > 0) s.Provider = val; break;
                        case "decider": if (val.Length > 0) s.Decider = val; break;
                        case "stt": if (val.Length > 0) s.Stt = val; break;
                        case "risk_check": if (val == "mutating" || val == "off") s.RiskCheck = val; break;
                        case "max_edge": int me; if (int.TryParse(val, out me)) s.MaxEdge = me; break;
                        case "jpeg_quality": int jq; if (int.TryParse(val, out jq)) s.JpegQuality = jq; break;
                        case "max_seconds": double ms; if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out ms)) s.MaxSeconds = (int)ms; break;
                        case "fps": double fp; if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out fp)) s.Fps = fp; break;
                        case "confirmations": bool cf; if (bool.TryParse(val, out cf)) s.Confirmations = cf; break;
                        case "gemini_thinking": configuredThinking = val.ToLowerInvariant(); break;
                        case "reasoning_effort": configuredEffort = val.ToLowerInvariant(); break;
                    }
                }
                // Config-only setups (hand-edited or saved before the
                // intelligence control existed): infer the level from effort.
                if (string.IsNullOrEmpty(PrefStr("intelligence", "")))
                    s.Intelligence = InferIntelligence(configuredThinking, configuredEffort);
                // The saved URL for this provider's vendor, if the file has one.
                string vendor = (s.Provider ?? "").Split(':')[0].Trim().ToLowerInvariant();
                string savedUrl;
                if (baseUrls.TryGetValue(vendor, out savedUrl) && !string.IsNullOrEmpty(savedUrl)) s.BaseUrl = savedUrl;
            }
            catch { }
            return s;
        }

        public void SaveSettings(FreefallSettings s)
        {
            string dir = Path.GetDirectoryName(ConfigPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var sb = new StringBuilder();
            sb.AppendLine("# Freefall Windows App configuration");
            sb.AppendLine("# API keys are never stored in this file (saved in Windows User env vars).");
            sb.AppendLine();
            sb.AppendLine("provider = \"" + EscapeToml(s.Provider) + "\"");
            sb.AppendLine("decider = \"" + EscapeToml(s.Decider) + "\"");
            sb.AppendLine("stt = \"" + EscapeToml(s.Stt) + "\"");
            sb.AppendLine("max_edge = " + s.MaxEdge.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("fps = " + s.Fps.ToString("0.0", CultureInfo.InvariantCulture));
            sb.AppendLine("jpeg_quality = " + s.JpegQuality.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("risk_check = \"" + EscapeToml(s.RiskCheck) + "\"");
            sb.AppendLine("confirmations = " + (s.Confirmations ? "true" : "false"));
            sb.AppendLine("max_seconds = " + s.MaxSeconds.ToString(CultureInfo.InvariantCulture) + ".0");
            string level = NormalizeIntelligence(s.Intelligence);
            sb.AppendLine("gemini_thinking = \"" + GeminiThinkingFor(level) + "\"");
            sb.AppendLine("reasoning_effort = \"" + ReasoningEffortFor(level) + "\"");
            int maxTurns = MaxTurnsFor(level);
            if (maxTurns > 0) sb.AppendLine("max_turns = " + maxTurns.ToString(CultureInfo.InvariantCulture));
            int maxTokens = MaxTokensFor(level);
            if (maxTokens > 0) sb.AppendLine("max_tokens = " + maxTokens.ToString(CultureInfo.InvariantCulture));
            string vendor = ProviderVendor(s.Provider);
            if (!string.IsNullOrEmpty(s.BaseUrl) && vendor.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[base_urls]");
                sb.AppendLine(vendor + " = \"" + EscapeToml(s.BaseUrl.Trim().TrimEnd('/')) + "\"");
            }
            File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
            SavePrefs(new Dictionary<string, object>
            {
                { "prefs_version", 2 },
                { "speak_replies", s.SpeakReplies },
                { "silence_ms", s.SilenceMs },
                { "stt_timeout_ms", s.SttTimeoutMs },
                { "drop_scale", Math.Round(s.DropScale, 2) },
                { "drop_breathing", s.DropBreathing },
                { "theme", s.Theme == "light" ? "light" : "dark" },
                { "accent", s.Accent },
                { "provider_base_url", s.BaseUrl ?? "" },
                { "intelligence", NormalizeIntelligence(s.Intelligence) }
            });
            // The warm brain read config.toml at startup; stop it so the next
            // task picks up the new provider, reasoning effort and limits.
            StopBrain();
        }

        private static string EscapeToml(string v)
        {
            return (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        public static string NormalizeIntelligence(string value)
        {
            string v = (value ?? "").Trim().ToLowerInvariant();
            return v == "fast" || v == "balanced" || v == "smart" || v == "max" ? v : "smart";
        }

        private static string InferIntelligence(string thinking, string effort)
        {
            string t = (thinking ?? "").Trim().ToLowerInvariant();
            string e = (effort ?? "").Trim().ToLowerInvariant();
            if (t == "minimal" || t == "off" || e == "none" || e == "off") return "fast";
            if (t == "low" || e == "low" || t == "medium" || e == "medium") return "balanced";
            return "smart";
        }

        public static string GeminiThinkingFor(string level)
        {
            switch (NormalizeIntelligence(level))
            {
                case "fast": return "minimal";
                case "balanced": return "low";
                default: return "high";
            }
        }

        public static string ReasoningEffortFor(string level)
        {
            switch (NormalizeIntelligence(level))
            {
                case "fast": return "none";
                case "balanced": return "low";
                default: return "high";
            }
        }

        public static int MaxTurnsFor(string level)
        {
            switch (NormalizeIntelligence(level))
            {
                case "smart": return 14;
                case "max": return 20;
                default: return 0;
            }
        }

        public static int MaxTokensFor(string level)
        {
            switch (NormalizeIntelligence(level))
            {
                case "smart": return 800;
                case "max": return 1200;
                default: return 0;
            }
        }

        /// <summary>Vendor part of a "vendor:model" provider spec, [a-z0-9-] only.</summary>
        public static string ProviderVendor(string provider)
        {
            string v = (provider ?? "").Split(':')[0].Trim().ToLowerInvariant();
            var sb = new StringBuilder();
            foreach (char c in v)
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-') sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>Hands the user's provider URL to the brain process as
        /// FREEFALL_&lt;VENDOR&gt;_BASE_URL (the brain's config reads exactly
        /// that name), so any local or third-party OpenAI-compatible server
        /// works from Settings without editing config files by hand.</summary>
        /// <summary>True when a provider/decider/argument value is a plain
        /// token: no quotes, shell metacharacters, whitespace or control
        /// characters. Values come from a hand-editable config file, so they
        /// are validated before they are placed on the brain's command line.</summary>
        public static bool IsSafeCliValue(string value, bool allowEmpty)
        {
            if (value == null) return allowEmpty;
            string v = value.Trim();
            if (v.Length == 0) return allowEmpty;
            if (v.Length > 240 || v.Length != value.Length) return false;
            foreach (char c in v)
            {
                if (c < 0x21 || c == 0x7f) return false;
                if (c == '"' || c == '\'' || c == '\\' || c == ';' || c == '|' || c == '&'
                    || c == '<' || c == '>' || c == '`' || c == '$' || c == '%' || c == '^'
                    || c == '(' || c == ')' || c == '!' || c == '\u007f')
                    return false;
            }
            return true;
        }

        /// <summary>An API base URL the brain may call: empty (provider
        /// default), or an absolute http/https URL with a host and no
        /// embedded user:password (which would leak into logs/config).</summary>
        public static bool IsSafeBaseUrl(string value)
        {
            string v = (value ?? "").Trim();
            if (v.Length == 0) return true;
            if (v.Length > 400) return false;
            foreach (char c in v)
            {
                if (c < 0x21 || c == 0x7f) return false;
            }
            Uri uri;
            if (!Uri.TryCreate(v, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
            if (String.IsNullOrEmpty(uri.Host)) return false;
            if (!String.IsNullOrEmpty(uri.UserInfo)) return false;
            return true;
        }

        public static void PopulateProviderEnv(ProcessStartInfo psi, FreefallSettings s)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.BaseUrl)) return;
            string vendor = ProviderVendor(s.Provider);
            if (vendor.Length == 0) return;
            string envName = "FREEFALL_" + vendor.ToUpperInvariant().Replace("-", "_") + "_BASE_URL";
            psi.EnvironmentVariables[envName] = s.BaseUrl.Trim().TrimEnd('/');
        }

        public static string GetUserApiKey(string envName)
        {
            string cred = CredentialStore.Read(envName);
            if (!string.IsNullOrEmpty(cred)) return cred;
            string v = Environment.GetEnvironmentVariable(envName, EnvironmentVariableTarget.Process);
            if (!string.IsNullOrEmpty(v)) return v;
            return Environment.GetEnvironmentVariable(envName, EnvironmentVariableTarget.User) ?? "";
        }

        public static void SetUserApiKey(string envName, string value)
        {
            string clean = (value ?? "").Trim();
            CredentialStore.Write(envName, clean);
            Environment.SetEnvironmentVariable(envName, string.IsNullOrEmpty(clean) ? null : clean, EnvironmentVariableTarget.Process);
        }

        public static void PopulateApiKeys(ProcessStartInfo psi)
        {
            string[] names = new string[]
            {
                "GEMINI_API_KEY", "GOOGLE_API_KEY", "OPENAI_API_KEY", "OPENROUTER_API_KEY",
                "ANTHROPIC_API_KEY", "CLAUDE_API_KEY", "DEEPSEEK_API_KEY", "AI_GATEWAY_API_KEY",
                "OPENAI_COMPATIBLE_API_KEY"
            };
            foreach (string n in names)
            {
                string v = GetUserApiKey(n);
                if (!string.IsNullOrEmpty(v)) psi.EnvironmentVariables[n] = v;
            }
            psi.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        }

        private static int FindFreePort(int preferred)
        {
            try
            {
                TcpListener l = new TcpListener(IPAddress.Loopback, preferred);
                l.Start();
                l.Stop();
                return preferred;
            }
            catch
            {
                TcpListener l2 = new TcpListener(IPAddress.Loopback, 0);
                l2.Start();
                int p = ((IPEndPoint)l2.LocalEndpoint).Port;
                l2.Stop();
                return p;
            }
        }

        private static bool PortReachable(int port)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect("127.0.0.1", port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(120)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// Reuses the already-running brain when the provider/decider are unchanged.
        /// Starting Python from scratch for every task added seconds of latency.
        /// </summary>
        public string EnsureBrain(FreefallSettings settings)
        {
            string sigProvider = (settings.Provider ?? "").Trim();
            string sigDecider = string.IsNullOrEmpty(settings.Decider) ? "local" : settings.Decider.Trim();
            if (!IsSafeCliValue(sigProvider, false) || !IsSafeCliValue(sigDecider, false)
                || !IsSafeBaseUrl(settings.BaseUrl))
            {
                throw new InvalidOperationException(
                    "Provider, decider or base URL in settings has unsupported characters. Fix it in Settings and Save.");
            }
            string sig = sigProvider + "|" + (settings.BaseUrl ?? "") + "|" + sigDecider;
            string reusable = null;
            lock (_lock)
            {
                if (_brainProc != null && !_brainProc.HasExited && _settingsSig == sig
                    && !string.IsNullOrEmpty(ActiveBrainUrl) && PortReachable(ActivePort))
                {
                    reusable = ActiveBrainUrl;
                }
            }
            if (reusable != null) return reusable;
            return StartBrain(settings);
        }

        public string StartBrain(FreefallSettings settings)
        {
            StopBrain();
            string sigProvider = (settings.Provider ?? "").Trim();
            string sigDecider = string.IsNullOrEmpty(settings.Decider) ? "local" : settings.Decider.Trim();
            if (!IsSafeCliValue(sigProvider, false) || !IsSafeCliValue(sigDecider, false)
                || !IsSafeBaseUrl(settings.BaseUrl))
            {
                throw new InvalidOperationException(
                    "Provider, decider or base URL in settings has unsupported characters. Fix it in Settings and Save.");
            }
            int port = FindFreePort(18780);
            ActivePort = port;
            string sig = sigProvider + "|" + (settings.BaseUrl ?? "") + "|" + sigDecider;

            var psi = new ProcessStartInfo
            {
                FileName = PythonExe,
                Arguments = string.Format("-m freefall.cli serve --port {0} --provider \"{1}\" --decider \"{2}\" --runs-dir \"{3}\"",
                    port, sigProvider, sigDecider,
                    Path.Combine(HistoryStore.DataDir, "runs")),
                WorkingDirectory = RepoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            PopulateApiKeys(psi);
            PopulateProviderEnv(psi, settings);

            // Generate a fresh 32-byte owner token so the brain accepts Drive mode
            // only from this Skydrop window (public #958 handshake).
            byte[] tokBytes = new byte[32];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(tokBytes);
            }
            string tokenHex = BitConverter.ToString(tokBytes).Replace("-", "").ToLowerInvariant();
            OwnerToken = tokenHex;
            psi.EnvironmentVariables["FREEFALL_OWNER_TOKEN"] = tokenHex;
            psi.EnvironmentVariables["FREEFALL_OWNER_BRAIN"] = "ws://127.0.0.1:" + port + "/v1/session";

            var recentLogs = new Queue<string>();
            Process proc = new Process();
            proc.StartInfo = psi;
            proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    lock (recentLogs)
                    {
                        recentLogs.Enqueue(e.Data);
                        while (recentLogs.Count > 6) recentLogs.Dequeue();
                    }
                    Emit(e.Data);
                }
            };
            proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    lock (recentLogs)
                    {
                        recentLogs.Enqueue(e.Data);
                        while (recentLogs.Count > 6) recentLogs.Dequeue();
                    }
                    Emit(e.Data);
                }
            };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            lock (_lock) { _brainProc = proc; }

            DateTime deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline)
            {
                if (proc.HasExited)
                {
                    Thread.Sleep(150);
                    string tail;
                    lock (recentLogs) { tail = string.Join(" | ", recentLogs.ToArray()); }
                    throw new InvalidOperationException("Freefall brain exited early (code " + proc.ExitCode + ")" + (string.IsNullOrEmpty(tail) ? "." : ": " + tail));
                }
                try
                {
                    using (TcpClient c = new TcpClient())
                    {
                        IAsyncResult ar = c.BeginConnect("127.0.0.1", port, null, null);
                        if (ar.AsyncWaitHandle.WaitOne(180))
                        {
                            c.EndConnect(ar);
                            string url = "ws://127.0.0.1:" + port + "/v1/session";
                            ActiveBrainUrl = url;
                            lock (_lock) { _settingsSig = sig; }
                            return url;
                        }
                    }
                }
                catch { }
                Thread.Sleep(60);
            }
            StopBrain();
            throw new TimeoutException("Timed out waiting for Freefall brain on port " + port);
        }

        /// <summary>Lets the Rust client child prove ownership of the brain this app started.</summary>
        public void ApplyOwnerEnv(ProcessStartInfo psi, string wsUrl)
        {
            if (psi == null) return;
            if (!string.IsNullOrEmpty(OwnerToken)) psi.EnvironmentVariables["FREEFALL_OWNER_TOKEN"] = OwnerToken;
            if (!string.IsNullOrEmpty(wsUrl)) psi.EnvironmentVariables["FREEFALL_OWNER_BRAIN"] = wsUrl;
        }

        public void StopBrain()
        {
            Process proc;
            lock (_lock)
            {
                proc = _brainProc;
                _brainProc = null;
            }
            ActiveBrainUrl = null;
            lock (_lock) { _settingsSig = ""; }
            if (proc != null)
            {
                try
                {
                    int pid = proc.Id;
                    // Kill the whole tree: the venv python.exe wrapper spawns the real
                    // interpreter as a child, and killing only the wrapper left orphaned
                    // brains holding ports and microphone/screen resources.
                    try
                    {
                        ProcessStartInfo tk = new ProcessStartInfo("taskkill", "/PID " + pid + " /T /F");
                        tk.UseShellExecute = false;
                        tk.CreateNoWindow = true;
                        tk.RedirectStandardOutput = true;
                        tk.RedirectStandardError = true;
                        using (Process k = Process.Start(tk))
                        {
                            if (k != null) { try { k.WaitForExit(2500); } catch { } try { k.Dispose(); } catch { } }
                        }
                    }
                    catch { }
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill();
                            proc.WaitForExit(2000);
                        }
                    }
                    catch { }
                }
                catch { }
                finally { try { proc.Dispose(); } catch { } }
            }
        }

        private void Emit(string line)
        {
            var h = LogLine;
            if (h != null) h(line);
        }

        public void Dispose()
        {
            StopBrain();
        }
    }
}
