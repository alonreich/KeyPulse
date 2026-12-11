using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// The 38-item settings overhaul and the media-key recording fix: behaviour tests where the logic is testable,
    /// source guards for UI code the test host cannot run.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class SettingsOverhaulTests
    {
        private const uint Ctrl = HotkeyManager.ModCtrl, Alt = HotkeyManager.ModAlt, Shift = HotkeyManager.ModShift;
        private const uint VkLCtrl = 0xA2, VkLAlt = 0xA4, VkLShift = 0xA0, VkPlayPause = 0xB3;

        private string _sandbox = string.Empty;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_overhaul_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            ScreenBrightnessService.ResetToDefaults();
            ScreenBrightnessService.ConsumeLoadNotice();
        }

        [TestCleanup]
        public void Cleanup()
        {
            ScreenBrightnessService.BackgroundSavesForTesting = null;
            ScreenBrightnessService.SaveRetryDelayMs = 10_000;
            ScreenBrightnessService.InvalidateConfigCache();
            ConfigStore.ConfigDirectory = null!;
            try { Directory.Delete(_sandbox, true); } catch { }
        }

        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file)).Replace("\r\n", "\n");
        }

        // ---- Recording media keys ------------------------------------------------------------------------

        [TestMethod]
        public void MediaKey_StaysWhenHeldModifiersKeepRepeating()
        {
            // Razer and others: Play/Pause comes from a second keyboard device, so the held Ctrl / Alt keep repeating after it.
            var s = new ShortcutCaptureSession();
            Assert.AreEqual("Ctrl+", s.KeyDown(VkLCtrl, 0).Text);
            Assert.AreEqual("Ctrl+Alt+", s.KeyDown(VkLAlt, Ctrl).Text);

            var done = s.KeyDown(VkPlayPause, Ctrl | Alt);
            Assert.AreEqual(ShortcutCaptureKind.Complete, done.Kind);
            Assert.AreEqual("Ctrl+Alt+MediaPlayPause", done.Text);
            Assert.IsTrue(HotkeyManager.TryParseCombo(done.Text, out var mods, out var vk));
            Assert.AreEqual(Ctrl | Alt, mods);
            Assert.AreEqual(VkPlayPause, vk);

            for (int i = 0; i < 5; i++) Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyDown(VkLAlt, Ctrl | Alt).Kind, "A repeat must not erase the shortcut.");
            Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyUp(VkPlayPause, Ctrl | Alt).Kind);
            Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyDown(VkLAlt, Ctrl | Alt).Kind);
            Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyUp(VkLAlt, Ctrl).Kind);
            Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyUp(VkLCtrl, 0).Kind, "A finished shortcut is not reverted.");

            Assert.AreEqual(ShortcutCaptureKind.Partial, s.KeyDown(VkLAlt, 0).Kind, "After letting go, a new shortcut can start.");
        }

        [TestMethod]
        public void Recording_AddedModifierStartsOver_AndHalfTypedReverts()
        {
            var s = new ShortcutCaptureSession();
            s.KeyDown(VkLCtrl, 0);
            s.KeyDown('K', Ctrl);
            var more = s.KeyDown(VkLShift, Ctrl);
            Assert.AreEqual(ShortcutCaptureKind.Partial, more.Kind, "A modifier that was not part of the shortcut is a new choice.");
            Assert.AreEqual("Ctrl+Shift+", more.Text);
            Assert.AreEqual(ShortcutCaptureKind.Ignore, s.KeyUp(VkLShift, Ctrl).Kind);
            Assert.AreEqual(ShortcutCaptureKind.Revert, s.KeyUp(VkLCtrl, 0).Kind, "\"Ctrl+\" is never left behind as a shortcut.");
        }

        // ---- Brightness keys -----------------------------------------------------------------------------

        [TestMethod]
        public void BrightnessKeys_RefuseKeysNeededForTyping()
        {
            foreach (var bad in new[] { "A", "Shift+A", "Ctrl+C", "Alt+F", "Enter", "Space", "Ctrl+Alt+", "" })
                Assert.IsFalse(ShortcutRules.ValidateBrightness(bad, out _), bad);
            foreach (var good in new[] { "Ctrl+Alt+A", "Ctrl+Alt+=", "F8", "MediaPlayPause", "Ctrl+Alt+MediaPlayPause", "Ctrl+Alt+Up" })
                Assert.IsTrue(ShortcutRules.ValidateBrightness(good, out var error), good + ": " + error);
        }

        [TestMethod]
        public void BrightnessKeys_MovingAKeyTakesOnlyThatKey()
        {
            var cfg = ScreenBrightnessService.CreateDefaultConfig();
            var from = BrightnessShortcuts.ClearDuplicate(cfg, "Ctrl+Alt+NumPadAdd", BrightnessShortcuts.IdFocus);
            Assert.AreEqual("Ctrl+Alt+=", cfg.StepUpHotkey, "The other key of the same row stays.");
            Assert.AreEqual(ScreenBrightnessService.DefaultStepDownHotkey, cfg.StepDownHotkey);
            Assert.AreEqual(1, from.Count);
            StringAssert.StartsWith(from[0], "Brighter");
        }

        [TestMethod]
        public void BrightnessKeys_RemovedKeyStaysRemoved_ButOldFilesStillGetTheDefaults()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.StepUpHotkey = string.Empty;
            cfg.StepDownHotkey = "Ctrl+Alt+NumPadSubtract";
            Assert.IsTrue(ScreenBrightnessService.SaveConfig(cfg));
            ScreenBrightnessService.InvalidateConfigCache();
            var again = ScreenBrightnessService.LoadConfig();
            Assert.AreEqual(string.Empty, again.StepUpHotkey);
            Assert.AreEqual("Ctrl+Alt+NumPadSubtract", again.StepDownHotkey);

            File.WriteAllText(ScreenBrightnessService.ConfigFilePath, "{\"StepUpHotkey\":\"\",\"StepDownHotkey\":\"Ctrl+Alt+NumPadSubtract\"}");
            ScreenBrightnessService.InvalidateConfigCache();
            var old = ScreenBrightnessService.LoadConfig();
            Assert.AreEqual(ScreenBrightnessService.DefaultStepUpHotkey, old.StepUpHotkey);
            Assert.AreEqual(ScreenBrightnessService.DefaultStepDownHotkey, old.StepDownHotkey);
            Assert.AreEqual(ScreenBrightnessService.CurrentSchemaVersion, old.SchemaVersion);
        }

        // ---- Settings file safety --------------------------------------------------------------------------

        private static string LastGoodCopy => Path.Combine(ConfigStore.ConfigDirectory, Path.GetFileName(
            Directory.GetFiles(ConfigStore.ConfigDirectory, "screen_brightness*").First(f => f != ScreenBrightnessService.ConfigFilePath && !f.Contains("damaged"))));

        [TestMethod]
        public void DamagedFile_IsKeptAndReported_NotSilentlyWiped()
        {
            string lkg = LastGoodCopy;
            File.WriteAllText(ScreenBrightnessService.ConfigFilePath, "{ broken");
            File.WriteAllText(lkg, "also broken");
            ScreenBrightnessService.InvalidateConfigCache();

            Assert.AreEqual(3, ScreenBrightnessService.LoadConfig().Profiles.Count, "Defaults are used.");
            var kept = Directory.GetFiles(_sandbox, "*.damaged-*.json").Select(File.ReadAllText).ToArray();
            CollectionAssert.AreEquivalent(new[] { "{ broken", "also broken" }, kept);
            StringAssert.Contains(ScreenBrightnessService.ConsumeLoadNotice(), "damaged");
            Assert.IsNull(ScreenBrightnessService.ConsumeLoadNotice(), "Told once.");
        }

        [TestMethod]
        public void DamagedFile_FallsBackToTheLastGoodCopy()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.FocusModeName = "Deep work";
            ScreenBrightnessService.SaveConfig(cfg);
            File.WriteAllText(ScreenBrightnessService.ConfigFilePath, "{ broken");
            ScreenBrightnessService.InvalidateConfigCache();
            Assert.AreEqual("Deep work", ScreenBrightnessService.LoadConfig().FocusModeName);
            StringAssert.Contains(ScreenBrightnessService.ConsumeLoadNotice(), "last good copy");
        }

        [TestMethod]
        public void BusyFile_IsNeverOverwritten()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.FocusModeName = "Mine";
            ScreenBrightnessService.SaveConfig(cfg);
            var before = File.ReadAllText(ScreenBrightnessService.ConfigFilePath);
            ScreenBrightnessService.InvalidateConfigCache();

            using (File.Open(ScreenBrightnessService.ConfigFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
            {
                var busy = ScreenBrightnessService.LoadConfig();
                Assert.AreEqual("Mine", busy.FocusModeName, "The last good copy is used meanwhile.");
                busy.FocusModeName = "Changed";
                Assert.IsFalse(ScreenBrightnessService.SaveConfig(busy));
                StringAssert.Contains(ScreenBrightnessService.ConsumeLoadNotice(), "another program");
            }
            Assert.AreEqual(before, File.ReadAllText(ScreenBrightnessService.ConfigFilePath));
            Assert.AreEqual(0, Directory.GetFiles(_sandbox, "*.damaged-*").Length, "Busy is not damaged.");
        }

        [TestMethod]
        public void BackgroundSave_FailureIsReportedOnceAndRetriedUntilItWorks()
        {
            ScreenBrightnessService.BackgroundSavesForTesting = true;
            ScreenBrightnessService.SaveRetryDelayMs = 50;
            int failed = 0, recovered = 0;
            Action<string> onFailed = _ => Interlocked.Increment(ref failed);
            Action onRecovered = () => Interlocked.Increment(ref recovered);
            ScreenBrightnessService.SaveFailed += onFailed;
            ScreenBrightnessService.SaveRecovered += onRecovered;
            try
            {
                var cfg = ScreenBrightnessService.LoadConfig();
                cfg.FocusModeName = "Later";
                using (File.Open(ScreenBrightnessService.ConfigFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Assert.IsTrue(ScreenBrightnessService.SaveConfig(cfg));
                    Assert.IsTrue(sw.ElapsedMilliseconds < 1000, "Saving must not wait for a locked file.");
                    Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref failed) == 1, 15_000));
                }
                Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref recovered) == 1, 15_000));
                Assert.AreEqual(1, failed);
                ScreenBrightnessService.InvalidateConfigCache();
                Assert.AreEqual("Later", ScreenBrightnessService.LoadConfig().FocusModeName);
            }
            finally
            {
                ScreenBrightnessService.SaveFailed -= onFailed;
                ScreenBrightnessService.SaveRecovered -= onRecovered;
            }
        }

        [TestMethod]
        public void ExitPaths_WriteBrightnessSettingsBeforeEnding()
        {
            Assert.IsTrue(Regex.Matches(Source("Program.cs"), @"ScreenBrightnessService\.FlushConfigToDisk\(\)").Count >= 2);
            StringAssert.Contains(Source("App.axaml.cs"), "ScreenBrightnessService.FlushConfigToDisk()");
        }

        // ---- Crosshair -------------------------------------------------------------------------------------

        [TestMethod]
        public void ToHue_IsTheInverseOfFromHue()
        {
            foreach (double hue in new[] { 0.0, 30, 60, 111, 180, 240, 300, 359 })
                Assert.AreEqual(hue, GamingCrosshair.ToHue(GamingCrosshair.FromHue(hue))!.Value, 0.5);
            Assert.IsNull(GamingCrosshair.ToHue(0xFFFFFFFF));
            Assert.IsNull(GamingCrosshair.ToHue(0xFF000000));
            Assert.IsNull(GamingCrosshair.ToHue(0xFF808080));
        }

        [TestMethod]
        public void CrosshairWindow_PlaceIsRemembered_AndAMaximizedWindowKeepsItsNormalSize()
        {
            ScreenBrightnessService.SaveCrosshairWindowPlace(new(10, 20, 700, 800, false, 2));
            ScreenBrightnessService.SaveCrosshairWindowPlace(new(0, 0, 1920, 1040, true, 1));
            ScreenBrightnessService.InvalidateConfigCache();
            var expected = new ScreenBrightnessService.CrosshairWindowPlace(10, 20, 700, 800, true, 1);
            Assert.AreEqual(expected, ScreenBrightnessService.GetCrosshairWindowPlace());
            ScreenBrightnessService.ResetOptionsToDefaults();
            Assert.AreEqual(expected, ScreenBrightnessService.GetCrosshairWindowPlace(), "A brightness reset does not move the crosshair window.");
        }

        [TestMethod]
        public void CrosshairWindow_LookingAtOptionsChangesNothing()
        {
            var src = Source("CrosshairSettingsWindow.cs");
            StringAssert.Contains(src, "if (string.Equals(typed, _hexShown, StringComparison.OrdinalIgnoreCase))");
            StringAssert.Contains(src, "_pendingSliders[_hueSlider]");
            StringAssert.Contains(src, "ScreenBrightnessService.CrosshairResetSummary");
            StringAssert.Contains(Source("MainWindow.Settings.cs"), "ScreenBrightnessService.CrosshairResetSummary");
        }

        // ---- Windows, dialogs, search ------------------------------------------------------------------------

        [TestMethod]
        public void EveryAppConfigOption_SurvivesCloneAndWindowPlacesAreBackedUp()
        {
            var main = Source("MainWindow.axaml.cs");
            var backup = Source("BackupService.cs");
            foreach (var name in new[] { "DesktopOrganizerWindowState", "ScreenBrightnessWindowState", "ScreenBrightnessWindowTab" })
            {
                StringAssert.Contains(main, $"{name} = source.{name},");
                Assert.AreEqual(2, Regex.Matches(backup, $@"{name} = config\.{name},").Count, name);
                StringAssert.Contains(Source("MainWindow.Backup.cs"), $"_currentConfig.{name} =");
            }
        }

        [TestMethod]
        public void DangerousDialogs_NeverConfirmOnEnter()
        {
            var dialog = Source("ConfirmDialog.cs");
            StringAssert.Contains(dialog, "IsCancel = true, IsDefault = isDanger");
            StringAssert.Contains(dialog, "(isDanger ? cancel : ok).Focus()");
            foreach (var file in new[] { "ScreenBrightnessWindow.cs", "DesktopOrganizerWindow.axaml.cs", "CrosshairSettingsWindow.cs", "MainWindow.Settings.cs" })
                StringAssert.Contains(Source(file), "ConfirmDialog.ShowAsync(", file);
        }

        [TestMethod]
        public void SettingsSearch_FindsOptionsInTheOtherWindows()
        {
            Assert.IsTrue(SettingsSearchIndex.Find("opacity").Any(e => e.Where == SettingsSearchIndex.Place.CrosshairShape));
            Assert.IsTrue(SettingsSearchIndex.Find("focus mode").Any(e => e.Where == SettingsSearchIndex.Place.BrightnessAdvanced));
            Assert.IsTrue(SettingsSearchIndex.Find("AUTO restore").Any(e => e.Where == SettingsSearchIndex.Place.OrganizerAutomatic));
            Assert.AreEqual(0, SettingsSearchIndex.Find("").Count);
            Assert.AreEqual(0, SettingsSearchIndex.Find("zzz").Count);
        }

        [TestMethod]
        public void SettingsAndOrganizer_TabOrderIsReadingOrder()
        {
            Assert.IsFalse(Source("MainWindow.Settings.cs").Contains("TabIndex ="));
            Assert.IsFalse(Source("ScreenBrightnessWindow.cs").Contains("TabIndex ="));
            Assert.IsFalse(Source("DesktopOrganizerWindow.axaml").Contains("TabIndex="));
        }

        [TestMethod]
        public void MainWindowButtons_KeepTheMainWindowOpen_AndUpdatesUseOneWindow()
        {
            var main = Source("MainWindow.axaml.cs");
            foreach (var handler in new[] { "ScreenBrightness_Click(", "DesktopOrganizer_Click(" })
            {
                int start = main.IndexOf("void " + handler, StringComparison.Ordinal);
                Assert.IsTrue(start > 0, handler);
                Assert.IsFalse(main[start..main.IndexOf("\n        }\n", start, StringComparison.Ordinal)].Contains("Hide()"), handler);
            }
            StringAssert.Contains(main, "if (_updateWindow != null)");
        }

        [TestMethod]
        public void OrganizerOptions_ReportFailedSaves()
        {
            var src = Source("DesktopOrganizerWindow.axaml.cs");
            Assert.IsFalse(Regex.IsMatch(src, @"^\s*DesktopOrganizerService\.SaveConfig\(", RegexOptions.Multiline), "Every save must look at the result.");
        }
    }
}
