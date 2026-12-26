using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FreefallWin
{
    /// <summary>
    /// Fast voice input for Skydrop on Windows:
    /// - Captures the microphone with winmm waveIn (PCM, no temp files)
    /// - Detects speech and automatically sends when you pause (or click again / Ctrl+Space)
    /// - Streams the recording to Gemini when a valid key is set; otherwise (or
    ///   when the key is rejected) transcribes offline with Windows Speech Recognition
    /// - Spoken replies via Windows SpeechSynthesizer (off by default)
    /// </summary>
    public class VoiceService : IDisposable
    {
        // ---- winmm waveIn ----
        private const uint WAVE_MAPPER = 0xFFFFFFFF;
        private const uint CALLBACK_FUNCTION = 0x00030000;
        private const uint WHDR_DONE = 0x00000001;
        private const uint WIM_DATA = 0x3C0; // MM_WIM_DATA (waveOut's done msg is 0x3BD)
        private const int BUFFERS = 8;
        private const int BUFFER_MS = 30; // small buffers: little audio is lost on stop

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr lpReserved;
        }

        private delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

        [DllImport("winmm.dll")]
        private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")]
        private static extern int waveInOpen(out IntPtr hwi, IntPtr uDeviceID, ref WAVEFORMATEX pwfx, WaveInProc dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveInStart(IntPtr hwi);
        [DllImport("winmm.dll")]
        private static extern int waveInStop(IntPtr hwi);
        [DllImport("winmm.dll")]
        private static extern int waveInReset(IntPtr hwi);
        [DllImport("winmm.dll")]
        private static extern int waveInClose(IntPtr hwi);

        // ---- cloud STT ----
        // Dedicated transcription models are much faster and steadier than the
        // general flash-lite models (which "think" first and often take 4-9 s).
        // The two transcribers are hedged in parallel; flash-lite stays as a
        // last-resort fallback if both transcribers are down or rate limited.
        private const string FastModel = "gemini-transcribe-1";
        private const string FallbackModel = "gemini-3.5-transcribe";
        private const string BackupModel = "gemini-3.1-flash-lite";
        private const string BackupModel2 = "gemini-3.5-flash-lite";
        private const string Prompt = "Transcribe this audio verbatim. Return only the spoken words, or an empty string if there is no speech.";

        private SpeechSynthesizer _synth;
        private bool _disposed = false;
        private volatile bool _speaking = false;
        private int _speakGen = 0;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        private readonly object _lock = new object();

        private IntPtr _hwi = IntPtr.Zero;
        private readonly List<IntPtr> _headerPtrs = new List<IntPtr>();
        private readonly List<IntPtr> _dataPtrs = new List<IntPtr>();
        private WaveInProc _waveProc;
        private MemoryStream _pcm;
        private int _rate = 16000;
        private int _channels = 1;
        private volatile bool _recording = false;
        private volatile bool _listening = false;
        private volatile bool _starting = false;
        private volatile bool _stopping = false;
        private bool _speechSeen = false;
        private int _startTick = 0;
        private int _lastCallbackTick = 0;
        private long _audioBytes = 0;
        private int _audioMs = 0;
        private int _aboveStartAudioMs = 0;
        private int _lastLevelTick = 0;
        private float _noiseFloor = 90f;
        private int _silenceStopMs = FreefallSettings.DefaultSilenceMs;
        private int _sttTimeoutMs = 9000;
        private int _maxRecordMs = 45000;      // cap one whole spoken sentence
        private int _idleRolloverMs = 12000;   // drop silence-only buffer
        private int _minSpeechMs = 150;
        private int _firstSpeechAudioMs = 0;
        private int _lastSpeechAudioMs = 0;
        private int _captureGen = 0;
        private Timer _watchdog;
        private string _lastStatus = "";
        private volatile string _rejectedKey = "";
        private static volatile string _prewarmRejectedKey = "";
        private static bool _localChecked = false;
        private static RecognizerInfo _localRecognizer = null;
        private static readonly object _localLock = new object();

        public bool IsListening { get { return _listening; } }
        public bool IsSpeaking { get { return _speaking; } }

        /// <summary>Applies the user's voice settings from Settings (quiet ms
        /// before a phrase is sent, per-request cloud STT timeout).</summary>
        public void ApplySettings(FreefallSettings s)
        {
            if (s == null) return;
            try
            {
                _silenceStopMs = Math.Max(FreefallSettings.MinSilenceMs,
                    Math.Min(FreefallSettings.MaxSilenceMs, s.SilenceMs));
                _sttTimeoutMs = Math.Max(3000, Math.Min(30000, s.SttTimeoutMs));
            }
            catch { }
        }

        public event Action<string> TextRecognized;
        public event Action<string> VoiceError;
        public event Action<string> VoiceStatus;
        public event Action<float> VoiceLevel;
        public event Action SpeakFinished;

        static VoiceService()
        {
            // Avoid the 100-continue round trip and let several requests share connections.
            try { ServicePointManager.Expect100Continue = false; } catch { }
            try { ServicePointManager.DefaultConnectionLimit = 8; } catch { }
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        /// <summary>Opens the TLS connection to the cloud recognizer ahead of the first use.</summary>
        public static void Prewarm()
        {
            Task.Run(delegate
            {
                string key = GetGeminiKey();
                if (string.IsNullOrEmpty(key)) return;
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1");
                    req.Method = "GET";
                    req.Timeout = 6000;
                    req.Proxy = null;
                    req.KeepAlive = true;
                    req.Headers["x-goog-api-key"] = key;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                    {
                        sr.ReadToEnd();
                    }
                }
                catch (WebException wex)
                {
                    int status = 0;
                    string body = "";
                    try
                    {
                        var hr = wex.Response as HttpWebResponse;
                        if (hr != null)
                        {
                            status = (int)hr.StatusCode;
                            using (StreamReader er = new StreamReader(hr.GetResponseStream()))
                            {
                                body = er.ReadToEnd();
                                if (body.Length > 400) body = body.Substring(0, 400);
                            }
                        }
                    }
                    catch { }
                    if (IsKeyRejection(status, body))
                    {
                        _prewarmRejectedKey = key;
                        Log("cloud stt key rejected on start (HTTP " + status + "); using offline Windows speech recognition");
                    }
                }
                catch { }
            });
        }

        private static bool IsKeyRejection(int status, string body)
        {
            if (status == 401) return true;
            string b = body ?? "";
            bool mentionsKey = b.IndexOf("API key", StringComparison.OrdinalIgnoreCase) >= 0
                || b.IndexOf("API_KEY", StringComparison.OrdinalIgnoreCase) >= 0
                || b.IndexOf("api-key", StringComparison.OrdinalIgnoreCase) >= 0;
            if (status == 400 || status == 403) return mentionsKey;
            return false;
        }

        private bool CloudUsable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key != _rejectedKey && key != _prewarmRejectedKey;
        }

        public void Speak(string text)
        {
            if (_disposed || string.IsNullOrWhiteSpace(text)) return;
            try
            {
                if (_synth == null)
                {
                    _synth = new SpeechSynthesizer();
                    _synth.SetOutputToDefaultAudioDevice();
                    _synth.Rate = 1;
                    _synth.Volume = 100;
                }
                int gen = ++_speakGen;
                _speaking = true;
                EventHandler<SpeakCompletedEventArgs> done = null;
                done = delegate(object sender, SpeakCompletedEventArgs e)
                {
                    _synth.SpeakCompleted -= done;
                    // A cancelled prompt (replaced by a newer reply) must not
                    // clear the speaking state of the prompt now playing.
                    if (gen != _speakGen || e.Cancelled) return;
                    _speaking = false;
                    var h = SpeakFinished;
                    if (h != null) h();
                };
                _synth.SpeakCompleted += done;
                _synth.SpeakAsyncCancelAll();
                _synth.SpeakAsync(text.Trim());
                Log("speaking reply chars=" + text.Trim().Length);
            }
            catch (Exception ex)
            {
                _speaking = false;
                EmitError("Speech unavailable: " + ex.Message);
            }
        }

        public void StopSpeaking()
        {
            try
            {
                _speakGen++;
                _speaking = false;
                if (_synth != null) _synth.SpeakAsyncCancelAll();
            }
            catch { }
        }

        private static string GetGeminiKey()
        {
            string k = BrainManager.GetUserApiKey("GEMINI_API_KEY");
            if (string.IsNullOrEmpty(k)) k = BrainManager.GetUserApiKey("GOOGLE_API_KEY");
            return k;
        }

        public bool StartListening()
        {
            if (_disposed) return false;
            if (_listening) return true;
            if (_starting || _stopping) return false;
            string startKey = GetGeminiKey();
            bool useCloud = CloudUsable(startKey);
            if (!useCloud && !HasLocalRecognizer())
            {
                EmitError(string.IsNullOrEmpty(startKey)
                    ? "Voice needs a valid Gemini API key (add GEMINI_API_KEY in Settings) or Windows Speech Recognition."
                    : "Voice transcription failed: Gemini API key was rejected. Add a valid GEMINI_API_KEY in Settings.");
                return false;
            }
            if (waveInGetNumDevs() == 0)
            {
                EmitError("No microphone found. Plug one in and try again.");
                return false;
            }
            _starting = true;
            try
            {
                if (!OpenMicrophone()) return false;
                lock (_lock)
                {
                    _pcm = new MemoryStream(16000 * 2 * 4);
                    _speechSeen = false;
                    _firstSpeechAudioMs = 0;
                    _lastSpeechAudioMs = 0;
                    _aboveStartAudioMs = 0;
                    _noiseFloor = 90f;
                    _startTick = Environment.TickCount;
                    _lastCallbackTick = _startTick;
                    _audioBytes = 0;
                    _audioMs = 0;
                    _captureGen++;
                    _recording = true;
                    _listening = true;
                }
                int r = waveInStart(_hwi);
                if (r != 0)
                {
                    lock (_lock) { _recording = false; _listening = false; _captureGen++; }
                    CloseMicrophone();
                    EmitError("Could not start the microphone (waveIn error " + r + ").");
                    return false;
                }
                lock (_lock) { _lastCallbackTick = Environment.TickCount; }
                int period = 30;
                _watchdog = new Timer(WatchdogTick, null, period, period);
                Log("listening started (" + _rate + " Hz, " + _channels + " ch)" + (useCloud ? "" : " [offline speech]"));
                if (!useCloud) Log("offline Windows speech recognition is transcribing (Gemini key missing or rejected)");
                _lastStatus = "";
                EmitStatus("Listening...");
                EmitLevel(0f);
                return true;
            }
            catch (Exception ex)
            {
                lock (_lock) { _recording = false; _listening = false; _captureGen++; }
                CloseMicrophone();
                EmitError("Microphone error: " + ex.Message);
                return false;
            }
            finally
            {
                _starting = false;
            }
        }

        private bool OpenMicrophone()
        {
            _waveProc = new WaveInProc(WaveCallback);
            _headerPtrs.Clear();
            _dataPtrs.Clear();
            // Prefer 16 kHz mono (what the recognizer wants); fall back to common device formats.
            int[][] formats = new int[][]
            {
                new int[] { 16000, 1 }, new int[] { 48000, 1 }, new int[] { 44100, 1 }, new int[] { 48000, 2 }, new int[] { 44100, 2 }
            };
            int lastErr = 0;
            foreach (int[] f in formats)
            {
                WAVEFORMATEX fmt = new WAVEFORMATEX();
                fmt.wFormatTag = 1; // PCM
                fmt.nChannels = (ushort)f[1];
                fmt.nSamplesPerSec = (uint)f[0];
                fmt.wBitsPerSample = 16;
                fmt.nBlockAlign = (ushort)(fmt.nChannels * 2);
                fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;
                fmt.cbSize = 0;
                IntPtr h;
                int r = waveInOpen(out h, new IntPtr(unchecked((int)WAVE_MAPPER)), ref fmt, _waveProc, IntPtr.Zero, CALLBACK_FUNCTION);
                if (r == 0)
                {
                    _hwi = h;
                    _rate = f[0];
                    _channels = f[1];
                    int bufBytes = Math.Max(640, (int)(_rate * _channels * 2 * BUFFER_MS / 1000));
                    int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
                    for (int i = 0; i < BUFFERS; i++)
                    {
                        IntPtr data = Marshal.AllocHGlobal(bufBytes);
                        WAVEHDR hdr = new WAVEHDR();
                        hdr.lpData = data;
                        hdr.dwBufferLength = (uint)bufBytes;
                        IntPtr hp = Marshal.AllocHGlobal(hdrSize);
                        Marshal.StructureToPtr(hdr, hp, false);
                        int pr = waveInPrepareHeader(_hwi, hp, (uint)hdrSize);
                        if (pr != 0)
                        {
                            lastErr = pr;
                            Marshal.FreeHGlobal(hp);
                            Marshal.FreeHGlobal(data);
                            CloseMicrophone();
                            break;
                        }
                        int ar = waveInAddBuffer(_hwi, hp, (uint)hdrSize);
                        if (ar != 0)
                        {
                            lastErr = ar;
                            waveInUnprepareHeader(_hwi, hp, (uint)hdrSize);
                            Marshal.FreeHGlobal(hp);
                            Marshal.FreeHGlobal(data);
                            CloseMicrophone();
                            break;
                        }
                        _headerPtrs.Add(hp);
                        _dataPtrs.Add(data);
                    }
                    if (_hwi != IntPtr.Zero && _headerPtrs.Count == BUFFERS) return true;
                }
                else
                {
                    lastErr = r;
                }
            }
            EmitError("Could not open the microphone (waveIn error " + lastErr + "). Check Windows privacy settings for microphone access.");
            return false;
        }

        private void WaveCallback(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
        {
            if (uMsg != WIM_DATA) return;
            if (!_recording) return;
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            byte[] chunk = null;
            float rms = 0f;
            bool autoSend = false;
            lock (_lock)
            {
                // A buffer callback may land while StopListening/CloseMicrophone
                // is tearing the device down; never touch the header or its data
                // once recording has stopped.
                if (!_recording || _hwi == IntPtr.Zero || _hwi != hwi) return;
                WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(dwParam1, typeof(WAVEHDR));
                int bytes = (int)Math.Min(hdr.dwBytesRecorded, hdr.dwBufferLength);
                int now = Environment.TickCount;
                _lastCallbackTick = now;
                if (bytes > 0 && hdr.lpData != IntPtr.Zero)
                {
                    chunk = new byte[bytes];
                    Marshal.Copy(hdr.lpData, chunk, 0, bytes);
                    rms = ComputeRms(chunk);
                    if (_pcm != null) _pcm.Write(chunk, 0, bytes);
                    // Measure phrase timing in *captured audio* time, not wall
                    // clock: waveInStart can take hundreds of ms to deliver its
                    // first buffer, and late callbacks must not count as silence.
                    int bytesPerSec = Math.Max(1, _rate * _channels * 2);
                    _audioBytes += bytes;
                    _audioMs = (int)(_audioBytes * 1000L / bytesPerSec);
                    bool above = rms > Math.Max(120f, _noiseFloor * 2.2f);
                    if (!_speechSeen)
                    {
                        // Ignore the first 120 ms of delivered audio (mic
                        // startup click/pop), not the first 120 ms of wall time.
                        if (_audioMs <= 120) above = false;
                        if (above)
                        {
                            if (_aboveStartAudioMs == 0) _aboveStartAudioMs = _audioMs;
                            if (_audioMs - _aboveStartAudioMs >= 45)
                            {
                                _speechSeen = true;
                                _firstSpeechAudioMs = _aboveStartAudioMs;
                                _lastSpeechAudioMs = _audioMs;
                            }
                        }
                        else
                        {
                            _aboveStartAudioMs = 0;
                            if (_audioMs < 500)
                            {
                                _noiseFloor = Math.Min(1400f, _noiseFloor * 0.82f + rms * 0.18f);
                            }
                        }
                    }
                    else if (above)
                    {
                        _lastSpeechAudioMs = _audioMs;
                    }
                    if (_recording && _speechSeen
                        && _audioMs - _lastSpeechAudioMs > _silenceStopMs
                        && _audioMs - _firstSpeechAudioMs >= _minSpeechMs)
                    {
                        autoSend = true;
                    }
                }
                if (_recording && !autoSend)
                {
                    // Re-arm the buffer before releasing the lock so the device
                    // never sees a freed header, and never after sending.
                    int ar = waveInAddBuffer(hwi, dwParam1, (uint)hdrSize);
                    if (ar != 0) Log("waveInAddBuffer error " + ar);
                }
            }
            if (chunk != null) EmitLevel(Math.Min(1f, rms / 2600f));
            if (autoSend)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    StopListening(true);
                });
            }
        }

        private static float ComputeRms(byte[] pcm)
        {
            int n = pcm.Length / 2;
            if (n == 0) return 0f;
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                sum += (double)s * s;
            }
            return (float)Math.Sqrt(sum / n);
        }

        private void WatchdogTick(object state)
        {
            bool timeout = false;
            bool rollover = false;
            bool stalled = false;
            lock (_lock)
            {
                if (!_recording) return;
                int now = Environment.TickCount;
                if (now - _lastCallbackTick > 3000) stalled = true;
                else if (_speechSeen && _audioMs - _firstSpeechAudioMs > _maxRecordMs) timeout = true;
                else if (_speechSeen && _audioMs - _lastSpeechAudioMs > _silenceStopMs + 180
                    && _audioMs - _firstSpeechAudioMs >= _minSpeechMs) timeout = true;
                else if (!_speechSeen && _audioMs > _idleRolloverMs)
                {
                    // Continuous listening: no speech yet. Keep the mic open and
                    // start a fresh buffer instead of failing on a silence timer.
                    rollover = true;
                }
            }
            if (stalled)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    StopListening(false);
                    EmitError("Microphone stopped sending audio. Reconnecting...");
                });
            }
            else if (timeout)
            {
                ThreadPool.QueueUserWorkItem(delegate { StopListening(true); });
            }
            else if (rollover)
            {
                lock (_lock)
                {
                    if (_recording && !_speechSeen)
                    {
                        int now = Environment.TickCount;
                        _startTick = now;
                        _lastCallbackTick = now;
                        _audioBytes = 0;
                        _audioMs = 0;
                        _firstSpeechAudioMs = 0;
                        _lastSpeechAudioMs = 0;
                        _aboveStartAudioMs = 0;
                        _noiseFloor = 90f;
                        try { if (_pcm != null) { _pcm.SetLength(0); _pcm.Position = 0; } } catch { }
                    }
                }
            }
        }

        public void StopListening(bool transcribe)
        {
            int gen;
            bool hadSpeech;
            lock (_lock)
            {
                // One teardown at a time: a new StartListening refuses while
                // _stopping, so teardown can never close the next capture's
                // device or steal its buffers.
                if (_stopping) return;
                if (!_listening && !_recording) return;
                _stopping = true;
                _recording = false;
                _listening = false;
                hadSpeech = _speechSeen;
                _speechSeen = false;
                gen = _captureGen;
                // A stop without transcription (starting a task, Stop, toggling
                // hands-free off) also makes any pending cloud result stale.
                if (!transcribe) _captureGen++;
            }
            try
            {
                try { if (_watchdog != null) { _watchdog.Dispose(); _watchdog = null; } } catch { }
                byte[] nativePcm = null;
                int rate = _rate, channels = _channels;
                try
                {
                    if (_hwi != IntPtr.Zero)
                    {
                        waveInStop(_hwi);
                        waveInReset(_hwi);
                    }
                    // Barrier: once _recording is false, any callback that has not
                    // yet entered the lock returns without touching the buffers.
                    lock (_lock) { }
                    lock (_lock)
                    {
                        if (_pcm != null)
                        {
                            nativePcm = _pcm.ToArray();
                            _pcm.Dispose();
                            _pcm = null;
                        }
                    }
                }
                catch { }
                CloseMicrophone();
                EmitLevel(0f);
                if (!transcribe) { Log("listening stopped"); return; }
                if (!hadSpeech)
                {
                    Log("listening stopped (no speech)");
                    EmitSttError(gen, "Didn't catch any speech. Try speaking again.");
                    return;
                }
                bool cloud = CloudUsable(GetGeminiKey());
                Log("listening stopped; sending " + (nativePcm == null ? 0 : nativePcm.Length) + " PCM bytes to " + (cloud ? "cloud" : "offline speech"));
                if (nativePcm == null || nativePcm.Length < 3200)
                {
                    EmitSttError(gen, "Recording was too short. Speak a little longer.");
                    return;
                }
                byte[] wav = BuildWav16k(nativePcm, rate, channels);
                if (wav.Length < 3200)
                {
                    EmitSttError(gen, "Recording was too short. Speak a little longer.");
                    return;
                }
                EmitSttStatus(gen, cloud ? "Cloud transcribing..." : "Transcribing on this PC...");
                if (cloud)
                    Task.Run(delegate { TranscribeWavWithCloud(wav, gen); });
                else
                    Task.Run(delegate { TranscribeWavLocally(wav, gen, ""); });
            }
            finally
            {
                lock (_lock) { _stopping = false; }
            }
        }

        private bool IsCurrentCapture(int gen)
        {
            lock (_lock) { return gen == _captureGen; }
        }

        private void EmitSttError(int gen, string msg)
        {
            if (!IsCurrentCapture(gen)) { Log("stale cloud stt error ignored: " + msg); return; }
            EmitError(msg);
        }

        private void EmitSttStatus(int gen, string msg)
        {
            if (!IsCurrentCapture(gen)) return;
            EmitStatus(msg);
        }

        private void EmitSttText(int gen, string text)
        {
            lock (_lock)
            {
                // Accepting a transcript retires its capture generation, so a
                // slower hedged model's late empty answer or error from the
                // same batch can never fire after the task already started.
                if (gen != _captureGen) { Log("stale cloud stt transcript ignored"); return; }
                _captureGen++;
            }
            var h = TextRecognized;
            if (h != null) h(text);
        }

        private void CloseMicrophone()
        {
            IntPtr hwi;
            List<IntPtr> hdrs, datas;
            lock (_lock)
            {
                hwi = _hwi;
                _hwi = IntPtr.Zero;
                hdrs = new List<IntPtr>(_headerPtrs);
                datas = new List<IntPtr>(_dataPtrs);
                _headerPtrs.Clear();
                _dataPtrs.Clear();
            }
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            if (hwi != IntPtr.Zero)
            {
                foreach (IntPtr hp in hdrs)
                {
                    try { waveInUnprepareHeader(hwi, hp, (uint)hdrSize); } catch { }
                    Marshal.FreeHGlobal(hp);
                }
                try { waveInClose(hwi); } catch { }
            }
            else
            {
                foreach (IntPtr hp in hdrs) Marshal.FreeHGlobal(hp);
            }
            foreach (IntPtr dp in datas) Marshal.FreeHGlobal(dp);
        }

        private static byte[] BuildWav16k(byte[] pcm, int rate, int channels)
        {
            // Downmix to mono and resample to 16 kHz (linear interpolation), then wrap in WAV.
            int bytesPerFrame = channels * 2;
            int frames = pcm.Length / bytesPerFrame;
            if (frames <= 0) return new byte[0];
            short[] mono = new short[frames];
            for (int i = 0; i < frames; i++)
            {
                int sum = 0;
                for (int c = 0; c < channels; c++)
                {
                    int o = i * bytesPerFrame + c * 2;
                    sum += (short)(pcm[o] | (pcm[o + 1] << 8));
                }
                mono[i] = (short)(sum / channels);
            }
            short[] outSamples;
            if (rate == 16000) outSamples = mono;
            else
            {
                int outN = (int)Math.Max(1, Math.Round((double)frames * 16000.0 / rate));
                outSamples = new short[outN];
                double step = (double)rate / 16000.0;
                for (int i = 0; i < outN; i++)
                {
                    double pos = i * step;
                    int i0 = (int)pos;
                    int i1 = Math.Min(frames - 1, i0 + 1);
                    double frac = pos - i0;
                    if (i0 >= frames) i0 = frames - 1;
                    outSamples[i] = (short)(mono[i0] * (1.0 - frac) + mono[i1] * frac);
                }
            }
            int dataLen = outSamples.Length * 2;
            byte[] wav = new byte[44 + dataLen];
            WriteAscii(wav, 0, "RIFF");
            WriteInt32(wav, 4, 36 + dataLen);
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteInt32(wav, 16, 16);
            WriteInt16(wav, 20, 1);
            WriteInt16(wav, 22, 1);
            WriteInt32(wav, 24, 16000);
            WriteInt32(wav, 28, 32000);
            WriteInt16(wav, 32, 2);
            WriteInt16(wav, 34, 16);
            WriteAscii(wav, 36, "data");
            WriteInt32(wav, 40, dataLen);
            Buffer.BlockCopy(outSamples, 0, wav, 44, dataLen); // little-endian host == WAV order
            return wav;
        }

        private static void WriteAscii(byte[] b, int o, string s) { for (int i = 0; i < s.Length; i++) b[o + i] = (byte)s[i]; }
        private static void WriteInt32(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        private static void WriteInt16(byte[] b, int o, int v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }

        private sealed class SttAttempt
        {
            public string Model;
            public string Text;
            public string Error;
            public int Status;
            public bool Auth;
            public bool TimedOut;
            public int PromptTokens;
            public int OutputTokens;
            public int TotalTokens;
            public int AudioTokens;
        }

        private static SttAttempt MakeError(string model, string msg, int status, bool timedOut)
        {
            if (!string.IsNullOrEmpty(msg))
            {
                msg = msg.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
                if (msg.Length > 400) msg = msg.Substring(0, 400);
            }
            if (!timedOut && !string.IsNullOrEmpty(msg)
                && (msg.IndexOf("aborted", StringComparison.OrdinalIgnoreCase) >= 0
                    || msg.IndexOf("canceled", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                timedOut = true;
            }
            return new SttAttempt
            {
                Model = model,
                Error = msg,
                Status = status,
                Auth = status == 401 || status == 403 || IsKeyRejection(status, msg),
                TimedOut = timedOut
            };
        }

        private SttAttempt AttemptTranscription(string model, string b64, string key, int timeoutMs, bool fastOptions)
        {
            Log("cloud stt request " + model + " fastOptions=" + fastOptions + " timeout=" + timeoutMs);
            var attempt = new SttAttempt { Model = model };
            try
            {
                attempt.Text = RequestTranscription(model, b64, key, timeoutMs, fastOptions, attempt);
                return attempt;
            }
            catch (WebException wex)
            {
                int status = 0;
                string body = "";
                try
                {
                    var hr = wex.Response as HttpWebResponse;
                    if (hr != null)
                    {
                        status = (int)hr.StatusCode;
                        using (StreamReader er = new StreamReader(hr.GetResponseStream()))
                        {
                            body = er.ReadToEnd();
                            if (body.Length > 300) body = body.Substring(0, 300);
                        }
                    }
                }
                catch { }
                bool timedOut = wex.Status == WebExceptionStatus.Timeout;
                string msg = wex.Message;
                if (body.Length > 0) msg += " " + body;
                return MakeError(model, msg, status, timedOut);
            }
            catch (Exception ex)
            {
                return MakeError(model, ex.GetType().Name + ": " + ex.Message, 0, false);
            }
        }

        /// <summary>Running total of cloud STT tokens this app session consumed.</summary>
        public static int SttTokensTotal;
        public static int SttTokensAudio;

        private static void LogAttempt(SttAttempt a)
        {
            if (a.Error != null)
            {
                Log("cloud stt error model=" + a.Model + " status=" + a.Status + " timeout=" + a.TimedOut + " msg=" + a.Error);
                return;
            }
            string text = CleanTranscript(a.Text);
            Log("cloud stt reply " + a.Model + " chars=" + text.Length + " tokens prompt=" + a.PromptTokens
                + " audio=" + a.AudioTokens + " output=" + a.OutputTokens + " total=" + a.TotalTokens
                + " text=[" + (text.Length > 160 ? text.Substring(0, 160) : text) + "]");
            try
            {
                System.Threading.Interlocked.Add(ref SttTokensTotal, a.TotalTokens);
                System.Threading.Interlocked.Add(ref SttTokensAudio, a.AudioTokens);
            }
            catch { }
        }

        private static bool AnswerIsEmpty(string text)
        {
            return string.IsNullOrEmpty(text) || text.Equals("NONE", StringComparison.OrdinalIgnoreCase);
        }

        private static RecognizerInfo GetLocalRecognizer()
        {
            lock (_localLock)
            {
                if (_localChecked) return _localRecognizer;
                _localChecked = true;
                try
                {
                    var installed = SpeechRecognitionEngine.InstalledRecognizers();
                    if (installed != null && installed.Count > 0)
                    {
                        RecognizerInfo pick = null;
                        string wanted = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                        foreach (RecognizerInfo ri in installed)
                        {
                            if (ri.Culture != null && ri.Culture.TwoLetterISOLanguageName == wanted)
                            {
                                pick = ri;
                                break;
                            }
                        }
                        if (pick == null)
                        {
                            foreach (RecognizerInfo ri in installed) { pick = ri; break; }
                        }
                        _localRecognizer = pick;
                    }
                }
                catch { _localRecognizer = null; }
                return _localRecognizer;
            }
        }

        private static bool HasLocalRecognizer()
        {
            return GetLocalRecognizer() != null;
        }

        private static string TranscribeLocally(byte[] wav, out string error)
        {
            error = null;
            RecognizerInfo info = GetLocalRecognizer();
            if (info == null)
            {
                error = "Windows Speech Recognition is not installed";
                return "";
            }
            try
            {
                using (SpeechRecognitionEngine engine = new SpeechRecognitionEngine(info))
                {
                    engine.LoadGrammar(new DictationGrammar());
                    var fmt = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
                    using (var ms = new MemoryStream(wav, 44, Math.Max(0, wav.Length - 44), false))
                    {
                        engine.SetInputToAudioStream(ms, fmt);
                        var parts = new List<string>();
                        for (int i = 0; i < 6; i++)
                        {
                            RecognitionResult r = engine.Recognize();
                            if (r == null) break;
                            if (!string.IsNullOrEmpty(r.Text) && r.Confidence >= 0.15f)
                                parts.Add(r.Text.Trim());
                        }
                        return CleanTranscript(string.Join(" ", parts.ToArray()));
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return "";
            }
        }

        private void TranscribeWavLocally(byte[] wav, int gen, string fallbackError)
        {
            if (!IsCurrentCapture(gen)) return;
            EmitSttStatus(gen, "Transcribing on this PC...");
            if (!HasLocalRecognizer())
            {
                EmitSttError(gen, string.IsNullOrEmpty(fallbackError)
                    ? "Voice needs a valid Gemini API key (add GEMINI_API_KEY in Settings) or Windows Speech Recognition."
                    : fallbackError);
                return;
            }
            string error;
            string text = TranscribeLocally(wav, out error);
            if (!IsCurrentCapture(gen)) return;
            if (!string.IsNullOrEmpty(text))
            {
                Log("local stt reply chars=" + text.Length);
                EmitSttText(gen, text);
                return;
            }
            if (!string.IsNullOrEmpty(error))
            {
                Log("local stt error: " + error);
                EmitSttError(gen, "Offline speech recognition error: " + error);
                return;
            }
            EmitSttError(gen, "Didn't catch any speech. Try speaking again.");
        }

        private void HandleCloudKeyRejection(byte[] wav, int gen, string key, SttAttempt a)
        {
            _rejectedKey = key;
            Log("cloud stt key rejected (HTTP " + a.Status + "); switching to offline Windows speech recognition");
            if (HasLocalRecognizer())
            {
                TranscribeWavLocally(wav, gen, "");
                return;
            }
            EmitSttError(gen, "Gemini API key was rejected. Add a valid GEMINI_API_KEY in Settings.");
        }

        private void FinishCloudFailure(byte[] wav, int gen, string cloudError)
        {
            if (HasLocalRecognizer())
            {
                Log("cloud stt failed; falling back to offline Windows speech recognition");
                TranscribeWavLocally(wav, gen, "");
                return;
            }
            EmitSttError(gen, cloudError);
        }

        private void TranscribeWavWithCloud(byte[] wav, int gen)
        {
            string key = GetGeminiKey();
            if (!CloudUsable(key))
            {
                if (HasLocalRecognizer())
                {
                    TranscribeWavLocally(wav, gen, "");
                    return;
                }
                EmitSttError(gen, string.IsNullOrEmpty(key)
                    ? "Voice needs a valid Gemini API key (add GEMINI_API_KEY in Settings) or Windows Speech Recognition."
                    : "Voice transcription failed: Gemini API key was rejected. Add a valid GEMINI_API_KEY in Settings.");
                return;
            }
            string b64 = Convert.ToBase64String(wav);
            SttAttempt lastErr = null;
            bool gotEmpty = false;

            // Hedge the two dedicated transcription models: whichever answers
            // first with actual words wins, so one slow or overloaded model
            // cannot stall voice input for many seconds.
            string[] hedgeModels = new string[] { FastModel, FallbackModel };
            var pending = new List<Task<SttAttempt>>();
            foreach (string hm in hedgeModels)
            {
                string model = hm;
                pending.Add(Task.Run(delegate { return AttemptTranscription(model, b64, key, _sttTimeoutMs, false); }));
            }
            var hedgeClock = System.Diagnostics.Stopwatch.StartNew();
            while (pending.Count > 0)
            {
                long left = (_sttTimeoutMs - 500) - hedgeClock.ElapsedMilliseconds;
                if (left <= 0)
                {
                    Log("cloud stt hedge timed out waiting for " + pending.Count + " model(s)");
                    break;
                }
                int idx = Task.WaitAny(pending.ToArray(), (int)left);
                if (idx < 0 || idx >= pending.Count)
                {
                    Log("cloud stt hedge timed out waiting for " + pending.Count + " model(s)");
                    break;
                }
                Task<SttAttempt> doneTask = pending[idx];
                pending.RemoveAt(idx);
                SttAttempt a;
                try { a = doneTask.Result; }
                catch (Exception ex) { a = MakeError("hedge", ex.GetType().Name + ": " + ex.Message, 0, false); }
                LogAttempt(a);
                if (a.Error == null)
                {
                    string text = CleanTranscript(a.Text);
                    if (!AnswerIsEmpty(text))
                    {
                        EmitSttText(gen, text);
                        return;
                    }
                    gotEmpty = true; // wait for the other hedged model before calling it silence
                }
                else if (a.Auth)
                {
                    HandleCloudKeyRejection(wav, gen, key, a);
                    return;
                }
                else
                {
                    lastErr = a;
                }
            }

            // Last resort: the general flash-lite models with minimal thinking,
            // hedged in parallel so a connection failure or 429 waits once, not
            // twice in a row (the old sequential path could add 18 s of delay).
            string[] backups = new string[] { BackupModel, BackupModel2 };
            int backupTimeout = Math.Max(2000, Math.Min(_sttTimeoutMs, 7000));
            var backupTasks = new List<Task<SttAttempt>>();
            foreach (string bm in backups)
            {
                string backup = bm;
                backupTasks.Add(Task.Run(delegate { return AttemptTranscription(backup, b64, key, backupTimeout, true); }));
            }
            var backupClock = System.Diagnostics.Stopwatch.StartNew();
            while (backupTasks.Count > 0)
            {
                long left = (backupTimeout + 300) - backupClock.ElapsedMilliseconds;
                if (left <= 0)
                {
                    Log("cloud stt backup timed out waiting for " + backupTasks.Count + " model(s)");
                    break;
                }
                int idx = Task.WaitAny(backupTasks.ToArray(), (int)left);
                if (idx < 0 || idx >= backupTasks.Count)
                {
                    Log("cloud stt backup timed out waiting for " + backupTasks.Count + " model(s)");
                    break;
                }
                Task<SttAttempt> doneTask = backupTasks[idx];
                backupTasks.RemoveAt(idx);
                SttAttempt a;
                try { a = doneTask.Result; }
                catch (Exception ex) { a = MakeError("backup", ex.GetType().Name + ": " + ex.Message, 0, false); }
                LogAttempt(a);
                if (a.Error == null)
                {
                    string text = CleanTranscript(a.Text);
                    if (!AnswerIsEmpty(text))
                    {
                        EmitSttText(gen, text);
                        return;
                    }
                    gotEmpty = true;
                    continue;
                }
                if (a.Auth)
                {
                    HandleCloudKeyRejection(wav, gen, key, a);
                    return;
                }
                lastErr = a;
            }

            if (gotEmpty)
            {
                FinishCloudFailure(wav, gen, "Didn't catch any speech. Try speaking again.");
                return;
            }
            FinishCloudFailure(wav, gen, "Voice transcription failed: " + (lastErr != null ? DescribeAttemptError(lastErr) : "unknown error"));
        }

        private string RequestTranscription(string model, string b64, string key, int timeoutMs, bool fastOptions, SttAttempt info)
        {
            var parts = new object[]
            {
                new Dictionary<string, object> { { "text", Prompt } },
                new Dictionary<string, object> { { "inline_data", new Dictionary<string, object> { { "mime_type", "audio/wav" }, { "data", b64 } } } }
            };
            var gen = new Dictionary<string, object>
            {
                { "temperature", 0.0 },
                { "maxOutputTokens", 128 }
            };
            // Gemini 3.x flash models think unless told otherwise; "minimal" is the
            // lowest-latency setting. Dedicated transcribe models take no thinking config.
            if (fastOptions) gen["thinkingConfig"] = new Dictionary<string, object> { { "thinkingLevel", "minimal" } };
            var payload = new Dictionary<string, object>
            {
                { "contents", new object[] { new Dictionary<string, object> { { "role", "user" }, { "parts", parts } } } },
                { "generationConfig", gen }
            };
            string url = "https://generativelanguage.googleapis.com/v1beta/models/" + model + ":streamGenerateContent?alt=sse";
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Accept = "text/event-stream";
            req.Headers["x-goog-api-key"] = key;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = true;
            req.Proxy = null;
            req.ServicePoint.Expect100Continue = false;
            byte[] body = Encoding.UTF8.GetBytes(_json.Serialize(payload));
            req.ContentLength = body.Length;
            using (Stream rs = req.GetRequestStream())
            {
                rs.Write(body, 0, body.Length);
            }
            StringBuilder sb = new StringBuilder();
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string line;
                bool gotFinish = false;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                    string payloadLine = line.Substring(5).Trim();
                    if (payloadLine.Length == 0 || payloadLine == "[DONE]") continue;
                    try
                    {
                        Dictionary<string, object> parsed = _json.Deserialize<Dictionary<string, object>>(payloadLine);
                        ExtractPartText(parsed, sb);
                        if (info != null) ReadUsage(parsed, info);
                        if (HasFinishReason(parsed)) { gotFinish = true; break; }
                    }
                    catch { }
                }
                if (!gotFinish)
                {
                    // Stream ended cleanly with the last tokens already read.
                }
            }
            return sb.ToString();
        }

        private static void ReadUsage(Dictionary<string, object> parsed, SttAttempt info)
        {
            if (parsed == null || !parsed.ContainsKey("usageMetadata")) return;
            var u = parsed["usageMetadata"] as Dictionary<string, object>;
            if (u == null) return;
            try
            {
                if (u.ContainsKey("promptTokenCount") && u["promptTokenCount"] != null) info.PromptTokens = Convert.ToInt32(u["promptTokenCount"]);
                if (u.ContainsKey("candidatesTokenCount") && u["candidatesTokenCount"] != null) info.OutputTokens = Convert.ToInt32(u["candidatesTokenCount"]);
                if (u.ContainsKey("totalTokenCount") && u["totalTokenCount"] != null) info.TotalTokens = Convert.ToInt32(u["totalTokenCount"]);
                var details = u.ContainsKey("promptTokensDetails") ? u["promptTokensDetails"] as IList : null;
                if (details != null)
                {
                    foreach (object o in details)
                    {
                        var d = o as Dictionary<string, object>;
                        if (d == null) continue;
                        if (Convert.ToString(d.ContainsKey("modality") ? d["modality"] : "") == "AUDIO" && d.ContainsKey("tokenCount") && d["tokenCount"] != null)
                            info.AudioTokens = Convert.ToInt32(d["tokenCount"]);
                    }
                }
            }
            catch { }
        }

        private static void ExtractPartText(Dictionary<string, object> parsed, StringBuilder sb)
        {
            if (parsed == null || !parsed.ContainsKey("candidates")) return;
            // JavaScriptSerializer gives JSON arrays as object[] (not ArrayList);
            // IList handles both that and any ArrayList shape.
            var cands = parsed["candidates"] as IList;
            if (cands == null) return;
            foreach (object co in cands)
            {
                var c = co as Dictionary<string, object>;
                if (c == null || !c.ContainsKey("content")) continue;
                var content = c["content"] as Dictionary<string, object>;
                if (content == null || !content.ContainsKey("parts")) continue;
                var parts = content["parts"] as IList;
                if (parts == null) continue;
                foreach (object po in parts)
                {
                    var p = po as Dictionary<string, object>;
                    if (p == null || !p.ContainsKey("text")) continue;
                    if (p.ContainsKey("thought") && p["thought"] != null && Convert.ToBoolean(p["thought"])) continue;
                    sb.Append(Convert.ToString(p["text"]));
                }
            }
        }

        private static bool HasFinishReason(Dictionary<string, object> parsed)
        {
            if (parsed == null || !parsed.ContainsKey("candidates")) return false;
            var cands = parsed["candidates"] as IList;
            if (cands == null) return false;
            foreach (object co in cands)
            {
                var c = co as Dictionary<string, object>;
                if (c != null && c.ContainsKey("finishReason") && c["finishReason"] != null && Convert.ToString(c["finishReason"]).Length > 0) return true;
            }
            return false;
        }

        /// <summary>Guard for the cloud reply shape: JavaScriptSerializer uses
        /// object[] for arrays, which once made every transcript come back empty.</summary>
        public static string ParseCloudReplyForTest(string json)
        {
            var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            var sb = new StringBuilder();
            ExtractPartText(parsed, sb);
            return sb.ToString();
        }

        private static string CleanTranscript(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length >= 2 && ((t.StartsWith("\"") && t.EndsWith("\"")) || (t.StartsWith("'") && t.EndsWith("'"))))
            {
                t = t.Substring(1, t.Length - 2).Trim();
            }
            return t;
        }

        private static string DescribeAttemptError(SttAttempt a)
        {
            int status = a.Status;
            if (status == 401 || status == 403) return "API key was rejected. Check GEMINI_API_KEY in Settings.";
            if (status == 429) return "Rate limited by Gemini. Try again in a moment.";
            if (status >= 500) return "Gemini is busy (HTTP " + status + "). Try again in a moment.";
            if (a.TimedOut) return "timed out reaching Gemini.";
            return string.IsNullOrEmpty(a.Error) ? "unknown error" : a.Error;
        }

        private static void Log(string msg)
        {
            try { BrainClient.LogLine("VOICE " + msg); } catch { }
        }

        private void EmitError(string msg)
        {
            Log("error: " + msg);
            var h = VoiceError;
            if (h != null) h(msg);
        }

        private void EmitStatus(string msg)
        {
            if (msg == _lastStatus) return;
            _lastStatus = msg;
            var h = VoiceStatus;
            if (h != null) h(msg);
        }

        private void EmitLevel(float level)
        {
            int now = Environment.TickCount;
            if (level > 0 && now - _lastLevelTick < 45) return;
            _lastLevelTick = now;
            var h = VoiceLevel;
            if (h != null) h(level);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { StopSpeaking(); } catch { }
            try { StopListening(false); } catch { }
            try { if (_synth != null) _synth.Dispose(); } catch { }
        }
    }
}
