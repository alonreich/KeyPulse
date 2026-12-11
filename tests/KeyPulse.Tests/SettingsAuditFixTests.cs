using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Settings audit (issues #1-#20) and crosshair items #51-#53: behaviour tests where the logic is
    /// testable, source guards for UI code the test host cannot run.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class SettingsAuditFixTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_settings_audit_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            ScreenBrightnessService.ResetToDefaults();
        }

        [TestCleanup]
        public void Cleanup()
        {
            ConfigStore.ConfigDirectory = null!;
            if (!string.IsNullOrEmpty(_sandbox) && Directory.Exists(_sandbox))
            {
                try { Directory.Delete(_sandbox, true); } catch { }
            }
        }

        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file));
        }

        // ---- #1 / #16: an options reset keeps consent, the on/off state and the crosshair ---------------

        [TestMethod]
        public void Audit1_OptionsResetKeepsConsentEnabledTrayClickAndCrosshair()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.Enabled = true;
            cfg.DisclaimerAccepted = true;
            cfg.TrayLeftClickOpensBrightness = true;
            cfg.StepDelta = 17;
            ScreenBrightnessService.SaveConfig(cfg);
            ScreenBrightnessService.SetCrosshairStyle(CrosshairStyle.Dot);
            ScreenBrightnessService.SetCrosshairThickness(5);
            ScreenBrightnessService.AddCrosshairGame("Game.exe");

            var after = ScreenBrightnessService.ResetOptionsToDefaults();

            Assert.IsTrue(after.Enabled, "Reset must not turn brightness control off.");
            Assert.IsTrue(after.DisclaimerAccepted, "Reset must not erase this PC's hardware consent.");
            Assert.IsTrue(after.TrayLeftClickOpensBrightness);
            Assert.AreEqual(5, after.StepDelta, "Brightness options themselves go back to their defaults.");
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(CrosshairStyle.Dot, s.Style);
            Assert.AreEqual(5, s.Thickness);
            CollectionAssert.AreEqual(new[] { "Game.exe" }, s.Games.ToArray());
        }

        [TestMethod]
        public void Audit1_EveryCallerUsesTheOptionsReset()
        {
            StringAssert.Contains(Source("MainWindow.Settings.cs"), "ScreenBrightnessService.ResetOptionsToDefaults()");
            StringAssert.Contains(Source("ScreenBrightnessWindow.cs"), "ScreenBrightnessService.ResetOptionsToDefaults()");
            Assert.IsFalse(Source("MainWindow.Settings.cs").Contains("ScreenBrightnessService.ResetToDefaults()"));
        }

        // ---- #2 / #3: update checks ------------------------------------------------------------------

        [TestMethod]
        public void Audit2_UpdateLoopAlwaysRunsAndReadsCurrentSettings()
        {
            var app = Source("App.axaml.cs");
            Assert.IsFalse(app.Contains("appCfg.AutoCheckForUpdates"), "The loop must not depend on the boot-time setting.");
            Assert.IsFalse(app.Contains("CheckForUpdatesOnBootAsync(mw, appCfg)"), "The first check must use the current settings.");
            StringAssert.Contains(app, "var currentCfg = ConfigStore.Load(out _, out _);");
            StringAssert.Contains(Source("MainWindow.Settings.cs"), "\"Check for updates automatically\"");
        }

        [TestMethod]
        public void Audit3_ChannelIsNeverGreyedOut()
        {
            var s = Source("MainWindow.Settings.cs");
            Assert.IsFalse(s.Contains("RefreshUpdateChannelInteractivity"));
            Assert.IsFalse(s.Contains("channelCombo.IsEnabled ="));
        }

        // ---- #4 / #5 / #6 / #7 / #8 -------------------------------------------------------------------

        [TestMethod]
        public void Audit4_SettingsFollowsBrightnessStateLive()
        {
            var s = Source("MainWindow.Settings.cs");
            StringAssert.Contains(s, "ScreenBrightnessService.StateChanged += OnBrightnessStateChanged;");
            StringAssert.Contains(s, "ScreenBrightnessService.StateChanged -= OnBrightnessStateChanged;");
            StringAssert.Contains(s, "SyncBrightnessUi();");
        }

        [TestMethod]
        public void Audit5_ResetNeverChangesStartupAndReportsFailures()
        {
            var s = Source("MainWindow.Settings.cs");
            Assert.IsFalse(s.Contains("StartupElevationService.SetStartup(true"), "Reset must not switch Start with Windows on.");
            StringAssert.Contains(s, "DesktopOrganizerService.ResetBehavioralDefaults(out var doError)");
            StringAssert.Contains(s, "Could not reset:");
        }

        [TestMethod]
        public void Audit6And7_WindowOwnershipAndHandOff()
        {
            var s = Source("MainWindow.Settings.cs");
            int start = s.IndexOf("public void Settings_Click", StringComparison.Ordinal);
            int end = s.IndexOf("double settingsW", start, StringComparison.Ordinal);
            Assert.IsFalse(s.Substring(start, end - start).Contains("this.Hide()"), "Settings must not hide the main window.");
            Assert.IsFalse(s.Contains("ScreenBrightnessWindow.OpenWindow(w)"), "Child windows must never be owned by Settings.");
            Assert.IsFalse(s.Contains("DesktopOrganizerWindow.OpenOrganizer(w)"));
            StringAssert.Contains(s, "HandOffTo(");
        }

        [TestMethod]
        public void Audit8_NoAdminTaskQueryOnTheUiThread()
        {
            Assert.IsFalse(Source("MainWindow.Settings.cs").Contains("Program.IsAdminTaskInstalled()"));
        }

        // ---- #9: hidden secrets need a password -------------------------------------------------------

        [TestMethod]
        public void Audit9_HiddenTargetsRequireAPassword()
        {
            StringAssert.Contains(Source("MainWindow.Settings.cs"), "requirePassword: Hotkeys.Any(h => h.IsTargetObfuscated)");
            StringAssert.Contains(Source("MainWindow.Backup.cs"), "IsVisible = !requirePassword");
        }

        // ---- #10: tabs and migration -----------------------------------------------------------------

        [TestMethod]
        public void Audit10_ThreeTabsAndLegacyMapping()
        {
            Assert.AreEqual(3, BackupService.SettingsTabCount);
            Assert.AreEqual(0, BackupService.MapLegacySettingsTab(0)); // General
            Assert.AreEqual(0, BackupService.MapLegacySettingsTab(1)); // Appearance -> General
            Assert.AreEqual(1, BackupService.MapLegacySettingsTab(2)); // Brightness -> Features
            Assert.AreEqual(1, BackupService.MapLegacySettingsTab(3)); // Desktop Organizer -> Features
            Assert.AreEqual(2, BackupService.MapLegacySettingsTab(4)); // Backup & Updates
            Assert.AreEqual(2, BackupService.MapLegacySettingsTab(9));
            Assert.AreEqual(0, BackupService.MapLegacySettingsTab(-3));
        }

        [TestMethod]
        public void Audit10_OldConfigTabIsMigratedOnce()
        {
            File.WriteAllText(Path.Combine(_sandbox!, "config.json"), "{\"SchemaVersion\":1,\"LastActiveSettingsTab\":3}");
            var cfg = ConfigStore.Load(out _, out _);
            Assert.AreEqual(1, cfg.LastActiveSettingsTab, "Old tab 3 (Desktop Organizer) is now Features.");
            Assert.AreEqual(2, cfg.SchemaVersion);

            Assert.IsTrue(ConfigStore.Save(cfg, out _));
            Assert.AreEqual(1, ConfigStore.Load(out _, out _).LastActiveSettingsTab, "A migrated tab must not be mapped twice.");
        }

        [TestMethod]
        public void Audit10_BackupTabLayoutIsRespected()
        {
            var config = new AppConfig();
            var legacy = new BackupPayload { LastActiveSettingsTab = 4 };
            BackupService.ApplyPreferences(legacy, config, v => v);
            Assert.AreEqual(2, config.LastActiveSettingsTab, "Old backups use the 5-tab layout.");

            var current = new BackupPayload { LastActiveSettingsTab = 1, SettingsTabLayout = BackupService.CurrentSettingsTabLayout };
            BackupService.ApplyPreferences(current, config, v => v);
            Assert.AreEqual(1, config.LastActiveSettingsTab);
        }

        // ---- #12 / #13 / #17 / #19 / #20 -------------------------------------------------------------

        [TestMethod]
        public void Audit12To20_UiGuards()
        {
            var s = Source("MainWindow.Settings.cs");
            StringAssert.Contains(s, "GroupName = \"KeyPulseTypingSpeed\"");
            StringAssert.Contains(s, "speedErrorText.IsVisible = false; // audit #19");
            StringAssert.Contains(s, "AutomationControlType.TabItem");
            StringAssert.Contains(s, "case Avalonia.Input.Key.Right:");
            StringAssert.Contains(s, "handleEscape: false");
            StringAssert.Contains(s, "_currentConfig.UseGoogleChromeForUrls = false;");
            Assert.IsFalse(s.Contains("UseGoogleChromeForUrls = (browserKeys[idx] == \"Chrome\")"));
            Assert.IsFalse(s.Contains("Search Results for"));
            StringAssert.Contains(Source("MainWindow.axaml.cs"), "if (handleEscape)");
        }

        // ---- #52: always on the main screen ----------------------------------------------------------

        private static readonly GamingCrosshair.PixelRect Primary = new(0, 0, 1920, 1080);

        [TestMethod]
        public void Crosshair52_DefaultIsTheCentreOfTheMainScreen()
        {
            // A window stretched over two screens used to put the crosshair on the seam.
            var spanning = new GamingCrosshair.PixelRect(0, 0, 3840, 1080);
            Assert.AreEqual((960, 540), GamingCrosshair.ChooseCentre(Primary, spanning, GamingCrosshair.PositionScreen));
            Assert.AreEqual((960, 540), GamingCrosshair.ChooseCentre(Primary, null, GamingCrosshair.PositionScreen));
        }

        [TestMethod]
        public void Crosshair52_GameWindowModeNeverLeavesTheMainScreen()
        {
            var windowed = new GamingCrosshair.PixelRect(100, 100, 1380, 820);
            Assert.AreEqual((740, 460), GamingCrosshair.ChooseCentre(Primary, windowed, GamingCrosshair.PositionGame));

            var spanning = new GamingCrosshair.PixelRect(-1920, 0, 1920, 1080);
            Assert.AreEqual((960, 540), GamingCrosshair.ChooseCentre(Primary, spanning, GamingCrosshair.PositionGame), "Spanning windows fall back to the main screen.");

            var otherScreen = new GamingCrosshair.PixelRect(1920, 0, 3840, 1080);
            Assert.AreEqual((960, 540), GamingCrosshair.ChooseCentre(Primary, otherScreen, GamingCrosshair.PositionGame));

            var secondaryLeftPrimary = new GamingCrosshair.PixelRect(1920, 0, 4480, 1440);
            Assert.AreEqual((3200, 720), GamingCrosshair.ChooseCentre(secondaryLeftPrimary, null, GamingCrosshair.PositionGame));
        }

        [TestMethod]
        public void Crosshair52_OverlayUsesOnlyThePrimaryMonitor()
        {
            var o = Source("GamingCrosshairOverlay.cs");
            StringAssert.Contains(o, "MONITOR_DEFAULTTOPRIMARY");
            StringAssert.Contains(o, "GamingCrosshair.ChooseCentre(primary, client, position)");
            Assert.IsFalse(o.Contains("MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST)"));
        }

        // ---- #51: exclusive fullscreen is detected and explained ---------------------------------------

        [TestMethod]
        public void Crosshair51_ExclusiveFullscreenIsDetectedAndExplained()
        {
            var o = Source("GamingCrosshairOverlay.cs");
            StringAssert.Contains(o, "SHQueryUserNotificationState");
            StringAssert.Contains(o, "QUNS_RUNNING_D3D_FULL_SCREEN = 3");
            StringAssert.Contains(Source("CrosshairSettingsWindow.cs"), "Windowed Fullscreen");
            StringAssert.Contains(Source("App.axaml.cs"), "GamingCrosshairOverlay.ExclusiveFullscreenGame");
        }

        // ---- #53: new options persist and render ----------------------------------------------------

        [TestMethod]
        public void Crosshair53_NewOptionsPersistAndClamp()
        {
            ScreenBrightnessService.SetCrosshairThickness(35);
            ScreenBrightnessService.SetCrosshairGap(90);
            ScreenBrightnessService.SetCrosshairOutline(false);
            ScreenBrightnessService.SetCrosshairOpacity(3);
            ScreenBrightnessService.SetCrosshairPosition("game");
            ScreenBrightnessService.SetCrosshairCoreColor("#123456");
            ScreenBrightnessService.SetCrosshairEdgeColor("#FFFFFF");

            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(35, s.Thickness);
            Assert.AreEqual(90, s.Gap);
            Assert.IsFalse(s.Outline);
            Assert.AreEqual(GamingCrosshair.MinOpacity, s.Opacity, "Opacity is clamped to 10-100.");
            Assert.AreEqual(GamingCrosshair.PositionGame, s.Position);
            Assert.AreEqual(0xFF123456u, s.Colors.Core);
            Assert.AreEqual(0xFFFFFFFFu, s.Colors.Edge);
            Assert.IsTrue(s.Enabled, "Changing the look turns the crosshair on, like the tray options.");

            ScreenBrightnessService.SetCrosshairEdgeColor(null);
            Assert.IsFalse(ScreenBrightnessService.GetCrosshairSettings().Colors.HasEdge);

            ScreenBrightnessService.AddCrosshairGame("Fortnite.exe");
            ScreenBrightnessService.ResetCrosshairToDefaults();
            s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(GamingCrosshair.DefaultThickness, s.Thickness);
            Assert.IsTrue(s.Outline);
            Assert.AreEqual(100, s.Opacity);
            Assert.AreEqual(GamingCrosshair.PositionScreen, s.Position);
            Assert.AreEqual(1, s.Games.Count, "Crosshair reset keeps the games list.");

            var clone = ScreenBrightnessService.CloneConfig(new ScreenBrightnessConfig { CrosshairThickness = 4, CrosshairGap = 2, CrosshairThicknessPercent = 81, CrosshairGapPercent = 33, CrosshairSizePercent = 12, CrosshairDotPercent = 7, CrosshairOutline = false, CrosshairOpacity = 60, CrosshairPosition = "Game" });
            Assert.AreEqual(4, clone.CrosshairThickness);
            Assert.AreEqual(2, clone.CrosshairGap);
            Assert.AreEqual((81, 33, 12, 7), (clone.CrosshairThicknessPercent, clone.CrosshairGapPercent, clone.CrosshairSizePercent, clone.CrosshairDotPercent));
            Assert.IsFalse(clone.CrosshairOutline);
            Assert.AreEqual(60, clone.CrosshairOpacity);
            Assert.AreEqual("Game", clone.CrosshairPosition);
        }

        [TestMethod]
        public void Crosshair53_DefaultRenderIsUnchanged()
        {
            var colors = new CrosshairColors(0xFF39FF14);
            foreach (var (style, _) in GamingCrosshair.Styles)
            {
                var a = GamingCrosshair.Render(style, colors, 3.0, GamingCrosshair.DefaultDotSize);
                var b = GamingCrosshair.Render(style, colors, 3.0, GamingCrosshair.DefaultDotSize, GamingCrosshair.DefaultThickness, GamingCrosshair.DefaultGap, true, 100);
                Assert.AreEqual(a.Size, b.Size, style.ToString());
                CollectionAssert.AreEqual(a.Pixels, b.Pixels, style + ": defaults must draw exactly what they drew before.");
            }
        }

        [TestMethod]
        public void Crosshair53_ThicknessGapOutlineAndOpacityChangeTheDrawing()
        {
            var colors = new CrosshairColors(0xFF39FF14);
            int CoverageOf(CrosshairBitmap bmp) => bmp.Pixels.Count(p => (p >> 24) != 0);
            int CoreOf(CrosshairBitmap bmp) => bmp.Pixels.Count(p => p == 0xFF39FF14);

            var normal = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 60, 56, true, 100);
            var thick = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 100, 56, true, 100);
            var thin = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 40, 56, true, 100);
            Assert.IsTrue(CoreOf(thick) > CoreOf(normal) && CoreOf(normal) > CoreOf(thin), "Thickness changes the line width.");

            var wide = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 60, 100, true, 100);
            int c = normal.Size / 2;
            Assert.IsTrue(wide.Size > normal.Size, "A wider gap pushes the lines out.");
            Assert.AreEqual(0u, wide[wide.Size / 2 + 6, wide.Size / 2] >> 24, "The wider gap is empty 6 px from the centre.");
            Assert.AreNotEqual(0u, normal[c + 6, c] >> 24, "With the normal gap the outline is already there 6 px out.");
            Assert.AreNotEqual(0u, normal[c + 9, c] >> 24, "Normal gap: line starts 2.5 units out.");

            var noOutline = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 60, 56, false, 100);
            Assert.IsFalse(noOutline.Pixels.Any(p => p == 0xFF000000), "No outline: no black pixels.");
            Assert.IsTrue(CoverageOf(noOutline) < CoverageOf(normal));

            var faded = GamingCrosshair.Render(CrosshairStyle.ClassicCross, colors, 3.0, GamingCrosshair.DefaultDotSize, 60, 56, true, 50);
            uint centreLine = faded[c + 12, c];
            Assert.AreEqual(128u, centreLine >> 24, "50% opacity halves the alpha.");
            Assert.IsTrue(((centreLine >> 8) & 0xFF) <= (centreLine >> 24), "Pixels stay premultiplied.");
        }

        [TestMethod]
        public void Crosshair53_HexAndHueHelpers()
        {
            Assert.IsTrue(GamingCrosshair.IsValidHex("#39FF14"));
            Assert.IsTrue(GamingCrosshair.IsValidHex("39ff14"));
            Assert.IsFalse(GamingCrosshair.IsValidHex("#39FF1"));
            Assert.IsFalse(GamingCrosshair.IsValidHex("green"));
            Assert.AreEqual(0xFFFF0000u, GamingCrosshair.FromHue(0));
            Assert.AreEqual(0xFF00FF00u, GamingCrosshair.FromHue(120));
            Assert.AreEqual(0xFF0000FFu, GamingCrosshair.FromHue(240));
            Assert.AreEqual(0xFFFF0000u, GamingCrosshair.FromHue(360));
        }
    }
}
