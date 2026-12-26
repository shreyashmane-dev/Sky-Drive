using System;
using System.Collections.Generic;
using System.Windows.Automation;

namespace FreefallWin
{
    /// <summary>One on-screen UI Automation element with its physical-pixel bounds.</summary>
    public class UiaItem
    {
        public string Name = "";
        public string Kind = "";
        public double X, Y, W, H;

        public double CenterX { get { return X + W / 2.0; } }
        public double CenterY { get { return Y + H / 2.0; } }
    }

    /// <summary>
    /// Small read-only UI Automation helpers used to find real controls (the
    /// Start search box, Calculator keys) so the app can click them with the
    /// real pointer instead of guessing or typing shortcuts.
    /// </summary>
    public static class Uia
    {
        public static List<UiaItem> Descendants(IntPtr hwnd, int max)
        {
            var items = new List<UiaItem>();
            if (hwnd == IntPtr.Zero) return items;
            try
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                if (root == null) return items;
                AutomationElementCollection all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                int count = all.Count;
                if (count > max) count = max;
                for (int i = 0; i < count; i++)
                {
                    try { AddItem(items, all[i]); } catch { }
                }
            }
            catch { }
            return items;
        }

        private static void AddItem(List<UiaItem> items, AutomationElement el)
        {
            System.Windows.Rect r;
            try { r = el.Current.BoundingRectangle; } catch { return; }
            if (r.IsEmpty || double.IsNaN(r.X) || double.IsNaN(r.Y) || double.IsInfinity(r.X) || double.IsInfinity(r.Y)
                || r.Width <= 1 || r.Height <= 1) return;
            string typeName = "";
            try
            {
                ControlType ct = el.Current.ControlType;
                if (ct != null && ct.ProgrammaticName != null)
                    typeName = ct.ProgrammaticName.Replace("ControlType.", "");
            }
            catch { }
            string name = "";
            try { name = el.Current.Name ?? ""; } catch { }
            items.Add(new UiaItem { Name = name, Kind = typeName, X = r.X, Y = r.Y, W = r.Width, H = r.Height });
        }

        /// <summary>The Search box of the open Start menu (foreground window).</summary>
        public static UiaItem FindForegroundSearchBox()
        {
            IntPtr fg = Win32.GetForegroundHwnd();
            return FindEdit(fg, "search");
        }

        public static UiaItem FindEdit(IntPtr hwnd, string nameHint)
        {
            List<UiaItem> items = Descendants(hwnd, 200);
            UiaItem fallback = null;
            foreach (UiaItem it in items)
            {
                if (it.Kind != "Edit") continue;
                if (!string.IsNullOrEmpty(nameHint)
                    && (it.Name ?? "").IndexOf(nameHint, StringComparison.OrdinalIgnoreCase) >= 0)
                    return it;
                if (fallback == null) fallback = it;
            }
            return fallback;
        }

        /// <summary>Elements under the first top-level window whose title contains the text.</summary>
        public static List<UiaItem> WindowItems(string windowTitleContains, int max)
        {
            var items = new List<UiaItem>();
            if (string.IsNullOrEmpty(windowTitleContains)) return items;
            try
            {
                AutomationElement root = AutomationElement.RootElement;
                AutomationElementCollection wins = root.FindAll(TreeScope.Children, Condition.TrueCondition);
                for (int i = 0; i < wins.Count; i++)
                {
                    AutomationElement w = wins[i];
                    try
                    {
                        System.Windows.Rect wr = w.Current.BoundingRectangle;
                        if (wr.IsEmpty || double.IsNaN(wr.Width) || wr.Width <= 0 || wr.Height <= 0) continue;
                        string nm = w.Current.Name ?? "";
                        if (nm.IndexOf(windowTitleContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        AutomationElementCollection desc = w.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                        int n = desc.Count;
                        if (n > max) n = max;
                        for (int j = 0; j < n; j++)
                        {
                            try { AddItem(items, desc[j]); } catch { }
                        }
                        if (items.Count > 0) return items;
                    }
                    catch { }
                }
            }
            catch { }
            return items;
        }

        public static Dictionary<string, UiaItem> ButtonsByTitle(string windowTitleContains)
        {
            var map = new Dictionary<string, UiaItem>(StringComparer.OrdinalIgnoreCase);
            foreach (UiaItem it in WindowItems(windowTitleContains, 400))
            {
                if (it.Kind != "Button" || string.IsNullOrEmpty(it.Name)) continue;
                if (!map.ContainsKey(it.Name)) map[it.Name] = it;
            }
            return map;
        }

        /// <summary>
        /// Reads the Calculator display text (UIA exposes it as "Display is 4").
        /// Returns null when the display cannot be read.
        /// </summary>
        public static string CalculatorDisplay()
        {
            try
            {
                const string prefix = "Display is ";
                foreach (UiaItem it in WindowItems("Calculator", 400))
                {
                    if (it.Kind != "Text" || string.IsNullOrEmpty(it.Name)) continue;
                    if (it.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return it.Name.Substring(prefix.Length).Trim();
                }
            }
            catch { }
            return null;
        }
    }
}
