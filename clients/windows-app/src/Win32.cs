using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;

namespace SkydropWin
{
    public static class Win32
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;
        public const uint VK_SPACE = 0x20;

        public const int GCL_STYLE = -26;
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const uint LLMHF_INJECTED = 0x00000001;
        private const int VK_ESCAPE = 0x1B;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        private const uint WDA_MONITOR = 0x00000001;

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        public static readonly IntPtr AGENT_EVENT_TAG = new IntPtr(0x46524545); // "FREE"

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(POINT Point);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindowW(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        /// <summary>Center of the real taskbar Start button, in physical screen pixels.</summary>
        public static bool TryGetStartButtonCenter(out int x, out int y)
        {
            x = 0; y = 0;
            try
            {
                IntPtr tray = FindWindowW("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero) return false;
                IntPtr start = FindWindowExW(tray, IntPtr.Zero, "Start", null);
                if (start == IntPtr.Zero) return false;
                RECT r;
                if (!GetWindowRect(start, out r)) return false;
                if (r.Right <= r.Left || r.Bottom <= r.Top) return false;
                x = (r.Left + r.Right) / 2;
                y = (r.Top + r.Bottom) / 2;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Bounding box of the open Start / Search / shell flyout panel that
        /// lives in a higher z-band than normal topmost windows (so an
        /// overlay cannot paint over it, only beside it).
        /// </summary>
        public static bool TryGetShellPanelRect(out int left, out int top, out int width, out int height)
        {
            left = top = width = height = 0;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                string proc = (GetWindowProcessName(fg) ?? "").ToLowerInvariant();
                string title = (GetWindowTitle(fg) ?? "").Trim().ToLowerInvariant();
                bool panelProc = proc == "startmenuexperiencehost" || proc == "searchhost"
                    || proc == "searchapp" || proc == "shellexperiencehost";
                if (!panelProc && title != "start" && title != "search") return false;
                return TryGetWindowRect(fg, out left, out top, out width, out height);
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        /// <summary>True when the taskbar is configured to auto-hide.</summary>
        public static bool IsTaskbarAutoHidden()
        {
            try
            {
                APPBARDATA abd = new APPBARDATA();
                abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
                IntPtr r = SHAppBarMessage(0x00000004, ref abd); // ABM_GETSTATE
                return (r.ToInt64() & 0x00000001) != 0;          // ABS_AUTOHIDE
            }
            catch { return false; }
        }

        /// <summary>Physical-pixel bounds of any top-level window.</summary>
        public static bool TryGetWindowRect(IntPtr hwnd, out int left, out int top, out int width, out int height)
        {
            left = top = width = height = 0;
            try
            {
                if (hwnd == IntPtr.Zero) return false;
                RECT r;
                if (!GetWindowRect(hwnd, out r)) return false;
                left = r.Left; top = r.Top;
                width = r.Right - r.Left; height = r.Bottom - r.Top;
                return width > 0 && height > 0;
            }
            catch { return false; }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern short VkKeyScan(char ch);

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public int mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public static void MakeClickThrough(Window window)
        {
            var helper = new WindowInteropHelper(window);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero) return;
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            ex |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLong(hwnd, GWL_EXSTYLE, ex);
        }

        /// <summary>
        /// Keeps the overlay out of Alt+Tab and lets clicks pass through to apps.
        /// Call with clickThrough=false only while the pointer is over an
        /// interactive piece of the overlay (the pill Stop button).
        /// </summary>
        public static void SetOverlayClickThrough(Window window, bool clickThrough)
        {
            try
            {
                var helper = new WindowInteropHelper(window);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                int want = ex | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                if (clickThrough) want |= WS_EX_TRANSPARENT;
                else want &= ~WS_EX_TRANSPARENT;
                if (want != ex)
                {
                    SetWindowLong(hwnd, GWL_EXSTYLE, want);
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                }
            }
            catch { }
        }

        /// <summary>
        /// Keeps the companion overlay above other topmost windows (taskbar
        /// flyouts, notifications, other always-on-top apps) without moving
        /// it, changing focus, or letting it drop behind the popover.
        /// </summary>
        public static void ReassertTopmost(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
            }
            catch { }
        }

        /// <summary>Temporarily lets a click fall through one of our own floating windows.</summary>
        public static void SetHwndClickThrough(IntPtr hwnd, bool through)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                int want = through ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
                if (want != ex)
                {
                    SetWindowLong(hwnd, GWL_EXSTYLE, want);
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
                }
            }
            catch { }
        }

        public static bool IsWindowAlive(IntPtr hwnd)
        {
            try { return hwnd != IntPtr.Zero && IsWindow(hwnd); }
            catch { return false; }
        }

        /// <summary>Repositions a native window without touching z-order or activation.</summary>
        public static void SetWindowBounds(IntPtr hwnd, int x, int y, int width, int height)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                SetWindowPos(hwnd, IntPtr.Zero, x, y, Math.Max(1, width), Math.Max(1, height),
                    SWP_NOZORDER | SWP_NOACTIVATE);
            }
            catch { }
        }

