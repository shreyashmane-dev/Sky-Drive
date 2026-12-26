using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreefallWin
{
    public class AppNotesWindow : Window
    {
        private readonly Dictionary<string, List<string>> _notes;
        private readonly ComboBox _appCombo;
        private readonly TextBox _appNameBox;
        private readonly TextBox _linesBox;
        private readonly TextBlock _statusText;

        public AppNotesWindow()
        {
            _notes = AppNotesStore.Load();

            Title = "Per-App Notes";
            UiTheme.UseDarkTitleBar(this);
            Width = 460;
            Height = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = Brush("#181A1F");
            Foreground = Brush("#F3F4F6");

            var stack = new StackPanel { Margin = new Thickness(20) };
            Content = stack;

            stack.Children.Add(new TextBlock { Text = "Per-App Notes", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brush("#F3F4F6") });
            stack.Children.Add(new TextBlock
            {
                Text = "Short instructions sent to the model only while that app is active.\nShared with the brain at " + AppNotesStore.NotesPath,
                FontSize = 11,
                Foreground = Brush("#8B92A0"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 12)
            });

            stack.Children.Add(new TextBlock { Text = "Saved apps (max 10)", FontSize = 11.5, Foreground = Brush("#9CA3AF"), Margin = new Thickness(0, 0, 0, 4) });
            _appCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(6, 4, 6, 4) };
            UiTheme.ApplyDarkComboStyle(_appCombo);
            _appCombo.SelectionChanged += delegate
            {
                if (_appCombo.SelectedItem != null)
                {
                    string selected = _appCombo.SelectedItem.ToString();
                    _appNameBox.Text = selected;
                    List<string> lines;
                    _linesBox.Text = _notes.TryGetValue(selected, out lines) ? string.Join(Environment.NewLine, lines.ToArray()) : "";
                }
            };
            stack.Children.Add(_appCombo);

            stack.Children.Add(new TextBlock { Text = "App name (e.g. Notepad, Chrome, Outlook)", FontSize = 11.5, Foreground = Brush("#9CA3AF"), Margin = new Thickness(0, 2, 0, 4) });
            _appNameBox = new TextBox
            {
                Text = "Notepad",
                Background = Brush("#121418"),
                Foreground = Brush("#F3F4F6"),
                CaretBrush = Brush("#F06A42"),
                BorderBrush = Brush("#2A2E37"),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 10)
            };
            stack.Children.Add(_appNameBox);

            stack.Children.Add(new TextBlock { Text = "Notes (one per line, max 5 lines, 200 chars each)", FontSize = 11.5, Foreground = Brush("#9CA3AF"), Margin = new Thickness(0, 0, 0, 4) });
            _linesBox = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 112,
                Background = Brush("#121418"),
                Foreground = Brush("#F3F4F6"),
                CaretBrush = Brush("#F06A42"),
                BorderBrush = Brush("#2A2E37"),
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 12.5
            };
            stack.Children.Add(_linesBox);

            _statusText = new TextBlock { FontSize = 11.5, Foreground = Brush("#34D399"), Margin = new Thickness(0, 8, 0, 6) };
            stack.Children.Add(_statusText);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
            var del = new Button { Content = "Remove app", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Background = Brush("#252A33"), Foreground = Brush("#FCA5A5"), BorderBrush = Brush("#3F2830"), Cursor = Cursors.Hand };
            del.Click += delegate
            {
                string app = _appNameBox.Text.Trim();
                if (app.Length > 0 && _notes.Remove(app))
                {
                    AppNotesStore.Save(_notes);
                    RefreshCombo();
                    _linesBox.Clear();
                    _statusText.Text = "Removed notes for " + app;
                }
            };
            var close = new Button { Content = "Close", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Background = Brush("#252A33"), Foreground = Brush("#F3F4F6"), BorderBrush = Brush("#323845"), Cursor = Cursors.Hand };
            close.Click += delegate { Close(); };
            var save = new Button { Content = "Save Notes", Padding = new Thickness(14, 6, 14, 6), Background = Brush("#F06A42"), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            save.Click += delegate { SaveCurrent(); };
            row.Children.Add(del);
            row.Children.Add(close);
            row.Children.Add(save);
            stack.Children.Add(row);

            RefreshCombo();
        }

        private void RefreshCombo()
        {
            _appCombo.Items.Clear();
            foreach (string app in _notes.Keys) _appCombo.Items.Add(app);
        }

        private void SaveCurrent()
        {
            try
            {
                string app = _appNameBox.Text.Trim();
                if (app.Length == 0)
                {
                    _statusText.Foreground = Brush("#F0526C");
                    _statusText.Text = "Enter an app name first.";
                    return;
                }
                var lines = new List<string>();
                foreach (string raw in _linesBox.Text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string s = raw.Trim();
                    if (s.Length == 0) continue;
                    if (lines.Count >= AppNotesStore.MaxLines) break;
                    if (s.Length > AppNotesStore.MaxChars) s = s.Substring(0, AppNotesStore.MaxChars);
                    lines.Add(s);
                }
                if (lines.Count == 0) _notes.Remove(app);
                else _notes[app] = lines;

                AppNotesStore.Save(_notes);
                RefreshCombo();
                _statusText.Foreground = Brush("#34D399");
                _statusText.Text = "Saved " + lines.Count + " note(s) for " + app + ".";
            }
            catch (Exception ex)
            {
                _statusText.Foreground = Brush("#F0526C");
                _statusText.Text = "Error: " + ex.Message;
            }
        }

        private static SolidColorBrush Brush(string hex)
        {
            return UiTheme.Brush(hex);
        }
    }
}
