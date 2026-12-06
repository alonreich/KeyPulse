using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Chaos coverage for the settings write path: a process killed mid-save, and a target held open
    /// by another program (antivirus, sync client, editor). Fault injection only: a leftover staging
    /// file stands in for the kill, an exclusive handle for the foreign lock.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class AtomicWriteChaosTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_atomic_{Guid.NewGuid():N}");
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

        private static AppConfig OneShortcut(string target)
        {
            var cfg = new AppConfig();
            cfg.Hotkeys.Add(new HotkeyEntry { Id = "r", KeyCombination = "Ctrl+Alt+R", Action = ActionType.OpenFolder, Target = target });
            return cfg;
        }

        [TestMethod]
        public void KilledMidSave_LeftoverStagingFile_DoesNotAffectLoadOrNextSave()
        {
            Assert.IsTrue(ConfigStore.Save(OneShortcut(@"C:\Before"), out var err), err);

            // What a process killed between "write temp" and "replace" leaves behind.
            var orphan = Path.Combine(_sandbox!, $"config.json.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(orphan, "{ \"Hotkeys\": [ { \"Id\": \"half");

            var loaded = ConfigStore.Load(out var loadErr, out var quarantine);
            Assert.IsNull(loadErr);
            Assert.IsNull(quarantine);
            Assert.AreEqual(@"C:\Before", loaded.Hotkeys.Single().Target, "The live file must still hold the last complete save.");

            Assert.IsTrue(ConfigStore.Save(OneShortcut(@"C:\After"), out err), err);
            Assert.AreEqual(@"C:\After", ConfigStore.Load(out _, out _).Hotkeys.Single().Target);
        }

        [TestMethod]
        public void TargetLockedByAnotherProgram_WriteFails_OldContentIntact_NoStagingFileLeft()
        {
            var target = Path.Combine(_sandbox!, "state.json");
            File.WriteAllText(target, "{\"v\":1}");

            using (new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var ok = AtomicFileWriter.WriteAtomic(target, "{\"v\":2}", out var error);
                Assert.IsFalse(ok, "Writing over a file another program holds exclusively must report failure.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(error));
            }

            Assert.AreEqual("{\"v\":1}", File.ReadAllText(target), "A failed atomic write must not touch the old content.");
            Assert.AreEqual(0, Directory.GetFiles(_sandbox!, "state.json.*.tmp").Length, "The staging file must be cleaned up.");
        }

        [TestMethod]
        public void MissingFolder_IsCreated_OnFirstWrite()
        {
            var nested = Path.Combine(_sandbox!, "new", "deeper", "state.json");
            Assert.IsTrue(AtomicFileWriter.WriteAtomic(nested, "{}", out var err), err);
            Assert.AreEqual("{}", File.ReadAllText(nested));
        }
    }
}
