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
    /// Audit #51: a brightness change made while a monitor is still waking (DDC/CI not answering, so the
    /// read-before-write failed and nothing was sent) is delivered once the monitor answers a read.
    /// Audit #52: screen cards can be swapped; the order is remembered and links stay between positions.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class WakeRecoveryAndScreenOrderTests
    {
        private string? _sandbox;
        private ConcurrentQueue<(int Slot, int B, int C)> _writes = new();
        private volatile bool _writeSucceeds = true;
        private volatile bool _busReady;
        private List<(IntPtr HMonitor, string HardwareId, bool IsPrimary)> _monitors = new();

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_wake_order_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            _writes = new ConcurrentQueue<(int, int, int)>();
            _writeSucceeds = true;
            _busReady = false;
            _monitors = new List<(IntPtr, string, bool)>
            {
                (new IntPtr(0x2001), "MON-A", true),
                (new IntPtr(0x2002), "MON-B", false),
                (new IntPtr(0x2003), "MON-C", false)
            };
            ScreenBrightnessService.ForceActiveForTesting = true;
            ScreenBrightnessService.ConnectedMonitorsOverrideForTesting = () => _monitors;
            ScreenBrightnessService.HardwareWriteOverrideForTesting = (slot, b, c, wb, wc) =>
            {
                _writes.Enqueue((slot, b, c));
                return _writeSucceeds;
            };
            ScreenBrightnessService.BusReadyProbeOverrideForTesting = (_, _) => _busReady;
            ScreenBrightnessService.WakeProbeIntervalMsForTesting = 50;
            ScreenBrightnessService.ResetToDefaults();
            ScreenBrightnessService.ResetWriteSchedulerForTesting();
            ScreenBrightnessService.InvalidateMonitorCache();
        }

        [TestCleanup]
        public void Cleanup()
        {
            ScreenBrightnessService.EndWakeRecoveryWindowForTesting();
            Thread.Sleep(150);
            ScreenBrightnessService.ResetWriteSchedulerForTesting();
            ScreenBrightnessService.BusReadyProbeOverrideForTesting = null;
            ScreenBrightnessService.WakeProbeIntervalMsForTesting = null;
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

        private int WriteCount(int slot) => _writes.Count(w => w.Slot == slot);

        private static bool WaitFor(Func<bool> condition, int timeoutMs)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return true;
                Thread.Sleep(20);
            }
            return condition();
        }

        [TestMethod]
        public void Wake_ChangeThatSentNothing_IsDeliveredOnceTheMonitorAnswers()
        {
            _writeSucceeds = false;
            ScreenBrightnessService.RequestScreenLevelChange(0, 70, 70);
            Assert.IsTrue(WaitFor(() => WriteCount(0) == 1, 2000), "The first attempt must run (and fail).");

            _writeSucceeds = true;
            ScreenBrightnessService.BeginWakeRecoveryWindow(5000);
            ScreenBrightnessService.ParkUntilBusReady(0, "test");
            Assert.IsTrue(ScreenBrightnessService.IsSlotAwaitingBusReadyForTesting(0));

            Thread.Sleep(300);
            Assert.AreEqual(1, WriteCount(0), "Nothing may be written while the monitor does not answer reads.");

            _busReady = true;
            Assert.IsTrue(WaitFor(() => WriteCount(0) == 2, 2000), "The parked level must be delivered once the monitor answers.");
            Assert.AreEqual(70, _writes.Last(w => w.Slot == 0).B);
            Assert.IsFalse(ScreenBrightnessService.IsSlotAwaitingBusReadyForTesting(0));

            Thread.Sleep(300);
            Assert.AreEqual(2, WriteCount(0), "Delivery happens exactly once.");
        }

        [TestMethod]
        public void Park_OutsideWakeWindow_DoesNothing()
        {
            ScreenBrightnessService.EndWakeRecoveryWindowForTesting();
            ScreenBrightnessService.ParkUntilBusReady(1, "test");
            Assert.IsFalse(ScreenBrightnessService.IsSlotAwaitingBusReadyForTesting(1));
        }

        [TestMethod]
        public void SwapDisplayPositions_ReordersAndIsRemembered()
        {
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, ScreenBrightnessService.GetDisplayOrder());

            Assert.IsTrue(ScreenBrightnessService.SwapDisplayPositions(0, 2));
            CollectionAssert.AreEqual(new[] { 2, 1, 0 }, ScreenBrightnessService.GetDisplayOrder());

            // Names stay with their monitor.
            var cfg = ScreenBrightnessService.LoadConfig();
            Assert.AreEqual("Screen A", cfg.Screens.First(s => s.SlotIndex == 0).CustomNickname);
            Assert.AreEqual(2, cfg.Screens.First(s => s.SlotIndex == 0).DisplayPosition);

            // Survives a reload from disk.
            ScreenBrightnessService.InvalidateConfigCache();
            CollectionAssert.AreEqual(new[] { 2, 1, 0 }, ScreenBrightnessService.GetDisplayOrder());
        }

        [TestMethod]
        public void SwapDisplayPositions_KeepsLinksBetweenPositions()
        {
            ScreenBrightnessService.SetScreenLinkedToNext(0, true); // link between the 1st and 2nd card
            Assert.IsTrue(ScreenBrightnessService.SwapDisplayPositions(0, 2)); // order: C, B, A

            var cfg = ScreenBrightnessService.LoadConfig();
            Assert.IsTrue(cfg.Screens.First(s => s.SlotIndex == 2).IsLinkedToNext, "The first card (now C) keeps the link to its right.");
            Assert.IsFalse(cfg.Screens.First(s => s.SlotIndex == 0).IsLinkedToNext, "The last card has nothing to its right.");
            CollectionAssert.AreEquivalent(new[] { 2, 1 }, ScreenBrightnessService.GetLinkedSlotGroup(cfg, 2));
        }

        [TestMethod]
        public void StaleSnapshotSave_DoesNotRevertCardOrder()
        {
            var stale = ScreenBrightnessService.LoadConfig();
            Assert.IsTrue(ScreenBrightnessService.SwapDisplayPositions(0, 1));

            stale.Screens.First(s => s.SlotIndex == 2).CustomNickname = "Right";
            Assert.IsTrue(ScreenBrightnessService.SaveConfig(stale));

            CollectionAssert.AreEqual(new[] { 1, 0, 2 }, ScreenBrightnessService.GetDisplayOrder());
            Assert.AreEqual("Right", ScreenBrightnessService.LoadConfig().Screens.First(s => s.SlotIndex == 2).CustomNickname);
        }

        [TestMethod]
        public void InvalidPositions_FallBackToSlotOrder()
        {
            var cfg = ScreenBrightnessService.LoadConfig();
            foreach (var s in cfg.Screens) s.DisplayPosition = 0;
            Assert.IsTrue(ScreenBrightnessService.SaveConfig(cfg));
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, ScreenBrightnessService.GetDisplayOrder());
        }
    }
}
