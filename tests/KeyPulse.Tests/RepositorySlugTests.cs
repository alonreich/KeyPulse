using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// REPOSLUG_01: the updater's owner/repo comes from git remote origin at build time. A placeholder
    /// ("dev-user/...") made every update check fail with "No release found on GitHub".
    /// </summary>
    [TestClass]
    public class RepositorySlugTests
    {
        [TestMethod]
        public void RepositorySlug_IsARealOwnerRepo_NotAPlaceholder()
        {
            Assert.IsTrue(Regex.IsMatch(Program.RepositorySlug, "^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$"), Program.RepositorySlug);
            StringAssert.EndsWith(Program.RepositorySlug, "/KeyPulse");
            Assert.IsFalse(Program.RepositorySlug.StartsWith("dev-user/", System.StringComparison.OrdinalIgnoreCase),
                "Placeholder owner: updates would look in a repository that has no releases.");
            StringAssert.Contains(Program.LatestReleaseApiUrl, "/repos/" + Program.RepositorySlug + "/releases/latest");
        }

        [TestMethod]
        public void Publisher_IsTheRepositoryOwner_InCodeAndVersionInfo()
        {
            Assert.AreEqual(Program.RepositorySlug.Split('/')[0], BuildRepositoryInfo.Owner);
            Assert.AreNotEqual("Dev User", BuildRepositoryInfo.Owner);
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(Program).Assembly.Location);
            Assert.AreEqual(BuildRepositoryInfo.Owner, info.CompanyName);
            StringAssert.Contains(info.LegalCopyright, BuildRepositoryInfo.Owner);
        }
    }
}
