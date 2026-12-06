using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// QA #1: a background save that cannot reach the disk (file locked by another program, disk
    /// full, folder made read-only) must not fail silently. ConfigStore raises BackgroundSaveFailed,
    /// but the app has to listen to it and tell the user. QA #4: the failed snapshot must stay
    /// queued so Load() / Flush() still see it.
    /// Chaos cases use an exclusive file handle as the fault injection; no real disk is filled.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class ConfigSaveFailureTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_savefail_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
            ConfigStore.RegisterLiveOwner(null);
        }

        [TestCleanup]
        public void Cleanup()
        {
            ConfigStore.Flush();
            ConfigStore.RegisterLiveOwner(null);
            ConfigStore.ConfigDirectory = null!;
            if (!string.IsNullOrEmpty(_sandbox) && Directory.Exists(_sandbox))
            {
                try { Directory.Delete(_sandbox, true); } catch { }
            }
        }

        private static AppConfig ConfigWith(int shortcutCount)
        {
            var cfg = new AppConfig();
            for (var i = 0; i < shortcutCount; i++)
            {
                cfg.Hotkeys.Add(new HotkeyEntry
                {
                    Id = "qa-" + i,
                    DisplayName = "Shortcut " + i,
                    KeyCombination = "Ctrl+Alt+" + (char)('A' + i),
                    Action = ActionType.OpenFolder,
                    Target = @"C:\QaFolder" + i
                });
            }
            return cfg;
        }

        private static string SourcePath(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return Path.Combine(dir!.FullName, "src", "KeyPulse", file);
        }

        /// <summary>Fault injection: holds config.json exclusively while one background save runs.</summary>
        private static string? QueueSaveWhileLocked(AppConfig snapshot, out bool stillQueued, out int loadSeesShortcuts)
        {
            using var failed = new ManualResetEventSlim(false);
            string? reported = null;
            Action<string> handler = e => { reported = e; failed.Set(); };
            ConfigStore.BackgroundSaveFailed += handler;
            try
            {
                using (new FileStream(ConfigStore.ConfigPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(ConfigStore.QueueSave(snapshot, out var qErr), "QueueSave should accept the snapshot: " + qErr);
                    Assert.IsTrue(failed.Wait(TimeSpan.FromSeconds(15)), "BackgroundSaveFailed was not raised while config.json was locked.");
                    stillQueued = ConfigStore.HasPendingWrite;
                    loadSeesShortcuts = ConfigStore.Load(out _, out _).Hotkeys.Count;
                }
                return reported;
            }
            finally
            {
                ConfigStore.BackgroundSaveFailed -= handler;
            }
        }

        /// <summary>
        /// Coverage (store side of the chaos case): a locked config.json makes the background write
        /// fail; the old file stays byte-for-byte intact, the failure event fires with a reason, no
        /// staging file is left, and the next save after the lock is gone reaches the disk.
        /// </summary>
        [TestMethod]
        public void LockedConfigFile_BackgroundSaveFails_OldFileIntact_EventRaised_NextSaveRecovers()
        {
            Assert.IsTrue(ConfigStore.Save(ConfigWith(1), out var err), err);
            var before = File.ReadAllText(ConfigStore.ConfigPath);

            var reported = QueueSaveWhileLocked(ConfigWith(2), out _, out _);

            Assert.IsFalse(string.IsNullOrWhiteSpace(reported), "The failure event must carry a reason.");
            Assert.AreEqual(before, File.ReadAllText(ConfigStore.ConfigPath), "A failed write must leave the previous file byte-for-byte intact.");
            Assert.IsFalse(Directory.GetFiles(_sandbox!, "*.tmp").Any(), "No staging .tmp file may be left behind.");

            Assert.IsTrue(ConfigStore.QueueSave(ConfigWith(3), out var qErr), qErr);
            Assert.IsTrue(ConfigStore.Flush(out var flushErr), "Flush after the lock is released should succeed: " + flushErr);
            var reloaded = ConfigStore.Load(out var loadErr, out _);
            Assert.IsNull(loadErr);
            Assert.AreEqual(3, reloaded.Hotkeys.Count);
        }

        /// <summary>
        /// QA #4 regression: documented contract (persistence-interop.md, ConfigStore.DrainPending
        /// comment): "A failed background write stays queued"; Load() keeps returning it and
        /// Flush() on exit / before rollback and wipe-safety copies retries it. Today Flush() clears
        /// the queued snapshot BEFORE checking whether the write succeeded, so it is dropped.
        /// </summary>
        [TestMethod]
        public void LockedConfigFile_FailedSnapshot_StaysQueued_AndFlushDeliversIt()
        {
            Assert.IsTrue(ConfigStore.Save(ConfigWith(1), out var err), err);

            QueueSaveWhileLocked(ConfigWith(2), out var stillQueued, out var loadSees);

            Assert.IsTrue(stillQueued, "The failed snapshot was dropped from the queue (HasPendingWrite=false).");
            Assert.AreEqual(2, loadSees, "Load() returned the stale on-disk file instead of the newest queued snapshot.");
            Assert.IsTrue(ConfigStore.Flush(out var flushErr), flushErr);
            Assert.AreEqual(2, ConfigStore.Load(out _, out _).Hotkeys.Count, "Flush() after the lock cleared did not deliver the failed snapshot.");
        }

        /// <summary>
        /// QA #1 regression: the running app must subscribe to ConfigStore.BackgroundSaveFailed so a
        /// user whose edits are not reaching the disk is told so (today nothing subscribes: the error
        /// only lands in the crash log and every edit since is lost at the next launch).
        /// </summary>
        [TestMethod]
        public void App_SubscribesToBackgroundSaveFailed_SoTheUserIsTold()
        {
            var srcDir = Path.GetDirectoryName(SourcePath("ConfigStore.cs"))!;
            var subscribers = Directory.GetFiles(srcDir, "*.cs")
                .Where(f => !f.EndsWith("ConfigStore.cs", StringComparison.OrdinalIgnoreCase))
                .Where(f => File.ReadAllText(f).Contains("BackgroundSaveFailed +=", StringComparison.Ordinal))
                .Select(Path.GetFileName)
                .ToList();

            Assert.IsTrue(subscribers.Count > 0,
                "No application code subscribes to ConfigStore.BackgroundSaveFailed. A locked/read-only config.json or a full disk "
                + "makes every save fail with no message to the user; their changes are silently lost on the next launch.");
        }
    }
}
