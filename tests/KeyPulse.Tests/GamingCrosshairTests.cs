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

        private static readonly CrosshairStyle[] StraightStyles =
            { CrosshairStyle.ClassicCross, CrosshairStyle.CrossDot, CrosshairStyle.BracketsDot };

        private static uint Alpha(uint p) => p >> 24;

        [TestMethod]
        public void Render_EveryStyleAndSize_IsSymmetric_AndHasAnOutline()
        {
            foreach (var style in AllStyles)
            {
                foreach (var unit in new[] { 2.0, 3.0, 4.5, 6.0 })
                {
                    var bmp = GamingCrosshair.Render(style, Green, unit);
                    int n = bmp.Size;
                    Assert.AreEqual((style == CrosshairStyle.Dot ? (int)Math.Round(3 * unit, MidpointRounding.AwayFromZero) : (int)Math.Round(unit, MidpointRounding.AwayFromZero)) % 2, n % 2,
                        $"{style}@{unit}: odd lines need an odd bitmap (centre on a pixel), even lines an even one (centre on a corner).");
                    bool hasCore = false, hasOutline = false;
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            uint p = bmp[x, y];
                            Assert.IsTrue(Math.Abs((int)Alpha(p) - (int)Alpha(bmp[n - 1 - x, y])) <= 16, $"{style}@{unit}: not mirror-symmetric at ({x},{y}).");
                            Assert.IsTrue(Math.Abs((int)Alpha(p) - (int)Alpha(bmp[x, n - 1 - y])) <= 16, $"{style}@{unit}: not vertically symmetric at ({x},{y}).");
                            hasCore |= p == Green;
                            hasOutline |= p == Black;
                        }
                    }
                    Assert.IsTrue(hasCore && hasOutline, $"{style}@{unit}: needs solid core pixels and a solid black outline.");
                    for (int i = 0; i < n; i++)
                    {
                        Assert.AreEqual(0u, bmp[i, 0], $"{style}@{unit}: the border row must stay transparent (nothing cut off).");
                        Assert.AreEqual(0u, bmp[0, i], $"{style}@{unit}: the border column must stay transparent (nothing cut off).");
                    }
                }
            }
        }

        [TestMethod]
        public void Render_StraightStyles_AreCrisp_AtWholePixelSizes()
        {
            foreach (var style in StraightStyles)
            {
                foreach (var unit in new[] { 2.0, 3.0, 4.0, 6.0, 12.0 })
                {
                    var bmp = GamingCrosshair.Render(style, Green, unit);
                    double c = bmp.Size / 2.0;
                    for (int y = 0; y < bmp.Size; y++)
                        for (int x = 0; x < bmp.Size; x++)
                        {
                            // The round dot and its outline are soft on purpose; everything further out are straight lines.
                            if (style != CrosshairStyle.ClassicCross && Math.Max(Math.Abs(x + 0.5 - c), Math.Abs(y + 0.5 - c)) < 1.6 * unit + 1) continue;
                            uint p = bmp[x, y];
                            Assert.IsTrue(p == 0 || p == Black || p == Green, $"{style}@{unit}: straight lines must have no blurred pixels, found {p:X8}.");
                        }
                }
            }
        }

        [TestMethod]
        public void Render_DiagonalsAndCircle_AreSmooth_NotStairStepped()
        {
            foreach (var style in new[] { CrosshairStyle.DiagonalXDot, CrosshairStyle.CircleDot })
            {
                var bmp = GamingCrosshair.Render(style, Green, 3.0);
                int soft = bmp.Pixels.Count(p => Alpha(p) > 0 && Alpha(p) < 255);
                Assert.IsTrue(soft > 20, $"{style}: edges must be anti-aliased (partly transparent pixels), found {soft}.");
            }

            // A diagonal arm is one continuous line: every pixel on its centre line is fully the core colour.
            var x = GamingCrosshair.Render(CrosshairStyle.DiagonalXDot, Green, 3.0);
            int c = x.Size / 2;
            for (int k = 9; k <= 15; k++)
            {
                Assert.AreEqual(Green, x[c + k, c + k], $"diagonal pixel +{k} must be solid core.");
                Assert.AreEqual(Green, x[c - k, c - k], $"diagonal pixel -{k} must be solid core.");
            }
        }

        private static readonly CrosshairStyle[] StylesWithDot =
            { CrosshairStyle.Dot, CrosshairStyle.CrossDot, CrosshairStyle.CircleDot, CrosshairStyle.DiagonalXDot, CrosshairStyle.BracketsDot };

        [TestMethod]
        public void Dot_IsRound_InEveryStyle()
        {
            foreach (var style in StylesWithDot)
            {
                // 8K, so the shape is easy to measure; widest gap keeps the lines away.
                var bmp = GamingCrosshair.Render(style, new CrosshairColors(Green), 12.0, 100, 60, 100, true, 100);
                int c = bmp.Size / 2, straight = 0, diagonal = 0;
                while (bmp[c + straight, c] == Green) straight++;
                while (bmp[c + diagonal, c + diagonal] == Green) diagonal++;
                double ratio = diagonal * Math.Sqrt(2) / straight;
                Assert.IsTrue(straight >= 8, $"{style}: the dot is missing.");
                Assert.AreEqual(1.0, ratio, 0.15, $"{style}: as far to the corner as to the side = round (a square gives 1.41).");
            }
        }

        /// <summary>How much of the crosshair's colour is on screen, in pixels.</summary>
        private static double Ink(CrosshairBitmap bmp, Func<int, int, bool> where)
        {
            double sum = 0;
            for (int y = 0; y < bmp.Size; y++)
                for (int x = 0; x < bmp.Size; x++)
                    if (where(x - bmp.Size / 2, y - bmp.Size / 2)) sum += ((bmp[x, y] >> 8) & 0xFF) / 255.0;
            return sum;
        }

        [TestMethod]
        public void DotSlider_WorksInEveryStyle_WhateverTheLineThickness()
        {
            foreach (var style in StylesWithDot)
                foreach (int height in new[] { 1080, 1440, 2160 })
                    foreach (int thickness in new[] { 1, 40, 60 })
                    {
                        double unit = GamingCrosshair.UnitFor(height, 67);
                        // Widest gap: nothing but the dot within 3 units of the centre.
                        double Dot(int p) => Ink(GamingCrosshair.Render(style, new CrosshairColors(Green), unit, p, thickness, 100, true, 100), (x, y) => Math.Max(Math.Abs(x), Math.Abs(y)) < 3 * unit);
                        for (int p = 10; p <= 100; p += 10)
                            Assert.IsTrue(Dot(p) > Dot(Math.Max(1, p - 10)) + 0.01, $"{style} {height} thickness {thickness}: dot {p}% looks like {p - 10}%.");
                    }
        }

        [TestMethod]
        public void ThicknessSlider_EveryFewPercentShow()
        {
            foreach (var style in AllStyles.Where(a => a != CrosshairStyle.Dot))
                foreach (int height in new[] { 1080, 1440, 2160 })
                {
                    double Lines(int p) => Ink(GamingCrosshair.Render(style, new CrosshairColors(Green), GamingCrosshair.UnitFor(height, 67), 1, p, 56, true, 100), (_, _) => true);
                    for (int p = 5; p <= 100; p += 5)
                        Assert.IsTrue(Lines(p) > Lines(Math.Max(1, p - 5)), $"{style} {height}: thickness {p}% looks like {p - 5}%.");
                }
        }

        [TestMethod]
        public void Render_ClassicCross_HasAnOpenCentre()
        {
            var bmp = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green, 3.0);
            int c = bmp.Size / 2;
            Assert.AreEqual(0u, bmp[c, c]);
            Assert.AreEqual(Green, bmp[c + 9, c], "arms start 3 units (9 pixels) out");
            Assert.AreEqual(Green, bmp[c, c - 21], "arms end 7 units (21 pixels) out");
        }

        [TestMethod]
        public void Sizes_SmallAndLarge_Are1Point5TimesStandard_AndGrowWithResolution()
        {
            Assert.AreEqual(CrosshairSize.Standard, new ScreenBrightnessConfig().CrosshairSize is var v ? GamingCrosshair.ParseSize(v) : default);
            Assert.AreEqual(CrosshairSize.Standard, GamingCrosshair.ParseSize("nonsense"));

            Assert.AreEqual(3.0, GamingCrosshair.UnitFor(1080, GamingCrosshair.DefaultSizePercent), 1e-9);
            Assert.AreEqual(2.0, GamingCrosshair.UnitFor(1080, 44), 1e-9);
            Assert.AreEqual(4.5, GamingCrosshair.UnitFor(1080, 100), 1e-9);
            Assert.AreEqual(4.0, GamingCrosshair.UnitFor(1440, GamingCrosshair.DefaultSizePercent), 1e-9);
            Assert.AreEqual(6.0, GamingCrosshair.UnitFor(2160, GamingCrosshair.DefaultSizePercent), 1e-9);
            Assert.AreEqual(12.0, GamingCrosshair.UnitFor(4320, GamingCrosshair.DefaultSizePercent), 1e-9);
            Assert.AreEqual(3.0, GamingCrosshair.UnitFor(0, GamingCrosshair.DefaultSizePercent), 1e-9, "unknown height counts as 1080");

            // Same share of the screen: a 4K crosshair is twice as wide as a 1080p one.
            var hd = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green, GamingCrosshair.UnitFor(1080, GamingCrosshair.DefaultSizePercent));
            var uhd = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green, GamingCrosshair.UnitFor(2160, GamingCrosshair.DefaultSizePercent));
            Assert.AreEqual(2 * ArmReach(hd), ArmReach(uhd), 1, "4K arm must be twice the 1080p arm.");
            var large = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green, GamingCrosshair.UnitFor(1080, 100));
            var small = GamingCrosshair.Render(CrosshairStyle.ClassicCross, Green, GamingCrosshair.UnitFor(1080, 44));
            Assert.AreEqual(ArmReach(hd) * 1.5, ArmReach(large), 1.5, "Large = 1.5 x Standard");
            Assert.AreEqual(ArmReach(hd) / 1.5, ArmReach(small), 1.5, "Small = Standard / 1.5");
        }

        /// <summary>How far right of the centre the last core pixel of the horizontal arm is.</summary>
        private static int ArmReach(CrosshairBitmap bmp)
        {
            int c = bmp.Size / 2, reach = 0;
            for (int x = c; x < bmp.Size; x++) if (bmp[x, c] == Green || bmp[x, c - 1] == Green && bmp.Size % 2 == 0) reach = x - c + 1;
            return reach;
        }

        [TestMethod]
        public void Overlay_SizesByScreenResolution_NotWindowsScaling()
        {
            var overlay = Source("GamingCrosshairOverlay.cs");
            StringAssert.Contains(overlay, "GamingCrosshair.UnitFor(screenHeight, s.Size)");
            Assert.IsFalse(overlay.Contains("GetDpiForMonitor", StringComparison.Ordinal), "Windows display scaling must not change the crosshair size.");
        }

        // ---- Automatic contrast -------------------------------------------------------------------------

        private static readonly CrosshairMask Mask =
            GamingCrosshair.BuildMask(CrosshairStyle.DiagonalXDot, 3.0, false, GamingCrosshair.DefaultDotSize, GamingCrosshair.DefaultThickness, GamingCrosshair.DefaultGap, true);

        /// <summary>Histogram of a scene: <paramref name="scene"/> gives the colour at x, y relative to the centre. The crosshair itself is painted in.</summary>
        private static ContrastHistogram Look(Func<double, double, uint> scene, uint crosshair = Green)
        {
            var region = new ContrastRegion(Mask, 12);
            var px = new uint[region.Size * region.Size];
            for (int y = 0; y < region.Size; y++)
                for (int x = 0; x < region.Size; x++)
                    px[y * region.Size + x] = Mask.IsDrawn(x - 12, y - 12) ? crosshair : scene(x + 0.5 - region.Size / 2.0, y + 0.5 - region.Size / 2.0);
            var h = new ContrastHistogram();
            region.Measure(px, h);
            return h;
        }

        private static ContrastHistogram Plain(uint colour) => Look((_, _) => colour);

        private static ContrastPicker Picker(uint shown = Green) =>
            new(CrosshairContrast.Candidates(new CrosshairColors(shown)), new CrosshairColors(shown));

        /// <summary>Runs the picker at 60 samples a second and returns the colour it ends on.</summary>
        private static CrosshairColors Settle(ContrastPicker picker, ContrastHistogram area, double from = 0, double ms = 1000)
        {
            for (double t = from; t <= from + ms; t += 16) picker.Update(area, t);
            return picker.Target;
        }

        [TestMethod]
        public void AutoColour_HeadsForTheMostContrastingColour_OnAnyBackground()
        {
            // Enemy or not: walls, sky, grass and snow count the same.
            foreach (uint bg in new[] { 0xFF4C8C3Au, 0xFF6FB7F0u, 0xFFF4F6F8u, 0xFF101418u, 0xFF808080u, 0xFF8B5A2Bu, 0xFFC02020u, 0xFF2050C0u, 0xFFE8D020u, 0xFF7A3FB0u, 0xFFD0A080u })
            {
                foreach (uint shown in new[] { Green, White, 0xFFFF2BD6u })
                {
                    var picked = Settle(Picker(shown), Plain(bg));
                    double best = CrosshairContrast.Candidates(new CrosshairColors(Green)).Max(c => CrosshairContrast.Score(c.Core, bg));
                    double score = CrosshairContrast.Score(picked.Core, bg);
                    Assert.IsTrue(Math.Sqrt(score) * ContrastPicker.SwitchMargin >= Math.Sqrt(best), $"{picked.Core:X8} on {bg:X8}: {score:F2}, best is {best:F2}");
                    Assert.IsTrue(score > 0.5, $"{picked.Core:X8} does not stand out on {bg:X8}.");
                }
            }
        }

        [TestMethod]
        public void AutoColour_ReactsToWhatIsInTheMiddle_NotToTheScenery()
        {
            // A 24 px wide red enemy on grass at 1080p; the old rule (most common colour of a 144 px square,
            // middle ignored) kept seeing only the grass until the enemy was about 86 px wide.
            var enemy = Look((x, _) => Math.Abs(x) < 12 ? 0xFFC02020u : 0xFF4C8C3Au);
            var picked = Settle(Picker(0xFFFF3030), enemy);
            Assert.IsTrue(CrosshairContrast.Score(picked.Core, 0xFFC02020) > 0.5, $"{picked.Core:X8} blends into the red enemy.");
        }

        [TestMethod]
        public void AutoColour_NeverReactsToTheCrosshairItself()
        {
            // The screen copy contains the crosshair, so its own pixels must not count.
            var a = Settle(Picker(), Look((_, _) => 0xFF101418u, crosshair: Green));
            var b = Settle(Picker(), Look((_, _) => 0xFF101418u, crosshair: 0xFFFF0000u));
            Assert.AreEqual(a, b);
            var region = new ContrastRegion(Mask, 12);
            int c = region.Size / 2;
            Assert.AreEqual(0, region.WeightAt(c, c), "Centre dot.");
            Assert.IsTrue(region.WeightAt(c + 6, c) > region.WeightAt(0, 0), "The gap next to the dot counts more than the corner of the area.");
        }

        [TestMethod]
        public void AutoColour_AreaGrowsWithTheResolution()
        {
            Assert.AreEqual(12, ContrastRegion.MarginFor(1080));
            Assert.AreEqual(16, ContrastRegion.MarginFor(1440));
            Assert.AreEqual(24, ContrastRegion.MarginFor(2160));
            Assert.AreEqual(12, ContrastRegion.MarginFor(0));
        }

        [TestMethod]
        public void AutoColour_OneOddFrameDoesNotChangeIt_TwoDo()
        {
            var night = Plain(0xFF101418);
            var snow = Plain(0xFFF4F6F8);
            var p = Picker();
            Settle(p, night);
            var before = p.Target;
            p.Update(snow, 2000);
            Assert.AreEqual(before, p.Target, "A single flash frame is ignored.");
            p.Update(night, 2016);
            p.Update(snow, 2032);
            Assert.AreEqual(before, p.Target);
            p.Update(snow, 2048);
            Assert.AreNotEqual(before, p.Target, "Two frames in a row change the colour.");
        }

        [TestMethod]
        public void AutoColour_NeverStrobes()
        {
            var scenes = new[] { Plain(0xFF101418), Plain(0xFFF4F6F8), Plain(0xFF39FF14), Plain(0xFFFF2BD6) };
            var p = Picker();
            var target = p.Target;
            double last = double.NegativeInfinity;
            int changes = 0;
            for (int i = 0; i < 600; i++)
            {
                double now = i * 16;
                p.Update(scenes[i / 3 % scenes.Length], now);
                if (p.Target == target) continue;
                Assert.IsTrue(now - last >= ContrastPicker.UrgentHoldMs, $"Changed again after {now - last} ms.");
                target = p.Target;
                last = now;
                changes++;
            }
            Assert.IsTrue(changes > 5, "It must still follow the scene.");
        }

        [TestMethod]
        public void AutoColour_FadesInSmallSteps_QuickFirst()
        {
            var p = Picker(White);
            var snow = Plain(0xFFF4F6F8);
            p.Update(snow, 1000);
            p.Update(snow, 1016);
            Assert.AreEqual(Black, p.Target.Core);
            Assert.AreEqual(White, p.Target.Frame, "Black lines get a white outline.");
            Assert.AreEqual(White, p.Shown(1016).Core, "Starts from the old colour: no snap.");
            uint Grey(double t) => p.Shown(1016 + t).Core & 0xFF;
            uint previous = 255;
            for (int t = 10; t < ContrastPicker.FadeMs; t += 10)
            {
                Assert.IsTrue(Grey(t) <= previous, "The fade never goes back.");
                previous = Grey(t);
            }
            Assert.IsTrue(Grey(40) < 255 * 0.35, "Most of the change is visible in the first third.");
            Assert.AreEqual(p.Target, p.Shown(1016 + ContrastPicker.FadeMs));
        }

        [TestMethod]
        public void AutoColour_EquallyGoodColoursDoNotAlternate()
        {
            var p = Picker();
            var a = Plain(0xFF16181C);
            var b = Plain(0xFF1C1A16);
            Settle(p, a);
            var settled = p.Target;
            for (int i = 0; i < 200; i++) p.Update(i / 20 % 2 == 0 ? a : b, 2000 + i * 16);
            Assert.AreEqual(settled, p.Target);
        }

        [TestMethod]
        public void Mask_Recoloured_EqualsAFullRender()
        {
            foreach (var colors in new[] { new CrosshairColors(0xFF00E5FF), new CrosshairColors(0xFF00E5FF, White), new CrosshairColors(Black, 0, White) })
            {
                var mask = GamingCrosshair.BuildMask(CrosshairStyle.CircleDot, 4.0, colors.HasEdge, 30, 60, 56, true);
                var px = new uint[mask.Size * mask.Size];
                Array.Fill(px, 0xFFFFFFFFu); // leftovers of the previous frame must be overwritten
                mask.Compose(colors, 70, px);
                CollectionAssert.AreEqual(GamingCrosshair.Render(CrosshairStyle.CircleDot, colors, 4.0, 30, 60, 56, true, 70).Pixels, px);
            }
        }

        [TestMethod]
        public void Sampler_StaysOffTheUiThread_AndStopsWithTheCrosshair()
        {
            var overlay = Source("GamingCrosshairOverlay.cs");
            Assert.IsFalse(overlay.Contains("BitBlt", StringComparison.Ordinal), "A screen copy waits for the screen: never on the UI thread.");
            int hide = overlay.IndexOf("private static void Hide()", StringComparison.Ordinal);
            StringAssert.Contains(overlay.Substring(hide, 120), "StopSampler();");
            StringAssert.Contains(Source("App.axaml.cs"), "GamingCrosshairOverlay.Stop();");
            Assert.IsFalse(Source("CrosshairColorSampler.cs").Contains("SetWindowDisplayAffinity", StringComparison.Ordinal));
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
            ScreenBrightnessService.SetCrosshairSize(83);
            ScreenBrightnessService.SetCrosshairCoreColor("#ff2bd6");
            ScreenBrightnessService.SetCrosshairAutoContrast(true);
            ScreenBrightnessService.SetCrosshairOnlyInGames(true);
            ScreenBrightnessService.AddCrosshairGame(@"D:\Games\FortniteClient-Win64-Shipping.exe");
            ScreenBrightnessService.AddCrosshairGame("fortniteclient-win64-shipping.exe");

            ScreenBrightnessService.InvalidateConfigCache();
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.IsTrue(s.Enabled);
            Assert.AreEqual(CrosshairStyle.BracketsDot, s.Style);
            Assert.AreEqual(83, s.Size);
            Assert.AreEqual(0xFFFF2BD6u, s.Colors.Core);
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
            ScreenBrightnessService.SetCrosshairCoreColor("#00E5FF");
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.IsTrue(s.Enabled, "Choosing a colour must show the crosshair.");
            Assert.IsFalse(s.AutoContrast, "Choosing a fixed colour turns automatic contrast off.");
            Assert.AreEqual(0xFF00E5FFu, s.Colors.Core);
        }

        [TestMethod]
        public void Crosshair_WorksWithoutBrightnessControl()
        {
            ScreenBrightnessService.ForceActiveForTesting = false;
            ScreenBrightnessService.SetCrosshairEnabled(true);
            Assert.IsTrue(ScreenBrightnessService.GetCrosshairSettings().Enabled);
            Assert.IsFalse(ScreenBrightnessService.IsFeatureActive, "Turning the crosshair on must never turn on monitor control.");
            Assert.IsFalse(Source("GamingCrosshairOverlay.cs").Contains("FeatureActive"));
            Assert.IsFalse(Source("CrosshairSettingsWindow.cs").Contains("ScreenBrightnessWindow.OpenWindow"));
        }

        // ---- Two-tone presets and dot size ---------------------------------------------------------------

        private const uint Magenta = 0xFFFF2BD6;
        private const uint White = 0xFFFFFFFF;

        [TestMethod]
        public void TwoTone_FramesTheDotWithEdgeColourThenBlack()
        {
            // 8K, so the dot is big enough to read its rings along one line from the centre.
            var bmp = GamingCrosshair.Render(CrosshairStyle.Dot, new CrosshairColors(Magenta, White), 12.0);
            int c = bmp.Size / 2;
            var rings = Enumerable.Range(c, bmp.Size - c).Select(x => bmp[x, c]).Where(p => p == Magenta || p == White || p == Black || p == 0).ToList();
            var order = rings.Where((p, i) => i == 0 || p != rings[i - 1]).ToArray();
            CollectionAssert.AreEqual(new[] { Magenta, White, Black, 0u }, order);
        }

        [TestMethod]
        public void TwoTone_SmallSizesStillShowEdgeAndBlack()
        {
            Assert.AreEqual(2, GamingCrosshair.FrameWidth(1.0, twoTone: true));
            Assert.AreEqual(1, GamingCrosshair.FrameWidth(1.0, twoTone: false));
            foreach (int w in new[] { 2, 3, 4, 6, 12 })
            {
                int edge = GamingCrosshair.EdgeWidth(w);
                Assert.IsTrue(edge >= 1 && edge < w, $"Frame {w}: edge {edge} must leave black.");
            }
        }

        [TestMethod]
        public void SingleColour_RenderIsUnchangedByTheNewOptions()
        {
            foreach (var (style, _) in GamingCrosshair.Styles)
            {
                var plain = GamingCrosshair.Render(style, Green, 3.0);
                var same = GamingCrosshair.Render(style, new CrosshairColors(Green), 3.0, GamingCrosshair.DefaultDotSize);
                CollectionAssert.AreEqual(plain.Pixels, same.Pixels, style + ": medium dot and black frame must match the original.");
            }
        }

        [TestMethod]
        public void PercentScales_MatchTheOldSteps_AndOnlyGrow()
        {
            double[] dots = { 0.40, 0.55, 0.70, 0.85, 1.0, 1.1, 1.2, 1.3, 1.4, 1.5 };
            for (int i = 0; i < dots.Length; i++) Assert.AreEqual(dots[i], GamingCrosshair.DotScale(GamingCrosshair.DotPercentFromStep(i + 1)), 1e-9);
            double[] lines = { 0.5, 0.75, 1, 1.5, 2 };
            for (int i = 0; i < lines.Length; i++) Assert.AreEqual(lines[i], GamingCrosshair.ThicknessScale(GamingCrosshair.ThicknessPercentFromStep(i + 1)), 1e-9);
            double[] gaps = { 0.4, 0.7, 1, 1.4, 1.8 };
            for (int i = 0; i < gaps.Length; i++) Assert.AreEqual(gaps[i], GamingCrosshair.GapScale(GamingCrosshair.GapPercentFromStep(i + 1)), 1e-9);

            Assert.AreEqual(50, GamingCrosshair.DotPercentFromStep(1), "The old smallest dot is the middle of the slider.");
            Assert.AreEqual(40, GamingCrosshair.ThicknessPercentFromStep(1), "The old thinnest line is 40 %.");
            Assert.AreEqual(GamingCrosshair.DefaultDotSize, GamingCrosshair.DotPercentFromStep(5));
            Assert.AreEqual(GamingCrosshair.DefaultThickness, GamingCrosshair.ThicknessPercentFromStep(3));
            Assert.AreEqual(GamingCrosshair.DefaultGap, GamingCrosshair.GapPercentFromStep(3));
            Assert.AreEqual(GamingCrosshair.DefaultDotSize, GamingCrosshair.DotPercentFromStep(42));

            foreach (var scale in new Func<int, double>[] { GamingCrosshair.SizeScale, GamingCrosshair.DotScale, GamingCrosshair.ThicknessScale, GamingCrosshair.GapScale })
                for (int p = 2; p <= 100; p++)
                    Assert.IsTrue(scale(p) > scale(p - 1) && scale(p - 1) > 0, $"{p} % must be more than {p - 1} %.");
        }

        [TestMethod]
        public void EveryPercent_DrawsASymmetricVisibleCrosshair()
        {
            foreach (var style in AllStyles)
                foreach (int height in new[] { 1080, 1440, 2160 })
                    foreach (int p in new[] { 1, 5, 20, 40, 49, 100 })
                    {
                        var bmp = GamingCrosshair.Render(style, new CrosshairColors(Green), GamingCrosshair.UnitFor(height, p), p, p, p, true, 100);
                        int n = bmp.Size;
                        Assert.IsTrue(bmp.Pixels.Any(q => ((q >> 8) & 0xFF) > 100), $"{style} {height} {p}%: no visible colour.");
                        for (int i = 0; i < n; i++) Assert.AreEqual(0u, bmp[i, 0] | bmp[0, i] | bmp[n - 1, i] | bmp[i, n - 1], $"{style} {height} {p}%: cut off.");
                        for (int y = 0; y < n; y++)
                            for (int x = 0; x < n; x++)
                                Assert.IsTrue(Math.Abs((int)Alpha(bmp[x, y]) - (int)Alpha(bmp[n - 1 - x, n - 1 - y])) <= 16, $"{style} {height} {p}%: off centre.");
                    }
        }

        [TestMethod]
        public void DotSize_ChangesOnlyTheDot()
        {
            var medium = GamingCrosshair.Render(CrosshairStyle.CrossDot, new CrosshairColors(Green), 3.0, GamingCrosshair.DefaultDotSize);
            var smallest = GamingCrosshair.Render(CrosshairStyle.CrossDot, new CrosshairColors(Green), 3.0, 50);
            var largest = GamingCrosshair.Render(CrosshairStyle.CrossDot, new CrosshairColors(Green), 3.0, 100);
            Assert.AreEqual(medium.Size, smallest.Size);
            int c = medium.Size / 2;
            Assert.AreEqual(Green, medium[c + 1, c], "The standard dot is about 3 pixels wide.");
            Assert.AreNotEqual(Green, smallest[c + 1, c], "Smaller dot.");
            Assert.IsTrue(((smallest[c, c] >> 8) & 0xFF) > 200, "A small dot still has a coloured centre.");
            Assert.AreNotEqual(medium[c + 2, c + 2], largest[c + 2, c + 2], "Largest dot is bigger.");
            // The cross arms (7 px or more from the centre) are identical.
            for (int y = 0; y < medium.Size; y++)
                for (int x = 0; x < medium.Size; x++)
                    if (Math.Max(Math.Abs(x - c), Math.Abs(y - c)) >= 7)
                        Assert.AreEqual(medium[x, y], smallest[x, y], $"Pixel {x},{y} outside the dot changed.");
        }

        [TestMethod]
        public void AutoContrast_WithTwoTone_StaysTwoTone()
        {
            var chosen = GamingCrosshair.ParseColors("#FF2BD6", "#FFFFFF");
            foreach (uint bg in new[] { 0xFF101418u, 0xFFF4F6F8u, 0xFF2E8B57u, 0xFF87CEEBu })
            {
                var picker = new ContrastPicker(CrosshairContrast.Candidates(chosen), chosen);
                var picked = Settle(picker, Plain(bg));
                Assert.IsTrue(picked.HasEdge, "Stays two-tone.");
                Assert.IsTrue(CrosshairContrast.Score(picked.Core, bg) > 0.4, $"{picked.Core:X8} on {bg:X8}");
                for (double t = 1000; t < 1200; t += 16) Assert.IsTrue(picker.Shown(t).HasEdge, "Also during a fade.");
            }
            Assert.IsTrue(CrosshairContrast.Candidates(new CrosshairColors(Green)).All(c => !c.HasEdge));
        }

        [TestMethod]
        public void ContrastScore_IsBetween0And1_WhicheverColourIsDarker()
        {
            foreach (uint a in new[] { Black, White, Green, Magenta, 0xFF101418u, 0xFFF4F6F8u })
                foreach (uint b in new[] { Black, White, Green, Magenta, 0xFF101418u, 0xFFF4F6F8u })
                {
                    double s = CrosshairContrast.Score(a, b);
                    Assert.IsTrue(s >= 0 && s <= 1.0001, $"{a:X8} on {b:X8}: {s}");
                    Assert.AreEqual(s, CrosshairContrast.Score(b, a), 1e-9, "Symmetric.");
                    if (a == b) Assert.AreEqual(0, s, 1e-9);
                }
        }

        [TestMethod]
        public void TwoToneAndDotSize_PersistAndClone()
        {
            ScreenBrightnessService.ForceActiveForTesting = true;
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.IsFalse(s.Colors.HasEdge, "Default is a single colour.");
            Assert.AreEqual(GamingCrosshair.DefaultDotSize, s.DotSize, "Default dot is medium.");

            ScreenBrightnessService.SetCrosshairAutoContrast(true);
            ScreenBrightnessService.SetCrosshairCoreColor("#00e5ff");
            ScreenBrightnessService.SetCrosshairEdgeColor("#ffffff");
            ScreenBrightnessService.SetCrosshairDotSize(12);
            ScreenBrightnessService.InvalidateConfigCache();
            s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(new CrosshairColors(0xFF00E5FF, White), s.Colors);
            Assert.AreEqual(12, s.DotSize);
            Assert.IsTrue(s.Enabled, "Choosing a preset or dot size shows the crosshair.");
            Assert.IsFalse(s.AutoContrast, "Choosing a colour turns automatic colour off.");
            ScreenBrightnessService.SetCrosshairAutoContrast(true);
            ScreenBrightnessService.SetCrosshairEdgeColor("#FFFFFF");
            Assert.IsTrue(ScreenBrightnessService.GetCrosshairSettings().AutoContrast, "An edge colour works together with automatic colour.");
            var clone = ScreenBrightnessService.LoadConfig();
            Assert.AreEqual("#FFFFFF", clone.CrosshairEdgeColor);
            Assert.AreEqual(12, clone.CrosshairDotPercent);

            ScreenBrightnessService.SetCrosshairDotSize(420);
            Assert.AreEqual(100, ScreenBrightnessService.GetCrosshairSettings().DotSize);
            ScreenBrightnessService.SetCrosshairEdgeColor(null);
            Assert.IsFalse(ScreenBrightnessService.GetCrosshairSettings().Colors.HasEdge, "None removes the edge.");
        }

        [TestMethod]
        public void SettingsFromBeforeThePercentSliders_KeepTheirLook()
        {
            // An older settings file or backup only has the steps.
            File.WriteAllText(ScreenBrightnessService.ConfigFilePath,
                "{\"CrosshairSize\":\"Large\",\"CrosshairDotSize\":1,\"CrosshairThickness\":1,\"CrosshairGap\":5,\"CrosshairOpacity\":45}");
            ScreenBrightnessService.InvalidateConfigCache();
            var s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(100, s.Size);
            Assert.AreEqual(50, s.DotSize);
            Assert.AreEqual(40, s.Thickness);
            Assert.AreEqual(100, s.Gap);
            Assert.AreEqual(45, s.Opacity);

            // Moving one slider leaves the others alone, and 1 % is not mistaken for the old step 1.
            ScreenBrightnessService.SetCrosshairThickness(1);
            ScreenBrightnessService.InvalidateConfigCache();
            s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual(1, s.Thickness);
            Assert.AreEqual(50, s.DotSize);

            ScreenBrightnessService.ResetCrosshairToDefaults();
            s = ScreenBrightnessService.GetCrosshairSettings();
            Assert.AreEqual((GamingCrosshair.DefaultSizePercent, GamingCrosshair.DefaultDotSize, GamingCrosshair.DefaultThickness, GamingCrosshair.DefaultGap), (s.Size, s.DotSize, s.Thickness, s.Gap));
        }

        // ---- Preview on the gaming screen ----------------------------------------------------------------

        [TestMethod]
        public void Preview_IsSolidFor5Seconds_ThenFades_AndIsGoneAt7()
        {
            Assert.AreEqual(255, GamingCrosshair.PreviewAlpha(0));
            Assert.AreEqual(255, GamingCrosshair.PreviewAlpha(5000));
            Assert.AreEqual(128, GamingCrosshair.PreviewAlpha(6000), 1);
            Assert.IsTrue(GamingCrosshair.PreviewAlpha(6990) > 0);
            Assert.AreEqual(0, GamingCrosshair.PreviewAlpha(7000));
            for (int t = 5016; t < 7000; t += 16) Assert.IsTrue(GamingCrosshair.PreviewAlpha(t) <= GamingCrosshair.PreviewAlpha(t - 16));
        }

        [TestMethod]
        public void Preview_IsAskedForByEveryLookChange_NotByTheGamesList()
        {
            var asked = new System.Collections.Generic.List<bool>();
            void Listen(bool show) => asked.Add(show);
            ScreenBrightnessService.CrosshairPreviewRequested += Listen;
            try
            {
                ScreenBrightnessService.SetCrosshairStyle(CrosshairStyle.Dot);
                ScreenBrightnessService.SetCrosshairSize(50);
                ScreenBrightnessService.SetCrosshairDotSize(50);
                ScreenBrightnessService.SetCrosshairThickness(50);
                ScreenBrightnessService.SetCrosshairGap(50);
                ScreenBrightnessService.SetCrosshairOpacity(50);
                ScreenBrightnessService.SetCrosshairOutline(false);
                ScreenBrightnessService.SetCrosshairCoreColor("#FFFFFF");
                ScreenBrightnessService.SetCrosshairEdgeColor("#000000");
                ScreenBrightnessService.SetCrosshairAutoContrast(true);
                ScreenBrightnessService.SetCrosshairPosition("Game");
                ScreenBrightnessService.SetCrosshairOnlyInGames(true);
                ScreenBrightnessService.ResetCrosshairToDefaults();
                ScreenBrightnessService.SetCrosshairEnabled(true);
                Assert.AreEqual(14, asked.Count(a => a));
                ScreenBrightnessService.AddCrosshairGame("Game.exe");
                ScreenBrightnessService.RemoveCrosshairGame("Game.exe");
                Assert.AreEqual(14, asked.Count);
                ScreenBrightnessService.SetCrosshairEnabled(false);
                Assert.IsFalse(asked.Last(), "Switching it off ends a running preview.");
            }
            finally
            {
                ScreenBrightnessService.CrosshairPreviewRequested -= Listen;
            }
        }

        [TestMethod]
        public void SettingsWindow_NeverOpensOnTopOfTheCrosshair()
        {
            var work = new GamingCrosshair.PixelRect(0, 0, 1920, 1040);
            (int, int) Place(int x, int y, int w = 620, int h = 800) =>
                GamingCrosshair.BesideCentre(work, 960, 540, new GamingCrosshair.PixelRect(x, y, x + w, y + h), 120);
            Assert.AreEqual((1080, 120), Place(650, 120), "Centred: moves to the right of the crosshair.");
            Assert.AreEqual((20, 100), Place(20, 100), "Already clear: stays.");
            Assert.AreEqual((2100, 100), Place(2100, 100), "On another screen: stays.");
            Assert.AreEqual((1080, 240), Place(650, 600), "Kept above the taskbar.");
            Assert.AreEqual((920, 120), Place(400, 120, w: 1000), "Too wide for either side: as far right as possible.");
        }

        // ---- Tray gate ----------------------------------------------------------------------------------

        [TestMethod]
        public void GamingModeMenu_IsAlwaysThereAndShort()
        {
            var app = Source("App.axaml.cs");
            int add = app.IndexOf("trayIcon.Menu.Items.Add(BuildGamingModeMenu());", StringComparison.Ordinal);
            int organizer = app.IndexOf("new NativeMenuItem(\"Desktop Organizer\")", StringComparison.Ordinal);
            Assert.IsTrue(add > 0 && add < organizer);
            StringAssert.Matches(app[..add], new System.Text.RegularExpressions.Regex(@"\n            \}\s+// The crosshair does not need brightness control[^\n]*\n\s*$"),
                "The menu must not be inside the brightness-only block.");
            StringAssert.Contains(app, "new NativeMenuItem(\"Gaming Mode\")");
            var menu = App.BuildGamingModeMenu().Menu!;
            var names = menu.Items.OfType<Avalonia.Controls.NativeMenuItem>().Where(i => i is not Avalonia.Controls.NativeMenuItemSeparator).Select(i => i.Header!.Trim('✓', ' ')).ToArray();
            CollectionAssert.AreEqual(new[] { "Crosshair", "Automatic colour", "Only in my games", "Crosshair settings…" }, names, "The menu stays short.");
            StringAssert.Contains(app, "GamingCrosshairOverlay.Start();");
        }
    }
}
