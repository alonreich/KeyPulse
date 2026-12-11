using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Win32;

namespace KeyPulse
{
    public partial class MainWindow
    {
        /// <summary>U8: checkbox list of setting groups to reset; null when cancelled.</summary>
        private async System.Threading.Tasks.Task<bool[]?> AskResetGroupsAsync(Window owner, string[] groups, int preselected)
        {
            var dlg = CreateAppDialog("Reset settings", 520, 380, 420, 300, WindowStartupLocation.CenterOwner, false, true);
            var panel = CreateDialogPanel(12);
            panel.Children.Add(new TextBlock { Text = "Reset settings", Classes = { "SectionTitle" } });
            panel.Children.Add(new TextBlock
            {
                Text = "Tick what should go back to its default. Your shortcuts and saved desktop layouts are never deleted.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Classes = { "Muted" }
            });

            var boxes = new CheckBox[groups.Length];
            for (int i = 0; i < groups.Length; i++)
            {
                boxes[i] = new CheckBox
                {
                    Content = new TextBlock { Text = groups[i], TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    IsChecked = i == preselected
                };
                panel.Children.Add(boxes[i]);
            }

            bool[]? result = null;
            var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Spacing = 10 };
            var cancel = new Button { Content = "Cancel", Classes = { "Secondary" }, MinWidth = 90 };
            cancel.Click += (_, _) => dlg.Close();
            var reset = new Button { Content = "Reset selected", Classes = { "Danger" }, MinWidth = 120 };
            void UpdateEnabled() => reset.IsEnabled = boxes.Any(b => b.IsChecked == true);
            foreach (var b in boxes) b.IsCheckedChanged += (_, _) => UpdateEnabled();
            UpdateEnabled();
            reset.Click += (_, _) =>
            {
                result = boxes.Select(b => b.IsChecked == true).ToArray();
                dlg.Close();
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(reset);
            panel.Children.Add(buttons);
            dlg.Content = panel;

            await ShowDialogOrWindowAsync(dlg, owner);
            return result;
        }

        private static System.Threading.Tasks.Task<bool> ConfirmSettingsActionAsync(Window owner, string title, string message, string confirmButtonText, bool isDanger = true) =>
            ConfirmDialog.ShowAsync(owner, title, message, confirmButtonText, isDanger);

        public void Settings_Click(object? sender, RoutedEventArgs e)
        {
            Program.PlaySound("click");

            if (_activeSettingsWindow != null)
            {
                _activeSettingsWindow.Activate();
                _activeSettingsWindow.Focus();
                return;
            }
            // Settings opens ON TOP of the main window when that is showing (owned + modal, so closing it
            // returns focus there). The old code hid the main window first, which made Settings unowned and
            // left the app with no window at all once Settings closed. From the tray (main window hidden)
            // Settings opens on its own.

            double settingsW = _currentConfig.SettingsWindowWidth;
            double settingsH = _currentConfig.SettingsWindowHeight;
            if (double.IsNaN(settingsW) || settingsW < 580) settingsW = 720;
            if (double.IsNaN(settingsH) || settingsH < 500) settingsH = 700;

            if (double.IsNaN(_currentConfig.SettingsWindowX))
            {
                var screen = this.Screens.ScreenFromWindow(this) ?? this.Screens.Primary ?? this.Screens.All.FirstOrDefault();
                if (screen != null)
                {
                    var scale = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
                    var dipWidth = screen.WorkingArea.Width / scale;
                    var dipHeight = screen.WorkingArea.Height / scale;
                    settingsW = Math.Clamp(720 * dipWidth / 1920.0, 580, Math.Max(580, dipWidth));
                    settingsH = Math.Clamp(700 * dipHeight / 1080.0, 500, Math.Max(500, dipHeight));
                }
            }

            // Esc is handled below (first Esc clears the search, the next one closes).
            var w = CreateAppDialog("Settings", settingsW, settingsH, 580, 500, WindowStartupLocation.CenterOwner, handleEscape: false);
            _activeSettingsWindow = w;
            w.Closed += (_, _) => { _activeSettingsWindow = null; };

            if (Enum.TryParse<WindowState>(_currentConfig.SettingsWindowState, out var ws) && ws == WindowState.Maximized)
            {
                w.WindowState = WindowState.Maximized;
            }

            if (!double.IsNaN(_currentConfig.SettingsWindowX) && !double.IsNaN(_currentConfig.SettingsWindowY) &&
                IsPositionOnAConnectedScreen(_currentConfig.SettingsWindowX, _currentConfig.SettingsWindowY))
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Position = new Avalonia.PixelPoint((int)_currentConfig.SettingsWindowX, (int)_currentConfig.SettingsWindowY);
            }

            int activeTab = Math.Clamp(_currentConfig.LastActiveSettingsTab, 0, BackupService.SettingsTabCount - 1);
            bool suppressSyncEvents = false;

            var rootGrid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
                Margin = new Avalonia.Thickness(20, 16)
            };

