using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;

namespace FreefallWin
{
    public static class Program
    {
        private const int HOTKEY_ID = 9001;
        private const string SHOW_EVENT_NAME = "Local\\SkydropWindowsWPF_Show";
        // Set when Settings changes the look: Main relaunches after the
        // single-instance mutex has been released.
        private static bool _relaunchPending;

        private static void Log(string msg)
        {
            try
            {
                string dir = HistoryStore.DataDir;
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(dir, "win-app.log"),
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + msg + Environment.NewLine);
            }
            catch { }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                string err = Convert.ToString(e.ExceptionObject);
                Log("FATAL: " + err);
                try { System.Windows.MessageBox.Show("Skydrop crashed:\n" + err, "Skydrop Error", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
            };

            Win32.SetProcessDPIAware();
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;

            bool selfTest = false;
            foreach (string a in args)
            {
                if (a == "--self-test") selfTest = true;
            }

            if (selfTest)
            {
                return RunSelfTest();
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\SkydropWindowsWPF", out createdNew))
            {
                if (!createdNew)
                {
                    Log("Second instance launched -> signaling existing window to show");
                    try
                    {
                        EventWaitHandle ev = EventWaitHandle.OpenExisting(SHOW_EVENT_NAME);
                        ev.Set();
                        ev.Dispose();
                        return 0;
                    }
                    catch
                    {
                        System.Windows.MessageBox.Show("Skydrop is already running — check the taskbar or tray ^ overflow menu.", "Skydrop", MessageBoxButton.OK, MessageBoxImage.Information);
                        return 0;
                    }
                }

                Log("Starting Skydrop WPF from " + AppDomain.CurrentDomain.BaseDirectory);
                string root = BrainManager.FindRepoRoot();
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    Log("DISPATCHER_ERR: " + e.Exception);
                    try { System.Windows.MessageBox.Show("Skydrop error:\n" + e.Exception.Message, "Skydrop Error", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
                    e.Handled = true;
                };

                EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SHOW_EVENT_NAME);

                var brain = new BrainManager(root);
                // Theme must be resolved before any window or the overlay is
                // built: every Brush() call resolves through UiTheme.
                try
                {
                    FreefallSettings boot = brain.LoadSettings();
                    UiTheme.Init(boot.Theme, boot.Accent);
                    Log("Theme=" + UiTheme.Light + " accent=" + UiTheme.AccentName);
                }
                catch (Exception ex) { Log("Theme init failed: " + ex.Message); }
                brain.LogLine += delegate(string line)
                {
                    try
                    {
                        System.IO.Directory.CreateDirectory(HistoryStore.DataDir);
                        System.IO.File.AppendAllText(
                            System.IO.Path.Combine(HistoryStore.DataDir, "win-brain.log"),
                            line + Environment.NewLine);
                    }
                    catch { }
                };
                var overlay = new CompanionOverlay();
                var popover = new PopoverWindow(brain, overlay);
                var escMonitor = new Win32.EscapeMonitor();

                NotifyIcon tray = new NotifyIcon
                {
                    Icon = Win32.CreateFreefallTrayIcon(),
                    Text = "Skydrop — Press Ctrl+Space",
                    Visible = true
                };
                Log("Tray icon created (Visible=" + tray.Visible + ")");

                var menu = new ContextMenuStrip();
                Action quitApp = delegate
                {
                    popover.AllowClose = true;
                    tray.Visible = false;
                    escMonitor.Dispose();
                    popover.StopRun();
                    brain.Dispose();
                    app.Shutdown();
                };
                menu.Items.Add("Show Skydrop (Ctrl+Space)", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { popover.FocusInput(); })); });
                menu.Items.Add("Talk to Skydrop (Voice)", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { popover.FocusInput(); popover.ToggleMic(); })); });
                menu.Items.Add("History", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { popover.FocusInput(); popover.OpenHistory(); })); });
                menu.Items.Add("Per-App Notes", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { popover.FocusInput(); popover.OpenAppNotes(); })); });
                menu.Items.Add("Welcome Guide", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { new OnboardingWindow(brain, delegate { popover.PlayCursorDemo(); }).Show(); })); });
                menu.Items.Add("Stop Current Task", null, delegate { popover.Dispatcher.BeginInvoke(new Action(delegate { popover.StopRun(); })); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Quit", null, delegate
                {
                    popover.Dispatcher.BeginInvoke(quitApp);
                });
                popover.QuitRequested += delegate
                {
                    try { quitApp(); } catch { }
                };
                // Settings changed the look (theme/accent): shut down first and
                // relaunch from Main after the mutex is free, so the successor
                // actually becomes the new instance instead of bouncing off it.
                UiTheme.RestartRequested += delegate
                {
                    Log("Appearance changed -> relaunching");
                    _relaunchPending = true;
                    try { quitApp(); } catch { }
                };
                tray.ContextMenuStrip = menu;
                tray.MouseClick += delegate(object sender, MouseEventArgs e)
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        popover.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (popover.IsVisible) popover.Hide();
                            else popover.FocusInput();
                        }));
                    }
                };

                escMonitor.DoubleEscapePressed += delegate
                {
                    popover.Dispatcher.BeginInvoke(new Action(delegate { popover.StopRun(); }));
                };
                escMonitor.Start();

                // Register global Ctrl+Space hotkey on the overlay window: it exists
                // from startup even though the popover stays hidden until asked for.
                overlay.SourceInitialized += delegate
                {
                    var helper = new WindowInteropHelper(overlay);
                    bool hkOk = Win32.RegisterHotKey(helper.Handle, HOTKEY_ID, Win32.MOD_CONTROL | Win32.MOD_NOREPEAT, Win32.VK_SPACE);
                    Log("Hotkey Ctrl+Space registered=" + hkOk + (hkOk ? "" : " err=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
                    HwndSource src = HwndSource.FromHwnd(helper.Handle);
                    if (src != null)
                    {
                        src.AddHook(delegate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
                        {
                            if (msg == Win32.WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
                            {
                                if (!popover.IsVisible) popover.FocusInput();
                                popover.ToggleMic();
                                handled = true;
                            }
                            return IntPtr.Zero;
                        });
                    }
                };

                // Double-tapping the companion drop toggles the popover; its Stop
                // button stops the current task or continuous listening.
                overlay.DropDoubleClicked += delegate
                {
                    popover.ToggleFromDrop();
                };
                overlay.StopRequested += delegate
                {
                    popover.StopRun();
                };

                // Opening a second instance only signals this one. It must not pop
                // the popover up on its own: the drop is the way to open it.
                ThreadPool.RegisterWaitForSingleObject(showEvent, delegate(object state, bool timedOut)
                {
                    Log("Second instance signal ignored (popover opens only from the drop/tray/hotkey)");
                }, null, -1, false);

                overlay.Show();
                overlay.SetState(CompanionState.Idle, "");
                // Popover starts hidden; it opens only after double-tapping the drop,
                // clicking the tray icon, or pressing Ctrl+Space.
                Log("Overlay shown; popover hidden at startup");

                VoiceService.Prewarm();

                try { tray.ShowBalloonTip(4000, "Skydrop is running", "Double-tap the floating drop to open, or press Ctrl+Space. On Windows 11, check the ^ tray arrow to pin the icon.", ToolTipIcon.Info); } catch { }

                if (!HistoryStore.HasCompletedOnboarding())
                {
                    var onb = new OnboardingWindow(brain, delegate { popover.PlayCursorDemo(); });
                    onb.Show();
                    onb.Activate();
                    Log("Onboarding shown");
                }

                app.Exit += delegate
                {
                    try
                    {
                        var helper = new WindowInteropHelper(overlay);
                        Win32.UnregisterHotKey(helper.Handle, HOTKEY_ID);
                    }
                    catch { }
                    try { showEvent.Dispose(); } catch { }
                    tray.Visible = false;
                    tray.Dispose();
                    escMonitor.Dispose();
                    brain.Dispose();
                    Log("Clean exit");
                };

                app.Run();
            }
            // Appearance change: the single-instance mutex above has been
            // released by now, so the successor can take it. Spawning earlier
            // (while this process still held the mutex) made the new instance
            // exit as "second instance" and left nothing running.
            if (_relaunchPending)
            {
                _relaunchPending = false;
                try
                {
                    string exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = true
                    });
                    Log("Relaunched with the new look");
                }
                catch (Exception ex) { Log("Relaunch failed: " + ex.Message); }
            }
            return 0;
        }

        private static int RunSelfTest()
        {
            string root = BrainManager.FindRepoRoot();
            using (var brain = new BrainManager(root))
            {
                FreefallSettings cfg = brain.LoadSettings();
                UiTheme.Init(cfg.Theme, cfg.Accent);
                Console.WriteLine("SELF_TEST_ROOT=" + root);
                Console.WriteLine("SELF_TEST_PROVIDER=" + cfg.Provider);
                Console.WriteLine("SELF_TEST_PYTHON=" + brain.PythonExe);
                Console.WriteLine("SELF_TEST_RUST_CLIENT_EXISTS=" + System.IO.File.Exists(brain.RustClientExe));
                Console.WriteLine("SELF_TEST_GEMINI_KEY_SET=" + (!string.IsNullOrEmpty(BrainManager.GetUserApiKey("GEMINI_API_KEY"))));

                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var overlay = new CompanionOverlay();
                var popover = new PopoverWindow(brain, overlay);
                Console.WriteLine("SELF_TEST_WPF_OK=True");

                // Phase 2 checks: Credential Manager round-trip, History, AppNotes, Voice, Onboarding
                string testCredName = "FREEFALL_SELFTEST_CRED";
                bool credOk = CredentialStore.Write(testCredName, "dummy-test-value-123")
                    && CredentialStore.Read(testCredName) == "dummy-test-value-123"
                    && CredentialStore.Delete(testCredName)
                    && CredentialStore.Read(testCredName) == null;
                Console.WriteLine("SELF_TEST_CREDSTORE_OK=" + credOk);

                var notes = AppNotesStore.Load();
                Console.WriteLine("SELF_TEST_APPNOTES_LOADED=" + notes.Count);
                var hist = HistoryStore.Load();
                Console.WriteLine("SELF_TEST_HISTORY_LOADED=" + hist.Count);

                using (var voice = new VoiceService())
                {
                    Console.WriteLine("SELF_TEST_VOICE_OK=True");
                }
                bool cloudParseOk = VoiceService.ParseCloudReplyForTest("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hello\"}]}}]}") == "hello";
                Console.WriteLine("SELF_TEST_VOICE_CLOUD_PARSE=" + cloudParseOk);
                var onb = new OnboardingWindow(brain, null);
                onb.Close();
                var hw = new HistoryWindow(null);
                hw.Close();
                var anw = new AppNotesWindow();
                anw.Close();
                Console.WriteLine("SELF_TEST_PHASE2_WINDOWS_OK=True");

                // Test end-to-end WebSocket protocol with fake:demo brain
                var demoSettings = new FreefallSettings { Provider = "fake:demo", Decider = "local", Fps = 1.0, MaxEdge = 1280, JpegQuality = 60, Confirmations = true };
                int steps = 0;
                bool done = false;
                try
                {
                    string wsUrl = brain.StartBrain(demoSettings);
                    Console.WriteLine("SELF_TEST_BRAIN_URL=" + wsUrl);
                    using (var client = new BrainClient(overlay, demoSettings))
                    {
                        client.StepAdded += delegate(string st, string tx) { steps++; Console.WriteLine("STEP[" + st + "]: " + tx); };
                        client.TaskEnded += delegate(string st) { done = st == "done"; Console.WriteLine("TASK_ENDED=" + st); };
                        using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                        {
                            Task t = client.RunAsync(wsUrl, "dry-run", "show me a dry run", false, cts.Token, true, brain.OwnerToken);
                            t.GetAwaiter().GetResult();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("SELF_TEST_PROTO_ERR=" + ex.Message);
                    return 2;
                }
                finally
                {
                    brain.StopBrain();
                }

                Console.WriteLine("SELF_TEST_STEPS=" + steps + " DONE=" + done);
                popover.AllowClose = true;
                popover.Close();
                overlay.Close();
                return done ? 0 : 1;
            }
        }
    }
}
