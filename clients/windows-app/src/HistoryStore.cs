using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace FreefallWin
{
    public class HistoryEntry
    {
        public string Id;
        public string Timestamp;
        public string Task;
        public string Mode;
        public string Provider;
        public string Outcome;
        public string Answer;
        public double DurationSec;
        public int TokensIn;
        public int TokensOut;
        public int SttTokens;
    }

    public static class HistoryStore
    {
        private const int MaxEntries = 100;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };

        public static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".freefall"); }
        }

        public static string HistoryPath
        {
            get { return Path.Combine(DataDir, "win-history.json"); }
        }

        public static string OnboardingMarkerPath
        {
            get { return Path.Combine(DataDir, "win-onboarded.flag"); }
        }

        private static string DriveConsentPath
        {
            get { return Path.Combine(DataDir, "win-drive-consent.flag"); }
        }

        private static string ModePrefPath
        {
            get { return Path.Combine(DataDir, "win-mode.txt"); }
        }

        /// <summary>True once the user allowed Drive (real mouse/keyboard) on this machine.</summary>
        public static bool HasDriveConsent()
        {
            try { return File.Exists(DriveConsentPath); } catch { return false; }
        }

        public static void SaveDriveConsent(bool on)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                if (on) File.WriteAllText(DriveConsentPath, DateTime.UtcNow.ToString("o"), Encoding.UTF8);
                else if (File.Exists(DriveConsentPath)) File.Delete(DriveConsentPath);
            }
            catch { }
        }

        /// <summary>Last mode the user picked. Drive is the default so tasks control the real computer.</summary>
        public static string LoadMode(string fallback)
        {
            try
            {
                if (File.Exists(ModePrefPath))
                {
                    string m = File.ReadAllText(ModePrefPath, Encoding.UTF8).Trim().ToLowerInvariant();
                    if (m == "dry-run" || m == "background" || m == "drive" || m == "guide") return m;
                }
            }
            catch { }
            return fallback;
        }

        public static void SaveMode(string mode)
        {
            try
            {
                if (string.IsNullOrEmpty(mode)) return;
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(ModePrefPath, mode, Encoding.UTF8);
            }
            catch { }
        }

        public static bool HasCompletedOnboarding()
        {
            return File.Exists(OnboardingMarkerPath);
        }

        public static void MarkOnboardingComplete()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllText(OnboardingMarkerPath, DateTime.UtcNow.ToString("o"), Encoding.UTF8);
            }
            catch { }
        }

        public static List<HistoryEntry> Load()
        {
            var list = new List<HistoryEntry>();
            if (!File.Exists(HistoryPath)) return list;
            try
            {
                string raw = File.ReadAllText(HistoryPath, Encoding.UTF8);
                var arr = Json.Deserialize<ArrayList>(raw);
                if (arr == null) return list;
                foreach (object item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    list.Add(new HistoryEntry
                    {
                        Id = GetStr(d, "id"),
                        Timestamp = GetStr(d, "ts"),
                        Task = GetStr(d, "task"),
                        Mode = GetStr(d, "mode"),
                        Provider = GetStr(d, "provider"),
                        Outcome = GetStr(d, "outcome"),
                        Answer = GetStr(d, "answer"),
                        DurationSec = d.ContainsKey("dur") ? Convert.ToDouble(d["dur"]) : 0.0,
                        TokensIn = d.ContainsKey("tin") ? Convert.ToInt32(d["tin"]) : 0,
                        TokensOut = d.ContainsKey("tout") ? Convert.ToInt32(d["tout"]) : 0,
                        SttTokens = d.ContainsKey("stt") ? Convert.ToInt32(d["stt"]) : 0
                    });
                }
            }
            catch { }
            return list;
        }

        public static void Save(List<HistoryEntry> entries)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var arr = new List<object>();
                int count = Math.Min(MaxEntries, entries.Count);
                for (int i = 0; i < count; i++)
                {
                    HistoryEntry e = entries[i];
                    arr.Add(new Dictionary<string, object>
                    {
                        { "id", e.Id ?? Guid.NewGuid().ToString("N") },
                        { "ts", e.Timestamp ?? DateTime.Now.ToString("yyyy-MM-dd HH:mm") },
                        { "task", e.Task ?? "" },
                        { "mode", e.Mode ?? "dry-run" },
                        { "provider", e.Provider ?? "" },
                        { "outcome", e.Outcome ?? "done" },
                        { "answer", e.Answer ?? "" },
                        { "dur", Math.Round(e.DurationSec, 1) },
                        { "tin", e.TokensIn },
                        { "tout", e.TokensOut },
                        { "stt", e.SttTokens }
                    });
                }
                string tmp = HistoryPath + ".tmp";
                File.WriteAllText(tmp, Json.Serialize(arr), new UTF8Encoding(false));
                if (File.Exists(HistoryPath)) File.Delete(HistoryPath);
                File.Move(tmp, HistoryPath);
            }
            catch { }
        }

        public static void Add(HistoryEntry entry)
        {
            var list = Load();
            if (string.IsNullOrEmpty(entry.Id)) entry.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrEmpty(entry.Timestamp)) entry.Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            list.Insert(0, entry);
            if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            Save(list);
        }

        public static void DeleteById(string id)
        {
            var list = Load();
            list.RemoveAll(delegate(HistoryEntry e) { return e.Id == id; });
            Save(list);
        }

        public static void Clear()
        {
            Save(new List<HistoryEntry>());
        }

        /// <summary>
        /// The short context the planner gets for the last tasks (same shape as
        /// the Mac app's memory: stated preferences and recent task titles, never
        /// long answers or anything that looks like a key). Capped under the
        /// brain's 2000-character memory limit; "" when there is no history.
        /// </summary>
        public static string MemoryContext()
        {
            var tasks = new List<string>();
            var prefs = new List<string>();
            foreach (HistoryEntry e in Load())
            {
                if (tasks.Count >= 12) break;
                string task = CleanMemoryText(e.Task);
                if (task == null) continue;
                tasks.Add(task);
                string pref = StatedPreference(task);
                if (pref != null && prefs.Count < 12 && !ContainsIgnoreCase(prefs, pref))
                    prefs.Add(pref);
            }
            var lines = new List<string>();
            if (prefs.Count > 0)
                lines.Add("Stated preferences: " + String.Join(" | ", prefs.ToArray()));
            if (tasks.Count > 0)
                lines.Add("Recent tasks (newest first): " + String.Join(" | ", tasks.ToArray()));
            string context = String.Join("\n", lines.ToArray());
            const int maxChars = 1500;
            if (context.Length > maxChars) context = context.Substring(0, maxChars);
            return context;
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            foreach (string s in list)
                if (String.Equals(s, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string StatedPreference(string task)
        {
            string lower = task.ToLowerInvariant();
            foreach (string p in new string[] { "remember that ", "remember: ", "remember " })
                if (lower.StartsWith(p, StringComparison.Ordinal)) return task.Substring(p.Length);
            foreach (string p in new string[]
            {
                "i prefer ", "i always ", "i never ", "i like ", "i use ", "call me ",
                "always ", "never ", "my name is "
            })
                if (lower.StartsWith(p, StringComparison.Ordinal)) return task;
            return null;
        }

        private static string CleanMemoryText(string text)
        {
            if (String.IsNullOrEmpty(text)) return null;
            string lower = text.ToLowerInvariant();
            foreach (string word in new string[] { "password", "passcode", "api key", "secret", "token" })
                if (lower.IndexOf(word, StringComparison.Ordinal) >= 0) return null;
            string[] words = text.Split(new char[0], StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>();
            foreach (string w in words)
            {
                if (!LooksSecret(w)) kept.Add(w);
            }
            string clean = String.Join(" ", kept.ToArray());
            if (clean.Length == 0) return null;
            return clean.Length > 200 ? clean.Substring(0, 200) : clean;
        }

        private static bool LooksSecret(string word)
        {
            string core = word.Trim(
                " \t\r\n.,;:!?()[]{}'\"`~@#$%^&*<>\\|/".ToCharArray());
            if (core.Length < 20) return false;
            bool hasDigit = false;
            bool hasLetter = false;
            foreach (char c in core)
            {
                if (c >= '0' && c <= '9') { hasDigit = true; continue; }
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) { hasLetter = true; continue; }
                if (c == '-' || c == '_' || c == '.' || c == '/' || c == '+' || c == '=') continue;
                return false;
            }
            return hasDigit && hasLetter;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            return d.ContainsKey(key) && d[key] != null ? Convert.ToString(d[key]) : "";
        }
    }

    /// <summary>
    /// Reads and writes Freefall's shared ~/.freefall/app-notes.json (version 1).
    /// Caps match src/freefall/app_notes.py: 10 apps, 5 lines/app, 200 chars/line.
    /// </summary>
    public static class AppNotesStore
    {
        public const int MaxApps = 10;
        public const int MaxLines = 5;
        public const int MaxChars = 200;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public static string NotesPath
        {
            get { return Path.Combine(HistoryStore.DataDir, "app-notes.json"); }
        }

        public static Dictionary<string, List<string>> Load()
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(NotesPath)) return result;
            try
            {
                var raw = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(NotesPath, Encoding.UTF8));
                if (raw == null || !raw.ContainsKey("apps")) return result;
                var apps = raw["apps"] as Dictionary<string, object>;
                if (apps == null) return result;
                foreach (KeyValuePair<string, object> kv in apps)
                {
                    if (result.Count >= MaxApps) break;
                    var arr = kv.Value as ArrayList;
                    if (arr == null) continue;
                    var lines = new List<string>();
                    foreach (object line in arr)
                    {
                        if (lines.Count >= MaxLines) break;
                        string s = (line == null ? "" : Convert.ToString(line)).Trim();
                        if (s.Length == 0) continue;
                        if (s.Length > MaxChars) s = s.Substring(0, MaxChars);
                        lines.Add(s);
                    }
                    if (lines.Count > 0) result[kv.Key.Trim()] = lines;
                }
            }
            catch { }
            return result;
        }

        public static void Save(Dictionary<string, List<string>> notes)
        {
            Directory.CreateDirectory(HistoryStore.DataDir);
            var cleanApps = new Dictionary<string, object>();
            foreach (KeyValuePair<string, List<string>> kv in notes)
            {
                if (cleanApps.Count >= MaxApps) break;
                string app = (kv.Key ?? "").Trim();
                if (app.Length == 0) continue;
                var cleanLines = new List<string>();
                foreach (string rawLine in kv.Value)
                {
                    if (cleanLines.Count >= MaxLines) break;
                    string s = (rawLine ?? "").Trim();
                    if (s.Length == 0) continue;
                    if (s.Length > MaxChars) s = s.Substring(0, MaxChars);
                    cleanLines.Add(s);
                }
                if (cleanLines.Count > 0) cleanApps[app] = cleanLines;
            }
            var payload = new Dictionary<string, object>
            {
                { "version", 1 },
                { "apps", cleanApps }
            };
            string tmp = NotesPath + ".tmp";
            File.WriteAllText(tmp, Json.Serialize(payload), new UTF8Encoding(false));
            if (File.Exists(NotesPath)) File.Delete(NotesPath);
            File.Move(tmp, NotesPath);
        }
    }
}
