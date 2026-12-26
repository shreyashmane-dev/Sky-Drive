using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ShapePath = System.Windows.Shapes.Path;
using System.Windows.Threading;

namespace FreefallWin
{
    /// <summary>
    /// Skydrop menu-bar style popover, matching the macOS Freefall PopoverView:
    /// clean header (drop mark, brand, status, settings, quit), sunken ask field
    /// with the mic button, talk hint, hands-free toggle, mode segments, optional
    /// answer / now / recent cards and footer links (History, Settings, Stop, Quit).
    /// </summary>
    public class PopoverWindow : Window
    {
        private readonly BrainManager _brain;
        private readonly CompanionOverlay _overlay;
        private readonly VoiceService _voice = new VoiceService();
        private FreefallSettings _settings;
        private string _lastAnswer = "";

        private readonly Button _micBtn;
        private readonly Ellipse _micHalo;
        private readonly ShapePath _micGlyph;
        private readonly Border _cmdBorder;
        private readonly Border _micCircle;

        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly TextBox _promptBox;
        private readonly TextBlock _placeholder;
        private readonly TextBlock _modeHint;
        private readonly Border _privateRow;
        private readonly ComboBox _privateCombo;
        private readonly TextBox _privateCustom;
        private readonly Border _driveConsentCard;
        private readonly Border _confirmCard;
        private readonly TextBlock _confirmText;

        private readonly StackPanel _answerSection;
        private readonly TextBlock _answerHeaderText;
        private readonly TextBlock _answerText;
        private readonly TextBlock _answerNote;
        private readonly Button _insertAnswerBtn;

        private readonly StackPanel _nowSection;
        private readonly TextBlock _taskTitle;
        private readonly TextBlock _activityDetail;
        private readonly TextBlock _elapsedText;
        private readonly StackPanel _stepsPanel;
        private readonly Button _stopBtn;
        private readonly TextBlock _stopLabel;
        private readonly Button _footerStop;

        private readonly StackPanel _recentPanel;

        private readonly Ellipse _hfDot;
        private readonly Border _hfTrack;
        private readonly Border _hfThumb;
        private readonly TextBlock _hfSub;
        private readonly Ellipse _spDot;
        private readonly Border _spTrack;
        private readonly Border _spThumb;
        private readonly TextBlock _spSub;

        private readonly Dictionary<string, Button> _modeButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, Border> _modeMarks = new Dictionary<string, Border>();
        private string _mode = "drive";
        private bool _driveConsented = false;
        private bool _pendingDriveStart = false;
        private bool _confirmPending = false;
        private bool _answerIsProblem = false;
        private bool _userDragged = false;

        private CancellationTokenSource _runCts;
        private BrainClient _activeClient;
        private Process _bgProc;
        private readonly Stopwatch _runWatch = new Stopwatch();
        private readonly DispatcherTimer _uiTimer;
        private readonly DispatcherTimer _micPulseTimer;
        private readonly DispatcherTimer _voiceResumeTimer;
        private bool _running = false;
        private volatile bool _stopRequested = false;
        private bool _uiTimedOut = false;
        private double _runLimitSeconds = 135;
        private int _voiceErrStreak = 0;
        private bool _micUiListening = false;
        private bool _continuousVoice = false;
        private string _lastSpokenText = "";
        private DateTime _lastSpokenUtc = DateTime.MinValue;
        private double _micPulse = 0;
        private DateTime _lastActivityUtc = DateTime.UtcNow;
        private double _lastStepSec = 0;
        public bool AllowClose = false;

        /// <summary>Raised when the user presses Quit in the popover UI.</summary>
        public event Action QuitRequested;

        // Freefall design tokens (Theme.swift dark palette)
        private const string C_Surface = "#1D1F26";
        private const string C_Sunken = "#15171C";
        private const string C_Raised = "#272B34";
        private const string C_Border = "#1FFFFFFF";
        private const string C_BorderStrong = "#29FFFFFF";
        private const string C_Hairline = "#17FFFFFF";
        private const string C_Ink = "#F3F4F7";
        private const string C_Ink2 = "#A4A9B5";
        private const string C_Ink3 = "#6D7380";
        private const string C_Canopy = "#FF6233";
        private const string C_CanopyHi = "#FF8F61";
        private const string C_CanopyDeep = "#E34A1C";
        private const string C_Hold = "#FFBB2E";
        private const string C_Cutaway = "#E3365A";
        private const string C_Landed = "#38C98B";
        private const string C_Sky = "#7EAFFF";
        private const string C_Mono = "Cascadia Mono, Consolas";

