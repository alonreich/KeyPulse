using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Gaming Mode crosshair: pixel-exact rendering, defaults, automatic contrast, game rules, settings
    /// persistence and the tray gate (only offered while brightness control is active).
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class GamingCrosshairTests
    {
        private const uint Green = 0xFF39FF14;
        private const uint Black = 0xFF000000;
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_crosshair_{Guid.NewGuid():N}");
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

        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file));
        }

        private static CrosshairStyle[] AllStyles => Enum.GetValues<CrosshairStyle>();

        // ---- Defaults -----------------------------------------------------------------------------------

        [TestMethod]
        public void Defaults_CrosshairOff_StyleDiagonalX_AutoContrastOff()
        {
            var cfg = new ScreenBrightnessConfig();
            Assert.IsFalse(cfg.CrosshairEnabled);
            Assert.AreEqual(CrosshairStyle.DiagonalXDot, GamingCrosshair.ParseStyle(cfg.CrosshairStyle));
            Assert.IsFalse(cfg.CrosshairAutoContrast);
            Assert.IsFalse(cfg.CrosshairOnlyInGames);
            Assert.AreEqual(0, cfg.CrosshairGames.Count);
        }

        [TestMethod]
        public void UnknownStyleOrColour_FallsBackToDefaults()
        {
            Assert.AreEqual(GamingCrosshair.DefaultStyle, GamingCrosshair.ParseStyle("NotAStyle"));
            Assert.AreEqual(GamingCrosshair.DefaultStyle, GamingCrosshair.ParseStyle(null));
            Assert.AreEqual(GamingCrosshair.DefaultStyle, GamingCrosshair.ParseStyle("99"));
            Assert.AreEqual(Green, GamingCrosshair.ParseColor("not a colour"));
            Assert.AreEqual(0xFFFF2BD6u, GamingCrosshair.ParseColor("#ff2bd6"));
        }

        // ---- Rendering ----------------------------------------------------------------------------------

        [TestMethod]
        public void Render_EveryStyle_IsCrisp_Symmetric_AndOutlined()
        {
            foreach (var style in AllStyles)
            {
                var bmp = GamingCrosshair.Render(style, Green);
                int n = bmp.Size;
                Assert.AreEqual(1, n % 2, $"{style}: needs an odd size so there is a true centre pixel.");

                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        uint p = bmp[x, y];
                        Assert.IsTrue(p == 0 || p == Black || p == Green, $"{style}: pixel ({x},{y}) is {p:X8}; only clear, outline or core are allowed (no blur).");
                        Assert.AreEqual(p, bmp[n - 1 - x, y], $"{style}: not mirror-symmetric at ({x},{y}).");
                        Assert.AreEqual(p, bmp[x, n - 1 - y], $"{style}: not vertically symmetric at ({x},{y}).");
                        if (p != Green) continue;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                Assert.AreNotEqual(0u, bmp[x + dx, y + dy], $"{style}: core pixel ({x},{y}) is missing its outline.");
                    }
                }
            }
        }

        [TestMethod]
        public void Render_CentreDot_IsTheSmallestPossible_ForTheDotStyles()
        {
            foreach (var style in new[] { CrosshairStyle.CrossDot, CrosshairStyle.CircleDot, CrosshairStyle.DiagonalXDot, CrosshairStyle.BracketsDot })
            {
                var bmp = GamingCrosshair.Render(style, Green);
                int c = bmp.Size / 2;
                Assert.AreEqual(Green, bmp[c, c], $"{style}: centre pixel must be the dot.");
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                {
                    Assert.AreEqual(Black, bmp[c + dx, c + dy], $"{style}: the dot must be one pixel with a one-pixel outline.");
                }
            }
        }

        [TestMethod]
        public void Render_ClassicCross_HasAnOpenCentre()
        {
            var bmp = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green);
            int c = bmp.Size / 2;
            Assert.AreEqual(0u, bmp[c, c]);
            Assert.AreEqual(Green, bmp[c + 3, c]);
            Assert.AreEqual(Green, bmp[c, c - 7]);
        }

        [TestMethod]
        public void Render_AtScale2_DoublesEveryPixel()
        {
            foreach (var style in AllStyles)
            {
                var one = GamingCrosshair.Render(style, Green, 1);
                var two = GamingCrosshair.Render(style, Green, 2);
                Assert.AreEqual(one.Size * 2, two.Size);
                for (int y = 0; y < two.Size; y++)
                    for (int x = 0; x < two.Size; x++)
                        Assert.AreEqual(one[x / 2, y / 2], two[x, y], $"{style}: scale 2 must be whole-pixel enlargement.");
            }
        }

        [TestMethod]
        public void ScaleForDpi_UsesWholePixels()
        {
            Assert.AreEqual(1, GamingCrosshair.ScaleForDpi(96));
            Assert.AreEqual(1, GamingCrosshair.ScaleForDpi(120));
            Assert.AreEqual(2, GamingCrosshair.ScaleForDpi(144));
            Assert.AreEqual(2, GamingCrosshair.ScaleForDpi(192));
            Assert.AreEqual(3, GamingCrosshair.ScaleForDpi(240));
            Assert.AreEqual(1, GamingCrosshair.ScaleForDpi(0));
        }

        // ---- Automatic contrast -------------------------------------------------------------------------

        private static uint[] Scene(int size, uint majority, uint minority, double majorityShare, uint centre)
        {
            var px = new uint[size * size];
            int cut = (int)(size * majorityShare);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = x < cut ? majority : minority;
            for (int y = size / 2 - 2; y <= size / 2 + 2; y++)
                for (int x = size / 2 - 2; x <= size / 2 + 2; x++)
                    px[y * size + x] = centre;
            return px;
        }

        [TestMethod]
        public void DominantColour_IsTheMajorityOfTheArea_IgnoringTheCrosshairItself()
        {
            const uint grass = 0xFF2E7D32, sky = 0xFF90CAF9;
            var px = Scene(40, grass, sky, 0.7, Green);
            var dominant = GamingCrosshair.DominantColor(px, 40, 40, excludeRadius: 3);
            Assert.AreEqual(grass, dominant);
        }

        [TestMethod]
        public void Contrast_OnDarkScenes_PicksABrightColour_AndOnBrightScenes_ADarkerOne()
        {
            var dark = new GamingCrosshair.ContrastState(0xFF000000);
            GamingCrosshair.PickContrastColor(0xFF101418, dark);
            uint onDark = GamingCrosshair.PickContrastColor(0xFF101418, dark);
            Assert.IsTrue(GamingCrosshair.ContrastScore(onDark, 0xFF101418) > 0.6, $"{onDark:X8} does not stand out on a dark scene.");

            var bright = new GamingCrosshair.ContrastState(0xFFFFFFFF);
            GamingCrosshair.PickContrastColor(0xFFF4F6F8, bright);
            uint onBright = GamingCrosshair.PickContrastColor(0xFFF4F6F8, bright);
            Assert.AreNotEqual(0xFFFFFFFFu, onBright, "White on snow must be replaced.");
        }

        [TestMethod]
        public void Contrast_NeedsTwoSamplesInARow_SoItDoesNotFlicker()
        {
            var state = new GamingCrosshair.ContrastState(0xFFFFFFFF);
            const uint snow = 0xFFF4F6F8;
            Assert.AreEqual(0xFFFFFFFFu, GamingCrosshair.PickContrastColor(snow, state), "One sample must not switch.");
            Assert.AreNotEqual(0xFFFFFFFFu, GamingCrosshair.PickContrastColor(snow, state), "The second sample in a row switches.");

            var steady = new GamingCrosshair.ContrastState(0xFFFFFFFF);
            for (int i = 0; i < 10; i++)
            {
                GamingCrosshair.PickContrastColor(i % 2 == 0 ? snow : 0xFF101418, steady);
            }
            Assert.AreEqual(0xFFFFFFFFu, steady.Current, "Alternating scenes must not make the colour flicker.");
        }

        // ---- Games and visibility -----------------------------------------------------------------------

        [TestMethod]
        public void ListedGame_MatchesByFileName_CaseInsensitive()
        {
            var games = new[] { "FortniteClient-Win64-Shipping.exe" };
            Assert.IsTrue(GamingCrosshair.IsListedGame(@"C:\Program Files\Epic Games\Fortnite\FortniteGame\Binaries\Win64\fortniteclient-win64-shipping.EXE", games));
            Assert.IsFalse(GamingCrosshair.IsListedGame(@"C:\Windows\explorer.exe", games));
            Assert.IsFalse(GamingCrosshair.IsListedGame(null, games));
        }

        [TestMethod]
        public void AddCandidates_ExcludeKeyPulseAndTheWindowsShell()
        {
            Assert.IsFalse(GamingCrosshair.IsAddCandidate(@"C:\Windows\explorer.exe"));
            Assert.IsFalse(GamingCrosshair.IsAddCandidate(@"C:\Program Files\KeyPulse\KeyPulse.exe"));
            Assert.IsFalse(GamingCrosshair.IsAddCandidate(@"C:\Windows\SystemApps\ShellExperienceHost.exe"));
            Assert.IsTrue(GamingCrosshair.IsAddCandidate(@"D:\Games\FortniteClient-Win64-Shipping.exe"));
        }

        [TestMethod]
        public void Visibility_Rules()
        {
            Assert.IsFalse(GamingCrosshair.ShouldShow(featureActive: false, enabled: true, onlyInGames: false, listedGameInFront: true), "Never without accepted brightness control.");
            Assert.IsFalse(GamingCrosshair.ShouldShow(true, enabled: false, onlyInGames: false, listedGameInFront: true), "Off by choice.");
            Assert.IsTrue(GamingCrosshair.ShouldShow(true, true, onlyInGames: false, listedGameInFront: false), "Everywhere when not limited to games.");
            Assert.IsFalse(GamingCrosshair.ShouldShow(true, true, onlyInGames: true, listedGameInFront: false), "Hidden when no listed game is in front.");
            Assert.IsTrue(GamingCrosshair.ShouldShow(true, true, onlyInGames: true, listedGameInFront: true));
        }

        // ---- Settings -----------------------------------------------------------------------------------

        [TestMethod]
        public void Settings_PersistAndSurviveAReload()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            ScreenBrightnessService.SetCrosshairEnabled(true);
            ScreenBrightnessService.SetCrosshairStyle(CrosshairStyle.BracketsDot);
            ScreenBrightnessService.SetCrosshairColor("#ff2bd6");
            ScreenBrightnessService.SetCrosshairAutoContrast(true);
            ScreenBrightnessService.SetCrosshairOnlyInGames(true);
            ScreenBrightnessService.AddCrosshairGame(@"D:\Games\FortniteClient-Win64-Shipping.exe");
            ScreenBrightnessService.AddCrosshairGame("fortniteclient-win64-shipping.exe");

            ScreenBrightnessService.InvalidateConfigCache();
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.IsTrue(s.Enabled);
            Assert.AreEqual(CrosshairStyle.BracketsDot, s.Style);
            Assert.AreEqual(0xFFFF2BD6u, s.Color);
            Assert.IsTrue(s.AutoContrast);
            Assert.IsTrue(s.OnlyInGames);
            CollectionAssert.AreEqual(new[] { "FortniteClient-Win64-Shipping.exe" }, s.Games.ToArray(), "Stored by file name, no duplicates.");

            var clone = ScreenBrightnessService.LoadConfig();
            Assert.IsTrue(clone.CrosshairEnabled);
            clone.CrosshairGames.Clear();
            Assert.AreEqual(1, ScreenBrightnessService.GetCrosshairSettings().Games.Count, "LoadConfig must return an independent copy of the games list.");

            ScreenBrightnessService.RemoveCrosshairGame("FORTNITECLIENT-WIN64-SHIPPING.EXE");
            Assert.AreEqual(0, ScreenBrightnessService.GetCrosshairSettings().Games.Count);
        }

        [TestMethod]
        public void PickingAStyleOrColour_TurnsTheCrosshairOn()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            Assert.IsFalse(ScreenBrightnessService.GetCrosshairSettings().Enabled, "Off by default.");

            ScreenBrightnessService.SetCrosshairStyle(CrosshairStyle.BracketsDot);
            Assert.IsTrue(ScreenBrightnessService.GetCrosshairSettings().Enabled, "Choosing a style must show the crosshair.");

            ScreenBrightnessService.SetCrosshairEnabled(false);
            ScreenBrightnessService.SetCrosshairAutoContrast(true);
            ScreenBrightnessService.SetCrosshairColor("#00E5FF");
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.IsTrue(s.Enabled, "Choosing a colour must show the crosshair.");
            Assert.IsFalse(s.AutoContrast, "Choosing a fixed colour turns automatic contrast off.");
            Assert.AreEqual(0xFF00E5FFu, s.Color);
        }

        [TestMethod]
        public void Settings_ReportFeatureInactive_WhenBrightnessControlIsOff()
        {
            ScreenBrightnessService.ForceActiveForTesting = false;
            Assert.IsFalse(ScreenBrightnessService.GetCrosshairSettings().FeatureActive);
        }

        // ---- Tray gate ----------------------------------------------------------------------------------

        [TestMethod]
        public void GamingModeMenu_IsOnlyAddedWhileBrightnessControlIsActive()
        {
            var app = Source("App.axaml.cs");
            int gate = app.IndexOf("if (ScreenBrightnessService.IsFeatureActive)", StringComparison.Ordinal);
            int add = app.IndexOf("trayIcon.Menu.Items.Add(BuildGamingModeMenu());", StringComparison.Ordinal);
            int organizer = app.IndexOf("new NativeMenuItem(\"Desktop Organizer\")", StringComparison.Ordinal);
            Assert.IsTrue(gate >= 0 && add > gate && add < organizer,
                "The Gaming Mode submenu must be built inside the IsFeatureActive block of the tray menu.");
            StringAssert.Contains(app, "new NativeMenuItem(\"Gaming Mode\")");
            StringAssert.Contains(app, "GamingCrosshairOverlay.Start();");
        }
    }
}
