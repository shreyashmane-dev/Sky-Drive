using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FreefallWin
{
    public class OnboardingWindow : Window
    {
        private readonly BrainManager _brain;
        private readonly Action _onPreviewCursor;
        private readonly TextBlock _stepBadge;
        private readonly TextBlock _titleText;
        private readonly TextBlock _bodyText;
        private readonly StackPanel _extraPanel;
        private readonly Button _backBtn;
        private readonly Button _nextBtn;
        private int _step = 0;

        public OnboardingWindow(BrainManager brain, Action onPreviewCursor)
        {
            _brain = brain;
            _onPreviewCursor = onPreviewCursor;

            Title = "Welcome to Skydrop";
            UiTheme.UseDarkTitleBar(this);
            Width = 470;
            Height = 360;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = true;
            Icon = Win32.LoadWpfAppIcon();
            Background = Brush("#181A1F");
            Foreground = Brush("#F3F4F6");

            var grid = new Grid { Margin = new Thickness(24) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = grid;

            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            var logo = new Path
            {
                Data = Geometry.Parse("M 0,0 C 12,2 21,8 17,16 C 14,23 5,22 3,15 C 1,9 1,4 0,0 Z"),
                Fill = new LinearGradientBrush(UiTheme.AccentHiRgb, UiTheme.AccentDeepRgb, new Point(0, 0), new Point(1, 1)),
                Stroke = Brushes.White,
                StrokeThickness = 1.4,
                Width = 22, Height = 24,
                Margin = new Thickness(0, 0, 10, 0)
            };
            top.Children.Add(logo);
            _stepBadge = new TextBlock { FontSize = 11.5, Foreground = Brush("#FF8C66"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(_stepBadge);
            Grid.SetRow(top, 0);
            grid.Children.Add(top);

            var mid = new StackPanel();
            _titleText = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Brush("#F3F4F6"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
            _bodyText = new TextBlock { FontSize = 13, Foreground = Brush("#B4BAC8"), TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
            _extraPanel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            mid.Children.Add(_titleText);
            mid.Children.Add(_bodyText);
            mid.Children.Add(_extraPanel);
            Grid.SetRow(mid, 1);
            grid.Children.Add(mid);

            var bottom = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _backBtn = new Button { Content = "Back", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), Background = Brush("#252A33"), Foreground = Brush("#F3F4F6"), BorderBrush = Brush("#323845"), Cursor = Cursors.Hand };
            _backBtn.Click += delegate { if (_step > 0) { _step--; Render(); } };
            _nextBtn = new Button { Content = "Next", Padding = new Thickness(18, 7, 18, 7), Background = Brush("#F06A42"), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            _nextBtn.Click += delegate
            {
                if (_step < 2) { _step++; Render(); }
                else { HistoryStore.MarkOnboardingComplete(); Close(); }
            };
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            btns.Children.Add(_backBtn);
            btns.Children.Add(_nextBtn);
            Grid.SetColumn(btns, 1);
            bottom.Children.Add(btns);
            Grid.SetRow(bottom, 2);
            grid.Children.Add(bottom);

            Render();
        }

        private void Render()
        {
            _extraPanel.Children.Clear();
            _backBtn.IsEnabled = _step > 0;
            _stepBadge.Text = "SKYDROP FOR WINDOWS  \u00B7  STEP " + (_step + 1) + " OF 3";

            if (_step == 0)
            {
                _titleText.Text = "Talk or type. It flies & clicks.";
                _bodyText.Text = "Skydrop lives in your system tray with a floating companion cursor that shows where it's pointing, typing, or answering. Try the preview below—nothing is captured and nothing leaves your PC.";
                var preview = new Button
                {
                    Content = "See the companion cursor fly",
                    Padding = new Thickness(14, 8, 14, 8),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Brush("#352320"),
                    Foreground = Brush("#FF8C66"),
                    BorderBrush = Brush("#F06A42"),
                    Cursor = Cursors.Hand
                };
                preview.Click += delegate { if (_onPreviewCursor != null) _onPreviewCursor(); };
                _extraPanel.Children.Add(preview);
                _nextBtn.Content = "Next";
            }
            else if (_step == 1)
            {
                FreefallSettings s = _brain.LoadSettings();
                bool hasGemini = !string.IsNullOrEmpty(BrainManager.GetUserApiKey("GEMINI_API_KEY"));
                bool hasOpenAi = !string.IsNullOrEmpty(BrainManager.GetUserApiKey("OPENAI_API_KEY"));
                bool hasOr = !string.IsNullOrEmpty(BrainManager.GetUserApiKey("OPENROUTER_API_KEY"));

                _titleText.Text = "Model & Credential Manager";
                _bodyText.Text = "Configured planner: " + s.Provider + "\nAPI keys are encrypted in Windows Credential Manager (never stored in config.toml).";

                string keySummary = "Detected keys: " +
                    (hasGemini ? "GEMINI " : "") +
                    (hasOpenAi ? "OPENAI " : "") +
                    (hasOr ? "OPENROUTER " : "");
                if (keySummary == "Detected keys: ") keySummary = "No API keys detected yet (open Settings to add one or use Demo / Ollama).";
                _extraPanel.Children.Add(new TextBlock { Text = keySummary, FontSize = 12, Foreground = Brush(keySummary.Contains("No API") ? "#F5B03B" : "#34D399"), Margin = new Thickness(0, 0, 0, 8) });

                var openSet = new Button
                {
                    Content = "Open Settings",
                    Padding = new Thickness(12, 6, 12, 6),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Brush("#252A33"),
                    Foreground = Brush("#E5E7EB"),
                    BorderBrush = Brush("#323845"),
                    Cursor = Cursors.Hand
                };
                openSet.Click += delegate { new SettingsDialog(_brain, _brain.LoadSettings()) { Owner = this }.ShowDialog(); Render(); };
                _extraPanel.Children.Add(openSet);
                _nextBtn.Content = "Next";
            }
            else
            {
                _titleText.Text = "You are always in control";
                _bodyText.Text =
                    "\u2022  Ctrl+Space  — open or hide Freefall anytime\n" +
                    "\u2022  Esc twice  — emergency stop everything immediately\n" +
                    "\u2022  Dry-run (default)  — previews only, clicks nothing\n" +
                    "\u2022  Background  — acts on one app via UI Automation\n" +
                    "\u2022  Drive  — real mouse & keyboard (asks consent first)";
                _nextBtn.Content = "Start using Skydrop";
            }
        }

        private static SolidColorBrush Brush(string hex)
        {
            return UiTheme.Brush(hex);
        }
    }
}
