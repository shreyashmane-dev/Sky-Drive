using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace FreefallWin
{
    /// <summary>
    /// Theme engine and shared control styling. Every window funnels its hex
    /// colors through <see cref="Brush"/>/<see cref="Resolve"/>, so the whole
    /// app recolors from two settings: Dark or White (Light), and one of five
    /// accent presets that drives buttons, the companion drop, checkmarks and
    /// focus rings. Also styles stock WPF controls (ComboBox, CheckBox,
    /// TextBox, Button) whose default templates ignore Background/Foreground
    /// and render a glaring white box, plus the dark/light window title bar.
    /// </summary>
    public static class UiTheme
    {
        // ---- current look (loaded from ~/.freefall/win-prefs.json at startup) ----
        public static bool Light;
        public static string AccentName = "orange";
        public static string AccentBtn = "#F06A42";
        public static string AccentBase = "#FF6233";
        public static string AccentHi = "#FF8F61";
        public static string AccentDeep = "#E34A1C";

        public static readonly string[] AccentKeys = { "orange", "sky", "green", "purple", "pink" };
        public static readonly string[] AccentLabels = { "Orange", "Sky", "Green", "Purple", "Pink" };
        /// <summary>Preview swatch color per accent (raw, never theme-mapped).</summary>
        public static readonly string[] AccentSwatches = { "#F06A42", "#3B82F6", "#22C55E", "#8B5CF6", "#EC4899" };

        public static Color AccentRgb { get { return ToColor(AccentBase); } }
        public static Color AccentHiRgb { get { return ToColor(AccentHi); } }
        public static Color AccentDeepRgb { get { return ToColor(AccentDeep); } }

        /// <summary>
        /// Raised when Settings changed the look; the app relaunches so the
        /// long-lived popover and overlay rebuild with the new palette.
        /// </summary>
        public static event Action RestartRequested;

        public static void RequestRestart()
        {
            Action h = RestartRequested;
            if (h != null) h();
        }

        // ------------------------------------------------------------------
        // Palette
        // ------------------------------------------------------------------

        /// <summary>Dark hex -> White-theme hex. Anything absent stays as-is.</summary>
        private static readonly Dictionary<string, string> LightMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // surfaces: windows, cards, inputs, pills, tinted chips
            { "#121418", "#FFFFFF" },
            { "#15171C", "#F4F5F7" },
            { "#181A1F", "#F4F5F8" },
            { "#1D1F26", "#FFFFFF" },
            { "#1D2027", "#F1F3F6" },
            { "#242832", "#E4E7EC" },
            { "#252A33", "#EEF0F4" },
            { "#272B34", "#EFF1F5" },
            { "#3F2830", "#FDECEE" },
            { "#352320", "#FFF1EC" },
            { "#33222A", "#FDECF1" },
            // borders and control outlines
            { "#2A2E37", "#DDE1E7" },
            { "#323845", "#C9CED8" },
            { "#2C313D", "#D5DAE2" },
            { "#3A4050", "#C9CED8" },
            { "#4A5163", "#9AA3B2" },
            { "#6B7385", "#8A93A3" },
            // ink: headings, body, labels, muted, faint
            { "#F3F4F6", "#16181D" },
            { "#F3F4F7", "#16181D" },
            { "#E5E7EB", "#2B3038" },
            { "#D1D5DB", "#3C414A" },
            { "#9CA3AF", "#5B6270" },
            { "#A4A9B5", "#5C6371" },
            { "#8B92A0", "#626A7A" },
            { "#B4BAC8", "#596070" },
            { "#9AA3B5", "#5C6371" },
            // status colors darkened so they keep contrast on white
            { "#34D399", "#059669" },
            { "#38C98B", "#10B981" },
            { "#F0526C", "#E11D48" },
            { "#F87171", "#DC2626" },
            { "#FCA5A5", "#E11D48" },
            { "#F5B03B", "#D97706" },
            { "#FFBB2E", "#F59E0B" },
            { "#E3365A", "#BE123C" },
            { "#7EAFFF", "#2563EB" },
            { "#FF9AAA", "#E11D48" },
            { "#FFD27A", "#B45309" },
            { "#FF8494", "#E11D48" },
            { "#FFD5DC", "#9F1239" },
            // white-alpha overlays become black-alpha on light surfaces
            { "#1FFFFFFF", "#1A000000" },
            { "#29FFFFFF", "#33000000" },
            { "#17FFFFFF", "#14000000" },
            { "#18FFFFFF", "#1F000000" }
        };

        /// <summary>Accent-family hexes -> the active accent preset.</summary>
        private static readonly Dictionary<string, string> AccentMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, SolidColorBrush> BrushCache =
            new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        static UiTheme()
        {
            ApplyAccent("orange");
        }

        /// <summary>Loads the persisted look. Call once before any window is built.</summary>
        public static void Init(string theme, string accent)
        {
            Light = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
            ApplyAccent(accent);
            lock (BrushCache) BrushCache.Clear();
        }

        public static void ApplyAccent(string accent)
        {
            string key = (accent ?? "").Trim().ToLowerInvariant();
            switch (key)
            {
                case "sky":
                    AccentBtn = "#3B82F6"; AccentBase = "#3B82F6"; AccentHi = "#60A5FA"; AccentDeep = "#2563EB";
                    break;
                case "green":
                    AccentBtn = "#22C55E"; AccentBase = "#22C55E"; AccentHi = "#4ADE80"; AccentDeep = "#16A34A";
                    break;
                case "purple":
                    AccentBtn = "#8B5CF6"; AccentBase = "#8B5CF6"; AccentHi = "#C084FC"; AccentDeep = "#7C3AED";
                    break;
                case "pink":
                    AccentBtn = "#EC4899"; AccentBase = "#EC4899"; AccentHi = "#F472B6"; AccentDeep = "#DB2777";
                    break;
                default:
                    AccentBtn = "#F06A42"; AccentBase = "#FF6233"; AccentHi = "#FF8F61"; AccentDeep = "#E34A1C";
                    key = "orange";
                    break;
            }
            AccentName = key;

            AccentMap.Clear();
            AccentMap["#F06A42"] = AccentBtn;
            AccentMap["#FF6233"] = AccentBase;
            AccentMap["#FF8F61"] = AccentHi;
            AccentMap["#E34A1C"] = AccentDeep;
            // Replay/selected text: light on dark, deep on white for contrast.
            AccentMap["#FF8C66"] = Light ? AccentDeep : AccentHi;
            lock (BrushCache) BrushCache.Clear();
        }

        /// <summary>Maps one hex through accent + light palettes (identity by default).</summary>
        public static string Resolve(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return hex;
            string key = hex[0] == '#' ? hex : "#" + hex;

            // Alpha-wrapped accent tints (#33FF6233): keep alpha, swap the RGB.
            if (key.Length == 9)
            {
                string rgb = key.Substring(3);
                string base6 = null;
                if (rgb.Equals("F06A42", StringComparison.OrdinalIgnoreCase)) base6 = AccentBtn;
                else if (rgb.Equals("FF6233", StringComparison.OrdinalIgnoreCase)) base6 = AccentBase;
                else if (rgb.Equals("FF8F61", StringComparison.OrdinalIgnoreCase)) base6 = AccentHi;
                else if (rgb.Equals("E34A1C", StringComparison.OrdinalIgnoreCase)) base6 = AccentDeep;
                if (base6 != null) return "#" + key.Substring(1, 2) + base6.Substring(1);
            }

            string mapped;
            if (AccentMap.TryGetValue(key, out mapped)) return mapped;
            if (Light && LightMap.TryGetValue(key, out mapped)) return mapped;
            return key;
        }

        /// <summary>Themed brush (cached and frozen; never mutated by callers).</summary>
        public static SolidColorBrush Brush(string hex)
        {
            string resolved = Resolve(hex);
            lock (BrushCache)
            {
                SolidColorBrush b;
                if (BrushCache.TryGetValue(resolved, out b)) return b;
                b = (SolidColorBrush)new BrushConverter().ConvertFrom(resolved);
                b.Freeze();
                BrushCache[resolved] = b;
                return b;
            }
        }

        /// <summary>Runs every #RRGGBB(A) token in a XAML string through Resolve.</summary>
        private static string ResolveAll(string xaml)
        {
            return Regex.Replace(xaml, "#[0-9A-Fa-f]{8}|#[0-9A-Fa-f]{6}", m => Resolve(m.Value));
        }

        private static Color ToColor(string hex)
        {
            try
            {
                object c = ColorConverter.ConvertFromString(hex);
                if (c is Color) return (Color)c;
            }
            catch { }
            return Colors.Orange;
        }

        // ------------------------------------------------------------------
        // Window title bar
        // ------------------------------------------------------------------

        public static void UseDarkTitleBar(Window window)
        {
            if (window == null) return;
            bool dark = !Light;
            window.SourceInitialized += delegate
            {
                try { Win32.UseDarkTitleBar(window, dark); } catch { }
            };
        }

        // ------------------------------------------------------------------
        // Stock control templates (default WPF ignores Background/Foreground)
        // ------------------------------------------------------------------

        /// <summary>
        /// Themed ComboBox template matching the popover sunken surfaces. The
        /// stock WPF template ignores Background and renders a glaring white
        /// box, so the picker gets its own toggle, popup and item style.
        /// </summary>
        public static void ApplyDarkComboStyle(ComboBox combo)
        {
            if (combo == null) return;
            const string templateXaml =
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"{x:Type ComboBox}\">" +
                "<Grid>" +
                "<Border x:Name=\"bd\" Background=\"#15171C\" BorderBrush=\"#2C313D\" BorderThickness=\"1\" CornerRadius=\"7\">" +
                "<Grid>" +
                "<Grid.ColumnDefinitions><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"28\"/></Grid.ColumnDefinitions>" +
                "<ContentPresenter Grid.Column=\"0\" Margin=\"9,0,4,0\" VerticalAlignment=\"Center\" HorizontalAlignment=\"Left\" " +
                "Content=\"{TemplateBinding SelectionBoxItem}\" ContentTemplate=\"{TemplateBinding SelectionBoxItemTemplate}\" " +
                "ContentStringFormat=\"{TemplateBinding SelectionBoxItemStringFormat}\" TextElement.Foreground=\"#F3F4F6\" IsHitTestVisible=\"False\"/>" +
                "<Path Grid.Column=\"1\" Data=\"M 0 0 L 3.5 3.5 L 7 0\" Stroke=\"#9AA3B5\" StrokeThickness=\"1.5\" " +
                "StrokeStartLineCap=\"Round\" StrokeEndLineCap=\"Round\" StrokeLineJoin=\"Round\" " +
                "HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" IsHitTestVisible=\"False\"/>" +
                "</Grid>" +
                "</Border>" +
                "<ToggleButton x:Name=\"ToggleButton\" Focusable=\"False\" ClickMode=\"Press\" " +
                "IsChecked=\"{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}\">" +
                "<ToggleButton.Template><ControlTemplate TargetType=\"{x:Type ToggleButton}\">" +
                "<Border Background=\"Transparent\"/>" +
                "</ControlTemplate></ToggleButton.Template>" +
                "</ToggleButton>" +
                "<Popup x:Name=\"PART_Popup\" Placement=\"Bottom\" IsOpen=\"{TemplateBinding IsDropDownOpen}\" " +
                "AllowsTransparency=\"True\" Focusable=\"False\" PopupAnimation=\"None\">" +
                "<Border Background=\"#1D1F26\" BorderBrush=\"#3A4050\" BorderThickness=\"1\" CornerRadius=\"8\" Padding=\"2\" Margin=\"0,4,0,8\" " +
                "MinWidth=\"{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}\">" +
                "<Border.Effect><DropShadowEffect Color=\"Black\" BlurRadius=\"14\" ShadowDepth=\"4\" Opacity=\"0.45\"/></Border.Effect>" +
                "<ScrollViewer VerticalScrollBarVisibility=\"Auto\">" +
                "<ItemsPresenter KeyboardNavigation.DirectionalNavigation=\"Contained\"/>" +
                "</ScrollViewer>" +
                "</Border>" +
                "</Popup>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"#4A5163\"/></Trigger>" +
                "<Trigger Property=\"IsDropDownOpen\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"#99FF6233\"/></Trigger>" +
                "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"bd\" Property=\"Opacity\" Value=\"0.5\"/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            const string itemStyleXaml =
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"{x:Type ComboBoxItem}\">" +
                "<Setter Property=\"Foreground\" Value=\"#F3F4F6\"/>" +
                "<Setter Property=\"Padding\" Value=\"9,6,9,6\"/>" +
                "<Setter Property=\"Template\"><Setter.Value>" +
                "<ControlTemplate TargetType=\"{x:Type ComboBoxItem}\">" +
                "<Border x:Name=\"bd\" Background=\"Transparent\" CornerRadius=\"5\" Padding=\"{TemplateBinding Padding}\" Margin=\"2,1\">" +
                "<ContentPresenter VerticalAlignment=\"Center\" HorizontalAlignment=\"Left\"/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsHighlighted\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"Background\" Value=\"#2A2E37\"/></Trigger>" +
                "<Trigger Property=\"IsSelected\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"Background\" Value=\"#33FF6233\"/><Setter Property=\"Foreground\" Value=\"#FF8C66\"/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>" +
                "</Setter.Value></Setter>" +
                "</Style>";
            try
            {
                combo.Template = (ControlTemplate)XamlReader.Parse(ResolveAll(templateXaml));
                combo.ItemContainerStyle = (Style)XamlReader.Parse(ResolveAll(itemStyleXaml));
            }
            catch (Exception ex)
            {
                BrainClient.LogLine("ERR dark combo style: " + ex.Message);
            }
        }

        /// <summary>Themed CheckBox: sunken rounded box with the canopy check mark.</summary>
        public static void ApplyDarkCheckBox(CheckBox box)
        {
            if (box == null) return;
            const string templateXaml =
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"{x:Type CheckBox}\">" +
                "<StackPanel Orientation=\"Horizontal\" Background=\"Transparent\">" +
                "<Border x:Name=\"bd\" Width=\"16\" Height=\"16\" CornerRadius=\"4\" Background=\"#15171C\" " +
                "BorderBrush=\"#3A4050\" BorderThickness=\"1.2\" VerticalAlignment=\"Center\">" +
                "<Path x:Name=\"check\" Data=\"M 3 8 L 6.5 11.5 L 12.5 4.5\" Stroke=\"#FF8F61\" StrokeThickness=\"2\" " +
                "StrokeStartLineCap=\"Round\" StrokeEndLineCap=\"Round\" StrokeLineJoin=\"Round\" Visibility=\"Collapsed\"/>" +
                "</Border>" +
                "<ContentPresenter Margin=\"8,0,0,0\" VerticalAlignment=\"Center\" RecognizesAccessKey=\"True\"/>" +
                "</StackPanel>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsChecked\" Value=\"True\">" +
                "<Setter TargetName=\"check\" Property=\"Visibility\" Value=\"Visible\"/>" +
                "<Setter TargetName=\"bd\" Property=\"Background\" Value=\"#33FF6233\"/>" +
                "<Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"#FF6233\"/>" +
                "</Trigger>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"#6B7385\"/></Trigger>" +
                "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Opacity\" Value=\"0.5\"/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            try
            {
                box.Template = (ControlTemplate)XamlReader.Parse(ResolveAll(templateXaml));
            }
            catch (Exception ex)
            {
                BrainClient.LogLine("ERR dark checkbox style: " + ex.Message);
            }
        }

        /// <summary>
        /// Rounded themed TextBox: the stock template is a square white box
        /// with no focus feedback; this one rounds the corners and rings the
        /// accent color while typing.
        /// </summary>
        public static void ApplyInputStyle(TextBox box)
        {
            if (box == null) return;
            string hover = Resolve("#4A5163");
            string focus = AccentBtn;
            string xaml =
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"{x:Type TextBox}\">" +
                "<Border x:Name=\"bd\" Background=\"{TemplateBinding Background}\" BorderBrush=\"{TemplateBinding BorderBrush}\" " +
                "BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"8\" SnapsToDevicePixels=\"True\">" +
                "<ScrollViewer x:Name=\"PART_ContentHost\" Margin=\"{TemplateBinding Padding}\" VerticalAlignment=\"Center\"/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"" + hover + "\"/></Trigger>" +
                "<Trigger Property=\"IsKeyboardFocusWithin\" Value=\"True\"><Setter TargetName=\"bd\" Property=\"BorderBrush\" Value=\"" + focus + "\"/></Trigger>" +
                "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Opacity\" Value=\"0.5\"/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            try
            {
                box.Template = (ControlTemplate)XamlReader.Parse(xaml);
            }
            catch (Exception ex)
            {
                BrainClient.LogLine("ERR input style: " + ex.Message);
            }
        }

        /// <summary>
        /// Rounded button that shows the button's own Background/BorderBrush/
        /// Foreground with hover and disabled feedback (same recipe the
        /// popover uses for its secondary buttons).
        /// </summary>
        public static void ApplyButtonStyle(Button b, double radius)
        {
            if (b == null) return;
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            border.AppendChild(cp);
            template.VisualTree = border;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86));
            template.Triggers.Add(hover);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5));
            template.Triggers.Add(disabled);
            try
            {
                b.Template = template;
            }
            catch (Exception ex)
            {
                BrainClient.LogLine("ERR button style: " + ex.Message);
            }
        }
    }
}
