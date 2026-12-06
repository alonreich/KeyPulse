using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// A backup file is chosen by the user and may be damaged or tampered with. Inspect/Open must
    /// refuse it with a clear reason, never hang and never throw (QA #5, QA #6), and the core
    /// export -> import journey must reject every kind of damage before anything is restored.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class BackupUntrustedFileTests
    {
        private string? _sandbox;

        [TestInitialize]
        public void Setup()
        {
            _sandbox = Path.Combine(Path.GetTempPath(), $"kp_test_backupfile_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_sandbox);
            ConfigStore.ConfigDirectory = _sandbox;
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

        private static BackupPayload SamplePayload()
        {
            return new BackupPayload
            {
                Shortcuts =
                {
                    new BackupShortcut { Id = "a", DisplayName = "Docs", KeyCombinations = { "Ctrl+Alt+D" }, Action = ActionType.OpenFolder, Target = @"C:\Docs" },
                    new BackupShortcut { Id = "b", DisplayName = "Secret", KeyCombinations = { "Ctrl+Alt+S" }, Action = ActionType.InsertText, Target = "hunter2", IsTargetObfuscated = true }
                }
            };
        }

        private string WriteBackup(string? passphrase)
        {
            var path = Path.Combine(_sandbox!, $"backup_{Guid.NewGuid():N}.json");
            Assert.IsTrue(BackupService.Write(path, SamplePayload(), passphrase, out var err), err);
            return path;
        }

        private static void EditEnvelope(string path, Action<JsonObject> edit)
        {
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            edit(node);
            File.WriteAllText(path, node.ToJsonString());
        }

        // ---- Coverage: core export / import journey and damage detection ----------------------------

        [TestMethod]
        public void Encrypted_WrongPassphrase_IsReportedAsWrongPassphrase_NotAsDamage()
        {
            var path = WriteBackup("correct horse battery");
            var inspection = BackupService.Inspect(path);
            Assert.IsTrue(inspection.Ok, inspection.Error);
            Assert.IsTrue(inspection.IsEncrypted);
            Assert.IsNull(inspection.Payload, "An encrypted payload must not be readable before unlocking.");

            var wrong = BackupService.Open(inspection, "not the password");
            Assert.IsFalse(wrong.Ok);
            Assert.IsTrue(wrong.WrongPassphrase);

            var right = BackupService.Open(inspection, "correct horse battery");
            Assert.IsTrue(right.Ok, right.Error);
            Assert.AreEqual(2, right.Payload!.Shortcuts.Count);
            Assert.AreEqual("hunter2", right.Payload.Shortcuts[1].Target);
        }

        [TestMethod]
        public void Encrypted_TamperedCipherText_IsRefused()
        {
            var path = WriteBackup("correct horse battery");
            EditEnvelope(path, env =>
            {
                var bytes = Convert.FromBase64String(env["Payload"]!.GetValue<string>());
                bytes[0] ^= 0x01;
                env["Payload"] = Convert.ToBase64String(bytes);
            });

            var inspection = BackupService.Inspect(path);
            Assert.IsTrue(inspection.Ok, inspection.Error);
            var opened = BackupService.Open(inspection, "correct horse battery");
            Assert.IsFalse(opened.Ok, "AES-GCM must reject a modified cipher text.");
            Assert.IsNull(opened.Payload);
        }

        [TestMethod]
        public void Unencrypted_TamperedPayload_FailsIntegrityCheck()
        {
            var path = WriteBackup(null);
            EditEnvelope(path, env =>
            {
                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(env["Payload"]!.GetValue<string>()));
                var tampered = json.Replace("Docs", "Evil", StringComparison.Ordinal);
                Assert.AreNotEqual(json, tampered, "precondition: the payload was actually modified");
                json = tampered;
                env["Payload"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
            });

            var inspection = BackupService.Inspect(path);
            Assert.IsFalse(inspection.Ok);
            StringAssert.Contains(inspection.Error, "integrity");
        }

        [TestMethod]
        public void TruncatedFile_FromInterruptedCopy_IsRefusedWithReason()
        {
            var path = WriteBackup(null);
            var text = File.ReadAllText(path);
            File.WriteAllText(path, text.Substring(0, text.Length / 2));

            var inspection = BackupService.Inspect(path);
            Assert.IsFalse(inspection.Ok);
            Assert.IsFalse(string.IsNullOrWhiteSpace(inspection.Error));
        }

        [TestMethod]
        public void NewerFormatVersion_IsRefused()
        {
            var path = WriteBackup(null);
            EditEnvelope(path, env => env["FormatVersion"] = BackupEnvelope.CurrentFormatVersion + 1);
            var inspection = BackupService.Inspect(path);
            Assert.IsFalse(inspection.Ok);
            StringAssert.Contains(inspection.Error, "newer version");
        }

        [TestMethod]
        public void Write_ToUnwritableDestination_FailsCleanly_AndLeavesNoFile()
        {
            // The destination's parent is a FILE, so the folder can never be created (stands in for
            // a missing / read-only / disconnected export location).
            var blocker = Path.Combine(_sandbox!, "not_a_folder");
            File.WriteAllText(blocker, "x");
            var destination = Path.Combine(blocker, "backup.json");

            var ok = BackupService.Write(destination, SamplePayload(), "correct horse battery", out var err);

            Assert.IsFalse(ok);
            Assert.IsFalse(string.IsNullOrWhiteSpace(err));
            Assert.AreEqual("x", File.ReadAllText(blocker));
        }

        // ---- QA #5 ----------------------------------------------------------------------------------

        /// <summary>
        /// QA #5 regression: the PBKDF2 work factor comes straight from the file. A damaged or crafted
        /// value must be refused at Inspect, before the unlock dialog spends (at int.MaxValue) about
        /// 7,000x the normal unlock time per attempt, with no way to cancel.
        /// </summary>
        [TestMethod]
        public void Encrypted_AbsurdKdfIterations_IsRefusedBeforeUnlock()
        {
            var path = WriteBackup("correct horse battery");

            var normal = BackupService.Inspect(path);
            var sw = Stopwatch.StartNew();
            Assert.IsTrue(BackupService.Open(normal, "correct horse battery").Ok);
            sw.Stop();
            var projectedMinutes = sw.Elapsed.TotalMinutes * ((double)int.MaxValue / BackupService.DefaultKdfIterations);
            Console.WriteLine($"Unlock at {BackupService.DefaultKdfIterations:N0} iterations took {sw.ElapsedMilliseconds} ms; "
                + $"at {int.MaxValue:N0} iterations one attempt would take about {projectedMinutes:N0} minutes.");

            EditEnvelope(path, env => env["KdfIterations"] = int.MaxValue);
            var inspection = BackupService.Inspect(path);

            Assert.IsFalse(inspection.Ok,
                $"Inspect accepted KdfIterations={int.MaxValue:N0}. Unlocking would run PBKDF2 that many times "
                + $"(~{projectedMinutes:N0} min per attempt, up to 5 attempts, no cancel) while the dialog says 'Unlocking the backup...'.");
        }

        // ---- QA #6 ----------------------------------------------------------------------------------

        /// <summary>
        /// QA #6 regression: Inspect is documented "Never throws". An old-format settings copy with an
        /// empty (null) shortcut row makes it throw NullReferenceException, so the user gets the
        /// generic "Import failed" message instead of the reason.
        /// </summary>
        [TestMethod]
        public void LegacyCopy_WithNullShortcutRow_IsHandledWithoutThrowing()
        {
            var path = Path.Combine(_sandbox!, "old_config_copy.json");
            File.WriteAllText(path, "{\"Hotkeys\":[null,{\"Id\":\"x\",\"KeyCombinations\":[\"Ctrl+Alt+X\"],\"Action\":0,\"Target\":\"C:\\\\X\"}]}");

            BackupInspection? inspection = null;
            Exception? thrown = null;
            try { inspection = BackupService.Inspect(path); }
            catch (Exception ex) { thrown = ex; }

            Assert.IsNull(thrown, "Inspect threw " + thrown?.GetType().Name + ": " + thrown?.Message);
            Assert.IsTrue(inspection!.Ok || !string.IsNullOrWhiteSpace(inspection.Error),
                "A refused file must say why.");
        }
    }
}
