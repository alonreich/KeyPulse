using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace KeyPulse
{
    /// <summary>
    /// Crosshair settings. A zoomed preview stays on top; below it three tabs (Shape &amp; size, Colour, When &amp;
    /// where), one option per row with a plain-words "?" help, rarely used options under "More". Every change is
    /// saved through the <c>ScreenBrightnessService.SetCrosshair*</c> setters and shown for a few seconds at its
    /// real place on the gaming screen (<see cref="GamingCrosshairOverlay.Preview"/>). Single instance,
    /// independent window (no owner), remembers its position but never opens on top of the real crosshair.
    /// </summary>
    public sealed class CrosshairSettingsWindow : Window
    {
        private static CrosshairSettingsWindow? _instance;

        private bool _syncing;
        private ToggleSwitch _onSwitch = null!;
        private Border _fullscreenBanner = null!;
        private TextBlock _fullscreenText = null!;
        private readonly Image[] _previewImages = new Image[3];
        private TextBlock _zoomText = null!;
        private CrosshairColors _thumbColors;
        /// <summary>What the three preview pictures look like to automatic contrast.</summary>
        private static readonly uint[][] PreviewScenes =
        {
            new[] { 0xFF1F2937u }, new[] { 0xFFE5E7EBu }, new[] { 0xFFFDE047u, 0xFFB9C94Au, 0xFFA5CB78u }
        };
        private readonly List<(Border Tile, CrosshairStyle Style, Image Thumb, string Name)> _styleTiles = new();
        private Slider _sizeSlider = null!;
        private TextBlock _sizeValue = null!;
        /// <summary>Slider moves not saved yet. Saving waits for a short pause, so a drag never writes the settings file at every step.</summary>
        private readonly Dictionary<Slider, Action> _pendingSliders = new();
        private readonly DispatcherTimer _sliderTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private Slider _thicknessSlider = null!;
        private TextBlock _thicknessValue = null!;
        private Slider _gapSlider = null!;
        private TextBlock _gapValue = null!;
        private Slider _dotSlider = null!;
        private TextBlock _dotValue = null!;
        private readonly List<(Border Swatch, uint Color)> _coreSwatches = new();
        private readonly List<(Border Swatch, uint Color)> _edgeSwatches = new();
        private Border _edgeNoneSwatch = null!;
        private Slider _hueSlider = null!;
        private TextBox _hexBox = null!;
        /// <summary>The colour code KeyPulse put in the box; anything else there was typed by the user.</summary>
        private string _hexShown = string.Empty;
        private TextBlock _hexError = null!;
        private CheckBox _autoContrastCheck = null!;
        private ToggleSwitch _outlineSwitch = null!;
        private Slider _opacitySlider = null!;
        private TextBlock _opacityValue = null!;
        private RadioButton _positionScreenRadio = null!;
        private RadioButton _positionGameRadio = null!;
        private CheckBox _onlyInGamesCheck = null!;
        private StackPanel _gamesList = null!;
        private Button _addCurrentGameBtn = null!;
        private Control _thicknessRow = null!;
        private Control _gapRow = null!;
        private Control _dotRow = null!;
        private Control _gamesRow = null!;
        private TextBlock _gamesOffNote = null!;
        private TabControl _tabs = null!;

        /// <summary>Opens the window, or brings the open one to the front. Never owned, so closing whatever opened it does not close it.</summary>
        public static void Open(int? tab = null)
        {
            if (_instance == null)
            {
                _instance = new CrosshairSettingsWindow();
                _instance.Show();
            }
            else if (_instance.WindowState == WindowState.Minimized)
            {
                _instance.WindowState = WindowState.Normal;
            }
            if (tab is int index) _instance._tabs.SelectedIndex = index;
            _instance.Activate();
            _instance.Focus();
        }

        private CrosshairSettingsWindow()
        {
            Title = "KeyPulse — Crosshair settings";
            Width = 620;
            Height = 780;
            MinWidth = 540;
            MinHeight = 480;
            Background = Brush("AppSurfaceBrush", "#0B0F19");
            Icon = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow?.Icon;
            PlaceBesideTheCrosshair();

            Content = BuildUi();
            SyncFromSettings();

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && !e.Handled)
                {
                    e.Handled = true;
                    Close();
                }
            };
            _sliderTimer.Tick += (_, _) => CommitSliders();
            ScreenBrightnessService.StateChanged += OnStateChanged;
            GamingCrosshairOverlay.ExclusiveFullscreenChanged += OnStateChanged;
            GamingCrosshairOverlay.CandidateChanged += OnStateChanged;
            Closing += (_, _) =>
            {
                CommitSliders();
                if (WindowState != WindowState.Minimized)
                {
                    ScreenBrightnessService.SaveCrosshairWindowPlace(new(Position.X, Position.Y,
                        Bounds.Width > 0 ? Bounds.Width : Width, Bounds.Height > 0 ? Bounds.Height : Height,
                        WindowState == WindowState.Maximized, _tabs.SelectedIndex));
                }
            };
            Closed += (_, _) =>
            {
                ScreenBrightnessService.StateChanged -= OnStateChanged;
                GamingCrosshairOverlay.ExclusiveFullscreenChanged -= OnStateChanged;
                GamingCrosshairOverlay.CandidateChanged -= OnStateChanged;
                _instance = null;
            };
        }

        /// <summary>The last position, or the middle of the main screen, moved aside if that would cover the real crosshair.</summary>
        private void PlaceBesideTheCrosshair()
        {
            var place = ScreenBrightnessService.GetCrosshairWindowPlace();
            double x = place.X, y = place.Y;
            if (place.Width >= MinWidth) Width = place.Width;
            if (place.Height >= MinHeight) Height = place.Height;
            if (place.Maximized) WindowState = WindowState.Maximized;
            bool remembered = !double.IsNaN(x) && !double.IsNaN(y) && IsOnAScreen((int)x, (int)y);
            var screen = Screens.Primary;
            if (screen == null)
            {
                WindowStartupLocation = remembered ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
                if (remembered) Position = new PixelPoint((int)x, (int)y);
                return;
            }
            var work = screen.WorkingArea;
            Height = Math.Min(Height, Math.Max(MinHeight, work.Height / screen.Scaling - 50));
            int w = (int)(Width * screen.Scaling), h = (int)((Height + 32) * screen.Scaling); // 32: title bar
            int cx = screen.Bounds.X + screen.Bounds.Width / 2, cy = screen.Bounds.Y + screen.Bounds.Height / 2;
            int left = remembered ? (int)x : cx - w / 2, top = remembered ? (int)y : work.Y + (work.Height - h) / 2;
            var (px, py) = GamingCrosshair.BesideCentre(
                new GamingCrosshair.PixelRect(work.X, work.Y, work.Right, work.Bottom), cx, cy,
                new GamingCrosshair.PixelRect(left, top, left + w, top + h), clear: screen.Bounds.Height / 9);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(px, py);
        }

        private static bool IsOnAScreen(int x, int y)
        {
            try
            {
                return DesktopOrganizerService.GetMonitors().Any(m =>
                    x + 100 >= m.WorkRect.left && x <= m.WorkRect.right - 100 &&
                    y + 60 >= m.WorkRect.top && y <= m.WorkRect.bottom - 60);
            }
            catch
            {
                return false;
            }
        }

        private void OnStateChanged() => Dispatcher.UIThread.Post(SyncFromSettings);

        private static IBrush Brush(string key, string fallback) => ThemeBrushes.Get(key) ?? ScreenBrightnessOverlayWindow.AppBrush(key, fallback);

        // ---- Layout -----------------------------------------------------------------------------------

        private Control BuildUi()
        {
            var top = new StackPanel { Spacing = 10, Margin = new Thickness(20, 14, 20, 0) };

            // Header: title, the one big On/Off switch, Reset.
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var titleStack = new StackPanel { Spacing = 2 };
            titleStack.Children.Add(new TextBlock { Text = "Crosshair", Classes = { "SectionTitle" }, FontSize = 20 });
            titleStack.Children.Add(new TextBlock
            {
                Text = "Every change shows on your main screen for a few seconds, exactly as it will look in your game.",
                Classes = { "Muted" },
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap
            });
            header.Children.Add(titleStack);

            _onSwitch = new ToggleSwitch { OnContent = "On", OffContent = "Off", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
            Avalonia.Automation.AutomationProperties.SetName(_onSwitch, "Show the crosshair");
            ToolTip.SetTip(_onSwitch, "Shows or hides the crosshair. You can also do this from the tray menu: Gaming Mode > Crosshair.");
            _onSwitch.IsCheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                ScreenBrightnessService.SetCrosshairEnabled(_onSwitch.IsChecked == true);
            };
            Grid.SetColumn(_onSwitch, 1);
            header.Children.Add(_onSwitch);

            var resetBtn = new Button { Content = "Reset…", Classes = { "Secondary" }, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(resetBtn, "Puts shape, size, colours, position and Automatic colour back to the defaults. Your games list is kept. Asks first.");
            resetBtn.Click += async (_, _) =>
            {
                if (await ConfirmAsync("Reset the crosshair?", ScreenBrightnessService.CrosshairResetSummary, "Reset"))
                {
                    ScreenBrightnessService.ResetCrosshairToDefaults();
                }
            };
            Grid.SetColumn(resetBtn, 2);
            header.Children.Add(resetBtn);
            top.Children.Add(header);

            _fullscreenBanner = Banner(string.Empty, "Got it", GamingCrosshairOverlay.DismissExclusiveFullscreenTip, warning: true, out _fullscreenText);
            top.Children.Add(_fullscreenBanner);

            // Live preview on dark, light and busy backgrounds.
            var previewRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Height = 150 };
            var backgrounds = new IBrush[]
            {
                new SolidColorBrush(Color.Parse("#1F2937")),
                new SolidColorBrush(Color.Parse("#E5E7EB")),
                new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#16A34A"), 0),
                        new GradientStop(Color.Parse("#FDE047"), 0.45),
                        new GradientStop(Color.Parse("#0EA5E9"), 1)
                    }
                }
            };
            string[] bgNames = { "Dark scene", "Bright scene", "Busy scene" };
            for (int i = 0; i < 3; i++)
            {
                _previewImages[i] = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapInterpolationMode(_previewImages[i], BitmapInterpolationMode.None); // zoom shows the real pixels
                var cell = new Border
                {
                    Background = backgrounds[i],
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0),
                    ClipToBounds = true,
                    Child = _previewImages[i]
                };
                Avalonia.Automation.AutomationProperties.SetName(cell, "Preview on a " + bgNames[i].ToLowerInvariant());
                ToolTip.SetTip(cell, bgNames[i]);
                Grid.SetColumn(cell, i);
                previewRow.Children.Add(cell);
            }
            top.Children.Add(previewRow);
            var previewFooter = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            _zoomText = new TextBlock { Classes = { "Muted" }, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            previewFooter.Children.Add(_zoomText);
            var showBtn = new Button { Content = "Show on my screen", Classes = { "Secondary" }, Padding = new Thickness(10, 4), FontSize = 12 };
            ToolTip.SetTip(showBtn, "Shows the real crosshair in the middle of your main screen for 7 seconds.");
            showBtn.Click += (_, _) => { CommitSliders(); GamingCrosshairOverlay.Preview(); };
            Grid.SetColumn(showBtn, 1);
            previewFooter.Children.Add(showBtn);
            top.Children.Add(previewFooter);

            // Tab 1: shape and size
            var shapes = new Avalonia.Controls.Primitives.UniformGrid { Columns = GamingCrosshair.Styles.Length };
            foreach (var (style, name) in GamingCrosshair.Styles)
            {
                var captured = style;
                var thumb = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Width = 48, Height = 48 };
                var tile = MakeTile(thumb, name, () => ScreenBrightnessService.SetCrosshairStyle(captured));
                _styleTiles.Add((tile, style, thumb, name));
                shapes.Children.Add(tile);
            }

            var sizeBody = new StackPanel { Spacing = 2 };
            shapes.Margin = new Thickness(-3, 0, -3, 10);
            sizeBody.Children.Add(shapes);
            (_sizeSlider, _sizeValue) = PercentSlider(1, GamingCrosshair.DefaultSizePercent, ScreenBrightnessService.SetCrosshairSize);
            sizeBody.Children.Add(Row("Overall size", "How big the whole crosshair is. It grows with your screen resolution, so it looks the same at 1080p, 1440p or 4K.", SliderWithValue(_sizeSlider, _sizeValue)));
            (_thicknessSlider, _thicknessValue) = PercentSlider(1, GamingCrosshair.DefaultThickness, ScreenBrightnessService.SetCrosshairThickness);
            sizeBody.Children.Add(_thicknessRow = Row("Line thickness", "How thick the lines are. Thicker lines are easier to see; thinner lines hide less of the target. The Dot shape has no lines, so this is greyed out. A line cannot be thinner than one pixel of your screen, so the lowest values make it fainter instead.", SliderWithValue(_thicknessSlider, _thicknessValue)));
            (_gapSlider, _gapValue) = PercentSlider(1, GamingCrosshair.DefaultGap, ScreenBrightnessService.SetCrosshairGap);
            sizeBody.Children.Add(_gapRow = Row("Gap in the middle", "How much empty space there is between the centre and the lines, so you can still see what you aim at. The Dot shape has no lines, so this is greyed out.", SliderWithValue(_gapSlider, _gapValue)));
            (_dotSlider, _dotValue) = PercentSlider(1, GamingCrosshair.DefaultDotSize, ScreenBrightnessService.SetCrosshairDotSize);
            sizeBody.Children.Add(_dotRow = Row("Centre dot size", "How big the dot in the middle is, whatever the line thickness. At the lowest values it is about one pixel and gets fainter. The Classic cross has no dot, so this is greyed out.", SliderWithValue(_dotSlider, _dotValue)));

            _outlineSwitch = new ToggleSwitch { OnContent = "On", OffContent = "Off" };
            _outlineSwitch.IsCheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                ScreenBrightnessService.SetCrosshairOutline(_outlineSwitch.IsChecked == true);
            };
            (_opacitySlider, _opacityValue) = PercentSlider(GamingCrosshair.MinOpacity, GamingCrosshair.MaxOpacity, ScreenBrightnessService.SetCrosshairOpacity);
            sizeBody.Children.Add(More("More",
                Row("Black outline", "A thin black border around every line. It keeps the crosshair visible on bright backgrounds. Turn it off for a cleaner, thinner look.", _outlineSwitch),
                Row("Opacity", "How solid the crosshair is. 100% is fully solid; lower lets the game show through. The lowest is 10%, so it never disappears completely.", SliderWithValue(_opacitySlider, _opacityValue))));

            // Tab 2: colour
            var colourBody = new StackPanel { Spacing = 14 };
            _autoContrastCheck = new CheckBox { Content = "Always use the colour that stands out most" };
            _autoContrastCheck.IsCheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                ScreenBrightnessService.SetCrosshairAutoContrast(_autoContrastCheck.IsChecked == true);
            };
            colourBody.Children.Add(Row("Automatic colour", "KeyPulse keeps looking at the small area right behind the crosshair and softly fades to the colour that stands out most there, whatever is behind it. It can use colours you did not pick, including black with a white outline. It only reads the screen, never the game. Picking a colour yourself turns this off.", _autoContrastCheck));
            colourBody.Children.Add(Row("My colour", "The colour of the lines and the dot. Picking one turns automatic colour off. Bright colours that never appear in your game work best (green, magenta, cyan).",
                SwatchRow(_coreSwatches, null, hex => ScreenBrightnessService.SetCrosshairCoreColor(hex ?? GamingCrosshair.DefaultColor))));

            _hueSlider = new Slider { Minimum = 0, Maximum = 359, Width = 260, VerticalAlignment = VerticalAlignment.Center };
            _hueSlider.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Colors.Red, 0), new GradientStop(Colors.Yellow, 1 / 6.0), new GradientStop(Colors.Lime, 2 / 6.0),
                    new GradientStop(Colors.Cyan, 3 / 6.0), new GradientStop(Colors.Blue, 4 / 6.0), new GradientStop(Colors.Magenta, 5 / 6.0),
                    new GradientStop(Colors.Red, 1)
                }
            };
            Avalonia.Automation.AutomationProperties.SetName(_hueSlider, "Custom colour");
            _hueSlider.ValueChanged += (_, _) =>
            {
                if (_syncing) return;
                // Like the size sliders: the label and preview follow at once, the file is written after a short pause.
                string hex = GamingCrosshair.ToHex(GamingCrosshair.FromHue(_hueSlider.Value));
                _pendingSliders[_hueSlider] = () => ScreenBrightnessService.SetCrosshairCoreColor(hex);
                _sliderTimer.Stop();
                _sliderTimer.Start();
                _hexShown = hex;
                _hexBox.Text = hex;
                _hexError.IsVisible = false;
                RenderPreview();
                GamingCrosshairOverlay.Preview(CurrentLook() with { Enabled = true });
            };
            _hexBox = new TextBox { Width = 96, MaxLength = 7, PlaceholderText = "#39FF14", VerticalAlignment = VerticalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(_hexBox, "Colour code");
            _hexError = new TextBlock { Classes = { "ErrorText" }, FontSize = 11, IsVisible = false, Text = "Use a colour code like #39FF14." };
            void CommitHex()
            {
                // Only an edited code counts: just clicking through the box must not turn Automatic colour off.
                string typed = (_hexBox.Text ?? string.Empty).Trim();
                if (string.Equals(typed, _hexShown, StringComparison.OrdinalIgnoreCase))
                {
                    _hexError.IsVisible = false;
                    return;
                }
                bool ok = GamingCrosshair.IsValidHex(typed);
                _hexError.IsVisible = !ok;
                if (!ok) return;
                _pendingSliders.Remove(_hueSlider);
                _hexShown = GamingCrosshair.ToHex(GamingCrosshair.ParseColor(typed));
                _hexBox.Text = _hexShown;
                ScreenBrightnessService.SetCrosshairCoreColor(_hexShown);
            }
            _hexBox.LostFocus += (_, _) => CommitHex();
            _hexBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; CommitHex(); } };
            var customRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            customRow.Children.Add(_hueSlider);
            customRow.Children.Add(_hexBox);
            var customStack = new StackPanel { Spacing = 4 };
            customStack.Children.Add(customRow);
            customStack.Children.Add(_hexError);
            colourBody.Children.Add(More("More",
                Row("Custom colour", "Slide to pick any colour, or type a colour code such as #39FF14.", customStack),
                Row("Edge colour", "A second colour drawn around the main colour, just inside the black outline. Two colours stay visible on any background. Choose None for a single colour.",
                    SwatchRow(_edgeSwatches, "None", hex => ScreenBrightnessService.SetCrosshairEdgeColor(hex)))));

            // Tab 3: when and where
            var whereBody = new StackPanel { Spacing = 14 };
            _positionScreenRadio = new RadioButton { GroupName = "CrosshairPosition", Content = "Centre of the main screen (recommended)" };
            _positionGameRadio = new RadioButton { GroupName = "CrosshairPosition", Content = "Centre of the game window" };
            _positionScreenRadio.IsCheckedChanged += (_, _) => { if (!_syncing && _positionScreenRadio.IsChecked == true) ScreenBrightnessService.SetCrosshairPosition(GamingCrosshair.PositionScreen); };
            _positionGameRadio.IsCheckedChanged += (_, _) => { if (!_syncing && _positionGameRadio.IsChecked == true) ScreenBrightnessService.SetCrosshairPosition(GamingCrosshair.PositionGame); };
            var posStack = new StackPanel { Spacing = 4 };
            posStack.Children.Add(_positionScreenRadio);
            posStack.Children.Add(_positionGameRadio);

            _onlyInGamesCheck = new CheckBox { Content = "Only while one of my games is in front" };
            _onlyInGamesCheck.IsCheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                ScreenBrightnessService.SetCrosshairOnlyInGames(_onlyInGamesCheck.IsChecked == true);
            };
            whereBody.Children.Add(Row("When", "On: the crosshair hides as soon as you switch away from your game. Off: it stays on screen everywhere while it is turned on. While you change settings it always shows for a few seconds.", _onlyInGamesCheck));

            _gamesList = new StackPanel { Spacing = 4 };
            var gameButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            _addCurrentGameBtn = new Button { Classes = { "Secondary" } };
            _addCurrentGameBtn.Click += (_, _) =>
            {
                var candidate = GamingCrosshairOverlay.LastGameCandidate;
                if (candidate != null) ScreenBrightnessService.AddCrosshairGame(candidate);
            };
            var browseBtn = new Button { Content = "Browse for a game…", Classes = { "Secondary" } };
            ToolTip.SetTip(browseBtn, "Pick the game's .exe file, for example FortniteClient-Win64-Shipping.exe.");
            browseBtn.Click += async (_, _) =>
            {
                var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Choose the game's program file",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Programs") { Patterns = new[] { "*.exe" } } }
                });
                if (files != null && files.Count > 0) ScreenBrightnessService.AddCrosshairGame(files[0].Name);
            };
            gameButtons.Children.Add(_addCurrentGameBtn);
            gameButtons.Children.Add(browseBtn);
            var gamesStack = new StackPanel { Spacing = 6 };
            _gamesOffNote = new TextBlock { Text = "Not used right now: turn on \"Only while one of my games is in front\" first. You can still edit the list.", Classes = { "Muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            gamesStack.Children.Add(_gamesOffNote);
            gamesStack.Children.Add(_gamesList);
            gamesStack.Children.Add(gameButtons);
            whereBody.Children.Add(_gamesRow = Row("My games", "Games the crosshair knows about. Open a game, switch back here, and click \"Add\" — or browse for its .exe file.", gamesStack));
            whereBody.Children.Add(More("More",
                Row("Position", "The crosshair is always on your main screen (Windows' primary display), never between two screens. \"Game window\" helps when a game runs in a smaller window: the crosshair follows the window's centre while the whole window is on the main screen.", posStack)));

            // Fullscreen help (question 51): honest about what Windows allows.
            whereBody.Children.Add(More("Crosshair not showing in your game?", new TextBlock
            {
                Text = "Set your game's display mode to \"Windowed Fullscreen\" (also called Borderless). In exclusive \"Fullscreen\" the game takes over the screen and Windows draws nothing on top of it — not this crosshair, not any other overlay — and the only way around that is hooking into the game, which anti-cheat systems (such as Fortnite's) can ban you for. KeyPulse never does that.\n\n" +
                       "On Windows 10 and 11, Windowed Fullscreen runs about as fast as exclusive Fullscreen for most games. On Windows 11, also turn on Settings > System > Display > Graphics > \"Optimizations for windowed games\". Fortnite: Settings > Video > Window Mode > Windowed Fullscreen.\n\n" +
                       "Need a crosshair in exclusive Fullscreen anyway? Many gaming monitors have one built in (look for \"Crosshair\" or \"Game Plus\" in the monitor's own menu). It works in every mode because the monitor draws it.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Foreground = Brush("AppTextMutedBrush", "#94A3B8")
            }));

            var tabs = _tabs = new TabControl { Margin = new Thickness(8, 4, 8, 8), Padding = new Thickness(0) };
            tabs.Items.Add(Tab("Shape & size", sizeBody));
            tabs.Items.Add(Tab("Colour", colourBody));
            tabs.Items.Add(Tab("When & where", whereBody));

            var root = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(tabs);
            tabs.SelectedIndex = Math.Clamp(ScreenBrightnessService.GetCrosshairWindowPlace().Tab, 0, tabs.Items.Count - 1);
            return root;
        }

        private static TabItem Tab(string title, Control body) => new()
        {
            Header = title,
            FontSize = 15,
            MinHeight = 40,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = new Border { Padding = new Thickness(12, 12, 16, 16), Child = body }
            }
        };

        /// <summary>Closed by default: options most people never need.</summary>
        private static Expander More(string title, params Control[] rows)
        {
            var stack = new StackPanel { Spacing = 14 };
            foreach (var row in rows) stack.Children.Add(row);
            var expander = new Expander { Header = title, Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
            return ThemeBrushes.StyleExpander(expander);
        }

        /// <summary>One option per row: label + "?" help on the left, the control on the right.</summary>
        private static Control Row(string label, string help, Control control)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("142,*") };
            var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 8, 4) };
            // Level with a one-line control, at the top of a taller one (lists, swatches).
            bool oneLine = control is CheckBox or ToggleSwitch or StackPanel { Orientation: Orientation.Horizontal };
            labelRow.VerticalAlignment = oneLine ? VerticalAlignment.Center : VerticalAlignment.Top;
            labelRow.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 116, VerticalAlignment = VerticalAlignment.Center });
            var badge = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = Brush("AppBorderBrush", "#334155"),
                Focusable = true,
                Cursor = new Cursor(StandardCursorType.Help),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "?", FontSize = 10.5, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            badge.Classes.Add("FocusRing");
            badge.Classes.Add("HelpBadge");
            ToolTip.SetTip(badge, help);
            Avalonia.Automation.AutomationProperties.SetName(badge, "Help: " + help);
            labelRow.Children.Add(badge);
            grid.Children.Add(labelRow);
            Avalonia.Automation.AutomationProperties.SetName(control, label);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            return grid;
        }

        /// <summary>A slider up to 100 % in 1 % steps. Moving it updates the label and the preview at once; the setting is saved after a short pause.</summary>
        private (Slider, TextBlock) PercentSlider(int min, int defaultPercent, Action<int> commit)
        {
            var slider = new Slider
            {
                Minimum = min,
                Maximum = 100,
                Value = min,
                TickFrequency = 1,
                SmallChange = 1,
                LargeChange = 10,
                IsSnapToTickEnabled = true,
                TickPlacement = Avalonia.Controls.TickPlacement.None,
                Width = 260,
                VerticalAlignment = VerticalAlignment.Center
            };
            string Label(int v) => v + (v == defaultPercent ? "% (default)" : "%");
            var value = new TextBlock { Text = Label(min), MinWidth = 90, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            slider.ValueChanged += (_, _) =>
            {
                int v = Percent(slider);
                value.Text = Label(v);
                if (_syncing) return;
                _pendingSliders[slider] = () => commit(v);
                _sliderTimer.Stop();
                _sliderTimer.Start();
                RenderPreview();
                GamingCrosshairOverlay.Preview(CurrentLook() with { Enabled = true });
            };
            return (slider, value);
        }

        private static int Percent(Slider slider) => (int)Math.Round(slider.Value);

        /// <summary>Saves slider moves that are still waiting for their pause (app exit).</summary>
        internal static void CommitPendingSliders() => _instance?.CommitSliders();

        private void CommitSliders()
        {
            _sliderTimer.Stop();
            if (_pendingSliders.Count == 0) return;
            var commits = _pendingSliders.Values.ToArray();
            _pendingSliders.Clear();
            foreach (var commit in commits) commit();
            GamingCrosshairOverlay.Preview(); // from now on the saved look, not the one from the drag
        }

        /// <summary>Sets a slider from the stored value, unless the user is moving it right now.</summary>
        private void SyncSlider(Slider slider, int value)
        {
            if (!_pendingSliders.ContainsKey(slider)) slider.Value = value;
        }

        private static Control SliderWithValue(Slider slider, TextBlock value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            row.Children.Add(slider);
            row.Children.Add(value);
            return row;
        }

        /// <summary>A row of colour swatches (with an optional first "None" swatch). Selection is shown with a ring AND announced as "selected".</summary>
        private Control SwatchRow(List<(Border Swatch, uint Color)> into, string? noneLabel, Action<string?> pick)
        {
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            if (noneLabel != null)
            {
                _edgeNoneSwatch = MakeSwatch(null, noneLabel, () => pick(null));
                wrap.Children.Add(_edgeNoneSwatch);
            }
            foreach (var (name, hex) in GamingCrosshair.Swatches)
            {
                uint color = GamingCrosshair.ParseColor(hex);
                var captured = hex;
                var sw = MakeSwatch(color, name, () => pick(captured));
                into.Add((sw, color));
                wrap.Children.Add(sw);
            }
            return wrap;
        }

        /// <summary>A picture with its name below. Selection is shown with a frame AND announced as "selected".</summary>
        private static Border MakeTile(Control picture, string name, Action pick)
        {
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#1F2937")), CornerRadius = new CornerRadius(6), Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center, Child = picture });
            stack.Children.Add(new TextBlock { Text = name, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            return Selectable(new Border
            {
                Padding = new Thickness(4, 8),
                Margin = new Thickness(3, 0),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(2),
                Background = Brushes.Transparent,
                Child = stack
            }, name, pick);
        }

        private Border MakeSwatch(uint? color, string name, Action pick)
        {
            var inner = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                BorderBrush = new SolidColorBrush(Color.Parse("#64748B")),
                BorderThickness = new Thickness(1),
                Background = color is uint c ? new SolidColorBrush(Color.FromUInt32(c)) : Brushes.Transparent,
                Child = color == null ? new TextBlock { Text = "✕", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null
            };
            var outer = new Border
            {
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 2, 4),
                CornerRadius = new CornerRadius(15),
                BorderThickness = new Thickness(2),
                Child = inner
            };
            return Selectable(outer, name, pick);
        }

        /// <summary>Makes a border behave like a radio button: mouse, Enter / Space, focus ring, screen reader.</summary>
        private static Border Selectable(Border outer, string name, Action pick)
        {
            outer.BorderBrush = Brushes.Transparent;
            outer.Focusable = true;
            outer.Cursor = new Cursor(StandardCursorType.Hand);
            outer.Classes.Add("FocusRing");
            ToolTip.SetTip(outer, name);
            Avalonia.Automation.AutomationProperties.SetName(outer, name);
            Avalonia.Automation.AutomationProperties.SetControlTypeOverride(outer, Avalonia.Automation.Peers.AutomationControlType.RadioButton);
            outer.PointerPressed += (_, _) => pick();
            outer.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Space)
                {
                    e.Handled = true;
                    pick();
                }
            };
            return outer;
        }

        private static void MarkSwatch(Border swatch, bool selected, string name)
        {
            swatch.BorderBrush = selected ? Brush("AppAccentBrush", "#3B82F6") : Brushes.Transparent;
            Avalonia.Automation.AutomationProperties.SetItemStatus(swatch, selected ? "selected" : string.Empty);
            Avalonia.Automation.AutomationProperties.SetName(swatch, selected ? name + " (selected)" : name);
        }

        private Border Banner(string text, string buttonText, Action onClick, bool warning, out TextBlock textBlock)
        {
            textBlock = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            grid.Children.Add(new TextBlock { Text = "⚠", FontSize = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(textBlock, 1);
            grid.Children.Add(textBlock);
            var btn = new Button { Content = buttonText, Classes = { "Secondary" }, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            btn.Click += (_, _) => onClick();
            Grid.SetColumn(btn, 2);
            grid.Children.Add(btn);
            return new Border
            {
                Background = Brush("AppPanelRaisedBrush", "#1E293B"),
                BorderBrush = Brush(warning ? "AppWarningBrush" : "AppBorderBrush", "#F59E0B"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10),
                IsVisible = false,
                Child = grid
            };
        }

        private System.Threading.Tasks.Task<bool> ConfirmAsync(string title, string message, string okText) =>
            ConfirmDialog.ShowAsync(this, title, message, okText);

        // ---- State -> controls ------------------------------------------------------------------------

        private void SyncFromSettings()
        {
            var s = ScreenBrightnessService.GetCrosshairSettings();
            _syncing = true;
            try
            {
                _onSwitch.IsChecked = s.Enabled;

                var fs = GamingCrosshairOverlay.ExclusiveFullscreenGame;
                _fullscreenBanner.IsVisible = fs != null;
                if (fs != null)
                {
                    _fullscreenText.Text = System.IO.Path.GetFileNameWithoutExtension(fs) +
                        " is running in exclusive Fullscreen, so Windows cannot draw the crosshair over it. " +
                        "In the game's video settings, set Window Mode to \"Windowed Fullscreen\" (Borderless). See When & where > \"Crosshair not showing in your game?\".";
                }

                foreach (var (tile, style, _, name) in _styleTiles) MarkSwatch(tile, style == s.Style, name);

                SyncSlider(_sizeSlider, s.Size);
                SyncSlider(_thicknessSlider, s.Thickness);
                SyncSlider(_gapSlider, s.Gap);
                SyncSlider(_dotSlider, s.DotSize);
                SyncSlider(_opacitySlider, s.Opacity);

                foreach (var (sw, color) in _coreSwatches)
                    MarkSwatch(sw, color == s.Colors.Core, ToolTip.GetTip(sw) as string ?? string.Empty);
                MarkSwatch(_edgeNoneSwatch, !s.Colors.HasEdge, "None");
                foreach (var (sw, color) in _edgeSwatches)
                    MarkSwatch(sw, s.Colors.HasEdge && color == s.Colors.Edge, ToolTip.GetTip(sw) as string ?? string.Empty);
                if (!_pendingSliders.ContainsKey(_hueSlider))
                {
                    // The slider starts at the current colour. White, grey and black have no place on it.
                    if (GamingCrosshair.ToHue(s.Colors.Core) is double hue) _hueSlider.Value = Math.Min(hue, _hueSlider.Maximum);
                }
                if (!_pendingSliders.ContainsKey(_hueSlider) && (!_hexBox.IsFocused || _hexBox.Text == _hexShown))
                {
                    _hexShown = GamingCrosshair.ToHex(s.Colors.Core);
                    _hexBox.Text = _hexShown;
                    _hexError.IsVisible = false;
                }

                _autoContrastCheck.IsChecked = s.AutoContrast;
                _outlineSwitch.IsChecked = s.Outline;

                _positionScreenRadio.IsChecked = s.Position == GamingCrosshair.PositionScreen;
                _positionGameRadio.IsChecked = s.Position == GamingCrosshair.PositionGame;
                _onlyInGamesCheck.IsChecked = s.OnlyInGames;

                // Options that change nothing right now are greyed out, so it is clear why nothing happens.
                bool hasLines = s.Style != CrosshairStyle.Dot;
                SetUsed(_thicknessRow, hasLines);
                SetUsed(_gapRow, hasLines);
                SetUsed(_dotRow, s.Style != CrosshairStyle.ClassicCross);
                _gamesOffNote.IsVisible = !s.OnlyInGames;
                _gamesRow.Opacity = s.OnlyInGames ? 1.0 : 0.6;

                _gamesList.Children.Clear();
                if (s.Games.Count == 0)
                {
                    _gamesList.Children.Add(new TextBlock { Text = "No games yet.", Classes = { "Muted" }, FontSize = 12 });
                }
                foreach (var game in s.Games)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                    row.Children.Add(new TextBlock { Text = System.IO.Path.GetFileNameWithoutExtension(game), VerticalAlignment = VerticalAlignment.Center, MinWidth = 200 });
                    var remove = new Button { Content = "Remove", Classes = { "Secondary" }, Padding = new Thickness(10, 3), FontSize = 11.5 };
                    var captured = game;
                    remove.Click += (_, _) => ScreenBrightnessService.RemoveCrosshairGame(captured);
                    Avalonia.Automation.AutomationProperties.SetName(remove, "Remove " + System.IO.Path.GetFileNameWithoutExtension(game));
                    row.Children.Add(remove);
                    _gamesList.Children.Add(row);
                }
                var candidate = GamingCrosshairOverlay.LastGameCandidate;
                bool canAdd = candidate != null && !GamingCrosshair.IsListedGame(candidate, s.Games);
                _addCurrentGameBtn.IsVisible = canAdd;
                _addCurrentGameBtn.Content = canAdd ? "Add " + System.IO.Path.GetFileNameWithoutExtension(candidate) : string.Empty;

                RenderPreview();
            }
            finally
            {
                _syncing = false;
            }
        }

        /// <summary>Greys out a row's control; its label and "?" help stay usable.</summary>
        private static void SetUsed(Control row, bool used)
        {
            row.Opacity = used ? 1.0 : 0.5;
            if (row is Grid grid && grid.Children[^1] is Control control) control.IsEnabled = used;
        }

        /// <summary>The stored look with the sliders as they are now (also during a drag).</summary>
        private ScreenBrightnessService.CrosshairSettings CurrentLook()
        {
            var s = ScreenBrightnessService.GetCrosshairSettings();
            if (_pendingSliders.ContainsKey(_hueSlider))
                s = s with { AutoContrast = false, Colors = s.Colors with { Core = GamingCrosshair.FromHue(_hueSlider.Value) } };
            return s with
            {
                Size = Percent(_sizeSlider),
                DotSize = Percent(_dotSlider),
                Thickness = Percent(_thicknessSlider),
                Gap = Percent(_gapSlider),
                Opacity = Percent(_opacitySlider)
            };
        }

        private void RenderPreview()
        {
            var s = CurrentLook();
            if (_thumbColors != s.Colors)
            {
                // Shape pictures keep the standard size and thickness, so they stay easy to recognise.
                _thumbColors = s.Colors;
                foreach (var (_, style, thumb, _) in _styleTiles) thumb.Source = ToBitmap(GamingCrosshair.Render(style, s.Colors, 2.0));
            }

            double unit = GamingCrosshair.UnitFor(1080, s.Size);
            int zoom = 1;
            for (int i = 0; i < _previewImages.Length; i++)
            {
                var colors = s.AutoContrast ? CrosshairContrast.Best(s.Colors, PreviewScenes[i]) : s.Colors;
                var bmp = GamingCrosshair.Render(s.Style, colors, unit, s.DotSize, s.Thickness, s.Gap, s.Outline, s.Opacity);
                zoom = Math.Clamp(140 / bmp.Size, 1, 4);
                _previewImages[i].Source = ToBitmap(bmp);
                _previewImages[i].Width = _previewImages[i].Height = bmp.Size * zoom;
            }
            _zoomText.Text = zoom == 1 ? "Real size on a 1080p screen." : "Zoomed in " + zoom + "x, so you can see the details.";
        }

        private static unsafe WriteableBitmap ToBitmap(CrosshairBitmap bmp)
        {
            fixed (uint* p = bmp.Pixels)
            {
                return new WriteableBitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul, (IntPtr)p,
                    new PixelSize(bmp.Size, bmp.Size), new Vector(96, 96), bmp.Size * 4);
            }
        }
    }
}