        public static IntPtr GetRootWindow(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return IntPtr.Zero;
                IntPtr root = GetAncestor(hwnd, 2); // GA_ROOT
                return root != IntPtr.Zero ? root : hwnd;
            }
            catch { return hwnd; }
        }

        public static bool IsOwnProcessWindow(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                return pid != 0 && (int)pid == Process.GetCurrentProcess().Id;
            }
            catch { return false; }
        }

        public static string GetWindowTitle(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                var sb = new StringBuilder(512);
                GetWindowText(hwnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        public static string GetWindowClass(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                var sb = new StringBuilder(256);
                GetClassName(hwnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        public static string GetWindowProcessName(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName ?? "";
            }
            catch { return ""; }
        }

        public static bool IsDesktopWindow(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return true;
                string cls = GetWindowClass(hwnd);
                return string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>Top-level window that would receive a click at a physical screen point.</summary>
        public static IntPtr RootWindowAtPoint(int x, int y)
        {
            try
            {
                POINT p;
                p.X = x;
                p.Y = y;
                return GetRootWindow(WindowFromPoint(p));
            }
            catch { return IntPtr.Zero; }
        }

        /// <summary>
        /// Last regular app window behind our own UI (top of z-order, skipping
        /// our windows, the taskbar, the desktop and shell search surfaces).
        /// Used as a fallback target when the user submits a task from the
        /// popover and the brain acts on the app that was in front before.
        /// </summary>
        public static IntPtr TopAppWindow()
        {
            try
            {
                IntPtr found = IntPtr.Zero;
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    try
                    {
                        if (!IsWindowVisible(h)) return true;
                        int ex = GetWindowLong(h, GWL_EXSTYLE);
                        if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
                        string cls = GetWindowClass(h);
                        if (string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cls, "Cua.AgentCursorOverlay", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cls, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase)) return true;
                        if (IsOwnProcessWindow(h)) return true;
                        string title = GetWindowTitle(h).Trim();
                        if (title.Length == 0) return true;
                        string lowTitle = title.ToLowerInvariant();
                        if (lowTitle == "start" || lowTitle == "search" || lowTitle == "program manager") return true;
                        string proc = GetWindowProcessName(h).ToLowerInvariant();
                        if (proc == "startmenuexperiencehost" || proc == "searchhost" || proc == "searchapp"
                            || proc == "shellexperiencehost") return true;
                        RECT r;
                        if (!GetWindowRect(h, out r) || r.Right - r.Left < 120 || r.Bottom - r.Top < 80) return true;
                        found = h;
                        return false;
                    }
                    catch { return true; }
                }, IntPtr.Zero);
                return found;
            }
            catch { return IntPtr.Zero; }
        }

        /// <summary>Keeps the companion overlay out of screen captures sent to the brain.</summary>
        public static void ExcludeFromCapture(Window window)
        {
            try
            {
                if (string.Equals(Environment.GetEnvironmentVariable("SKYDROP_SHOW_IN_CAPTURE"), "1", StringComparison.Ordinal)) return;
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                if (!SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE))
                {
                    SetWindowDisplayAffinity(hwnd, WDA_MONITOR);
                }
            }
            catch { }
        }

        /// <summary>
        /// Brings one of our windows to the foreground and gives it keyboard
        /// focus even when another app owns the foreground. Needed when the
        /// popover opens from the drop's low-level mouse hook or a hotkey,
        /// where Windows' foreground lock would otherwise drop keystrokes into
        /// whatever app was active before.
        /// </summary>
        public static void ForceForeground(Window window)
        {
            try
            {
                if (window == null) return;
                var helper = new WindowInteropHelper(window);
                IntPtr hwnd = helper.Handle;
                if (hwnd == IntPtr.Zero) return;
                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out fgPid);
                uint thisThread = GetCurrentThreadId();
                bool attached = false;
                if (fgThread != 0 && fgThread != thisThread)
                {
                    attached = AttachThreadInput(thisThread, fgThread, true);
                }
                try
                {
                    ShowWindow(hwnd, 5); // SW_SHOW
                    BringWindowToTop(hwnd);
                    if (!SetForegroundWindow(hwnd))
                    {
                        SwitchToThisWindow(hwnd, false);
                        SetForegroundWindow(hwnd);
                    }
                    window.Focus();
                }
                finally
                {
                    if (attached) AttachThreadInput(thisThread, fgThread, false);
                }
            }
            catch { }
        }

        public static IntPtr GetForegroundHwnd()
        {
            return GetForegroundWindow();
        }

        /// <summary>
        /// Gives focus back to the window that was in front before a click on
        /// our popover took it (for example when allowing a mid-task
        /// confirmation while the brain is typing into another app).
        /// </summary>
        public static void RestoreForeground(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                if (GetForegroundWindow() == hwnd) return;
                if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
                uint pid;
                uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                uint thisThread = GetCurrentThreadId();
                bool attached = false;
                if (fgThread != 0 && fgThread != thisThread)
                {
                    attached = AttachThreadInput(thisThread, fgThread, true);
                }
                try
                {
                    if (!SetForegroundWindow(hwnd))
                    {
                        BringWindowToTop(hwnd);
                        SetForegroundWindow(hwnd);
                        if (GetForegroundWindow() != hwnd) SwitchToThisWindow(hwnd, false);
                    }
                }
                finally
                {
                    if (attached) AttachThreadInput(thisThread, fgThread, false);
                }
            }
            catch { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        /// <summary>Ask DWM for a dark title bar on the secondary windows (Windows 10 2004+/11).</summary>
        /// <summary>Sets the immersive title-bar mode: dark chrome on light text (Windows 10 2004+ attr 20, else 19).</summary>
        public static void UseDarkTitleBar(Window window, bool dark = true)
        {
            try
            {
                if (window == null) return;
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int on = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
                }
            }
            catch { }
        }

        public static string GetForegroundProcessName()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return null;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return null;
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName;
                }
            }
            catch { return null; }
        }

        public static string GetForegroundWindowTitle()
        {
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return "";
                var sb = new StringBuilder(512);
                GetWindowText(hwnd, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        /// <summary>
        /// Finds a visible top-level window belonging to the app the user
        /// asked to open (matching its process name or window title). Used
        /// to wait until a freshly launched app is really on screen and
        /// ready for the next typing step.
        /// </summary>
        public static IntPtr FindAppWindow(string name)
        {
            try
            {
                string wanted = (name ?? "").Trim().ToLowerInvariant();
                if (wanted.EndsWith(".exe")) wanted = wanted.Substring(0, wanted.Length - 4);
                if (wanted.Length == 0) return IntPtr.Zero;
                int ownPid = Process.GetCurrentProcess().Id;
                IntPtr best = IntPtr.Zero;
                int bestScore = 0;
                IntPtr foreground = GetForegroundWindow();
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    try
                    {
                        if (!IsWindowVisible(h)) return true;
                        var sb = new StringBuilder(512);
                        GetWindowText(h, sb, sb.Capacity);
                        string title = sb.ToString().Trim();
                        if (title.Length == 0 || string.Equals(title, "Program Manager", StringComparison.OrdinalIgnoreCase)) return true;
                        uint pid;
                        GetWindowThreadProcessId(h, out pid);
                        if (pid == 0 || (int)pid == ownPid) return true;
                        string proc = "";
                        try { using (Process p = Process.GetProcessById((int)pid)) { proc = p.ProcessName ?? ""; } } catch { }
                        string lowProc = proc.ToLowerInvariant();
                        string lowTitle = title.ToLowerInvariant();
                        int score = 0;
                        if (lowProc == wanted || lowTitle == wanted || lowTitle == wanted + " - notepad") score = 30;
                        else if (lowProc.Contains(wanted) || lowTitle.Contains(wanted)) score = 20;
                        else if (lowProc.Length >= 4 && wanted.Contains(lowProc)) score = 12;
                        if (score > 0)
                        {
                            if (h == foreground) score += 5;
                            if (score > bestScore) { bestScore = score; best = h; }
                        }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
                return best;
            }
            catch { return IntPtr.Zero; }
        }

        public static List<string> ListVisibleApps()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.ProcessName))
                        {
                            string n = p.ProcessName;
                            if (!string.Equals(n, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(n, "WindowsTerminal", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(n, "Skydrop", StringComparison.OrdinalIgnoreCase))
                            {
                                set.Add(n);
                            }
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            var list = new List<string>(set);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public class CapturedScreen
        {
            public byte[] Jpeg;
            public int FrameWidth;
            public int FrameHeight;
            public int ScreenLeft;
            public int ScreenTop;
            public int ScreenWidth;
            public int ScreenHeight;
        }

        public class DisplayInfo
        {
            public int Id;
            public string DeviceName;
            public Rectangle Bounds;
            public bool IsPrimary;
        }

        /// <summary>An id for a monitor that stays the same across calls (1..N from \\.\DISPLAY1).</summary>
        public static int DisplayId(Screen s, int fallbackIndex)
        {
            try
            {
                string name = s.DeviceName ?? "";
                int i = name.LastIndexOf("DISPLAY", StringComparison.OrdinalIgnoreCase);
                if (i >= 0)
                {
                    string digits = name.Substring(i + 7).Trim();
                    int n;
                    if (int.TryParse(digits, out n) && n > 0) return n;
                }
            }
            catch { }
            return fallbackIndex + 1;
        }

        public static List<DisplayInfo> AllDisplays()
        {
            var list = new List<DisplayInfo>();
            try
            {
                Screen[] screens = Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    Screen s = screens[i];
                    list.Add(new DisplayInfo
                    {
                        Id = DisplayId(s, i),
                        DeviceName = s.DeviceName,
                        Bounds = s.Bounds,
                        IsPrimary = s.Primary
                    });
                }
            }
            catch { }
            if (list.Count == 0)
            {
                Rectangle b = PrimaryBounds();
                list.Add(new DisplayInfo { Id = 1, DeviceName = @"\\.\DISPLAY1", Bounds = b, IsPrimary = true });
            }
            return list;
        }

        public static DisplayInfo PrimaryDisplay()
        {
            List<DisplayInfo> all = AllDisplays();
            foreach (DisplayInfo d in all) if (d.IsPrimary) return d;
            return all[0];
        }

        /// <summary>The monitor under the mouse pointer (what the user is working on).</summary>
        public static DisplayInfo CursorDisplay()
        {
            try
            {
                Screen s = Screen.FromPoint(System.Windows.Forms.Cursor.Position);
                List<DisplayInfo> all = AllDisplays();
                foreach (DisplayInfo d in all)
                {
                    if (d.DeviceName == s.DeviceName) return d;
                }
                return new DisplayInfo { Id = DisplayId(s, 0), DeviceName = s.DeviceName, Bounds = s.Bounds, IsPrimary = s.Primary };
            }
            catch
            {
                return PrimaryDisplay();
            }
        }

        public static DisplayInfo DisplayContaining(int x, int y)
        {
            try
            {
                Screen s = Screen.FromPoint(new System.Drawing.Point(x, y));
                List<DisplayInfo> all = AllDisplays();
                foreach (DisplayInfo d in all)
                {
                    if (d.DeviceName == s.DeviceName) return d;
                }
            }
            catch { }
            return PrimaryDisplay();
        }

        public static Rectangle CursorWorkArea()
        {
            try { return Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea; }
            catch { return SystemInformation.WorkingArea; }
        }

        public static Rectangle PrimaryBounds()
        {
            Screen s = Screen.PrimaryScreen;
            return s != null ? s.Bounds : new Rectangle(0, 0, 1920, 1080);
        }

        public static CapturedScreen CapturePrimaryJpeg(int maxEdge, int jpegQuality)
        {
            return CaptureJpeg(PrimaryBounds(), maxEdge, jpegQuality);
        }

        /// <summary>Capture one monitor (physical pixel bounds) downscaled to maxEdge and JPEG encoded.</summary>
        public static CapturedScreen CaptureJpeg(Rectangle b, int maxEdge, int jpegQuality)
        {
            if (b.Width <= 0 || b.Height <= 0) b = PrimaryBounds();
            using (Bitmap raw = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(raw))
                {
                    g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
                }

                int fw = b.Width;
                int fh = b.Height;
                int longest = Math.Max(fw, fh);
                Bitmap target = raw;
                bool ownsTarget = false;
                if (maxEdge > 0 && longest > maxEdge)
                {
                    double ratio = (double)maxEdge / (double)longest;
                    fw = Math.Max(1, (int)Math.Round(fw * ratio));
                    fh = Math.Max(1, (int)Math.Round(fh * ratio));
                    target = new Bitmap(fw, fh, PixelFormat.Format24bppRgb);
                    ownsTarget = true;
                    using (Graphics g2 = Graphics.FromImage(target))
                    {
                        g2.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g2.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                        g2.CompositingQuality = CompositingQuality.HighSpeed;
                        g2.DrawImage(raw, 0, 0, fw, fh);
                    }
                }
                try
                {
                    byte[] jpeg;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        ImageCodecInfo codec = FindJpegCodec();
                        if (codec != null)
                        {
                            EncoderParameters ep = new EncoderParameters(1);
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Max(10, Math.Min(100, jpegQuality)));
                            target.Save(ms, codec, ep);
                        }
                        else
                        {
                            target.Save(ms, ImageFormat.Jpeg);
                        }
                        jpeg = ms.ToArray();
                    }
                    return new CapturedScreen
                    {
                        Jpeg = jpeg,
                        FrameWidth = fw,
                        FrameHeight = fh,
                        ScreenLeft = b.Left,
                        ScreenTop = b.Top,
                        ScreenWidth = b.Width,
                        ScreenHeight = b.Height
                    };
                }
                finally
                {
                    if (ownsTarget) target.Dispose();
                }
            }
        }

        private static ImageCodecInfo FindJpegCodec()
        {
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
            {
                if (c.MimeType == "image/jpeg") return c;
            }
            return null;
        }

        private static void ToAbsolute(int screenX, int screenY, out int absX, out int absY)
        {
            // SendInput's absolute coordinate space spans the whole virtual desktop,
            // so secondary monitors to the left/above the primary map correctly too.
            Rectangle vs = SystemInformation.VirtualScreen;
            int vx = vs.Left;
            int vy = vs.Top;
            int vw = Math.Max(1, vs.Width - 1);
            int vh = Math.Max(1, vs.Height - 1);
            int cx = Math.Max(vs.Left, Math.Min(vs.Right - 1, screenX));
            int cy = Math.Max(vs.Top, Math.Min(vs.Bottom - 1, screenY));
            absX = (int)Math.Round(((double)(cx - vx) / vw) * 65535.0);
            absY = (int)Math.Round(((double)(cy - vy) / vh) * 65535.0);
        }

        private static bool IsExtendedKey(ushort vk)
        {
            return vk == 0x5B || vk == 0x5C || vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28 ||
                   vk == 0x21 || vk == 0x22 || vk == 0x23 || vk == 0x24 || vk == 0x2D || vk == 0x2E || vk == 0xA3 || vk == 0xA5;
        }

        public static uint MoveMouse(int screenX, int screenY)
        {
            int ax, ay;
            ToAbsolute(screenX, screenY, out ax, out ay);
            var inp = new INPUT[]
            {
                new INPUT
                {
                    type = INPUT_MOUSE,
                    U = new InputUnion
                    {
                        mi = new MOUSEINPUT { dx = ax, dy = ay, dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE, dwExtraInfo = AGENT_EVENT_TAG }
                    }
                }
            };
            return SendInput((uint)inp.Length, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static uint SmoothMoveMouse(int targetX, int targetY)
        {
            POINT start;
            if (!GetCursorPos(out start))
            {
                return MoveMouse(targetX, targetY);
            }
            double dx = targetX - start.X;
            double dy = targetY - start.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 2.0) return MoveMouse(targetX, targetY);

            // Same curved, eased, human-like trajectory as the companion drop:
            // a quadratic Bezier that arcs upward, eased in/out over ~0.55-1.2s.
            double nx = -dy / dist, ny = dx / dist;
            if (ny > 0 || (ny == 0 && nx > 0)) { nx = -nx; ny = -ny; }
            double lift = Math.Min(dist * 0.22, 110.0);
            double cx = start.X + dx * 0.5 + nx * lift;
            double cy = start.Y + dy * 0.5 + ny * lift;
            double dur = Math.Min(Math.Max(dist / 900.0, 0.55), 1.2);
            int steps = Math.Max(18, Math.Min(70, (int)Math.Round(dur / 0.012)));
            Stopwatch sw = Stopwatch.StartNew();
            uint last = 0;
            for (int i = 1; i <= steps; i++)
            {
                double u = (double)i / steps;
                double e = u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3.0) / 2.0;
                double inv = 1.0 - e;
                // Subtle organic drift so the path is not mechanically perfect.
                double wobble = Math.Sin(u * Math.PI * 2.0) * Math.Min(3.0, dist * 0.004);
                double px = inv * inv * start.X + 2.0 * inv * e * cx + e * e * targetX + nx * wobble * (1.0 - 0.5 * e);
                double py = inv * inv * start.Y + 2.0 * inv * e * cy + e * e * targetY + ny * wobble * (1.0 - 0.5 * e);
                double targetMs = u * dur * 1000.0;
                double wait = targetMs - sw.Elapsed.TotalMilliseconds;
                if (wait > 0.5) Thread.Sleep((int)wait);
                last = MoveMouse((int)Math.Round(px), (int)Math.Round(py));
                if (last == 0) return 0;
            }
            last = MoveMouse(targetX, targetY);
            return last;
        }

        public static bool ClickMouse(int screenX, int screenY, string button, int count, out int err)
        {
            err = 0;
            if (SmoothMoveMouse(screenX, screenY) == 0) { err = Marshal.GetLastWin32Error(); return false; }
            Thread.Sleep(45);
            return ClickMouseHere(button, count, out err);
        }

        /// <summary>Click at the pointer's current position (after the drop/cursor flight has landed).</summary>
        public static bool ClickMouseHere(string button, int count, out int err)
        {
            err = 0;
            uint down = MOUSEEVENTF_LEFTDOWN;
            uint up = MOUSEEVENTF_LEFTUP;
            if (button == "right") { down = MOUSEEVENTF_RIGHTDOWN; up = MOUSEEVENTF_RIGHTUP; }
            else if (button == "middle") { down = MOUSEEVENTF_MIDDLEDOWN; up = MOUSEEVENTF_MIDDLEUP; }

            for (int i = 0; i < Math.Max(1, count); i++)
            {
                // Press and release separately with a short human hold. A
                // zero-length batched click is ignored by some shell surfaces
                // such as the auto-hidden taskbar Start button.
                var press = new INPUT[]
                {
                    new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = down, dwExtraInfo = AGENT_EVENT_TAG } } }
                };
                if (SendInput(1, press, Marshal.SizeOf(typeof(INPUT))) < 1) { err = Marshal.GetLastWin32Error(); return false; }
                Thread.Sleep(75);
                var release = new INPUT[]
                {
                    new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = up, dwExtraInfo = AGENT_EVENT_TAG } } }
                };
                if (SendInput(1, release, Marshal.SizeOf(typeof(INPUT))) < 1) { err = Marshal.GetLastWin32Error(); return false; }
                if (i + 1 < count) Thread.Sleep(65);
            }
            return true;
        }

        public static void DragMouse(int x1, int y1, int x2, int y2)
        {
            MoveMouse(x1, y1);
            Thread.Sleep(40);
            var down = new INPUT[]
            {
                new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN, dwExtraInfo = AGENT_EVENT_TAG } } }
            };
            SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));
            Thread.Sleep(55);
            int steps = 22;
            for (int i = 1; i <= steps; i++)
            {
                double u = (double)i / steps;
                double e = u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3.0) / 2.0;
                int ix = (int)Math.Round(x1 + (x2 - x1) * e);
                int iy = (int)Math.Round(y1 + (y2 - y1) * e);
                MoveMouse(ix, iy);
                Thread.Sleep(16);
            }
            Thread.Sleep(40);
            var up = new INPUT[]
            {
                new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP, dwExtraInfo = AGENT_EVENT_TAG } } }
            };
            SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void ScrollMouse(int deltaY)
        {
            var inp = new INPUT[]
            {
                new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { mouseData = deltaY, dwFlags = MOUSEEVENTF_WHEEL, dwExtraInfo = AGENT_EVENT_TAG } } }
            };
            SendInput((uint)inp.Length, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static bool TypeUnicode(string text, Func<bool> shouldStop, out int err)
        {
            err = 0;
            if (string.IsNullOrEmpty(text)) return true;
            foreach (char ch in text)
            {
                if (shouldStop != null && shouldStop()) return true;
                if (ch == '\r') continue;
                if (ch == '\n') { if (!TapVk(0x0D, out err)) return false; continue; }
                if (ch == '\t') { if (!TapVk(0x09, out err)) return false; continue; }
                var inp = new INPUT[]
                {
                    new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE, dwExtraInfo = AGENT_EVENT_TAG } } },
                    new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP, dwExtraInfo = AGENT_EVENT_TAG } } }
                };
                uint sent = SendInput((uint)inp.Length, inp, Marshal.SizeOf(typeof(INPUT)));
                if (sent < (uint)inp.Length) { err = Marshal.GetLastWin32Error(); return false; }
                Thread.Sleep(26);
            }
            return true;
        }

        public static bool TapVk(ushort vk, out int err)
        {
            err = 0;
            uint ext = IsExtendedKey(vk) ? KEYEVENTF_EXTENDEDKEY : 0;
            var down = new INPUT[] { new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = ext, dwExtraInfo = AGENT_EVENT_TAG } } } };
            var up = new INPUT[] { new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = ext | KEYEVENTF_KEYUP, dwExtraInfo = AGENT_EVENT_TAG } } } };
            if (SendInput(1, down, Marshal.SizeOf(typeof(INPUT))) == 0) { err = Marshal.GetLastWin32Error(); return false; }
            Thread.Sleep(45);
            if (SendInput(1, up, Marshal.SizeOf(typeof(INPUT))) == 0) { err = Marshal.GetLastWin32Error(); return false; }
            return true;
        }

        public static bool PressCombo(string[] keys, out int err)
        {
            err = 0;
            var vks = new List<ushort>();
            foreach (string raw in keys)
            {
                ushort vk = MapKey(raw);
                if (vk == 0) return false;
                vks.Add(vk);
            }
            if (vks.Count == 0) return false;
            var downs = new List<INPUT>();
            for (int i = 0; i < vks.Count; i++)
            {
                uint ext = IsExtendedKey(vks[i]) ? KEYEVENTF_EXTENDEDKEY : 0;
                downs.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vks[i], dwFlags = ext, dwExtraInfo = AGENT_EVENT_TAG } } });
            }
            var downArr = downs.ToArray();
            if (SendInput((uint)downArr.Length, downArr, Marshal.SizeOf(typeof(INPUT))) < (uint)downArr.Length)
            {
                err = Marshal.GetLastWin32Error();
                return false;
            }
            Thread.Sleep(60);
            var ups = new List<INPUT>();
            for (int i = vks.Count - 1; i >= 0; i--)
            {
                uint ext = IsExtendedKey(vks[i]) ? KEYEVENTF_EXTENDEDKEY : 0;
                ups.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vks[i], dwFlags = ext | KEYEVENTF_KEYUP, dwExtraInfo = AGENT_EVENT_TAG } } });
            }
            var upArr = ups.ToArray();
            if (SendInput((uint)upArr.Length, upArr, Marshal.SizeOf(typeof(INPUT))) < (uint)upArr.Length)
            {
                err = Marshal.GetLastWin32Error();
                return false;
            }
            return true;
        }

        /// <summary>Holds or releases one key (for hold/release command pairs).</summary>
        public static bool SetKeyHeld(string name, bool down, out int err)
        {
            err = 0;
            ushort vk = MapKey(name);
            if (vk == 0) { err = 87; return false; }
            uint flags = IsExtendedKey(vk) ? KEYEVENTF_EXTENDEDKEY : 0;
            if (!down) flags |= KEYEVENTF_KEYUP;
            var inp = new INPUT[]
            {
                new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags, dwExtraInfo = AGENT_EVENT_TAG } } }
            };
            if (SendInput(1, inp, Marshal.SizeOf(typeof(INPUT))) == 0) { err = Marshal.GetLastWin32Error(); return false; }
            return true;
        }

        /// <summary>Holds or releases one mouse button at the pointer (for drag-by-hold).</summary>
        public static bool SetMouseHeld(string button, bool down, out int err)
        {
            err = 0;
            uint flag;
            if (button == "right") flag = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP;
            else if (button == "middle") flag = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP;
            else flag = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP;
            var inp = new INPUT[]
            {
                new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flag, dwExtraInfo = AGENT_EVENT_TAG } } }
            };
            if (SendInput(1, inp, Marshal.SizeOf(typeof(INPUT))) == 0) { err = Marshal.GetLastWin32Error(); return false; }
            return true;
        }

        private static ushort MapKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 0;
            string k = raw.Trim().ToLowerInvariant();
            switch (k)
            {
                case "ctrl": case "control": case "lctrl": return 0x11;
                case "shift": case "lshift": return 0x10;
                case "alt": case "option": case "lalt": return 0x12;
                case "win": case "lwin": case "windows": case "cmd": case "super": case "command": case "meta": return 0x5B;
                case "enter": case "return": return 0x0D;
                case "tab": return 0x09;
                case "esc": case "escape": return 0x1B;
                case "space": return 0x20;
                case "backspace": return 0x08;
                case "delete": case "del": return 0x2E;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": case "pgup": return 0x21;
                case "pagedown": case "pgdn": return 0x22;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
                case "f1": return 0x70; case "f2": return 0x71; case "f3": return 0x72; case "f4": return 0x73;
                case "f5": return 0x74; case "f6": return 0x75; case "f7": return 0x76; case "f8": return 0x77;
                case "f9": return 0x78; case "f10": return 0x79; case "f11": return 0x7A; case "f12": return 0x7B;
            }
            if (k.Length == 1)
            {
                char c = k[0];
                if (c >= 'a' && c <= 'z') return (ushort)char.ToUpperInvariant(c);
                if (c >= '0' && c <= '9') return (ushort)c;
                short scanned = VkKeyScan(c);
                if (scanned != -1) return (ushort)(scanned & 0xFF);
            }
            return 0;
        }

        public static System.Windows.Media.ImageSource LoadWpfAppIcon()
        {
            try
            {
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "skydrop.ico");
                if (File.Exists(icoPath))
                {
                    return new System.Windows.Media.Imaging.BitmapImage(new Uri(icoPath, UriKind.Absolute));
                }
            }
            catch { }
            return null;
        }

        public static Icon CreateSkydropTrayIcon()
        {
            try
            {
                string trayIco = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "skydrop-tray.ico");
                if (File.Exists(trayIco))
                {
                    return new Icon(trayIco, 32, 32);
                }
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "skydrop.ico");
                if (File.Exists(icoPath))
                {
                    return new Icon(icoPath, 32, 32);
                }
            }
            catch { }
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddBezier(new PointF(5, 4), new PointF(20, 6), new PointF(29, 13), new PointF(25, 22));
                    path.AddBezier(new PointF(25, 22), new PointF(21, 30), new PointF(10, 29), new PointF(8, 20));
                    path.AddBezier(new PointF(8, 20), new PointF(6, 13), new PointF(5, 8), new PointF(5, 4));
                    path.CloseFigure();

                    using (LinearGradientBrush brush = new LinearGradientBrush(
                        new Rectangle(4, 4, 24, 24),
                        System.Drawing.Color.FromArgb(255, 255, 134, 92),
                        System.Drawing.Color.FromArgb(255, 232, 85, 50),
                        45f))
                    {
                        g.FillPath(brush, path);
                    }
                    using (Pen pen = new Pen(System.Drawing.Color.White, 2.2f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
                using (SolidBrush shine = new SolidBrush(System.Drawing.Color.FromArgb(145, 255, 220, 205)))
                {
                    g.FillEllipse(shine, 14, 13, 6, 7);
                }
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        public class EscapeMonitor : IDisposable
        {
            private IntPtr _hookId = IntPtr.Zero;
            private LowLevelKeyboardProc _proc;
            private long _lastEscTick = 0;
            public event Action DoubleEscapePressed;

            public void Start()
            {
                if (_hookId != IntPtr.Zero) return;
                _proc = HookCallback;
                using (Process cur = Process.GetCurrentProcess())
                using (ProcessModule mod = cur.MainModule)
                {
                    _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(mod.ModuleName), 0);
                }
            }

            private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0 && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
                {
                    KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (kb.vkCode == VK_ESCAPE && kb.dwExtraInfo != AGENT_EVENT_TAG)
                    {
                        long now = Environment.TickCount;
                        if (now - _lastEscTick > 0 && now - _lastEscTick <= 550)
                        {
                            _lastEscTick = 0;
                            var handler = DoubleEscapePressed;
                            if (handler != null) handler();
                        }
                        else
                        {
                            _lastEscTick = now;
                        }
                    }
                }
                return CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            public void Dispose()
            {
                if (_hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            }
        }

        /// <summary>
        /// Low-level mouse hook for the drop: sees user clicks over the drop even
        /// though the overlay window is click-through, ignores synthetic clicks
        /// generated by Skydrop itself, and lets the owner swallow a click.
        /// </summary>
        public class DropClickMonitor : IDisposable
        {
            private IntPtr _hookId = IntPtr.Zero;
            private LowLevelMouseProc _proc;
            private bool _swallowUp = false;
            public Func<int, int, bool> LeftDown;

            public void Start()
            {
                if (_hookId != IntPtr.Zero) return;
                _proc = HookCallback;
                using (Process cur = Process.GetCurrentProcess())
                using (ProcessModule mod = cur.MainModule)
                {
                    _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(mod.ModuleName), 0);
                }
            }

            private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0)
                {
                    MSLLHOOKSTRUCT ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    // Ignore clicks Skydrop itself sends (tagged AGENT_EVENT_TAG);
                    // other clicks are real user input.
                    bool synthetic = AGENT_EVENT_TAG != IntPtr.Zero &&
                        ms.dwExtraInfo == (UIntPtr)unchecked((ulong)AGENT_EVENT_TAG.ToInt64());
                    if (wParam == (IntPtr)WM_LBUTTONDOWN)
                    {
                        if (!synthetic)
                        {
                            var h = LeftDown;
                            if (h != null && h(ms.pt.X, ms.pt.Y))
                            {
                                _swallowUp = true;
                                return (IntPtr)1;
                            }
                        }
                    }
                    else if (wParam == (IntPtr)WM_LBUTTONUP && _swallowUp)
                    {
                        _swallowUp = false;
                        return (IntPtr)1;
                    }
                }
                return CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            public void Dispose()
            {
                if (_hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            }
        }
    }
}