        public PopoverWindow(BrainManager brain, CompanionOverlay overlay)
        {
            _brain = brain;
            _overlay = overlay;
            // The confirmation pill drawn on the companion overlay answers the
            // same pending confirmation as the popover's Allow/Deny card.
            _overlay.ConfirmAnswered += delegate(bool approved)
            {
                Dispatcher.BeginInvoke(new Action(delegate { AnswerConfirm(approved); }));
            };
            _settings = brain.LoadSettings();
            try { _voice.ApplySettings(_settings); } catch { }
            try { _overlay.ApplySettings(_settings); } catch { }
            _driveConsented = HistoryStore.HasDriveConsent();

            Title = "Skydrop";
            Width = 384;
            MinHeight = 260;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.NoResize;
            Icon = Win32.LoadWpfAppIcon();
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var outer = new Grid { Background = Brushes.Transparent };
            Content = outer;

            var card = new Border
            {
                Background = Brush(C_Surface),
                BorderBrush = Brush(C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Margin = new Thickness(12, 12, 12, 14),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 26,
                    ShadowDepth = 6,
                    Direction = 270,
                    Opacity = 0.46,
                    RenderingBias = RenderingBias.Performance
                }
            };
            outer.Children.Add(card);

            var root = new StackPanel();
            card.Child = root;

            // ---------------- Header ----------------
            var header = new Grid
            {
                Margin = new Thickness(14, 12, 12, 10),
                Background = Brushes.Transparent
            };
            header.MouseLeftButtonDown += delegate
            {
                _userDragged = true;
                try { DragMove(); } catch { }
            };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            brand.Children.Add(MakeLogo(18));
            brand.Children.Add(new TextBlock
            {
                Text = "Skydrop",
                Foreground = Brush(C_Ink),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });
            Grid.SetColumn(brand, 0);
            header.Children.Add(brand);

            var rightHead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse
            {
                Width = 6, Height = 6,
                Fill = Brush(C_Landed),
                Margin = new Thickness(0, 1, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusText = new TextBlock
            {
                Text = "Ready",
                Foreground = Brush(C_Ink2),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                MaxWidth = 120,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            rightHead.Children.Add(_statusDot);
            rightHead.Children.Add(_statusText);

            var gearBtn = IconButton("\uE713", "Settings");
            gearBtn.Click += delegate { OpenSettings(); };
            rightHead.Children.Add(gearBtn);

            var quitBtn = IconButton("\uE711", "Quit Skydrop and stop all activity");
            quitBtn.Click += delegate { RequestQuit(); };
            rightHead.Children.Add(quitBtn);

            Grid.SetColumn(rightHead, 2);
            header.Children.Add(rightHead);
            root.Children.Add(header);

            // ---------------- Ask field ----------------
            _cmdBorder = new Border
            {
                Background = Brush(C_Sunken),
                BorderBrush = Brush(C_Hairline),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(14, 0, 14, 0),
                MinHeight = 40,
                Padding = new Thickness(6, 4, 8, 4)
            };
            var cmdGrid = new Grid();
            cmdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cmdGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var micHost = new Grid { Width = 30, Height = 40, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            _micHalo = new Ellipse
            {
                Width = 36, Height = 36,
                Stroke = Brush(C_Canopy),
                StrokeThickness = 1.8,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform(1, 1),
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            micHost.Children.Add(_micHalo);

            _micCircle = new Border
            {
                Width = 28, Height = 28,
                CornerRadius = new CornerRadius(14),
                Background = Brushes.Transparent,
                BorderBrush = Brush(C_Canopy),
                BorderThickness = new Thickness(1.2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _micGlyph = new ShapePath
            {
                Data = Geometry.Parse("M 6,1 C 4.3,1 3,2.3 3,4 L 3,8 C 3,9.7 4.3,11 6,11 C 7.7,11 9,9.7 9,8 L 9,4 C 9,2.3 7.7,1 6,1 Z M 1,7.5 C 1,10.2 3.1,12.4 5.5,12.9 L 5.5,15 L 6.5,15 L 6.5,12.9 C 8.9,12.4 11,10.2 11,7.5 L 10,7.5 C 10,9.7 8.2,11.5 6,11.5 C 3.8,11.5 2,9.7 2,7.5 Z"),
                Fill = Brush(C_Canopy),
                Width = 12, Height = 14,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _micCircle.Child = _micGlyph;
            micHost.Children.Add(_micCircle);

            _micBtn = new Button
            {
                Width = 28, Height = 28,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = "Click or press Ctrl+Space to talk. It sends automatically when you pause.",
                Template = MakeTemplate(new CornerRadius(14), false, false)
            };
            _micBtn.Click += delegate { ToggleMic(); };
            micHost.Children.Add(_micBtn);
            Grid.SetColumn(micHost, 0);
            cmdGrid.Children.Add(micHost);

            var inputWrap = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _placeholder = new TextBlock
            {
                Text = "Ask Skydrop to do something",
                Foreground = Brush(C_Ink3),
                FontSize = 13,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0)
            };
            _promptBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brush(C_Ink),
                CaretBrush = Brush(C_CanopyHi),
                SelectionBrush = Brush(C_Canopy),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = 24,
                MaxHeight = 76,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0)
            };
            _promptBox.TextChanged += delegate
            {
                _placeholder.Visibility = string.IsNullOrEmpty(_promptBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                // Let the field grow up to MaxHeight (3-4 lines) with the
                // prompt instead of clipping longer text horizontally.
                _promptBox.InvalidateMeasure();
            };
            _promptBox.GotKeyboardFocus += delegate
            {
                _cmdBorder.BorderBrush = Brush("#99FF6233");
                _cmdBorder.BorderThickness = new Thickness(1.5);
            };
            _promptBox.LostKeyboardFocus += delegate
            {
                _cmdBorder.BorderBrush = Brush(C_Hairline);
                _cmdBorder.BorderThickness = new Thickness(1);
            };
            // PreviewKeyDown runs before the TextBox's own Enter handling
            // (which would insert a newline because AcceptsReturn is on).
            _promptBox.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    // Enter sends; Shift+Enter adds a line to a longer prompt.
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                    {
                        e.Handled = true;
                        BrainClient.LogLine("UI enter: prompt=[" + (_promptBox.Text ?? "") + "]");
                        StartRun();
                    }
                }
                else if (e.Key == Key.Escape) { e.Handled = true; if (_running || _voice.IsListening) StopRun(); else Hide(); }
            };
            inputWrap.Children.Add(_placeholder);
            inputWrap.Children.Add(_promptBox);
            Grid.SetColumn(inputWrap, 1);
            cmdGrid.Children.Add(inputWrap);

            _cmdBorder.Child = cmdGrid;
            root.Children.Add(_cmdBorder);

            // ---------------- Talk hint ----------------
            var talkHint = new Grid { Margin = new Thickness(14, 6, 14, 0) };
            talkHint.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            talkHint.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hintLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            hintLeft.Children.Add(new TextBlock { Text = "Press", FontSize = 11, Foreground = Brush(C_Ink2), VerticalAlignment = VerticalAlignment.Center });
            var keycap = new Border
            {
                Background = Brush(C_Surface),
                BorderBrush = Brush(C_BorderStrong),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Height = 20,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            keycap.Child = new TextBlock
            {
                Text = "Ctrl+Space",
                FontSize = 11,
                FontFamily = new FontFamily(C_Mono),
                Foreground = Brush(C_Ink2),
                VerticalAlignment = VerticalAlignment.Center
            };
            hintLeft.Children.Add(keycap);
            hintLeft.Children.Add(new TextBlock { Text = "to talk from any app", FontSize = 11, Foreground = Brush(C_Ink2), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(hintLeft, 0);
            talkHint.Children.Add(hintLeft);
            var hintRight = new TextBlock
            {
                Text = "Esc \u00D72 stops",
                FontSize = 11,
                Foreground = Brush(C_Ink3),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(hintRight, 1);
            talkHint.Children.Add(hintRight);
            root.Children.Add(talkHint);

            // ---------------- Mode area: hands-free + segments + note ----------------
            var modeArea = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };

            var hfRow = new Grid();
            hfRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hfRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hfRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _hfDot = new Ellipse
            {
                Width = 6, Height = 6,
                Fill = Brush(C_Ink3),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 8, 0)
            };
            Grid.SetColumn(_hfDot, 0);
            hfRow.Children.Add(_hfDot);
            var hfText = new StackPanel();
            hfText.Children.Add(new TextBlock { Text = "Hands-free", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush(C_Ink) });
            _hfSub = new TextBlock
            {
                Text = "Talk while it watches and acts",
                FontSize = 11,
                Foreground = Brush(C_Ink2),
                Margin = new Thickness(0, 1, 0, 0)
            };
            hfText.Children.Add(_hfSub);
            Grid.SetColumn(hfText, 1);
            hfRow.Children.Add(hfText);

            _hfTrack = new Border
            {
                Width = 32, Height = 19,
                CornerRadius = new CornerRadius(10),
                Background = Brush("#1FFFFFFF"),
                VerticalAlignment = VerticalAlignment.Center
            };
            _hfThumb = new Border
            {
                Width = 17, Height = 17,
                CornerRadius = new CornerRadius(9),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(1, 0, 0, 0),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.25, RenderingBias = RenderingBias.Performance }
            };
            _hfTrack.Child = _hfThumb;
            var hfToggle = new Button
            {
                Content = _hfTrack,
                Width = 34, Height = 24,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = "Hands-free: keep listening after each task and automatically listen again",
                Template = MakeTemplate(new CornerRadius(12), false, false)
            };
            hfToggle.Click += delegate { ToggleHandsFree(); };
            System.Windows.Automation.AutomationProperties.SetName(hfToggle, "Toggle hands-free");
            Grid.SetColumn(hfToggle, 2);
            hfRow.Children.Add(hfToggle);
            modeArea.Children.Add(hfRow);

            // Spoken replies: visible here so the voice is two-way without
            // hunting through Settings. Off only when explicitly turned off.
            var spRow = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            spRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            spRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            spRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _spDot = new Ellipse
            {
                Width = 6, Height = 6,
                Fill = Brush(C_Ink3),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 8, 0)
            };
            Grid.SetColumn(_spDot, 0);
            spRow.Children.Add(_spDot);
            var spText = new StackPanel();
            spText.Children.Add(new TextBlock { Text = "Speak replies", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brush(C_Ink) });
            _spSub = new TextBlock
            {
                Text = "Skydrop reads its answers aloud",
                FontSize = 11,
                Foreground = Brush(C_Ink2),
                Margin = new Thickness(0, 1, 0, 0)
            };
            spText.Children.Add(_spSub);
            Grid.SetColumn(spText, 1);
            spRow.Children.Add(spText);
            _spTrack = new Border
            {
                Width = 32, Height = 19,
                CornerRadius = new CornerRadius(10),
                Background = Brush("#1FFFFFFF"),
                VerticalAlignment = VerticalAlignment.Center
            };
            _spThumb = new Border
            {
                Width = 17, Height = 17,
                CornerRadius = new CornerRadius(9),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(1, 0, 0, 0),
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 3, ShadowDepth = 1, Opacity = 0.25, RenderingBias = RenderingBias.Performance }
            };
            _spTrack.Child = _spThumb;
            var spToggle = new Button
            {
                Content = _spTrack,
                Width = 34, Height = 24,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = "Speak replies: Skydrop reads each answer aloud with the Windows voice",
                Template = MakeTemplate(new CornerRadius(12), false, false)
            };
            spToggle.Click += delegate { ToggleSpeakReplies(); };
            System.Windows.Automation.AutomationProperties.SetName(spToggle, "Toggle speak replies");
            Grid.SetColumn(spToggle, 2);
            spRow.Children.Add(spToggle);
            modeArea.Children.Add(spRow);

            // segmented modes: sunken track, selected segment raised surface
            var segBorder = new Border
            {
                Background = Brush(C_Sunken),
                BorderBrush = Brush(C_Hairline),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(2)
            };
            var segGrid = new Grid();
            string[] modeIds = new string[] { "dry-run", "background", "drive", "guide" };
            string[] modeLabels = new string[] { "Dry-run", "Background", "Drive", "Guide" };
            for (int i = 0; i < modeIds.Length; i++)
            {
                segGrid.ColumnDefinitions.Add(new ColumnDefinition());
                string mId = modeIds[i];
                var mark = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    IsHitTestVisible = false
                };
                var label = new TextBlock
                {
                    Text = modeLabels[i],
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var grid = new Grid();
                grid.Children.Add(mark);
                grid.Children.Add(label);
                var mb = new Button
                {
                    Content = grid,
                    Cursor = Cursors.Hand,
                    Height = 26,
                    Padding = new Thickness(0),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    ToolTip = ModeNote(mId),
                    Template = MakeTemplate(new CornerRadius(7), false, false)
                };
                // keep references to the label through Tag
                mb.Tag = label;
                mb.Click += delegate { SelectMode(mId); };
                _modeButtons[mId] = mb;
                _modeMarks[mId] = mark;
                Grid.SetColumn(mb, i);
                segGrid.Children.Add(mb);
            }
            segBorder.Child = segGrid;
            modeArea.Children.Add(segBorder);

            _modeHint = new TextBlock
            {
                FontSize = 12,
                Foreground = Brush(C_Ink2),
                Margin = new Thickness(0, 7, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            };
            modeArea.Children.Add(_modeHint);
            root.Children.Add(modeArea);

            // ---------------- Private app selector ----------------
            _privateRow = new Border
            {
                Background = Brush(C_Sunken),
                BorderBrush = Brush(C_Hairline),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(10, 8, 10, 9),
                Visibility = Visibility.Collapsed
            };
            var privStack = new StackPanel();
            var privTop = new Grid();
            privTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            privTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            privTop.Children.Add(new TextBlock { Text = "Target app", FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Brush(C_Ink3), VerticalAlignment = VerticalAlignment.Center });
            var refBtn = LinkButton("Refresh", delegate { RefreshApps(); });
            Grid.SetColumn(refBtn, 1);
            privTop.Children.Add(refBtn);
            privStack.Children.Add(privTop);

            _privateCombo = new ComboBox
            {
                Margin = new Thickness(0, 6, 0, 5),
                Padding = new Thickness(7, 4, 7, 4),
                Background = Brush(C_Surface),
                Foreground = Brush(C_Ink),
                BorderBrush = Brush(C_BorderStrong),
                FontSize = 12,
                MinHeight = 30
            };
            _privateCombo.SelectionChanged += delegate { if (_privateCombo.SelectedItem != null) _privateCustom.Text = _privateCombo.SelectedItem.ToString(); };
            UiTheme.ApplyDarkComboStyle(_privateCombo);
            privStack.Children.Add(_privateCombo);

            _privateCustom = new TextBox
            {
                Text = "Notepad",
                Background = Brush(C_Surface),
                Foreground = Brush(C_Ink),
                CaretBrush = Brush(C_CanopyHi),
                BorderBrush = Brush(C_BorderStrong),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12.5
            };
            privStack.Children.Add(_privateCustom);
            privStack.Children.Add(new TextBlock
            {
                Text = "Open it first. Background acts only inside that app; your pointer stays put.",
                FontSize = 11,
                Foreground = Brush(C_Ink3),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 15,
                Margin = new Thickness(0, 6, 0, 0)
            });
            _privateRow.Child = privStack;
            root.Children.Add(_privateRow);

            // ---------------- Drive consent card (in-popover, replaces blocking dialog) ----------------
            _driveConsentCard = new Border
            {
                Background = Brush(C_Sunken),
                BorderBrush = Brush("#66FFBB2E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(12, 10, 12, 10),
                Visibility = Visibility.Collapsed
            };
            var dcStack = new StackPanel();
            dcStack.Children.Add(new TextBlock
            {
                Text = "ALLOW DRIVE MODE",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(C_Hold),
                Margin = new Thickness(0, 0, 0, 4)
            });
            dcStack.Children.Add(new TextBlock
            {
                Text = "Skydrop will move your real mouse, click and type. Move the pointer to take over, or press Esc twice to stop everything.",
                FontSize = 12.5,
                Foreground = Brush(C_Ink2),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                Margin = new Thickness(0, 0, 0, 9)
            });
            var dcBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var dcCancel = LinkButton("Not now", delegate
            {
                _pendingDriveStart = false;
                _driveConsentCard.Visibility = Visibility.Collapsed;
                FocusInput();
            });
            dcCancel.Margin = new Thickness(0, 0, 12, 0);
            dcCancel.VerticalAlignment = VerticalAlignment.Center;
            var dcAllow = new Button
            {
                Content = "Allow Drive",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                Background = Brush(C_Canopy),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = MakeTemplate(new CornerRadius(7), true, false)
            };
            dcAllow.MouseEnter += delegate { dcAllow.Background = Brush(C_CanopyHi); };
            dcAllow.MouseLeave += delegate { dcAllow.Background = Brush(C_Canopy); };
            dcAllow.Click += delegate
            {
                _driveConsented = true;
                HistoryStore.SaveDriveConsent(true);
                _driveConsentCard.Visibility = Visibility.Collapsed;
                bool startNow = _pendingDriveStart && !string.IsNullOrEmpty(_promptBox.Text.Trim());
                BrainClient.LogLine("UI allow drive: pending=" + startNow + " text=[" + (_promptBox.Text ?? "") + "]");
                _pendingDriveStart = false;
                if (startNow) StartRun(); else FocusInput();
            };
            dcBtns.Children.Add(dcCancel);
            dcBtns.Children.Add(dcAllow);
            dcStack.Children.Add(dcBtns);
            _driveConsentCard.Child = dcStack;
            root.Children.Add(_driveConsentCard);

            // ---------------- Confirm card ----------------
            _confirmCard = new Border
            {
                Background = Brush(C_Sunken),
                BorderBrush = Brush("#66FFBB2E"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(14, 0, 14, 10),
                Padding = new Thickness(12, 10, 12, 10),
                Visibility = Visibility.Collapsed
            };
            var cStack = new StackPanel();
            cStack.Children.Add(new TextBlock
            {
                Text = "WAITING FOR YOU",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(C_Hold),
                Margin = new Thickness(0, 0, 0, 4)
            });
            _confirmText = new TextBlock { Foreground = Brush(C_Ink), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 9), LineHeight = 17 };
            cStack.Children.Add(_confirmText);
            var cBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var denyBtn = new Button
            {
                Content = "Deny",
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 6, 0),
                Background = Brush(C_Surface),
                Foreground = Brush(C_Ink),
                BorderBrush = Brush(C_BorderStrong),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = MakeTemplate(new CornerRadius(7), true, false)
            };
            denyBtn.Click += delegate { AnswerConfirm(false); };
            var okBtn = new Button
            {
                Content = "Allow",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                Background = Brush(C_Canopy),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Template = MakeTemplate(new CornerRadius(7), true, false)
            };
            okBtn.MouseEnter += delegate { okBtn.Background = Brush(C_CanopyHi); };
            okBtn.MouseLeave += delegate { okBtn.Background = Brush(C_Canopy); };
            okBtn.Click += delegate { AnswerConfirm(true); };
            cBtns.Children.Add(denyBtn);
            cBtns.Children.Add(okBtn);
            cStack.Children.Add(cBtns);
            _confirmCard.Child = cStack;
            root.Children.Add(_confirmCard);

            // ---------------- Activity (answer / now / recent, scrolls if tall) ----------------
            var activityScroll = new ScrollViewer
            {
                MaxHeight = 400,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0),
                Focusable = false
            };
            var activity = new StackPanel();
            activityScroll.Content = activity;
            root.Children.Add(activityScroll);

            // ---- Answer section ----
            _answerSection = new StackPanel { Visibility = Visibility.Collapsed };
            _answerSection.Children.Add(DividerLine());
            var answerBody = new StackPanel { Margin = new Thickness(14) };
            var answerHead = new Grid();
            answerHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            answerHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _answerHeaderText = new TextBlock
            {
                Text = "Answer",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = Brush(C_Ink3),
                VerticalAlignment = VerticalAlignment.Center
            };
            answerHead.Children.Add(_answerHeaderText);
            var dismissBtn = LinkButton("Dismiss", delegate { ClearAnswer(); });
            Grid.SetColumn(dismissBtn, 1);
            answerHead.Children.Add(dismissBtn);
            answerBody.Children.Add(answerHead);

            var answerCard = new Border
            {
                Background = Brush(C_Sunken),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var answerStack = new StackPanel();
            _answerText = new TextBlock
            {
                Foreground = Brush(C_Ink),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
                MaxHeight = 112,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            answerStack.Children.Add(_answerText);
            var answerBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var copyBtn = SecondaryButton("Copy", delegate { CopyAnswer(); });
            answerBtns.Children.Add(copyBtn);
            _insertAnswerBtn = SecondaryButton("Insert", delegate { InsertAnswer(); });
            _insertAnswerBtn.Margin = new Thickness(8, 0, 0, 0);
            _insertAnswerBtn.ToolTip = "Types the answer into the field you were in (Drive mode)";
            answerBtns.Children.Add(_insertAnswerBtn);
            _answerNote = new TextBlock
            {
                FontSize = 11,
                Foreground = Brush(C_Ink2),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(8, 0, 0, 0)
            };
            answerBtns.Children.Add(_answerNote);
            answerStack.Children.Add(answerBtns);
            answerCard.Child = answerStack;
            answerBody.Children.Add(answerCard);
            _answerSection.Children.Add(answerBody);
            activity.Children.Add(_answerSection);

            // ---- Now section ----
            _nowSection = new StackPanel { Visibility = Visibility.Collapsed };
            _nowSection.Children.Add(DividerLine());
            var nowBody = new StackPanel { Margin = new Thickness(14) };
            nowBody.Children.Add(new TextBlock { Text = "Now", FontSize = 11, FontWeight = FontWeights.Medium, Foreground = Brush(C_Ink3) });
            var nowCard = new Border
            {
                Background = Brush(C_Sunken),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var nowStack = new StackPanel();
            var nowHead = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            nowHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nowHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nowHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _taskTitle = new TextBlock
            {
                Text = "",
                Foreground = Brush(C_Ink),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_taskTitle, 0);
            nowHead.Children.Add(_taskTitle);

            _elapsedText = new TextBlock
            {
                Text = "0:00",
                Foreground = Brush(C_Ink2),
                FontSize = 11,
                FontFamily = new FontFamily(C_Mono),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0)
            };
            Grid.SetColumn(_elapsedText, 1);
            nowHead.Children.Add(_elapsedText);

            _stopLabel = new TextBlock
            {
                Text = "Stop",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var stopStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            stopStack.Children.Add(new Border
            {
                Width = 7, Height = 7,
                CornerRadius = new CornerRadius(1.5),
                Background = Brush(C_Cutaway),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });
            stopStack.Children.Add(_stopLabel);
            _stopBtn = new Button
            {
                Content = stopStack,
                Height = 22,
                Padding = new Thickness(8, 0, 9, 0),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                ToolTip = "Stop the task and listening (Esc twice also stops)",
                Template = MakeTemplate(new CornerRadius(11), true, true)
            };
            _stopBtn.Click += delegate { StopRun(); };
            Grid.SetColumn(_stopBtn, 2);
            nowHead.Children.Add(_stopBtn);
            nowStack.Children.Add(nowHead);

            _activityDetail = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                Foreground = Brush(C_Ink2),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            nowStack.Children.Add(_activityDetail);

            var timeline = new Grid();
            var line = new Border
            {
                Width = 1,
                Background = Brush(C_Border),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(8.5, 8, 0, 8)
            };
            timeline.Children.Add(line);
            _stepsPanel = new StackPanel();
            timeline.Children.Add(_stepsPanel);
            nowStack.Children.Add(timeline);
            nowCard.Child = nowStack;
            nowBody.Children.Add(nowCard);
            _nowSection.Children.Add(nowBody);
            activity.Children.Add(_nowSection);

            // ---- Recent section ----
            activity.Children.Add(DividerLine());
            var recentBody = new StackPanel { Margin = new Thickness(14) };
            var recentHead = new Grid();
            recentHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            recentHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            recentHead.Children.Add(new TextBlock
            {
                Text = "Recent",
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = Brush(C_Ink3),
                VerticalAlignment = VerticalAlignment.Center
            });
            var seeAll = LinkButton("See all", delegate { OpenHistory(); });
            Grid.SetColumn(seeAll, 1);
            recentHead.Children.Add(seeAll);
            recentBody.Children.Add(recentHead);
            _recentPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            recentBody.Children.Add(_recentPanel);
            activity.Children.Add(recentBody);

            // ---------------- Footer ----------------
            root.Children.Add(DividerLine());
            var footer = new Grid { Margin = new Thickness(14, 9, 14, 9) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var footerLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var histLink = LinkButton("History", delegate { OpenHistory(); });
            footerLeft.Children.Add(histLink);
            var settingsLink = LinkButton("Settings", delegate { OpenSettings(); });
            settingsLink.Margin = new Thickness(14, 0, 0, 0);
            footerLeft.Children.Add(settingsLink);
            _footerStop = LinkButton("Stop", delegate { StopRun(); });
            _footerStop.Margin = new Thickness(14, 0, 0, 0);
            _footerStop.ToolTip = "Stop all activity: task and listening";
            footerLeft.Children.Add(_footerStop);
            Grid.SetColumn(footerLeft, 0);
            footer.Children.Add(footerLeft);
            var quitLink = LinkButton("Quit", delegate { RequestQuit(); });
            quitLink.ToolTip = "Quit Skydrop and stop all activity";
            Grid.SetColumn(quitLink, 1);
            footer.Children.Add(quitLink);
            root.Children.Add(footer);

            // ---------------- Voice wiring ----------------
            _voice.TextRecognized += delegate(string spoken)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetMicUiListening(false);
                    if (_running || _stopRequested)
                    {
                        BrainClient.LogLine("UI ignored stale transcript while task active: " + Shorten(spoken, 80));
                        return;
                    }
                    string cleaned = (spoken ?? "").Trim();
                    if (cleaned.Length == 0) return;
                    _voiceErrStreak = 0;
                    _placeholder.Text = "Ask Skydrop to do something";
                    _promptBox.Text = cleaned;
                    _promptBox.CaretIndex = _promptBox.Text.Length;
                    _lastAnswer = "";
                    StartRun();
                }));
            };
            _voice.VoiceStatus += delegate(string st)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    bool listening = st.StartsWith("Listening", StringComparison.OrdinalIgnoreCase);
                    if (!listening) SetMicUiListening(false);
                    if (_running)
                    {
                        // Late voice events from a previous capture must never
                        // overwrite the task's Working/Thinking status or overlay.
                        BrainClient.LogLine("UI ignored voice status while task active: " + st);
                        return;
                    }
                    if (listening)
                    {
                        _voiceErrStreak = 0;
                        UpdateStatus("Listening", C_Hold);
                        _overlay.SetState(CompanionState.Listening, "Listening");
                    }
                    else
                    {
                        _placeholder.Text = st;
                        UpdateStatus(st.TrimEnd('.'), C_Hold);
                        _overlay.SetState(CompanionState.Thinking, "Transcribing");
                    }
                }));
            };
            _voice.VoiceError += delegate(string err)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    SetMicUiListening(false);
                    _placeholder.Text = "Ask Skydrop to do something";
                    if (_running)
                    {
                        BrainClient.LogLine("UI ignored voice error while task active: " + err);
                        return;
                    }
                    string low = (err ?? "").ToLowerInvariant();
                    bool benign = low.Contains("too short") || low.Contains("didn't catch any speech");
                    bool fatal = low.Contains("api key") || low.Contains("no microphone");
                    bool device = low.Contains("could not open") || low.Contains("could not start")
                        || low.Contains("wavein") || low.Contains("microphone stopped")
                        || low.Contains("microphone error");
                    if (_continuousVoice && !_voice.IsListening)
                    {
                        if (!fatal && !benign && device)
                        {
                            // A busy or stalled device can recover by itself
                            // (another call ended, driver restarted). Retry a
                            // few times before giving up on continuous mode.
                            _voiceErrStreak++;
                            if (_voiceErrStreak >= 5) fatal = true;
                        }
                        else if (!fatal && !device)
                        {
                            _voiceErrStreak = 0;
                        }
                        if (!fatal)
                        {
                            // Hands-free stays on through a missed phrase,
                            // silence, 429, timeout or busy mic: quietly listen
                            // again instead of flashing an error and stopping.
                            BrainClient.LogLine("UI voice hiccup in hands-free (retrying): " + err);
                            if (benign)
                            {
                                UpdateStatus("Listening", C_Hold);
                                _overlay.SetState(CompanionState.Listening, "Listening");
                                ScheduleVoiceResume(160);
                            }
                            else
                            {
                                UpdateStatus("Reconnecting voice", C_Hold);
                                _overlay.SetState(CompanionState.Listening, "Listening");
                                ScheduleVoiceResume(device ? Math.Min(2600, 350 + _voiceErrStreak * 400) : 450);
                            }
                            UpdateStopButtons();
                            return;
                        }
                        _continuousVoice = false;
                        _voiceResumeTimer.Stop();
                        UpdateHandsFreeUi();
                    }
                    if (benign && !fatal)
                    {
                        _placeholder.Text = "Ask Skydrop to do something";
                        UpdateStatus("Ready", C_Landed);
                        _overlay.SetState(CompanionState.Idle, "");
                        UpdateStopButtons();
                        return;
                    }
                    AddStep("error", err);
                    UpdateStatus("Voice error", C_Cutaway);
                    _overlay.SetState(CompanionState.Error, err);
                    UpdateStopButtons();
                }));
            };
            _voice.VoiceLevel += delegate(float level)
            {
                Dispatcher.BeginInvoke(new Action(delegate { UpdateMicLevel(level); }));
            };
            _voice.SpeakFinished += delegate
            {
                // Resume hands-free listening only after Skydrop has finished
                // talking, so the microphone never hears its own reply.
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_continuousVoice && !_running && !_voice.IsListening && !_voice.IsSpeaking)
                        ScheduleVoiceResume(320);
                }));
            };

            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _uiTimer.Tick += delegate
            {
                if (_running && _runWatch.IsRunning)
                {
                    TimeSpan t = _runWatch.Elapsed;
                    _elapsedText.Text = ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00");
                    // If nothing has happened for a while (for example the
                    // model is slow), say so instead of looking frozen.
                    if ((DateTime.UtcNow - _lastActivityUtc).TotalSeconds > 12
                        && _activityDetail != null
                        && _activityDetail.Text.IndexOf("Taking longer", StringComparison.Ordinal) < 0)
                    {
                        _statusText.Text = "Still working...";
                        _statusDot.Fill = Brush(C_Hold);
                        _activityDetail.Text = "Taking longer than usual — waiting for the model or app response";
                        _activityDetail.Foreground = Brush(C_Hold);
                        _activityDetail.Visibility = Visibility.Visible;
                    }
                    // Last-resort guard so a stuck brain/socket can never leave
                    // the app spinning forever: the server allows max_seconds,
                    // this fires a little after that.
                    if (_runLimitSeconds > 0 && t.TotalSeconds > _runLimitSeconds && !_uiTimedOut)
                    {
                        AbortRunForTimeout(t);
                    }
                }
            };
            _micPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _micPulseTimer.Tick += delegate
            {
                if (!_micUiListening) return;
                _micPulse = (_micPulse + 0.08) % (Math.PI * 2);
                double s = 1.0 + 0.06 * Math.Sin(_micPulse);
                ScaleTransform st = _micHalo.RenderTransform as ScaleTransform;
                if (st != null) { st.ScaleX = s; st.ScaleY = s; }
                if (_micHalo.Opacity < 0.35) _micHalo.Opacity = 0.35 + 0.2 * Math.Sin(_micPulse);
            };
            _voiceResumeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _voiceResumeTimer.Tick += delegate
            {
                _voiceResumeTimer.Stop();
                BeginContinuousListening();
            };

            SizeChanged += delegate
            {
                if (IsVisible && !_userDragged) PositionNearTray();
            };
            SourceInitialized += delegate
            {
                // Keep our own popover out of the frames sent to the brain so
                // it never hides the Start menu or the app being operated.
                Win32.ExcludeFromCapture(this);
            };
            // Escape works wherever focus is: stop everything while busy,
            // otherwise close the popover (the global double-Esc still stops).
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                if (_running || _voice.IsListening || _micUiListening || _continuousVoice) StopRun();
                else Hide();
            };
            SelectMode(HistoryStore.LoadMode("drive"), false);
            RefreshRecent();
            PositionNearTray();
            UpdateStopButtons();
            UpdateHandsFreeUi();
            UpdateSpeakUi();
            Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (!AllowClose)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
        }

        // ------------------------------------------------------------------
        // Visual helpers
        // ------------------------------------------------------------------

        private static Border DividerLine()
        {
            return new Border { Height = 1, Background = Brush(C_Hairline), SnapsToDevicePixels = true };
        }

        private static UIElement MakeLogo(double size)
        {
            var grid = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            var glow = new Ellipse
            {
                Width = size + 8, Height = size + 8,
                Fill = new RadialGradientBrush(Color.FromArgb(80, UiTheme.AccentRgb.R, UiTheme.AccentRgb.G, UiTheme.AccentRgb.B), Color.FromArgb(0, UiTheme.AccentRgb.R, UiTheme.AccentRgb.G, UiTheme.AccentRgb.B)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(glow);
            var drop = new ShapePath
            {
                Data = Geometry.Parse("M 2,0 C 15,2 25,9 21,18 C 17,26 5,24 2,15 C 0,9 0,4 0,0 Z"),
                Fill = new LinearGradientBrush(UiTheme.AccentHiRgb, UiTheme.AccentDeepRgb, new Point(0, 0), new Point(1, 1)),
                Stroke = Brush("#F2FFFFFF"),
                StrokeThickness = 1.1,
                Width = size * 0.86,
                Height = size * 0.86,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(drop);
            return grid;
        }

        private static Button IconButton(string glyph, string tooltip)
        {
            var b = new Button
            {
                Content = glyph,
                ToolTip = tooltip,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brush(C_Ink2),
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 13,
                Width = 26, Height = 26,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0),
                Template = MakeIconTemplate()
            };
            return b;
        }

        private static ControlTemplate MakeIconTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Brush("#18FFFFFF"), "bd"));
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.95));
            template.Triggers.Add(hover);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
            template.Triggers.Add(disabled);
            return template;
        }

        private static Button LinkButton(string text, Action onClick)
        {
            var b = new Button
            {
                Content = text,
                Cursor = Cursors.Hand,
                Foreground = Brush(C_Ink2),
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 1, 2, 1),
                Template = MakeLinkTemplate()
            };
            b.Click += delegate { if (onClick != null) onClick(); };
            return b;
        }

        private static ControlTemplate MakeLinkTemplate()
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68));
            template.Triggers.Add(hover);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
            template.Triggers.Add(disabled);
            return template;
        }

        private static Button SecondaryButton(string label, Action onClick)
        {
            var b = new Button
            {
                Content = label,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                Background = Brush(C_Surface),
                Foreground = Brush(C_Ink),
                BorderBrush = Brush(C_BorderStrong),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Template = MakeTemplate(new CornerRadius(7), true, false)
            };
            b.Click += delegate { if (onClick != null) onClick(); };
            return b;
        }

        /// <summary>
        /// Rounded button template. When bindColors is true the button's own
        /// Background/BorderBrush/Foreground show through; otherwise hover and
        /// disabled feedback are applied from the template.
        /// </summary>
        private static ControlTemplate MakeTemplate(CornerRadius radius, bool bindColors, bool disabledFade)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "bd";
            border.SetValue(Border.CornerRadiusProperty, radius);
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
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            template.Triggers.Add(hover);
            if (disabledFade)
            {
                var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
                disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
                template.Triggers.Add(disabled);
            }
            return template;
        }

        private static FrameworkElement MakeStepGlyph(string status)
        {
            var outer = new Border
            {
                Width = 18, Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = Brush(C_Sunken)
            };
            var host = new Grid { Width = 16, Height = 16 };
            outer.Child = host;
            string st = (status ?? "").ToLowerInvariant();
            if (st == "done")
            {
                host.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = Brush("#33FF6233") });
                host.Children.Add(new TextBlock
                {
                    Text = "\u2713", Foreground = Brush(C_Canopy), FontSize = 8.5,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (st == "error" || st == "failed")
            {
                host.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = Brush("#24E3365A") });
                host.Children.Add(new TextBlock
                {
                    Text = "\u2715", Foreground = Brush(C_Cutaway), FontSize = 8.5,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (st == "waiting")
            {
                host.Children.Add(new Ellipse { Width = 14, Height = 14, Stroke = Brush(C_Hold), StrokeThickness = 2 });
            }
            else if (st == "warn" || st == "stopped")
            {
                host.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = Brush("#33FFBB2E") });
                host.Children.Add(new TextBlock
                {
                    Text = "!", Foreground = Brush(C_Hold), FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else if (st == "todo")
            {
                host.Children.Add(new Ellipse { Width = 15, Height = 15, Stroke = Brush(C_Ink3), StrokeThickness = 1 });
            }
            else
            {
                host.Children.Add(new Ellipse { Width = 16, Height = 16, Fill = Brush("#33FF6233") });
                host.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Brush(C_Canopy), Opacity = 0.9 });
            }
            return outer;
        }

        // ------------------------------------------------------------------
        // Window placement / input
        // ------------------------------------------------------------------

        public void PositionNearTray()
        {
            Rect work = SystemParameters.WorkArea;
            double h = ActualHeight > 0 ? ActualHeight : 560;
            Width = 384;
            Left = Math.Max(work.Left + 8, work.Right - Width - 8);
            Top = Math.Max(work.Top + 8, work.Bottom - h - 8);
        }

        public void FocusInput()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            _userDragged = false;
            if (!IsVisible)
            {
                PositionNearTray();
                Show();
            }
            Topmost = true;
            Activate();
            // The drop double-tap comes from a global hook, where WPF's own
            // Activate() is blocked by the foreground lock; force it so typing
            // immediately lands in the ask field instead of the app behind.
            Win32.ForceForeground(this);
            _promptBox.Focus();
            Keyboard.Focus(_promptBox);
            Dispatcher.BeginInvoke(new Action(delegate
            {
                PositionNearTray();
                Win32.ForceForeground(this);
                _promptBox.Focus();
                Keyboard.Focus(_promptBox);
            }), DispatcherPriority.Input);
        }

        /// <summary>Double-tapping the companion drop toggles the popover.</summary>
        public void ToggleFromDrop()
        {
            if (IsVisible)
            {
                Hide();
                return;
            }
            PositionNearTray();
            FocusInput();
        }

        private void RequestQuit()
        {
            try { StopRun(); } catch { }
            Action h = QuitRequested;
            if (h != null)
            {
                h();
                return;
            }
            AllowClose = true;
            try { Close(); } catch { }
            try { Application.Current.Shutdown(); } catch { }
        }

        // ------------------------------------------------------------------
        // Modes / settings / history / apps
        // ------------------------------------------------------------------

        private static string ModeNote(string mode)
        {
            if (mode == "background") return "Acts in your apps while you keep working. Your pointer stays put.";
            if (mode == "drive") return "Uses your real mouse and keyboard. Move to take over.";
            if (mode == "guide") return "Explains, points and draws. You do the clicking; it never acts.";
            return "Shows what it would do. Nothing is clicked.";
        }

        private static string ModeLabel(string mode)
        {
            if (mode == "background") return "Background";
            if (mode == "guide") return "Guide";
            if (mode == "drive") return "Drive";
            return "Dry-run";
        }

        private void SelectMode(string mode, bool persist = true)
        {
            if (_running) return;
            if (mode != "dry-run" && mode != "background" && mode != "drive" && mode != "guide") mode = "background";
            if (persist && mode != _mode) HistoryStore.SaveMode(mode);
            BrainClient.LogLine("UI mode=" + mode);
            _mode = mode;
            _pendingDriveStart = false;
            foreach (KeyValuePair<string, Button> kv in _modeButtons)
            {
                bool active = kv.Key == mode;
                TextBlock label = kv.Value.Tag as TextBlock;
                if (label != null)
                {
                    label.Foreground = active ? Brush(C_Ink) : Brush(C_Ink2);
                    label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
                Border mark;
                if (_modeMarks.TryGetValue(kv.Key, out mark))
                {
                    mark.Background = active ? Brush(C_Surface) : Brushes.Transparent;
                    mark.BorderBrush = active ? Brush(C_BorderStrong) : Brushes.Transparent;
                }
            }
            _privateRow.Visibility = mode == "background" ? Visibility.Visible : Visibility.Collapsed;
            if (mode == "background") RefreshApps();
            _modeHint.Text = ModeNote(mode);
            _driveConsentCard.Visibility = (mode == "drive" && !_driveConsented) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshApps()
        {
            _privateCombo.Items.Clear();
            string current = (_privateCustom != null ? _privateCustom.Text : "").Trim();
            object match = null;
            foreach (string app in Win32.ListVisibleApps())
            {
                _privateCombo.Items.Add(app);
                if (match == null && string.Equals(app, current, StringComparison.OrdinalIgnoreCase)) match = app;
            }
            _privateCombo.SelectedItem = match;
        }

        private void OpenSettings()
        {
            _settings = _brain.LoadSettings();
            var dlg = new SettingsDialog(_brain, _settings) { Owner = this };
            dlg.ShowDialog();
            _settings = _brain.LoadSettings();
            try { _voice.ApplySettings(_settings); } catch { }
            try { _overlay.ApplySettings(_settings); } catch { }
            UpdateSpeakUi();
            UpdateStatus("Ready", C_Landed);
        }

        public void OpenHistory()
        {
            var hw = new HistoryWindow(delegate(HistoryEntry e)
            {
                SelectMode(string.IsNullOrEmpty(e.Mode) ? "drive" : e.Mode);
                _promptBox.Text = e.Task;
                FocusInput();
            }) { Owner = this };
            hw.ShowDialog();
            RefreshRecent();
        }

        public void OpenAppNotes()
        {
            new AppNotesWindow { Owner = this }.ShowDialog();
        }

        // ------------------------------------------------------------------
        // Answer card / recent list
        // ------------------------------------------------------------------

        private void SetAnswer(string text, bool isProblem)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { SetAnswer(text, isProblem); }));
                return;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                ClearAnswer();
                return;
            }
            _answerIsProblem = isProblem;
            _answerHeaderText.Text = isProblem ? "What happened" : "Answer";
            _answerText.Text = text.Trim();
            _answerNote.Text = "";
            _insertAnswerBtn.Visibility = isProblem ? Visibility.Collapsed : Visibility.Visible;
            _answerSection.Visibility = Visibility.Visible;
        }

        private void ClearAnswer()
        {
            _lastAnswer = "";
            _answerSection.Visibility = Visibility.Collapsed;
            _answerText.Text = "";
            _answerNote.Text = "";
        }

        private string CurrentAnswerText()
        {
            return _answerText != null ? _answerText.Text : "";
        }

        private void CopyAnswer()
        {
            string text = _lastAnswer;
            if (string.IsNullOrEmpty(text)) text = CurrentAnswerText();
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                _answerNote.Text = "Copied";
            }
            catch
            {
                _answerNote.Text = "Clipboard busy";
            }
        }

        private void InsertAnswer()
        {
            string text = CurrentAnswerText();
            if (string.IsNullOrEmpty(text)) return;
            if (_mode == "drive" && _driveConsented && !_running)
            {
                Hide();
                Task.Run(delegate
                {
                    Thread.Sleep(250);
                    int err = 0;
                    try
                    {
                        // Never type into Skydrop itself: if our hidden popover
                        // still holds the foreground (Windows foreground lock),
                        // hand focus to the last real app first. Typing into our
                        // own prompt box made the next Enter re-run an answer as
                        // a brand-new task.
                        if (Win32.IsOwnProcessWindow(Win32.GetForegroundHwnd()))
                        {
                            IntPtr prev = Win32.TopAppWindow();
                            if (prev != IntPtr.Zero)
                            {
                                Win32.RestoreForeground(prev);
                                Thread.Sleep(120);
                            }
                        }
                        if (Win32.IsOwnProcessWindow(Win32.GetForegroundHwnd()))
                        {
                            BrainClient.LogLine("UI insert skipped: Skydrop still has foreground");
                            return;
                        }
                        Win32.TypeUnicode(text, null, out err);
                    }
                    catch { }
                });
            }
            else
            {
                _answerNote.Text = _mode == "guide" || _mode == "dry-run" ? "Insert needs Drive mode" : "Insert unavailable now";
            }
        }

        private void RefreshRecent()
        {
            _recentPanel.Children.Clear();
            List<HistoryEntry> all = HistoryStore.Load();
            if (all.Count == 0)
            {
                _recentPanel.Children.Add(new TextBlock
                {
                    Text = "Nothing yet. Ask for something above.",
                    FontSize = 12,
                    Foreground = Brush(C_Ink2),
                    Height = 26,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 0)
                });
                return;
            }
            // Collapse consecutive identical tasks (for example "open notepad"
            // repeated four times) into one row with a count, and show whether
            // the latest run passed, stopped or failed.
            int shown = 0;
            for (int i = 0; i < all.Count && shown < 4;)
            {
                HistoryEntry e = all[i];
                string taskKey = (e.Task ?? "").Trim();
                int dup = 1;
                while (i + dup < all.Count && string.Equals((all[i + dup].Task ?? "").Trim(), taskKey, StringComparison.OrdinalIgnoreCase))
                    dup++;
                i += dup;
                shown++;
                string outcome = (e.Outcome ?? "").Trim().ToLowerInvariant();
                bool ok = outcome == "done";
                string glyphState = ok ? "done" : (outcome == "stopped" ? "stopped" : "error");
                string outcomeLabel = ok ? "Done" : (outcome == "stopped" ? "Stopped" : "Failed");
                var row = new Grid
                {
                    Height = 28,
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    ToolTip = taskKey
                };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });

                FrameworkElement glyph = MakeStepGlyph(glyphState);
                glyph.VerticalAlignment = VerticalAlignment.Center;
                glyph.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(glyph, 0);
                row.Children.Add(glyph);

                var title = new TextBlock
                {
                    Text = (e.Task ?? "") + (dup > 1 ? "  \u00d7" + dup : ""),
                    FontSize = 13,
                    Foreground = Brush(C_Ink),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                Grid.SetColumn(title, 1);
                row.Children.Add(title);

                var meta = new TextBlock
                {
                    Text = outcomeLabel + " \u00b7 " + FormatDuration(e.DurationSec),
                    FontSize = 11,
                    Foreground = Brush(ok ? C_Ink3 : (outcome == "stopped" ? C_Hold : C_Cutaway)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                };
                Grid.SetColumn(meta, 2);
                row.Children.Add(meta);

                var ago = new TextBlock
                {
                    Text = Ago(e.Timestamp),
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = Brush(C_Ink3),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(ago, 3);
                row.Children.Add(ago);

                HistoryEntry entry = e;
                row.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
                {
                    args.Handled = true;
                    if (_running) return;
                    SelectMode(string.IsNullOrEmpty(entry.Mode) ? "drive" : entry.Mode);
                    _promptBox.Text = entry.Task ?? "";
                    FocusInput();
                };
                _recentPanel.Children.Add(row);
            }
        }

        private static string FormatDuration(double s)
        {
            if (s < 10) return s.ToString("0.0", CultureInfo.InvariantCulture) + " s";
            if (s < 60) return Math.Round(s).ToString("0", CultureInfo.InvariantCulture) + " s";
            if (s < 3600) return Math.Round(s / 60.0).ToString("0", CultureInfo.InvariantCulture) + " min";
            return Math.Round(s / 3600.0).ToString("0", CultureInfo.InvariantCulture) + " h";
        }

        private static string Ago(string ts)
        {
            DateTime dt;
            if (!DateTime.TryParse(ts ?? "", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) return "";
            TimeSpan d = DateTime.Now - dt;
            double s = d.TotalSeconds;
            if (s < 0) s = 0;
            if (s < 3600) return Math.Max(1, (int)(s / 60.0)) + " m";
            if (s < 86400) return ((int)(s / 3600.0)) + " h";
            return dt.ToString("ddd", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // Voice
        // ------------------------------------------------------------------

        public void ToggleMic()
        {
            if (_running) return;
            if (_voice.IsListening)
            {
                // A manual mic toggle is an explicit stop of continuous listening.
                _continuousVoice = false;
                _voiceResumeTimer.Stop();
                _placeholder.Text = "Transcribing your voice...";
                _voice.StopListening(true);
                SetMicUiListening(false);
                UpdateStopButtons();
                UpdateHandsFreeUi();
                return;
            }
            _voiceResumeTimer.Stop();
            _continuousVoice = true;
            _voiceErrStreak = 0;
            if (_voice.StartListening())
            {
                SetMicUiListening(true);
                _placeholder.Text = "Listening... speak now (sends when you pause)";
                _overlay.SetState(CompanionState.Listening, "Listening");
                UpdateStatus("Listening", C_Hold);
            }
            else
            {
                // The VoiceError handler turns continuous listening off for
                // fatal problems (missing key, no mic); anything transient
                // (a busy device, a start already in progress) retries.
                ScheduleVoiceResume(900);
            }
            UpdateStopButtons();
            UpdateHandsFreeUi();
        }

        private void ToggleHandsFree()
        {
            bool on = _continuousVoice || _micUiListening;
            if (on)
            {
                _continuousVoice = false;
                _voiceResumeTimer.Stop();
                if (_voice.IsListening)
                {
                    try { _voice.StopListening(false); } catch { }
                }
                SetMicUiListening(false);
                _placeholder.Text = "Ask Skydrop to do something";
                if (!_running)
                {
                    UpdateStatus("Ready", C_Landed);
                    _overlay.SetState(CompanionState.Idle, "");
                }
            }
            else
            {
                _continuousVoice = true;
                _voiceErrStreak = 0;
                _voiceResumeTimer.Stop();
                if (!_running)
                {
                    if (_voice.StartListening())
                    {
                        SetMicUiListening(true);
                        _placeholder.Text = "Listening... speak now (sends when you pause)";
                        _overlay.SetState(CompanionState.Listening, "Listening");
                        UpdateStatus("Listening", C_Hold);
                    }
                    else
                    {
                        ScheduleVoiceResume(900);
                    }
                }
            }
            UpdateStopButtons();
            UpdateHandsFreeUi();
        }

        private void ScheduleVoiceResume(int delayMs)
        {
            if (!_continuousVoice) return;
            _voiceResumeTimer.Stop();
            _voiceResumeTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(120, delayMs));
            _voiceResumeTimer.Start();
        }

        /// <summary>Keeps continuous voice alive between utterances/tasks.</summary>
        private void BeginContinuousListening()
        {
            if (!_continuousVoice || _running || _voice.IsListening) return;
            if (_voice.IsSpeaking)
            {
                // Don't let the microphone transcribe Skydrop's own spoken
                // reply: wait for SpeakFinished (or retry) first.
                ScheduleVoiceResume(320);
                return;
            }
            if (_voice.StartListening())
            {
                _voiceErrStreak = 0;
                SetMicUiListening(true);
                _placeholder.Text = "Listening... speak now (sends when you pause)";
                _overlay.SetState(CompanionState.Listening, "Listening");
                UpdateStatus("Listening", C_Hold);
            }
            else
            {
                // Keep continuous mode intent alive: fatal errors clear
                // _continuousVoice in the VoiceError handler; transient ones
                // retry so listening never silently dies.
                if (_continuousVoice) ScheduleVoiceResume(900);
            }
            UpdateStopButtons();
            UpdateHandsFreeUi();
        }

        private void SetMicUiListening(bool listening)
        {
            _micUiListening = listening;
            if (listening)
            {
                _micCircle.Background = Brush(C_Canopy);
                _micCircle.BorderBrush = Brushes.Transparent;
                _micGlyph.Fill = Brushes.White;
                _micHalo.Opacity = 0.45;
                _micPulseTimer.Start();
            }
            else
            {
                _micCircle.Background = Brushes.Transparent;
                _micCircle.BorderBrush = Brush(C_Canopy);
                _micGlyph.Fill = Brush(C_Canopy);
                _micHalo.Opacity = 0;
                ScaleTransform st = _micHalo.RenderTransform as ScaleTransform;
                if (st != null) { st.ScaleX = 1; st.ScaleY = 1; }
                _micPulseTimer.Stop();
            }
            UpdateStopButtons();
            UpdateHandsFreeUi();
        }

        /// <summary>Speaks a reply once; the brain reports the same say both
        /// as an event and as the command result.</summary>
        private void SpeakReply(string said)
        {
            if (string.IsNullOrWhiteSpace(said)) return;
            DateTime now = DateTime.UtcNow;
            if (said == _lastSpokenText && (now - _lastSpokenUtc).TotalMilliseconds < 2500) return;
            _lastSpokenText = said;
            _lastSpokenUtc = now;
            _voice.Speak(said);
        }

        private void ToggleSpeakReplies()
        {
            _settings.SpeakReplies = !_settings.SpeakReplies;
            _brain.SaveSettings(_settings);
            if (_settings.SpeakReplies)
            {
                _voice.Speak("Voice replies are on.");
            }
            else
            {
                try { _voice.StopSpeaking(); } catch { }
                if (_continuousVoice && !_running && !_voice.IsListening)
                    ScheduleVoiceResume(150);
            }
            UpdateSpeakUi();
        }

        private void UpdateSpeakUi()
        {
            if (_spDot == null) return;
            bool on = _settings != null && _settings.SpeakReplies;
            _spDot.Fill = Brush(on ? C_Canopy : C_Ink3);
            _spTrack.Background = Brush(on ? C_Canopy : "#1FFFFFFF");
            _spThumb.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _spThumb.Margin = on ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            _spSub.Text = on ? "Reads answers aloud (Windows voice)" : "Answers are shown only — tap to speak";
        }

        private void UpdateHandsFreeUi()
        {
            if (_hfDot == null) return;
            bool on = _continuousVoice || _micUiListening;
            _hfDot.Fill = Brush(on ? C_Canopy : C_Ink3);
            _hfTrack.Background = Brush(on ? C_Canopy : "#1FFFFFFF");
            _hfThumb.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _hfThumb.Margin = on ? new Thickness(0, 0, 1, 0) : new Thickness(1, 0, 0, 0);
            _hfSub.Text = on
                ? (_micUiListening ? "Listening and watching" : "Listening again after each task")
                : "Talk while it watches and acts";
        }

        private void UpdateMicLevel(float level)
        {
            if (!_micUiListening) return;
            double s = 1.0 + Math.Min(1.0, level) * 0.45;
            ScaleTransform sc = _micHalo.RenderTransform as ScaleTransform;
            if (sc != null) { sc.ScaleX = s; sc.ScaleY = s; }
            _micHalo.Opacity = Math.Min(0.95, 0.3 + level * 0.7);
            _overlay.SetMicLevel(level);
        }

        public void PlayCursorDemo()
        {
            System.Drawing.Rectangle work = Win32.CursorWorkArea();
            Point start = new Point(work.Left + work.Width * 0.45, work.Top + work.Height * 0.42);
            _overlay.SetState(CompanionState.Thinking, "Thinking");
            _overlay.FlyToScreenPixel(start.X, start.Y, "Thinking", false);

            var t1 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            t1.Tick += delegate
            {
                t1.Stop();
                _overlay.SetState(CompanionState.Working, "Click Search");
                _overlay.FlyToScreenPixel(start.X + 210, start.Y - 85, "Click Search", true);
            };
            t1.Start();

            var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1650) };
            t2.Tick += delegate
            {
                t2.Stop();
                _overlay.SetState(CompanionState.Done, "Done");
                _overlay.ShowAnswer("Skydrop companion cursor is live on Windows! Type a task above or press Ctrl+Space.");
            };
            t2.Start();
        }

        // ------------------------------------------------------------------
        // Running tasks
        // ------------------------------------------------------------------

        private void StartRun()
        {
            if (_running) return;
            string task = _promptBox.Text.Trim();
            if (string.IsNullOrEmpty(task))
            {
                _promptBox.Focus();
                return;
            }
            BrainClient.LogLine("UI StartRun: task=[" + task + "] mode=" + _mode + " consented=" + _driveConsented + " pending=" + _pendingDriveStart);

            _settings = _brain.LoadSettings();

            // Drive consent is requested inline in the popover (never a blocking dialog).
            if (_mode == "drive" && !_driveConsented)
            {
                _pendingDriveStart = true;
                _driveConsentCard.Visibility = Visibility.Visible;
                return;
            }

            // Stop any open mic (without sending a partial phrase) while a task
            // runs; continuous voice will resume automatically when it finishes.
            _voiceResumeTimer.Stop();
            if (_voice.IsListening)
            {
                try { _voice.StopListening(false); } catch { }
                SetMicUiListening(false);
            }

            _uiTimedOut = false;
            _runLimitSeconds = Math.Max(15, Math.Min(3600, _settings.MaxSeconds)) + 15;

            if (_mode == "background")
            {
                string app = _privateCustom.Text.Trim();
                if (string.IsNullOrEmpty(app))
                {
                    AddStep("error", "Enter a target app name (e.g. Notepad)");
                    return;
                }
                StartBackgroundRustRun(app, task);
                return;
            }

            _running = true;
            _stopRequested = false;
            _lastAnswer = "";
            // Never cover the Start menu or the app we are operating while a
            // Drive task runs; restore our floating position afterwards.
            Topmost = false;
            _overlay.HideConfirm();
            ClearAnswer();
            _promptBox.Text = "";
            _placeholder.Text = "Ask Skydrop to do something";
            _stopBtn.IsEnabled = true;
            _promptBox.IsEnabled = false;
            SetModeControlsEnabled(false);
            _stepsPanel.Children.Clear();
            _taskTitle.Text = task;
            _taskTitle.ToolTip = task;
            _activityDetail.Text = "";
            _activityDetail.Visibility = Visibility.Collapsed;
            _elapsedText.Text = "0:00";
            _nowSection.Visibility = Visibility.Visible;
            _runWatch.Restart();
            _lastStepSec = 0;
            _lastActivityUtc = DateTime.UtcNow;
            _uiTimer.Start();
            UpdateStopButtons();
            UpdateStatus("Starting brain...", C_Hold);
            _runCts = new CancellationTokenSource();
            CancellationToken ct = _runCts.Token;

            string chosenMode = _mode;
            bool driveConsent = _driveConsented;
            FreefallSettings settingsSnapshot = _settings;

            Task.Run(async delegate
            {
                BrainClient client = null;
                string outcome = "stopped";
                try
                {
                    string wsUrl = _brain.EnsureBrain(settingsSnapshot);
                    client = new BrainClient(_overlay, settingsSnapshot);
                    _activeClient = client;
                    client.StatusChanged += delegate(string s) { Dispatcher.BeginInvoke(new Action(delegate { UpdateStatus(s, s == "Done" ? C_Landed : (s == "Error" ? C_Cutaway : C_Hold)); })); };
                    client.StepAdded += delegate(string st, string tx) { Dispatcher.BeginInvoke(new Action(delegate { AddStep(st, tx); })); };
                    client.SayReceived += delegate(string said)
                    {
                        _lastAnswer = said;
                        bool speakIt = settingsSnapshot.SpeakReplies;
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (speakIt) SpeakReply(said);
                            SetAnswer(said, false);
                        }));
                    };
                    client.TaskEnded += delegate(string end) { outcome = end; };
                    client.ConfirmRequested += delegate(ConfirmEventArgs args)
                    {
                        _confirmPending = true;
                        // Surface the confirmation on the companion pill too, so
                        // the user can answer even if the popover is hidden or
                        // another window (Calculator, the browser) is in front.
                        _overlay.ShowConfirm(args.Summary, args.CountdownSeconds > 1 ? args.CountdownSeconds : 60.0);
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            // Never pop the popover open on its own; surface the
                            // wait on the companion and keep the card ready if the
                            // user has the popover open.
                            _confirmPending = true;
                            _confirmText.Text = args.Summary;
                            _confirmCard.Visibility = Visibility.Visible;
                            AddStep("waiting", "Waiting for your confirmation");
                            UpdateStatus("Waiting for you", C_Hold);
                            _overlay.SetState(CompanionState.Waiting, "Waiting for you");
                        }));
                    };
                    await client.RunAsync(wsUrl, chosenMode, task, driveConsent, ct, false, _brain.OwnerToken);
                    if (_uiTimedOut && outcome != "done" && outcome != "error") outcome = "timeout";
                }
                catch (OperationCanceledException)
                {
                    outcome = _uiTimedOut ? "timeout" : "stopped";
                }
                catch (Exception ex)
                {
                    if (_stopRequested || ct.IsCancellationRequested)
                    {
                        outcome = _uiTimedOut ? "timeout" : "stopped";
                    }
                    else
                    {
                        outcome = "error";
                        _lastAnswer = ex.Message;
                        BrainClient.LogLine("ERR task: " + ex.Message);
                        DispatcherOperation op1 = Dispatcher.BeginInvoke(new Action(delegate
                        {
                            AddStep("error", Shorten(ex.Message, 200));
                            UpdateStatus("Error", C_Cutaway);
                            _overlay.SetState(CompanionState.Error, ex.Message);
                            SetAnswer(ex.Message, true);
                        }));
                    }
                }
                finally
                {
                    double dur = _runWatch.Elapsed.TotalSeconds;
                    string clientError = client != null ? client.LastError : null;
                    if (outcome == "error" && string.IsNullOrEmpty(_lastAnswer) && !string.IsNullOrEmpty(clientError))
                        _lastAnswer = clientError;
                    string answerForHistory = _lastAnswer;
                    HistoryStore.Add(new HistoryEntry
                    {
                        Task = task,
                        Mode = chosenMode,
                        Provider = settingsSnapshot.Provider,
                        Outcome = outcome,
                        Answer = answerForHistory,
                        DurationSec = dur,
                        TokensIn = client != null ? client.TokensIn : 0,
                        TokensOut = client != null ? client.TokensOut : 0,
                        SttTokens = VoiceService.SttTokensTotal
                    });
                    if (client != null) client.Dispose();
                    _activeClient = null;
                    int tIn = 0, tOut = 0;
                    try { tIn = client != null ? client.TokensIn : 0; tOut = client != null ? client.TokensOut : 0; } catch { }
                    int stt = VoiceService.SttTokensTotal;
                    if (tIn + tOut > 0 || stt > 0)
                    {
                        string tokMsg = "tokens: " + (tIn + tOut).ToString("N0") + " model";
                        if (stt > 0) tokMsg += " + " + stt.ToString("N0") + " voice";
                        BrainClient.LogLine(tokMsg);
                        DispatcherOperation tokenStep = Dispatcher.BeginInvoke(new Action(delegate { AddStep("tokens", tokMsg); }));
                    }
                    string errorToShow = outcome == "error" && !string.IsNullOrEmpty(clientError) ? clientError : null;
                    if (errorToShow != null)
                    {
                        DispatcherOperation errorStep = Dispatcher.BeginInvoke(new Action(delegate { SetAnswer(errorToShow, true); }));
                    }
                    // Keep the brain process warm for the next task (killed on exit).
                    string finalOutcome = outcome;
                    DispatcherOperation op2 = Dispatcher.BeginInvoke(new Action(delegate { FinishRunUi(finalOutcome); }));
                }
            });
        }

        private void StartBackgroundRustRun(string app, string task)
        {
            if (!File.Exists(_brain.RustClientExe))
            {
                AddStep("error", "freefall-windows.exe not found at " + _brain.RustClientExe);
                return;
            }
            _uiTimedOut = false;
            _runLimitSeconds = Math.Max(15, Math.Min(3600, _settings.MaxSeconds)) + 15;
            _running = true;
            _stopRequested = false;
            _lastAnswer = "";
            Topmost = false;
            ClearAnswer();
            _promptBox.Text = "";
            _placeholder.Text = "Ask Skydrop to do something";
            _promptBox.IsEnabled = false;
            SetModeControlsEnabled(false);
            _stepsPanel.Children.Clear();
            _taskTitle.Text = "[" + app + "] " + task;
            _taskTitle.ToolTip = "[" + app + "] " + task;
            _activityDetail.Text = "";
            _activityDetail.Visibility = Visibility.Collapsed;
            _elapsedText.Text = "0:00";
            _nowSection.Visibility = Visibility.Visible;
            _runWatch.Restart();
            _lastStepSec = 0;
            _lastActivityUtc = DateTime.UtcNow;
            _uiTimer.Start();
            UpdateStatus("Working in " + app, C_Hold);
            _overlay.SetState(CompanionState.Working, "Background: " + app);
            _runCts = new CancellationTokenSource();
            CancellationToken ct = _runCts.Token;
            UpdateStopButtons();
            FreefallSettings settingsSnapshot = _settings;

            Task.Run(delegate
            {
                string outcome = "stopped";
                try
                {
                    string wsUrl = _brain.EnsureBrain(settingsSnapshot);
                    string args = string.Format("--brain {0} --mode background --private \"{1}\" --yes --seconds {2} --text \"{3}\"",
                        wsUrl, (app ?? "").Replace("\"", "\\\""), Math.Max(15, settingsSnapshot.MaxSeconds), (task ?? "").Replace("\"", "\\\""));
                    var psi = new ProcessStartInfo
                    {
                        FileName = _brain.RustClientExe,
                        Arguments = args,
                        WorkingDirectory = _brain.RepoRoot,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    BrainManager.PopulateApiKeys(psi);
                    // The brain was started by this app with the owner token; the Rust
                    // client must present the same proof or the brain refuses it.
                    _brain.ApplyOwnerEnv(psi, wsUrl);
                    psi.EnvironmentVariables["FREEFALL_OWNER_BRAIN"] = wsUrl;
                    Process p = new Process();
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;
                        string line = e.Data.Trim();
                        string low = line.ToLowerInvariant();
                        if (low.StartsWith("say:"))
                        {
                            string said = line.Substring(4).Trim();
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                _lastAnswer = said;
                                if (settingsSnapshot.SpeakReplies) SpeakReply(said);
                                SetAnswer(said, false);
                                AddStep("done", Shorten(said, 180));
                            }));
                            return;
                        }
                        // Connection and privacy preamble, plus per-command result
                        // lines, are noise in the step list.
                        if (low.StartsWith("session ") || low.StartsWith("brain verified")
                            || low.StartsWith("brain not verified") || low.StartsWith("hosted services")
                            || low.StartsWith("consent:") || low.StartsWith("released:")
                            || low.StartsWith("cmd-") || low.StartsWith("connected,")
                            || low.StartsWith("no screen sent"))
                        {
                            return;
                        }
                        if (low.StartsWith("error:") || low.Contains("no_target_app")
                            || low.Contains("no visible window") || low.StartsWith("first capture"))
                        {
                            outcome = "error";
                            Dispatcher.BeginInvoke(new Action(delegate { AddStep("error", Shorten(line, 180)); }));
                            return;
                        }
                        string st = low.StartsWith("stopped:") ? "waiting" : "active";
                        Dispatcher.BeginInvoke(new Action(delegate { AddStep(st, Shorten(line, 180)); }));
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;
                        string line = e.Data.Trim();
                        Dispatcher.BeginInvoke(new Action(delegate { AddStep("error", Shorten(line, 180)); }));
                    };
                    _bgProc = p;
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();

                    bool ok = p.ExitCode == 0;
                    if (_uiTimedOut) outcome = "timeout";
                    else if (_stopRequested || ct.IsCancellationRequested) outcome = "stopped";
                    else if (ok) outcome = "done";
                    else if (_runWatch.IsRunning && outcome != "error") outcome = "error";
                    string bgOutcome = outcome;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (bgOutcome == "timeout")
                        {
                            UpdateStatus("Timed out", C_Cutaway);
                            _overlay.SetState(CompanionState.Error, "Timed out");
                        }
                        else if (_stopRequested || bgOutcome == "stopped")
                        {
                            UpdateStatus("Stopped", C_Hold);
                            _overlay.SetState(CompanionState.Paused, "Stopped");
                        }
                        else
                        {
                            UpdateStatus(ok ? "Done" : "Error", ok ? C_Landed : C_Cutaway);
                            _overlay.SetState(ok ? CompanionState.Done : CompanionState.Error, ok ? "Done" : "Failed (" + p.ExitCode + ")");
                            if (!ok) AddStep("error", "Background run exited with code " + p.ExitCode);
                        }
                    }));
                }
                catch (Exception ex)
                {
                    if (_uiTimedOut)
                    {
                        outcome = "timeout";
                    }
                    else if (_stopRequested || ct.IsCancellationRequested)
                    {
                        outcome = "stopped";
                    }
                    else
                    {
                        outcome = "error";
                        _lastAnswer = ex.Message;
                        BrainClient.LogLine("ERR background: " + ex.Message);
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            AddStep("error", Shorten(ex.Message, 200));
                            UpdateStatus("Error", C_Cutaway);
                            _overlay.SetState(CompanionState.Error, ex.Message);
                            SetAnswer(ex.Message, true);
                        }));
                    }
                }
                finally
                {
                    double dur = _runWatch.Elapsed.TotalSeconds;
                    string answerForHistory = _lastAnswer;
                    HistoryStore.Add(new HistoryEntry
                    {
                        Task = task,
                        Mode = "background",
                        Provider = settingsSnapshot.Provider,
                        Outcome = outcome,
                        Answer = answerForHistory,
                        DurationSec = dur
                    });
                    _bgProc = null;
                    string bgFinal = outcome;
                    Dispatcher.BeginInvoke(new Action(delegate { FinishRunUi(bgFinal); }));
                }
            });
        }

        public void StopRun()
        {
            bool hadWork = _running || _voice.IsListening || _micUiListening || _continuousVoice || _bgProc != null;
            _stopRequested = true;
            _continuousVoice = false;
            _voiceResumeTimer.Stop();
            try { _voice.StopSpeaking(); } catch { }
            try { _voice.StopListening(false); } catch { }
            SetMicUiListening(false);
            _placeholder.Text = "Ask Skydrop to do something";
            if (_runCts != null) { try { _runCts.Cancel(); } catch { } }
            if (_activeClient != null) { try { _activeClient.Stop(); } catch { } }
            if (_bgProc != null) { try { if (!_bgProc.HasExited) _bgProc.Kill(); } catch { } }
            // The brain stays warm for the next task; the session socket and any
            // background child are already closed/killed above.
            _confirmCard.Visibility = Visibility.Collapsed;
            _confirmPending = false;
            _pendingDriveStart = false;
            if (_running)
            {
                _overlay.SetState(CompanionState.Paused, "Stopped");
                UpdateStatus("Stopped", C_Hold);
                AddStep("active", "Stopped");
            }
            else if (hadWork)
            {
                _overlay.SetState(CompanionState.Idle, "Ready");
                UpdateStatus("Ready", C_Landed);
            }
            UpdateStopButtons();
            UpdateHandsFreeUi();
        }

        private void AnswerConfirm(bool approved)
        {
            // Ignore stale invocations of the hidden card: only a live request
            // may be answered, otherwise bogus "Allowed" steps pile up.
            if (!_confirmPending && (_activeClient == null || _activeClient._pendingConfirm == null)) return;
            _confirmPending = false;
            _confirmCard.Visibility = Visibility.Collapsed;
            _overlay.HideConfirm();
            AddStep("done", approved ? "Allowed" : "Denied");
            IntPtr restore = IntPtr.Zero;
            if (_activeClient != null)
            {
                restore = _activeClient.ConfirmForeground;
                _activeClient.ConfirmForeground = IntPtr.Zero;
                _activeClient.ReplyConfirm(approved);
            }
            if (restore != IntPtr.Zero)
            {
                // Clicking Allow/Deny activated the popover; hand focus back
                // to the app before the next command (press return, type...)
                // runs there instead of landing in our own window.
                Dispatcher.BeginInvoke(new Action(delegate { Win32.RestoreForeground(restore); }), DispatcherPriority.Background);
            }
        }

        private void AbortRunForTimeout(TimeSpan elapsed)
        {
            if (_uiTimedOut) return;
            _uiTimedOut = true;
            BrainClient.LogLine("UI timeout: task still running after " + elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)
                + "s (limit " + _runLimitSeconds.ToString("0", CultureInfo.InvariantCulture) + "s)");
            AddStep("error", "Task timed out — stopped waiting");
            UpdateStatus("Timed out", C_Cutaway);
            _overlay.SetState(CompanionState.Error, "Timed out");
            if (_runCts != null) { try { _runCts.Cancel(); } catch { } }
            if (_activeClient != null) { try { _activeClient.Stop(); } catch { } }
            if (_bgProc != null) { try { if (!_bgProc.HasExited) _bgProc.Kill(); } catch { } }
        }

        private void FinishRunUi(string outcome)
        {
            bool stopped = _stopRequested || outcome == "stopped";
            if (_stopRequested)
            {
                // Only an explicit Stop (Stop button, Esc, tray Stop) ends
                // continuous listening. A task the brain/guard stopped on its
                // own still goes back to listening for the next request.
                _continuousVoice = false;
                _voiceResumeTimer.Stop();
            }
            _running = false;
            _stopRequested = false;
            _uiTimedOut = false;
            _runLimitSeconds = 0;
            if (IsVisible) Topmost = true;
            _promptBox.IsEnabled = true;
            SetModeControlsEnabled(true);
            _runWatch.Stop();
            _uiTimer.Stop();
            _confirmCard.Visibility = Visibility.Collapsed;
            _confirmPending = false;
            _overlay.HideConfirm();
            _placeholder.Text = "Ask Skydrop to do something";
            _promptBox.Text = "";
            _nowSection.Visibility = Visibility.Collapsed;
            if (_activityDetail != null) _activityDetail.Visibility = Visibility.Collapsed;
            if (stopped)
            {
                UpdateStatus("Stopped", C_Hold);
                _overlay.SetState(CompanionState.Paused, "Stopped");
            }
            else if (outcome == "done")
            {
                UpdateStatus("Done", C_Landed);
                _overlay.SetState(CompanionState.Done, "Done");
            }
            else if (outcome == "timeout")
            {
                UpdateStatus("Timed out", C_Cutaway);
                _overlay.SetState(CompanionState.Error, "Timed out");
                SetAnswer("The task took too long and was stopped. Check your connection or try again.", true);
            }
            else if (outcome == "error")
            {
                UpdateStatus("Error", C_Cutaway);
                _overlay.SetState(CompanionState.Error, "Error");
            }
            RefreshRecent();
            UpdateStopButtons();
            UpdateHandsFreeUi();
            if (_continuousVoice)
            {
                // Continuous voice: after answering, keep listening automatically.
                ScheduleVoiceResume(outcome == "done" ? 320 : 700);
            }
        }

        private void SetModeControlsEnabled(bool enabled)
        {
            foreach (KeyValuePair<string, Button> kv in _modeButtons)
            {
                kv.Value.IsEnabled = enabled;
                kv.Value.Opacity = enabled ? 1.0 : 0.55;
            }
            _privateCombo.IsEnabled = enabled;
            _privateCustom.IsEnabled = enabled;
        }

        private void UpdateStopButtons()
        {
            bool active = _running || _voice.IsListening || _micUiListening || _continuousVoice;
            ApplyStopButton(_stopBtn, _stopLabel, active);
            if (_footerStop != null)
            {
                _footerStop.IsEnabled = active;
                _footerStop.Foreground = Brush(active ? "#FF8494" : C_Ink2);
            }
        }

        private static void ApplyStopButton(Button b, TextBlock label, bool active)
        {
            if (b == null) return;
            b.IsEnabled = active;
            if (active)
            {
                b.Background = Brush("#33222A");
                b.BorderBrush = Brush("#66E3365A");
                if (label != null) label.Foreground = Brush("#FFD5DC");
            }
            else
            {
                b.Background = Brush(C_Surface);
                b.BorderBrush = Brush(C_BorderStrong);
                if (label != null) label.Foreground = Brush(C_Ink);
            }
        }

        private void UpdateStatus(string text, string hexColor)
        {
            if (text == null) text = "";
            _statusText.Text = Shorten(text, 22);
            _statusDot.Fill = Brush(hexColor);
            _lastActivityUtc = DateTime.UtcNow;
            if (_activityDetail != null)
            {
                if (_running)
                {
                    _activityDetail.Text = Shorten(text, 90);
                    _activityDetail.Foreground = Brush(C_Ink2);
                    _activityDetail.Visibility = Visibility.Visible;
                }
                else
                {
                    _activityDetail.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void AddStep(string status, string text)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { AddStep(status, text); }));
                return;
            }
            _lastActivityUtc = DateTime.UtcNow;
            if (_stepsPanel.Children.Count > 10) _stepsPanel.Children.RemoveAt(0);
            double stepNow = _runWatch.Elapsed.TotalSeconds;
            double stepDelta = Math.Max(0.0, stepNow - _lastStepSec);
            _lastStepSec = stepNow;
            var row = new Grid { Height = 24 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement glyph = MakeStepGlyph(status);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(glyph, 0);
            row.Children.Add(glyph);

            bool active = status == "active" || status == "waiting" || status == "warn";
            var tb = new TextBlock
            {
                Text = text ?? "",
                Foreground = status == "error" ? Brush("#FF9AAA") : (status == "warn" ? Brush("#FFD27A") : Brush(C_Ink)),
                FontSize = 12.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0),
                ToolTip = text ?? ""
            };
            Grid.SetColumn(tb, 1);
            row.Children.Add(tb);

            var time = new TextBlock
            {
                Text = stepDelta < 10.0
                    ? stepDelta.ToString("0.0", CultureInfo.InvariantCulture) + " s"
                    : Math.Round(stepDelta).ToString("0", CultureInfo.InvariantCulture) + " s",
                Foreground = Brush(C_Ink3),
                FontSize = 11,
                FontFamily = new FontFamily(C_Mono),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(time, 2);
            row.Children.Add(time);

            _stepsPanel.Children.Add(row);
        }

        private static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "\u2026";
        }

        private static SolidColorBrush Brush(string hex)
        {
            return UiTheme.Brush(hex);
        }
    }
}
