using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreefallWin
{
    public class SettingsDialog : Window
    {
        private readonly BrainManager _brain;
        private readonly FreefallSettings _settings;

        private readonly TextBox _providerBox;
        private readonly TextBox _baseUrlBox;
        private readonly TextBox _deciderBox;
        private readonly TextBox _maxEdgeBox;
        private readonly TextBox _fpsBox;
        private readonly TextBox _jpegBox;
        private readonly ComboBox _riskBox;
        private readonly CheckBox _confirmBox;
        private readonly CheckBox _speakBox;
        private readonly TextBox _silenceBox;
        private readonly TextBox _sttTimeoutBox;
        private readonly ComboBox _dropSizeBox;
        private readonly CheckBox _breathBox;
        private readonly ComboBox _themeBox;
        private readonly ComboBox _intelligenceBox;
        private readonly WrapPanel _accentRow;
        private string _accentTag;
        private readonly PasswordBox _geminiKey;
        private readonly PasswordBox _openAiKey;
        private readonly PasswordBox _openRouterKey;
        private readonly PasswordBox _anthropicKey;
        private readonly TextBlock _statusText;
        private readonly TextBlock _activeNameText;
        private readonly TextBlock _activeDetailText;
        private readonly TextBlock _activePendingText;
        private readonly List<PlugCard> _plugCards = new List<PlugCard>();

        /// <summary>Visual state of one AI plug card so the active one is obvious.</summary>
        private class PlugCard
        {
            public string Prefix;
            public Border Box;
            public Border Badge;
            public Button UseButton;
        }

        public SettingsDialog(BrainManager brain, FreefallSettings settings)
        {
            _brain = brain;
            _settings = settings;

            Title = "Skydrop Settings";
            UiTheme.UseDarkTitleBar(this);
            Width = 480;
            Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = Brush("#181A1F");
            Foreground = Brush("#F3F4F6");

            var root = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel { Margin = new Thickness(20) };
            root.Content = stack;
            Content = root;

            stack.Children.Add(new TextBlock
            {
                Text = "Settings",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("#F3F4F6"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            stack.Children.Add(new TextBlock
            {
                Text = "Config file: " + brain.ConfigPath,
                FontSize = 11,
                Foreground = Brush("#8B92A0"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            // ---------------- Active provider banner: obvious at a glance ----------------
            stack.Children.Add(SectionLabel("CURRENTLY USING"));
            var activeBanner = new Border
            {
                Background = Brush("#1E2128"),
                BorderBrush = Brush("#F06A42"),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 2, 0, 12)
            };
            var activeStack = new StackPanel();
            _activeNameText = new TextBlock
            {
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("#F3F4F6"),
                TextWrapping = TextWrapping.Wrap
            };
            _activeDetailText = new TextBlock
            {
                FontSize = 11,
                Foreground = Brush("#9CA3AF"),
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            _activePendingText = new TextBlock
            {
                FontSize = 10.5,
                Foreground = Brush("#FBBF24"),
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            activeStack.Children.Add(_activeNameText);
            activeStack.Children.Add(_activeDetailText);
            activeStack.Children.Add(_activePendingText);
            activeBanner.Child = activeStack;
            stack.Children.Add(activeBanner);

            // ---------------- Appearance: theme + accent ----------------
            stack.Children.Add(SectionLabel("APPEARANCE"));
            var arow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            arow.ColumnDefinitions.Add(new ColumnDefinition());
            arow.ColumnDefinitions.Add(new ColumnDefinition());

            var a1 = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            a1.Children.Add(FieldLabel("Theme"));
            _themeBox = new ComboBox
            {
                Background = Brush("#121418"),
                Foreground = Brush("#111111"),
                Padding = new Thickness(6, 4, 6, 4)
            };
            _themeBox.Items.Add("Dark");
            _themeBox.Items.Add("White");
            _themeBox.SelectedIndex = settings.Theme == "light" ? 1 : 0;
            UiTheme.ApplyDarkComboStyle(_themeBox);
            a1.Children.Add(_themeBox);
            Grid.SetColumn(a1, 0);
            arow.Children.Add(a1);

            var a2 = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            a2.Children.Add(FieldLabel("Accent color"));
            _accentRow = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
            string selectedAccent = settings.Accent;
            for (int i = 0; i < UiTheme.AccentKeys.Length; i++)
            {
                string key = UiTheme.AccentKeys[i];
                var swatch = new Button
                {
                    Width = 26,
                    Height = 22,
                    Margin = new Thickness(0, 0, 6, 4),
                    Padding = new Thickness(0),
                    BorderThickness = new Thickness(key == selectedAccent ? 2 : 1),
                    BorderBrush = Brush(key == selectedAccent ? "#F3F4F6" : "#323845"),
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(UiTheme.AccentSwatches[i])),
                    ToolTip = UiTheme.AccentLabels[i],
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Tag = key
                };
                UiTheme.ApplyButtonStyle(swatch, 6);
                swatch.Click += delegate(object s, RoutedEventArgs e)
                {
                    foreach (UIElement child in _accentRow.Children)
                    {
                        var b = child as Button;
                        if (b == null) continue;
                        bool on = ReferenceEquals(b, s);
                        b.BorderThickness = new Thickness(on ? 2 : 1);
                        b.BorderBrush = Brush(on ? "#F3F4F6" : "#323845");
                    }
                    _accentTag = (string)((Button)s).Tag;
                };
                if (key == selectedAccent) _accentTag = key;
                _accentRow.Children.Add(swatch);
            }
            a2.Children.Add(_accentRow);
            Grid.SetColumn(a2, 1);
            arow.Children.Add(a2);
            stack.Children.Add(arow);

            stack.Children.Add(new TextBlock
            {
                Text = "Theme and accent apply the moment you save — Skydrop restarts itself.",
                FontSize = 10.5,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            // ---------------- Intelligence: planner reasoning effort ----------------
            stack.Children.Add(SectionLabel("INTELLIGENCE"));
            stack.Children.Add(FieldLabel("How hard Skydrop thinks before acting"));
            _intelligenceBox = new ComboBox
            {
                Background = Brush("#121418"),
                Foreground = Brush("#111111"),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 4)
            };
            _intelligenceBox.Items.Add("Fast — quickest, minimal thinking (simple clicks and typing)");
            _intelligenceBox.Items.Add("Balanced — light reasoning (faster, good for familiar apps)");
            _intelligenceBox.Items.Add("Smart — deep reasoning and more turns (recommended)");
            _intelligenceBox.Items.Add("Maximum — deepest reasoning, most turns (hardest tasks)");
            _intelligenceBox.SelectedIndex = settings.Intelligence == "fast" ? 0
                : (settings.Intelligence == "balanced" ? 1 : (settings.Intelligence == "max" ? 3 : 2));
            _intelligenceBox.ToolTip = "Sets the planner's reasoning effort (Gemini thinking level, OpenAI-compatible reasoning effort) and how many turns/tokens it gets to finish a task.";
            UiTheme.ApplyDarkComboStyle(_intelligenceBox);
            stack.Children.Add(_intelligenceBox);
            stack.Children.Add(new TextBlock
            {
                Text = "Smart sends a higher thinking budget and more turns so Skydrop plans multi-step tasks, checks its work, and recovers from mistakes instead of giving up or repeating a click.",
                FontSize = 10.5,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            // ---------------- AI PLUGS: no-key subscription/local plugs ----------------
            stack.Children.Add(SectionLabel("AI PLUGS — NO API KEY NEEDED"));
            AddPlugRows(stack);

            stack.Children.Add(SectionLabel("QUICK PRESETS — CLOUD API MODELS"));
            var presets = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            presets.Children.Add(PresetBtn("Gemini Flash (smart)", "gemini:gemini-3-flash-preview", "local", null, "smart"));
            presets.Children.Add(PresetBtn("Gemini Lite (fast)", "gemini:gemini-3.1-flash-lite", "local", null, "fast"));
            presets.Children.Add(PresetBtn("OpenAI Luna", "openai:gpt-6-luna", "openai:gpt-6-luna"));
            presets.Children.Add(PresetBtn("OpenRouter Haiku", "openrouter:anthropic/claude-haiku-5.5", "local"));
            presets.Children.Add(PresetBtn("Claude API", "anthropic:claude-sonnet-4-5", "local", ""));
            presets.Children.Add(PresetBtn("Offline Demo", "fake:demo", "local"));
            stack.Children.Add(presets);

            stack.Children.Add(SectionLabel("MODEL"));
            stack.Children.Add(FieldLabel("Planner provider"));
            _providerBox = DarkInput(settings.Provider);
            _providerBox.TextChanged += delegate { RefreshActiveState(); };
            stack.Children.Add(_providerBox);
            stack.Children.Add(FieldLabel("Provider base URL (local / any endpoint)"));
            _baseUrlBox = DarkInput(settings.BaseUrl ?? "");
            _baseUrlBox.ToolTip = "Server URL for ollama/lmstudio/custom providers, e.g. http://127.0.0.1:11434/v1. Leave empty for cloud APIs and the ChatGPT / Claude Desktop / OpenCode plugs.";
            stack.Children.Add(_baseUrlBox);
            stack.Children.Add(new TextBlock
            {
                Text = "ChatGPT, Claude Desktop and OpenCode plugs need no API key and no URL — sign in once in the app itself. Local or any other AI: set its URL here.",
                FontSize = 10.5,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(FieldLabel("Safety decider"));
            _deciderBox = DarkInput(settings.Decider);
            stack.Children.Add(_deciderBox);

            stack.Children.Add(SectionLabel("CAPTURE & SAFETY"));
            var row = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition());

            var p1 = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            p1.Children.Add(FieldLabel("Max edge (px)"));
            _maxEdgeBox = DarkInput(settings.MaxEdge.ToString(CultureInfo.InvariantCulture));
            p1.Children.Add(_maxEdgeBox);
            Grid.SetColumn(p1, 0);
            row.Children.Add(p1);

            var p2 = new StackPanel { Margin = new Thickness(3, 0, 3, 0) };
            p2.Children.Add(FieldLabel("FPS"));
            _fpsBox = DarkInput(settings.Fps.ToString("0.0", CultureInfo.InvariantCulture));
            p2.Children.Add(_fpsBox);
            Grid.SetColumn(p2, 1);
            row.Children.Add(p2);

            var p3 = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            p3.Children.Add(FieldLabel("JPEG quality"));
            _jpegBox = DarkInput(settings.JpegQuality.ToString(CultureInfo.InvariantCulture));
            p3.Children.Add(_jpegBox);
            Grid.SetColumn(p3, 2);
            row.Children.Add(p3);
            stack.Children.Add(row);

            stack.Children.Add(FieldLabel("Risk check"));
            _riskBox = new ComboBox
            {
                Background = Brush("#121418"),
                Foreground = Brush("#111111"),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 8)
            };
            _riskBox.Items.Add("mutating");
            _riskBox.Items.Add("off");
            _riskBox.SelectedItem = settings.RiskCheck;
            UiTheme.ApplyDarkComboStyle(_riskBox);
            stack.Children.Add(_riskBox);

            _confirmBox = new CheckBox
            {
                Content = "Ask for confirmation before risky actions",
                IsChecked = settings.Confirmations,
                Foreground = Brush("#D1D5DB"),
                Margin = new Thickness(0, 2, 0, 6)
            };
            UiTheme.ApplyDarkCheckBox(_confirmBox);
            stack.Children.Add(_confirmBox);

            _speakBox = new CheckBox
            {
                Content = "Speak replies aloud (Windows voice, on by default)",
                IsChecked = settings.SpeakReplies,
                Foreground = Brush("#D1D5DB"),
                Margin = new Thickness(0, 0, 0, 12)
            };
            UiTheme.ApplyDarkCheckBox(_speakBox);
            stack.Children.Add(_speakBox);

            stack.Children.Add(SectionLabel("VOICE INPUT (CLOUD SPEECH-TO-TEXT)"));
            var vrow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            vrow.ColumnDefinitions.Add(new ColumnDefinition());
            vrow.ColumnDefinitions.Add(new ColumnDefinition());

            var v1 = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            v1.Children.Add(FieldLabel("Pause after speaking (ms)"));
            _silenceBox = DarkInput(settings.SilenceMs.ToString(CultureInfo.InvariantCulture));
            _silenceBox.ToolTip = "How long you pause after finishing a sentence before Skydrop sends it (400-4000 ms). Default 1200 ms waits through short mid-sentence breaths so the whole sentence is captured.";
            v1.Children.Add(_silenceBox);
            Grid.SetColumn(v1, 0);
            vrow.Children.Add(v1);

            var v2 = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            v2.Children.Add(FieldLabel("Transcribe timeout (ms)"));
            _sttTimeoutBox = DarkInput(settings.SttTimeoutMs.ToString(CultureInfo.InvariantCulture));
            _sttTimeoutBox.ToolTip = "Per-request cloud STT timeout (3000-30000). Lower is snappier, higher tolerates slow networks.";
            v2.Children.Add(_sttTimeoutBox);
            Grid.SetColumn(v2, 1);
            vrow.Children.Add(v2);
            stack.Children.Add(vrow);

            stack.Children.Add(new TextBlock
            {
                Text = "Voice records the whole sentence and sends after you pause — short breaths mid-sentence do not cut it off. Fast dedicated transcription models run in parallel; tokens are counted in History.",
                FontSize = 10.5,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 0, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            stack.Children.Add(SectionLabel("COMPANION DROP"));
            var crow = new Grid { Margin = new Thickness(0, 4, 0, 6) };
            crow.ColumnDefinitions.Add(new ColumnDefinition());
            crow.ColumnDefinitions.Add(new ColumnDefinition());

            var c1 = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            c1.Children.Add(FieldLabel("Drop size"));
            _dropSizeBox = new ComboBox
            {
                Background = Brush("#121418"),
                Foreground = Brush("#111111"),
                Padding = new Thickness(6, 4, 6, 4)
            };
            _dropSizeBox.Items.Add("Small (0.8x)");
            _dropSizeBox.Items.Add("Normal (1.0x)");
            _dropSizeBox.Items.Add("Large (1.25x)");
            _dropSizeBox.Items.Add("Extra large (1.5x)");
            _dropSizeBox.SelectedIndex = settings.DropScale <= 0.85 ? 0 : (settings.DropScale <= 1.1 ? 1 : (settings.DropScale <= 1.35 ? 2 : 3));
            UiTheme.ApplyDarkComboStyle(_dropSizeBox);
            c1.Children.Add(_dropSizeBox);
            Grid.SetColumn(c1, 0);
            crow.Children.Add(c1);

            var c2 = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            c2.Children.Add(FieldLabel("At rest"));
            _breathBox = new CheckBox
            {
                Content = "Breathing animation",
                IsChecked = settings.DropBreathing,
                Foreground = Brush("#D1D5DB"),
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 6, 0, 0)
            };
            UiTheme.ApplyDarkCheckBox(_breathBox);
            c2.Children.Add(_breathBox);
            Grid.SetColumn(c2, 1);
            crow.Children.Add(c2);
            stack.Children.Add(crow);

            stack.Children.Add(SectionLabel("API KEYS (WINDOWS CREDENTIAL MANAGER, NEVER CONFIG.TOML)"));
            _geminiKey = KeyRow(stack, "GEMINI_API_KEY");
            stack.Children.Add(new TextBlock
            {
                Text = "Voice uses this key when valid and falls back to offline Windows Speech Recognition when it is missing or rejected.",
                FontSize = 10,
                Foreground = Brush("#6B7280"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, -2, 0, 6)
            });
            _openAiKey = KeyRow(stack, "OPENAI_API_KEY");
            _openRouterKey = KeyRow(stack, "OPENROUTER_API_KEY");
            _anthropicKey = KeyRow(stack, "ANTHROPIC_API_KEY");

            _statusText = new TextBlock { FontSize = 11.5, Foreground = Brush("#34D399"), Margin = new Thickness(0, 8, 0, 6) };
            stack.Children.Add(_statusText);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button
            {
                Content = "Close",
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 8, 0),
                Background = Brush("#252A33"),
                Foreground = Brush("#F3F4F6"),
                BorderBrush = Brush("#323845"),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            UiTheme.ApplyButtonStyle(cancel, 8);
            cancel.Click += delegate { Close(); };
            var save = new Button
            {
                Content = "Save Settings",
                Padding = new Thickness(16, 7, 16, 7),
                Background = Brush("#F06A42"),
                Foreground = Brushes.White,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            UiTheme.ApplyButtonStyle(save, 8);
            save.Click += delegate { Save(); };
            actions.Children.Add(cancel);
            actions.Children.Add(save);
            stack.Children.Add(actions);

            RefreshActiveState();
        }

        /// <summary>Updates the "currently using" banner, plug card badges and preset state.</summary>
        private void RefreshActiveState()
        {
            string active = (_settings.Provider ?? "").Trim();
            string selected = _providerBox != null ? (_providerBox.Text ?? "").Trim() : active;
            if (_activeNameText != null)
            {
                _activeNameText.Text = ProviderDisplayName(active);
                string detail = "Provider: " + (active.Length == 0 ? "(not set)" : active);
                detail += "   ·   Intelligence: " + IntelligenceDisplayName(_settings.Intelligence);
                _activeDetailText.Text = detail;
                bool pending = selected.Length > 0 && !string.Equals(selected, active, StringComparison.OrdinalIgnoreCase);
                _activePendingText.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
                if (pending)
                {
                    _activePendingText.Text = "Selected: " + ProviderDisplayName(selected) + " (" + selected
                        + ") — press Save Settings to switch. The card marked IN USE is what tasks use right now.";
                }
            }
            foreach (PlugCard card in _plugCards)
            {
                bool inUse = PluginMatches(card.Prefix, active);
                bool isSelected = !inUse && PluginMatches(card.Prefix, selected);
                card.Box.BorderBrush = Brush(inUse ? "#F06A42" : (isSelected ? "#FBBF24" : "#2E3340"));
                card.Box.BorderThickness = new Thickness(inUse ? 2 : 1);
                card.Box.Background = Brush(inUse ? "#242933" : (isSelected ? "#23262D" : "#1E2128"));
                card.Badge.Visibility = inUse ? Visibility.Visible : Visibility.Collapsed;
                card.UseButton.Content = inUse ? "In use" : (isSelected ? "Selected" : "Use");
                card.UseButton.IsEnabled = !inUse;
                card.UseButton.Opacity = inUse ? 0.7 : 1.0;
            }
        }

        private static string ProviderVendor(string provider)
        {
            string p = (provider ?? "").Trim().ToLowerInvariant();
            int colon = p.IndexOf(':');
            return colon >= 0 ? p.Substring(0, colon) : p;
        }

        private static bool PluginMatches(string cardPrefix, string provider)
        {
            string p = ProviderVendor(provider);
            string c = (cardPrefix ?? "").Trim().ToLowerInvariant();
            if (c == "chatgpt") return p == "chatgpt" || p == "codex";
            if (c == "claudecode") return p == "claudecode" || p == "claude-code";
            if (c == "custom") return p == "custom" || p == "openai-compatible" || p == "openai_compatible";
            return p.Length > 0 && p == c;
        }

        private static string ProviderDisplayName(string provider)
        {
            string p = (provider ?? "").Trim();
            if (p.Length == 0) return "Not set";
            switch (ProviderVendor(p))
            {
                case "chatgpt":
                case "codex": return "ChatGPT plan (desktop app / Codex CLI)";
                case "claudecode":
                case "claude-code": return "Claude Desktop plan";
                case "opencode": return "OpenCode";
                case "ollama": return "Ollama (local, no key)";
                case "lmstudio": return "LM Studio (local, no key)";
                case "custom":
                case "openai-compatible":
                case "openai_compatible": return "Custom OpenAI-compatible URL";
                case "gemini":
                case "google": return "Gemini API";
                case "openai": return "OpenAI API";
                case "openrouter": return "OpenRouter";
                case "anthropic":
                case "claude": return "Anthropic / Claude API";
                case "fake": return "Offline Demo (dry run)";
                default: return p;
            }
        }

        private static string IntelligenceDisplayName(string level)
        {
            switch ((level ?? "").Trim().ToLowerInvariant())
            {
                case "fast": return "Fast";
                case "balanced": return "Balanced";
                case "max": return "Maximum";
                default: return "Smart";
            }
        }

        private PasswordBox KeyRow(StackPanel parent, string envName)
        {
            bool isSet = !string.IsNullOrEmpty(BrainManager.GetUserApiKey(envName));
            parent.Children.Add(FieldLabel(envName + (isSet ? "  (set)" : "  (not set)")));
            var pb = new PasswordBox
            {
                Background = Brush("#121418"),
                Foreground = Brush("#F3F4F6"),
                BorderBrush = Brush("#2A2E37"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 6)
            };
            parent.Children.Add(pb);
            return pb;
        }

        private Button PresetBtn(string label, string provider, string decider, string baseUrl = null, string intelligence = null)
        {
            var b = new Button
            {
                Content = label,
                FontSize = 11.5,
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Background = Brush("#252A33"),
                Foreground = Brush("#E5E7EB"),
                BorderBrush = Brush("#323845"),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            UiTheme.ApplyButtonStyle(b, 7);
            b.Click += delegate
            {
                _providerBox.Text = provider;
                _deciderBox.Text = decider;
                _baseUrlBox.Text = baseUrl ?? "";
                if (intelligence == "fast") _intelligenceBox.SelectedIndex = 0;
                else if (intelligence == "balanced") _intelligenceBox.SelectedIndex = 1;
                else if (intelligence == "smart") _intelligenceBox.SelectedIndex = 2;
                else if (intelligence == "max") _intelligenceBox.SelectedIndex = 3;
            };
            return b;
        }

        private void AddPlugRows(StackPanel stack)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "Click Use, then Save Settings. The subscription plugs use your signed-in app or CLI — no API key or URL needed.",
                FontSize = 10.5,
                Foreground = Brush("#6B7280"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 6)
            });

            TextBlock chatGptStatus = PlugRow(stack, "ChatGPT plan (desktop app / Codex CLI)", "chatgpt:", "local", null,
                "Uses your ChatGPT plan through the ChatGPT desktop app's Codex or the Codex CLI.");
            ProbePlug(chatGptStatus, "codex", "codex", "codex_bin");

            TextBlock claudeStatus = PlugRow(stack, "Claude Desktop plan", "claudecode:", "local", null,
                "Uses your Claude plan through the Claude Desktop app's runtime (falls back to a signed-in runtime with no terminal window).");
            ProbePlug(claudeStatus, "claude", "claude", "claude_bin");

            TextBlock openCodeStatus = PlugRow(stack, "OpenCode", "opencode:", "local", null,
                "Uses OpenCode's configured default (or its free no-key model).");
            ProbePlug(openCodeStatus, "opencode", "opencode", "opencode_bin");

            PlugRow(stack, "Ollama (local, no key)", "ollama:qwen3-vl:8b", "local", "http://127.0.0.1:11434/v1",
                "Stays on this PC. Start Ollama and pull the model (or edit the model below).");
            PlugRow(stack, "LM Studio (local, no key)", "lmstudio:qwen2.5-vl-7b", "local", "http://127.0.0.1:1234/v1",
                "Stays on this PC. Start the LM Studio local server on port 1234.");
            PlugRow(stack, "Any OpenAI-compatible URL (custom)", "custom:my-model", "local", "http://127.0.0.1:8000/v1",
                "Your own server — after clicking Use, edit the base URL and model below.");
        }

        private TextBlock PlugRow(StackPanel parent, string title, string provider, string decider, string baseUrl, string description)
        {
            var border = new Border
            {
                Background = Brush("#1E2128"),
                BorderBrush = Brush("#2E3340"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("#F3F4F6"),
                TextWrapping = TextWrapping.Wrap
            });
            var status = new TextBlock
            {
                Text = description,
                FontSize = 10.5,
                Foreground = Brush("#8B92A0"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            left.Children.Add(status);
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var badge = new Border
            {
                Background = Brush("#F06A42"),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "IN USE",
                    FontSize = 9,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                }
            };
            var use = new Button
            {
                Content = "Use",
                Padding = new Thickness(12, 5, 12, 5),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brush("#252A33"),
                Foreground = Brush("#F3F4F6"),
                BorderBrush = Brush("#3A4150"),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            UiTheme.ApplyButtonStyle(use, 7);
            use.Click += delegate
            {
                _providerBox.Text = provider;
                _deciderBox.Text = decider;
                _baseUrlBox.Text = baseUrl ?? "";
                RefreshActiveState();
                if (_statusText != null)
                {
                    _statusText.Foreground = Brush("#34D399");
                    _statusText.Text = "Selected " + title + " — press Save Settings to switch.";
                }
            };
            right.Children.Add(badge);
            right.Children.Add(use);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            border.Child = grid;
            parent.Children.Add(border);

            _plugCards.Add(new PlugCard
            {
                Prefix = ProviderVendor(provider),
                Box = border,
                Badge = badge,
                UseButton = use
            });
            return status;
        }

        /// <summary>Checks the CLI on a background thread and updates its card.</summary>
        private void ProbePlug(TextBlock status, string cli, string kind, string configKey)
        {
            status.Text = "Checking " + (kind == "claude" ? "Claude Desktop / " : "") + cli + " runtime...";
            Task.Run(delegate
            {
                string text;
                try
                {
                    string path = FindCli(cli, configKey);
                    if (String.IsNullOrEmpty(path))
                    {
                        if (kind == "codex")
                            text = "Not installed — install the ChatGPT desktop app (or Codex CLI), sign in, then choose this plug.";
                        else if (kind == "claude")
                            text = HasClaudeDesktopApp()
                                ? "Claude Desktop app found, but its Claude runtime is not installed yet — open its Code view once (or install the Claude CLI) and sign in."
                                : "Not installed — open and sign in to the Claude Desktop app (or install the Claude CLI), then choose this plug.";
                        else
                            text = "Not installed — install OpenCode from opencode.ai to use this plug.";
                    }
                    else
                    {
                        string label = Path.GetFileName(path);
                        bool desktopClaude = kind == "claude" && IsClaudeDesktopRuntime(path);
                        if (kind == "codex" && path.IndexOf(Path.Combine("OpenAI", "Codex", "bin"), StringComparison.OrdinalIgnoreCase) >= 0)
                            label = "ChatGPT desktop app";
                        if (desktopClaude)
                            label = "Claude Desktop app";
                        if (kind == "opencode")
                        {
                            text = "Found (" + label + ") — ready. Uses its configured default model; no API key needed.";
                        }
                        else
                        {
                            int code;
                            string output;
                            bool ran = RunCliStatus(path, kind == "claude"
                                ? new string[] { "auth", "status" }
                                : new string[] { "login", "status" }, out code, out output);
                            string compact = (output ?? "").ToLowerInvariant().Replace(" ", "").Replace("\t", "")
                                .Replace("\r", "").Replace("\n", "");
                            if (!ran)
                                text = desktopClaude
                                    ? "Claude Desktop app found — using its Claude runtime (no terminal window). If tasks ask you to sign in, open the app and sign in."
                                    : "Found (" + label + ") — could not read sign-in status; sign in to Claude Desktop (or run `claude auth login` once) if tasks fail.";
                            else if (kind == "claude")
                            {
                                string prefix = desktopClaude
                                    ? "Claude Desktop app found — using its Claude runtime"
                                    : (HasClaudeDesktopApp()
                                        ? "Claude Desktop app found — its own runtime is not installed yet, so tasks use the signed-in `" + label + "` runtime hidden (no terminal window)"
                                        : "Found (" + label + ")");
                                if (compact.IndexOf("\"loggedin\":true", StringComparison.Ordinal) >= 0)
                                    text = prefix + " — signed in with your Claude plan.";
                                else if (compact.IndexOf("\"loggedin\":false", StringComparison.Ordinal) >= 0)
                                    text = prefix + " — not signed in. Open Claude Desktop and sign in (or run `claude auth login` once).";
                                else
                                    text = prefix + " — sign-in status unknown. Open Claude Desktop and sign in if tasks ask you to sign in.";
                            }
                            else
                            {
                                string low = (output ?? "").ToLowerInvariant();
                                if (code == 0 && low.IndexOf("chatgpt", StringComparison.Ordinal) >= 0)
                                    text = "Found (" + label + ") — signed in with your ChatGPT plan.";
                                else if (code == 0 && low.IndexOf("api key", StringComparison.Ordinal) >= 0)
                                    text = "Found (" + label + ") — signed in with an API key; sign in with ChatGPT in the app or run `codex login`.";
                                else
                                    text = "Found (" + label + ") — not signed in. Run `codex login` and choose Sign in with ChatGPT.";
                            }
                        }
                    }
                }
                catch
                {
                    text = "Could not check the " + cli + " runtime.";
                }
                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { status.Text = text; } catch { }
                    }));
                }
                catch { }
            });
        }

        private static List<string> ClaudeDesktopDataRoots()
        {
            var roots = new List<string>();
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!String.IsNullOrEmpty(localApp))
            {
                string data = Path.Combine(localApp, "Claude-Data");
                if (Directory.Exists(data))
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(data, "claude_*"))
                            roots.Add(sub);
                    }
                    catch { }
                    roots.Add(data);
                }
                string legacy = Path.Combine(localApp, "Claude");
                if (Directory.Exists(legacy)) roots.Add(legacy);
            }
            if (!String.IsNullOrEmpty(appData))
            {
                string roaming = Path.Combine(appData, "Claude");
                if (Directory.Exists(roaming)) roots.Add(roaming);
            }
            return roots;
        }

        private static IEnumerable<string> FindClaudeRuntimeFiles(string dir, int depth)
        {
            if (depth > 3) yield break;
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { files = new string[0]; }
            foreach (string f in files)
            {
                string n = Path.GetFileName(f);
                if (n.Equals("claude.exe", StringComparison.OrdinalIgnoreCase) ||
                    n.Equals("claude", StringComparison.OrdinalIgnoreCase))
                    yield return f;
            }
            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { subs = new string[0]; }
            foreach (string sub in subs)
            {
                foreach (string hit in FindClaudeRuntimeFiles(sub, depth + 1))
                    yield return hit;
            }
        }

        private static string FindClaudeDesktopRuntime()
        {
            string best = null;
            DateTime newest = DateTime.MinValue;
            foreach (string root in ClaudeDesktopDataRoots())
            {
                var bases = new List<string>();
                bases.Add(root);
                try
                {
                    string parent = Path.GetDirectoryName(root);
                    if (!String.IsNullOrEmpty(parent) &&
                        Path.GetFileName(root).StartsWith("claude_", StringComparison.OrdinalIgnoreCase))
                        bases.Add(parent);
                }
                catch { }
                foreach (string b in bases)
                {
                    string[] children;
                    try { children = Directory.GetDirectories(b); }
                    catch { continue; }
                    foreach (string sub in children)
                    {
                        string name = Path.GetFileName(sub);
                        if (!name.StartsWith("claude-code", StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.IndexOf("session", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        foreach (string cand in FindClaudeRuntimeFiles(sub, 0))
                        {
                            try
                            {
                                DateTime when = File.GetLastWriteTimeUtc(cand);
                                if (best == null || when > newest)
                                {
                                    best = cand;
                                    newest = when;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            return best;
        }

        private static bool HasClaudeDesktopApp()
        {
            try { return ClaudeDesktopDataRoots().Count > 0; }
            catch { return false; }
        }

        private static bool IsClaudeDesktopRuntime(string path)
        {
            if (String.IsNullOrEmpty(path)) return false;
            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }
            foreach (string root in ClaudeDesktopDataRoots())
            {
                string r;
                try { r = Path.GetFullPath(root); }
                catch { r = root; }
                r = r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (full.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private string FindCli(string name, string configKey)
        {
            try
            {
                string explicitPath = ReadConfigValue(_brain.ConfigPath, configKey);
                if (!String.IsNullOrEmpty(explicitPath))
                {
                    if (Path.IsPathRooted(explicitPath) && File.Exists(explicitPath)) return explicitPath;
                    return null;
                }
            }
            catch { }
            string[] exts = new string[] { ".exe", ".cmd", ".bat", "" };
            if (name.Equals("claude", StringComparison.OrdinalIgnoreCase))
            {
                // Prefer the Claude Desktop app's own downloaded runtime.
                try
                {
                    string desktopRuntime = FindClaudeDesktopRuntime();
                    if (!String.IsNullOrEmpty(desktopRuntime)) return desktopRuntime;
                }
                catch { }
            }
            if (name.Equals("codex", StringComparison.OrdinalIgnoreCase))
            {
                // The ChatGPT desktop app bundles its own Codex CLI here.
                try
                {
                    string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    string binRoot = String.IsNullOrEmpty(localApp) ? "" : Path.Combine(localApp, "OpenAI", "Codex", "bin");
                    if (binRoot.Length > 0 && Directory.Exists(binRoot))
                    {
                        string best = null;
                        DateTime newest = DateTime.MinValue;
                        foreach (string sub in Directory.GetDirectories(binRoot))
                        {
                            string cand = Path.Combine(sub, "codex.exe");
                            if (!File.Exists(cand)) continue;
                            DateTime when = File.GetLastWriteTimeUtc(cand);
                            if (best == null || when > newest)
                            {
                                best = cand;
                                newest = when;
                            }
                        }
                        if (best != null) return best;
                    }
                }
                catch { }
            }
            try
            {
                string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string raw in pathVar.Split(';'))
                {
                    string dir = (raw ?? "").Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    // Only absolute PATH folders: never the current folder or a
                    // relative entry from a cloned repo.
                    if (!Path.IsPathRooted(dir) || dir.IndexOf('%') >= 0) continue;
                    foreach (string ext in exts)
                    {
                        string cand = Path.Combine(dir, name + ext);
                        if (File.Exists(cand)) return cand;
                    }
                }
            }
            catch { }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string[] dirs = new string[]
            {
                Path.Combine(home, ".local", "bin"),
                Path.Combine(home, ".claude", "local"),
                Path.Combine(home, "bin"),
                Path.Combine(home, ".opencode", "bin"),
                appData.Length > 0 ? Path.Combine(appData, "npm") : ""
            };
            foreach (string dir in dirs)
            {
                if (String.IsNullOrEmpty(dir)) continue;
                foreach (string ext in exts)
                {
                    string cand = Path.Combine(dir, name + ext);
                    if (File.Exists(cand)) return cand;
                }
            }
            return null;
        }

        private static string ReadConfigValue(string configPath, string key)
        {
            if (String.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return "";
            foreach (string raw in File.ReadAllLines(configPath))
            {
                string line = raw.Trim();
                if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                if (line.Substring(0, eq).Trim() != key) continue;
                return line.Substring(eq + 1).Trim().Trim('"');
            }
            return "";
        }

        private static bool RunCliStatus(string exe, string[] args, out int code, out string output)
        {
            code = -1;
            output = "";
            try
            {
                foreach (string arg in args)
                {
                    if (!BrainManager.IsSafeCliValue(arg, false)) return false;
                }
                var psi = new ProcessStartInfo
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                };
                string argLine = String.Join(" ", args);
                string ext = (Path.GetExtension(exe) ?? "").ToLowerInvariant();
                if (ext == ".cmd" || ext == ".bat")
                {
                    // cmd.exe expands %VAR% even inside quotes; never let a
                    // path with a percent sign reach it.
                    if (exe.IndexOf('%') >= 0 || exe.IndexOf('"') >= 0) return false;
                    psi.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
                    psi.Arguments = "/d /s /c \"\"" + exe + "\" " + argLine + "\"";
                }
                else
                {
                    psi.FileName = exe;
                    psi.Arguments = argLine;
                }
                psi.EnvironmentVariables.Clear();
                string[] keep = new string[]
                {
                    "PATH", "USERPROFILE", "HOME", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA",
                    "SystemRoot", "SystemDrive", "ComSpec", "PATHEXT", "TEMP", "TMP", "USERNAME", "USER"
                };
                foreach (string k in keep)
                {
                    string v = Environment.GetEnvironmentVariable(k);
                    if (!String.IsNullOrEmpty(v)) psi.EnvironmentVariables[k] = v;
                }
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    Task<string> errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(6000))
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    string o = outTask.Wait(800) ? (outTask.Result ?? "") : "";
                    string e = errTask.Wait(800) ? (errTask.Result ?? "") : "";
                    code = p.ExitCode;
                    output = o + "\n" + e;
                    return true;
                }
            }
            catch { return false; }
        }

        private void Save()
        {
            string provider = _providerBox.Text.Trim();
            string decider = _deciderBox.Text.Trim();
            string baseUrl = _baseUrlBox.Text.Trim().TrimEnd('/');
            if (!BrainManager.IsSafeCliValue(provider, false))
            {
                _statusText.Foreground = Brush("#F0526C");
                _statusText.Text = "Provider must be a plain value like chatgpt:, claudecode: or gemini:gemini-3-flash-preview (no quotes, spaces or shell characters).";
                return;
            }
            if (!BrainManager.IsSafeCliValue(decider, false))
            {
                _statusText.Foreground = Brush("#F0526C");
                _statusText.Text = "Decider must be a plain value like local or gemini:gemini-3-flash-preview.";
                return;
            }
            if (!BrainManager.IsSafeBaseUrl(baseUrl))
            {
                _statusText.Foreground = Brush("#F0526C");
                _statusText.Text = "Base URL must be empty or an http:// / https:// address without a username or password.";
                return;
            }
            try
            {
                _settings.Provider = provider;
                _settings.BaseUrl = baseUrl;
                _settings.Decider = decider;
                int me;
                if (int.TryParse(_maxEdgeBox.Text.Trim(), out me) && me >= 320 && me <= 7680) _settings.MaxEdge = me;
                double fp;
                if (double.TryParse(_fpsBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out fp) && fp >= 0.2 && fp <= 30) _settings.Fps = fp;
                int jq;
                if (int.TryParse(_jpegBox.Text.Trim(), out jq) && jq >= 10 && jq <= 100) _settings.JpegQuality = jq;
                _settings.RiskCheck = Convert.ToString(_riskBox.SelectedItem) == "off" ? "off" : "mutating";
                _settings.Confirmations = _confirmBox.IsChecked == true;
                _settings.SpeakReplies = _speakBox.IsChecked == true;

                int sil;
                if (int.TryParse(_silenceBox.Text.Trim(), out sil))
                    _settings.SilenceMs = Math.Max(FreefallSettings.MinSilenceMs, Math.Min(FreefallSettings.MaxSilenceMs, sil));
                int sttTo;
                if (int.TryParse(_sttTimeoutBox.Text.Trim(), out sttTo)) _settings.SttTimeoutMs = Math.Max(3000, Math.Min(30000, sttTo));
                switch (_dropSizeBox.SelectedIndex)
                {
                    case 0: _settings.DropScale = 0.8; break;
                    case 2: _settings.DropScale = 1.25; break;
                    case 3: _settings.DropScale = 1.5; break;
                    default: _settings.DropScale = 1.0; break;
                }
                _settings.DropBreathing = _breathBox.IsChecked == true;
                _settings.Intelligence = _intelligenceBox.SelectedIndex == 0 ? "fast"
                    : (_intelligenceBox.SelectedIndex == 1 ? "balanced"
                    : (_intelligenceBox.SelectedIndex == 3 ? "max" : "smart"));

                // Appearance: persist, apply immediately, relaunch so the
                // long-lived windows rebuild in the new palette.
                string newTheme = _themeBox.SelectedIndex == 1 ? "light" : "dark";
                // Keep the current accent when no swatch was touched (the tag
                // is only set when a swatch is selected).
                string newAccent = string.IsNullOrEmpty(_accentTag) ? _settings.Accent : _accentTag;
                bool lookChanged = newTheme != _settings.Theme || newAccent != _settings.Accent;
                _settings.Theme = newTheme;
                _settings.Accent = newAccent;

                _brain.SaveSettings(_settings);
                RefreshActiveState();

                if (!string.IsNullOrWhiteSpace(_geminiKey.Password)) BrainManager.SetUserApiKey("GEMINI_API_KEY", _geminiKey.Password);
                if (!string.IsNullOrWhiteSpace(_openAiKey.Password)) BrainManager.SetUserApiKey("OPENAI_API_KEY", _openAiKey.Password);
                if (!string.IsNullOrWhiteSpace(_openRouterKey.Password)) BrainManager.SetUserApiKey("OPENROUTER_API_KEY", _openRouterKey.Password);
                if (!string.IsNullOrWhiteSpace(_anthropicKey.Password)) BrainManager.SetUserApiKey("ANTHROPIC_API_KEY", _anthropicKey.Password);

                _geminiKey.Clear(); _openAiKey.Clear(); _openRouterKey.Clear(); _anthropicKey.Clear();
                if (lookChanged)
                {
                    _statusText.Foreground = Brush("#34D399");
                    _statusText.Text = "Saved — applying the new look…";
                    UiTheme.ApplyAccent(newAccent);
                    UiTheme.Light = newTheme == "light";
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate
                    {
                        try { UiTheme.RequestRestart(); } catch { }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
                else
                {
                    _statusText.Foreground = Brush("#34D399");
                    _statusText.Text = "Saved settings and API keys.";
                }
            }
            catch (Exception ex)
            {
                _statusText.Foreground = Brush("#F0526C");
                _statusText.Text = "Error: " + ex.Message;
            }
        }

        private static TextBlock SectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("#6B7280"),
                Margin = new Thickness(0, 6, 0, 2)
            };
        }

        private static TextBlock FieldLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = Brush("#9CA3AF"),
                Margin = new Thickness(0, 4, 0, 3)
            };
        }

        private static TextBox DarkInput(string value)
        {
            var tb = new TextBox
            {
                Text = value ?? "",
                Background = Brush("#121418"),
                Foreground = Brush("#F3F4F6"),
                CaretBrush = Brush("#F06A42"),
                BorderBrush = Brush("#2A2E37"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(0, 0, 0, 4)
            };
            UiTheme.ApplyInputStyle(tb);
            return tb;
        }

        private static SolidColorBrush Brush(string hex)
        {
            return UiTheme.Brush(hex);
        }
    }
}
