using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Settings > Brightness: "Left-click the tray icon to open the Brightness slider". Honoured only
    /// while brightness control is on; survives save / reload; the right-click menu item that opens the
    /// shortcuts window is called "Custom Shortcut Keys".
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class TrayLeftClickActionTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_trayclick_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            ScreenBrightnessService.ResetToDefaults();
        }

        [TestCleanup]
        public void Cleanup()
        {
            ScreenBrightnessService.ForceActiveForTesting = null;
            ConfigStore.ConfigDirectory = null!;
            if (!string.IsNullOrEmpty(_sandbox) && Directory.Exists(_sandbox))
            {
                try { Directory.Delete(_sandbox, true); } catch { }
            }
        }

        private static void Choose(bool opensBrightness)
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.TrayLeftClickOpensBrightness = opensBrightness;
            Assert.IsTrue(ScreenBrightnessService.SaveConfig(cfg));
        }

        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file));
        }

        [TestMethod]
        public void Default_LeftClickOpensCustomShortcutKeys()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            Assert.IsFalse(new ScreenBrightnessConfig().TrayLeftClickOpensBrightness);
            Assert.IsFalse(ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness());
        }

        [TestMethod]
        public void Chosen_AndFeatureOn_LeftClickOpensBrightness()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            Choose(true);
            Assert.IsTrue(ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness());

            ScreenBrightnessService.InvalidateConfigCache();
            Assert.IsTrue(ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness(), "The choice must survive a reload from disk.");
            Assert.IsTrue(ScreenBrightnessService.LoadConfig().TrayLeftClickOpensBrightness, "LoadConfig's clone must carry the choice.");
        }

        [TestMethod]
        public void Chosen_ButFeatureOff_LeftClickFallsBackToCustomShortcutKeys()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            Choose(true);
            ScreenBrightnessService.ForceActiveForTesting = false;
            Assert.IsFalse(ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness(),
                "With brightness control off (or the disclaimer not accepted) the left-click must open Custom Shortcut Keys.");
        }

        [TestMethod]
        public void TrayIcon_IsWiredToTheChoice_AndMenuItemIsRenamed()
        {
            var xaml = Source("App.axaml");
            StringAssert.Contains(xaml, "Clicked=\"TrayIcon_LeftClicked\"");
            StringAssert.Contains(xaml, "Header=\"Custom Shortcut Keys\"");
            Assert.IsFalse(xaml.Contains("Open KeyPulse", StringComparison.Ordinal), "The tray menu must no longer say 'Open KeyPulse'.");

            var app = Source("App.axaml.cs");
            StringAssert.Contains(app, "new NativeMenuItem(\"Custom Shortcut Keys\")");
            StringAssert.Contains(app, "ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness()");
        }
    }
}
