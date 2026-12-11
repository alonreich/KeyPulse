using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KeyPulse
{
    public sealed partial class ScreenBrightnessWindow : Window
    {
        private static ScreenBrightnessWindow? _instance;
        private readonly ScreenContainerView[] _containers = new ScreenContainerView[ScreenBrightnessService.MaxScreens];
        private Grid _containersGrid = null!;
        private StackPanel _profilesStack = null!;
        private TextBlock _statusText = null!;
        private CheckBox _globalLockCheck = null!;
        private bool _suppressGlobalLockEvent;
        private CheckBox _lockDifferentialCheck = null!;
        private bool _suppressDifferentialCheckEvent;
        private Border? _masterBar;
        private Slider? _masterSlider;
        private Button? _masterMinusBtn;
        private Button? _masterPlusBtn;
        private TextBlock? _masterValueText;
        private int _lastMasterValue = 50;
        private bool _suppressMasterEvents;
        private bool _isUserDraggingMaster;
        private List<(int SlotIndex, int Brightness, int Contrast, bool LockRatio, int VirtualBrightness, int VirtualContrast)> _masterDragBaselines = new();
        private double _masterDragStartValue;
        private int _brickWallUp;
        private int _brickWallDown;
        private bool _hasHitBrickWallUp;
        private bool _hasHitBrickWallDown;
        private bool _breakthroughUp;
        private bool _breakthroughDown;
        private int _lastPushedMasterValue = -1;
        private string _lastRenderedScreenConfig = string.Empty;
        private StackPanel? _directHotkeysStack;
        private readonly Dictionary<string, TextBox> _directHotkeyBoxes = new();
        private TextBlock? _takenHotkeysText;
        private TabControl _tabs = null!;
        private StackPanel _gapGroup = null!;
        private Button _undoBtn = null!;
        private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(8) };
        private Action? _undoAction;
        private readonly DispatcherTimer _trayRefreshTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
        private int _initialTab;
        private CancellationTokenSource? _liveReadCts;

        public ScreenBrightnessWindow()
        {
            Title = "KeyPulse — Brightness settings";
            MinWidth = 780;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ScreenBrightnessOverlayWindow.AppBrush("AppSurfaceBrush", "#0B0F19");
            Focusable = true;

            ApplySavedWindowGeometry();
            BuildUi();

            PointerPressed += OnWindowPointerPressed;
            AddHandler(PointerPressedEvent, OnListInteractionPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(PointerReleasedEvent, (_, _) => OnListInteractionEnded(clearPressedSlider: true), RoutingStrategies.Tunnel, handledEventsToo: true);
            AddHandler(LostFocusEvent, (_, _) => OnListInteractionEnded(clearPressedSlider: false), RoutingStrategies.Bubble, handledEventsToo: true);
            Deactivated += (_, _) => OnListInteractionEnded(clearPressedSlider: true);
            KeyDown += OnWindowKeyDown;
            Opened += OnWindowOpened;
            Closing += (_, _) =>
            {
                SaveWindowGeometry();
                ScreenBrightnessService.FlushConfig();
            };
            Closed += OnWindowClosed;
            ScreenBrightnessService.StateChanged += OnServiceStateChanged;
        }

        private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.Source is Visual v)
            {
                for (int i = 0; i < _containers.Length; i++)
                {
                    var c = _containers[i];
                    if (c?.InlineRenameBox != null && c.InlineRenameBox.IsVisible)
                    {
                        if (!ReferenceEquals(v, c.InlineRenameBox) && !ScreenBrightnessOverlayWindow.IsVisualInside(v, c.InlineRenameBox))
                        {
                            c.CommitPendingRename?.Invoke();
                            Focus();
                        }
                    }
                }
            }
        }

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                Close();
            }
        }

        private void ApplySavedWindowGeometry()
        {
            try
            {
                var appCfg = ConfigStore.Load(out _, out _);
                Width = (!double.IsNaN(appCfg.ScreenBrightnessWindowWidth) && appCfg.ScreenBrightnessWindowWidth >= MinWidth)
                    ? appCfg.ScreenBrightnessWindowWidth : 920;
                Height = (!double.IsNaN(appCfg.ScreenBrightnessWindowHeight) && appCfg.ScreenBrightnessWindowHeight >= MinHeight)
                    ? appCfg.ScreenBrightnessWindowHeight : 750;

                _initialTab = appCfg.ScreenBrightnessWindowTab;
                if (appCfg.ScreenBrightnessWindowState == "Maximized") WindowState = WindowState.Maximized;

                if (!double.IsNaN(appCfg.ScreenBrightnessWindowX) && !double.IsNaN(appCfg.ScreenBrightnessWindowY))
                {
                    var x = (int)appCfg.ScreenBrightnessWindowX;
                    var y = (int)appCfg.ScreenBrightnessWindowY;
                    var monitors = DesktopOrganizerService.GetMonitors();
                    bool onScreen = monitors.Any(m =>
                        x + 100 >= m.WorkRect.left && x <= m.WorkRect.right - 100 &&
                        y + 60 >= m.WorkRect.top && y <= m.WorkRect.bottom - 60);
                    if (onScreen)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual;
                        Position = new PixelPoint(x, y);
                    }
                }
            }
            catch
            {
                Width = 920;
                Height = 750;
            }
        }

        private void SaveWindowGeometry()
        {
            try
            {
                // A maximized window keeps the normal size it had before; a minimized one keeps everything.
                var state = WindowState;
                int tab = _tabs.SelectedIndex;
                var x = Position.X;
                var y = Position.Y;
                var w = Bounds.Width > 0 ? Bounds.Width : Width;
                var h = Bounds.Height > 0 ? Bounds.Height : Height;
                ConfigStore.TryUpdate(cfg =>
                {
                    cfg.ScreenBrightnessWindowTab = Math.Max(0, tab);
                    if (state != WindowState.Minimized) cfg.ScreenBrightnessWindowState = state == WindowState.Maximized ? "Maximized" : "Normal";
                    if (state != WindowState.Normal) return;
                    cfg.ScreenBrightnessWindowX = x;
                    cfg.ScreenBrightnessWindowY = y;
                    cfg.ScreenBrightnessWindowWidth = w;
                    cfg.ScreenBrightnessWindowHeight = h;
                }, out _);
            }
            catch { }
        }

        private static Border CreateHelpBadge(string tooltipText)
        {
            var badge = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppPanelRaisedBrush", "#1E293B"),
                BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderBrush", "#334155"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Width = 24,
                Height = 24,
                Focusable = true,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Help),
                Child = new TextBlock
                {
                    Text = "?",
                    FontSize = 11,
                    FontWeight = FontWeight.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
                }
            };
            badge.Classes.Add("FocusRing");
            badge.Classes.Add("HelpBadge");
            ToolTip.SetTip(badge, tooltipText);
            Avalonia.Automation.AutomationProperties.SetName(badge, "Help: " + tooltipText);
            return badge;
        }

        /// <summary>The tabs, in order. The index is also what is remembered as the last open tab.</summary>
        internal enum Section { Screens, Presets, Shortcuts, Advanced }

        public static void OpenWindow(Window? owner = null) => OpenWindow(owner, null);

        internal static void OpenWindow(Window? owner, Section? section)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                // Asks the safety question only the first time ever.
                if (!await ScreenBrightnessService.EnsureEnabledAsync(owner)) return;

                if (_instance == null)
                {
                    _instance = new ScreenBrightnessWindow();
                    if (owner != null && owner.IsVisible) _instance.Show(owner);
                    else _instance.Show();
                }
                else
                {
                    if (_instance.WindowState == WindowState.Minimized) _instance.WindowState = WindowState.Normal;
                    _instance.Activate();
                    _instance.Focus();
                }
                if (section is Section s) _instance._tabs.SelectedIndex = (int)s;
            });
        }

        private static ScrollViewer TabPage(params Control[] children)
        {
            var stack = new StackPanel { Spacing = 14, Margin = new Thickness(0, 12, 14, 4) };
            foreach (var child in children) stack.Children.Add(child);
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };
        }

        private static StackPanel WithHelp(Control control, string help) => new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { control, CreateHelpBadge(help) }
        };

        internal const string ContrastFollowsHelp = "On: one slider moves brightness and contrast together, on every screen. Off: each screen gets its own contrast slider. Each screen also has this option for just that screen.";
        private const string KeepGapHelp = "On: the All screens slider and the Brighter / Darker keys move every screen together and keep the difference between them (for example Screen A stays 15% brighter than Screen B). The difference shrinks at 0% and 100%. Off: the keys change only the screen under the mouse.";

        private void BuildUi()
        {
            var cfg = ScreenBrightnessService.LoadConfig();

            var rootGrid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                Margin = new Thickness(20, 16)
            };

            var headerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 16,
                Margin = new Thickness(0, 0, 0, 8)
            };

            var titleStack = new StackPanel
            {
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(new TextBlock
            {
                Text = "Brightness settings",
                FontSize = 18.5,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var trayOverlayBtn = new Button
            {
                Content = "Open brightness slider",
                Classes = { "Secondary" },
                Padding = new Thickness(10, 5),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(trayOverlayBtn, "Opens the small brightness slider next to the clock.");
            trayOverlayBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                ScreenBrightnessOverlayWindow.ShowOverlay();
            };
            Grid.SetColumn(trayOverlayBtn, 1);
            headerGrid.Children.Add(trayOverlayBtn);

            _takenHotkeysText = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppDangerBrush", "#F87171")
            };
            UpdateTakenHotkeysText();
            rootGrid.Children.Add(new StackPanel { Children = { headerGrid, _takenHotkeysText } });

            var globalBar = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppPanelBrush", "#111827"),
                BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderBrush", "#1F2937"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10)
            };

            var globalLockRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 16,
                VerticalAlignment = VerticalAlignment.Center
            };

            _globalLockCheck = new CheckBox
            {
                Content = "Contrast follows brightness",
                IsChecked = cfg.GlobalLockBrightnessContrast,
                FontWeight = FontWeight.SemiBold,
                FontSize = 12.5
            };
            ToolTip.SetTip(_globalLockCheck, ContrastFollowsHelp);
            _globalLockCheck.IsCheckedChanged += OnGlobalLockChanged;
            globalLockRow.Children.Add(WithHelp(_globalLockCheck, ContrastFollowsHelp));

            _lockDifferentialCheck = new CheckBox
            {
                Content = "Keep the gap between screens",
                IsChecked = cfg.LockMonitorDifferential,
                FontWeight = FontWeight.SemiBold,
                FontSize = 12.5
            };
            ToolTip.SetTip(_lockDifferentialCheck, KeepGapHelp);
            _lockDifferentialCheck.IsCheckedChanged += (s, e) =>
            {
                if (_suppressDifferentialCheckEvent) return;
                var currentCfg = ScreenBrightnessService.LoadConfig();
                currentCfg.LockMonitorDifferential = _lockDifferentialCheck.IsChecked == true;
                ScreenBrightnessService.SaveConfig(currentCfg);
                SetStatus(currentCfg.LockMonitorDifferential
                    ? "Keeping the gap between screens."
                    : "Not keeping the gap: Brighter / Darker change only the screen under the mouse.", true);
            };
            _gapGroup = WithHelp(_lockDifferentialCheck, KeepGapHelp);
            globalLockRow.Children.Add(_gapGroup);
            globalBar.Child = globalLockRow;

            _masterBar = new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(ScreenBrightnessOverlayWindow.AppColor("AppMasterBarStartBrush", "#1E293B"), 0.0),
                        new GradientStop(ScreenBrightnessOverlayWindow.AppColor("AppMasterBarEndBrush", "#0F2942"), 1.0)
                    }
                },
                BorderBrush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.Parse("#38BDF8"), 0.0),
                        new GradientStop(Color.Parse("#818CF8"), 1.0)
                    }
                },
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10),
                Margin = new Thickness(0, 0, 0, 2),
                IsVisible = false
            };

            var masterGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"),
                ColumnSpacing = 10
            };

            var masterLabel = new TextBlock
            {
                Text = "All screens",
                FontSize = 12.5,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppAccentBrush", "#38BDF8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(masterLabel, 1);
            masterGrid.Children.Add(masterLabel);

            var initialDelta = ScreenBrightnessService.LoadConfig().StepDelta;
            if (initialDelta <= 0) initialDelta = 5;

            _masterMinusBtn = new Button
            {
                Content = "−",
                Classes = { "Secondary" },
                Width = 32,
                Height = 30,
                Padding = new Thickness(0),
                FontSize = 16,
                FontWeight = FontWeight.Bold,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            _masterMinusBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                var curDelta = ScreenBrightnessService.LoadConfig().StepDelta;
                if (curDelta <= 0) curDelta = 5;
                ScreenBrightnessService.RequestMasterLevelChange(-curDelta);
            };
            Grid.SetColumn(_masterMinusBtn, 2);
            masterGrid.Children.Add(_masterMinusBtn);

            _masterSlider = new Slider
            {
                Orientation = Orientation.Horizontal,
                Minimum = 0,
                Maximum = 100,
                Value = 50,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(_masterSlider, "Moves every screen together and keeps the differences between them.");
            Avalonia.Automation.AutomationProperties.SetName(_masterSlider, "Brightness, all screens");
            _masterSlider.AddHandler(InputElement.PointerPressedEvent, (_, _) =>
            {
                _isUserDraggingMaster = true;
                // Focus Mode: linked screens snap to the main screen before the drag baselines are read.
                ScreenBrightnessService.PrepareForMainScreenAdjustment();
                // After sleep / sign-in the stored virtual levels can be stale or all past a limit, which
                // made the master slider do nothing until a single-screen slider re-anchored them.
                ScreenBrightnessService.NormalizeVirtualBaselines();
                var states = ScreenBrightnessService.GetImmediateCachedStates();
                var activeScreens = states.Where(s => s.IsConnected).OrderBy(s => s.SlotIndex).ToList();
                if (activeScreens.Count == 0 && states.Count > 0)
                {
                    activeScreens.Add(states[0]);
                }
                var cfg = ScreenBrightnessService.LoadConfig();
                _masterDragBaselines = activeScreens.Select(s =>
                {
                    var sc = cfg.Screens.FirstOrDefault(x => x.SlotIndex == s.SlotIndex);
                    int vb = sc?.VirtualBrightness ?? s.Brightness;
                    int vc = sc?.VirtualContrast ?? s.Contrast;
                    if (Math.Clamp(vb, 0, 100) != s.Brightness) vb = s.Brightness;
                    if (Math.Clamp(vc, 0, 100) != s.Contrast) vc = s.Contrast;
                    return (s.SlotIndex, s.Brightness, s.Contrast, s.LockRatio, vb, vc);
                }).ToList();
                _masterDragStartValue = _masterSlider.Value;
                _lastPushedMasterValue = (int)Math.Round(_masterDragStartValue);

                int maxUp = _masterDragBaselines.Count > 0 ? _masterDragBaselines.Min(s => Math.Max(0, 100 - s.Brightness)) : 0;
                int maxDown = _masterDragBaselines.Count > 0 ? _masterDragBaselines.Min(s => Math.Max(0, s.Brightness)) : 0;

                _brickWallUp = (int)Math.Round(_masterDragStartValue + maxUp);
                _brickWallDown = (int)Math.Round(_masterDragStartValue - maxDown);

                _hasHitBrickWallUp = (maxUp == 0);
                _breakthroughUp = (maxUp == 0);
                _hasHitBrickWallDown = (maxDown == 0);
                _breakthroughDown = (maxDown == 0);
            }, RoutingStrategies.Tunnel);

            _masterSlider.AddHandler(InputElement.PointerReleasedEvent, (_, _) =>
            {
                _isUserDraggingMaster = false;
                ScreenBrightnessService.FlushConfig();
                UpdateMasterBaselineFromScreens();
            }, RoutingStrategies.Tunnel);

            _masterSlider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
            {
            }, RoutingStrategies.Tunnel);

            _masterSlider.PropertyChanged += (_, pe) =>
            {
                if (pe.Property != RangeBase.ValueProperty || _suppressMasterEvents || !_isUserDraggingMaster) return;
                int targetVal = (int)Math.Round(_masterSlider.Value);
                if (targetVal == _lastPushedMasterValue) return;

                if (targetVal >= _brickWallUp && _brickWallUp < 100)
                {
                    if (!_breakthroughUp)
                    {
                        if (!_hasHitBrickWallUp)
                        {
                            _hasHitBrickWallUp = true;
                            targetVal = _brickWallUp;
                            _suppressMasterEvents = true;
                            _masterSlider.Value = _brickWallUp;
                            _suppressMasterEvents = false;
                        }
                        else
                        {
                            _breakthroughUp = true;
                        }
                    }
                }
                else if (targetVal <= _brickWallDown && _brickWallDown > 0)
                {
                    if (!_breakthroughDown)
                    {
                        if (!_hasHitBrickWallDown)
                        {
                            _hasHitBrickWallDown = true;
                            targetVal = _brickWallDown;
                            _suppressMasterEvents = true;
                            _masterSlider.Value = _brickWallDown;
                            _suppressMasterEvents = false;
                        }
                        else
                        {
                            _breakthroughDown = true;
                        }
                    }
                }

                if (targetVal < _brickWallUp)
                {
                    _hasHitBrickWallUp = false;
                    _breakthroughUp = false;
                }
                if (targetVal > _brickWallDown)
                {
                    _hasHitBrickWallDown = false;
                    _breakthroughDown = false;
                }

                _lastPushedMasterValue = targetVal;
                _lastMasterValue = targetVal;
                if (_masterValueText != null) _masterValueText.Text = targetVal.ToString();

                var batch = new List<(int SlotIndex, int Brightness, int Contrast, int VirtualBrightness, int VirtualContrast)>(_masterDragBaselines.Count);
                int delta = (int)Math.Round(targetVal - _masterDragStartValue);

                if (targetVal >= _brickWallUp && _breakthroughUp)
                {
                    double t = (_brickWallUp == 100) ? 1.0 : (targetVal - _brickWallUp) / (100.0 - _brickWallUp);
                    t = Math.Clamp(t, 0.0, 1.0);
                    foreach (var s in _masterDragBaselines)
                    {
                        int wallB = s.Brightness + (int)Math.Round(_brickWallUp - _masterDragStartValue);
                        int b = (int)Math.Round(wallB + t * (100 - wallB));
                        b = Math.Clamp(b, 0, 100);
                        int c = s.LockRatio ? b : Math.Clamp(s.Contrast + (b - s.Brightness), 0, 100);
                        int vb = Math.Clamp(s.VirtualBrightness + delta, -100, 200);
                        int vc = s.LockRatio ? vb : Math.Clamp(s.VirtualContrast + delta, -100, 200);
                        batch.Add((s.SlotIndex, b, c, vb, vc));
                    }
                }
                else if (targetVal <= _brickWallDown && _breakthroughDown)
                {
                    double t = (_brickWallDown == 0) ? 0.0 : targetVal / (double)_brickWallDown;
                    t = Math.Clamp(t, 0.0, 1.0);
                    foreach (var s in _masterDragBaselines)
                    {
                        int wallB = s.Brightness + (int)Math.Round(_brickWallDown - _masterDragStartValue);
                        int b = (int)Math.Round(wallB * t);
                        b = Math.Clamp(b, 0, 100);
                        int c = s.LockRatio ? b : Math.Clamp(s.Contrast + (b - s.Brightness), 0, 100);
                        int vb = Math.Clamp(s.VirtualBrightness + delta, -100, 200);
                        int vc = s.LockRatio ? vb : Math.Clamp(s.VirtualContrast + delta, -100, 200);
                        batch.Add((s.SlotIndex, b, c, vb, vc));
                    }
                }
                else
                {
                    foreach (var s in _masterDragBaselines)
                    {
                        int vb = Math.Clamp(s.VirtualBrightness + delta, -100, 200);
                        int vc = s.LockRatio ? vb : Math.Clamp(s.VirtualContrast + delta, -100, 200);
                        int b = Math.Clamp(vb, 0, 100);
                        int c = s.LockRatio ? b : Math.Clamp(vc, 0, 100);
                        batch.Add((s.SlotIndex, b, c, vb, vc));
                    }
                }

                ScreenBrightnessService.SetScreenLevelsBatch(batch);
            };
            Grid.SetColumn(_masterSlider, 3);
            masterGrid.Children.Add(_masterSlider);

            _masterPlusBtn = new Button
            {
                Content = "+",
                Classes = { "Secondary" },
                Width = 32,
                Height = 30,
                Padding = new Thickness(0),
                FontSize = 16,
                FontWeight = FontWeight.Bold,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            UpdateStepTips(initialDelta);
            _masterPlusBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                var curDelta = ScreenBrightnessService.LoadConfig().StepDelta;
                if (curDelta <= 0) curDelta = 5;
                ScreenBrightnessService.RequestMasterLevelChange(curDelta);
            };
            Grid.SetColumn(_masterPlusBtn, 4);
            masterGrid.Children.Add(_masterPlusBtn);

            _masterValueText = new TextBlock
            {
                Text = "50",
                FontSize = 12.5,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 28,
                TextAlignment = TextAlignment.Right
            };
            Grid.SetColumn(_masterValueText, 5);
            masterGrid.Children.Add(_masterValueText);

            _masterBar.Child = masterGrid;
            _containersGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*"),
                ColumnSpacing = 12,
                MinHeight = 290
            };

            var initialStates = ScreenBrightnessService.GetImmediateCachedStates();
            for (int i = 0; i < ScreenBrightnessService.MaxScreens; i++)
            {
                var st = initialStates.First(s => s.SlotIndex == i);
                var view = ScreenContainerBuilder.CreateScreenContainer(
                    st,
                    onNickChanged: () =>
                    {
                        RenderProfilesList();
                        ScreenBrightnessService.NotifyStateChanged();
                    },
                    onBrightnessChanged: (slot, val) => { ScreenBrightnessService.ReanchorAllScreens(); UpdateMasterBaselineFromScreens(); },
                    onAssignKey: OnAssignScreenKey);
                _containers[i] = view;
                ScreenCardReorder.Attach(view, () => _visibleCardsInOrder, SwapScreenCards);
            }

            UpdateVisibleScreenContainers(initialStates);
            var presetsPanelBorder = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppPanelBrush", "#111827"),
                BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderBrush", "#1F2937"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 14)
            };

            var presetsStack = new StackPanel { Spacing = 10 };

            var presetsHeader = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto")
            };

            var presetsTitleStack = new StackPanel { Spacing = 2 };
            presetsTitleStack.Children.Add(new TextBlock
            {
                Text = "Presets",
                FontSize = 15,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC")
            });
            presetsTitleStack.Children.Add(new TextBlock
            {
                Text = "Saved brightness levels. Next / Previous preset go through the presets marked \"Use in Next / Previous\", darkest first. Up to 3 can be in the tray menu.",
                FontSize = 11.5,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8"),
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(presetsTitleStack, 0);
            presetsHeader.Children.Add(presetsTitleStack);

            var addPresetButtons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center
            };

            var addPresetBtn = new Button
            {
                Content = "+ Add preset",
                Classes = { "Primary" },
                Padding = new Thickness(12, 6),
                FontSize = 12
            };
            ToolTip.SetTip(addPresetBtn, "Adds a preset with every screen at 50%. Change the levels below; set its key in the Shortcuts tab.");
            addPresetBtn.Click += OnAddNewPreset;
            addPresetButtons.Children.Add(addPresetBtn);

            Grid.SetColumn(addPresetButtons, 1);
            presetsHeader.Children.Add(addPresetButtons);
            presetsStack.Children.Add(presetsHeader);


            _profilesStack = new StackPanel { Spacing = 8 };
            presetsStack.Children.Add(_profilesStack);

            presetsPanelBorder.Child = presetsStack;
            _tabs = new TabControl { Padding = new Thickness(0) };
            void AddTab(Section section, Control page) => _tabs.Items.Add(new TabItem
            {
                Header = section.ToString(),
                FontSize = 15,
                MinHeight = 40,
                Content = page
            });
            AddTab(Section.Screens, TabPage(globalBar, _masterBar, _containersGrid));
            AddTab(Section.Presets, TabPage(presetsPanelBorder));
            AddTab(Section.Shortcuts, TabPage(CreateShortcutsPanel(), CreateDirectHotkeysPanel(cfg)));
            AddTab(Section.Advanced, TabPage(CreateAdvancedSection(cfg)));
            _tabs.SelectedIndex = Math.Clamp(_initialTab, 0, _tabs.Items.Count - 1);
            Grid.SetRow(_tabs, 1);
            rootGrid.Children.Add(_tabs);

            var footerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
                ColumnSpacing = 12,
                Margin = new Thickness(0, 12, 0, 0)
            };

            var resetBtn = new Button { Content = "Reset…", Classes = { "Secondary" }, Padding = new Thickness(14, 7) };
            ToolTip.SetTip(resetBtn, "Puts screen names, levels, presets, keys and Focus Mode back to their defaults. Asks first.");
            resetBtn.Click += OnRestoreDefaultsClick;
            footerGrid.Children.Add(resetBtn);

            _statusText = new TextBlock
            {
                Text = string.Empty,
                FontSize = 12,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusText.TextWrapping = TextWrapping.Wrap;
            Avalonia.Automation.AutomationProperties.SetLiveSetting(_statusText, Avalonia.Automation.AutomationLiveSetting.Polite);
            Grid.SetColumn(_statusText, 1);
            footerGrid.Children.Add(_statusText);

            _undoBtn = new Button { Content = "Undo delete", Classes = { "Secondary" }, Padding = new Thickness(14, 7), IsVisible = false };
            _undoBtn.Click += (_, _) =>
            {
                var undo = _undoAction;
                HideUndo();
                undo?.Invoke();
            };
            _undoTimer.Tick += (_, _) => HideUndo();
            _trayRefreshTimer.Tick += (_, _) => { _trayRefreshTimer.Stop(); App.UpdateTrayQuickActions(null); };
            Grid.SetColumn(_undoBtn, 2);
            footerGrid.Children.Add(_undoBtn);

            var closeBtn = new Button
            {
                Content = "Close",
                Classes = { "Secondary" },
                MinWidth = 90,
                Padding = new Thickness(14, 7)
            };
            closeBtn.Click += (_, _) => Close();
            Grid.SetColumn(closeBtn, 3);
            footerGrid.Children.Add(closeBtn);

            Grid.SetRow(footerGrid, 2);
            rootGrid.Children.Add(footerGrid);

            Content = rootGrid;
            RenderProfilesList();
            RenderDirectHotkeysList();
        }

        private Task<bool> ConfirmActionAsync(string title, string message, string confirmButtonText) =>
            ConfirmDialog.ShowAsync(this, title, message, confirmButtonText);

        private void OfferUndo(Action undo)
        {
            _undoAction = undo;
            _undoBtn.IsVisible = true;
            _undoTimer.Stop();
            _undoTimer.Start();
        }

        private void HideUndo()
        {
            _undoTimer.Stop();
            _undoAction = null;
            _undoBtn.IsVisible = false;
        }

        private void UpdateStepTips(int delta)
        {
            if (_masterMinusBtn != null) ToolTip.SetTip(_masterMinusBtn, $"All screens {delta}% darker. The difference between them stays.");
            if (_masterPlusBtn != null) ToolTip.SetTip(_masterPlusBtn, $"All screens {delta}% brighter. The difference between them stays.");
        }

        private async void OnRestoreDefaultsClick(object? sender, RoutedEventArgs e)
        {
            Program.PlaySound("click");
            bool confirmed = await ConfirmActionAsync(
                "Reset brightness settings?",
                "Screen names, presets, brightness keys, screen shortcuts and Focus Mode go back to their defaults.\n\n• Levels: 50% on every screen\n• Presets: Night / Low (25%), Balanced (50%), Bright (75%)\n\nYour own presets and screen shortcuts are deleted. Brightness control stays on, and your crosshair settings are kept.",
                "Reset");
            if (!confirmed) return;

            var cfg = ScreenBrightnessService.ResetOptionsToDefaults();
            _suppressGlobalLockEvent = true;
            _globalLockCheck.IsChecked = cfg.GlobalLockBrightnessContrast;
            _suppressGlobalLockEvent = false;

            var states = ScreenBrightnessService.GetImmediateCachedStates();
            foreach (var st in states)
            {
                if (st.SlotIndex >= 0 && st.SlotIndex < _containers.Length && _containers[st.SlotIndex] != null)
                {
                    ScreenContainerBuilder.SyncFromConfigState(_containers[st.SlotIndex], st);
                }
            }

            _suppressDifferentialCheckEvent = true;
            _lockDifferentialCheck.IsChecked = cfg.LockMonitorDifferential;
            _suppressDifferentialCheckEvent = false;

            HideUndo();
            SyncAdvancedFromConfig(cfg);
            RenderProfilesList();
            RenderDirectHotkeysList();
            Program.PlaySound("click");
            SetStatus("✓ Brightness settings are back to their defaults.", true);
        }

        private void OnGlobalLockChanged(object? sender, RoutedEventArgs e)
        {
            if (_suppressGlobalLockEvent) return;
            bool lockAll = _globalLockCheck.IsChecked == true;
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.GlobalLockBrightnessContrast = lockAll;

            for (int i = 0; i < ScreenBrightnessService.MaxScreens; i++)
            {
                var s = cfg.Screens.First(x => x.SlotIndex == i);
                s.LockRatio = lockAll;
                if (lockAll)
                {
                    s.LastContrast = s.LastBrightness;
                }
            }
            ScreenBrightnessService.SaveConfig(cfg);

            for (int i = 0; i < _containers.Length; i++)
            {
                var view = _containers[i];
                view.SuppressSliderEvents = true;
                view.LockRatioCheckBox.IsChecked = lockAll;
                if (lockAll)
                {
                    int b = (int)Math.Round(view.BrightnessSlider.Value);
                    view.ContrastSlider.Value = b;
                    view.ContrastValueText.Text = b.ToString();
                    ScreenBrightnessService.RequestScreenLevelChange(i, b, b, updateContrastFromLock: true);
                }
                ScreenContainerBuilder.UpdateContrastInteractivity(view);
                view.SuppressSliderEvents = false;
            }

            RenderProfilesList();
            ScreenBrightnessService.NotifyStateChanged();

            SetStatus(lockAll
                ? "Contrast follows brightness on every screen."
                : "Contrast has its own slider on every screen.", true);
        }

        private Border CreateDirectHotkeysPanel(ScreenBrightnessConfig cfg)
        {
            var border = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppPanelBrush", "#111827"),
                BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderBrush", "#1F2937"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 14),
                Margin = new Thickness(0, 4, 0, 0)
            };

            var stack = new StackPanel { Spacing = 10 };

            var headerGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto")
            };

            var titleStack = new StackPanel { Spacing = 2 };
            titleStack.Children.Add(new TextBlock
            {
                Text = "Screen shortcuts",
                FontSize = 15,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC")
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "Jump one screen (or all screens) straight to a level, e.g. Screen A to 70%. Pick the key in the list above.",
                FontSize = 11.5,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8"),
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var addBtn = new Button
            {
                Content = "+ Add screen shortcut",
                Classes = { "Primary" },
                Padding = new Thickness(12, 6),
                FontSize = 12
            };
            ToolTip.SetTip(addBtn, "Adds a shortcut that jumps one screen, or all screens, to a level you choose.");
            addBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                var currentCfg = ScreenBrightnessService.LoadConfig();
                currentCfg.DirectHotkeys.Add(new ScreenDirectHotkey
                {
                    Name = $"Screen shortcut {currentCfg.DirectHotkeys.Count + 1}",
                    TargetSlotIndex = -1,
                    Brightness = 65,
                    Contrast = 65,
                    LockRatio = true,
                    Hotkey = string.Empty
                });
                ScreenBrightnessService.SaveConfig(currentCfg);
                RenderDirectHotkeysList();
                SetStatus("Added a screen shortcut. Choose its screen and level here, and its key in the list above.", true);
            };
            Grid.SetColumn(addBtn, 1);
            headerGrid.Children.Add(addBtn);
            stack.Children.Add(headerGrid);

            _directHotkeysStack = new StackPanel { Spacing = 8 };
            stack.Children.Add(_directHotkeysStack);

            border.Child = stack;
            return border;
        }

        private string? _directHotkeysSignature;
        private bool _directHotkeysRebuildPending;

        private void RenderDirectHotkeysList()
        {
            if (_directHotkeysStack == null) return;
            RenderShortcutsTable();

            var cfg = ScreenBrightnessService.LoadConfig();
            string signature = ScreenBrightnessListReconciler.ComputeDirectHotkeysSignature(cfg);
            switch (ScreenBrightnessListReconciler.DecideDirectHotkeys(_directHotkeysSignature, signature, IsUserInteractingWithin(_directHotkeysStack)))
            {
                case ListReconcileAction.None:
                    _directHotkeysRebuildPending = false;
                    return;
                case ListReconcileAction.DeferRebuild:
                    _directHotkeysRebuildPending = true;
                    return;
            }

            _directHotkeysRebuildPending = false;
            _directHotkeysSignature = signature;
            _directHotkeysStack.Children.Clear();
            if (cfg.DirectHotkeys == null || cfg.DirectHotkeys.Count == 0)
            {
                var emptyBlock = new TextBlock
                {
                    Text = "No screen shortcuts yet. Click '+ Add screen shortcut', or the ⌨ Key button on a screen.",
                    FontSize = 11.5,
                    Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#64748B"),
                    Margin = new Thickness(4, 4, 0, 4)
                };
                _directHotkeysStack.Children.Add(emptyBlock);
                return;
            }

            for (int idx = 0; idx < cfg.DirectHotkeys.Count; idx++)
            {
                var dh = cfg.DirectHotkeys[idx];
                _directHotkeysStack.Children.Add(CreateDirectHotkeyRow(dh, cfg, idx));
            }
        }

        /// <summary>
        /// Writes a row's instant-hotkey fields into the CURRENT config (matched by Id) instead of saving the row's
        /// possibly stale snapshot, then records the new list signature so the edit itself never triggers a rebuild.
        /// </summary>
        private void PersistDirectHotkey(ScreenDirectHotkey dh)
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            var live = cfg.DirectHotkeys.FirstOrDefault(d => d.Id == dh.Id);
            if (live == null) return;
            live.TargetSlotIndex = dh.TargetSlotIndex;
            live.Brightness = dh.Brightness;
            live.Contrast = dh.Contrast;
            live.LockRatio = dh.LockRatio;
            ScreenBrightnessService.SaveConfig(cfg);
            _directHotkeysSignature = ScreenBrightnessListReconciler.ComputeDirectHotkeysSignature(ScreenBrightnessService.LoadConfig());
            RenderShortcutsTable(); // its label names the screen and the level
        }

        /// <summary>
        /// Card "⌨ Key" button: creates (or reuses an unassigned) instant hotkey for just this screen, pre-filled with the
        /// screen's current brightness and contrast as separate values, then focuses its shortcut box so the next key
        /// press records it. Firing it moves only that screen and re-anchors its virtual level, so "All screens" keeps the gap.
        /// </summary>
        private void OnAssignScreenKey(int slotIndex)
        {
            Program.PlaySound("click");
            var cfg = ScreenBrightnessService.LoadConfig();
            var screen = cfg.Screens.FirstOrDefault(x => x.SlotIndex == slotIndex);
            int b = screen?.LastBrightness ?? 50;
            int c = screen?.LastContrast ?? b;
            string screenName = screen != null && !string.IsNullOrWhiteSpace(screen.CustomNickname)
                ? screen.CustomNickname
                : ScreenBrightnessService.DefaultSlotName(slotIndex);

            var entry = cfg.DirectHotkeys.FirstOrDefault(d => d.TargetSlotIndex == slotIndex && string.IsNullOrWhiteSpace(d.Hotkey));
            if (entry == null)
            {
                entry = new ScreenDirectHotkey { Name = $"{screenName} key", TargetSlotIndex = slotIndex };
                cfg.DirectHotkeys.Add(entry);
            }
            entry.Brightness = b;
            entry.Contrast = c;
            entry.LockRatio = false;
            ScreenBrightnessService.SaveConfig(cfg);

            string id = entry.Id;
            _tabs.SelectedIndex = (int)Section.Shortcuts;
            RenderDirectHotkeysList();
            RenderShortcutsTable(force: true);
            Dispatcher.UIThread.Post(() =>
            {
                if (_directHotkeyBoxes.TryGetValue(id, out var box))
                {
                    box.BringIntoView();
                    box.Focus();
                }
            }, DispatcherPriority.Background);
            SetStatus($"Press the shortcut for {screenName} now. It will set only {screenName} to {b}% brightness / {c}% contrast (change the level under Screen shortcuts).", true);
        }

        private void RemoveDirectHotkey(string id)
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            int index = cfg.DirectHotkeys.FindIndex(d => d.Id == id);
            if (index < 0) return;
            var removed = cfg.DirectHotkeys[index];
            cfg.DirectHotkeys.RemoveAt(index);
            ScreenBrightnessService.SaveConfig(cfg);
            ScreenBrightnessService.RegisterBrightnessHotkeys();
            RenderDirectHotkeysList();
            SetStatus($"Deleted \"{removed.Name}\".", true);
            OfferUndo(() =>
            {
                var current = ScreenBrightnessService.LoadConfig();
                if (current.DirectHotkeys.Any(d => d.Id == removed.Id)) return;
                // Its key may have been given to something else in the meantime.
                if (BrightnessShortcuts.BuildRows(current).Any(r => ShortcutRules.ContainsCombo(r.Keys, removed.Hotkey))) removed.Hotkey = string.Empty;
                current.DirectHotkeys.Insert(Math.Min(index, current.DirectHotkeys.Count), removed);
                ScreenBrightnessService.SaveConfig(current);
                ScreenBrightnessService.RegisterBrightnessHotkeys();
                RenderDirectHotkeysList();
                SetStatus($"\"{removed.Name}\" is back.", true);
            });
        }

        private Border CreateDirectHotkeyRow(ScreenDirectHotkey dh, ScreenBrightnessConfig cfg, int index)
        {
            var card = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppPanelRaisedBrush", "#1E293B"),
                BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderBrush", "#334155"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10)
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"),
                ColumnSpacing = 14,
                VerticalAlignment = VerticalAlignment.Center
            };

            var targetStack = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };
            targetStack.Children.Add(new TextBlock
            {
                Text = "Screen:",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
            });

            // Only screens that are plugged in, plus the saved one, so an unplugged screen is not silently changed.
            var choices = new List<(int Slot, string Label)> { (-1, "All screens") };
            var connected = ScreenBrightnessService.GetConnectedSlotIndices(cfg);
            foreach (int slot in connected) choices.Add((slot, ScreenBrightnessListReconciler.GetSlotTitle(cfg, slot)));
            if (dh.TargetSlotIndex >= 0 && !connected.Contains(dh.TargetSlotIndex))
                choices.Add((dh.TargetSlotIndex, ScreenBrightnessListReconciler.GetSlotTitle(cfg, dh.TargetSlotIndex) + " (not connected)"));

            var targetCombo = new ComboBox
            {
                ItemsSource = choices.Select(x => x.Label).ToArray(),
                SelectedIndex = Math.Max(0, choices.FindIndex(x => x.Slot == dh.TargetSlotIndex)),
                Width = 140,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(targetCombo, "The screen this shortcut changes, or all of them.");
            Avalonia.Automation.AutomationProperties.SetName(targetCombo, "Screen for this shortcut");
            targetCombo.SelectionChanged += (_, _) =>
            {
                if (targetCombo.SelectedIndex < 0) return;
                dh.TargetSlotIndex = choices[targetCombo.SelectedIndex].Slot;
                PersistDirectHotkey(dh);
            };
            targetStack.Children.Add(targetCombo);
            Grid.SetColumn(targetStack, 0);
            grid.Children.Add(targetStack);

            var bStack = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };
            bStack.Children.Add(new TextBlock
            {
                Text = "Brightness:",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
            });

            var bRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };
            var bSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = dh.Brightness,
                Width = 100,
                VerticalAlignment = VerticalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(bSlider, "Brightness for this key");
            var bVal = new TextBlock
            {
                Text = $"{dh.Brightness}%",
                FontSize = 11.5,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                MinWidth = 36,
                VerticalAlignment = VerticalAlignment.Center
            };
            bRow.Children.Add(bSlider);
            bRow.Children.Add(bVal);
            bStack.Children.Add(bRow);
            Grid.SetColumn(bStack, 1);
            grid.Children.Add(bStack);

            var cStack = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };
            var lockChk = new CheckBox
            {
                Content = "Contrast follows",
                IsChecked = dh.LockRatio,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var cRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center
            };
            var cSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = dh.Contrast,
                Width = 80,
                IsEnabled = !dh.LockRatio,
                Opacity = dh.LockRatio ? 0.35 : 1.0,
                VerticalAlignment = VerticalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(cSlider, "Contrast for this key");
            var cVal = new TextBlock
            {
                Text = $"{dh.Contrast}%",
                FontSize = 11.5,
                FontWeight = FontWeight.Bold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                MinWidth = 36,
                Opacity = dh.LockRatio ? 0.35 : 1.0,
                VerticalAlignment = VerticalAlignment.Center
            };
            // UX audit #10: while a slider is dragged only the label changes; the setting is saved once
            // on release (keyboard steps still save each step). Saving on every tick wrote the whole
            // brightness file on the UI thread dozens of times per drag.
            bool directSliderDragging = false;
            void EndDirectSliderDrag()
            {
                if (!directSliderDragging) return;
                directSliderDragging = false;
                PersistDirectHotkey(dh);
            }
            foreach (var s in new[] { bSlider, cSlider })
            {
                s.AddHandler(InputElement.PointerPressedEvent, (_, _) => directSliderDragging = true, RoutingStrategies.Tunnel);
                s.AddHandler(InputElement.PointerReleasedEvent, (_, _) => EndDirectSliderDrag(), RoutingStrategies.Tunnel);
                s.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => EndDirectSliderDrag(), RoutingStrategies.Tunnel);
            }

            bSlider.PropertyChanged += (_, pe) =>
            {
                if (pe.Property != RangeBase.ValueProperty) return;
                int val = (int)Math.Round(bSlider.Value);
                if (val == dh.Brightness && !(dh.LockRatio && val != dh.Contrast)) return;
                dh.Brightness = val;
                bVal.Text = $"{val}%";
                if (dh.LockRatio)
                {
                    dh.Contrast = val;
                    cSlider.Value = val;
                    cVal.Text = $"{val}%";
                }
                if (!directSliderDragging) PersistDirectHotkey(dh);
            };
            cSlider.PropertyChanged += (_, pe) =>
            {
                if (pe.Property != RangeBase.ValueProperty || dh.LockRatio) return;
                int val = (int)Math.Round(cSlider.Value);
                if (val == dh.Contrast) return;
                dh.Contrast = val;
                cVal.Text = $"{val}%";
                if (!directSliderDragging) PersistDirectHotkey(dh);
            };
            lockChk.IsCheckedChanged += (_, _) =>
            {
                dh.LockRatio = lockChk.IsChecked == true;
                cSlider.IsEnabled = !dh.LockRatio;
                cSlider.Opacity = dh.LockRatio ? 0.35 : 1.0;
                cVal.Opacity = dh.LockRatio ? 0.35 : 1.0;
                if (dh.LockRatio)
                {
                    dh.Contrast = dh.Brightness;
                    cSlider.Value = dh.Brightness;
                    cVal.Text = $"{dh.Brightness}%";
                }
                PersistDirectHotkey(dh);
            };
            ToolTip.SetTip(lockChk, "On: this shortcut sets contrast to the same level as brightness. Off: choose its own contrast level.");
            cStack.Children.Add(lockChk);
            cRow.Children.Add(cSlider);
            cRow.Children.Add(cVal);
            cStack.Children.Add(cRow);
            Grid.SetColumn(cStack, 2);
            grid.Children.Add(cStack);

            var hkStack = new StackPanel
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };
            hkStack.Children.Add(new TextBlock
            {
                Text = "Key:",
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
            });
            var hkRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            var hkBox = CreateKeyDisplayBox(dh.Hotkey);
            hkRow.Children.Add(hkBox);
            hkStack.Children.Add(hkRow);
            Grid.SetColumn(hkStack, 3);
            grid.Children.Add(hkStack);

            var applyBtn = new Button
            {
                Content = "Apply",
                Classes = { "Secondary" },
                Padding = new Thickness(10, 5),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(applyBtn, "Uses these levels right now, to try them.");
            applyBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                ScreenBrightnessService.TriggerDirectHotkey(dh);
                SetStatus($"Applied {dh.Brightness}%.", true);
            };
            Grid.SetColumn(applyBtn, 4);
            grid.Children.Add(applyBtn);

            var delBtn = new Button
            {
                Content = "🗑",
                Classes = { "Danger" },
                Padding = new Thickness(8, 5),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(delBtn, "Delete this screen shortcut");
            ToolTip.SetTip(delBtn, "Delete this screen shortcut. You can undo it for a few seconds.");
            delBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                RemoveDirectHotkey(dh.Id);
            };
            Grid.SetColumn(delBtn, 5);
            grid.Children.Add(delBtn);

            card.Child = grid;
            return card;
        }

        /// <summary>
        /// Makes a box record a shortcut: the first whole, allowed shortcut is handed to <paramref name="onCaptured"/>.
        /// Esc leaves the saved key alone, Delete / Backspace on their own remove it, and anything unfinished or not
        /// allowed is never saved.
        /// </summary>
        private void AttachHotkeyRecorder(TextBox box, TextBlock errorText, Func<string> savedKeys, Action<string> onCaptured)
        {
            var session = new ShortcutCaptureSession();
            box.IsReadOnly = true; // keys are recorded, never typed

            void ShowSaved() => box.Text = savedKeys();
            void ShowError(string? error)
            {
                errorText.Text = error ?? string.Empty;
                errorText.IsVisible = error != null;
            }

            void Handle(ShortcutCaptureResult result)
            {
                switch (result.Kind)
                {
                    case ShortcutCaptureKind.Partial:
                        ShowError(null);
                        box.Text = result.Text;
                        return;
                    case ShortcutCaptureKind.Revert:
                        ShowSaved();
                        return;
                    case ShortcutCaptureKind.Complete:
                        // A held key repeats: the same shortcut again is not a new choice.
                        var error = result.Text == savedKeys() ? null : BrightnessShortcuts.CheckNewKey(result.Text);
                        ShowError(error == null ? null : $"{result.Text}: {error}");
                        if (error == null && result.Text != savedKeys()) onCaptured(result.Text);
                        ShowSaved();
                        return;
                }
            }

            // KeyPulse's own registered keys never arrive as a key press (see HotkeyPressedDuringCapture).
            void OnOwnHotkey(uint mods, uint vk) => Dispatcher.UIThread.Post(() =>
            {
                if (box.IsFocused && IsActive) Handle(session.KeyDown(vk, mods));
            });

            bool recording = false;
            void Start()
            {
                if (recording) return;
                recording = true;
                session.Reset();
                HotkeyManager.HotkeyPressedDuringCapture += OnOwnHotkey;
                HotkeyManager.EnableCaptureHook();
            }
            void Stop()
            {
                if (!recording) return;
                recording = false;
                HotkeyManager.HotkeyPressedDuringCapture -= OnOwnHotkey;
                HotkeyManager.DisableCaptureHook();
                ShowSaved();
            }
            void OnActivated(object? s, EventArgs e) { if (box.IsFocused) Start(); }
            void OnDeactivated(object? s, EventArgs e) => Stop();

            box.GotFocus += (_, _) => Start();
            box.LostFocus += (_, _) => { Stop(); ShowError(null); };
            box.AttachedToVisualTree += (_, _) => { Activated += OnActivated; Deactivated += OnDeactivated; };
            box.DetachedFromVisualTree += (_, _) => { Stop(); Activated -= OnActivated; Deactivated -= OnDeactivated; };

            // Tunnel: the text box itself would otherwise swallow keys such as Delete and the arrows.
            box.AddHandler(KeyDownEvent, (_, e) =>
            {
                bool plain = e.KeyModifiers == KeyModifiers.None;
                if (e.Key == Key.Tab && (plain || e.KeyModifiers == KeyModifiers.Shift)) return;
                e.Handled = true;

                if (plain && e.Key == Key.Escape)
                {
                    Focus(); // leaving the box puts the saved key back
                    return;
                }
                if (plain && (e.Key == Key.Delete || e.Key == Key.Back))
                {
                    ShowError(null);
                    if (savedKeys().Length > 0) onCaptured(string.Empty);
                    ShowSaved();
                    return;
                }

                uint vk = ShortcutCaptureSession.VirtualKeyOf(e.Key);
                if (vk == 0)
                {
                    ShowError($"KeyPulse can't use the \"{e.Key}\" key. Try another one.");
                    return;
                }
                Handle(session.KeyDown(vk, ShortcutCaptureSession.ReadModifiers(e.KeyModifiers)));
            }, RoutingStrategies.Tunnel);
            box.AddHandler(KeyUpEvent, (_, e) =>
                Handle(session.KeyUp(ShortcutCaptureSession.VirtualKeyOf(e.Key), ShortcutCaptureSession.ReadModifiers(e.KeyModifiers))),
                RoutingStrategies.Tunnel);
        }

        private void OnAddNewPreset(object? sender, RoutedEventArgs e)
        {
            Program.PlaySound("click");
            var cfg = ScreenBrightnessService.LoadConfig();
            int pinnedCount = cfg.Profiles.Count(p => p.ShowInTrayQuickActions);

            var targets = new List<ScreenCycleEntry>();
            for (int i = 0; i < ScreenBrightnessService.MaxScreens; i++)
            {
                targets.Add(new ScreenCycleEntry
                {
                    SlotIndex = i,
                    Brightness = 50,
                    Contrast = 50,
                    Enabled = true
                });
            }

            int count = cfg.Profiles.Count + 1;
            string baseName = $"Preset {count}";
            string candidate = baseName;
            int suffix = 2;
            while (cfg.Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = $"Preset {count} ({suffix++})";
            }

            var newProfile = new ScreenBrightnessProfile
            {
                Name = candidate,
                IncludeInCycle = true,
                ShowInTrayQuickActions = pinnedCount < ScreenBrightnessService.MaxTrayQuickActions,
                Targets = targets
            };

            cfg.Profiles.Add(newProfile);
            ScreenBrightnessService.SaveConfig(cfg);
            ScreenBrightnessService.RegisterBrightnessHotkeys();
            ScreenBrightnessService.NotifyStateChanged();
            RenderProfilesList();
            SetStatus($"Added preset \"{newProfile.Name}\".", true);
        }

        /// <summary>
        /// Controls of one rendered preset card, kept so state changes can update it in place instead of rebuilding.
        /// </summary>
        private sealed class ProfileRowHandle
        {
            public ProfileRowView View = null!;
            public Border Card = null!;
            public TextBox NameBox = null!;
            public Border StepBadge = null!;
            public TextBlock StepBadgeText = null!;
            public Border ActiveBadge = null!;
            public CheckBox CycleChk = null!;
            public CheckBox TrayChk = null!;
            public TextBox HotkeyBox = null!;
            public Button DeleteBtn = null!;
            public readonly List<ProfileTargetHandle> Targets = new();
        }

        private sealed class ProfileTargetHandle
        {
            public int SlotIndex;
            public CheckBox EnableChk = null!;
            public Slider BrightnessSlider = null!;
            public TextBlock BrightnessText = null!;
            public Slider? ContrastSlider;
            public TextBlock? ContrastText;
        }

        private List<ProfileRowHandle>? _profileRows;
        private bool _profilesRebuildPending;
        private bool _suppressProfileRowEvents;
        private Slider? _pressedSlider;

        private void RenderProfilesList()
        {
            if (_profilesStack == null) return;
            RenderShortcutsTable();

            var cfg = ScreenBrightnessService.LoadConfig();
            var orderedCycleIds = ScreenBrightnessService.GetOrderedCycleProfiles(cfg).Select(p => p.Id).ToList();
            var connectedSlots = ScreenBrightnessService.GetConnectedSlotIndices(cfg);
            var views = ScreenBrightnessListReconciler.BuildProfileRows(cfg, orderedCycleIds, connectedSlots);
            var current = _profileRows?.Select(r => r.View).ToList();

            switch (ScreenBrightnessListReconciler.DecideProfiles(current, views, IsUserInteractingWithin(_profilesStack)))
            {
                case ListReconcileAction.None:
                    _profilesRebuildPending = false;
                    return;
                case ListReconcileAction.DeferRebuild:
                    _profilesRebuildPending = true;
                    return;
                case ListReconcileAction.UpdateInPlace:
                    _profilesRebuildPending = false;
                    for (int i = 0; i < views.Count; i++)
                    {
                        ApplyProfileRowView(_profileRows![i], views[i]);
                    }
                    return;
            }

            _profilesRebuildPending = false;
            _profilesStack.Children.Clear();
            var rows = new List<ProfileRowHandle>(views.Count);
            foreach (var view in views)
            {
                var row = CreateProfileRow(view);
                rows.Add(row);
                _profilesStack.Children.Add(row.Card);
            }
            _profileRows = rows;
        }

        /// <summary>
        /// True while the user is typing in a text box or dragging a slider inside <paramref name="container"/>;
        /// rebuilding then would destroy their focus or drag, so structural rebuilds wait.
        /// </summary>
        private bool IsUserInteractingWithin(Control? container)
        {
            if (container == null) return false;
            if (_pressedSlider != null && ScreenBrightnessOverlayWindow.IsVisualInside(_pressedSlider, container)) return true;
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            return focused is TextBox && ScreenBrightnessOverlayWindow.IsVisualInside(focused, container);
        }

        private void OnListInteractionPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            for (var v = e.Source as Visual; v != null; v = v.Parent as Visual)
            {
                if (v is Slider s)
                {
                    _pressedSlider = s;
                    return;
                }
            }
        }

        /// <summary>Runs a rebuild that was deferred while the user typed or dragged, once that interaction ends.</summary>
        private void OnListInteractionEnded(bool clearPressedSlider)
        {
            if (clearPressedSlider)
            {
                _pressedSlider = null;
            }
            if (!_profilesRebuildPending && !_directHotkeysRebuildPending && !_shortcutsRebuildPending) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (_profilesRebuildPending && !IsUserInteractingWithin(_profilesStack)) RenderProfilesList();
                if (_directHotkeysRebuildPending && !IsUserInteractingWithin(_directHotkeysStack)) RenderDirectHotkeysList();
                if (_shortcutsRebuildPending && !IsUserInteractingWithin(_shortcutsTable)) RenderShortcutsTable();
            });
        }

        /// <summary>
        /// Applies a change to the CURRENT config (fresh snapshot, preset found by Id) and saves it, so a card that has
        /// lived through many in-place updates never writes back a stale snapshot. Returns false if the preset is gone
        /// or <paramref name="mutate"/> rejected the change.
        /// </summary>
        private static bool MutateProfile(string profileId, Func<ScreenBrightnessConfig, ScreenBrightnessProfile, bool> mutate)
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            var profile = cfg.Profiles.FirstOrDefault(p => p.Id == profileId);
            if (profile == null || !mutate(cfg, profile)) return false;
            ScreenBrightnessService.SaveConfig(cfg);
            return true;
        }

        private static ScreenCycleEntry GetOrAddTarget(ScreenBrightnessProfile profile, int slotIndex)
        {
            var t = profile.Targets.FirstOrDefault(x => x.SlotIndex == slotIndex);
            if (t == null)
            {
                t = new ScreenCycleEntry { SlotIndex = slotIndex, Brightness = 50, Contrast = 50, Enabled = true };
                profile.Targets.Add(t);
            }
            return t;
        }

        private static void ApplyCardActiveStyle(Border card, bool isActive)
        {
            card.Background = ScreenBrightnessOverlayWindow.AppBrush(isActive ? "AppSelectedBrush" : "AppPanelRaisedBrush", isActive ? "#1E3A8A" : "#1E293B");
            card.BorderBrush = ScreenBrightnessOverlayWindow.AppBrush(isActive ? "AppAccentBrush" : "AppBorderBrush", isActive ? "#38BDF8" : "#334155");
            card.BorderThickness = new Thickness(isActive ? 1.5 : 1);
        }

        private static void ApplyStepBadgeStyle(Border badge, TextBlock badgeText, ProfileRowView view)
        {
            // White text needs a strong fill (AppAccentBrush is too light for it in dark mode, and
            // AppBorderBrush too light in light mode); "not in cycle" is a quiet outlined chip.
            badge.Background = view.IncludeInCycle
                ? ScreenBrightnessOverlayWindow.AppBrush("AppAccentStrongBrush", "#2563EB")
                : ScreenBrightnessOverlayWindow.AppBrush("AppPanelBrush", "#182235");
            badge.BorderBrush = ScreenBrightnessOverlayWindow.AppBrush("AppBorderStrongBrush", "#475569");
            badge.BorderThickness = new Thickness(view.IncludeInCycle ? 0 : 1);
            badgeText.Foreground = view.IncludeInCycle
                ? ScreenBrightnessOverlayWindow.AppBrush("AppOnAccentTextBrush", "#FFFFFF")
                : ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8");
            badgeText.Text = view.BadgeText;
        }

        private static void ApplyTargetEnabledVisuals(ProfileTargetHandle t, bool enabled, int brightness, int contrast)
        {
            t.BrightnessSlider.IsEnabled = enabled;
            t.BrightnessSlider.Opacity = enabled ? 1.0 : 0.35;
            t.BrightnessText.Opacity = enabled ? 1.0 : 0.35;
            t.BrightnessText.Text = enabled ? $"{brightness}%" : "Not changed";
            if (t.ContrastSlider != null && t.ContrastText != null)
            {
                t.ContrastSlider.IsEnabled = enabled;
                t.ContrastSlider.Opacity = enabled ? 1.0 : 0.35;
                t.ContrastText.Opacity = enabled ? 1.0 : 0.35;
                t.ContrastText.Text = enabled ? $"{contrast}%" : "Not changed";
            }
        }

        /// <summary>
        /// Updates an existing card's dynamic parts (active highlight, cycle badge, toggles, values) without recreating it.
        /// Text boxes the user is typing in and sliders the user is dragging are left untouched.
        /// </summary>
        private void ApplyProfileRowView(ProfileRowHandle row, ProfileRowView view)
        {
            var old = row.View;
            row.View = view;
            _suppressProfileRowEvents = true;
            try
            {
                if (old.IsActive != view.IsActive)
                {
                    ApplyCardActiveStyle(row.Card, view.IsActive);
                    row.ActiveBadge.IsVisible = view.IsActive;
                }
                if (old.IncludeInCycle != view.IncludeInCycle || old.BadgeText != view.BadgeText)
                {
                    ApplyStepBadgeStyle(row.StepBadge, row.StepBadgeText, view);
                }
                if (!row.NameBox.IsFocused && row.NameBox.Text != view.Name) row.NameBox.Text = view.Name;
                if (!row.HotkeyBox.IsFocused && row.HotkeyBox.Text != view.Hotkey) row.HotkeyBox.Text = view.Hotkey;
                if (row.CycleChk.IsChecked != view.IncludeInCycle) row.CycleChk.IsChecked = view.IncludeInCycle;
                if (row.TrayChk.IsChecked != view.ShowInTrayQuickActions) row.TrayChk.IsChecked = view.ShowInTrayQuickActions;
                if (row.DeleteBtn.IsEnabled != view.CanDelete) row.DeleteBtn.IsEnabled = view.CanDelete;

                for (int i = 0; i < row.Targets.Count && i < view.Targets.Count; i++)
                {
                    var t = row.Targets[i];
                    var tv = view.Targets[i];
                    bool dragging = ReferenceEquals(_pressedSlider, t.BrightnessSlider) || ReferenceEquals(_pressedSlider, t.ContrastSlider);
                    if (t.EnableChk.IsChecked != tv.Enabled) t.EnableChk.IsChecked = tv.Enabled;
                    if (!dragging)
                    {
                        if ((int)Math.Round(t.BrightnessSlider.Value) != tv.Brightness) t.BrightnessSlider.Value = tv.Brightness;
                        if (t.ContrastSlider != null && (int)Math.Round(t.ContrastSlider.Value) != tv.Contrast) t.ContrastSlider.Value = tv.Contrast;
                        ApplyTargetEnabledVisuals(t, tv.Enabled, tv.Brightness, tv.Contrast);
                    }
                }
            }
            finally
            {
                _suppressProfileRowEvents = false;
            }
        }

        private ProfileRowHandle CreateProfileRow(ProfileRowView view)
        {
            string profileId = view.Id;
            var row = new ProfileRowHandle { View = view };

            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 12)
            };
            ApplyCardActiveStyle(card, view.IsActive);
            row.Card = card;

            var rowStack = new StackPanel { Spacing = 9 };

            var cardHeaderGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                VerticalAlignment = VerticalAlignment.Center
            };

            var identityStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center
            };

            var nameBox = new TextBox
            {
                Text = view.Name,
                MaxLength = 32,
                PlaceholderText = "Preset name (max 32 chars)",
                VerticalAlignment = VerticalAlignment.Center,
                Width = 180
            };
            ToolTip.SetTip(nameBox, "Enter a unique preset name up to 32 characters.");
            row.NameBox = nameBox;

            void CommitPresetName()
            {
                string trimmed = (nameBox.Text ?? string.Empty).Trim();
                if (trimmed.Length > 32) trimmed = trimmed.Substring(0, 32).Trim();
                var cfg = ScreenBrightnessService.LoadConfig();
                var profile = cfg.Profiles.FirstOrDefault(p => p.Id == profileId);
                if (profile == null) return;
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    nameBox.Text = profile.Name;
                    SetStatus("⚠️ Preset name cannot be empty.", false);
                    return;
                }
                if (cfg.Profiles.Any(p => p.Id != profile.Id && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    nameBox.Text = profile.Name;
                    SetStatus($"⚠️ Another preset is already named \"{trimmed}\".", false);
                    return;
                }
                if (trimmed != profile.Name)
                {
                    profile.Name = trimmed;
                    nameBox.Text = trimmed;
                    ScreenBrightnessService.SaveConfig(cfg);
                    ScreenBrightnessService.NotifyStateChanged();
                    SetStatus($"Renamed preset to \"{trimmed}\".", true);
                }
            }

            nameBox.LostFocus += (_, _) => CommitPresetName();
            nameBox.KeyDown += (_, ke) =>
            {
                if (ke.Key == Key.Enter)
                {
                    ke.Handled = true;
                    CommitPresetName();
                }
            };
            identityStack.Children.Add(nameBox);

            var stepBadgeText = new TextBlock
            {
                FontSize = 10,
                FontWeight = FontWeight.Bold
            };
            var stepBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Child = stepBadgeText
            };
            ApplyStepBadgeStyle(stepBadge, stepBadgeText, view);
            row.StepBadge = stepBadge;
            row.StepBadgeText = stepBadgeText;
            identityStack.Children.Add(stepBadge);

            var activeBadge = new Border
            {
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppSuccessFillBrush", "#15803D"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = view.IsActive,
                Child = new TextBlock
                {
                    Text = "In use",
                    FontSize = 10,
                    FontWeight = FontWeight.Bold,
                    Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppOnAccentTextBrush", "#FFFFFF")
                }
            };
            row.ActiveBadge = activeBadge;
            identityStack.Children.Add(activeBadge);

            Grid.SetColumn(identityStack, 0);
            cardHeaderGrid.Children.Add(identityStack);

            var actionBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var applyBtn = new Button
            {
                Content = "Apply",
                Classes = { "Primary" },
                Padding = new Thickness(10, 5),
                FontSize = 11.5
            };
            ToolTip.SetTip(applyBtn, "Apply this preset's brightness and contrast levels to your displays right now.");
            applyBtn.Click += (_, _) =>
            {
                var profile = ScreenBrightnessService.LoadConfig().Profiles.FirstOrDefault(p => p.Id == profileId);
                if (profile == null) return;
                Program.PlaySound("click");
                for (int i = 0; i < _containers.Length; i++) _containers[i].UserTouched = true;
                ScreenBrightnessService.ApplyProfileAsync(profile);
                RenderProfilesList();
                SetStatus($"Applied preset \"{profile.Name}\".", true);
            };
            actionBtns.Children.Add(applyBtn);

            var captureBtn = new Button
            {
                Content = "Copy current levels",
                Classes = { "Secondary" },
                Padding = new Thickness(9, 5),
                FontSize = 11.5
            };
            ToolTip.SetTip(captureBtn, "Puts the levels your screens have right now into this preset.");
            captureBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                string name = string.Empty;
                bool saved = MutateProfile(profileId, (_, profile) =>
                {
                    for (int i = 0; i < ScreenBrightnessService.MaxScreens; i++)
                    {
                        var t = GetOrAddTarget(profile, i);
                        t.Brightness = (int)Math.Round(_containers[i].BrightnessSlider.Value);
                        t.Contrast = (int)Math.Round(_containers[i].ContrastSlider.Value);
                    }
                    name = profile.Name;
                    return true;
                });
                if (!saved) return;
                ScreenBrightnessService.NotifyStateChanged();
                RenderProfilesList();
                SetStatus($"\"{name}\" now has the current levels.", true);
            };
            actionBtns.Children.Add(captureBtn);

            var deleteBtn = new Button
            {
                Content = "Delete",
                Classes = { "Danger" },
                Padding = new Thickness(9, 5),
                FontSize = 11.5,
                IsEnabled = view.CanDelete
            };
            ToolTip.SetTip(deleteBtn, "Delete this brightness preset.");
            deleteBtn.Click += async (_, _) =>
            {
                var before = ScreenBrightnessService.LoadConfig();
                var target = before.Profiles.FirstOrDefault(p => p.Id == profileId);
                if (target == null || before.Profiles.Count <= 1) return;
                Program.PlaySound("click");
                bool confirmed = await ConfirmActionAsync(
                    "Delete this preset?",
                    $"\"{target.Name}\" and its shortcut key are deleted. This cannot be undone.",
                    "Delete preset");
                if (!confirmed) return;

                Program.PlaySound("close");
                string name = target.Name;
                bool removed = MutateProfile(profileId, (cfg, profile) => cfg.Profiles.Count > 1 && cfg.Profiles.Remove(profile));
                if (!removed) return;
                ScreenBrightnessService.RegisterBrightnessHotkeys(); // frees the deleted preset's key
                ScreenBrightnessService.NotifyStateChanged();
                RenderProfilesList();
                SetStatus($"Removed preset \"{name}\".", true);
            };
            row.DeleteBtn = deleteBtn;
            actionBtns.Children.Add(deleteBtn);

            Grid.SetColumn(actionBtns, 1);
            cardHeaderGrid.Children.Add(actionBtns);
            rowStack.Children.Add(cardHeaderGrid);

            var togglesRow = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0)
            };

            var cycleGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 20, 0)
            };
            var cycleChk = new CheckBox
            {
                Content = "Use in Next / Previous",
                IsChecked = view.IncludeInCycle,
                FontSize = 11.5
            };
            ToolTip.SetTip(cycleChk, "The Next preset and Previous preset keys stop at this preset.");
            cycleChk.IsCheckedChanged += (_, _) =>
            {
                if (_suppressProfileRowEvents) return;
                bool include = cycleChk.IsChecked == true;
                MutateProfile(profileId, (_, profile) =>
                {
                    profile.IncludeInCycle = include;
                    return true;
                });
                ScreenBrightnessService.NotifyStateChanged();
                RenderProfilesList();
            };
            row.CycleChk = cycleChk;
            cycleGroup.Children.Add(cycleChk);
            cycleGroup.Children.Add(CreateHelpBadge("On: the Next preset and Previous preset keys include this one, going from darkest to brightest. Off: they skip it; you can still use its own key, the tray menu or Apply."));
            togglesRow.Children.Add(cycleGroup);

            var trayGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            var trayChk = new CheckBox
            {
                Content = "Show in tray menu (up to 3)",
                IsChecked = view.ShowInTrayQuickActions,
                FontSize = 11.5
            };
            ToolTip.SetTip(trayChk, "Show this preset in the KeyPulse tray menu (up to 3 presets).");
            trayChk.IsCheckedChanged += (_, _) =>
            {
                if (_suppressProfileRowEvents) return;
                bool pin = trayChk.IsChecked == true;
                bool overLimit = false;
                MutateProfile(profileId, (cfg, profile) =>
                {
                    if (pin)
                    {
                        int currentPinned = cfg.Profiles.Count(p => p.ShowInTrayQuickActions && p.Id != profile.Id);
                        if (currentPinned >= ScreenBrightnessService.MaxTrayQuickActions)
                        {
                            overLimit = true;
                            return false;
                        }
                    }
                    profile.ShowInTrayQuickActions = pin;
                    return true;
                });
                if (overLimit)
                {
                    _suppressProfileRowEvents = true;
                    try { trayChk.IsChecked = false; }
                    finally { _suppressProfileRowEvents = false; }
                    SetStatus("The tray menu has room for 3 presets. Untick another one first.", false);
                    return;
                }
                ScreenBrightnessService.NotifyStateChanged();
            };
            row.TrayChk = trayChk;
            trayGroup.Children.Add(trayChk);
            trayGroup.Children.Add(CreateHelpBadge("Puts this preset in the KeyPulse tray menu for one-click use (up to 3 presets)."));
            togglesRow.Children.Add(trayGroup);

            var hotkeyGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 20, 0)
            };
            hotkeyGroup.Children.Add(new TextBlock
            {
                Text = "Key:",
                FontSize = 11.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var hotkeyBox = CreateKeyDisplayBox(view.Hotkey);
            row.HotkeyBox = hotkeyBox;
            hotkeyGroup.Children.Add(hotkeyBox);
            togglesRow.Children.Add(hotkeyGroup);

            rowStack.Children.Add(togglesRow);

            var targetsGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", view.Targets.Count))),
                ColumnSpacing = 12
            };

            for (int colIdx = 0; colIdx < view.Targets.Count; colIdx++)
            {
                var tv = view.Targets[colIdx];
                int slotIdx = tv.SlotIndex;
                string slotTitle = tv.SlotTitle;
                bool lockRatio = tv.LockRatio;
                var th = new ProfileTargetHandle { SlotIndex = slotIdx };

                var slotStack = new StackPanel
                {
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var bRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var enableChk = new CheckBox
                {
                    Content = slotTitle,
                    IsChecked = tv.Enabled,
                    FontSize = 11.5,
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ToolTip.SetTip(enableChk, $"On: this preset changes {slotTitle}. Off: it leaves {slotTitle} as it is.");

                var bSlider = new Slider
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = tv.Brightness,
                    Width = 105,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Avalonia.Automation.AutomationProperties.SetName(bSlider, $"{slotTitle} brightness in this preset");
                ToolTip.SetTip(bSlider, lockRatio
                    ? $"{slotTitle} brightness and contrast in this preset."
                    : $"{slotTitle} brightness in this preset.");

                var bValText = new TextBlock
                {
                    FontSize = 11.5,
                    FontWeight = FontWeight.Bold,
                    MinWidth = 36,
                    Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                th.EnableChk = enableChk;
                th.BrightnessSlider = bSlider;
                th.BrightnessText = bValText;

                void PersistSliderValues()
                {
                    int b = (int)Math.Round(bSlider.Value);
                    int? c = th.ContrastSlider != null ? (int)Math.Round(th.ContrastSlider.Value) : null;
                    MutateProfile(profileId, (_, profile) =>
                    {
                        var t = GetOrAddTarget(profile, slotIdx);
                        t.Brightness = b;
                        if (lockRatio) t.Contrast = b;
                        else if (c.HasValue) t.Contrast = c.Value;
                        return true;
                    });
                    // The tray menu shows these levels; refresh it once the slider has settled.
                    _trayRefreshTimer.Stop();
                    _trayRefreshTimer.Start();
                }

                enableChk.IsCheckedChanged += (_, _) =>
                {
                    if (_suppressProfileRowEvents) return;
                    bool enabled = enableChk.IsChecked == true;
                    ApplyTargetEnabledVisuals(th, enabled, (int)Math.Round(bSlider.Value), th.ContrastSlider != null ? (int)Math.Round(th.ContrastSlider.Value) : 0);
                    MutateProfile(profileId, (_, profile) =>
                    {
                        GetOrAddTarget(profile, slotIdx).Enabled = enabled;
                        return true;
                    });
                    ScreenBrightnessService.NotifyStateChanged();
                };

                bSlider.PropertyChanged += (_, pe) =>
                {
                    if (pe.Property != RangeBase.ValueProperty) return;
                    int val = (int)Math.Round(bSlider.Value);
                    bValText.Text = $"{val}%";
                    if (_suppressProfileRowEvents || ReferenceEquals(_pressedSlider, bSlider)) return;
                    PersistSliderValues();
                };

                bSlider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => PersistSliderValues(), RoutingStrategies.Tunnel);
                bSlider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => PersistSliderValues(), RoutingStrategies.Tunnel);

                slotStack.Children.Add(WithHelp(enableChk, $"On: this preset changes {slotTitle}. Off: it leaves {slotTitle} as it is."));
                if (!lockRatio) bRow.Children.Add(LevelLabel("Brightness"));
                bRow.Children.Add(bSlider);
                bRow.Children.Add(bValText);
                slotStack.Children.Add(bRow);

                if (!lockRatio)
                {
                    var cRow = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    cRow.Children.Add(LevelLabel("Contrast"));

                    var cSlider = new Slider
                    {
                        Minimum = 0,
                        Maximum = 100,
                        Value = tv.Contrast,
                        Width = 105,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    ToolTip.SetTip(cSlider, $"{slotTitle} contrast in this preset.");
                    Avalonia.Automation.AutomationProperties.SetName(cSlider, $"{slotTitle} contrast in this preset");

                    var cValText = new TextBlock
                    {
                        FontSize = 11.5,
                        FontWeight = FontWeight.Bold,
                        MinWidth = 36,
                        Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC"),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    th.ContrastSlider = cSlider;
                    th.ContrastText = cValText;

                    cSlider.PropertyChanged += (_, pe) =>
                    {
                        if (pe.Property != RangeBase.ValueProperty) return;
                        int val = (int)Math.Round(cSlider.Value);
                        cValText.Text = $"{val}%";
                        if (_suppressProfileRowEvents || ReferenceEquals(_pressedSlider, cSlider)) return;
                        PersistSliderValues();
                    };

                    cSlider.AddHandler(InputElement.PointerReleasedEvent, (_, _) => PersistSliderValues(), RoutingStrategies.Tunnel);
                    cSlider.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => PersistSliderValues(), RoutingStrategies.Tunnel);

                    cRow.Children.Add(cSlider);
                    cRow.Children.Add(cValText);
                    slotStack.Children.Add(cRow);
                }

                ApplyTargetEnabledVisuals(th, tv.Enabled, tv.Brightness, tv.Contrast);
                row.Targets.Add(th);

                Grid.SetColumn(slotStack, colIdx);
                targetsGrid.Children.Add(slotStack);
            }

            rowStack.Children.Add(targetsGrid);
            card.Child = rowStack;
            return row;
        }

        private static TextBlock LevelLabel(string text) => new()
        {
            Text = text,
            FontSize = 11.5,
            Width = 64,
            Foreground = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center
        };

        private List<ScreenContainerView> _visibleCardsInOrder = new();

        private void SwapScreenCards(int slotA, int slotB)
        {
            if (!ScreenBrightnessService.SwapDisplayPositions(slotA, slotB)) return;
            _lastRenderedScreenConfig = string.Empty;
            UpdateVisibleScreenContainers(ScreenBrightnessService.GetImmediateCachedStates());
        }

        private void UpdateVisibleScreenContainers(IReadOnlyList<ScreenLiveState> states)
        {
            if (_containersGrid == null) return;

            // Audit #52: cards follow the order the user arranged (drag a card's grip onto another).
            var displayOrder = ScreenBrightnessService.GetDisplayOrder();
            var activeStates = states.Where(s => s.IsConnected)
                .OrderBy(s => { var i = displayOrder.IndexOf(s.SlotIndex); return i < 0 ? s.SlotIndex : i; })
                .ToList();
            if (activeStates.Count == 0 && states.Count > 0)
            {
                activeStates.Add(states[0]);
            }

            int activeCount = Math.Max(1, activeStates.Count);
            _gapGroup.IsVisible = activeCount > 1; // nothing to keep apart with one screen
            _visibleCardsInOrder = activeStates.Select(s => _containers[s.SlotIndex]).ToList();
            foreach (var v in _visibleCardsInOrder) v.DragHandle.IsVisible = activeCount > 1;
            string configKey = string.Join(",", activeStates.Select(s => $"{s.SlotIndex}:{s.IsConnected}:{s.IsLinkedToNext}"));

            if (configKey != _lastRenderedScreenConfig)
            {
                _lastRenderedScreenConfig = configKey;
                _containersGrid.Children.Clear();

                if (activeCount == 1)
                {
                    _containersGrid.ColumnDefinitions = new ColumnDefinitions("*");
                    int slotIdx = activeStates[0].SlotIndex;
                    var view = _containers[slotIdx];
                    view.RootCard.IsVisible = true;
                    Grid.SetColumn(view.RootCard, 0);
                    _containersGrid.Children.Add(view.RootCard);
                }
                else
                {
                    var colDefs = new List<string>();
                    for (int i = 0; i < activeCount; i++)
                    {
                        colDefs.Add("*");
                        if (i < activeCount - 1)
                        {
                            colDefs.Add("Auto");
                        }
                    }
                    _containersGrid.ColumnDefinitions = new ColumnDefinitions(string.Join(",", colDefs));

                    int gridCol = 0;
                    for (int i = 0; i < activeCount; i++)
                    {
                        var curState = activeStates[i];
                        int slotIdx = curState.SlotIndex;
                        var view = _containers[slotIdx];
                        view.RootCard.IsVisible = true;
                        Grid.SetColumn(view.RootCard, gridCol++);
                        _containersGrid.Children.Add(view.RootCard);

                        if (i < activeCount - 1)
                        {
                            var nextState = activeStates[i + 1];
                            var linkConnector = CreateInterDisplayLinkConnector(curState, nextState);
                            Grid.SetColumn(linkConnector, gridCol++);
                            _containersGrid.Children.Add(linkConnector);
                        }
                    }
                }
            }

            if (_masterBar != null)
            {
                _masterBar.IsVisible = activeCount > 1;
                if (activeCount > 1 && _masterSlider != null && !_isUserDraggingMaster)
                {
                    int avg = (int)Math.Round(activeStates.Average(s => s.Brightness));
                    _suppressMasterEvents = true;
                    _masterSlider!.Value = avg;
                    _lastMasterValue = avg;
                    if (_masterValueText != null) _masterValueText.Text = avg.ToString();
                    _suppressMasterEvents = false;
                }
            }
        }

        private Control CreateInterDisplayLinkConnector(ScreenLiveState leftState, ScreenLiveState rightState)
        {
            int leftSlot = leftState.SlotIndex;
            bool isLinked = leftState.IsLinkedToNext;

            var container = new Border
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(2, 0),
                ZIndex = 10
            };

            var syncBtn = new Button
            {
                Padding = new Thickness(7, 5),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(isLinked ? 1.5 : 1),
                Background = isLinked
                    ? ScreenBrightnessOverlayWindow.AppBrush("AppAccentStrongBrush", "#2563EB")
                    : ScreenBrightnessOverlayWindow.AppBrush("AppPanelRaisedBrush", "#1E293B"),
                BorderBrush = isLinked
                    ? ScreenBrightnessOverlayWindow.AppBrush("AppAccentBrush", "#60A5FA")
                    : ScreenBrightnessOverlayWindow.AppBrush("AppBorderStrongBrush", "#475569"),
                Cursor = new Cursor(StandardCursorType.Hand),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Spacing = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var arrowText = new TextBlock
            {
                Text = "⇄",
                FontSize = 14,
                FontWeight = FontWeight.ExtraBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = isLinked ? ScreenBrightnessOverlayWindow.AppBrush("AppOnAccentTextBrush", "#FFFFFF") : ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
            };

            var syncLabel = new TextBlock
            {
                Text = isLinked ? "LINKED" : "LINK",
                FontSize = 10,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = isLinked ? ScreenBrightnessOverlayWindow.AppBrush("AppOnAccentTextBrush", "#FFFFFF") : ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#94A3B8")
            };

            stack.Children.Add(arrowText);
            stack.Children.Add(syncLabel);
            syncBtn.Content = stack;

            string tip = isLinked
                ? $"{leftState.Nickname} and {rightState.Nickname} are linked: changing one changes both. Click to unlink."
                : $"Click to link {leftState.Nickname} and {rightState.Nickname}: changing one changes both.";
            ToolTip.SetTip(syncBtn, tip);

            syncBtn.Click += (_, _) =>
            {
                Program.PlaySound("click");
                bool newLinked = !leftState.IsLinkedToNext;
                ScreenBrightnessService.SetScreenLinkedToNext(leftSlot, newLinked);
            };

            container.Child = syncBtn;
            return container;
        }

        private void UpdateMasterBaselineFromScreens()
        {
            if (_masterSlider == null || _isUserDraggingMaster) return;
            var states = ScreenBrightnessService.GetImmediateCachedStates();
            var activeStates = states.Where(s => s.IsConnected).OrderBy(s => s.SlotIndex).ToList();
            if (activeStates.Count <= 1) return;

            int avg = (int)Math.Round(activeStates.Average(s => s.Brightness));
            _suppressMasterEvents = true;
            _masterSlider!.Value = avg;
            _lastMasterValue = avg;
            if (_masterValueText != null) _masterValueText.Text = avg.ToString();
            _suppressMasterEvents = false;
        }

        private async void OnWindowOpened(object? sender, EventArgs e)
        {
            try
            {
                await RefreshHardwareAsync();
            }
            catch (Exception ex) when (!ScreenBrightnessService.IsFatalException(ex))
            {
                Program.LogDebug($"[ScreenBrightnessWindow] OnWindowOpened failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private async Task RefreshHardwareAsync()
        {
            _liveReadCts?.Cancel();
            _liveReadCts?.Dispose();
            _liveReadCts = new CancellationTokenSource();
            var token = _liveReadCts.Token;

            SetStatus("Reading your screens…", true);
            try
            {
                var outcome = await ScreenBrightnessService.ReadAllScreensLiveOrCachedAsync(token);
                if (token.IsCancellationRequested) return;
                var liveStates = outcome.States;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    UpdateVisibleScreenContainers(liveStates);
                    int connected = 0;
                    foreach (var st in liveStates)
                    {
                        if (st.IsConnected) connected++;
                        if (st.SlotIndex < 0 || st.SlotIndex >= _containers.Length || _containers[st.SlotIndex] == null) continue;
                        ScreenContainerBuilder.ApplyLiveStateToContainer(_containers[st.SlotIndex], st, respectUserTouch: true);
                    }
                    RenderProfilesList();
                    RenderDirectHotkeysList();
                    if (outcome.IsFallback)
                        SetStatus("⚠️ Could not read your screens, so the last known levels are shown.", false);
                    else
                        SetStatus($"{connected} screen{(connected == 1 ? "" : "s")} connected.", true);
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (!ScreenBrightnessService.IsFatalException(ex))
            {
                Program.LogDebug($"[ScreenBrightnessWindow] RefreshHardwareAsync failed: {ex.GetType().Name}: {ex.Message}");
                if (token.IsCancellationRequested) return;
                try
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var cached = ScreenBrightnessService.GetCachedStatesSafe();
                        UpdateVisibleScreenContainers(cached);
                        foreach (var st in cached)
                        {
                            if (st.SlotIndex < 0 || st.SlotIndex >= _containers.Length || _containers[st.SlotIndex] == null) continue;
                            ScreenContainerBuilder.ApplyLiveStateToContainer(_containers[st.SlotIndex], st, respectUserTouch: true);
                        }
                        SetStatus("⚠️ Could not read your screens, so the last known levels are shown.", false);
                    });
                }
                catch (Exception inner) when (!ScreenBrightnessService.IsFatalException(inner))
                {
                    Program.LogDebug($"[ScreenBrightnessWindow] Cached fallback render failed: {inner.GetType().Name}: {inner.Message}");
                }
            }
        }

        private void OnServiceStateChanged()
        {
            void Update()
            {
                if (!ScreenBrightnessService.IsFeatureActive)
                {
                    Close();
                    return;
                }

                var cfg = ScreenBrightnessService.LoadConfig();
                if (_globalLockCheck != null && _globalLockCheck.IsChecked != cfg.GlobalLockBrightnessContrast)
                {
                    _suppressGlobalLockEvent = true;
                    _globalLockCheck.IsChecked = cfg.GlobalLockBrightnessContrast;
                    _suppressGlobalLockEvent = false;
                }

                if (_lockDifferentialCheck != null && _lockDifferentialCheck.IsChecked != cfg.LockMonitorDifferential)
                {
                    _suppressDifferentialCheckEvent = true;
                    _lockDifferentialCheck.IsChecked = cfg.LockMonitorDifferential;
                    _suppressDifferentialCheckEvent = false;
                }

                var states = ScreenBrightnessService.GetImmediateCachedStates();
                UpdateVisibleScreenContainers(states);
                foreach (var st in states)
                {
                    if (st.SlotIndex >= 0 && st.SlotIndex < _containers.Length && _containers[st.SlotIndex] != null)
                    {
                        ScreenContainerBuilder.SyncFromConfigState(_containers[st.SlotIndex], st);
                    }
                }

                if (!_isUserDraggingMaster)
                {
                    UpdateMasterBaselineFromScreens();
                }
                SyncAdvancedFromConfig(cfg);
                RenderProfilesList();
                RenderDirectHotkeysList();
                UpdateTakenHotkeysText();
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                Update();
            }
            else
            {
                Dispatcher.UIThread.Post(Update);
            }
        }

        private void UpdateTakenHotkeysText()
        {
            if (_takenHotkeysText == null) return;
            var taken = ScreenBrightnessService.DescribeTakenBrightnessHotkeys();
            _takenHotkeysText.Text = taken ?? string.Empty;
            _takenHotkeysText.IsVisible = taken != null;
        }

        private void SetStatus(string msg, bool ok)
        {
            if (_statusText != null)
            {
                _statusText.Text = msg;
                _statusText.Foreground = ScreenBrightnessOverlayWindow.AppBrush(
                    ok ? "AppTextMutedBrush" : "AppWarningBrush",
                    ok ? "#94A3B8" : "#F59E0B");
            }
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            ScreenBrightnessService.FlushConfig();
            ScreenBrightnessService.StateChanged -= OnServiceStateChanged;
            HideUndo();
            _liveReadCts?.Cancel();
            _liveReadCts?.Dispose();
            if (ReferenceEquals(_instance, this))
            {
                _instance = null;
            }
        }
    }
}
