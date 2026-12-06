using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// User-reported: after waking from sleep or the first sign-in after a restart, Ctrl+Alt+Plus/Minus
    /// and the master slider often did nothing until a single-screen slider was dragged. Master moves
    /// start from each screen's virtual (beyond 0..100) level; when those were stale (the hardware was
    /// read back with different values) or every screen sat past the same limit, every step clamped
    /// to the level the screens already had. Dragging one screen re-anchored the virtual levels, which
    /// is why that "fixed" it.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class ScreenBrightnessMasterDeadZoneTests
    {
        private string? _sandbox;
        private ConcurrentQueue<(int Slot, int B, int C)> _writes = new();
        private readonly List<(IntPtr HMonitor, string HardwareId, bool IsPrimary)> _monitors = new()
        {
            (new IntPtr(0x3001), "MON-A", true),
            (new IntPtr(0x3002), "MON-B", false),
            (new IntPtr(0x3003), "MON-C", false)
        };

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_master_deadzone_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            _writes = new ConcurrentQueue<(int, int, int)>();
            ScreenBrightnessService.ForceActiveForTesting = true;
            ScreenBrightnessService.ConnectedMonitorsOverrideForTesting = () => _monitors;
            ScreenBrightnessService.HardwareWriteOverrideForTesting = (slot, b, c, wb, wc) =>
            {
                _writes.Enqueue((slot, b, c));
                return true;
            };
            ScreenBrightnessService.ResetToDefaults();
            ScreenBrightnessService.ResetWriteSchedulerForTesting();
            ScreenBrightnessService.InvalidateMonitorCache();
        }

        [TestCleanup]
        public void Cleanup()
        {
            Thread.Sleep(150);
            ScreenBrightnessService.ResetWriteSchedulerForTesting();
            ScreenBrightnessService.HardwareWriteOverrideForTesting = null;
            ScreenBrightnessService.ConnectedMonitorsOverrideForTesting = null;
            ScreenBrightnessService.ForceActiveForTesting = null;
            ScreenBrightnessService.InvalidateMonitorCache();
            ConfigStore.ConfigDirectory = null!;
            if (!string.IsNullOrEmpty(_sandbox) && Directory.Exists(_sandbox))
            {
                try { Directory.Delete(_sandbox, true); } catch { }
            }
        }

        /// <summary>Puts the three screens at the given real / virtual brightness (contrast follows, lock-ratio on).</summary>
        private static void Arrange(int[] last, int[] virt)
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            cfg.LockMonitorDifferential = true;
            cfg.FocusModeActive = false;
            for (int i = 0; i < 3; i++)
            {
                var s = cfg.Screens.First(x => x.SlotIndex == i);
                s.LockRatio = true;
                s.LastBrightness = last[i];
                s.LastContrast = last[i];
                s.VirtualBrightness = virt[i];
                s.VirtualContrast = virt[i];
            }
            Assert.IsTrue(ScreenBrightnessService.SaveConfig(cfg));
            Assert.AreEqual(3, ScreenBrightnessService.GetConnectedSlotIndices().Count, "precondition: three fake screens connected");
        }

        private static int[] Levels()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            return Enumerable.Range(0, 3).Select(i => cfg.Screens.First(x => x.SlotIndex == i).LastBrightness).ToArray();
        }

        private static string Show(int[] a) => string.Join("/", a);

        /// <summary>Every screen dimmed to 0 with the master pushed further down: the first "+" must brighten something.</summary>
        [TestMethod]
        public void AllScreensPastTheFloor_FirstPlusPress_VisiblyBrightens()
        {
            Arrange(last: new[] { 0, 0, 0 }, virt: new[] { -30, -20, -10 });

            ScreenBrightnessService.TriggerBrightnessStep(+5);

            var after = Levels();
            Assert.IsTrue(after.Any(b => b > 0), $"Ctrl+Alt+Plus changed nothing: levels stayed {Show(after)}.");
            CollectionAssert.AreEqual(new[] { 0, 0, 5 }, after, "The brightest screen leads; the gaps are kept.");
        }

        /// <summary>Every screen at 100 with the master pushed further up: the first "-" must dim something.</summary>
        [TestMethod]
        public void AllScreensPastTheCeiling_FirstMinusPress_VisiblyDims()
        {
            Arrange(last: new[] { 100, 100, 100 }, virt: new[] { 130, 120, 110 });

            ScreenBrightnessService.TriggerBrightnessStep(-5);

            var after = Levels();
            Assert.IsTrue(after.Any(b => b < 100), $"Ctrl+Alt+Minus changed nothing: levels stayed {Show(after)}.");
            CollectionAssert.AreEqual(new[] { 100, 100, 95 }, after);
        }

        /// <summary>
        /// After wake / sign-in the monitors report real levels the stored virtual levels no longer match.
        /// A press must move from what the screens actually show, not jump or stall.
        /// </summary>
        [TestMethod]
        public void StaleVirtualLevelsAfterWake_PressMovesFromTheRealLevels()
        {
            Arrange(last: new[] { 60, 40, 50 }, virt: new[] { 130, 110, 120 });

            ScreenBrightnessService.TriggerBrightnessStep(-5);

            CollectionAssert.AreEqual(new[] { 55, 35, 45 }, Levels(),
                "Each screen must step down 5 from its real level.");
        }

        /// <summary>The differential-preserving design still holds while part of the gap is visible.</summary>
        [TestMethod]
        public void PartlyClampedGap_IsStillPreserved()
        {
            Arrange(last: new[] { 100, 80, 90 }, virt: new[] { 110, 80, 90 });

            ScreenBrightnessService.TriggerBrightnessStep(-20);

            CollectionAssert.AreEqual(new[] { 90, 60, 70 }, Levels());
        }

        /// <summary>The master slider normalizes before reading its drag baselines.</summary>
        [TestMethod]
        public void NormalizeVirtualBaselines_ReanchorsStaleAndSaturatedLevels()
        {
            Arrange(last: new[] { 100, 100, 40 }, virt: new[] { 130, 115, 10 });

            ScreenBrightnessService.NormalizeVirtualBaselines();

            var cfg = ScreenBrightnessService.LoadConfig();
            var v = Enumerable.Range(0, 3).Select(i => cfg.Screens.First(x => x.SlotIndex == i).VirtualBrightness).ToArray();
            CollectionAssert.AreEqual(new[] { 130, 115, 40 }, v,
                "Only the stale screen is re-anchored; a gap still visible against another screen is kept.");
        }
    }
}
