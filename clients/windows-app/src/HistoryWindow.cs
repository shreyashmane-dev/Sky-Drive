using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreefallWin
{
    public class HistoryWindow : Window
    {
        private readonly StackPanel _listPanel;
        private readonly TextBlock _emptyText;
        private readonly Action<HistoryEntry> _onReplay;

        public HistoryWindow(Action<HistoryEntry> onReplay)
        {
            _onReplay = onReplay;

            Title = "Skydrop History";
            UiTheme.UseDarkTitleBar(this);
            Width = 480;
            Height = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brush("#181A1F");
            Foreground = Brush("#F3F4F6");

            var dock = new DockPanel { Margin = new Thickness(18) };
            Content = dock;

            var top = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var headStack = new StackPanel();
            headStack.Children.Add(new TextBlock { Text = "History", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brush("#F3F4F6") });
            headStack.Children.Add(new TextBlock { Text = "Stored locally in " + HistoryStore.HistoryPath, FontSize = 10.5, Foreground = Brush("#6B7280") });
            top.Children.Add(headStack);

            var clearBtn = Btn("Clear all", "#252A33", "#FCA5A5", "#3F2830");
            clearBtn.Click += delegate
            {
                if (MessageBox.Show("Delete all saved history entries?", "Clear History", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    HistoryStore.Clear();
                    Reload();
                }
            };
            Grid.SetColumn(clearBtn, 1);
            top.Children.Add(clearBtn);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);

            _emptyText = new TextBlock
            {
                Text = "No tasks yet. Run a prompt from Skydrop and it will appear here.",
                Foreground = Brush("#6B7280"),
                FontSize = 12.5,
                Margin = new Thickness(4, 24, 4, 0),
                TextAlignment = TextAlignment.Center,
                Visibility = Visibility.Collapsed
            };

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var inner = new StackPanel();
            inner.Children.Add(_emptyText);
            _listPanel = new StackPanel();
            inner.Children.Add(_listPanel);
            scroll.Content = inner;
            dock.Children.Add(scroll);

            Reload();
        }

        private void Reload()
        {
            _listPanel.Children.Clear();
            List<HistoryEntry> items = HistoryStore.Load();
            _emptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (HistoryEntry entry in items)
            {
                _listPanel.Children.Add(BuildCard(entry));
            }
        }

        private Border BuildCard(HistoryEntry e)
        {
            var card = new Border
            {
                Background = Brush("#121418"),
                BorderBrush = Brush("#242832"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var stack = new StackPanel();

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            top.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(e.Task) ? "(untitled)" : e.Task,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("#F3F4F6"),
                TextWrapping = TextWrapping.Wrap
            });

            string pillColor = e.Outcome == "done" ? "#34D399" : (e.Outcome == "error" ? "#F87171" : "#F5B03B");
            var pill = new Border
            {
                Background = Brush("#1D2027"),
                BorderBrush = Brush("#323845"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            pill.Child = new TextBlock { Text = e.Outcome, FontSize = 10.5, Foreground = Brush(pillColor) };
            Grid.SetColumn(pill, 1);
            top.Children.Add(pill);
            stack.Children.Add(top);

            string meta = e.Timestamp + "  \u00B7  " + e.Mode + "  \u00B7  " + e.Provider + "  \u00B7  " + e.DurationSec.ToString("0.0") + " s";
            int tokens = e.TokensIn + e.TokensOut;
            if (tokens > 0) meta += "  \u00B7  " + FormatTokens(tokens) + " tokens";
            if (e.SttTokens > 0) meta += " (+" + FormatTokens(e.SttTokens) + " voice)";
            stack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 11,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 4, 0, 0)
            });

            if (!string.IsNullOrWhiteSpace(e.Answer))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = e.Answer,
                    FontSize = 12,
                    Foreground = Brush("#D1D5DB"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0)
                });
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var replay = Btn("Replay", "#352320", "#FF8C66", "#F06A42");
            replay.Click += delegate
            {
                if (_onReplay != null) _onReplay(e);
                Close();
            };
            actions.Children.Add(replay);

            if (!string.IsNullOrWhiteSpace(e.Answer))
            {
                var copy = Btn("Copy answer", "#1D2027", "#E5E7EB", "#323845");
                copy.Margin = new Thickness(6, 0, 0, 0);
                copy.Click += delegate { try { Clipboard.SetText(e.Answer); } catch { } };
                actions.Children.Add(copy);
            }

            var del = Btn("Delete", "#1D2027", "#9CA3AF", "#2A2E37");
            del.Margin = new Thickness(6, 0, 0, 0);
            del.Click += delegate { HistoryStore.DeleteById(e.Id); Reload(); };
            actions.Children.Add(del);

            stack.Children.Add(actions);
            card.Child = stack;
            return card;
        }

        private static string FormatTokens(int n)
        {
            return n >= 10000 ? (n / 1000.0).ToString("0.0") + "k" : n.ToString();
        }

        private static Button Btn(string text, string bg, string fg, string border)
        {
            return new Button
            {
                Content = text,
                FontSize = 11,
                Padding = new Thickness(9, 4, 9, 4),
                Background = Brush(bg),
                Foreground = Brush(fg),
                BorderBrush = Brush(border),
                Cursor = Cursors.Hand
            };
        }

        private static SolidColorBrush Brush(string hex)
        {
            return UiTheme.Brush(hex);
        }
    }
}
