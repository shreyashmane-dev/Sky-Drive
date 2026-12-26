using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FreefallWin
{
    public enum CompanionState
    {
        Idle,
        Listening,
        Thinking,
        Working,
        Paused,
        Waiting,
        Error,
        Done
    }

    /// <summary>
    /// The Skydrop companion: a drop that lives on the desktop, follows the real
    /// pointer while idle/listening/thinking, flies in a curved arc with a trail
    /// to targets while working, shows a state pill while a task/listening is
    /// active, and answers a double-tap by toggling the popover.
    /// Mirrors the upstream macOS BuddyModel / BuddyViews / Flight design.
    /// </summary>
    public class CompanionOverlay : Window
    {
        // ---- drop geometry (design space is 28 x 28, tip at 3,3) ----
        private const double DropSize = 34.0;            // DIP
        private const double K = DropSize / 28.0;        // design -> DIP
        private const double BodyCenter = 13.0 * K;      // body centre offset from tip
        private const double BodyRadius = 9.0 * K;
        private const double RestOffsetX = 26.0;
        private const double RestOffsetY = 22.0;
        private const double PillGap = 22.0;
        private const double PillHeight = 26.0;

        private const string DropGeoMarkup = "M 3,3 L 18.43,7.34 A 9,9 0 1 1 7.34,18.43 Z";

        // ---- palette (Theme.swift dark palette) ----
        // Accent colors follow the chosen theme accent (UiTheme), so the drop
        // recolors with Settings -> Appearance. Properties, not readonly
        // fields: they must resolve after UiTheme.Init has run.
        private static Color Canopy { get { return UiTheme.AccentRgb; } }
        private static Color CanopyHi { get { return UiTheme.AccentHiRgb; } }
        private static Color CanopyDeep { get { return UiTheme.AccentDeepRgb; } }
        private static readonly Color Hold = Color.FromRgb(0xFF, 0xBB, 0x2E);
        private static readonly Color HoldHi = Color.FromRgb(0xFF, 0xD1, 0x66);
        private static readonly Color HoldDeep = Color.FromRgb(0xD4, 0x8A, 0x00);
        private static readonly Color Cutaway = Color.FromRgb(0xFF, 0x55, 0x77);
        private static readonly Color CutawayDeep = Color.FromRgb(0xE3, 0x36, 0x5A);
        private static readonly Color Landed = Color.FromRgb(0x38, 0xC9, 0x8B);
        private static readonly Color Sky = Color.FromRgb(0x7E, 0xAF, 0xFF);
        private static readonly Color Ink = Color.FromRgb(0xF3, 0xF4, 0xF7);
        private static readonly Color Ink3 = Color.FromRgb(0x6D, 0x73, 0x80);

        // ---- events ----
        public event Action DropDoubleClicked;
        public event Action StopRequested;

        // ---- layers ----
        private readonly Canvas _canvas;
        private readonly Canvas _trailLayer;
        private readonly Border _highlightBox;
        private readonly Ellipse _ripple;
        private readonly ScaleTransform _rippleScale;
        private readonly Canvas _cursorGroup;
        private readonly TranslateTransform _cursorMove;
        private readonly Canvas _bodyHost;
        private readonly RotateTransform _tiltTransform;
        private readonly ScaleTransform _bodyScale;
        private readonly TranslateTransform _breathTransform;
        private readonly Path _dropFill;
        private readonly Path _dropStroke;
        private readonly Canvas _shimmerHost;
        private readonly Rectangle _shimmer;
        private readonly TranslateTransform _shimmerMove;
        private readonly Ellipse _shine;
        private readonly Canvas _glyphHost;
        private readonly Canvas _pauseGlyph;
        private readonly TextBlock _bangGlyph;
        private readonly System.Windows.Shapes.Path _checkGlyph;
        private readonly Ellipse _glow;
        private readonly Ellipse _ring1;
        private readonly Ellipse _ring2;
        private readonly ScaleTransform _ring1Scale;
        private readonly ScaleTransform _ring2Scale;
        private readonly Ellipse _burstRing;
        private readonly ScaleTransform _burstScale;
        private readonly Border _pill;
        private readonly Ellipse _pillDot;
        private readonly TextBlock _pillText;
        private readonly Border _pillStop;
        private readonly Border _answerCard;
        private readonly TextBlock _answerText;

        // ---- confirmation pill (mirrors upstream ConfirmPill) ----
        public event Action<bool> ConfirmAnswered;
        private readonly Border _confirmPill;
        private readonly TextBlock _confirmBadge;
        private readonly TextBlock _confirmSummary;
        private readonly TextBlock _confirmCountdown;
        private bool _confirmVisible = false;
        private double _confirmStart = 0;
        private double _confirmTotal = 60.0;
        private double _confirmW = 280;
        private double _confirmH = 34;
        private bool _pillWouldShow = false;

        private readonly Ellipse[] _trailPool = new Ellipse[12];

        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _resetTimer;
        private readonly DispatcherTimer _answerTimer;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        // ---- model ----
        private CompanionState _state = CompanionState.Idle;
        private string _label = "";
        private double _tipX = 200;
        private double _tipY = 200;
        private double _velX = 0;
        private double _velY = 0;
        private double _tilt = 0;
        private double _scale = 1;
        // User's Settings choice: size multiplier and whether the resting
        // breathing animation runs (Settings > Companion).
        private double _userScale = 1.0;
        private bool _breathingEnabled = true;

        /// <summary>Applies companion appearance settings (drop size, breathing).</summary>
        public void ApplySettings(FreefallSettings s)
        {
            if (s == null) return;
            try
            {
                _userScale = Math.Max(0.7, Math.Min(1.6, s.DropScale));
                _breathingEnabled = s.DropBreathing;
            }
            catch { }
        }
        private double _breath = 0;
        private double _breathTarget = 0;
        private double _micRaw = 0;
        private double _micLevel = 0;
        private bool _initialized = false;
        private bool _clickThrough = true;
        private volatile bool _active = false;

        // Stable home position (virtual-screen DIP, local to the overlay).
        // The drop never chases the pointer; it rests here and only leaves to
        // act, returning home when a task ends.
        private double _homeX = 120;
        private double _homeY = 80;
        private bool _homeComputed = false;

        private double _lastTickSec = 0;
        private double _lastStateChangeSec = 0;

        // flight (quadratic bezier, arcs up)
        private bool _flying = false;
        private double _fSX, _fSY, _fCX, _fCY, _fEX, _fEY;
        private double _fDur = 0.6;
        private double _fStart = 0;
        private bool _fRipple = false;
        private bool _fIsHome = false;
        private int _fScreenX = 0, _fScreenY = 0;
        private TaskCompletionSource<bool> _flightDone;

        // Cursor ride (Drive): the real pointer travels a curved, eased,
        // human-like path in device pixels from wherever it really is, while
        // the drop stays glued to it at the same rest offset as the macOS
        // companion instead of acting as the cursor itself.
        private const double CursorOffsetX = 24.0; // DIP right of the pointer
        private const double CursorOffsetY = 20.0; // DIP below the pointer
        private bool _fRide = false;
        private double _rSX, _rSY, _rCX, _rCY, _rEX, _rEY;
        private double _rPerpX = 0, _rPerpY = -1;
        private double _rWobble = 0;

        // effects
        private double _errorStart = -10;
        private double _burstStart = -10;
        private bool _rippleActive = false;
        private double _rippleStart = -10;
        private double _rippleX, _rippleY;

        // double-tap detection on the drop (screen clicks, via a low-level hook)
        private int _lastClickTick = 0;
        private Point _lastClickPos;
        private Win32.DropClickMonitor _clickMonitor;
        private IntPtr _hwnd = IntPtr.Zero;
        private int _lastTopmostTick = 0;

        // Shell panel (Start/Search) dodge: that UI lives in a higher window
        // band than normal topmost windows, so the drop stays visible beside
        // it instead of disappearing underneath it.
        private int _lastShellCheckTick = 0;
        private bool _shellPanelVisible = false;
        private bool _shellWasVisible = false;
        private double _shellL, _shellT, _shellR, _shellB;
        private bool _panelActive = false;
        private double _panelTipX, _panelTipY;

        // Taskbar reveal: manual (Drive flow) and pointer-hover reasons.
        private int _lastTaskbarHoverTick = 0;
        private bool _manualReveal = false;
        private bool _hoverReveal = false;

        public CompanionOverlay()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = true;

            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            _canvas = new Canvas();
            Content = _canvas;

            // ---- highlight box (guide / inspect rectangles) ----
            _highlightBox = new Border
            {
                BorderBrush = new SolidColorBrush(WithAlpha(Canopy, 230)),
                BorderThickness = new Thickness(2.5),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(WithAlpha(Canopy, 30)),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _canvas.Children.Add(_highlightBox);

            // ---- trail + ripple layer (absolute canvas coords) ----
            _trailLayer = new Canvas { IsHitTestVisible = false };
            _rippleScale = new ScaleTransform(0.4, 0.4, 13, 13);
            _ripple = new Ellipse
            {
                Width = 26, Height = 26,
                Stroke = new SolidColorBrush(WithAlpha(Canopy, 200)),
                StrokeThickness = 2,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = _rippleScale
            };
            _trailLayer.Children.Add(_ripple);
            for (int i = 0; i < _trailPool.Length; i++)
            {
                Ellipse d = new Ellipse
                {
                    Width = 8, Height = 8,
                    Fill = new SolidColorBrush(Canopy),
                    Opacity = 0,
                    IsHitTestVisible = false
                };
                _trailPool[i] = d;
                _trailLayer.Children.Add(d);
            }
            _canvas.Children.Add(_trailLayer);

            // ---- companion group: origin at the drop's tip ----
            _cursorMove = new TranslateTransform(_tipX, _tipY);
            _cursorGroup = new Canvas
            {
                Width = Width, Height = Height,
                RenderTransform = _cursorMove,
                IsHitTestVisible = true
            };

            // glow
            _glow = new Ellipse
            {
                Width = DropSize * 1.7,
                Height = DropSize * 1.7,
                Fill = MakeGlowBrush(Canopy, 120),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(_glow, BodyCenter - DropSize * 0.85);
            Canvas.SetTop(_glow, BodyCenter - DropSize * 0.85);
            _cursorGroup.Children.Add(_glow);

            // listening rings
            double ringBase = 22.0 * K;
            _ring1Scale = new ScaleTransform(1, 1, ringBase / 2, ringBase / 2);
            _ring1 = new Ellipse
            {
                Width = ringBase, Height = ringBase,
                Stroke = new SolidColorBrush(Canopy),
                StrokeThickness = 1.7,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = _ring1Scale
            };
            Canvas.SetLeft(_ring1, BodyCenter - ringBase / 2);
            Canvas.SetTop(_ring1, BodyCenter - ringBase / 2);
            _cursorGroup.Children.Add(_ring1);

            double ring2Base = 22.0 * K * 1.3;
            _ring2Scale = new ScaleTransform(1, 1, ring2Base / 2, ring2Base / 2);
            _ring2 = new Ellipse
            {
                Width = ring2Base, Height = ring2Base,
                Stroke = new SolidColorBrush(Canopy),
                StrokeThickness = 1.2,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = _ring2Scale
            };
            Canvas.SetLeft(_ring2, BodyCenter - ring2Base / 2);
            Canvas.SetTop(_ring2, BodyCenter - ring2Base / 2);
            _cursorGroup.Children.Add(_ring2);

            // done burst ring
            double burstBase = 22.0 * K;
            _burstScale = new ScaleTransform(0.6, 0.6, burstBase / 2, burstBase / 2);
            _burstRing = new Ellipse
            {
                Width = burstBase, Height = burstBase,
                Stroke = new SolidColorBrush(Landed),
                StrokeThickness = 2,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = _burstScale
            };
            Canvas.SetLeft(_burstRing, BodyCenter - burstBase / 2);
            Canvas.SetTop(_burstRing, BodyCenter - burstBase / 2);
            _cursorGroup.Children.Add(_burstRing);

            // body host (design 0..28 scaled): top-left placed so design tip sits on group origin
            _bodyHost = new Canvas
            {
                Width = DropSize,
                Height = DropSize
            };
            Canvas.SetLeft(_bodyHost, -3.0 * K);
            Canvas.SetTop(_bodyHost, -3.0 * K);
            _tiltTransform = new RotateTransform(0, DropSize / 2, DropSize / 2);
            _bodyScale = new ScaleTransform(1, 1, DropSize / 2, DropSize / 2);
            _breathTransform = new TranslateTransform(0, 0);
            TransformGroup bodyTg = new TransformGroup();
            bodyTg.Children.Add(_tiltTransform);
            bodyTg.Children.Add(_bodyScale);
            bodyTg.Children.Add(_breathTransform);
            _bodyHost.RenderTransform = bodyTg;
            _cursorGroup.Children.Add(_bodyHost);

            Geometry designGeo = Geometry.Parse(DropGeoMarkup);
            Geometry scaledGeo = designGeo.Clone();
            scaledGeo.Transform = new ScaleTransform(K, K);

            // fill (hit target for double-tap)
            _dropFill = new System.Windows.Shapes.Path
            {
                Data = scaledGeo,
                Fill = MakeBodyGradient(CanopyHi, Canopy, CanopyDeep),
                Stroke = null,
                IsHitTestVisible = true,
                Cursor = Cursors.Hand
            };
            _bodyHost.Children.Add(_dropFill);

            // thinking shimmer, clipped to the drop body
            _shimmerHost = new Canvas
            {
                Width = DropSize,
                Height = DropSize,
                Clip = scaledGeo,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            _shimmer = new Rectangle
            {
                Width = 14 * K,
                Height = 48 * K,
                Fill = MakeShimmerBrush(),
                IsHitTestVisible = false,
                RenderTransform = new RotateTransform(25, 7 * K, 24 * K)
            };
            Canvas.SetLeft(_shimmer, 7 * K);
            Canvas.SetTop(_shimmer, -8 * K);
            _shimmerMove = new TranslateTransform(0, 0);
            TransformGroup shTg = new TransformGroup();
            shTg.Children.Add(_shimmer.RenderTransform);
            shTg.Children.Add(_shimmerMove);
            _shimmer.RenderTransform = shTg;
            _shimmerHost.Children.Add(_shimmer);
            _bodyHost.Children.Add(_shimmerHost);

            // shine
            _shine = new Ellipse
            {
                Width = 9 * K, Height = 6 * K,
                Fill = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-45)
            };
            Canvas.SetLeft(_shine, 8 * K);
            Canvas.SetTop(_shine, 9.5 * K);
            _bodyHost.Children.Add(_shine);

            // white rim
            _dropStroke = new System.Windows.Shapes.Path
            {
                Data = scaledGeo,
                Fill = null,
                Stroke = new SolidColorBrush(Color.FromArgb(242, 255, 255, 255)),
                StrokeThickness = 1.7,
                IsHitTestVisible = false
            };
            _bodyHost.Children.Add(_dropStroke);

            // glyphs
            _glyphHost = new Canvas
            {
                Width = DropSize, Height = DropSize,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            _bodyHost.Children.Add(_glyphHost);

            _pauseGlyph = new Canvas { IsHitTestVisible = false };
            double barW = 2.2 * K, barH = 7.2 * K, barGap = 2.2 * K;
            double barsLeft = 16 * K - (barW * 2 + barGap) / 2;
            double barsTop = 16 * K - barH / 2;
            Border b1 = new Border { Width = barW, Height = barH, CornerRadius = new CornerRadius(0.9), Background = Brushes.White };
            Canvas.SetLeft(b1, barsLeft);
            Canvas.SetTop(b1, barsTop);
            _pauseGlyph.Children.Add(b1);
            Border b2 = new Border { Width = barW, Height = barH, CornerRadius = new CornerRadius(0.9), Background = Brushes.White };
            Canvas.SetLeft(b2, barsLeft + barW + barGap);
            Canvas.SetTop(b2, barsTop);
            _pauseGlyph.Children.Add(b2);
            _pauseGlyph.Visibility = Visibility.Collapsed;
            _glyphHost.Children.Add(_pauseGlyph);

            _bangGlyph = new TextBlock
            {
                Text = "!",
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Width = DropSize,
                TextAlignment = TextAlignment.Center,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            Canvas.SetTop(_bangGlyph, 16 * K - 10.5);
            _glyphHost.Children.Add(_bangGlyph);

            _checkGlyph = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M -3,0.2 L -0.9,2.3 L 3.4,-2.4"),
                Stroke = Brushes.White,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            TransformGroup chk = new TransformGroup();
            chk.Children.Add(new ScaleTransform(K, K));
            chk.Children.Add(new TranslateTransform(16 * K, 16 * K));
            _checkGlyph.RenderTransform = chk;
            _glyphHost.Children.Add(_checkGlyph);

            // ---- pill ----
            _pillDot = new Ellipse
            {
                Width = 6, Height = 6,
                Fill = new SolidColorBrush(Canopy),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _pillText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Ink),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _pillStop = new Border
            {
                Width = 18, Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "Stop task",
                IsHitTestVisible = true,
                Child = new Border
                {
                    Width = 7, Height = 7,
                    CornerRadius = new CornerRadius(1.5),
                    Background = new SolidColorBrush(Ink),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                }
            };
            _pillStop.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Action h = StopRequested;
                if (h != null) h();
            };
            StackPanel pillStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = true
            };
            pillStack.Children.Add(_pillDot);
            pillStack.Children.Add(_pillText);
            pillStack.Children.Add(_pillStop);
            _pill = new Border
            {
                Child = pillStack,
                Background = new SolidColorBrush(Color.FromArgb(242, 0x1D, 0x1F, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(13),
                Height = PillHeight,
                Padding = new Thickness(10, 0, 4, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = true
            };
            Canvas.SetTop(_pill, BodyCenter + PillGap);
            _pill.SizeChanged += delegate { RepositionPill(); };
            _cursorGroup.Children.Add(_pill);

            // ---- confirmation pill: countdown ring + summary + Cancel / Now ----
            _confirmBadge = new TextBlock
            {
                Text = "60",
                Foreground = new SolidColorBrush(Ink),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                FontFamily = new FontFamily("Consolas"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Border badgeRing = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                BorderBrush = new SolidColorBrush(Hold),
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 187, 46)),
                Child = _confirmBadge,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _confirmSummary = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Ink),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 220,
                Margin = new Thickness(7, 0, 0, 0),
                IsHitTestVisible = false
            };
            _confirmCountdown = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(Ink),
                Opacity = 0.72,
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                IsHitTestVisible = false
            };
            Rectangle sep = new Rectangle
            {
                Width = 0.7,
                Height = 18,
                Fill = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0),
                IsHitTestVisible = false
            };
            Button cancelBtn = MakeConfirmButton("Cancel", Ink, Color.FromArgb(26, 255, 255, 255), false);
            Button nowBtn = MakeConfirmButton("Now", CanopyHi, Color.FromArgb(34, 255, 143, 97), true);
            StackPanel confirmStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = true
            };
            confirmStack.Children.Add(badgeRing);
            confirmStack.Children.Add(_confirmSummary);
            confirmStack.Children.Add(_confirmCountdown);
            confirmStack.Children.Add(sep);
            confirmStack.Children.Add(cancelBtn);
            confirmStack.Children.Add(nowBtn);
            _confirmPill = new Border
            {
                Child = confirmStack,
                Background = new SolidColorBrush(Color.FromArgb(246, 0x1D, 0x1F, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(17),
                Height = 34,
                Padding = new Thickness(7, 0, 7, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = true
            };
            _cursorGroup.Children.Add(_confirmPill);

            _canvas.Children.Add(_cursorGroup);

            // ---- answer card ----
            _answerText = new TextBlock
            {
                Foreground = new SolidColorBrush(Ink),
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380
            };
            _answerCard = new Border
            {
                Child = _answerText,
                Background = new SolidColorBrush(Color.FromArgb(246, 0x1D, 0x1F, 0x26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(225, 72, 78, 94)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 11, 14, 11),
                Opacity = 0,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _canvas.Children.Add(_answerCard);

            _resetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.0) };
            _resetTimer.Tick += delegate
            {
                _resetTimer.Stop();
                SetState(CompanionState.Idle, "");
            };

            _answerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8.5) };
            _answerTimer.Tick += delegate
            {
                _answerTimer.Stop();
                FadeOut(_answerCard);
            };

            _timer = new DispatcherTimer(DispatcherPriority.Render);
            _timer.Interval = TimeSpan.FromMilliseconds(33);
            _timer.Tick += delegate { Tick(); };

            SourceInitialized += delegate
            {
                Win32.SetOverlayClickThrough(this, true);
                _clickThrough = true;
                Win32.ExcludeFromCapture(this);
                _hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                Win32.ReassertTopmost(_hwnd);
                _clickMonitor = new Win32.DropClickMonitor();
                _clickMonitor.LeftDown = OnGlobalLeftDown;
                _clickMonitor.Start();
            };
            Loaded += delegate
            {
                _active = true;
                if (!_timer.IsEnabled) _timer.Start();
                if (_hwnd != IntPtr.Zero) Win32.ReassertTopmost(_hwnd);
            };
            // Show Desktop and some full-screen apps minimize every window.
            // The drop is permanent, so restore it and keep it on top.
            StateChanged += delegate
            {
                if (_disposed) return;
                if (WindowState == WindowState.Minimized)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_disposed) return;
                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                        if (_hwnd != IntPtr.Zero) Win32.ReassertTopmost(_hwnd);
                    }));
                    return;
                }
                if (_hwnd != IntPtr.Zero) Win32.ReassertTopmost(_hwnd);
            };
            Closed += delegate
            {
                _active = false;
                try { _timer.Stop(); } catch { }
            };
        }

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        public void SetState(CompanionState state, string label)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { SetState(state, label); }));
                return;
            }
            CompanionState prev = _state;
            _state = state;
            _label = label ?? "";
            _resetTimer.Stop();

            string word;
            switch (state)
            {
                case CompanionState.Listening: word = string.IsNullOrEmpty(_label) ? "Listening" : Shorten(_label, 32); break;
                case CompanionState.Thinking: word = string.IsNullOrEmpty(_label) ? "Thinking" : Shorten(_label, 36); break;
                case CompanionState.Working: word = string.IsNullOrEmpty(_label) ? "Working" : Shorten(_label, 36); break;
                case CompanionState.Paused: word = string.IsNullOrEmpty(_label) ? "Paused" : Shorten(_label, 36); break;
                case CompanionState.Waiting: word = string.IsNullOrEmpty(_label) ? "Waiting for you" : Shorten(_label, 36); break;
                case CompanionState.Error: word = string.IsNullOrEmpty(_label) ? "Error" : Shorten(_label, 40); break;
                case CompanionState.Done: word = string.IsNullOrEmpty(_label) ? "Done" : Shorten(_label, 32); break;
                default: word = ""; break;
            }

            // body colours
            if (state == CompanionState.Paused || state == CompanionState.Waiting)
            {
                _dropFill.Fill = MakeBodyGradient(HoldHi, Hold, HoldDeep);
                _glow.Fill = MakeGlowBrush(Hold, 118);
                _ring1.Stroke = new SolidColorBrush(Hold);
                _ring2.Stroke = new SolidColorBrush(Hold);
                _pillDot.Fill = new SolidColorBrush(Hold);
            }
            else if (state == CompanionState.Error)
            {
                _dropFill.Fill = MakeBodyGradient(Cutaway, Cutaway, CutawayDeep);
                _glow.Fill = MakeGlowBrush(Cutaway, 110);
                _ring1.Stroke = new SolidColorBrush(Cutaway);
                _ring2.Stroke = new SolidColorBrush(Cutaway);
                _pillDot.Fill = new SolidColorBrush(Cutaway);
            }
            else
            {
                _dropFill.Fill = MakeBodyGradient(CanopyHi, Canopy, CanopyDeep);
                _glow.Fill = MakeGlowBrush(Canopy, (byte)(state == CompanionState.Working ? 135 : 105));
                _ring1.Stroke = new SolidColorBrush(Canopy);
                _ring2.Stroke = new SolidColorBrush(Canopy);
                _pillDot.Fill = new SolidColorBrush(state == CompanionState.Done ? Landed : Canopy);
            }

            // glyphs
            _pauseGlyph.Visibility = (state == CompanionState.Paused || state == CompanionState.Waiting) ? Visibility.Visible : Visibility.Collapsed;
            _bangGlyph.Visibility = state == CompanionState.Error ? Visibility.Visible : Visibility.Collapsed;
            _checkGlyph.Visibility = state == CompanionState.Done ? Visibility.Visible : Visibility.Collapsed;
            _glyphHost.Visibility = (state == CompanionState.Paused || state == CompanionState.Waiting || state == CompanionState.Error || state == CompanionState.Done)
                ? Visibility.Visible : Visibility.Collapsed;
            _shine.Visibility = (state == CompanionState.Paused || state == CompanionState.Waiting || state == CompanionState.Error || state == CompanionState.Done)
                ? Visibility.Collapsed : Visibility.Visible;

            // shimmer only while thinking
            _shimmerHost.Visibility = state == CompanionState.Thinking ? Visibility.Visible : Visibility.Collapsed;

            // Little pop of life when a task starts acting (typing/clicking).
            if (state == CompanionState.Working && prev != CompanionState.Working)
            {
                _scale = 1.14;
                _tilt = 0;
            }

            // pill visibility (hidden while idle, like upstream)
            bool showPill = state != CompanionState.Idle && !string.IsNullOrEmpty(word);
            if (state == CompanionState.Listening)
            {
                _pillText.Text = string.IsNullOrEmpty(_label) ? "Listening" : _label;
                if (_pillText.Text.Length > 32) _pillText.Text = Shorten(_pillText.Text, 32);
            }
            else
            {
                _pillText.Text = word;
            }
            _pill.Visibility = (showPill && !_confirmVisible) ? Visibility.Visible : Visibility.Collapsed;
            _pillWouldShow = showPill;
            if (showPill) RepositionPill();

            double now = _clock.Elapsed.TotalSeconds;
            _lastStateChangeSec = now;

            if (state == CompanionState.Done)
            {
                _burstStart = now;
                _resetTimer.Interval = TimeSpan.FromSeconds(4.0);
                _resetTimer.Start();
            }
            else if (state == CompanionState.Error)
            {
                _errorStart = now;
                _resetTimer.Interval = TimeSpan.FromSeconds(4.0);
                _resetTimer.Start();
            }
            else if (state == CompanionState.Paused && string.Equals(word, "Stopped", StringComparison.OrdinalIgnoreCase))
            {
                _resetTimer.Interval = TimeSpan.FromSeconds(2.8);
                _resetTimer.Start();
            }

            // After finishing (or on idle) the companion glides back to its
            // resting place instead of staying parked on the user's screen.
            if (state == CompanionState.Done || state == CompanionState.Error || state == CompanionState.Idle
                || (state == CompanionState.Paused && string.Equals(word, "Stopped", StringComparison.OrdinalIgnoreCase)))
            {
                GoHome();
            }
        }

        /// <summary>Live microphone level feedback (scales the listening rings).</summary>
        public void SetMicLevel(float level)
        {
            if (level < 0f) level = 0f;
            if (level > 1f) level = 1f;
            _micRaw = level;
        }

        /// <summary>Send the drop flying (curved arc, tilt, trail) to a screen pixel.</summary>
        public void FlyToScreenPixel(double screenX, double screenY, string label, bool showClickRipple)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { FlyToScreenPixel(screenX, screenY, label, showClickRipple); }));
                return;
            }
            Point dip = DeviceToDip(screenX, screenY);
            FlyToInternal(dip.X, dip.Y, label, showClickRipple, false, (int)Math.Round(screenX), (int)Math.Round(screenY));
        }

        /// <summary>
        /// Fly to a screen pixel and complete when the drop has landed. When
        /// <paramref name="moveCursor"/> is true (Drive mode) the real pointer
        /// is what travels from its actual current position along a curved,
        /// eased human-like path, and the drop accompanies it at its rest
        /// offset instead of acting as the pointer itself.
        /// </summary>
        public Task FlyToScreenPixelAsync(double screenX, double screenY, string label, bool showClickRipple, bool moveCursor)
        {
            if (_disposed) return Task.FromResult(false);
            int sx = (int)Math.Round(screenX);
            int sy = (int)Math.Round(screenY);
            if (!_active)
            {
                // Headless (self-test): never block on a dispatcher that is not pumping.
                if (moveCursor) Win32.MoveMouse(sx, sy);
                return Task.FromResult(true);
            }
            if (!Dispatcher.CheckAccess())
            {
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try
                    {
                        Task t = FlyToScreenPixelAsync(screenX, screenY, label, showClickRipple, moveCursor);
                        t.ContinueWith(delegate(Task done)
                        {
                            if (done.IsFaulted) tcs.TrySetException(done.Exception.InnerException ?? done.Exception);
                            else if (done.IsCanceled) tcs.TrySetCanceled();
                            else tcs.TrySetResult(true);
                        }, TaskScheduler.Default);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
                return tcs.Task;
            }
            if (moveCursor)
            {
                return RideCursorAsync(screenX, screenY, label, showClickRipple);
            }
            if (_timer == null || !_timer.IsEnabled)
            {
                // Window not pumping yet: land instantly instead of waiting.
                Point instant = DeviceToDip(screenX, screenY);
                double lx = ClampTipX(instant.X - Left);
                double ly = ClampTipY(instant.Y - Top);
                _tipX = lx; _tipY = ly;
                if (!string.IsNullOrEmpty(label))
                {
                    _pillText.Text = Shorten(label, 36);
                    _pill.Visibility = Visibility.Visible;
                    RepositionPill();
                }
                if (showClickRipple) TriggerRipple(lx, ly);
                return Task.FromResult(true);
            }
            Point dip = DeviceToDip(screenX, screenY);
            return FlyToInternal(dip.X, dip.Y, label, showClickRipple, false, sx, sy);
        }

        /// <summary>
        /// Drive mode: the real computer pointer moves from its actual current
        /// spot to the target along a curved, eased, slightly organic path,
        /// and the drop hurries beside it then rides along, instead of the drop
        /// flying around pretending to be the cursor. Completes on landing.
        /// </summary>
        private async Task RideCursorAsync(double screenX, double screenY, string label, bool showClickRipple)
        {
            int sx = (int)Math.Round(screenX);
            int sy = (int)Math.Round(screenY);
            if (!string.IsNullOrEmpty(label))
            {
                _pillText.Text = Shorten(label, 36);
                _pill.Visibility = Visibility.Visible;
                RepositionPill();
            }
            if (_timer == null || !_timer.IsEnabled)
            {
                Win32.MoveMouse(sx, sy);
                Point instant = DeviceToDip(screenX, screenY);
                _tipX = ClampTipX(instant.X - Left + CursorOffsetX);
                _tipY = ClampTipY(instant.Y - Top + CursorOffsetY);
                if (showClickRipple) TriggerRipple(instant.X - Left, instant.Y - Top);
                return;
            }
            Win32.POINT cur;
            if (!Win32.GetCursorPos(out cur)) { cur.X = sx; cur.Y = sy; }
            // The drop must be beside the pointer before it can steer it; if it
            // was resting at home, let it hurry over in an arc first (normal
            // clicks can't move the pointer until the drop has caught it).
            Point curDip = DeviceToDip(cur.X, cur.Y);
            double attachX = ClampTipX(curDip.X - Left + CursorOffsetX);
            double attachY = ClampTipY(curDip.Y - Top + CursorOffsetY);
            double adx = attachX - _tipX, ady = attachY - _tipY;
            if (adx * adx + ady * ady > 9.0)
            {
                bool caught = await PlanFlight(attachX, attachY, false, false, int.MinValue, int.MinValue, true);
                if (!caught || _disposed) return;
                // Re-read where the pointer really is after the catch-up.
                if (!Win32.GetCursorPos(out cur)) { cur.X = sx; cur.Y = sy; }
            }
            await PlanCursorRide(cur.X, cur.Y, sx, sy, showClickRipple);
        }

        private Task PlanCursorRide(int curX, int curY, int targetX, int targetY, bool showClickRipple)
        {
            if (_flying)
            {
                _flying = false;
                CompleteFlight(false);
            }
            double sx = curX, sy = curY, ex = targetX, ey = targetY;
            double dx = ex - sx, dy = ey - sy;
            double d = Math.Max(0.001, Math.Sqrt(dx * dx + dy * dy));
            double nx = -dy / d, ny = dx / d;
            // Arc upward like a hand swinging the pointer in a natural curve.
            if (ny > 0 || (ny == 0 && nx > 0)) { nx = -nx; ny = -ny; }
            double lift = Math.Min(d * 0.085, 52.0);
            _rSX = sx; _rSY = sy;
            _rCX = (sx + ex) / 2.0 + nx * lift; _rCY = (sy + ey) / 2.0 + ny * lift;
            _rEX = ex; _rEY = ey;
            _rPerpX = nx; _rPerpY = ny;
            _rWobble = Math.Min(d * 0.006, 4.5);
            _fDur = Math.Min(Math.Max(0.30 + d / 1800.0, 0.34), 1.15);
            _fStart = _clock.Elapsed.TotalSeconds;

            // Drop tip path (local DIP) = pointer path + rest offset, so the
            // trail and tilt come from the same curve as the real cursor.
            Point sDip = DeviceToDip(sx, sy);
            Point cDip = DeviceToDip(_rCX, _rCY);
            Point eDip = DeviceToDip(ex, ey);
            _fSX = sDip.X - Left + CursorOffsetX; _fSY = sDip.Y - Top + CursorOffsetY;
            _fCX = cDip.X - Left + CursorOffsetX; _fCY = cDip.Y - Top + CursorOffsetY;
            _fEX = ClampTipX(eDip.X - Left + CursorOffsetX);
            _fEY = ClampTipY(eDip.Y - Top + CursorOffsetY);

            _flying = true;
            _fRide = true;
            _fRipple = showClickRipple;
            _fIsHome = false;
            _fScreenX = targetX;
            _fScreenY = targetY;
            _velX = 0; _velY = 0;
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            _flightDone = tcs;
            return tcs.Task;
        }

        /// <summary>Fly to a point given in virtual-screen DIP coordinates.</summary>
        public void FlyTo(double dipX, double dipY, string label, bool showClickRipple)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { FlyTo(dipX, dipY, label, showClickRipple); }));
                return;
            }
            FlyToInternal(dipX, dipY, label, showClickRipple, false, int.MinValue, int.MinValue);
        }

        public void ShowHighlightScreenPixel(double screenX, double screenY, double screenW, double screenH)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { ShowHighlightScreenPixel(screenX, screenY, screenW, screenH); }));
                return;
            }
            Point p1 = DeviceToDip(screenX, screenY);
            Point p2 = DeviceToDip(screenX + screenW, screenY + screenH);
            Canvas.SetLeft(_highlightBox, p1.X - Left);
            Canvas.SetTop(_highlightBox, p1.Y - Top);
            _highlightBox.Width = Math.Max(12, p2.X - p1.X);
            _highlightBox.Height = Math.Max(12, p2.Y - p1.Y);
            _highlightBox.Visibility = Visibility.Visible;
        }

        public void ShowHighlight(double screenX, double screenY, double w, double h)
        {
            ShowHighlightScreenPixel(screenX, screenY, w, h);
        }

        public void ClearMarks()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(ClearMarks));
                return;
            }
            _highlightBox.Visibility = Visibility.Collapsed;
            FadeOut(_answerCard);
        }

        public void ShowAnswer(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _answerText.Text = text.Trim();
                _answerCard.Measure(new Size(420, 400));
                double cw = _answerCard.DesiredSize.Width;
                double ch = _answerCard.DesiredSize.Height;
                System.Drawing.Rectangle work = Win32.CursorWorkArea();
                Point tl = DeviceToDip(work.Left, work.Top);
                Point br = DeviceToDip(work.Right, work.Bottom);
                double localLeft = tl.X - Left;
                double localTop = tl.Y - Top;
                double localRight = br.X - Left;
                double localBottom = br.Y - Top;
                Canvas.SetLeft(_answerCard, Math.Max(localLeft + 12, localRight - cw - 20));
                Canvas.SetTop(_answerCard, Math.Max(localTop + 12, localBottom - ch - 20));
                _answerCard.Visibility = Visibility.Visible;
                _answerCard.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1.0, TimeSpan.FromMilliseconds(200)));
                _answerTimer.Stop();
                _answerTimer.Start();
            }));
        }

        // ------------------------------------------------------------------
        // Input
        // ------------------------------------------------------------------

        private bool OnGlobalLeftDown(int screenX, int screenY)
        {
            if (_disposed || _flying) return false;
            Point dip = DeviceToDip(screenX, screenY);
            double lx = dip.X - Left;
            double ly = dip.Y - Top;
            double cx = _tipX + BodyCenter;
            double cy = _tipY + BodyCenter;
            double dx = lx - cx, dy = ly - cy;
            double r = BodyRadius + 11.0;
            if (dx * dx + dy * dy > r * r) return false;
            int now = Environment.TickCount;
            if (_lastClickTick != 0)
            {
                int elapsed = unchecked(now - _lastClickTick);
                double ddx = lx - _lastClickPos.X, ddy = ly - _lastClickPos.Y;
                if (elapsed >= 0 && elapsed <= System.Windows.Forms.SystemInformation.DoubleClickTime && ddx * ddx + ddy * ddy <= 34 * 34)
                {
                    _lastClickTick = 0;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        Action h = DropDoubleClicked;
                        if (h != null) h();
                    }));
                    return true;
                }
            }
            _lastClickTick = now;
            _lastClickPos = new Point(lx, ly);
            // Swallow the click so the app under the drop doesn't react to it.
            return true;
        }

        // ------------------------------------------------------------------
        // Animation loop
        // ------------------------------------------------------------------

        private void Tick()
        {
            if (_disposed) return;
            double now = _clock.Elapsed.TotalSeconds;
            double dt = 0.016;
            if (_lastTickSec > 0)
            {
                dt = now - _lastTickSec;
                if (dt < 0) dt = 0.001;
                if (dt > 0.05) dt = 0.05;
            }
            _lastTickSec = now;

            // Keep above other topmost windows (taskbar flyouts, notifications,
            // other always-on-top apps) and undo Show Desktop minimization.
            // Only every 400 ms, with no activation or movement.
            int tickNow = Environment.TickCount;
            if (_hwnd != IntPtr.Zero && unchecked(tickNow - _lastTopmostTick) >= 400)
            {
                _lastTopmostTick = tickNow;
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Win32.ReassertTopmost(_hwnd);
            }

            // Let a hidden taskbar slide out when the pointer reaches the
            // screen edge, even though our click-through overlay covers it.
            if (unchecked(tickNow - _lastTaskbarHoverTick) >= 120)
            {
                _lastTaskbarHoverTick = tickNow;
                UpdateTaskbarHoverReveal();
            }

            // Full-screen layered windows redraw on every transform change, so
            // only run at pointer-tracking speed while actually flying; rest
            // breathing and pulses are smooth at 30 fps.
            TimeSpan wantInterval = _flying ? TimeSpan.FromMilliseconds(16) : TimeSpan.FromMilliseconds(33);
            if (_timer.Interval != wantInterval) _timer.Interval = wantInterval;

            if (!_initialized)
            {
                ComputeHome();
                _tipX = _homeX;
                _tipY = _homeY;
                _initialized = true;
            }

            // mic level smoothing (40 ms attack, 180 ms release)
            double tau = _micRaw > _micLevel ? 0.04 : 0.18;
            double alpha = 1.0 - Math.Exp(-dt / tau);
            _micLevel += (_micRaw - _micLevel) * alpha;

            if (_flying)
            {
                UpdateFlight(now);
            }
            else
            {
                _velX *= Math.Exp(-10.0 * dt);
                _velY *= Math.Exp(-10.0 * dt);
                _tilt += (0.0 - _tilt) * Math.Min(1.0, dt * 12.0);
                _scale += (1.0 - _scale) * Math.Min(1.0, dt * 12.0);
                HideTrail();
            }

            // Keep clear of an open Start/Search/shell panel (higher window
            // band): the drop dodges to the panel's nearest edge so it stays
            // visible and animated while Drive clicks through the panel.
            UpdateShellPanelDodge(now, dt);

            // Resting breath (3 s) or a livelier pulse while acting so typing
            // and clicking never look frozen.
            bool restState = _state == CompanionState.Idle || _state == CompanionState.Listening
                || _state == CompanionState.Thinking || _state == CompanionState.Waiting;
            if (!_flying && restState && _breathingEnabled)
            {
                double phase = 2.0 * Math.PI * (now / 3.0);
                _breathTarget = 0.5 - 0.5 * Math.Cos(phase);
            }
            else if (!_flying && _state == CompanionState.Working)
            {
                double phase = 2.0 * Math.PI * (now / 0.9);
                _breathTarget = 0.5 - 0.5 * Math.Cos(phase);
            }
            else
            {
                _breathTarget = 0.0;
            }
            _breath += (_breathTarget - _breath) * Math.Min(1.0, dt * 6.0);

            // error shake: 3 cycles, 6 DIP, 0.4 s
            double shakeX = 0;
            double et = now - _errorStart;
            if (et >= 0 && et < 0.4)
            {
                shakeX = 6.0 * Math.Sin(et / 0.4 * 3.0 * 2.0 * Math.PI) * (1.0 - et / 0.4);
            }
            double cx = _tipX + shakeX;
            if (_cursorMove.X != cx) _cursorMove.X = cx;
            if (_cursorMove.Y != _tipY) _cursorMove.Y = _tipY;

            // confirmation countdown (auto-denies like the Mac pill)
            if (_confirmVisible)
            {
                double rem = _confirmTotal - (now - _confirmStart);
                if (rem <= 0.05)
                {
                    HideConfirm();
                    Action<bool> timeoutHandler = ConfirmAnswered;
                    if (timeoutHandler != null) timeoutHandler(false);
                }
                else
                {
                    int secs = (int)Math.Ceiling(rem);
                    string s = secs.ToString();
                    if (!string.Equals(_confirmBadge.Text, s, StringComparison.Ordinal))
                    {
                        _confirmBadge.Text = s;
                        _confirmCountdown.Text = "in " + s + " s";
                    }
                }
                PositionConfirmPill();
            }

            // body transforms (touch WPF only when the value really changed)
            if (_tiltTransform.Angle != _tilt) _tiltTransform.Angle = _tilt;
            double breathScale = 1.0 + 0.06 * _breath;
            double bodyScale = _scale * breathScale * _userScale;
            if (_bodyScale.ScaleX != bodyScale) _bodyScale.ScaleX = bodyScale;
            if (_bodyScale.ScaleY != bodyScale) _bodyScale.ScaleY = bodyScale;
            double breathY = -2.4 * K * _breath;
            if (_breathTransform.Y != breathY) _breathTransform.Y = breathY;

            UpdateEffects(now);

            // click-through only while the pointer is over the pill
            double ptrX = 0, ptrY = 0;
            bool havePtr = TryGetPointerLocal(out ptrX, out ptrY);
            bool interactive = IsPointerInteractive(havePtr ? ptrX : double.NaN, ptrY);
            if (interactive == _clickThrough)
            {
                Win32.SetOverlayClickThrough(this, !interactive);
                _clickThrough = !interactive;
            }
        }

        private bool _disposed = false;
        private bool _revealShrunk = false;
        private int _revealOrigX, _revealOrigY, _revealOrigW, _revealOrigH;

        /// <summary>
        /// While the auto-hidden taskbar needs to slide out (Drive clicking
        /// Start, or the user reaching the screen edge), keep our full-screen
        /// overlay a few pixels clear of the screen edges. Windows suppresses
        /// taskbar reveal when a topmost window covers the edge, even a
        /// click-through transparent one.
        /// </summary>
        public void SetTaskbarRevealMode(bool shrink)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { SetTaskbarRevealMode(shrink); }));
                return;
            }
            _manualReveal = shrink;
            ApplyTaskbarReveal(_manualReveal || _hoverReveal);
        }

        private void UpdateTaskbarHoverReveal()
        {
            if (_disposed) return;
            bool show = _hoverReveal;
            try
            {
                if (!Win32.IsTaskbarAutoHidden())
                {
                    show = false;
                }
                else
                {
                    Win32.POINT p;
                    if (Win32.GetCursorPos(out p))
                    {
                        System.Drawing.Rectangle b = Win32.PrimaryBounds();
                        const int trigger = 2;
                        const int keep = 96;
                        bool nearBottom = p.Y >= b.Bottom - 1 - trigger;
                        bool nearRight = p.X >= b.Right - 1 - trigger;
                        bool inStrip = p.Y >= b.Bottom - keep || p.X >= b.Right - keep;
                        if (nearBottom || nearRight) show = true;
                        else if (show && !inStrip) show = false;
                    }
                }
            }
            catch { }
            if (show != _hoverReveal)
            {
                _hoverReveal = show;
                BrainClient.LogLine("overlay: pointer edge taskbar reveal=" + (show ? "on" : "off"));
                ApplyTaskbarReveal(_manualReveal || _hoverReveal);
            }
        }

        private void ApplyTaskbarReveal(bool shrink)
        {
            try
            {
                if (_hwnd == IntPtr.Zero) return;
                if (shrink && !_revealShrunk)
                {
                    if (!Win32.TryGetWindowRect(_hwnd, out _revealOrigX, out _revealOrigY, out _revealOrigW, out _revealOrigH)) return;
                    Win32.SetWindowBounds(_hwnd, _revealOrigX, _revealOrigY, _revealOrigW - 8, _revealOrigH - 8);
                    _revealShrunk = true;
                }
                else if (!shrink && _revealShrunk)
                {
                    Win32.SetWindowBounds(_hwnd, _revealOrigX, _revealOrigY, _revealOrigW, _revealOrigH);
                    _revealShrunk = false;
                }
            }
            catch { }
        }

        private void UpdateShellPanelDodge(double now, double dt)
        {
            int tick = Environment.TickCount;
            if (unchecked(tick - _lastShellCheckTick) >= 120)
            {
                _lastShellCheckTick = tick;
                _shellPanelVisible = false;
                int pl, pt, pw, ph;
                if (Win32.TryGetShellPanelRect(out pl, out pt, out pw, out ph) && pw >= 200 && ph >= 200)
                {
                    Point p1 = DeviceToDip(pl, pt);
                    Point p2 = DeviceToDip(pl + pw, pt + ph);
                    double sl = p1.X - Left, st = p1.Y - Top;
                    double sr = p2.X - Left, sb = p2.Y - Top;
                    // Ignore surfaces that cover (almost) the whole screen.
                    if (sr - sl < Width * 0.94 && sb - st < Height * 0.98 && sl > -Width * 0.5)
                    {
                        _shellL = sl; _shellT = st; _shellR = sr; _shellB = sb;
                        _shellPanelVisible = true;
                    }
                }
            }
            if (!_shellPanelVisible)
            {
                if (_shellWasVisible)
                {
                    _shellWasVisible = false;
                    BrainClient.LogLine("overlay: shell panel closed");
                }
                _panelActive = false;
                return;
            }
            if (!_shellWasVisible)
            {
                _shellWasVisible = true;
                BrainClient.LogLine("overlay: shell panel visible dip=" + Math.Round(_shellL) + "," + Math.Round(_shellT)
                    + ".." + Math.Round(_shellR) + "," + Math.Round(_shellB));
            }
            double margin = BodyRadius + 14.0;
            double minCx = BodyRadius + 4.0, maxCx = Width - BodyRadius - 4.0;
            double minCy = BodyRadius + 4.0, maxCy = Height - BodyRadius - 4.0;
            double cx = _tipX + BodyCenter, cy = _tipY + BodyCenter;
            double l = _shellL - margin, r = _shellR + margin;
            double t = _shellT - margin, b = _shellB + margin;
            if (cx <= l || cx >= r || cy <= t || cy >= b)
            {
                _panelActive = false;
                return;
            }
            // Project to the nearest side of the panel that still fits on screen.
            double best = double.MaxValue, tcx = cx, tcy = cy;
            if (l >= minCx && l <= maxCx) { double d = cx - l; if (d >= 0 && d < best) { best = d; tcx = l; tcy = cy; } }
            if (r >= minCx && r <= maxCx) { double d = r - cx; if (d >= 0 && d < best) { best = d; tcx = r; tcy = cy; } }
            if (t >= minCy && t <= maxCy) { double d = cy - t; if (d >= 0 && d < best) { best = d; tcy = t; tcx = cx; } }
            if (b >= minCy && b <= maxCy) { double d = b - cy; if (d >= 0 && d < best) { best = d; tcy = b; tcx = cx; } }
            if (best == double.MaxValue)
            {
                _panelActive = false;
                return;
            }
            tcx = Math.Max(minCx, Math.Min(maxCx, tcx));
            tcy = Math.Max(minCy, Math.Min(maxCy, tcy));
            double targetTipX = tcx - BodyCenter, targetTipY = tcy - BodyCenter;
            if (!_panelActive)
            {
                _panelActive = true;
                _panelTipX = _tipX;
                _panelTipY = _tipY;
                BrainClient.LogLine("overlay: dodging shell panel to dip=" + Math.Round(targetTipX) + "," + Math.Round(targetTipY));
            }
            double a = 1.0 - Math.Exp(-dt * 18.0);
            _panelTipX += (targetTipX - _panelTipX) * a;
            _panelTipY += (targetTipY - _panelTipY) * a;
            if (Math.Abs(targetTipX - _panelTipX) < 0.5 && Math.Abs(targetTipY - _panelTipY) < 0.5)
            {
                _panelTipX = targetTipX;
                _panelTipY = targetTipY;
            }
            // Never let the smoothed path cut through the panel interior.
            double scx = _panelTipX + BodyCenter, scy = _panelTipY + BodyCenter;
            if (scx > l && scx < r && scy > t && scy < b)
            {
                double dl = scx - l, dr = r - scx, dtp = scy - t, db = b - scy;
                double m = Math.Min(Math.Min(dl, dr), Math.Min(dtp, db));
                if (m == dl) _panelTipX = l - BodyCenter;
                else if (m == dr) _panelTipX = r - BodyCenter;
                else if (m == dtp) _panelTipY = t - BodyCenter;
                else _panelTipY = b - BodyCenter;
            }
            _panelTipX = Math.Max(minCx - BodyCenter, Math.Min(maxCx - BodyCenter, _panelTipX));
            _panelTipY = Math.Max(minCy - BodyCenter, Math.Min(maxCy - BodyCenter, _panelTipY));
            _tipX = _panelTipX;
            _tipY = _panelTipY;
        }

        protected override void OnClosed(EventArgs e)
        {
            _disposed = true;
            _active = false;
            try { _timer.Stop(); } catch { }
            try { if (_clickMonitor != null) { _clickMonitor.Dispose(); _clickMonitor = null; } } catch { }
            base.OnClosed(e);
        }

        private double ClampTipX(double x)
        {
            double max = Math.Max(4, Width - (BodyCenter + BodyRadius) - 2);
            if (x < -BodyCenter + BodyRadius) x = -BodyCenter + BodyRadius;
            if (x > max) x = max;
            return x;
        }

        private double ClampTipY(double y)
        {
            double max = Math.Max(4, Height - (BodyCenter + BodyRadius) - 2);
            if (y < -BodyCenter + BodyRadius) y = -BodyCenter + BodyRadius;
            if (y > max) y = max;
            return y;
        }

        private bool IsPointerInteractive(double ptrX, double ptrY)
        {
            if (double.IsNaN(ptrX)) return false;
            // The drop itself is click-handled by the low-level hook; only the
            // pill (with its Stop button) needs real window hit-testing here.
            if (_confirmVisible)
            {
                double cw = _confirmW > 0 ? _confirmW : _confirmPill.DesiredSize.Width;
                double cl = _tipX + Canvas.GetLeft(_confirmPill);
                double ct = _tipY + Canvas.GetTop(_confirmPill);
                if (ptrX >= cl - 4 && ptrX <= cl + cw + 4 && ptrY >= ct - 4 && ptrY <= ct + _confirmH + 4) return true;
            }
            if (_pill.Visibility == Visibility.Visible)
            {
                double pw = _pill.ActualWidth > 0 ? _pill.ActualWidth : _pill.DesiredSize.Width;
                double pl = _tipX + BodyCenter - pw / 2;
                double pt = _tipY + BodyCenter + PillGap;
                if (ptrX >= pl - 3 && ptrX <= pl + pw + 3 && ptrY >= pt - 3 && ptrY <= pt + PillHeight + 3) return true;
            }
            return false;
        }

        private void UpdateFlight(double now)
        {
            double u = (now - _fStart) / _fDur;
            if (u < 0) u = 0;
            if (u > 1) u = 1;
            double e = EaseInOutCubic(u);
            if (_fRide)
            {
                // Drive mode: move the REAL pointer along the curved, eased
                // path in device pixels. A small perpendicular drift keeps
                // the motion from looking mechanical.
                double wob = Math.Sin(u * Math.PI * 2.0) * _rWobble * Math.Sin(Math.PI * u);
                double px = Bezier(_rSX, _rCX, _rEX, e) + _rPerpX * wob;
                double py = Bezier(_rSY, _rCY, _rEY, e) + _rPerpY * wob;
                int ix = (int)Math.Round(px), iy = (int)Math.Round(py);
                if (u >= 1.0)
                {
                    ix = (int)Math.Round(_rEX);
                    iy = (int)Math.Round(_rEY);
                }
                Win32.MoveMouse(ix, iy);
                // The drop stays glued beside the pointer at the rest offset,
                // accompanying the hand instead of acting as the pointer.
                Point ptrDip = DeviceToDip(ix, iy);
                _tipX = ClampTipX(ptrDip.X - Left + CursorOffsetX);
                _tipY = ClampTipY(ptrDip.Y - Top + CursorOffsetY);
            }
            else
            {
                _tipX = Bezier(_fSX, _fCX, _fEX, e);
                _tipY = Bezier(_fSY, _fCY, _fEY, e);
            }
            double tx = 2.0 * (1.0 - e) * (_fCX - _fSX) + 2.0 * e * (_fEX - _fCX);
            double ty = 2.0 * (1.0 - e) * (_fCY - _fSY) + 2.0 * e * (_fEY - _fCY);
            double angle = Math.Atan2(ty, tx) * 180.0 / Math.PI + 135.0;
            while (angle > 180.0) angle -= 360.0;
            while (angle < -180.0) angle += 360.0;
            double w = Math.Sin(Math.PI * u);
            _tilt = Math.Max(-40.0, Math.Min(40.0, angle * w));
            _scale = 1.0 + 0.12 * w;
            UpdateTrail(now);
            if (u >= 1.0)
            {
                _flying = false;
                _tilt = 0;
                _scale = 1.0;
                if (!_fRide)
                {
                    _tipX = _fEX;
                    _tipY = _fEY;
                }
                HideTrail();
                if (_fRipple)
                {
                    if (_fRide && _fScreenX != int.MinValue && _fScreenY != int.MinValue)
                    {
                        Point rip = DeviceToDip(_fScreenX, _fScreenY);
                        TriggerRipple(rip.X - Left, rip.Y - Top);
                    }
                    else
                    {
                        TriggerRipple(_fEX, _fEY);
                    }
                }
                _fRide = false;
                CompleteFlight(true);
            }
        }

        private Point DipGlobalToDevice(double dipX, double dipY)
        {
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                return src.CompositionTarget.TransformToDevice.Transform(new Point(dipX, dipY));
            }
            return new Point(dipX, dipY);
        }

        private void UpdateTrail(double now)
        {
            const int n = 12;
            const double step = 0.022;
            for (int i = 0; i < n; i++)
            {
                Ellipse dot = _trailPool[i];
                double t = now - (i + 1) * step;
                if (!_flying || t <= _fStart)
                {
                    dot.Opacity = 0;
                    continue;
                }
                double u = (t - _fStart) / _fDur;
                if (u < 0) u = 0;
                if (u > 1) u = 1;
                double e = EaseInOutCubic(u);
                double px = Bezier(_fSX, _fCX, _fEX, e);
                double py = Bezier(_fSY, _fCY, _fEY, e);
                double k = (double)i / (double)(n - 1);
                double size = (7.0 - 6.0 * k) * K;
                dot.Width = size;
                dot.Height = size;
                Canvas.SetLeft(dot, px - size / 2);
                Canvas.SetTop(dot, py - size / 2);
                dot.Opacity = 0.45 * (1.0 - k);
            }
        }

        private void HideTrail()
        {
            for (int i = 0; i < _trailPool.Length; i++) _trailPool[i].Opacity = 0;
        }

        private void UpdateEffects(double now)
        {
            // listening / working rings
            if (_state == CompanionState.Listening)
            {
                double lv = _micLevel;
                _ring1.Opacity = 0.55;
                _ring2.Opacity = 0.22;
                double s1 = 1.0 + lv * 0.9;
                double s2 = 1.3 + lv * 1.3;
                _ring1Scale.ScaleX = s1; _ring1Scale.ScaleY = s1;
                _ring2Scale.ScaleX = s2; _ring2Scale.ScaleY = s2;
            }
            else if (_state == CompanionState.Working && !_flying)
            {
                // Soft sonar pings while acting (typing, clicking, pressing
                // keys) so the drop visibly stays alive during commands that
                // do not move the pointer.
                double t1 = (now % 1.15) / 1.15;
                double s1 = 1.0 + 0.85 * t1;
                _ring1Scale.ScaleX = s1; _ring1Scale.ScaleY = s1;
                _ring1.Opacity = 0.5 * (1.0 - t1);
                double t2 = ((now + 0.575) % 1.15) / 1.15;
                double s2 = 1.0 + 0.85 * t2;
                _ring2Scale.ScaleX = s2; _ring2Scale.ScaleY = s2;
                _ring2.Opacity = 0.28 * (1.0 - t2);
            }
            else
            {
                if (_ring1.Opacity != 0) _ring1.Opacity = 0;
                if (_ring2.Opacity != 0) _ring2.Opacity = 0;
            }

            // listening / working dot pulse
            if (_state == CompanionState.Listening)
            {
                double ph = now * (2.0 * Math.PI / 1.2);
                _pillDot.Opacity = 0.55 + 0.45 * Math.Cos(ph);
            }
            else if (_state == CompanionState.Working)
            {
                double ph = now * (2.0 * Math.PI / 0.55);
                _pillDot.Opacity = 0.45 + 0.55 * (0.5 + 0.5 * Math.Cos(ph));
            }
            else
            {
                if (_pillDot.Opacity != 1.0) _pillDot.Opacity = 1.0;
            }

            // working glow pulse
            if (_state == CompanionState.Working && !_flying)
            {
                _glow.Opacity = 0.78 + 0.22 * (0.5 + 0.5 * Math.Cos(now * (2.0 * Math.PI / 0.9)));
            }
            else if (_glow.Opacity != 1.0)
            {
                _glow.Opacity = 1.0;
            }

            // thinking shimmer
            if (_state == CompanionState.Thinking)
            {
                double phase = (now % 1.1) / 1.1;
                _shimmerMove.X = (-24.0 + 48.0 * phase) * K;
            }

            // done burst
            double bt = now - _burstStart;
            if (bt >= 0 && bt < 0.6)
            {
                double k = bt / 0.6;
                double s = 0.6 + 1.6 * k;
                _burstScale.ScaleX = s; _burstScale.ScaleY = s;
                _burstRing.Opacity = 0.5 * (1.0 - k);
            }
            else
            {
                if (_burstRing.Opacity != 0) _burstRing.Opacity = 0;
            }

            // click ripple
            if (_rippleActive)
            {
                double rt = now - _rippleStart;
                if (rt >= 0.6 || rt < 0)
                {
                    _rippleActive = false;
                    _ripple.Opacity = 0;
                }
                else
                {
                    double k = rt / 0.6;
                    Canvas.SetLeft(_ripple, _rippleX - 13);
                    Canvas.SetTop(_ripple, _rippleY - 13);
                    double s = 0.4 + 1.2 * k;
                    _rippleScale.ScaleX = s; _rippleScale.ScaleY = s;
                    _ripple.Opacity = Math.Max(0, 0.7 * (1.0 - k));
                }
            }
        }

        private void TriggerRipple(double localX, double localY)
        {
            _rippleX = localX;
            _rippleY = localY;
            _rippleStart = _clock.Elapsed.TotalSeconds;
            _rippleActive = true;
        }

        private Task FlyToInternal(double globalDipX, double globalDipY, string label, bool showClickRipple, bool moveCursor, int screenX, int screenY)
        {
            double localX = globalDipX - Left;
            double localY = globalDipY - Top;
            if (!string.IsNullOrEmpty(label))
            {
                _pillText.Text = Shorten(label, 36);
                _pill.Visibility = Visibility.Visible;
                RepositionPill();
            }
            return PlanFlight(ClampTipX(localX), ClampTipY(localY), showClickRipple, moveCursor, screenX, screenY, false);
        }

        private Task<bool> PlanFlight(double targetX, double targetY, bool ripple, bool moveCursor, int screenX, int screenY, bool isHome)
        {
            // Cancel any flight still in progress so its awaiter never hangs.
            if (_flying)
            {
                _flying = false;
                CompleteFlight(false);
            }
            double sx = _tipX, sy = _tipY;
            double dx = targetX - sx, dy = targetY - sy;
            double d = Math.Max(0.001, Math.Sqrt(dx * dx + dy * dy));
            double nx = -dy / d, ny = dx / d;
            if (ny > 0 || (ny == 0 && nx > 0)) { nx = -nx; ny = -ny; }
            double lift = Math.Min(d * 0.22, 110.0);
            double mx = (sx + targetX) / 2.0, my = (sy + targetY) / 2.0;
            _fSX = sx; _fSY = sy;
            _fCX = mx + nx * lift; _fCY = my + ny * lift;
            _fEX = targetX; _fEY = targetY;
            _fDur = Math.Min(Math.Max(d / 900.0, 0.55), 1.2);
            _fStart = _clock.Elapsed.TotalSeconds;
            _flying = true;
            _fRipple = ripple;
            _fRide = false;
            _fIsHome = isHome;
            _fScreenX = screenX;
            _fScreenY = screenY;
            _velX = 0; _velY = 0;
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            _flightDone = tcs;
            return tcs.Task;
        }

        private void CompleteFlight(bool landed)
        {
            TaskCompletionSource<bool> done = _flightDone;
            _flightDone = null;
            if (done != null)
            {
                try { done.TrySetResult(landed); } catch { }
            }
        }

        private void ComputeHome()
        {
            if (_homeComputed) return;
            _homeComputed = true;
            double wx, wy;
            try
            {
                Rect work = SystemParameters.WorkArea; // primary work area (DIP, virtual-screen coords)
                // Rest at the lower-left, clear of the popover (which opens at
                // the tray, lower-right) so both stay visible and the drop can
                // always be double-tapped to toggle the popover.
                wx = work.Left - Left + 96;
                wy = work.Bottom - Top - 150;
            }
            catch
            {
                wx = Width * 0.86;
                wy = Height * 0.72;
            }
            _homeX = ClampTipX(wx);
            _homeY = ClampTipY(wy);
        }

        /// <summary>Glide the drop back to its stable resting place (no cursor motion).</summary>
        private void GoHome()
        {
            if (!_initialized) return;
            ComputeHome();
            if (_flying && _fIsHome) return;
            if (!_flying && Math.Abs(_tipX - _homeX) < 1.0 && Math.Abs(_tipY - _homeY) < 1.0) return;
            PlanFlight(_homeX, _homeY, false, false, int.MinValue, int.MinValue, true);
        }

        private static double Bezier(double a, double b, double c, double t)
        {
            double u = 1.0 - t;
            return u * u * a + 2.0 * u * t * b + t * t * c;
        }

        private static double EaseInOutCubic(double u)
        {
            return u < 0.5 ? 4.0 * u * u * u : 1.0 - Math.Pow(-2.0 * u + 2.0, 3.0) / 2.0;
        }

        private Button MakeConfirmButton(string text, Color fg, Color bg, bool approve)
        {
            // A real Button (not a Border with a mouse handler) so it exposes
            // InvokePattern through UI Automation and gets normal button input.
            ControlTemplate template = new ControlTemplate(typeof(Button));
            FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            template.VisualTree = border;
            Trigger hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            template.Triggers.Add(hover);

            Button b = new Button
            {
                Content = text,
                Foreground = new SolidColorBrush(fg),
                Background = new SolidColorBrush(bg),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI"),
                Height = 22,
                Padding = new Thickness(9, 0, 9, 0),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                IsHitTestVisible = true,
                Focusable = false,
                Template = template
            };
            b.Click += delegate(object sender, RoutedEventArgs e)
            {
                e.Handled = true;
                _confirmVisible = false;
                _confirmPill.Visibility = Visibility.Collapsed;
                _pill.Visibility = _pillWouldShow ? Visibility.Visible : Visibility.Collapsed;
                if (_pillWouldShow) RepositionPill();
                Action<bool> h = ConfirmAnswered;
                if (h != null) h(approve);
            };
            return b;
        }

        /// <summary>
        /// Show the confirmation pill near the drop (the Mac app replaces the
        /// label pill with ConfirmPill while a confirmation is pending).
        /// A click on Now approves, Cancel (or the countdown running out)
        /// denies. Works even when the popover is hidden or behind an app.
        /// </summary>
        public void ShowConfirm(string summary, double seconds)
        {
            if (_disposed) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(delegate { ShowConfirm(summary, seconds); }));
                return;
            }
            _confirmTotal = seconds > 1 ? seconds : 60.0;
            _confirmStart = _clock.Elapsed.TotalSeconds;
            _confirmSummary.Text = Shorten(summary ?? "", 90);
            _confirmSummary.ToolTip = summary;
            int secs = (int)Math.Ceiling(_confirmTotal);
            _confirmBadge.Text = secs.ToString();
            _confirmCountdown.Text = "in " + secs + " s";
            _confirmPill.Visibility = Visibility.Visible;
            _confirmVisible = true;
            _confirmPill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _confirmW = _confirmPill.DesiredSize.Width;
            _confirmH = _confirmPill.DesiredSize.Height > 0 ? _confirmPill.DesiredSize.Height : 34;
            _pill.Visibility = Visibility.Collapsed;
            PositionConfirmPill();
            if (_hwnd != IntPtr.Zero) Win32.ReassertTopmost(_hwnd);
        }

        public void HideConfirm()
        {
            if (_disposed) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(HideConfirm));
                return;
            }
            if (!_confirmVisible) return;
            _confirmVisible = false;
            _confirmPill.Visibility = Visibility.Collapsed;
            _pill.Visibility = _pillWouldShow ? Visibility.Visible : Visibility.Collapsed;
            if (_pillWouldShow) RepositionPill();
        }

        private void PositionConfirmPill()
        {
            if (!_confirmVisible) return;
            double w = _confirmW > 0 ? _confirmW : _confirmPill.DesiredSize.Width;
            if (w <= 0 || double.IsInfinity(w) || double.IsNaN(w)) w = 280;
            double left = BodyCenter - w / 2.0;
            // Prefer just above the drop; near the top edge sit below it.
            double top = -12.0 - _confirmH;
            if (_tipY + top < 6.0) top = 42.0;
            double absLeft = _tipX + left;
            double maxLeft = Math.Max(6.0, Width - w - 6.0);
            if (absLeft < 6.0) absLeft = 6.0;
            if (absLeft > maxLeft) absLeft = maxLeft;
            left = absLeft - _tipX;
            Canvas.SetLeft(_confirmPill, left);
            Canvas.SetTop(_confirmPill, top);
        }

        private void RepositionPill()
        {
            _pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = _pill.DesiredSize.Width;
            if (w <= 0 || double.IsInfinity(w) || double.IsNaN(w)) return;
            Canvas.SetLeft(_pill, BodyCenter - w / 2.0);
        }

        // ------------------------------------------------------------------
        // Coordinates / helpers
        // ------------------------------------------------------------------

        private Point DeviceToDip(double screenX, double screenY)
        {
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                return src.CompositionTarget.TransformFromDevice.Transform(new Point(screenX, screenY));
            }
            return new Point(screenX, screenY);
        }

        private bool TryGetPointerLocal(out double x, out double y)
        {
            Win32.POINT p;
            if (!Win32.GetCursorPos(out p))
            {
                x = 0; y = 0;
                return false;
            }
            Point dip = DeviceToDip(p.X, p.Y);
            x = dip.X - Left;
            y = dip.Y - Top;
            return true;
        }

        private static LinearGradientBrush MakeBodyGradient(Color top, Color mid, Color bot)
        {
            LinearGradientBrush b = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            b.GradientStops.Add(new GradientStop(top, 0.0));
            b.GradientStops.Add(new GradientStop(mid, 0.55));
            b.GradientStops.Add(new GradientStop(bot, 1.0));
            return b;
        }

        private static Color WithAlpha(Color c, byte a)
        {
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private static RadialGradientBrush MakeGlowBrush(Color c, byte centerAlpha)
        {
            RadialGradientBrush b = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(centerAlpha, c.R, c.G, c.B), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(centerAlpha / 2), c.R, c.G, c.B), 0.55));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0));
            return b;
        }

        private static LinearGradientBrush MakeShimmerBrush()
        {
            LinearGradientBrush b = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0)
            };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(200, 255, 255, 255), 0.42));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(115, Sky.R, Sky.G, Sky.B), 0.58));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1.0));
            return b;
        }

        private static void FadeOut(UIElement el)
        {
            el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.0, TimeSpan.FromMilliseconds(320)));
        }

        public void ShakeNow()
        {
            _errorStart = _clock.Elapsed.TotalSeconds;
        }

        private static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "\u2026";
        }
    }
}