            var headerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Avalonia.Thickness(0, 0, 0, 12)
            };
            var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock { Text = "Settings", Classes = { "SectionTitle" }, FontSize = 20 });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var searchPanel = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Width = 260,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            var searchBox = new TextBox
            {
                PlaceholderText = "Search settings...",
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(searchBox, "Search all settings");
            Avalonia.Automation.AutomationProperties.SetName(searchBox, "Search settings");
            var clearSearchBtn = new Button
            {
                Content = "✕",
                Classes = { "Secondary" },
                IsVisible = false,
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(8, 2),
                FontWeight = FontWeight.Bold,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
            };
            ToolTip.SetTip(clearSearchBtn, "Clear search filter");
            clearSearchBtn.Click += (_, _) =>
            {
                searchBox.Text = string.Empty;
                searchBox.Focus();
            };
            searchBox.TextChanged += (_, _) =>
            {
                clearSearchBtn.IsVisible = !string.IsNullOrEmpty(searchBox.Text);
            };
            searchBox.KeyDown += (_, ke) =>
            {
                if (ke.Key == Avalonia.Input.Key.Escape && !string.IsNullOrEmpty(searchBox.Text))
                {
                    searchBox.Text = string.Empty;
                    ke.Handled = true;
                }
            };
            Grid.SetColumn(searchBox, 0);
            Grid.SetColumn(clearSearchBtn, 1);
            searchPanel.Children.Add(searchBox);
            searchPanel.Children.Add(clearSearchBtn);
            Grid.SetColumn(searchPanel, 1);
            headerGrid.Children.Add(searchPanel);
            Grid.SetRow(headerGrid, 0);
            rootGrid.Children.Add(headerGrid);

            // Audit #10: three tabs instead of five (Appearance had one setting, Desktop Organizer none).
            string[] tabNames = { "General", "Features", "Backup & updates" };
            string[] tabDescriptions = {
                "How KeyPulse starts, looks and behaves.",
                "Brightness control, the gaming crosshair and Desktop Organizer.",
                "Keep KeyPulse up to date and save a copy of your setup."
            };

            var tabStrip = new WrapPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
                Margin = new Avalonia.Thickness(4, 0, 4, 0)
            };

            var tabEars = new Border[tabNames.Length];
            var tabTexts = new TextBlock[tabNames.Length];
            for (int i = 0; i < tabNames.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = tabNames[i],
                    FontSize = 12.5,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                tabTexts[i] = text;

                var ear = new Border
                {
                    CornerRadius = new Avalonia.CornerRadius(6, 6, 0, 0),
                    Padding = new Avalonia.Thickness(16, 9),
                    Margin = new Avalonia.Thickness(0, 0, 6, 0),
                    Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                    Focusable = true,
                    IsTabStop = true,
                    Background = AppBrush("AppPanelBrush"),
                    BorderBrush = AppBrush("AppBorderBrush"),
                    BorderThickness = new Avalonia.Thickness(1, 1, 1, 1),
                    Classes = { "FocusRing" },
                    Child = text
                };
                Avalonia.Automation.AutomationProperties.SetName(ear, tabNames[i]);
                // Audit #13: announced as a tab ("General, tab, 1 of 3"); selection is set in RefreshVisibleCards.
                Avalonia.Automation.AutomationProperties.SetControlTypeOverride(ear, Avalonia.Automation.Peers.AutomationControlType.TabItem);
                Avalonia.Automation.AutomationProperties.SetPositionInSet(ear, i + 1);
                Avalonia.Automation.AutomationProperties.SetSizeOfSet(ear, tabNames.Length);
                tabEars[i] = ear;
                tabStrip.Children.Add(ear);
            }
            Grid.SetRow(tabStrip, 1);
            rootGrid.Children.Add(tabStrip);

            var restoreTabDefaultsBtn = new Button
            {
                Content = "Reset…",
                Classes = { "Secondary" },
                Padding = new Avalonia.Thickness(10, 5),
                FontSize = 11.5,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(restoreTabDefaultsBtn, "Choose which settings go back to how they were when you installed KeyPulse. Your shortcuts and saved desktop layouts are never touched.");

            var cardsStack = new StackPanel { Spacing = 10, Margin = new Avalonia.Thickness(0, 0, 4, 0) };
            var settingCards = new List<(Border Card, int TabCategory, string Keywords)>();
            var cardOrder = new Dictionary<Border, int>();

            // Audit #11: 'order' decides the top-to-bottom position inside a tab (most used first, advanced last).
            Border RegisterSettingCard(int tabCategory, string title, string tooltip, string keywords, Control bodyContent, bool isDangerZone = false, int order = 50)
            {
                var card = new Border
                {
                    Classes = { "Panel" },
                    Background = AppBrush("AppPanelRaisedBrush"),
                    BorderBrush = AppBrush(isDangerZone ? "AppDangerBrush" : "AppBorderBrush"),
                    BorderThickness = new Avalonia.Thickness(isDangerZone ? 1.5 : 1),
                    CornerRadius = new Avalonia.CornerRadius(8),
                    Padding = new Avalonia.Thickness(14, 12)
                };

                var stack = new StackPanel { Spacing = 8 };
                var titleRow = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                titleRow.Children.Add(new TextBlock
                {
                    Text = title,
                    FontWeight = Avalonia.Media.FontWeight.Bold,
                    FontSize = 13.5,
                    Foreground = isDangerZone ? AppBrush("AppDangerBrush") : AppBrush("AppTextPrimaryBrush"),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                });
                titleRow.Children.Add(CreateSettingsHelpBadge(tooltip));
                stack.Children.Add(titleRow);
                stack.Children.Add(bodyContent);
                card.Child = stack;

                settingCards.Add((card, tabCategory, (title + " " + keywords + " " + tooltip).ToLowerInvariant()));
                cardOrder[card] = tabCategory * 1000 + order;
                cardsStack.Children.Add(card);
                return card;
            }

            // ---- General: Start with Windows -----------------------------------------------------------
            var chk = new CheckBox
            {
                Content = "Start with Windows",
                IsEnabled = false,
                IsTabStop = true
            };
            ToolTip.SetTip(chk, "Starts KeyPulse quietly in the tray (next to the clock) when you sign in.");
            var startupStatus = new TextBlock
            {
                Text = "Checking your Windows startup setting...",
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };
            var suppressStartupEvent = false;
            chk.IsCheckedChanged += async (s, ev) =>
            {
                if (suppressStartupEvent || suppressSyncEvents) return;

                var requestedState = chk.IsChecked == true;
                chk.IsEnabled = false;
                startupStatus.Text = requestedState ? "Turning on..." : "Turning off...";
                startupStatus.Foreground = AppBrush("AppTextMutedBrush");

                string startupError = string.Empty;
                var ok = await System.Threading.Tasks.Task.Run(() => StartupElevationService.SetStartup(requestedState, out startupError));

                if (ok)
                {
                    _currentConfig.LaunchOnBoot = requestedState;
                    SaveConfig();
                }
                else
                {
                    suppressStartupEvent = true;
                    chk.IsChecked = !requestedState;
                    suppressStartupEvent = false;
                }
                var changeStatus = StartupElevationService.DescribeStartupChange(requestedState, ok, startupError);
                startupStatus.Text = changeStatus.Text;
                startupStatus.Foreground = AppBrush(changeStatus.BrushKey);
                chk.IsEnabled = true;
            };

            var startupBody = new StackPanel { Spacing = 6 };
            startupBody.Children.Add(chk);
            startupBody.Children.Add(startupStatus);
            RegisterSettingCard(0, "Start with Windows",
                "When this is on, KeyPulse starts by itself every time you sign in to Windows and waits in the tray (the small icons next to the clock), so your shortcuts work right away without you opening anything.",
                "startup boot launch windows login sign in automatic tray",
                startupBody, order: 10);

            // ---- General: Admin mode (advanced, last) ----------------------------------------------------
            // Audit #8: never ask Task Scheduler on the UI thread. The switch starts from "elevated right now"
            // and is disabled until LoadStartupStateAsync (on Opened) fills in the real admin-task state.
            bool isElevated = Program.IsElevated;

            // One switch: On = KeyPulse runs as admin (logon task installed). The extra button only appears when the
            // task is on but this session is not elevated yet.
            var adminToggle = new ToggleSwitch
            {
                OnContent = "On",
                OffContent = "Off",
                IsEnabled = false,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(adminToggle, "Run as admin");
            bool suppressAdminToggle = false;

            var adminStatusDesc = new TextBlock
            {
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };

            var adminBtn = new Button
            {
                Content = "Restart as admin",
                Classes = { "Primary" },
                Padding = new Thickness(14, 7),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                IsTabStop = true,
                IsVisible = false
            };
            ToolTip.SetTip(adminBtn, "Admin mode is on, but this session started without admin rights. Restart to apply it.");

            void RefreshAdminButtonState(bool elevated, bool wiredAdmin)
            {
                suppressAdminToggle = true;
                adminToggle.IsChecked = elevated || wiredAdmin;
                suppressAdminToggle = false;

                bool mismatch = wiredAdmin && !elevated;
                adminBtn.IsVisible = mismatch;
                adminStatusDesc.Text = "Only needed so shortcuts also work inside apps that run as admin (Task Manager, admin terminals)."
                    + (mismatch ? " Admin mode is on, but KeyPulse is not running as admin right now." : string.Empty);
                ToolTip.SetTip(adminToggle, elevated
                    ? "On: KeyPulse runs as admin. Turn off to go back to a normal user and restart."
                    : "Off: KeyPulse runs as a normal user. Turn on to run as admin (restarts KeyPulse).");
            }
            RefreshAdminButtonState(isElevated, false);

            var adminBody = new StackPanel { Spacing = 8 };
            var privHeaderStack = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            privHeaderStack.Children.Add(new TextBlock
            {
                Text = "Run as admin",
                FontWeight = FontWeight.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            privHeaderStack.Children.Add(adminToggle);
            adminBody.Children.Add(privHeaderStack);
            adminBody.Children.Add(adminStatusDesc);
            adminBody.Children.Add(adminBtn);
            RegisterSettingCard(0, "Advanced: admin mode",
                "Windows blocks normal programs from sending keys to programs that run as administrator (like Task Manager or an admin terminal). Turn this on only if your shortcuts don't work in such apps. KeyPulse will then start with full rights at every sign-in, so leave it off if you don't need it.",
                "admin administrator privilege elevate uac runas rights advanced",
                adminBody, order: 90);

            // ---- General: Sound ----------------------------------------------------------------------
            var soundChk = new CheckBox
            {
                Content = "Sound effects",
                IsChecked = _currentConfig.SoundEnabled,
                IsTabStop = true
            };
            soundChk.IsCheckedChanged += (s, ev) =>
            {
                if (suppressSyncEvents) return;
                _currentConfig.SoundEnabled = soundChk.IsChecked == true;
                Program.SoundEnabled = _currentConfig.SoundEnabled;
                SaveConfig();
                if (_currentConfig.SoundEnabled) Program.PlaySound("click");
            };
            var soundBody = new StackPanel { Spacing = 4 };
            soundBody.Children.Add(soundChk);
            RegisterSettingCard(0, "Sound",
                "Plays short, quiet sounds when you click buttons, change a shortcut, step screen brightness or when something goes wrong. Turn it off for a silent KeyPulse.",
                "sound audio effects mute click chime volume",
                soundBody, order: 60);

            // ---- General: Typing speed (audit #12: one choice, custom stepper only when asked for) ------
            int[] speedPresetValues = { TypingDelayFast, TypingDelayNormal, TypingDelayCompatible };
            string[] speedPresetNames = { "Fast (recommended)", "Normal", "Safe (slow apps, remote desktop)" };
            var speedRadios = new RadioButton[speedPresetValues.Length];
            var speedCustomRadio = new RadioButton { Content = "Custom", GroupName = "KeyPulseTypingSpeed", IsTabStop = true };
            var speedChoicePanel = new StackPanel { Spacing = 4 };

            var speedCustomPanel = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Avalonia.Thickness(28, 2, 0, 0)
            };
            var speedMinusBtn = new Button
            {
                Content = "−",
                Classes = { "Secondary" },
                Width = 28,
                Height = 28,
                Padding = new Avalonia.Thickness(0),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(speedMinusBtn, "1 ms faster");
            Avalonia.Automation.AutomationProperties.SetName(speedMinusBtn, "1 millisecond faster");
            var speedCustomBox = new TextBox
            {
                Width = 54,
                Height = 28,
                MinHeight = 28,
                MaxLength = 3,
                Padding = new Avalonia.Thickness(4, 2),
                TextAlignment = Avalonia.Media.TextAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Text = NormalizeTypingDelay(_currentConfig.TypingDelayMs).ToString(),
                IsTabStop = true
            };
            ToolTip.SetTip(speedCustomBox, "Pause between letters, 1–200 ms");
            Avalonia.Automation.AutomationProperties.SetName(speedCustomBox, "Pause between letters in milliseconds");
            var speedPlusBtn = new Button
            {
                Content = "+",
                Classes = { "Secondary" },
                Width = 28,
                Height = 28,
                Padding = new Avalonia.Thickness(0),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(speedPlusBtn, "1 ms slower");
            Avalonia.Automation.AutomationProperties.SetName(speedPlusBtn, "1 millisecond slower");
            speedCustomPanel.Children.Add(speedMinusBtn);
            speedCustomPanel.Children.Add(speedCustomBox);
            speedCustomPanel.Children.Add(speedPlusBtn);
            speedCustomPanel.Children.Add(new TextBlock
            {
                Text = "ms between letters (1–200)",
                Classes = { "Muted" },
                FontSize = 11.5,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            var speedErrorText = new TextBlock
            {
                Classes = { "ErrorText" },
                FontSize = 11,
                IsVisible = false,
                Margin = new Thickness(28, 2, 0, 0)
            };

            bool forceCustomSpeed = false;
            void SyncSpeedUiFromValue(int delayMs)
            {
                int clamped = NormalizeTypingDelay(delayMs);
                speedCustomBox.Text = clamped.ToString();
                int presetIdx = Array.IndexOf(speedPresetValues, clamped);
                bool custom = forceCustomSpeed || presetIdx < 0;
                for (int i = 0; i < speedRadios.Length; i++) speedRadios[i].IsChecked = !custom && i == presetIdx;
                speedCustomRadio.IsChecked = custom;
                speedCustomPanel.IsVisible = custom;
                speedMinusBtn.IsEnabled = clamped > 1;
                speedPlusBtn.IsEnabled = clamped < 200;
            }

            void ApplyTypingDelayMs(int newDelay)
            {
                int clamped = NormalizeTypingDelay(newDelay);
                _currentConfig.TypingDelayMs = clamped;
                InputSimulator.CharacterDelayMs = clamped;
                speedErrorText.IsVisible = false; // audit #19: a valid value clears the old error
                suppressSyncEvents = true;
                try
                {
                    SyncSpeedUiFromValue(clamped);
                }
                finally
                {
                    suppressSyncEvents = false;
                }
                SaveConfig();
            }

            for (int i = 0; i < speedPresetValues.Length; i++)
            {
                int presetVal = speedPresetValues[i];
                var radio = new RadioButton
                {
                    Content = speedPresetNames[i],
                    GroupName = "KeyPulseTypingSpeed",
                    IsTabStop = true
                };
                radio.IsCheckedChanged += (_, _) =>
                {
                    if (suppressSyncEvents || radio.IsChecked != true) return;
                    Program.PlaySound("click");
                    forceCustomSpeed = false;
                    ApplyTypingDelayMs(presetVal);
                };
                speedRadios[i] = radio;
                speedChoicePanel.Children.Add(radio);
            }
            speedCustomRadio.IsCheckedChanged += (_, _) =>
            {
                if (suppressSyncEvents || speedCustomRadio.IsChecked != true) return;
                forceCustomSpeed = true;
                speedCustomPanel.IsVisible = true;
                speedCustomBox.Focus();
            };
            speedChoicePanel.Children.Add(speedCustomRadio);
            suppressSyncEvents = true;
            SyncSpeedUiFromValue(_currentConfig.TypingDelayMs);
            suppressSyncEvents = false;

            speedMinusBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                ApplyTypingDelayMs(_currentConfig.TypingDelayMs - 1);
            };
            speedPlusBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                ApplyTypingDelayMs(_currentConfig.TypingDelayMs + 1);
            };

            void CommitCustomSpeedBox()
            {
                if (suppressSyncEvents) return;
                if (int.TryParse(speedCustomBox.Text?.Trim(), out int parsed) && parsed >= 1 && parsed <= 200)
                {
                    ApplyTypingDelayMs(parsed);
                }
                else
                {
                    speedErrorText.Text = "Enter a number from 1 to 200.";
                    speedErrorText.IsVisible = true;
                    speedCustomBox.Text = _currentConfig.TypingDelayMs.ToString();
                }
            }
            speedCustomBox.LostFocus += (_, _) => CommitCustomSpeedBox();
            speedCustomBox.KeyDown += (_, ke) =>
            {
                if (ke.Key == Avalonia.Input.Key.Enter)
                {
                    ke.Handled = true;
                    CommitCustomSpeedBox();
                }
            };

            var speedBody = new StackPanel { Spacing = 6 };
            speedBody.Children.Add(speedChoicePanel);
            speedBody.Children.Add(speedCustomPanel);
            speedBody.Children.Add(speedErrorText);
            RegisterSettingCard(0, "Typing speed",
                "How fast 'Type text' shortcuts type for you. Fast works almost everywhere. If letters go missing or come out in the wrong order (slow apps, remote desktop, virtual machines), pick Safe, or Custom to set the pause between letters yourself.",
                "typing speed delay milliseconds ms fast normal safe compatible custom console remote rdp",
                speedBody, order: 40);

            // ---- General: Browser --------------------------------------------------------------------
            var browserPanel = new StackPanel { Spacing = 6 };
            var browserCombo = new ComboBox
            {
                ItemsSource = new[]
                {
                    "Windows default (recommended)",
                    "Google Chrome",
                    "Microsoft Edge",
                    "Mozilla Firefox",
                    "Brave"
                },
                Width = 280,
                IsTabStop = true
            };
            Avalonia.Automation.AutomationProperties.SetName(browserCombo, "Browser for web links");
            ToolTip.SetTip(browserCombo, "Browser for web link shortcuts");

            string[] browserKeys = { "System", "Chrome", "Edge", "Firefox", "Brave" };
            string[] browserNames = { "your Windows default browser", "Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Brave" };
            int GetBrowserKeyIndex(string? key)
            {
                for (int i = 0; i < browserKeys.Length; i++)
                {
                    if (string.Equals(browserKeys[i], key, StringComparison.OrdinalIgnoreCase)) return i;
                }
                return 0;
            }

            browserPanel.Children.Add(browserCombo);

            var browserStatusText = new TextBlock
            {
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };
            browserPanel.Children.Add(browserStatusText);

            void RefreshBrowserStateUi()
            {
                string pref = BrowserDetectionService.ResolvePreference(_currentConfig);
                int idx = GetBrowserKeyIndex(pref);
                browserCombo.SelectedIndex = idx;

                if (string.Equals(pref, "System", StringComparison.OrdinalIgnoreCase))
                {
                    browserStatusText.Text = "✓ Web links open in your Windows default browser.";
                    browserStatusText.Foreground = AppBrush("AppTextMutedBrush");
                }
                else if (BrowserDetectionService.TryFindBrowser(pref, out _))
                {
                    browserStatusText.Text = $"✓ Web links open in {browserNames[idx]}.";
                    browserStatusText.Foreground = AppBrush("AppSuccessSoftBrush");
                }
                else
                {
                    browserStatusText.Text = $"⚠ {browserNames[idx]} isn't installed, so web links open in your Windows default browser.";
                    browserStatusText.Foreground = AppBrush("AppWarningBrush");
                }
            }

            browserCombo.SelectionChanged += (_, _) =>
            {
                if (suppressSyncEvents) return;
                int idx = Math.Clamp(browserCombo.SelectedIndex, 0, browserKeys.Length - 1);
                _currentConfig.PreferredBrowser = browserKeys[idx];
                // Audit #20: PreferredBrowser is the one source of truth; the old Chrome-only flag is only
                // read as a fallback for very old configs, so it is cleared instead of kept in step.
                _currentConfig.UseGoogleChromeForUrls = false;
                suppressSyncEvents = true;
                try { RefreshBrowserStateUi(); } finally { suppressSyncEvents = false; }
                SaveConfig();
            };
            suppressSyncEvents = true;
            RefreshBrowserStateUi();
            suppressSyncEvents = false;

            RegisterSettingCard(0, "Browser",
                "Which browser opens your 'Open website' shortcuts. 'Windows default' uses whatever browser Windows already opens links in. If you pick a browser that isn't installed, links still open in the Windows default.",
                "browser google chrome url web link website edge firefox brave default",
                browserPanel, order: 30);

            // ---- General: Theme ----------------------------------------------------------------------
            var themeSegmentedPanel = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 16
            };
            // UX audit #5: radio buttons, so the chosen theme is exposed as "selected" to screen readers.
            string[] themeOptions = { "Match Windows", "Light", "Dark" };
            string[] themeValues = { "System", "Light", "Dark" };
            var themeSegmentButtons = new RadioButton[themeOptions.Length];
            for (int i = 0; i < themeOptions.Length; i++)
            {
                int capturedIdx = i;
                var tBtn = new RadioButton
                {
                    Content = themeOptions[i],
                    GroupName = "KeyPulseTheme",
                    IsChecked = string.Equals(_currentConfig.Theme, themeValues[i], StringComparison.OrdinalIgnoreCase),
                    IsTabStop = true
                };
                tBtn.IsCheckedChanged += (_, _) =>
                {
                    if (suppressSyncEvents || tBtn.IsChecked != true) return;
                    if (string.Equals(_currentConfig.Theme, themeValues[capturedIdx], StringComparison.OrdinalIgnoreCase)) return;
                    Program.PlaySound("click");
                    _currentConfig.Theme = themeValues[capturedIdx];
                    App.ApplyTheme(_currentConfig.Theme);
                    SaveConfig();
                };
                themeSegmentButtons[i] = tBtn;
                themeSegmentedPanel.Children.Add(tBtn);
            }
            if (!themeSegmentButtons.Any(b => b.IsChecked == true)) themeSegmentButtons[0].IsChecked = true;
            RegisterSettingCard(0, "Theme",
                "Light or dark colours for every KeyPulse window. 'Match Windows' follows the light or dark mode you chose in Windows settings and switches with it automatically.",
                "appearance theme dark light mode color colour windows",
                themeSegmentedPanel, order: 20);

            // ---- Features: Brightness ----------------------------------------------------------------
            var sbCfg = ScreenBrightnessService.LoadConfig();
            const string SbOnText = "On: you can change monitor brightness from KeyPulse.";
            const string SbOffText = "Off: KeyPulse doesn't talk to your monitors at all.";

            var sbEnableChk = new CheckBox
            {
                Content = "Turn on brightness control",
                IsChecked = sbCfg.IsFeatureActive,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                IsTabStop = true
            };
            ToolTip.SetTip(sbEnableChk, "Off: no brightness menus, keys or monitor communication.");

            var sbStatusText = new TextBlock
            {
                Text = sbCfg.IsFeatureActive ? SbOnText : SbOffText,
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };

            var sbControlsPanel = new StackPanel
            {
                Spacing = 6,
                IsVisible = sbCfg.IsFeatureActive
            };

            // Tray left-click (audit #10: shown in General, next to the other "how KeyPulse behaves" options).
            var trayLeftClickChk = new CheckBox
            {
                Content = "Left-click on the tray icon opens the Brightness slider",
                IsChecked = sbCfg.TrayLeftClickOpensBrightness,
                IsEnabled = sbCfg.IsFeatureActive,
                IsTabStop = true
            };
            var trayLeftClickHint = new TextBlock
            {
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };

            Border? crosshairCard = null;
            TextBlock? crosshairSummary = null;

            // Audit #1 / #4: the brightness controls always show the real state, whoever changed it
            // (this checkbox, the Brightness window, a restore, a reset or the tray).
            void SyncBrightnessUi()
            {
                var cur = ScreenBrightnessService.LoadConfig();
                bool active = cur.IsFeatureActive;
                bool prev = suppressSyncEvents;
                suppressSyncEvents = true;
                try
                {
                    sbEnableChk.IsChecked = active;
                    sbControlsPanel.IsVisible = active;
                    sbStatusText.Text = active ? SbOnText : SbOffText;
                    trayLeftClickChk.IsChecked = cur.TrayLeftClickOpensBrightness;
                    trayLeftClickChk.IsEnabled = active;
                    trayLeftClickHint.Text = active
                        ? "Off: left-click opens your shortcuts. Shortcuts is always in the right-click menu too."
                        : "Available while brightness control is on (Features tab).";
                    if (crosshairSummary != null)
                    {
                        var cs = ScreenBrightnessService.GetCrosshairSettings();
                        crosshairSummary.Text = cs.Enabled
                            ? $"On • {GamingCrosshair.Styles.First(x => x.Style == cs.Style).Name} • size {cs.Size}%"
                            : "Off.";
                    }
                }
                finally
                {
                    suppressSyncEvents = prev;
                }
            }

            sbEnableChk.IsCheckedChanged += async (s, ev) =>
            {
                if (suppressSyncEvents) return;
                var cfg = ScreenBrightnessService.LoadConfig();
                bool wantEnabled = sbEnableChk.IsChecked == true;

                if (wantEnabled)
                {
                    await ScreenBrightnessService.EnsureEnabledAsync(w);
                }
                else
                {
                    cfg.Enabled = false;
                    ScreenBrightnessService.SaveConfig(cfg);
                    ScreenBrightnessService.UnregisterAllBrightnessHotkeys();
                    ScreenBrightnessService.InvalidateMonitorCache();
                    ScreenBrightnessService.NotifyStateChanged();
                }

                SyncBrightnessUi();
            };

            // Audit #7: hand over to the other window. Settings closes first, so the window it opens is
            // never owned by (and closed together with) Settings.
            void HandOffTo(Action open)
            {
                Program.PlaySound("click");
                w.Close();
                Avalonia.Threading.Dispatcher.UIThread.Post(open);
            }

            var openBrightnessBtn = new Button
            {
                Content = "Open Brightness settings…",
                Classes = { "Secondary" },
                Width = 270,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                IsTabStop = true
            };
            ToolTip.SetTip(openBrightnessBtn, "Screens, brightness keys, presets and Focus Mode. Closes Settings.");
            openBrightnessBtn.Click += (s, ev) => HandOffTo(() => ScreenBrightnessWindow.OpenWindow(IsVisible ? this : null));
            sbControlsPanel.Children.Add(openBrightnessBtn);

            var sbBody = new StackPanel { Spacing = 8 };
            sbBody.Children.Add(sbEnableChk);
            sbBody.Children.Add(sbStatusText);
            sbBody.Children.Add(sbControlsPanel);
            RegisterSettingCard(1, "Brightness",
                "Change the brightness and contrast of your monitors from your keyboard or the tray, without pressing the buttons on the monitor itself. The first time you turn it on, KeyPulse explains how it talks to your monitors and asks you to agree.",
                "screen brightness contrast monitor display ddc backlight preset cycle sync lock focus",
                sbBody, order: 10);

            trayLeftClickChk.IsCheckedChanged += (s, ev) =>
            {
                if (suppressSyncEvents) return;
                var cfg = ScreenBrightnessService.LoadConfig();
                cfg.TrayLeftClickOpensBrightness = trayLeftClickChk.IsChecked == true;
                ScreenBrightnessService.SaveConfig(cfg);
            };
            var trayBody = new StackPanel { Spacing = 4 };
            trayBody.Children.Add(trayLeftClickChk);
            trayBody.Children.Add(trayLeftClickHint);
            RegisterSettingCard(0, "Tray icon",
                "What happens when you left-click the KeyPulse icon next to the clock. Normally it opens your shortcuts; with this on it opens the Brightness slider instead. Right-click always shows the full menu.",
                "tray icon left click notification area brightness slider shortcuts",
                trayBody, order: 70);

            // ---- Features: Gaming crosshair ----------------------------------------------------------
            crosshairSummary = new TextBlock { Classes = { "Muted" }, FontSize = 11.5, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var openCrosshairBtn = new Button
            {
                Content = "Open Crosshair settings…",
                Classes = { "Secondary" },
                Width = 270,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(openCrosshairBtn, "Shape, size, thickness, colours and games. Closes Settings.");
            openCrosshairBtn.Click += (_, _) => HandOffTo(() => CrosshairSettingsWindow.Open());
            var crosshairBody = new StackPanel { Spacing = 6 };
            crosshairBody.Children.Add(crosshairSummary);
            crosshairBody.Children.Add(openCrosshairBtn);
            crosshairCard = RegisterSettingCard(1, "Gaming crosshair",
                "Draws a small aiming dot or cross in the middle of your main screen while you play. It is only drawn on top of the screen: KeyPulse never touches or reads the game. Works in Windowed Fullscreen (borderless) and windowed games.",
                "gaming game crosshair reticle aim dot cross fortnite overlay fullscreen",
                crosshairBody, order: 20);
            SyncBrightnessUi();

            // ---- Features: Desktop Organizer ---------------------------------------------------------
            var doSummaryText = new TextBlock
            {
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };
            void RefreshDesktopOrganizerSummary()
            {
                var curCfg = DesktopOrganizerService.LoadConfig();
                int manualCount = curCfg.Profiles.Count(p => !p.IsAutoSnapshot);
                int autoCount = curCfg.Profiles.Count(p => p.IsAutoSnapshot);
                string autoRestoreState = curCfg.AutoRestoreOnDisplayChange ? "on" : "off";
                int days = Math.Clamp(curCfg.AutoSnapshotIntervalDays, 1, 30);
                string autoSnapState = curCfg.AutoPeriodicSnapshotEnabled ? $"every {days} day{(days == 1 ? "" : "s")}" : "off";
                doSummaryText.Text = $"{manualCount} saved layout{(manualCount == 1 ? "" : "s")}, {autoCount} automatic. Restore when screens change: {autoRestoreState}. Automatic save: {autoSnapState}.";
            }
            RefreshDesktopOrganizerSummary();

            var openOrganizerBtn = new Button
            {
                Content = "Open Desktop Organizer…",
                Classes = { "Secondary" },
                Width = 270,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Margin = new Avalonia.Thickness(0, 4, 0, 0),
                IsTabStop = true
            };
            ToolTip.SetTip(openOrganizerBtn, "Automatic restore and saves are under \"Automatic\" there. Closes Settings.");
            openOrganizerBtn.Click += (s, ev) => HandOffTo(() => DesktopOrganizerWindow.OpenOrganizer(IsVisible ? this : null));
            var doBody = new StackPanel { Spacing = 6 };
            doBody.Children.Add(doSummaryText);
            doBody.Children.Add(openOrganizerBtn);
            RegisterSettingCard(1, "Desktop Organizer",
                "Remembers where your desktop icons are and puts them back, for example after you plug in or remove a screen and Windows shuffles them around.",
                "desktop icon organizer layout restore snapshot monitor grid",
                doBody, order: 30);

            // ---- Backup & updates: Updates -----------------------------------------------------------
            var autoUpdateCheck = new CheckBox
            {
                Content = "Check for updates automatically",
                IsChecked = _currentConfig.AutoCheckForUpdates,
                IsTabStop = true
            };
            ToolTip.SetTip(autoUpdateCheck, "Checks about 10 minutes after KeyPulse starts, then once a day, and tells you when a new version is out. Nothing is installed without asking.");

            var channelPanel = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };
            channelPanel.Children.Add(new TextBlock
            {
                Text = "Update channel",
                FontSize = 12,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            var channelCombo = new ComboBox
            {
                ItemsSource = new[] { "Stable (recommended)", "Beta" },
                SelectedIndex = string.Equals(_currentConfig.UpdateChannel, "Beta", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
                Width = 200,
                IsTabStop = true
            };
            Avalonia.Automation.AutomationProperties.SetName(channelCombo, "Update channel");
            ToolTip.SetTip(channelCombo, "Stable is fully tested. Beta gets new features first. Used by automatic checks and by Check now.");
            channelCombo.SelectionChanged += (_, _) =>
            {
                if (suppressSyncEvents) return;
                _currentConfig.UpdateChannel = channelCombo.SelectedIndex == 1 ? "Beta" : "Stable";
                SaveConfig();
            };
            channelPanel.Children.Add(channelCombo);

            // Audit #3: the channel is never greyed out - "Check now" uses it even with automatic checks off.
            autoUpdateCheck.IsCheckedChanged += (_, _) =>
            {
                if (suppressSyncEvents) return;
                _currentConfig.AutoCheckForUpdates = autoUpdateCheck.IsChecked == true;
                SaveConfig();
            };

            var checkUpdatesBtn = new Button
            {
                Content = "Check now",
                Classes = { "Secondary" },
                Padding = new Thickness(14, 6),
                FontSize = 12,
                IsTabStop = true
            };
            ToolTip.SetTip(checkUpdatesBtn, "Look for a newer version right now");

            var updateStatusTxt = new TextBlock
            {
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };

            checkUpdatesBtn.Click += async (_, _) =>
            {
                Program.PlaySound("click");
                checkUpdatesBtn.IsEnabled = false;
                updateStatusTxt.Text = "Checking for updates…";
                updateStatusTxt.Foreground = AppBrush("AppTextMutedBrush");
                try
                {
                    var result = await UpdateChecker.CheckAsync(_currentConfig.UpdateChannel ?? "Stable");
                    if (!result.Succeeded)
                    {
                        updateStatusTxt.Text = "⚠ " + result.Message;
                        updateStatusTxt.Foreground = AppBrush("AppDangerBrush");
                    }
                    else if (result.UpdateAvailable)
                    {
                        updateStatusTxt.Text = $"✓ Version {result.LatestVersion} is available.";
                        updateStatusTxt.Foreground = AppBrush("AppSuccessSoftBrush");
                        ShowUpdateNotification(result);
                    }
                    else
                    {
                        updateStatusTxt.Text = $"✓ You have the latest version ({Program.AppVersion}).";
                        updateStatusTxt.Foreground = AppBrush("AppSuccessSoftBrush");
                    }
                }
                catch (Exception ex)
                {
                    Program.LogDebug("Update check error: " + ex);
                    updateStatusTxt.Text = "⚠ The update check didn't finish. Try again later.";
                    updateStatusTxt.Foreground = AppBrush("AppDangerBrush");
                }
                finally
                {
                    checkUpdatesBtn.IsEnabled = true;
                }
            };

            var updateBtnRow = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 10,
                Margin = new Thickness(0, 4, 0, 0)
            };
            updateBtnRow.Children.Add(checkUpdatesBtn);
            updateBtnRow.Children.Add(updateStatusTxt);

            var updatesBody = new StackPanel { Spacing = 6 };
            updatesBody.Children.Add(new TextBlock
            {
                Text = $"KeyPulse {Program.AppVersion}",
                Classes = { "Muted" },
                FontSize = 11.5
            });
            updatesBody.Children.Add(autoUpdateCheck);
            updatesBody.Children.Add(channelPanel);
            updatesBody.Children.Add(updateBtnRow);
            RegisterSettingCard(2, "Updates",
                "KeyPulse can look for new versions by itself and let you know. Updates are never installed without you saying yes. 'Stable' gets fully tested versions; 'Beta' gets new features earlier but may have rough edges.",
                "about version update updates release check github channel stable beta preview upgrade",
                updatesBody, order: 10);

            // ---- Backup & updates: Backup ------------------------------------------------------------
            var backupBtn = new Button
            {
                Content = "Export backup…",
                Classes = { "Primary" },
                MinWidth = 180,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(backupBtn, "Save everything to one file, optionally password-protected.");

            var restoreBtn = new Button
            {
                Content = "Import backup…",
                Classes = { "Secondary" },
                MinWidth = 180,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsTabStop = true
            };
            ToolTip.SetTip(restoreBtn, "Replace your setup with one from a backup file. Your current setup is kept as a copy first.");

            var backupBtnRow = new WrapPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Margin = new Avalonia.Thickness(0, 2, 0, 0)
            };
            backupBtn.Margin = new Avalonia.Thickness(0, 0, 10, 6);
            restoreBtn.Margin = new Avalonia.Thickness(0, 0, 0, 6);
            backupBtnRow.Children.Add(backupBtn);
            backupBtnRow.Children.Add(restoreBtn);

            var revealExportBtn = new Button
            {
                Content = "Show in File Explorer",
                Classes = { "Secondary" },
                Margin = new Avalonia.Thickness(10, 0, 0, 6),
                IsVisible = false,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                IsTabStop = true
            };
            string lastExportedFile = string.Empty;
            revealExportBtn.Click += (_, _) =>
            {
                if (!string.IsNullOrEmpty(lastExportedFile) && System.IO.File.Exists(lastExportedFile))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{lastExportedFile}\"") { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        Program.LogDebug("Failed to open explorer for backup: " + ex.Message);
                    }
                }
            };
            backupBtnRow.Children.Add(revealExportBtn);

            var backupBody = new StackPanel { Spacing = 6 };
            backupBody.Children.Add(new TextBlock
            {
                Text = "Shortcuts, settings, desktop layouts and brightness presets in one file.",
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            });
            backupBody.Children.Add(backupBtnRow);
            RegisterSettingCard(2, "Backup",
                "Saves your whole KeyPulse setup to one file you can keep safe or move to another PC, then bring it back with Import. You can lock the file with a password so nobody else can read it; if any shortcut uses 'Hide secret text', a password is required.",
                "backup restore export import configuration file json encrypt password",
                backupBody, order: 20);

            // Audit #11: cards appear in their 'order' inside each tab, not in the order they were built.
            var sortedCards = cardsStack.Children.OfType<Border>().OrderBy(c => cardOrder.TryGetValue(c, out var o) ? o : int.MaxValue).ToList();
            cardsStack.Children.Clear();
            foreach (var c in sortedCards) cardsStack.Children.Add(c);


            var emptySearchPanel = new Border
            {
                Classes = { "Panel" },
                Padding = new Avalonia.Thickness(24),
                IsVisible = false,
                Child = new StackPanel
                {
                    Spacing = 6,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "No matching settings",
                            Classes = { "SectionTitle" },
                            FontSize = 15,
                            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = "Try startup, theme, sound, typing, browser, brightness, crosshair, desktop, backup or admin.",
                            Classes = { "Muted" },
                            FontSize = 12,
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center
                        }
                    }
                }
            };
            // Options that live in the Brightness, Crosshair and Organizer windows (SettingsSearchIndex).
            var otherWindowsPanel = new StackPanel { Spacing = 6, IsVisible = false };
            cardsStack.Children.Add(otherWindowsPanel);
            void ShowOtherWindowResults(string query)
            {
                otherWindowsPanel.Children.Clear();
                var found = SettingsSearchIndex.Find(query);
                otherWindowsPanel.IsVisible = found.Count > 0;
                if (found.Count == 0) return;
                otherWindowsPanel.Children.Add(new TextBlock
                {
                    Text = "In other KeyPulse windows (click to open)",
                    FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    FontSize = 12.5,
                    Margin = new Avalonia.Thickness(2, 6, 0, 0)
                });
                foreach (var entry in found)
                {
                    var target = entry.Where;
                    var place = SettingsSearchIndex.Describe(target);
                    var btn = new Button
                    {
                        Classes = { "Secondary" },
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                        Content = new StackPanel
                        {
                            Children =
                            {
                                new TextBlock { Text = entry.Title },
                                new TextBlock { Text = place, FontSize = 11, Classes = { "Muted" } }
                            }
                        }
                    };
                    Avalonia.Automation.AutomationProperties.SetName(btn, entry.Title + ", in " + place);
                    btn.Click += (_, _) => HandOffTo(() => SettingsSearchIndex.Open(target, IsVisible ? this : null));
                    otherWindowsPanel.Children.Add(btn);
                }
            }
            cardsStack.Children.Add(emptySearchPanel);

            var pageHeaderGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Avalonia.Thickness(2, 0, 2, 10)
            };
            var pageHeaderStack = new StackPanel { Spacing = 2 };
            var tabPageTitle = new TextBlock
            {
                Text = tabNames[activeTab],
                Classes = { "SectionTitle" },
                FontSize = 14
            };
            var tabPageDesc = new TextBlock
            {
                Text = tabDescriptions[activeTab],
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            };
            pageHeaderStack.Children.Add(tabPageTitle);
            pageHeaderStack.Children.Add(tabPageDesc);
            Grid.SetColumn(pageHeaderStack, 0);
            pageHeaderGrid.Children.Add(pageHeaderStack);
            Grid.SetColumn(restoreTabDefaultsBtn, 1);
            pageHeaderGrid.Children.Add(restoreTabDefaultsBtn);

            var pageInnerGrid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*")
            };
            Grid.SetRow(pageHeaderGrid, 0);
            pageInnerGrid.Children.Add(pageHeaderGrid);

            var cardsScroll = new ScrollViewer
            {
                Content = cardsStack,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
            };
            Grid.SetRow(cardsScroll, 1);
            pageInnerGrid.Children.Add(cardsScroll);

            var pageContainer = new Border
            {
                Background = AppBrush("AppPanelRaisedBrush"),
                BorderBrush = AppBrush("AppBorderBrush"),
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(0, 8, 8, 8),
                Padding = new Avalonia.Thickness(14, 12),
                Margin = new Avalonia.Thickness(0, 0, 0, 0),
                Child = pageInnerGrid
            };
            Grid.SetRow(pageContainer, 2);
            rootGrid.Children.Add(pageContainer);

            var statusBorder = new Border
            {
                Classes = { "Panel" },
                Background = AppBrush("AppPanelRaisedBrush"),
                BorderBrush = AppBrush("AppBorderBrush"),
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(6),
                Padding = new Avalonia.Thickness(12, 8),
                Margin = new Avalonia.Thickness(0, 10, 0, 0),
                IsVisible = false
            };
            var statusTxt = new TextBlock
            {
                Foreground = AppBrush("AppWarningBrush"),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                FontSize = 12,
                Classes = { "Muted" }
            };
            statusTxt.PropertyChanged += (_, pe) =>
            {
                if (pe.Property == TextBlock.TextProperty)
                {
                    statusBorder.IsVisible = !string.IsNullOrWhiteSpace(statusTxt.Text);
                }
            };
            statusBorder.Child = statusTxt;
            Grid.SetRow(statusBorder, 3);
            rootGrid.Children.Add(statusBorder);

            var footerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Avalonia.Thickness(0, 12, 0, 0)
            };
            var footerHint = new TextBlock
            {
                Text = "Changes save automatically • Esc closes",
                Classes = { "Muted" },
                FontSize = 11.5,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Grid.SetColumn(footerHint, 0);
            footerGrid.Children.Add(footerHint);

            var closeBtn = new Button
            {
                Content = "Close",
                Classes = { "Secondary" },
                MinWidth = 96,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                IsTabStop = true
            };
            closeBtn.Click += (s, ev) => w.Close();
            Grid.SetColumn(closeBtn, 1);
            footerGrid.Children.Add(closeBtn);
            Grid.SetRow(footerGrid, 4);
            rootGrid.Children.Add(footerGrid);

            void SyncAllSettingsControls()
            {
                suppressSyncEvents = true;
                try
                {
                    soundChk.IsChecked = _currentConfig.SoundEnabled;

                    RefreshBrowserStateUi();
                    forceCustomSpeed = false;
                    SyncSpeedUiFromValue(_currentConfig.TypingDelayMs);

                    int activeTheme = Array.FindIndex(themeValues, v => string.Equals(_currentConfig.Theme, v, StringComparison.OrdinalIgnoreCase));
                    themeSegmentButtons[activeTheme < 0 ? 0 : activeTheme].IsChecked = true;

                    RefreshDesktopOrganizerSummary();
                    SyncBrightnessUi();

                    autoUpdateCheck.IsChecked = _currentConfig.AutoCheckForUpdates;
                    channelCombo.SelectedIndex = string.Equals(_currentConfig.UpdateChannel, "Beta", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                }
                finally
                {
                    suppressSyncEvents = false;
                }
                // Startup and admin state come from Windows, read off the UI thread (audit #8).
                LoadStartupStateAsync(chk, startupStatus, v => suppressStartupEvent = v, (elev, wired) => { RefreshAdminButtonState(elev, wired); adminToggle.IsEnabled = true; });
            }

            void RefreshVisibleCards()
            {
                string query = (searchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
                bool isSearching = !string.IsNullOrEmpty(query);

                for (int i = 0; i < tabEars.Length; i++)
                {
                    bool isActive = (!isSearching && i == activeTab);
                    if (isActive)
                    {
                        tabEars[i].Background = AppBrush("AppPanelRaisedBrush");
                        tabEars[i].BorderBrush = AppBrush("AppAccentBrush");
                        tabEars[i].BorderThickness = new Avalonia.Thickness(1, 3, 1, 0);
                        tabEars[i].Margin = new Avalonia.Thickness(0, 0, 4, -1);
                        tabEars[i].ZIndex = 10;
                        tabTexts[i].Foreground = AppBrush("AppAccentBrush");
                        tabTexts[i].FontWeight = Avalonia.Media.FontWeight.Bold;
                        tabTexts[i].Opacity = 1.0;
                    }
                    else
                    {
                        tabEars[i].Background = AppBrush("AppPanelBrush");
                        tabEars[i].BorderBrush = AppBrush("AppBorderBrush");
                        tabEars[i].BorderThickness = new Avalonia.Thickness(1, 1, 1, 1);
                        tabEars[i].Margin = new Avalonia.Thickness(0, 0, 4, 0);
                        tabEars[i].ZIndex = 1;
                        tabTexts[i].Foreground = AppBrush("AppTextPrimaryBrush");
                        tabTexts[i].FontWeight = Avalonia.Media.FontWeight.Normal;
                        tabTexts[i].Opacity = 0.8;
                    }
                    // Screen readers hear which tab is selected (the look alone used to say it).
                    Avalonia.Automation.AutomationProperties.SetItemStatus(tabEars[i], isActive ? "selected" : string.Empty);
                    Avalonia.Automation.AutomationProperties.SetName(tabEars[i], isActive ? tabNames[i] + " (selected)" : tabNames[i]);
                }

                restoreTabDefaultsBtn.IsVisible = !isSearching;
                if (isSearching)
                {
                    tabPageTitle.Text = $"Results for \"{query}\"";
                    tabPageDesc.Text = "Settings from every tab that match.";
                }
                else
                {
                    tabPageTitle.Text = tabNames[activeTab];
                    tabPageDesc.Text = tabDescriptions[activeTab];
                }

                int shown = 0;
                foreach (var item in settingCards)
                {
                    bool match = isSearching
                        ? item.Keywords.Contains(query)
                        : item.TabCategory == activeTab;
                    item.Card.IsVisible = match;
                    if (match) shown++;
                }
                ShowOtherWindowResults(isSearching ? query : string.Empty);
                emptySearchPanel.IsVisible = isSearching && shown == 0 && !otherWindowsPanel.IsVisible;
            }

            for (int i = 0; i < tabEars.Length; i++)
            {
                int capturedIndex = i;
                tabEars[i].PointerEntered += (_, _) =>
                {
                    if (activeTab != capturedIndex || !string.IsNullOrEmpty(searchBox.Text))
                    {
                        tabEars[capturedIndex].Background = AppBrush("AppHoverBrush");
                        tabEars[capturedIndex].BorderBrush = AppBrush("AppBorderStrongBrush");
                        tabTexts[capturedIndex].Foreground = AppBrush("AppTextPrimaryBrush");
                        tabTexts[capturedIndex].Opacity = 1.0;
                    }
                };
                tabEars[i].PointerExited += (_, _) =>
                {
                    if (activeTab != capturedIndex || !string.IsNullOrEmpty(searchBox.Text))
                    {
                        tabEars[capturedIndex].Background = AppBrush("AppPanelBrush");
                        tabEars[capturedIndex].BorderBrush = AppBrush("AppBorderBrush");
                        tabTexts[capturedIndex].Foreground = AppBrush("AppTextPrimaryBrush");
                        tabTexts[capturedIndex].Opacity = 0.8;
                    }
                };
                tabEars[i].PointerPressed += (_, _) =>
                {
                    Program.PlaySound("click");
                    activeTab = capturedIndex;
                    _currentConfig.LastActiveSettingsTab = activeTab;
                    if (!string.IsNullOrEmpty(searchBox.Text))
                    {
                        searchBox.Text = string.Empty;
                    }
                    RefreshVisibleCards();
                    SaveConfig();
                };
                tabEars[i].KeyDown += (_, ke) =>
                {
                    int target = capturedIndex;
                    // Audit #13: Left / Right (and Home / End) move between tabs like a real tab strip.
                    switch (ke.Key)
                    {
                        case Avalonia.Input.Key.Enter:
                        case Avalonia.Input.Key.Space:
                            break;
                        case Avalonia.Input.Key.Left:
                            target = (capturedIndex + tabEars.Length - 1) % tabEars.Length;
                            break;
                        case Avalonia.Input.Key.Right:
                            target = (capturedIndex + 1) % tabEars.Length;
                            break;
                        case Avalonia.Input.Key.Home:
                            target = 0;
                            break;
                        case Avalonia.Input.Key.End:
                            target = tabEars.Length - 1;
                            break;
                        default:
                            return;
                    }
                    Program.PlaySound("click");
                    activeTab = target;
                    _currentConfig.LastActiveSettingsTab = activeTab;
                    if (!string.IsNullOrEmpty(searchBox.Text))
                    {
                        searchBox.Text = string.Empty;
                    }
                    RefreshVisibleCards();
                    SaveConfig();
                    tabEars[target].Focus(Avalonia.Input.NavigationMethod.Directional);
                    ke.Handled = true;
                };
            }

            searchBox.TextChanged += (_, _) => RefreshVisibleCards();
            RefreshVisibleCards();

            // U8: one "Reset…" dialog that says exactly what will be reset (it replaced "Restore Tab
            // Defaults" and the separate "Restore All Default Settings" card).
            restoreTabDefaultsBtn.Click += async (_, _) =>
            {
                Program.PlaySound("click");
                // Audit #5 / #16: each line says exactly what changes. "Start with Windows" and admin mode
                // are never touched by a reset (they change Windows itself, not a KeyPulse preference).
                var groups = new[]
                {
                    "General: theme (match Windows), sounds (on), browser (Windows default), typing speed (Fast), tray left-click (Shortcuts). Start with Windows and admin mode are not changed",
                    "Brightness: levels, presets, brightness keys, screen shortcuts, screen names and Focus Mode. Brightness control stays on",
                    "Gaming crosshair: " + ScreenBrightnessService.CrosshairResetSummary,
                    "Desktop Organizer options: automatic restore and saves (off), new icon placement. Saved layouts are kept",
                    "Updates: automatic checks (on), Stable channel"
                };
                int preselect = activeTab switch { 0 => 0, 1 => 1, _ => 4 };
                var picked = await AskResetGroupsAsync(w, groups, preselect);
                if (picked == null || !picked.Any(x => x)) return;

                var failures = new List<string>();
                if (picked[0])
                {
                    _currentConfig.Theme = "System";
                    App.ApplyTheme(_currentConfig.Theme);
                    _currentConfig.SoundEnabled = true;
                    Program.SoundEnabled = true;
                    _currentConfig.PreferredBrowser = "System";
                    _currentConfig.UseGoogleChromeForUrls = false;
                    _currentConfig.TypingDelayMs = TypingDelayFast;
                    InputSimulator.CharacterDelayMs = TypingDelayFast;
                    var sb = ScreenBrightnessService.LoadConfig();
                    if (sb.TrayLeftClickOpensBrightness)
                    {
                        sb.TrayLeftClickOpensBrightness = false;
                        ScreenBrightnessService.SaveConfig(sb);
                    }
                }
                if (picked[1])
                {
                    try { ScreenBrightnessService.ResetOptionsToDefaults(); }
                    catch (Exception ex) { Program.LogDebug("Brightness reset failed: " + ex); failures.Add("Brightness"); }
                }
                if (picked[2])
                {
                    try { ScreenBrightnessService.ResetCrosshairToDefaults(); }
                    catch (Exception ex) { Program.LogDebug("Crosshair reset failed: " + ex); failures.Add("Gaming crosshair"); }
                }
                if (picked[3] && !DesktopOrganizerService.ResetBehavioralDefaults(out var doError))
                {
                    Program.LogDebug("Desktop Organizer reset failed: " + doError);
                    failures.Add("Desktop Organizer (" + doError + ")");
                }
                if (picked[4])
                {
                    _currentConfig.AutoCheckForUpdates = true;
                    _currentConfig.UpdateChannel = "Stable";
                    _currentConfig.SkippedUpdateVersion = string.Empty;
                }
                SaveConfig();

                SyncAllSettingsControls();
                Program.PlaySound("click");
                int done = picked.Count(x => x) - failures.Count;
                if (failures.Count == 0)
                {
                    statusTxt.Text = $"✓ Reset {done} group{(done == 1 ? "" : "s")} to the defaults. Shortcuts and saved layouts were not touched.";
                    statusTxt.Foreground = AppBrush("AppSuccessSoftBrush");
                }
                else
                {
                    statusTxt.Text = $"⚠ Could not reset: {string.Join(", ", failures)}." + (done > 0 ? $" {done} other group{(done == 1 ? " was" : "s were")} reset." : string.Empty);
                    statusTxt.Foreground = AppBrush("AppWarningBrush");
                }
            };

            adminBtn.Click += (s, ev) => RelaunchWithPrivilegeChange(w, StartupElevationService.SetupAdminTaskArgument, statusTxt);

            async System.Threading.Tasks.Task<bool> TurnAdminOnAsync()
            {
                var warnW = CreateAppDialog("Run as admin", 440, 260, 420, 200, WindowStartupLocation.CenterOwner, false, true);
                var warnP = CreateDialogPanel();
                warnP.Children.Add(new TextBlock { Text = "Run KeyPulse as admin?", Classes = { "SectionTitle" } });
                warnP.Children.Add(new TextBlock { Text = "Shortcuts will also work inside admin apps such as Task Manager.\n\nKeyPulse will start with full admin rights at every sign-in, so a bug or attack in it could change anything on this PC. Turn this on only if you need it.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Avalonia.Thickness(0, 4, 0, 8) });

                var btnPanel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Spacing = 8 };
                var accepted = false;
                var okBtn = new Button { Content = "Run as admin", Classes = { "Danger" }, MinWidth = 110 };
                okBtn.Click += (ws, wev) => { accepted = true; warnW.Close(); };
                var cancelBtn = new Button { Content = "Cancel", Classes = { "Secondary" }, MinWidth = 90 };
                cancelBtn.Click += (ws, wev) => warnW.Close();

                btnPanel.Children.Add(cancelBtn);
                btnPanel.Children.Add(okBtn);
                warnP.Children.Add(btnPanel);
                warnW.Content = warnP;

                await ShowDialogOrWindowAsync(warnW, w);
                if (accepted) RelaunchWithPrivilegeChange(w, StartupElevationService.SetupAdminTaskArgument, statusTxt);
                return accepted;
            }

            async System.Threading.Tasks.Task<bool> TurnAdminOffAsync()
            {
                bool confirmRevert = await ConfirmSettingsActionAsync(
                    w,
                    "Turn off admin mode?",
                    "KeyPulse will remove its Administrator logon task and restart as a normal Windows user.\n\nYour shortcuts are saved first, but they will no longer work inside apps running as admin.",
                    "Restart as normal user");
                if (confirmRevert) RelaunchWithPrivilegeChange(w, StartupElevationService.RemoveAdminTaskArgument, statusTxt);
                return confirmRevert;
            }

            adminToggle.IsCheckedChanged += async (s, ev) =>
            {
                if (suppressAdminToggle) return;
                bool wantOn = adminToggle.IsChecked == true;
                bool done = wantOn ? await TurnAdminOnAsync() : await TurnAdminOffAsync();
                if (!done)
                {
                    suppressAdminToggle = true;
                    adminToggle.IsChecked = !wantOn;
                    suppressAdminToggle = false;
                }
            };

            backupBtn.Click += async (s, ev) =>
            {
                backupBtn.IsEnabled = false; restoreBtn.IsEnabled = false;
                try
                {
                    statusTxt.Text = "Choose a backup destination.";
                    statusTxt.Foreground = AppBrush("AppTextMutedBrush");

                    var options = new Avalonia.Platform.Storage.FilePickerSaveOptions
                    {
                        Title = "Export backup",
                        DefaultExtension = "json",
                        SuggestedFileName = "KeyPulse_Backup_" + DateTime.Now.ToString("yyyy-MM-dd") + ".json",
                        FileTypeChoices = new[]
                        {
                            new Avalonia.Platform.Storage.FilePickerFileType("KeyPulse backup") { Patterns = new[] { "*.json" } }
                        }
                    };
                    var file = await w.StorageProvider.SaveFilePickerAsync(options);
                    if (file == null)
                    {
                        statusTxt.Text = "Backup canceled.";
                        statusTxt.Foreground = AppBrush("AppTextMutedBrush");
                        return;
                    }

                    // Audit #9: a shortcut marked 'Hide secret text' never leaves this PC in readable form.
                    var choice = await AskBackupPassphraseAsync(w, requirePassword: Hotkeys.Any(h => h.IsTargetObfuscated));
                    if (choice.Cancelled)
                    {
                        statusTxt.Text = "Backup canceled.";
                        statusTxt.Foreground = AppBrush("AppTextMutedBrush");
                        return;
                    }

                    statusTxt.Text = choice.Passphrase == null
                        ? "Writing backup…"
                        : "Encrypting and writing backup…";
                    statusTxt.Foreground = AppBrush("AppTextMutedBrush");

                    SaveConfig();
                    var payload = BuildBackupPayload();
                    var destination = file.Path.LocalPath;
                    var passphrase = choice.Passphrase;

                    string writeError = string.Empty;
                    var ok = await System.Threading.Tasks.Task.Run(
                        () => BackupService.Write(destination, payload, passphrase, out writeError));

                    if (!ok)
                    {
                        statusTxt.Text = "⚠ Export failed: " + writeError;
                        statusTxt.Foreground = AppBrush("AppDangerBrush");
                        return;
                    }

                    lastExportedFile = destination;
                    revealExportBtn.IsVisible = true;
                    statusTxt.Text = passphrase == null
                        ? $"✓ Backup exported to: {destination}\nVerified {payload.Shortcuts.Count} shortcut(s), plus your window sizes, "
                          + "column widths, desktop layouts, brightness presets, and preferences. It is NOT password protected, "
                          + "so its targets are readable by anyone who opens the file — keep it somewhere you trust."
                        : $"✓ Backup exported to: {destination}\nVerified, encrypted and saved {payload.Shortcuts.Count} shortcut(s), plus your window "
                          + "sizes, column widths, desktop layouts, brightness presets, and preferences. Without this password "
                          + "the file cannot be restored, and KeyPulse cannot recover it for you.";
                    statusTxt.Foreground = AppBrush("AppSuccessSoftBrush");
                }
                catch (Exception ex)
                {
                    Program.LogDebug("Export failed: " + ex);
                    statusTxt.Text = "⚠ Export failed. Choose another folder or free up disk space.";
                    statusTxt.Foreground = AppBrush("AppDangerBrush");
                }
                finally
                {
                    backupBtn.IsEnabled = true; restoreBtn.IsEnabled = true;
                    backupBtn.Focus();
                }
            };

            restoreBtn.Click += async (s, ev) =>
            {
                backupBtn.IsEnabled = false; restoreBtn.IsEnabled = false;
                try
                {
                    statusTxt.Text = "Choose a KeyPulse backup file.";
                    statusTxt.Foreground = AppBrush("AppTextMutedBrush");

                    var options = new Avalonia.Platform.Storage.FilePickerOpenOptions
                    {
                        Title = "Import backup",
                        AllowMultiple = false,
                        FileTypeFilter = new[]
                        {
                            new Avalonia.Platform.Storage.FilePickerFileType("KeyPulse backup") { Patterns = new[] { "*.json" } }
                        }
                    };
                    var files = await w.StorageProvider.OpenFilePickerAsync(options);
                    if (files == null || files.Count == 0)
                    {
                        statusTxt.Text = "Import canceled.";
                        statusTxt.Foreground = AppBrush("AppTextMutedBrush");
                        return;
                    }

                    var sourcePath = files[0].Path.LocalPath;
                    statusTxt.Text = "Checking the backup…";
                    statusTxt.Foreground = AppBrush("AppTextMutedBrush");

                    var inspection = await System.Threading.Tasks.Task.Run(() => BackupService.Inspect(sourcePath));
                    if (!inspection.Ok)
                    {
                        statusTxt.Text = "⚠ Import stopped: " + inspection.Error + " Your shortcuts were not touched.";
                        statusTxt.Foreground = AppBrush("AppDangerBrush");
                        return;
                    }

                    BackupPayload? payload = inspection.Payload;
                    if (payload == null)
                    {
                        payload = await UnlockBackupAsync(inspection, statusTxt, w);
                        if (payload == null) return;
                    }

                    if (!BackupService.ValidatePayload(payload, out var importError, out var importWarnings))
                    {
                        statusTxt.Text = "⚠ Import stopped: " + importError + " Your shortcuts were not touched.";
                        statusTxt.Foreground = AppBrush("AppDangerBrush");
                        return;
                    }

                    var restoreLayout = true;
                    if (!await ConfirmRestoreAsync(inspection, payload, files[0].Name, importWarnings, v => restoreLayout = v, w))
                    {
                        statusTxt.Text = "Import canceled. Your shortcuts were not touched.";
                        statusTxt.Foreground = AppBrush("AppTextMutedBrush");
                        return;
                    }

                    statusTxt.Text = "Importing…";
                    statusTxt.Foreground = AppBrush("AppTextMutedBrush");

                    // QA #2: a restore is the user's chosen way out of the damaged-file read-only lock.
                    // Lift it only when the damaged file has already been renamed aside (no config.json
                    // to overwrite); an unreadable file that is still in place stays protected.
                    var wasReadOnly = _currentConfig.IsReadOnlySession;
                    if (_currentConfig.IsReadOnlySession && !System.IO.File.Exists(ConfigStore.ConfigPath))
                    {
                        _currentConfig.IsReadOnlySession = false;
                    }

                    var rollbackPaths = ConfigStore.SaveAllRollbackCopies("before-restore");
                    var rollbackPath = rollbackPaths.FirstOrDefault();
                    var previousConfig = CloneConfig(_currentConfig);
                    var previousOrganizer = DesktopOrganizerService.LoadConfig();
                    var previousBrightness = ScreenBrightnessService.LoadConfig();
                    bool needsBrightnessConsent = false;

                    try
                    {
                        var problems = ApplyBackupPayload(payload, restoreLayout, out var layoutNote, out needsBrightnessConsent, out var notSaved);
                        SyncAllSettingsControls();

                        var imported = Hotkeys.Count;

                        var notes = new List<string>();
                        if (rollbackPaths.Count > 0)
                        {
                            notes.Add("Your previous settings were kept as: " + string.Join(", ", rollbackPaths));
                        }
                        if (!string.IsNullOrEmpty(layoutNote)) notes.Add(layoutNote);
                        if (inspection.Kind == BackupKind.LegacyConfigCopy && !string.IsNullOrEmpty(inspection.Error))
                        {
                            notes.Add(inspection.Error);
                        }
                        notes.Add("Whether KeyPulse starts with Windows was left exactly as it is on this PC.");

                        var suffix = "\n" + string.Join("\n", notes);

                        if (notSaved.Count > 0)
                        {
                            statusTxt.Text = $"⚠ Import is not complete. Could not save: {string.Join(", ", notSaved)}. "
                                + "Another program may be using the file, or the disk is full. Fix that and import again, or the old values come back after a restart."
                                + suffix;
                            statusTxt.Foreground = AppBrush("AppDangerBrush");
                        }
                        else if (problems == 0)
                        {
                            statusTxt.Text = $"✓ Import complete. All {imported} shortcut(s) and settings are working." + suffix;
                            statusTxt.Foreground = AppBrush("AppSuccessSoftBrush");
                        }
                        else
                        {
                            var names = Hotkeys
                                .Where(h => h.IsEnabled && !IsStatus(h, "Active") && !IsStatus(h, "Ready") && !IsStatus(h, "Waiting"))
                                .Select(h => h.ActionTitle)
                                .Take(6)
                                .ToList();

                            statusTxt.Text = $"⚠ Imported all {imported} shortcut(s). {problems} need attention on this PC: "
                                + string.Join(", ", names)
                                + (problems > names.Count ? ", ..." : string.Empty)
                                + ". Click a red row in the list to see why and what to use instead."
                                + suffix;
                            statusTxt.Foreground = AppBrush("AppWarningBrush");
                        }
                    }
                    catch (Exception ex)
                    {
                        Program.LogCrash("Restore failed, rolling back: " + ex);
                        try
                        {
                            RestoreConfigSnapshot(previousConfig);
                            if (wasReadOnly) _currentConfig.IsReadOnlySession = true;
                            ApplyShortcutColumnResources();
                            SyncAllSettingsControls();
                            SaveConfig();
                            if (previousOrganizer != null)
                            {
                                DesktopOrganizerService.SaveConfig(previousOrganizer, out _, allowEmptyProfiles: true);
                                DesktopOrganizerService.RaiseProfilesChanged();
                            }
                            if (previousBrightness != null)
                            {
                                ScreenBrightnessService.SaveConfig(previousBrightness);
                                ScreenBrightnessService.NotifyStateChanged();
                            }
                            Program.LogDebug("Restore failed: " + ex);
                            statusTxt.Text = "⚠ Import failed. Your previous shortcuts and settings were put back.";
                        }
                        catch (Exception rollbackEx)
                        {
                            Program.LogCrash("Rollback after a failed restore also failed: " + rollbackEx);
                            Program.LogDebug("Restore failed: " + ex);
                            statusTxt.Text = "⚠ Import failed and your previous settings could not be put back. "
                                + (rollbackPath == null
                                    ? "Close KeyPulse without saving and check %APPDATA%\\KeyPulse."
                                    : "Your previous settings are in " + rollbackPath + " - close KeyPulse and rename that file to config.json.");
                        }
                        statusTxt.Foreground = AppBrush("AppDangerBrush");
                        needsBrightnessConsent = false;
                    }

                    if (needsBrightnessConsent)
                    {
                        await ScreenBrightnessService.ShowDisclaimerDialogAsync(w);
                    }
                    // Brightness controls follow the real state whether the disclaimer was accepted or not (audit #4).
                    SyncBrightnessUi();
                }
                catch (Exception ex)
                {
                    Program.LogDebug("Import failed: " + ex);
                    statusTxt.Text = "⚠ Import failed. Choose a backup file made by KeyPulse.";
                    statusTxt.Foreground = AppBrush("AppDangerBrush");
                }
                finally
                {
                    backupBtn.IsEnabled = true; restoreBtn.IsEnabled = true;
                    restoreBtn.Focus();
                }
            };

            void OnOrganizerProfilesChanged()
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(RefreshDesktopOrganizerSummary);
            }

            DesktopOrganizerService.ProfilesChanged += OnOrganizerProfilesChanged;

            // Audit #4: brightness / crosshair changes made anywhere else (Brightness window, tray, restore)
            // show up here at once.
            void OnBrightnessStateChanged()
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(SyncBrightnessUi);
            }
            ScreenBrightnessService.StateChanged += OnBrightnessStateChanged;

            w.KeyDown += (_, ke) =>
            {
                if (ke.Key == Avalonia.Input.Key.Escape && !ke.Handled)
                {
                    if (!string.IsNullOrEmpty(searchBox.Text))
                    {
                        ke.Handled = true;
                        searchBox.Text = string.Empty;
                        return;
                    }
                    ke.Handled = true;
                    w.Close();
                }
            };

            w.Closing += (senderClosing, args) =>
            {
                _activeSettingsWindow = null;
                DesktopOrganizerService.ProfilesChanged -= OnOrganizerProfilesChanged;
                ScreenBrightnessService.StateChanged -= OnBrightnessStateChanged;
                _currentConfig.SettingsWindowState = w.WindowState.ToString();
                if (w.WindowState == WindowState.Normal)
                {
                    _currentConfig.SettingsWindowX = w.Position.X;
                    _currentConfig.SettingsWindowY = w.Position.Y;
                    _currentConfig.SettingsWindowWidth = w.Bounds.Width;
                    _currentConfig.SettingsWindowHeight = w.Bounds.Height;
                }
                _currentConfig.LastActiveSettingsTab = activeTab;
                SaveConfig();
            };

            w.Content = rootGrid;
            w.Opened += (s, ev) => LoadStartupStateAsync(chk, startupStatus, v => suppressStartupEvent = v, (elev, wired) => { RefreshAdminButtonState(elev, wired); adminToggle.IsEnabled = true; });
            ShowDialogOrWindow(w);
        }

        /// <summary>ISSUE_12: fetches the startup state off the UI thread and fills the box in.</summary>
        private async void LoadStartupStateAsync(CheckBox chk, TextBlock startupStatus, Action<bool> setSuppress, Action<bool, bool>? updateAdminBtn = null)
        {
            try
            {
                var snapshot = await System.Threading.Tasks.Task.Run(StartupElevationService.LoadSnapshot);

                updateAdminBtn?.Invoke(snapshot.IsElevated, snapshot.AdminTaskInstalled);

                var status = StartupElevationService.DescribeStartup(snapshot);

                if (snapshot.IsUnknown)
                {
                    chk.IsEnabled = false;
                    chk.IsThreeState = true;
                    setSuppress(true);
                    chk.IsChecked = null;
                    setSuppress(false);
                    startupStatus.Text = status.Text;
                    startupStatus.Foreground = AppBrush(status.BrushKey);
                    return;
                }

                setSuppress(true);
                chk.IsThreeState = false;
                chk.IsChecked = snapshot.IsStartupOn;
                setSuppress(false);

                chk.IsEnabled = true;

                startupStatus.Text = status.Text;
                startupStatus.Foreground = AppBrush(status.BrushKey);
            }
            catch (Exception ex)
            {
                chk.IsEnabled = true;
                Program.LogDebug("Startup state query failed: " + ex);
                startupStatus.Text = "Couldn't read the Windows startup setting. Close and reopen Settings to try again.";
                startupStatus.Foreground = AppBrush("AppDangerBrush");
            }
        }

        /// <summary>
        /// ISSUE_7: leaving for an elevated (or de-elevated) restart used to call Environment.Exit(0)
        /// the instant the new process started. That is a hard kill: the window's closing handler
        /// never ran, so SaveConfig never ran, and every shortcut added or edited since the last save
        /// was gone when KeyPulse came back. It also exited even when the user dismissed the UAC
        /// prompt, because the failure was swallowed by an empty catch.
        /// </summary>
        private void RelaunchWithPrivilegeChange(Window settingsWindow, string arguments, TextBlock statusTxt)
        {
            try
            {
                SaveConfig();
                if (!ConfigStore.Flush(out var flushError)) throw new IOException(flushError);
            }
            catch (Exception ex)
            {
                Program.LogCrash("Could not save before changing privileges: " + ex);
                statusTxt.Text = "Settings couldn't be saved, so KeyPulse didn't restart. Free up disk space and try again.";
                statusTxt.Foreground = AppBrush("AppDangerBrush");
                return;
            }

            try { settingsWindow.Close(); } catch { }

            if (!StartupElevationService.TryStartPrivilegeRelaunch(arguments, out var startError))
            {
                Program.LogDebug("Privilege change was not started: " + startError);
                ShowActionMessage("KeyPulse", "Nothing was changed",
                    "KeyPulse is still running exactly as before. Windows did not allow the change to start ("
                    + startError + ").", false);
                return;
            }

            StartupElevationService.ReleaseForRelaunch();

            Environment.Exit(0);
        }

        /// <summary>ISSUE_24: everything a restore should be able to put back.</summary>
    }
}
