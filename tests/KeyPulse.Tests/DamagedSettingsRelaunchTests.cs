using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// QA #2: a damaged settings / layout file with no usable last-known-good copy is renamed aside
    /// and the session is locked read-only. That protection (and the warning) must survive a restart;
    /// today the second launch sees "no file" and silently starts blank and editable.
    /// Each "launch" is a fresh Load() against the same disposable folder.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class DamagedSettingsRelaunchTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_relaunch_{Guid.NewGuid():N}");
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

        private const string DamagedJson = "{ \"Hotkeys\": [ { \"DisplayName\": \"half-written";

        /// <summary>Coverage: first launch on a damaged file with no LKG -> renamed aside, read-only, explained.</summary>
        [TestMethod]
        public void Config_FirstLaunchOnDamagedFile_IsQuarantinedReadOnlyAndExplained()
        {
            File.WriteAllText(ConfigStore.ConfigPath, DamagedJson);

            var first = ConfigStore.Load(out var err, out var quarantine);

            Assert.IsTrue(first.IsReadOnlySession, "A damaged file with no LKG must lock the session.");
            Assert.IsFalse(string.IsNullOrEmpty(err));
            Assert.IsNotNull(quarantine);
            Assert.AreEqual(DamagedJson, File.ReadAllText(quarantine!), "The damaged file must be kept byte-for-byte.");
            Assert.IsFalse(ConfigStore.Save(first, out _), "Saving must be refused while the session is read-only.");
        }

        /// <summary>Coverage: damaged file WITH a good LKG -> shortcuts come back and the user is told.</summary>
        [TestMethod]
        public void Config_DamagedFileWithGoodLkg_RecoversShortcutsAndExplains()
        {
            var good = new AppConfig();
            good.Hotkeys.Add(new HotkeyEntry { Id = "keep", KeyCombination = "Ctrl+Alt+K", Action = ActionType.OpenFolder, Target = @"C:\Keep" });
            Assert.IsTrue(ConfigStore.Save(good, out var saveErr), saveErr);
            Assert.IsTrue(File.Exists(ConfigStore.ConfigLkgPath), "A verified save must refresh the LKG copy.");

            File.WriteAllText(ConfigStore.ConfigPath, DamagedJson);
            var loaded = ConfigStore.Load(out var err, out var quarantine);

            Assert.IsFalse(loaded.IsReadOnlySession);
            Assert.AreEqual(1, loaded.Hotkeys.Count);
            Assert.AreEqual(@"C:\Keep", loaded.Hotkeys[0].Target);
            Assert.IsFalse(string.IsNullOrEmpty(err));
            Assert.IsNotNull(quarantine);
        }

        /// <summary>
        /// QA #2 regression (shortcuts): the second launch after a damaged config.json was renamed
        /// aside must still be locked and explained, not a blank, editable list with no message.
        /// </summary>
        [TestMethod]
        public void Config_SecondLaunchAfterQuarantine_StaysLockedAndExplained()
        {
            File.WriteAllText(ConfigStore.ConfigPath, DamagedJson);
            var first = ConfigStore.Load(out _, out var quarantine);
            Assert.IsTrue(first.IsReadOnlySession, "precondition: first launch is read-only");
            Assert.IsNotNull(quarantine, "precondition: the damaged file was renamed aside");

            var second = ConfigStore.Load(out var secondError, out _);

            Assert.IsTrue(second.IsReadOnlySession && !string.IsNullOrEmpty(secondError),
                $"Second launch returned an editable blank config (IsReadOnlySession={second.IsReadOnlySession}, " +
                $"error='{secondError ?? "<none>"}', shortcuts={second.Hotkeys.Count}) although {Path.GetFileName(quarantine)} " +
                "is still unresolved. The user sees an empty list with no explanation and the next save starts a new config.");
        }

        /// <summary>Coverage: first launch on a damaged layout file with no LKG -> protective read-only mode.</summary>
        [TestMethod]
        public void Layouts_FirstLaunchOnDamagedFile_IsReadOnly()
        {
            File.WriteAllText(DesktopOrganizerService.ConfigPath, "{ \"Profiles\": [ {");
            var first = DesktopOrganizerService.LoadConfigDetailed();
            Assert.AreEqual(DesktopOrganizerLoadStatus.Corrupt, first.Status);
            Assert.IsTrue(first.IsReadOnly);
            Assert.IsTrue(Directory.GetFiles(_sandbox!, "desktop_organizer.damaged-*.json").Length == 1, "The damaged layout file must be kept aside.");
        }

        /// <summary>QA #2 regression (desktop layouts): same rule for desktop_organizer.json.</summary>
        [TestMethod]
        public void Layouts_SecondLaunchAfterQuarantine_StaysReadOnly()
        {
            File.WriteAllText(DesktopOrganizerService.ConfigPath, "{ \"Profiles\": [ {");
            var first = DesktopOrganizerService.LoadConfigDetailed();
            Assert.IsTrue(first.IsReadOnly, "precondition: first launch is read-only");

            var second = DesktopOrganizerService.LoadConfigDetailed();

            Assert.IsTrue(second.IsReadOnly,
                $"Second launch reported Status={second.Status} (editable, no message) although " +
                $"{Directory.GetFiles(_sandbox!, "desktop_organizer.damaged-*.json").Select(Path.GetFileName).FirstOrDefault()} is unresolved; " +
                "the layout list is silently empty and auto-snapshots / Save Layout start a fresh file while the saved layouts sit unnoticed in the damaged copy.");
        }
    }
}
