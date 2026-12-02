using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>The updater's release-notes hash fallback must read the format build.cmd writes.</summary>
    [TestClass]
    public class UpdateReleaseNotesHashTests
    {
        private const string Hex = "5bef2e745bc8341c9ecb76fe00b6cf38baab2a2626244ba18b569b864931c2a2";

        [TestMethod]
        public void ReadsTheReleasePipelineFormat()
        {
            var body = "### Fixed\n- Something.\n\n### SHA-256\n- KeyPulse.exe: `" + Hex.ToUpperInvariant() + "`\n";
            Assert.AreEqual(Hex, UpdateChecker.TryParseSha256FromReleaseNotes(body));
        }

        [DataTestMethod]
        [DataRow("SHA-256: `" + Hex + "`")]
        [DataRow("SHA256: " + Hex)]
        [DataRow("hash: " + Hex)]
        public void StillReadsTheOlderForms(string body)
        {
            Assert.AreEqual(Hex, UpdateChecker.TryParseSha256FromReleaseNotes(body));
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("### SHA-256\n- KeyPulse.exe: `not-a-hash`")]
        [DataRow("- Other.exe: `" + Hex + "`")]
        public void ReturnsNullWithoutAKeyPulseHash(string? body)
        {
            Assert.IsNull(UpdateChecker.TryParseSha256FromReleaseNotes(body));
        }
    }
}
