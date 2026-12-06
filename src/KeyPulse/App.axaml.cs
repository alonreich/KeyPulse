using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace KeyPulse;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public bool IsExiting { get; private set; }

    internal const int ExitBusLockTimeoutMs = 1500;

    public static MainWindow? HiddenWindow;

    /// <summary>ISSUE_21: honour the user's Light / Dark / System choice.</summary>
    public static void ApplyTheme(string? theme)
    {
        var app = Current;
        if (app == null) return;

        app.RequestedThemeVariant = theme switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    /// <summary>
    /// ISSUE_7: the tray tooltip is the only surface a user sees when KeyPulse starts hidden, so it
    /// has to say when shortcuts are not working.
    /// </summary>
    public static void UpdateTrayStatus(int active, int inactive)
    {
        _lastTrayActive = active;
        _lastTrayInactive = inactive;
        _hasTrayCounts = true;
        RefreshTrayTooltip();
    }

    private static int _lastTrayActive;
    private static int _lastTrayInactive;
    private static bool _hasTrayCounts;

    /// <summary>F7: the tooltip also says when Focus Mode is on, so a dark second screen is never a mystery.</summary>
    private static void RefreshTrayTooltip()
    {
        try
        {
            var current = Current;
            if (current == null || !_hasTrayCounts) return;

            var icons = TrayIcon.GetIcons(current);
            if (icons == null || icons.Count == 0) return;

            if (!icons[0].IsVisible) icons[0].IsVisible = true;

            var text = _lastTrayInactive > 0
                ? $"KeyPulse - {_lastTrayActive} working, {_lastTrayInactive} NOT working (click to fix)"
                : $"KeyPulse - {_lastTrayActive} shortcut{(_lastTrayActive == 1 ? "" : "s")} working";
            if (ScreenBrightnessService.IsFeatureActive && ScreenBrightnessService.IsFocusModeActive)
            {
                var cfg = ScreenBrightnessService.LoadConfig();
                text += $" - {ScreenBrightnessService.FocusModeDisplayName(cfg)} on";
            }
            icons[0].ToolTipText = text;
        }
        catch
        {
        }
    }

    private static List<HotkeyEntry>? _lastQuickActionHotkeys;
    private static bool _brightnessHookRegistered;

    public static void UpdateTrayQuickActions(IEnumerable<HotkeyEntry>? hotkeys)
    {
        try
        {
            var current = Current as App;
            if (current == null) return;

            if (!_brightnessHookRegistered)
            {
                _brightnessHookRegistered = true;
                ScreenBrightnessService.StateChanged += () =>
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        UpdateTrayQuickActions(null);
                        RefreshTrayTooltip();
                    });
                };
            }

            if (hotkeys != null)
            {
                _lastQuickActionHotkeys = new List<HotkeyEntry>(hotkeys);
            }

            var icons = TrayIcon.GetIcons(current);
            if (icons == null || icons.Count == 0) return;

            var trayIcon = icons[0];
            if (trayIcon.Menu == null)
            {
                trayIcon.Menu = new NativeMenu();
            }

            trayIcon.Menu.Items.Clear();

            // Flat menu: one click opens the slider; presets sit right under it (no submenu, no second header).
            if (ScreenBrightnessService.IsFeatureActive)
            {
                var sliderItem = new NativeMenuItem("Brightness slider");
                sliderItem.Click += current.ScreenBrightnessOverlay_Clicked;
                trayIcon.Menu.Items.Add(sliderItem);

                var sbConfig = ScreenBrightnessService.LoadConfig();
                foreach (var profile in ScreenBrightnessService.GetTrayQuickActionProfiles(sbConfig))
                {
                    var capturedProfile = profile;
                    string prefix = profile.Id == sbConfig.LastCycleProfileId ? "    ✓ " : "       ";
                    var pItem = new NativeMenuItem(prefix + ScreenBrightnessService.FormatProfileSummary(capturedProfile, sbConfig));
                    pItem.Click += (s, e) => ScreenBrightnessService.ApplyProfileAsync(capturedProfile);
                    trayIcon.Menu.Items.Add(pItem);
                }

                // F1/F7: Focus Mode toggle with a checkmark while it is on.
                var focusName = ScreenBrightnessService.FocusModeDisplayName(sbConfig);
                var focusKey = string.IsNullOrWhiteSpace(sbConfig.FocusModeHotkey) ? string.Empty : $" ({HotkeyManager.DescribeComboList(sbConfig.FocusModeHotkey)})";
                var focusItem = new NativeMenuItem((sbConfig.FocusModeActive ? "    ✓ " : "       ") + focusName + focusKey);
                focusItem.Click += (s, e) => ScreenBrightnessService.ToggleFocusMode();
                trayIcon.Menu.Items.Add(focusItem);
                trayIcon.Menu.Items.Add(BuildGamingModeMenu());
                trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
            }

            var orgItem = new NativeMenuItem("Desktop Organizer");
            orgItem.Click += current.DesktopOrganizer_Clicked;
            trayIcon.Menu.Items.Add(orgItem);
            trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());

            var quickActions = (_lastQuickActionHotkeys ?? Enumerable.Empty<HotkeyEntry>())
                .Where(h => h.AddToQuickActionMenu && h.IsEnabled)
                .ToList();

            if (quickActions.Count > 0)
            {
                var headerItem = new NativeMenuItem("Quick actions") { IsEnabled = false };
                trayIcon.Menu.Items.Add(headerItem);

                foreach (var entry in quickActions)
                {
                    var title = "  " + FormatQuickActionTitle(entry);
                    var item = new NativeMenuItem(title);
                    var captured = entry;
                    item.Click += (s, e) => ExecuteQuickAction(captured);
                    trayIcon.Menu.Items.Add(item);
                }

                trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());
            }

            var openItem = new NativeMenuItem("Custom Shortcut Keys");
            openItem.Click += current.OpenKeybinds_Clicked;
            trayIcon.Menu.Items.Add(openItem);

            var settingsItem = new NativeMenuItem("Settings");
            settingsItem.Click += current.OpenSettings_Clicked;
            trayIcon.Menu.Items.Add(settingsItem);

            trayIcon.Menu.Items.Add(new NativeMenuItemSeparator());

            var exitItem = new NativeMenuItem("Exit KeyPulse");
            exitItem.Click += current.Exit_Clicked;
            trayIcon.Menu.Items.Add(exitItem);
        }
        catch (Exception ex)
        {
            KeyPulse.Program.LogCrash("UpdateTrayQuickActions failed: " + ex);
        }
    }

    private const string Checked = "✓ ";
    private const string Unchecked = "    ";

    /// <summary>
    /// Tray > Gaming Mode: every crosshair option. Only added while brightness control is active (the
    /// caller's block), so it appears once the display disclaimer was accepted.
    /// </summary>
    internal static NativeMenuItem BuildGamingModeMenu()
    {
        var s = ScreenBrightnessService.GetCrosshairSettings();
        var menu = new NativeMenu();

        var toggle = new NativeMenuItem((s.Enabled ? Checked : Unchecked) + "Crosshair");
        toggle.Click += (_, _) => ScreenBrightnessService.SetCrosshairEnabled(!s.Enabled);
        menu.Items.Add(toggle);
        menu.Items.Add(new NativeMenuItemSeparator());

        menu.Items.Add(new NativeMenuItem("Style") { IsEnabled = false });
        foreach (var (style, name) in GamingCrosshair.Styles)
        {
            var captured = style;
            var item = new NativeMenuItem((s.Style == style ? Checked : Unchecked) + name);
            item.Click += (_, _) => ScreenBrightnessService.SetCrosshairStyle(captured);
            menu.Items.Add(item);
        }
        menu.Items.Add(new NativeMenuItemSeparator());

        menu.Items.Add(new NativeMenuItem("Colour") { IsEnabled = false });
        foreach (var (name, hex) in GamingCrosshair.Palette)
        {
            var captured = hex;
            bool selected = s.Color == GamingCrosshair.ParseColor(hex);
            var item = new NativeMenuItem((selected ? Checked : Unchecked) + name);
            item.Click += (_, _) => ScreenBrightnessService.SetCrosshairColor(captured);
            menu.Items.Add(item);
        }
        var auto = new NativeMenuItem((s.AutoContrast ? Checked : Unchecked) + "Automatic contrast");
        auto.Click += (_, _) => ScreenBrightnessService.SetCrosshairAutoContrast(!s.AutoContrast);
        menu.Items.Add(auto);
        menu.Items.Add(new NativeMenuItemSeparator());

        var onlyGames = new NativeMenuItem((s.OnlyInGames ? Checked : Unchecked) + "Only while a listed game is in front");
        onlyGames.Click += (_, _) => ScreenBrightnessService.SetCrosshairOnlyInGames(!s.OnlyInGames);
        menu.Items.Add(onlyGames);

        menu.Items.Add(new NativeMenuItem("Games") { IsEnabled = false });
        foreach (var game in s.Games)
        {
            var captured = game;
            var item = new NativeMenuItem(Unchecked + "Remove " + System.IO.Path.GetFileNameWithoutExtension(game));
            item.Click += (_, _) => ScreenBrightnessService.RemoveCrosshairGame(captured);
            menu.Items.Add(item);
        }
        var candidate = GamingCrosshairOverlay.LastGameCandidate;
        if (candidate != null && !GamingCrosshair.IsListedGame(candidate, s.Games))
        {
            var add = new NativeMenuItem(Unchecked + "Add " + System.IO.Path.GetFileNameWithoutExtension(candidate));
            add.Click += (_, _) => ScreenBrightnessService.AddCrosshairGame(candidate);
            menu.Items.Add(add);
        }
        else if (s.Games.Count == 0)
        {
            menu.Items.Add(new NativeMenuItem(Unchecked + "Open a game, then come back here to add it") { IsEnabled = false });
        }
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem("Games must run in borderless or windowed mode") { IsEnabled = false });

        return new NativeMenuItem("Gaming Mode") { Menu = menu };
    }

    public static void ExecuteQuickAction(HotkeyEntry entry)
    {
        try
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var mw = desktop.MainWindow as MainWindow ?? HiddenWindow;
                if (mw != null)
                {
                    if (entry.Action == ActionType.TypeText || entry.Action == ActionType.InsertText)
                    {
                        Task.Run(async () =>
                        {
                            await Task.Delay(180);
                            mw.ExecuteAction(entry);
                        });
                    }
                    else
                    {
                        Task.Run(() => mw.ExecuteAction(entry));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            KeyPulse.Program.LogCrash($"ExecuteQuickAction failed for {entry.ActionTitle}: {ex}");
        }
    }

    private static string FormatQuickActionTitle(HotkeyEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.DisplayName))
        {
            var comboHint = entry.KeyCombinationsDisplay;
            return !string.IsNullOrWhiteSpace(comboHint) && comboHint != "No hotkey (Manual)"
                ? $"{entry.DisplayName} ({comboHint})"
                : entry.DisplayName;
        }

        if (entry.IsTargetObfuscated)
        {
            var comboHint = entry.KeyCombinationsDisplay;
            return string.IsNullOrWhiteSpace(comboHint) || comboHint == "No hotkey (Manual)"
                ? $"{entry.ActionDisplay} (Protected)"
                : $"{entry.ActionDisplay} ({comboHint})";
        }

        string actionDesc;
        switch (entry.Action)
        {
            case ActionType.OpenFolder:
            {
                var folder = (entry.Target ?? string.Empty).Trim().Trim('"').TrimEnd('\\', '/');
                var name = Path.GetFileName(folder);
                if (string.IsNullOrWhiteSpace(name)) name = folder;
                actionDesc = string.IsNullOrWhiteSpace(name) ? "Open Folder" : $"Open {name}";
                break;
            }
            case ActionType.LaunchProgram:
            {
                var raw = (entry.Target ?? string.Empty).Trim().Trim('"');
                var name = string.Empty;
                try
                {
                    if (MainWindow.TryResolveLaunchTarget(raw, out var resolvedFile, out _, out _))
                    {
                        name = Path.GetFileNameWithoutExtension(resolvedFile);
                    }
                    else
                    {
                        var firstToken = raw.Split(' ')[0].Trim('"');
                        name = Path.GetFileNameWithoutExtension(firstToken);
                    }
                }
                catch { }

                if (string.IsNullOrWhiteSpace(name)) name = "Program";
                actionDesc = $"Launch {name}";
                break;
            }
            case ActionType.BrowseChrome:
            {
                var url = (entry.Target ?? string.Empty).Trim();
                string displayUrl = url;
                try
                {
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    {
                        displayUrl = uri.Host + (uri.PathAndQuery.Length > 1 && uri.PathAndQuery != "/" ? uri.PathAndQuery : "");
                    }
                }
                catch { }

                if (displayUrl.Length > 28) displayUrl = displayUrl.Substring(0, 25) + "...";
                actionDesc = string.IsNullOrWhiteSpace(displayUrl) ? "Open Web Link" : $"Open {displayUrl}";
                break;
            }
            case ActionType.TypeText:
            case ActionType.InsertText:
            {
                var snippet = (entry.Target ?? string.Empty).Trim().Replace("\r\n", " ").Replace("\n", " ");
                if (snippet.Length > 24) snippet = snippet.Substring(0, 21) + "...";
                var verb = entry.Action == ActionType.TypeText ? "Type" : "Paste";
                actionDesc = string.IsNullOrWhiteSpace(snippet) ? $"{verb} text" : $"{verb} \"{snippet}\"";
                break;
            }
            default:
                actionDesc = entry.ActionDisplay;
                break;
        }

        var combosDisplay = entry.KeyCombinationsDisplay;
        return string.IsNullOrWhiteSpace(combosDisplay) || combosDisplay == "No hotkey (Manual)"
            ? actionDesc
            : $"{actionDesc} ({combosDisplay})";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        KeyPulse.Program.LogDebug("OnFrameworkInitializationCompleted started");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = System.Environment.GetCommandLineArgs();
            KeyPulse.Program.LogDebug("Args: " + string.Join(", ", args));

            if (System.Linq.Enumerable.Contains(args, "--uninstall"))
            {
                desktop.MainWindow = new SetupWindow(true);
                KeyPulse.Program.LogDebug("Set SetupWindow(uninstall)");
            }
            else if (System.Linq.Enumerable.Contains(args, "--update-worker") || System.Linq.Enumerable.Contains(args, "--update"))
            {
                desktop.MainWindow = new SetupWindow(false, isUpdate: true);
                KeyPulse.Program.LogDebug("Set SetupWindow(update)");
            }
            else if (System.Linq.Enumerable.Contains(args, "--install-worker") || (!KeyPulse.Program.IsRunningFromInstallPath() && !KeyPulse.Program.IsDevMode))
            {
                desktop.MainWindow = new SetupWindow(false, isUpdate: false);
                KeyPulse.Program.LogDebug("Set SetupWindow(install)");
            }
            else
            {
                desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;

                var startHidden = System.Linq.Enumerable.Contains(args, "--hidden");
                var mw = new MainWindow(startHidden);
                if (startHidden) HiddenWindow = mw;
                desktop.MainWindow = mw;

                Program.StartExitRequestListener(() =>
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Exit_Clicked(null, System.EventArgs.Empty));
                });

                Program.StartOpenWindowRequestListener(() =>
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        OpenKeybinds_Clicked(null, System.EventArgs.Empty);
                        mw.ConsumeStagedAdd();
                    });
                });

                IpcService.StartServer(target =>
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        OpenKeybinds_Clicked(null, System.EventArgs.Empty);
                        if (!string.IsNullOrWhiteSpace(target))
                        {
                            mw.StageExternalAdd(target);
                        }
                    });
                });

                if (Program.PendingAddTarget != null)
                {
                    var staged = Program.PendingAddTarget;
                    Program.PendingAddTarget = null;
                    mw.StageExternalAdd(staged);
                }

                DesktopOrganizerService.EnsureAutoSnapshotScheduler();
                GamingCrosshairOverlay.CandidateChanged += () => UpdateTrayQuickActions(null);
                GamingCrosshairOverlay.Start();
                _ = DesktopOrganizerService.LogDesktopShellHealthAsync();
                _ = System.Threading.Tasks.Task.Run(async () =>
                {
                    await System.Threading.Tasks.Task.Delay(15000);
                    Program.ClearPostUpdateCanary();
                });

                var appCfg = ConfigStore.Load(out _, out _);
                if (!Program.IsDevMode && appCfg.AutoCheckForUpdates)
                {
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(TimeSpan.FromMinutes(10));
                        await CheckForUpdatesOnBootAsync(mw, appCfg);
                        while (true)
                        {
                            await System.Threading.Tasks.Task.Delay(TimeSpan.FromHours(24));
                            var currentCfg = ConfigStore.Load(out _, out _);
                            if (currentCfg.AutoCheckForUpdates)
                            {
                                await CheckForUpdatesOnBootAsync(mw, currentCfg);
                            }
                        }
                    });
                }

                KeyPulse.Program.LogDebug("Set MainWindow");
            }
        }
        else
        {
            KeyPulse.Program.LogDebug("Not IClassicDesktopStyleApplicationLifetime");
        }

        base.OnFrameworkInitializationCompleted();
        KeyPulse.Program.LogDebug("OnFrameworkInitializationCompleted finished");
    }

    private static async System.Threading.Tasks.Task CheckForUpdatesOnBootAsync(MainWindow mw, AppConfig config)
    {
        try
        {
            var result = await UpdateChecker.CheckAsync(config.UpdateChannel ?? "Stable");
            if (result.Succeeded && result.UpdateAvailable)
            {
                if (!string.IsNullOrWhiteSpace(config.SkippedUpdateVersion) &&
                    string.Equals(result.LatestVersion, config.SkippedUpdateVersion, System.StringComparison.OrdinalIgnoreCase))
                {
                    KeyPulse.Program.LogDebug($"Update {result.LatestVersion} skipped by user preference.");
                    return;
                }

                if (mw.IsHiddenOnLaunch)
                {
                    mw.PendingUpdateResult = result;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        var app = Current as App;
                        if (app != null)
                        {
                            var icons = TrayIcon.GetIcons(app);
                            if (icons != null && icons.Count > 0)
                            {
                                icons[0].ToolTipText = $"KeyPulse (v{result.LatestVersion} update available - open Custom Shortcut Keys from the tray to view)";
                            }
                        }
                    });
                    return;
                }

                mw.ShowUpdateNotification(result);
            }
        }
        catch (System.Exception ex)
        {
            KeyPulse.Program.LogDebug("Boot update check failed: " + ex.Message);
        }
    }

    public void OpenKeybinds_Clicked(object? sender, System.EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mw = desktop.MainWindow as MainWindow ?? HiddenWindow;
            if (mw != null)
            {
                if (desktop.MainWindow == null) desktop.MainWindow = mw;
                mw.BringToFront();
            }
        }
    }

    /// <summary>
    /// Left-click on the tray icon: Custom Shortcut Keys by default, or the Brightness slider when the
    /// user chose that in Settings > Brightness (and brightness control is on).
    /// </summary>
    public void TrayIcon_LeftClicked(object? sender, System.EventArgs e)
    {
        if (ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness())
        {
            ScreenBrightnessOverlay_Clicked(sender, e);
        }
        else
        {
            OpenKeybinds_Clicked(sender, e);
        }
    }

    public void ScreenBrightnessOverlay_Clicked(object? sender, System.EventArgs e)
    {
        ScreenBrightnessOverlayWindow.ShowOverlay();
    }

    public void ScreenBrightnessWindow_Clicked(object? sender, System.EventArgs e)
    {
        ScreenBrightnessWindow.OpenWindow(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.MainWindow : null);
    }

    public void DesktopOrganizer_Clicked(object? sender, System.EventArgs e)
    {
        DesktopOrganizerWindow.OpenOrganizer(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.MainWindow : null);
    }

    public void OpenSettings_Clicked(object? sender, System.EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && (desktop.MainWindow as MainWindow ?? HiddenWindow) is MainWindow mw)
        {
            mw.Settings_Click(null, new Avalonia.Interactivity.RoutedEventArgs());
        }
    }

    public void Exit_Clicked(object? sender, System.EventArgs e)
    {
        IsExiting = true;
        ConfigStore.Flush();
        ScreenBrightnessService.FlushConfig();
        // Short wait: a single DDC transaction finishes well within it, and if one is still running
        // the handles are left for process teardown instead of being destroyed mid-transaction.
        try { ScreenBrightnessService.InvalidateAllSessions(ExitBusLockTimeoutMs); } catch { }
        IpcService.StopServer();
        InputSimulator.CancelTyping();
        HotkeyManager.DisableCaptureHook();
        Program.StopOpenWindowRequestListener();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }
}
