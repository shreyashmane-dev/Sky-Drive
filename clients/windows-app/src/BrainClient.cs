using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FreefallWin
{
    public class ConfirmEventArgs : EventArgs
    {
        public string ConfirmId;
        public string Summary;
        public double CountdownSeconds;
    }

    public class GuiActionResult
    {
        public bool Ok;
        public int WinErr;
        public string Error;
        public string Note;
    }

    public class BrainClient : IDisposable
    {
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        private readonly CompanionOverlay _overlay;
        private readonly FreefallSettings _settings;
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private uint _frameSeq = 0;
        private Win32.CapturedScreen _lastFrame;
        private string _mode = "dry-run";
        private bool _useFakeFrame = false;
        public TaskCompletionSource<bool> _pendingConfirm;
        public IntPtr ConfirmForeground = IntPtr.Zero;
        private Win32.DisplayInfo _display;
        private int _taskFinished = 0;
        private string _sessionId = "";
        // Owner handshake: the brain must prove it holds the same random
        // token before this client trusts a single event from it (a rogue
        // loopback listener must not be able to feed us commands).
        private string _ownerToken;
        private string _ownerNonce;

        /// <summary>Model tokens this run consumed (from the brain's local runs log).</summary>
        public int TokensIn;
        public int TokensOut;
        /// <summary>Terminal error message from the server's `error` event, when the task failed.</summary>
        public string LastError { get; private set; }
        private bool _answered = false;
        // The app window the task is acting on, plus the last regular window
        // that was in front before our own popover took focus. Used to verify
        // foreground ownership right before every click/keystroke instead of
        // acting blindly on whatever window happens to be there.
        private IntPtr _actingHwnd = IntPtr.Zero;
        private string _actingName = "";
        private IntPtr _lastNonOwnFg = IntPtr.Zero;
        private string _lastNonOwnTitle = "";

        public event Action<string, string> StepAdded;      // (status, text)
        public event Action<string> StatusChanged;
        public event Action<string> SayReceived;
        public event Action<string> TaskEnded;
        public event Action<ConfirmEventArgs> ConfirmRequested;

        public BrainClient(CompanionOverlay overlay, FreefallSettings settings)
        {
            _overlay = overlay;
            _settings = settings;
        }

        public async Task RunAsync(string wsUrl, string mode, string taskText, bool driveConsent, CancellationToken externalToken, bool useFakeFrame = false, string ownerToken = null)
        {
            _mode = mode;
            _useFakeFrame = useFakeFrame;
            LastError = null;
            _ownerToken = null;
            _ownerNonce = null;
            Interlocked.Exchange(ref _taskFinished, 0);
            _answered = false;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            CancellationToken ct = _cts.Token;
            _ws = new ClientWebSocket();
            Task captureLoop = null;

            try
            {
            NotifyStatus("Connecting...");
            _overlay.SetState(CompanionState.Thinking, "Connecting");
            await _ws.ConnectAsync(new Uri(wsUrl), ct);

            // Capture the display the user is working on (under the pointer), like
            // the Mac app. All monitors are described so coordinates map correctly
            // on multi-monitor setups; the active one is listed first.
            List<Win32.DisplayInfo> allDisplays = Win32.AllDisplays();
            _display = Win32.CursorDisplay();
            var ordered = new List<Win32.DisplayInfo>();
            ordered.Add(_display);
            foreach (Win32.DisplayInfo d in allDisplays)
            {
                if (d.Id != _display.Id) ordered.Add(d);
            }
            var displayList = new List<object>();
            foreach (Win32.DisplayInfo d in ordered)
            {
                displayList.Add(new Dictionary<string, object>
                {
                    { "id", d.Id },
                    { "width_pt", d.Bounds.Width },
                    { "height_pt", d.Bounds.Height },
                    { "scale", 1.0 },
                    { "origin", new object[] { d.Bounds.Left, d.Bounds.Top } }
                });
            }
            var modes = mode == "drive" ? new string[] { "dry-run", "guide", "drive" } : new string[] { "dry-run", "guide" };
            var createData = new Dictionary<string, object>
            {
                { "client", "SkydropWindowsWPF/0.4" },
                { "platform", "windows" },
                { "capture", "screen" },
                { "displays", displayList.ToArray() },
                { "modes", modes },
                { "mode", mode },
                { "input_backend", mode },
                { "confirmations", _settings.Confirmations && !WaivesPermission(taskText) },
                { "drive_consent", driveConsent },
                { "capabilities", new string[] { } }
            };
            if (!string.IsNullOrEmpty(ownerToken) && ownerToken.Length >= 32)
            {
                byte[] nBytes = new byte[24];
                using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
                {
                    rng.GetBytes(nBytes);
                }
                string nonce = BitConverter.ToString(nBytes).Replace("-", "").ToLowerInvariant();
                string proof = ComputeHmacSha256Hex(ownerToken, "freefall owner app\n" + nonce);
                _ownerToken = ownerToken;
                _ownerNonce = nonce;
                createData["owner_nonce"] = nonce;
                createData["owner_proof"] = proof;
            }
            await SendJsonAsync("session.create", createData, ct);
            try
            {
                string memoryContext = HistoryStore.MemoryContext();
                if (!String.IsNullOrEmpty(memoryContext))
                {
                    await SendJsonAsync("memory.set", new Dictionary<string, object>
                    {
                        { "text", memoryContext }
                    }, ct);
                }
            }
            catch { }

            // The popover (and our full-screen click-through drop overlay)
            // belong to Skydrop; while our process owns the foreground,
            // Windows suppresses auto-hidden taskbar reveal. Hand focus back
            // to the app the user was working in before the task so Start can
            // be clicked and keystrokes/actions target the right window.
            try
            {
                IntPtr prev = Win32.TopAppWindow();
                if (prev != IntPtr.Zero)
                {
                    _lastNonOwnFg = prev;
                    _lastNonOwnTitle = Win32.GetWindowTitle(prev);
                    if (Win32.GetForegroundHwnd() != prev)
                    {
                        Win32.RestoreForeground(prev);
                        await Task.Delay(160, ct);
                    }
                    LogCmd("initial target: hwnd=" + prev + " title=" + Shorten(_lastNonOwnTitle, 50)
                        + " fg=" + Win32.GetForegroundProcessName() + "/" + Shorten(Win32.GetForegroundWindowTitle(), 40));
                }
            }
            catch { }

            // Start frame capture loop
            NotifyStatus("Capturing screen...");
            await CaptureAndSendFrameAsync(ct);
            await SendJsonAsync("input.text.append", new Dictionary<string, object> { { "text", taskText } }, ct);
            NotifyStatus("Thinking...");
            _overlay.SetState(CompanionState.Thinking, "Thinking");

            captureLoop = Task.Run(async delegate
            {
                int delayMs = (int)Math.Max(120, Math.Round(1000.0 / Math.Max(0.5, _settings.Fps)));
                while (!ct.IsCancellationRequested && _ws != null && _ws.State == WebSocketState.Open)
                {
                    try { await Task.Delay(delayMs, ct); }
                    catch (OperationCanceledException) { break; }
                    try { await CaptureAndSendFrameAsync(ct); }
                    catch (OperationCanceledException) { break; }
                    catch (Exception ex) { LogLine("ERR capture loop: " + ex.GetType().Name + ": " + ex.Message); }
                }
            }, ct);

            try
            {
                await ReceiveLoopAsync(ct);
            }
            finally
            {
                try { if (_cts != null) _cts.Cancel(); } catch { }
            }
            if (captureLoop != null) { try { await captureLoop; } catch { } }
            }
            catch (OperationCanceledException)
            {
                _overlay.SetState(CompanionState.Paused, "Stopped");
            }
            catch (WebSocketException)
            {
                // Aborting the socket to stop or finish surfaces as a WebSocket
                // error; that is an expected cancellation, not a task failure.
                if (ct.IsCancellationRequested || Volatile.Read(ref _taskFinished) == 1)
                    _overlay.SetState(CompanionState.Paused, "Stopped");
                else
                    throw;
            }
            catch (ObjectDisposedException)
            {
                if (!ct.IsCancellationRequested && Volatile.Read(ref _taskFinished) != 1) throw;
            }
            finally
            {
                try { if (_ws != null) _ws.Abort(); } catch { }
                try { if (_ws != null) _ws.Dispose(); } catch { }
            }
        }

        private async Task ReplyConfirmLaterAsync(string cid, TaskCompletionSource<bool> tcs, double countdown, CancellationToken ct)
        {
            bool approved = false;
            bool answered = false;
            try
            {
                Task completed = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(Math.Max(5, countdown - 2.0)), ct));
                answered = completed == tcs.Task;
                approved = answered && tcs.Task.Result;
            }
            catch { }
            if (object.ReferenceEquals(_pendingConfirm, tcs)) _pendingConfirm = null;
            try
            {
                // timed_out: nobody clicked Allow/Deny before the countdown.
                // The brain treats that as "unanswered" and lets the planner
                // retry; only an explicit Deny (answered, approved false)
                // stops the task.
                await SendJsonAsync("confirm.reply", new Dictionary<string, object> { { "confirm_id", cid }, { "approved", approved }, { "timed_out", !answered } }, ct);
            }
            catch { }
        }

        public void ReplyConfirm(bool approved)
        {
            var tcs = _pendingConfirm;
            if (tcs != null) tcs.TrySetResult(approved);
        }

        public void Stop()
        {
            try { if (_cts != null) _cts.Cancel(); } catch { }
            // Cancellation tokens on .NET Framework's ClientWebSocket do not
            // reliably wake a pending ReceiveAsync; aborting the socket does.
            try { if (_ws != null) _ws.Abort(); } catch { }
        }

        private async Task CaptureAndSendFrameAsync(CancellationToken ct)
        {
            Win32.CapturedScreen shot;
            if (_useFakeFrame)
            {
                byte[] jpg;
                using (var bmp = new System.Drawing.Bitmap(1280, 720, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                using (var ms = new MemoryStream())
                {
                    g.Clear(System.Drawing.Color.FromArgb(24, 26, 31));
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    jpg = ms.ToArray();
                }
                shot = new Win32.CapturedScreen { Jpeg = jpg, FrameWidth = 1280, FrameHeight = 720, ScreenLeft = 0, ScreenTop = 0, ScreenWidth = 1280, ScreenHeight = 720 };
            }
            else
            {
                // Always capture the monitor under the pointer, so the brain sees
                // the live screen the user is working on (and follows the cursor
                // if it moves to another monitor mid-task).
                Win32.DisplayInfo cur = Win32.CursorDisplay();
                if (_display == null || cur.Id != _display.Id) _display = cur;
                System.Drawing.Rectangle bounds = _display.Bounds;
                shot = Win32.CaptureJpeg(bounds, _settings.MaxEdge, _settings.JpegQuality);
            }
            _lastFrame = shot;
            try
            {
                IntPtr fgNow = Win32.GetForegroundHwnd();
                if (fgNow != IntPtr.Zero && !Win32.IsOwnProcessWindow(fgNow)
                    && !Win32.IsDesktopWindow(fgNow) && !IsStartSearchSurface(fgNow))
                {
                    _lastNonOwnFg = fgNow;
                    _lastNonOwnTitle = Win32.GetWindowTitle(fgNow);
                }
            }
            catch { }
            uint seq = ++_frameSeq;
            double ts = _clock.Elapsed.TotalSeconds;

            byte[] packet = new byte[13 + shot.Jpeg.Length];
            packet[0] = 1; // screen_frame
            WriteBigEndianDouble(packet, 1, ts);
            WriteBigEndianUInt32(packet, 9, seq);
            Buffer.BlockCopy(shot.Jpeg, 0, packet, 13, shot.Jpeg.Length);

            await _sendLock.WaitAsync(ct);
            try
            {
                if (_ws.State != WebSocketState.Open) return;
                await _ws.SendAsync(new ArraySegment<byte>(packet), WebSocketMessageType.Binary, true, ct);
            }
            finally { _sendLock.Release(); }

            await SendJsonAsync("media.frame.meta", new Dictionary<string, object>
            {
                { "seq", seq },
                { "width", shot.FrameWidth },
                { "height", shot.FrameHeight },
                { "display", _display != null ? _display.Id : 1 },
                { "scale", 1.0 },
                { "changed_rect", new object[0] },
                { "captured", ts }
            }, ct);
        }

        private async Task SendJsonAsync(string type, Dictionary<string, object> data, CancellationToken ct)
        {
            var envelope = new Dictionary<string, object>
            {
                { "type", type },
                { "data", data }
            };
            byte[] bytes = Encoding.UTF8.GetBytes(_json.Serialize(envelope));
            await _sendLock.WaitAsync(ct);
            try
            {
                if (_ws == null || _ws.State != WebSocketState.Open) return;
                await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
            finally { _sendLock.Release(); }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            byte[] buffer = new byte[64 * 1024];
            MemoryStream msg = new MemoryStream();
            while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                WebSocketReceiveResult r;
                try
                {
                    r = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (WebSocketException)
                {
                    // A stop/finish aborts the socket, which surfaces as a
                    // WebSocketException on .NET Framework; treat it as clean exit.
                    if (ct.IsCancellationRequested || Volatile.Read(ref _taskFinished) == 1) break;
                    throw;
                }
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    LogLine("WS closed by brain: " + r.CloseStatus + " " + r.CloseStatusDescription);
                    if (!ct.IsCancellationRequested && Volatile.Read(ref _taskFinished) != 1)
                        throw new InvalidOperationException("The brain closed the connection before the task finished");
                    break;
                }
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    if (r.EndOfMessage) msg.SetLength(0);
                    continue;
                }
                msg.Write(buffer, 0, r.Count);
                if (!r.EndOfMessage) continue;
                string text = Encoding.UTF8.GetString(msg.ToArray());
                msg.SetLength(0);
                await HandleEnvelopeAsync(text, ct);
                // task.updated done/stopped is the last message this run needs.
                // Leaving the loop explicitly avoids waiting on a silent socket.
                if (Volatile.Read(ref _taskFinished) == 1) break;
            }
            if (!ct.IsCancellationRequested && Volatile.Read(ref _taskFinished) != 1)
            {
                LogLine("WS loop ended: state=" + (_ws != null ? _ws.State.ToString() : "null")
                    + " finished=" + Volatile.Read(ref _taskFinished));
                throw new InvalidOperationException("Lost connection to the brain before the task finished");
            }
        }

        private async Task HandleEnvelopeAsync(string raw, CancellationToken ct)
        {
            Dictionary<string, object> env = _json.Deserialize<Dictionary<string, object>>(raw);
            if (env == null || !env.ContainsKey("type")) return;
            string type = Convert.ToString(env["type"]);
            // Log only the event type. The raw envelope carries task text,
            // typed text, answers and provider messages; the local log must
            // not keep spoken or typed secrets in plain text.
            if (type != "media.frame.meta") LogLine("EV " + type);
            Dictionary<string, object> data = env.ContainsKey("data") ? env["data"] as Dictionary<string, object> : null;
            if (data == null) data = new Dictionary<string, object>();

            if (type == "session.created")
            {
                if (!string.IsNullOrEmpty(_ownerToken))
                {
                    string presented = data.ContainsKey("owner_proof") ? Convert.ToString(data["owner_proof"]) : "";
                    string expected = ComputeHmacSha256Hex(_ownerToken, "freefall owner brain\n" + (_ownerNonce ?? ""));
                    if (!FixedTimeEqualsHex(presented, expected))
                        throw new InvalidOperationException("The connected service did not prove it is the Skydrop brain this app started.");
                }
                string prov = data.ContainsKey("provider") ? Convert.ToString(data["provider"]) : "";
                _sessionId = data.ContainsKey("session") ? Convert.ToString(data["session"]) : "";
                NotifyStatus("Connected (" + prov + ")");
            }
            else if (type == "computer.label.updated")
            {
                string label = data.ContainsKey("label") ? Convert.ToString(data["label"]) : "";
                // "Listening" is the brain's idle label after a task finishes;
                // the popover shows Done/Stopped itself, so don't overwrite it.
                if (label.Equals("Thinking", StringComparison.OrdinalIgnoreCase))
                {
                    NotifyStatus("Thinking");
                    _overlay.SetState(CompanionState.Thinking, "Thinking");
                }
                else if (label.Equals("Working", StringComparison.OrdinalIgnoreCase))
                {
                    NotifyStatus("Working");
                    _overlay.SetState(CompanionState.Working, "Working");
                }
                else if (label.Equals("Paused", StringComparison.OrdinalIgnoreCase))
                {
                    NotifyStatus("Paused");
                    _overlay.SetState(CompanionState.Paused, "Paused");
                }
                else if (label.IndexOf("Waiting", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    NotifyStatus(label);
                    _overlay.SetState(CompanionState.Paused, label);
                }
                else if (label.Equals("Error", StringComparison.OrdinalIgnoreCase))
                {
                    NotifyStatus("Error");
                    _overlay.SetState(CompanionState.Error, "Error");
                }
            }
            else if (type == "computer.safety.started")
            {
                Dictionary<string, object> target = data.ContainsKey("target") ? data["target"] as Dictionary<string, object> : null;
                if (target != null)
                {
                    double sx, sy;
                    MapTarget(target, out sx, out sy);
                    _overlay.SetState(CompanionState.Working, "Checking");
                    _overlay.FlyToScreenPixel(sx, sy, "Checking", false);
                }
            }
            else if (type == "computer.commands")
            {
                object cmdsObj;
                if (!data.TryGetValue("cmds", out cmdsObj)) return;
                var cmds = cmdsObj as System.Collections.ArrayList;
                if (cmds == null) return;
                var results = new List<object>();
                foreach (object item in cmds)
                {
                    var cmd = item as Dictionary<string, object>;
                    if (cmd == null) continue;
                    string cmdId = Convert.ToString(cmd["cmd_id"]);
                    string line = Convert.ToString(cmd["line"]);
                    Dictionary<string, object> target = cmd.ContainsKey("target") ? cmd["target"] as Dictionary<string, object> : null;
                    string verb = ((line ?? "").Trim().Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries).Length > 0)
                        ? (line ?? "").Trim().Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant() : "";
                    if (verb == "wait")
                    {
                        int ms = ParseWaitMs(line);
                        try { await Task.Delay(ms, ct); } catch (OperationCanceledException) { }
                    }
                    LogCmd("begin line=" + RedactLine(line));
                    Dictionary<string, object> res = await ExecuteCommand(cmdId, line, target, ct);
                    results.Add(res);
                }
                await SendJsonAsync("computer.command.results", new Dictionary<string, object> { { "results", results } }, ct);
                // Send a fresh frame right away so the brain does not have to wait
                // for the next capture tick to observe the effect of an action.
                if (!ct.IsCancellationRequested)
                {
                    try { await CaptureAndSendFrameAsync(ct); }
                    catch (OperationCanceledException) { }
                    catch { }
                }
            }
            else if (type == "confirm.request")
            {
                string cid = Convert.ToString(data["confirm_id"]);
                string summary = Convert.ToString(data["summary"]);
                double countdown = data.ContainsKey("countdown_s") ? Convert.ToDouble(data["countdown_s"]) : 60.0;
                _overlay.SetState(CompanionState.Paused, "Waiting for you");
                var tcs = new TaskCompletionSource<bool>();
                _pendingConfirm = tcs;
                ConfirmForeground = Win32.GetForegroundHwnd();
                var handler = ConfirmRequested;
                if (handler != null)
                {
                    handler(new ConfirmEventArgs { ConfirmId = cid, Summary = summary, CountdownSeconds = countdown });
                }
                // Wait for the user off the receive loop. Blocking here stopped
                // reading the socket, so the brain's keepalive ping timed out and
                // it dropped the connection before the confirmation could arrive.
                Task replyTask = ReplyConfirmLaterAsync(cid, tcs, countdown, ct);
            }
            else if (type == "say")
            {
                string txt = data.ContainsKey("text") ? Convert.ToString(data["text"]) : "";
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    _answered = true;
                    _overlay.ShowAnswer(txt);
                    var h = SayReceived;
                    if (h != null) h(txt);
                    AddStep("done", txt);
                }
            }
            else if (type == "ink.draw")
            {
                string shape = data.ContainsKey("shape") ? Convert.ToString(data["shape"]) : "";
                var p = data.ContainsKey("params") ? data["params"] as Dictionary<string, object> : null;
                if (shape == "clear")
                {
                    _overlay.ClearMarks();
                }
                else if (p != null && (shape == "rect" || shape == "circle"))
                {
                    double fx = p.ContainsKey("x") ? Convert.ToDouble(p["x"], CultureInfo.InvariantCulture) : 0;
                    double fy = p.ContainsKey("y") ? Convert.ToDouble(p["y"], CultureInfo.InvariantCulture) : 0;
                    double fw = shape == "circle"
                        ? (p.ContainsKey("r") ? Convert.ToDouble(p["r"], CultureInfo.InvariantCulture) * 2 : 60)
                        : (p.ContainsKey("w") ? Convert.ToDouble(p["w"], CultureInfo.InvariantCulture) : 80);
                    double fh = shape == "circle" ? fw : (p.ContainsKey("h") ? Convert.ToDouble(p["h"], CultureInfo.InvariantCulture) : 40);
                    double sx, sy;
                    MapPoint(fx, fy, out sx, out sy);
                    double sxScale = _lastFrame != null && _lastFrame.FrameWidth > 0 ? (double)_lastFrame.ScreenWidth / _lastFrame.FrameWidth : 1.0;
                    double syScale = _lastFrame != null && _lastFrame.FrameHeight > 0 ? (double)_lastFrame.ScreenHeight / _lastFrame.FrameHeight : 1.0;
                    _overlay.ShowHighlightScreenPixel(sx, sy, fw * sxScale, fh * syScale);
                    _overlay.FlyToScreenPixel(sx + (fw * sxScale) / 2, sy + (fh * syScale) / 2, "", false);
                }
                else if (p != null && shape == "text" && p.ContainsKey("text"))
                {
                    _overlay.ShowAnswer(Convert.ToString(p["text"]));
                }
            }
            else if (type == "computer.progress")
            {
                string msg = data.ContainsKey("message") ? Convert.ToString(data["message"]) : "";
                if (!string.IsNullOrWhiteSpace(msg))
                {
                    NotifyStatus(msg);
                    _overlay.SetState(CompanionState.Working, Shorten(msg, 22));
                }
            }
            else if (type == "task.updated")
            {
                string st = data.ContainsKey("state") ? Convert.ToString(data["state"]) : "";
                if (st == "done" || st == "stopped")
                {
                    if (Interlocked.CompareExchange(ref _taskFinished, 1, 0) != 0) return;
                    ReadRunTokens();
                    if (st == "done")
                    {
                        _overlay.SetState(CompanionState.Done, "Done");
                        NotifyStatus("Done");
                        var h = TaskEnded;
                        if (h != null) h("done");
                    }
                    else
                    {
                        _overlay.SetState(CompanionState.Paused, "Stopped");
                        bool failed = !string.IsNullOrEmpty(LastError);
                        NotifyStatus(failed ? "Error" : "Stopped");
                        var h = TaskEnded;
                        if (h != null) h(failed ? "error" : "stopped");
                    }
                    // ReceiveLoopAsync sees _taskFinished and exits promptly; the
                    // RunAsync finally block cancels capture and disposes the socket.
                }
            }
            else if (type == "error")
            {
                string msg = data.ContainsKey("message") ? Convert.ToString(data["message"]) : "Unknown error";
                LastError = msg;
                LogLine("ERR server: " + msg);
                _overlay.SetState(CompanionState.Error, msg);
                AddStep("error", msg);
                NotifyStatus("Error");
            }
        }

        /// <summary>Sums this session's turn_done token usage from the brain's
        /// local runs log (~/.freefall/runs/&lt;session&gt;.jsonl, written when
        /// the app starts the brain with --runs-dir). Nothing leaves the PC.</summary>
        private void ReadRunTokens()
        {
            try
            {
                if (string.IsNullOrEmpty(_sessionId)) return;
                string path = Path.Combine(HistoryStore.DataDir, "runs", _sessionId + ".jsonl");
                if (!File.Exists(path)) return;
                int tin = 0, tout = 0;
                // The brain keeps this log open for appending: read it with a
                // shared handle instead of File.ReadLines (which would fail).
                string[] lines;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs))
                {
                    var buf = new List<string>();
                    string ln;
                    while ((ln = sr.ReadLine()) != null) buf.Add(ln);
                    lines = buf.ToArray();
                }
                foreach (string line in lines)
                {
                    if (line.IndexOf("\"turn_done\"", StringComparison.Ordinal) < 0) continue;
                    try
                    {
                        var rec = _json.Deserialize<Dictionary<string, object>>(line);
                        if (rec == null) continue;
                        if (rec.ContainsKey("input_tokens") && rec["input_tokens"] != null)
                            tin += Convert.ToInt32(rec["input_tokens"], CultureInfo.InvariantCulture);
                        if (rec.ContainsKey("output_tokens") && rec["output_tokens"] != null)
                            tout += Convert.ToInt32(rec["output_tokens"], CultureInfo.InvariantCulture);
                    }
                    catch { }
                }
                TokensIn = tin;
                TokensOut = tout;
                LogLine("tokens session=" + _sessionId + " in=" + tin + " out=" + tout
                    + " stt=" + VoiceService.SttTokensTotal);
            }
            catch (Exception ex)
            {
                LogLine("tokens read failed: " + ex.Message);
            }
        }

        public static void LogLine(string msg)
        {
            try
            {
                Directory.CreateDirectory(HistoryStore.DataDir);
                File.AppendAllText(
                    Path.Combine(HistoryStore.DataDir, "win-app.log"),
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + msg + Environment.NewLine);
            }
            catch { }
        }

        private static string RedactLine(string line)
        {
            string trimmed = (line ?? "").Trim();
            string[] parts = trimmed.Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
            if (verb != "type" && verb != "el_type") return Shorten(trimmed, 200);
            // Typed text can be a password, card number or private message:
            // keep the verb (and target index) only, never the text itself.
            string rest = parts.Length > 1 ? parts[1] : "";
            int quote = rest.IndexOf('"');
            string target = quote >= 0 ? rest.Substring(0, quote).Trim() : "";
            return verb + (target.Length > 0 ? " " + target : "") + " \"<redacted>\"";
        }

        private static void LogCmd(string msg)
        {
            try
            {
                Directory.CreateDirectory(HistoryStore.DataDir);
                File.AppendAllText(
                    Path.Combine(HistoryStore.DataDir, "win-app.log"),
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] CMD " + msg + Environment.NewLine);
            }
            catch { }
        }

        private async Task<Dictionary<string, object>> ExecuteCommand(string cmdId, string line, Dictionary<string, object> target, CancellationToken ct)
        {
            string trimmed = (line ?? "").Trim();
            string[] parts = trimmed.Split(new char[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "";
            string rest = parts.Length > 1 ? parts[1] : "";

            double sx = 0, sy = 0;
            bool hasTarget = false;
            if (target != null)
            {
                MapTarget(target, out sx, out sy);
                hasTarget = true;
            }

            string via = _mode == "dry-run" ? "dry-run" : (_mode == "guide" ? "overlay" : "hid-events");
            bool ok = true;
            string error = null;
            int winErr = 0;

            if (verb == "move" || verb == "point" || verb == "click" || verb == "doubleclick" || verb == "rclick"
                || verb == "drag" || verb == "type" || verb == "press" || verb == "key" || verb == "scroll"
                || verb == "highlight" || verb == "circle" || verb == "box")
            {
                // Lock into Working so the drop stays on task instead of flying
                // back to follow the pointer while it acts.
                string actLabel = "Working";
                if (verb == "move" || verb == "point") actLabel = "Moving pointer";
                else if (verb == "click" || verb == "doubleclick" || verb == "rclick") actLabel = "Clicking";
                else if (verb == "drag") actLabel = "Dragging";
                else if (verb == "type") actLabel = "Typing";
                else if (verb == "press" || verb == "key") actLabel = "Pressing " + Shorten(rest, 14);
                else if (verb == "scroll") actLabel = "Scrolling";
                else if (verb == "highlight" || verb == "circle" || verb == "box") actLabel = "Highlighting";
                NotifyStatus(actLabel);
                _overlay.SetState(CompanionState.Working, actLabel);
            }

            bool drive = _mode == "drive";

            if (verb == "move" || verb == "point")
            {
                if (hasTarget)
                {
                    await _overlay.FlyToScreenPixelAsync(sx, sy, verb == "point" ? "Look here" : "Move", false, drive);
                }
                AddStep(ok ? "done" : "error", (ok ? "" : "[err " + winErr + "] ") + "Pointed at (" + Math.Round(sx) + ", " + Math.Round(sy) + ")");
                via = drive ? "hid-events" : "overlay";
            }
            else if (verb == "click" || verb == "doubleclick" || verb == "rclick")
            {
                if (!hasTarget) TryParseCoords(rest, out sx, out sy, out hasTarget);
                string btn = verb == "rclick" || rest.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0 ? "right"
                    : (rest.IndexOf("middle", StringComparison.OrdinalIgnoreCase) >= 0 ? "middle" : "left");
                int cnt = verb == "doubleclick" || rest.IndexOf("double", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 1;
                if (hasTarget)
                {
                    await _overlay.FlyToScreenPixelAsync(sx, sy, btn == "right" ? "Right click" : (cnt == 2 ? "Double click" : "Click"), true, drive);
                }
                if (drive && hasTarget && !ct.IsCancellationRequested)
                {
                    // Verify the target window really owns this point right
                    // before clicking. If another app (for example a terminal)
                    // covered it, refocus the intended window instead of
                    // clicking blind into the wrong app.
                    string guardErr = null;
                    IntPtr ownAtPoint = IntPtr.Zero;
                    bool ownWasThrough = false;
                    IntPtr under = Win32.RootWindowAtPoint((int)Math.Round(sx), (int)Math.Round(sy));
                    if (under != IntPtr.Zero && Win32.IsOwnProcessWindow(under))
                    {
                        // Our capture excludes Skydrop's own windows, so a click
                        // aimed there must fall through to the app behind.
                        ownAtPoint = under;
                        ownWasThrough = (Win32.GetWindowLong(ownAtPoint, Win32.GWL_EXSTYLE) & Win32.WS_EX_TRANSPARENT) != 0;
                        if (!ownWasThrough) Win32.SetHwndClickThrough(ownAtPoint, true);
                        await Task.Delay(60, ct);
                        under = Win32.RootWindowAtPoint((int)Math.Round(sx), (int)Math.Round(sy));
                    }
                    try
                    {
                        string targetLabel;
                        IntPtr actTarget = ResolveActingTarget(out targetLabel);
                        bool insideTarget = false;
                        int tl, tt, tw, th;
                        if (actTarget != IntPtr.Zero && Win32.TryGetWindowRect(actTarget, out tl, out tt, out tw, out th))
                        {
                            insideTarget = sx >= tl - 6 && sx <= tl + tw + 6 && sy >= tt - 6 && sy <= tt + th + 6;
                        }
                        if (actTarget != IntPtr.Zero && insideTarget)
                        {
                            guardErr = await EnsureForegroundAsync(actTarget, targetLabel, ct);
                            if (guardErr != null)
                            {
                                ok = false;
                                error = guardErr;
                            }
                            else
                            {
                                _actingHwnd = actTarget;
                                IntPtr underNow = Win32.RootWindowAtPoint((int)Math.Round(sx), (int)Math.Round(sy));
                                if (underNow != IntPtr.Zero && !Win32.IsOwnProcessWindow(underNow) && !Win32.IsDesktopWindow(underNow))
                                {
                                    IntPtr underRoot = Win32.GetRootWindow(underNow);
                                    if (underRoot != actTarget && underRoot != Win32.GetRootWindow(actTarget))
                                    {
                                        ok = false;
                                        error = "target_occluded";
                                        AddStep("error", "Target window is covered by another app — not clicking blind");
                                    }
                                }
                            }
                        }
                        else if (under != IntPtr.Zero && !Win32.IsOwnProcessWindow(under) && !Win32.IsDesktopWindow(under)
                            && !IsStartSearchSurface(under) && !IsShellBarWindow(under))
                        {
                            // Clicking a different visible app window: bring it
                            // to the front first so the click cannot land on a
                            // third window that sits above it.
                            IntPtr curFg = Win32.GetForegroundHwnd();
                            if (curFg != under && Win32.GetRootWindow(curFg) != under)
                            {
                                NotifyStatus("Focusing " + Shorten(Win32.GetWindowTitle(under), 14));
                                Win32.RestoreForeground(under);
                                await Task.Delay(200, ct);
                            }
                            _actingHwnd = under;
                            _actingName = Win32.GetWindowTitle(under);
                        }
                        if (ok)
                        {
                            // Brief hover settle after the hand lands before clicking.
                            Thread.Sleep(40);
                            ok = Win32.ClickMouseHere(btn, cnt, out winErr);
                            if (!ok) error = "input_blocked_" + winErr;
                        }
                    }
                    finally
                    {
                        if (ownAtPoint != IntPtr.Zero && !ownWasThrough) Win32.SetHwndClickThrough(ownAtPoint, false);
                    }
                }
                AddStep(ok ? "done" : "error", (_mode == "dry-run" ? "[preview] " : (ok ? "" : "[err " + winErr + "] ")) + trimmed);
            }
            else if (verb == "highlight" || verb == "circle" || verb == "box")
            {
                double x, y, w, h;
                if (TryParseRect(rest, out x, out y, out w, out h))
                {
                    double rx, ry;
                    MapPoint(x, y, out rx, out ry);
                    double sxScale = _lastFrame != null && _lastFrame.FrameWidth > 0 ? (double)_lastFrame.ScreenWidth / _lastFrame.FrameWidth : 1.0;
                    double syScale = _lastFrame != null && _lastFrame.FrameHeight > 0 ? (double)_lastFrame.ScreenHeight / _lastFrame.FrameHeight : 1.0;
                    _overlay.ShowHighlightScreenPixel(rx, ry, w * sxScale, h * syScale);
                    await _overlay.FlyToScreenPixelAsync(rx + (w * sxScale) / 2, ry + (h * syScale) / 2, "Here", false, false);
                }
                via = "overlay";
                AddStep("done", trimmed);
            }
            else if (verb == "clear")
            {
                _overlay.ClearMarks();
                via = "overlay";
            }
            else if (verb == "type")
            {
                string toType = Unquote(rest);
                if (_mode == "drive" && !ct.IsCancellationRequested)
                {
                    string targetLabel;
                    IntPtr actTarget = ResolveActingTarget(out targetLabel);
                    string ferr = actTarget == IntPtr.Zero ? "no_target_window" : await EnsureForegroundAsync(actTarget, targetLabel, ct);
                    if (ferr != null)
                    {
                        ok = false; error = ferr;
                        AddStep("error", "Could not type: " + Shorten(ferr, 48));
                    }
                    else
                    {
                        _actingHwnd = actTarget;
                        bool calcTarget = LooksLikeCalculator(actTarget, targetLabel);
                        string label = calcTarget ? "Typing in Calculator" : "Typing";
                        NotifyStatus(label);
                        _overlay.SetState(CompanionState.Working, label);
                        ok = Win32.TypeUnicode(toType, delegate { return ct.IsCancellationRequested; }, out winErr);
                        if (!ok) error = "input_blocked_" + winErr;
                        AddStep(ok ? "done" : "error",
                            (ok ? "" : "[err " + winErr + "] ") + "Typed \"" + Shorten(toType, 32) + "\"" + (calcTarget ? " in Calculator" : ""));
                    }
                }
                else
                {
                    NotifyStatus("Typing (preview)");
                    AddStep(ok ? "done" : "error", (_mode == "dry-run" ? "[preview] " : "") + "Typed \"" + Shorten(toType, 32) + "\"");
                }
            }
            else if (verb == "press" || verb == "key")
            {
                string[] keys = rest.Replace("+", " ").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                string oneKey = rest.Trim().ToLowerInvariant();
                bool blockedWinKey = false;
                if (_mode == "drive" && !ct.IsCancellationRequested && keys.Length == 1
                    && (oneKey == "win" || oneKey == "windows" || oneKey == "cmd" || oneKey == "super" || oneKey == "meta"))
                {
                    // Opening apps must go through the Start button clicks in
                    // the open command, never the Windows key shortcut.
                    ok = false;
                    error = "use_open_app";
                    blockedWinKey = true;
                    AddStep("error", "Use open \"App name\" to click Start and open an app (Windows key is disabled in Drive)");
                }
                if (!blockedWinKey && _mode == "drive" && !ct.IsCancellationRequested)
                {
                    string targetLabel;
                    IntPtr actTarget = ResolveActingTarget(out targetLabel);
                    string ferr = actTarget == IntPtr.Zero ? "no_target_window" : await EnsureForegroundAsync(actTarget, targetLabel, ct);
                    if (ferr != null)
                    {
                        ok = false; error = ferr;
                        AddStep("error", "Could not press " + rest + ": " + Shorten(ferr, 44));
                    }
                    else
                    {
                        _actingHwnd = actTarget;
                        string label = "Pressing " + Shorten(rest, 14);
                        NotifyStatus(label);
                        _overlay.SetState(CompanionState.Working, label);
                        ok = Win32.PressCombo(keys, out winErr);
                        if (!ok) error = winErr != 0 ? ("input_blocked_" + winErr) : "bad_command";
                        bool calcCheck = ok && LooksLikeCalculator(actTarget, targetLabel) && (oneKey == "return" || oneKey == "enter");
                        if (calcCheck)
                        {
                            await Task.Delay(220, ct);
                            NotifyStatus("Checking Calculator result");
                            string disp = Uia.CalculatorDisplay();
                            if (disp != null && disp.IndexOf("Invalid", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                ok = false; error = "calculator_invalid_expression";
                                AddStep("error", "Calculator shows: " + Shorten(disp, 40));
                            }
                            else
                            {
                                AddStep("done", "Press " + rest + (disp != null ? " — Calculator shows " + Shorten(disp, 24) : ""));
                            }
                        }
                        else
                        {
                            AddStep(ok ? "done" : "error", (_mode == "dry-run" ? "[preview] " : (ok ? "" : "[err " + winErr + "] ")) + "Press " + rest);
                        }
                    }
                }
                else if (!blockedWinKey)
                {
                    NotifyStatus("Pressing " + Shorten(rest, 14) + " (preview)");
                    AddStep(ok ? "done" : "error", (_mode == "dry-run" ? "[preview] " : "") + "Press " + rest);
                }
            }
            else if (verb == "drag")
            {
                double x1, y1, x2, y2;
                if (TryParseRect(rest, out x1, out y1, out x2, out y2))
                {
                    double sx1, sy1, sx2, sy2;
                    MapPoint(x1, y1, out sx1, out sy1);
                    MapPoint(x2, y2, out sx2, out sy2);
                    if (drive && !ct.IsCancellationRequested)
                    {
                        // Human-like drag: the real pointer (with the drop
                        // beside it) arcs to the start, presses, drags along
                        // a curved eased path to the end, then lets go.
                        await _overlay.FlyToScreenPixelAsync(sx1, sy1, "Drag", true, true);
                        int holdErr = 0;
                        bool held = false;
                        try
                        {
                            if (!ct.IsCancellationRequested)
                            {
                                held = Win32.SetMouseHeld("left", true, out holdErr);
                                if (held)
                                {
                                    Thread.Sleep(60);
                                    await _overlay.FlyToScreenPixelAsync(sx2, sy2, "Drag", false, true);
                                    Thread.Sleep(60);
                                }
                                else
                                {
                                    ok = false;
                                    error = "input_blocked_" + holdErr;
                                }
                            }
                        }
                        finally
                        {
                            if (held) Win32.SetMouseHeld("left", false, out holdErr);
                        }
                    }
                    else
                    {
                        await _overlay.FlyToScreenPixelAsync(sx1, sy1, "Drag", true, false);
                        await _overlay.FlyToScreenPixelAsync(sx2, sy2, "Drop", false, false);
                    }
                }
                AddStep(ok ? "done" : "error", (_mode == "dry-run" ? "[preview] " : "") + trimmed);
            }
            else if (verb == "scroll")
            {
                int dy = rest.IndexOf("up", StringComparison.OrdinalIgnoreCase) >= 0 ? 360 : -360;
                if (_mode == "drive" && !ct.IsCancellationRequested) Win32.ScrollMouse(dy);
                AddStep("done", (_mode == "dry-run" ? "[preview] " : "") + "Scroll " + (dy > 0 ? "up" : "down"));
            }
            else if (verb == "wait")
            {
                // The delay already ran in the async command loop above; this
                // keeps the receive loop and frame uploads flowing meanwhile.
                via = "noop";
            }
            else if (verb == "open")
            {
                string name = Unquote(rest);
                string lowName = (name ?? "").ToLowerInvariant();
                bool bareWww = lowName.StartsWith("www.");
                if (bareWww) name = "https://" + name;
                bool isLink = lowName.StartsWith("http://") || lowName.StartsWith("https://")
                    || lowName.StartsWith("mailto:") || bareWww;
                Uri parsedLink = null;
                if (isLink && (!Uri.TryCreate(name, UriKind.Absolute, out parsedLink)
                    || (parsedLink.Scheme != Uri.UriSchemeHttp && parsedLink.Scheme != Uri.UriSchemeHttps
                        && parsedLink.Scheme != Uri.UriSchemeMailto)))
                {
                    isLink = false;
                }
                if (string.IsNullOrWhiteSpace(name))
                {
                    ok = false; error = "bad_command"; via = "none";
                    AddStep("error", "Nothing to open");
                }
                else if (_mode == "guide")
                {
                    ok = false; error = "guide_refused"; via = "none";
                    AddStep("error", "Guide mode never opens apps");
                }
                else if (_mode == "dry-run")
                {
                    AddStep("done", isLink ? ("[preview] Open " + Shorten(name, 40))
                        : ("[preview] Open \"" + Shorten(name, 32) + "\" from the Start menu"));
                    via = "dry-run";
                }
                else if (isLink)
                {
                    _overlay.SetState(CompanionState.Working, "Open link");
                    if (_mode == "drive" && !ct.IsCancellationRequested)
                    {
                        // Never launch anything through the shell: open the
                        // browser the same way a person does (Start button ->
                        // search -> result click), then click/type the address
                        // with real keyboard and pointer input.
                        GuiActionResult linkRes = await OpenLinkViaGuiAsync(name, ct);
                        ok = linkRes.Ok;
                        winErr = linkRes.WinErr;
                        error = linkRes.Error;
                        if (!ok) error = error ?? "open_failed";
                        AddStep(ok ? "done" : "error", ok ? (linkRes.Note ?? ("Opened " + Shorten(name, 48))) : "Could not open link: " + Shorten(error ?? "failed", 80));
                        via = "hid-events";
                    }
                    else
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(name) { UseShellExecute = true });
                            AddStep("done", "Opened " + Shorten(name, 48));
                            via = "shell";
                        }
                        catch (Exception ex)
                        {
                            ok = false; error = "open_failed"; via = "none";
                            AddStep("error", "Could not open link: " + Shorten(ex.Message, 100));
                        }
                    }
                }
                else
                {
                    // Open an app the way a person does with the real pointer:
                    // click the Start button, click the Start search box, type
                    // the app name, then click the matching result. Never a
                    // terminal, Run dialog or Windows-key shortcut.
                    NotifyStatus("Opening " + Shorten(name, 16));
                    _overlay.SetState(CompanionState.Working, "Open " + Shorten(name, 24));
                    GuiActionResult appRes = null;
                    if (drive && !ct.IsCancellationRequested)
                    {
                        appRes = await OpenAppFromStartAsync(name, ct);
                        _overlay.SetTaskbarRevealMode(false);
                        ok = appRes.Ok;
                        winErr = appRes.WinErr;
                        error = appRes.Error;
                    }
                    else
                    {
                        ok = false;
                        error = "mode_error";
                    }
                    if (!ok)
                    {
                        if (error == null) error = "open_failed";
                        if (error == "start_button_hidden")
                            AddStep("error", "Could not reveal the taskbar to click Start for " + Shorten(name, 28));
                        else if (error == "target_occluded")
                            AddStep("error", "Could not open " + Shorten(name, 32) + ": its window was covered");
                        else
                            AddStep("error", "Could not open " + Shorten(name, 32) + " from the Start menu: " + Shorten(error, 60));
                    }
                    else
                    {
                        AddStep("done", (appRes != null && appRes.Note != null) ? appRes.Note : ("Opened " + Shorten(name, 36) + " from Start"));
                    }
                    via = "hid-events";
                }
            }
            else if (verb == "hold" || verb == "release")
            {
                bool down = verb == "hold";
                string what = rest.Trim().ToLowerInvariant();
                string prefix = _mode == "dry-run" ? "[preview] " : "";
                via = _mode == "drive" ? "hid-events" : (_mode == "dry-run" ? "dry-run" : "noop");
                if (what.StartsWith("mouse"))
                {
                    string btn = what.Contains("right") ? "right" : (what.Contains("middle") ? "middle" : "left");
                    if (_mode == "drive")
                    {
                        ok = Win32.SetMouseHeld(btn, down, out winErr);
                        if (!ok) error = "input_blocked_" + winErr;
                    }
                    AddStep(ok ? "done" : "error", prefix + (down ? "Hold mouse " : "Release mouse ") + btn);
                }
                else
                {
                    string[] keys = what.Replace("+", " ").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (keys.Length == 0)
                    {
                        ok = false; error = "bad_command";
                    }
                    else if (_mode == "drive")
                    {
                        foreach (string key in keys)
                        {
                            if (!Win32.SetKeyHeld(key, down, out winErr))
                            {
                                ok = false; error = "input_blocked_" + winErr;
                                break;
                            }
                        }
                    }
                    AddStep(ok ? "done" : "error", prefix + (down ? "Hold " : "Release ") + rest.Trim());
                }
            }
            else if (verb == "say" || verb == "answer")
            {
                string spoken = Unquote(rest);
                _answered = true;
                _overlay.ShowAnswer(spoken);
                var sh = SayReceived;
                if (sh != null) sh(spoken);
                via = "overlay";
            }
            else if (verb == "done")
            {
                if (!_answered)
                {
                    string summary = Unquote(rest);
                    if (!string.IsNullOrWhiteSpace(summary))
                    {
                        _answered = true;
                        _overlay.ShowAnswer(summary);
                        var h = SayReceived;
                        if (h != null) h(summary);
                    }
                }
                _overlay.SetState(CompanionState.Done, "Done");
                via = "noop";
            }
            else
            {
                // Never pretend an unknown command succeeded: the brain would
                // assume the screen changed when nothing happened.
                ok = false;
                error = "unsupported_command";
                via = "none";
                AddStep("error", "Unsupported command: " + Shorten(trimmed, 48));
            }

            LogCmd("mode=" + _mode + " line=" + RedactLine(trimmed) + " ok=" + ok + (error != null ? " err=" + error : ""));

            var res = new Dictionary<string, object>
            {
                { "cmd_id", cmdId },
                { "ok", ok },
                { "at", _clock.Elapsed.TotalSeconds },
                { "observed", new Dictionary<string, object> { { "via", via } } }
            };
            if (error != null) res["error"] = error;
            return res;
        }

        private void MapTarget(Dictionary<string, object> target, out double sx, out double sy)
        {
            double fx = Convert.ToDouble(target["x"], CultureInfo.InvariantCulture);
            double fy = Convert.ToDouble(target["y"], CultureInfo.InvariantCulture);
            MapPoint(fx, fy, out sx, out sy);
        }

        private void MapPoint(double fx, double fy, out double sx, out double sy)
        {
            if (_lastFrame != null && _lastFrame.FrameWidth > 0 && _lastFrame.FrameHeight > 0)
            {
                sx = _lastFrame.ScreenLeft + fx * ((double)_lastFrame.ScreenWidth / _lastFrame.FrameWidth);
                sy = _lastFrame.ScreenTop + fy * ((double)_lastFrame.ScreenHeight / _lastFrame.FrameHeight);
            }
            else
            {
                sx = fx; sy = fy;
            }
        }

        private static int ParseWaitMs(string line)
        {
            int ms = 350;
            double parsed;
            Match wm = Regex.Match(line ?? "", @"(\d+(?:\.\d+)?)");
            if (wm.Success && double.TryParse(wm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                ms = parsed <= 10.0 ? (int)Math.Round(parsed * 1000.0) : (int)Math.Round(parsed);
                ms = Math.Max(50, Math.Min(5000, ms));
            }
            return ms;
        }

        private void TryParseCoords(string s, out double sx, out double sy, out bool ok)
        {
            sx = 0; sy = 0; ok = false;
            Match m = Regex.Match(s ?? "", @"(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)");
            if (!m.Success) return;
            double fx = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            double fy = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            MapPoint(fx, fy, out sx, out sy);
            ok = true;
        }

        // ------------------------------------------------------------------
        // Real GUI flows: Start button -> search box -> result click, and
        // Calculator keypad clicks. The pointer and the drop travel to every
        // target together; nothing is launched through a shell or a shortcut.
        // ------------------------------------------------------------------

        private async Task<GuiActionResult> OpenAppFromStartAsync(string name, CancellationToken ct)
        {
            GuiActionResult res = new GuiActionResult();

            // If the app is already open, focus its real window instead of
            // launching it a second time from Start (that used to open a
            // second Calculator while the first one was already on screen).
            IntPtr existing = Win32.FindAppWindow(name);
            if (existing != IntPtr.Zero && MatchesExistingApp(existing, name))
            {
                LogCmd("open existing: name=" + name + " hwnd=" + existing + " title=" + Shorten(Win32.GetWindowTitle(existing), 50));
                string label = "Focus " + Shorten(name, 18);
                NotifyStatus("Focusing " + Shorten(name, 16));
                _overlay.SetState(CompanionState.Working, label);
                for (int i = 0; i < 3 && !ct.IsCancellationRequested; i++)
                {
                    Win32.RestoreForeground(existing);
                    await Task.Delay(200, ct);
                    if (IsForegroundOf(existing))
                    {
                        _actingHwnd = existing;
                        _actingName = name;
                        await Task.Delay(160, ct);
                        LogCmd("open existing focused: name=" + name + " hwnd=" + existing);
                        res.Ok = !ct.IsCancellationRequested;
                        res.Note = "Focused " + Shorten(name, 32) + " (already open)";
                        return res;
                    }
                }
                LogCmd("open existing focus failed, using Start: name=" + name + " hwnd=" + existing
                    + " fg=" + Win32.GetForegroundHwnd() + " fgTitle=" + Shorten(Win32.GetForegroundWindowTitle(), 50));
            }

            // Make sure Skydrop itself is not the foreground app while we
            // hover the taskbar edge; otherwise Windows will not slide the
            // auto-hidden taskbar out over our overlay.
            try
            {
                IntPtr fgNow = Win32.GetForegroundHwnd();
                if (fgNow != IntPtr.Zero && Win32.IsOwnProcessWindow(fgNow))
                {
                    IntPtr prev = (_lastNonOwnFg != IntPtr.Zero && Win32.IsWindowAlive(_lastNonOwnFg))
                        ? _lastNonOwnFg : Win32.TopAppWindow();
                    if (prev != IntPtr.Zero && !Win32.IsOwnProcessWindow(prev))
                    {
                        Win32.RestoreForeground(prev);
                        await Task.Delay(180, ct);
                        LogCmd("open: handed focus back to " + Win32.GetWindowProcessName(prev) + "/" + Shorten(Win32.GetWindowTitle(prev), 40));
                    }
                }
            }
            catch { }

            Rectangle bounds = Win32.PrimaryBounds();
            int sx, sy;
            int hiddenStartX = bounds.Left + bounds.Width / 2;
            int hiddenStartY = bounds.Bottom - 1;
            // Keep our full-screen overlay a few pixels clear of the screen
            // edges while dealing with the taskbar so an auto-hidden bar can
            // actually slide out.
            _overlay.SetTaskbarRevealMode(true);
            bool centerOk = Win32.TryGetStartButtonCenter(out sx, out sy);
            IntPtr startUnder = centerOk ? Win32.RootWindowAtPoint(sx, sy) : IntPtr.Zero;
            bool startOnScreen = centerOk
                && sx >= bounds.Left && sx < bounds.Right && sy >= bounds.Top && sy < bounds.Bottom
                && IsShellBarWindow(startUnder);
            LogCmd("open start: center=" + sx + "," + sy + " centerOk=" + centerOk
                + " under=" + Win32.GetWindowProcessName(startUnder) + "/" + Win32.GetWindowClass(startUnder)
                + " onScreen=" + startOnScreen + " fg=" + Win32.GetForegroundProcessName());
            if (!startOnScreen)
            {
                // Auto-hidden taskbar: hover the very edge pixel right under
                // where Start sits. Revealing the bar there keeps the whole
                // pointer ride to Start inside the taskbar strip, so the bar
                // cannot slide away mid-flight (an upward arc would leave the
                // strip and hide the bar again). Supports any taskbar edge.
                if (sx >= bounds.Left && sx < bounds.Right) hiddenStartX = sx;
                if (sy >= bounds.Bottom) { hiddenStartY = bounds.Bottom - 1; }
                else if (sy < bounds.Top) { hiddenStartY = bounds.Top; }
                else if (sx >= bounds.Right) { hiddenStartX = bounds.Right - 1; if (sy >= bounds.Top && sy < bounds.Bottom) hiddenStartY = sy; }
                else if (sx < bounds.Left) { hiddenStartX = bounds.Left; if (sy >= bounds.Top && sy < bounds.Bottom) hiddenStartY = sy; }
                NotifyStatus("Revealing taskbar...");
                _overlay.SetState(CompanionState.Working, "Find Start");
                _overlay.SetTaskbarRevealMode(true);
                await _overlay.FlyToScreenPixelAsync(hiddenStartX, hiddenStartY, "Taskbar", false, true);
                Win32.POINT hp;
                bool hpOk = Win32.GetCursorPos(out hp);
                // Wait until the bar has finished sliding in (its Start rect
                // stays put between two polls), so the click lands on the
                // button where it really is. Nudge along the edge and retry
                // if the first hover did not wake the auto-hidden bar.
                int lastSy = int.MinValue;
                startOnScreen = false;
                for (int attempt = 0; attempt < 3 && !startOnScreen && !ct.IsCancellationRequested; attempt++)
                {
                    if (attempt > 0)
                    {
                        int nx = hiddenStartX + ((attempt & 1) == 1 ? 2 : -2);
                        if (nx < bounds.Left) nx = bounds.Left;
                        if (nx >= bounds.Right) nx = bounds.Right - 1;
                        await _overlay.FlyToScreenPixelAsync(nx, hiddenStartY, "Taskbar", false, true);
                    }
                    lastSy = int.MinValue;
                    for (int i = 0; i < 20 && !ct.IsCancellationRequested; i++)
                    {
                        await Task.Delay(90, ct);
                        bool on = Win32.TryGetStartButtonCenter(out sx, out sy)
                            && sx >= bounds.Left && sx < bounds.Right && sy >= bounds.Top && sy < bounds.Bottom;
                        if (on && sy == lastSy) { startOnScreen = true; break; }
                        lastSy = on ? sy : int.MinValue;
                    }
                }
                LogCmd("start reveal: onScreen=" + startOnScreen + " hover=" + hiddenStartX + "," + hiddenStartY + " rect=" + sx + "," + sy
                    + " cursor=" + (hpOk ? (hp.X + "," + hp.Y) : "n/a") + " bounds=" + bounds.Left + "," + bounds.Top + "," + bounds.Width + "x" + bounds.Height);
            }
            if (ct.IsCancellationRequested) return res;
            if (!startOnScreen) { res.Error = "start_button_hidden"; return res; }

            bool opened = false;
            int winErr = 0;
            for (int attempt = 0; attempt < 2 && !opened && !ct.IsCancellationRequested; attempt++)
            {
                if (!Win32.TryGetStartButtonCenter(out sx, out sy))
                {
                    await _overlay.FlyToScreenPixelAsync(hiddenStartX, hiddenStartY, "Taskbar", false, true);
                    await Task.Delay(800, ct);
                    if (!Win32.TryGetStartButtonCenter(out sx, out sy)) { res.Error = "start_button_hidden"; return res; }
                }
                NotifyStatus("Clicking Start...");
                _overlay.SetState(CompanionState.Working, "Click Start");
                await _overlay.FlyToScreenPixelAsync(sx, sy, "Start", true, true);
                if (ct.IsCancellationRequested) return res;
                Thread.Sleep(110);
                Win32.POINT curPt;
                bool havePt = Win32.GetCursorPos(out curPt);
                int preSx, preSy;
                bool preOn = Win32.TryGetStartButtonCenter(out preSx, out preSy);
                IntPtr underStart = Win32.RootWindowAtPoint(sx, sy);
                LogCmd("start click pre: target=" + sx + "," + sy + " cursor=" + (havePt ? (curPt.X + "," + curPt.Y) : "n/a")
                    + " under=" + Win32.GetWindowProcessName(underStart) + "/" + Win32.GetWindowClass(underStart)
                    + " fg=" + Win32.GetForegroundProcessName() + "/" + Shorten(Win32.GetForegroundWindowTitle(), 40));
                if (!IsShellBarWindow(underStart))
                {
                    // The auto-hidden bar slipped away or something covers it:
                    // hover the reveal edge again instead of clicking blind.
                    LogCmd("start click skipped: taskbar not under pointer");
                    await _overlay.FlyToScreenPixelAsync(hiddenStartX, hiddenStartY, "Taskbar", false, true);
                    await Task.Delay(650, ct);
                    if (Win32.TryGetStartButtonCenter(out sx, out sy))
                        await _overlay.FlyToScreenPixelAsync(sx, sy, "Start", true, true);
                    await Task.Delay(200, ct);
                    if (ct.IsCancellationRequested) return res;
                    underStart = Win32.RootWindowAtPoint(sx, sy);
                    if (!IsShellBarWindow(underStart))
                    {
                        LogCmd("start click retry not on taskbar: under=" + Win32.GetWindowProcessName(underStart) + "/" + Win32.GetWindowClass(underStart));
                        continue;
                    }
                }
                if (!Win32.ClickMouseHere("left", 1, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
                for (int i = 0; i < 32 && !ct.IsCancellationRequested; i++)
                {
                    await Task.Delay(100, ct);
                    if (StartIsForeground()) { opened = true; break; }
                }
                if (!opened)
                {
                    int postSx, postSy;
                    bool postOn = Win32.TryGetStartButtonCenter(out postSx, out postSy);
                    LogCmd("start click failed: target=" + sx + "," + sy + " cursor=" + (havePt ? (curPt.X + "," + curPt.Y) : "n/a")
                        + " preRect=" + preOn + ":" + preSx + "," + preSy + " postRect=" + postOn + ":" + postSx + "," + postSy
                        + " fgProc=" + Win32.GetForegroundProcessName() + " fgTitle=" + Win32.GetForegroundWindowTitle());
                }
                if (!opened && attempt == 0)
                {
                    await _overlay.FlyToScreenPixelAsync(hiddenStartX, hiddenStartY, "Taskbar", false, true);
                    await Task.Delay(800, ct);
                }
            }
            if (!opened) { res.Error = "start_did_not_open"; return res; }

            // Let the Start menu settle on screen, then find the real Search
            // box and click it with the pointer.
            await Task.Delay(700, ct);
            if (!StartIsForeground()) { res.Error = "start_closed"; return res; }
            UiaItem searchBox = Uia.FindForegroundSearchBox();
            IntPtr fg = Win32.GetForegroundHwnd();
            int gl, gt, gw, gh;
            bool haveRect = Win32.TryGetWindowRect(fg, out gl, out gt, out gw, out gh);
            double boxX, boxY;
            if (searchBox != null) { boxX = searchBox.CenterX; boxY = searchBox.CenterY; }
            else if (haveRect) { boxX = gl + gw / 2.0; boxY = gt + 56.0; }
            else { res.Error = "search_box_missing"; return res; }
            LogCmd("start search: uia=" + (searchBox != null ? (Math.Round(searchBox.X) + "," + Math.Round(searchBox.Y) + " " + Math.Round(searchBox.W) + "x" + Math.Round(searchBox.H)) : "none")
                + " fgRect=" + gl + "," + gt + " " + gw + "x" + gh + " click=" + Math.Round(boxX) + "," + Math.Round(boxY));

            NotifyStatus("Searching " + Shorten(name, 14));
            _overlay.SetState(CompanionState.Working, "Search");
            await _overlay.FlyToScreenPixelAsync(boxX, boxY, "Search", true, true);
            if (ct.IsCancellationRequested) return res;
            Thread.Sleep(75);
            if (!Win32.ClickMouseHere("left", 1, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
            await Task.Delay(320, ct);
            if (!StartIsForeground()) { res.Error = "search_focus_lost"; return res; }

            // Type the app name into the clicked field, then click the best
            // match row in the results flyout.
            NotifyStatus("Typing \"" + Shorten(name, 14) + "\"");
            bool sent = Win32.TypeUnicode(name, delegate { return ct.IsCancellationRequested; }, out winErr);
            if (!sent) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
            await Task.Delay(1500, ct);
            if (ct.IsCancellationRequested) return res;

            fg = Win32.GetForegroundHwnd();
            haveRect = Win32.TryGetWindowRect(fg, out gl, out gt, out gw, out gh);
            double resX, resY;
            if (haveRect && gw >= 300 && gh >= 300)
            {
                // Best match row in the left column of the Windows 11 Start
                // search flyout.
                resX = gl + gw * 0.24;
                resY = gt + gh * 0.26;
            }
            else
            {
                resX = bounds.Left + bounds.Width * 0.365;
                resY = bounds.Top + bounds.Height * 0.302;
            }
            NotifyStatus("Opening " + Shorten(name, 16));
            _overlay.SetState(CompanionState.Working, "Open " + Shorten(name, 20));
            await _overlay.FlyToScreenPixelAsync(resX, resY, "Open", true, true);
            if (ct.IsCancellationRequested) return res;
            Thread.Sleep(75);
            if (!Win32.ClickMouseHere("left", 1, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }

            NotifyStatus("Waiting for " + Shorten(name, 14));
            IntPtr appHwnd = IntPtr.Zero;
            for (int i = 0; i < 90 && !ct.IsCancellationRequested; i++)
            {
                appHwnd = Win32.FindAppWindow(name);
                if (appHwnd != IntPtr.Zero) break;
                await Task.Delay(150, ct);
            }
            if (appHwnd == IntPtr.Zero) { res.Error = "open_timeout"; return res; }
            await Task.Delay(250, ct);
            for (int i = 0; i < 3 && !ct.IsCancellationRequested; i++)
            {
                Win32.RestoreForeground(appHwnd);
                await Task.Delay(300, ct);
                if (IsForegroundOf(appHwnd)) break;
            }
            _actingHwnd = appHwnd;
            _actingName = name;
            _overlay.SetTaskbarRevealMode(false);
            NotifyStatus("Opened " + Shorten(name, 16));
            res.Ok = !ct.IsCancellationRequested;
            return res;
        }

        private async Task<GuiActionResult> OpenLinkViaGuiAsync(string url, CancellationToken ct)
        {
            GuiActionResult res = new GuiActionResult();
            int winErr = 0;
            IntPtr browser = Win32.FindAppWindow("chrome");
            if (browser == IntPtr.Zero) browser = Win32.FindAppWindow("msedge");
            if (browser == IntPtr.Zero)
            {
                GuiActionResult appRes = await OpenAppFromStartAsync("Chrome", ct);
                _overlay.SetTaskbarRevealMode(false);
                if (!appRes.Ok && !ct.IsCancellationRequested)
                {
                    appRes = await OpenAppFromStartAsync("Edge", ct);
                    _overlay.SetTaskbarRevealMode(false);
                }
                if (!appRes.Ok)
                {
                    res.WinErr = appRes.WinErr;
                    res.Error = appRes.Error;
                    return res;
                }
                await Task.Delay(400, ct);
                browser = Win32.FindAppWindow("chrome");
                if (browser == IntPtr.Zero) browser = Win32.FindAppWindow("msedge");
                if (browser == IntPtr.Zero) { res.Error = "browser_missing"; return res; }
            }
            else
            {
                await Task.Delay(250, ct);
            }
            if (ct.IsCancellationRequested) return res;
            _actingHwnd = browser;
            _actingName = Win32.GetWindowTitle(browser);
            NotifyStatus("Focusing browser...");
            string ferment = await EnsureForegroundAsync(browser, _actingName, ct);
            if (ferment != null)
            {
                res.Error = ferment;
                return res;
            }
            NotifyStatus("Opening link...");
            _overlay.SetState(CompanionState.Working, "Open link");
            if (!Win32.PressCombo(new string[] { "ctrl", "l" }, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
            await Task.Delay(260, ct);
            if (!Win32.TypeUnicode(url, delegate { return ct.IsCancellationRequested; }, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
            await Task.Delay(180, ct);
            if (!Win32.PressCombo(new string[] { "return" }, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
            await Task.Delay(1000, ct);
            res.Ok = !ct.IsCancellationRequested;
            return res;
        }

        private static bool MatchesExistingApp(IntPtr hwnd, string name)
        {
            try
            {
                string wanted = (name ?? "").Trim().ToLowerInvariant();
                if (wanted.EndsWith(".exe")) wanted = wanted.Substring(0, wanted.Length - 4);
                if (wanted.Length == 0) return false;
                string proc = (Win32.GetWindowProcessName(hwnd) ?? "").ToLowerInvariant();
                string title = (Win32.GetWindowTitle(hwnd) ?? "").Trim().ToLowerInvariant();
                if (proc == wanted || proc.Contains(wanted) || title == wanted || title == wanted + " - notepad") return true;
                if (wanted.Contains(proc) && proc.Length >= 4) return true;
                // "Google Chrome" / "Microsoft Edge" style display names.
                if (wanted.IndexOf("chrome") >= 0 && proc.IndexOf("chrome") >= 0) return true;
                if (wanted.IndexOf("edge") >= 0 && proc.IndexOf("msedge") >= 0) return true;
                if (wanted.IndexOf("notepad") >= 0 && proc.IndexOf("notepad") >= 0) return true;
                if (wanted.IndexOf("calculator") >= 0 && title.IndexOf("calculator") >= 0) return true;
            }
            catch { }
            return false;
        }

        private static bool IsForegroundOf(IntPtr target)
        {
            try
            {
                if (target == IntPtr.Zero) return false;
                IntPtr fg = Win32.GetForegroundHwnd();
                if (fg == IntPtr.Zero) return false;
                if (fg == target) return true;
                IntPtr rf = Win32.GetRootWindow(fg);
                IntPtr rt = Win32.GetRootWindow(target);
                return rf == rt || fg == rt || rf == target;
            }
            catch { return false; }
        }

        private static bool IsStartSearchSurface(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return false;
                string proc = (Win32.GetWindowProcessName(hwnd) ?? "").ToLowerInvariant();
                string title = (Win32.GetWindowTitle(hwnd) ?? "").Trim().ToLowerInvariant();
                return proc == "startmenuexperiencehost" || proc == "searchhost" || proc == "searchapp"
                    || proc == "shellexperiencehost" || title == "start" || title == "search";
            }
            catch { return false; }
        }

        private static bool IsShellBarWindow(IntPtr hwnd)
        {
            try
            {
                string cls = Win32.GetWindowClass(hwnd);
                return string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private IntPtr ResolveActingTarget(out string label)
        {
            label = "";
            if (_actingHwnd != IntPtr.Zero && Win32.IsWindowAlive(_actingHwnd))
            {
                label = _actingName;
                return _actingHwnd;
            }
            _actingHwnd = IntPtr.Zero;
            _actingName = "";
            if (_lastNonOwnFg != IntPtr.Zero && Win32.IsWindowAlive(_lastNonOwnFg)
                && !IsStartSearchSurface(_lastNonOwnFg) && !Win32.IsDesktopWindow(_lastNonOwnFg))
            {
                _actingHwnd = Win32.GetRootWindow(_lastNonOwnFg);
                _actingName = _lastNonOwnTitle;
                label = _actingName;
                return _actingHwnd;
            }
            IntPtr top = Win32.TopAppWindow();
            if (top != IntPtr.Zero)
            {
                _actingHwnd = top;
                _actingName = Win32.GetWindowTitle(top);
                label = _actingName;
                return top;
            }
            return IntPtr.Zero;
        }

        private async Task<string> EnsureForegroundAsync(IntPtr target, string label, CancellationToken ct)
        {
            if (!Win32.IsWindowAlive(target)) return "target_window_lost";
            if (IsForegroundOf(target)) return null;
            string shown = string.IsNullOrEmpty(label) ? "window" : Shorten(label, 26);
            NotifyStatus("Refocusing " + Shorten(shown, 16));
            AddStep("warn", "Focus lost on " + shown + " — refocusing…");
            _overlay.SetState(CompanionState.Working, "Refocus " + Shorten(shown, 16));
            LogCmd("focus lost target=" + target + " title=" + Shorten(shown, 50) + " fg=" + Win32.GetForegroundHwnd()
                + " fgProc=" + Win32.GetForegroundProcessName() + " fgTitle=" + Shorten(Win32.GetForegroundWindowTitle(), 50));
            for (int i = 0; i < 3 && !ct.IsCancellationRequested; i++)
            {
                Win32.RestoreForeground(target);
                await Task.Delay(220, ct);
                if (IsForegroundOf(target))
                {
                    AddStep("done", "Refocused " + shown);
                    LogCmd("focus restored target=" + target + " title=" + Shorten(shown, 50));
                    return null;
                }
            }
            AddStep("error", "Lost focus on " + shown + " — stopped instead of acting on the wrong window");
            LogCmd("focus restore failed target=" + target + " fg=" + Win32.GetForegroundHwnd()
                + " fgProc=" + Win32.GetForegroundProcessName() + " fgTitle=" + Shorten(Win32.GetForegroundWindowTitle(), 50));
            return "focus_lost:" + Shorten(shown, 24);
        }

        private static bool LooksLikeCalculator(IntPtr hwnd, string label)
        {
            try
            {
                string title = (Win32.GetWindowTitle(hwnd) ?? "").ToLowerInvariant();
                string proc = (Win32.GetWindowProcessName(hwnd) ?? "").ToLowerInvariant();
                string lab = (label ?? "").ToLowerInvariant();
                return title.Contains("calculator") || proc.Contains("calculator") || lab.Contains("calculator");
            }
            catch { return false; }
        }

        private static bool IsCalculatorForeground()
        {
            try
            {
                string title = (Win32.GetForegroundWindowTitle() ?? "").ToLowerInvariant();
                if (title.Contains("calculator")) return true;
                string proc = (Win32.GetForegroundProcessName() ?? "").ToLowerInvariant();
                return proc.Contains("calculator");
            }
            catch { return false; }
        }

        private static bool IsCalculatorExpression(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool hasDigit = false;
            foreach (char ch in s)
            {
                if (ch >= '0' && ch <= '9') { hasDigit = true; continue; }
                if (ch == ' ' || ch == '+' || ch == '-' || ch == '*' || ch == '/' || ch == '=' || ch == '.'
                    || ch == 'x' || ch == 'X' || ch == '\u00d7' || ch == '\u00f7') continue;
                return false;
            }
            return hasDigit;
        }

        private static string CalculatorKeyForChar(char ch)
        {
            if (ch >= '0' && ch <= '9')
            {
                string[] digits = { "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine" };
                return digits[ch - '0'];
            }
            switch (ch)
            {
                case '.': return "Decimal separator";
                case '+': return "Plus";
                case '-': return "Minus";
                case '*': case 'x': case 'X': case '\u00d7': return "Multiply by";
                case '/': case '\u00f7': return "Divide by";
                case '=': return "Equals";
            }
            return null;
        }

        private static List<string> CalculatorKeyNames(string expr)
        {
            var names = new List<string>();
            foreach (char ch in expr)
            {
                if (ch == ' ') continue;
                string k = CalculatorKeyForChar(ch);
                if (k == null) return null;
                names.Add(k);
            }
            return names;
        }

        private async Task<GuiActionResult> ClickCalculatorKeysAsync(List<string> keyNames, CancellationToken ct)
        {
            GuiActionResult res = new GuiActionResult();
            int winErr = 0;
            Dictionary<string, UiaItem> buttons = Uia.ButtonsByTitle("Calculator");
            foreach (string key in keyNames)
            {
                if (ct.IsCancellationRequested) return res;
                UiaItem btn;
                if (buttons == null || !buttons.TryGetValue(key, out btn))
                {
                    buttons = Uia.ButtonsByTitle("Calculator");
                    if (buttons == null || !buttons.TryGetValue(key, out btn)) { res.Error = "calculator_key_not_found"; return res; }
                }
                await _overlay.FlyToScreenPixelAsync(btn.CenterX, btn.CenterY, key, true, true);
                if (ct.IsCancellationRequested) return res;
                Thread.Sleep(65);
                if (!Win32.ClickMouseHere("left", 1, out winErr)) { res.WinErr = winErr; res.Error = "input_blocked_" + winErr; return res; }
                await Task.Delay(180, ct);
            }
            res.Ok = !ct.IsCancellationRequested;
            return res;
        }

        private static bool WaivesPermission(string task)
        {
            try
            {
                string t = (task ?? "").ToLowerInvariant();
                if (Regex.IsMatch(t, @"\b(don'?t|do not|dont|never|without|no need to|no need for)\b[^.!?\n]{0,30}\b(ask|asking|permission|permissions|confirm|confirmation|approval)\b"))
                    return true;
                if (Regex.IsMatch(t, @"\b(no|skip|without)\s+(permission|permissions|confirmation|confirmations|approval)\b"))
                    return true;
            }
            catch { }
            return false;
        }

        private static bool TryParseRect(string s, out double x, out double y, out double w, out double h)
        {
            x = y = w = h = 0;
            Match m = Regex.Match(s ?? "", @"(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)");
            if (!m.Success) return false;
            x = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            y = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            w = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            h = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            return true;
        }

        private static bool StartIsForeground()
        {
            try
            {
                string fgProc = (Win32.GetForegroundProcessName() ?? "").ToLowerInvariant();
                string fgTitle = (Win32.GetForegroundWindowTitle() ?? "").ToLowerInvariant();
                return fgProc == "startmenuexperiencehost" || fgProc == "searchhost" || fgProc == "searchapp"
                    || fgTitle == "start" || fgTitle == "search" || fgProc == "shellexperiencehost";
            }
            catch { return false; }
        }

        private static string Unquote(string s)
        {
            string t = (s ?? "").Trim();
            if (t.Length >= 2 && t.StartsWith("\"") && t.EndsWith("\""))
            {
                t = t.Substring(1, t.Length - 2);
                StringBuilder sb = new StringBuilder(t.Length);
                for (int i = 0; i < t.Length; i++)
                {
                    if (t[i] == '\\' && i + 1 < t.Length)
                    {
                        char n = t[++i];
                        if (n == 'n') sb.Append('\n');
                        else if (n == 'r') sb.Append('\r');
                        else if (n == 't') sb.Append('\t');
                        else sb.Append(n);
                    }
                    else sb.Append(t[i]);
                }
                return sb.ToString();
            }
            return t;
        }

        private static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= max ? s : s.Substring(0, max - 1) + "\u2026";
        }

        private static bool FixedTimeEqualsHex(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string ComputeHmacSha256Hex(string key, string message)
        {
            using (var h = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes(key)))
            {
                byte[] mac = h.ComputeHash(Encoding.UTF8.GetBytes(message));
                return BitConverter.ToString(mac).Replace("-", "").ToLowerInvariant();
            }
        }

        private static void WriteBigEndianDouble(byte[] buf, int offset, double value)
        {
            byte[] b = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian) Array.Reverse(b);
            Buffer.BlockCopy(b, 0, buf, offset, 8);
        }

        private static void WriteBigEndianUInt32(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)((value >> 24) & 0xFF);
            buf[offset + 1] = (byte)((value >> 16) & 0xFF);
            buf[offset + 2] = (byte)((value >> 8) & 0xFF);
            buf[offset + 3] = (byte)(value & 0xFF);
        }

        private void AddStep(string status, string text)
        {
            var h = StepAdded;
            if (h != null) h(status, text);
        }

        private void NotifyStatus(string s)
        {
            var h = StatusChanged;
            if (h != null) h(s);
        }

        public void Dispose()
        {
            Stop();
            try { if (_ws != null) _ws.Dispose(); } catch { }
            _sendLock.Dispose();
        }
    }
}


