using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Regression: tabDescriptions had one entry fewer than tabNames, so opening Settings with the last
    /// tab remembered threw IndexOutOfRangeException after the main window was hidden - nothing appeared.
    /// </summary>
    [TestClass]
    public class SettingsTabArrayLengthTests
    {
        [TestMethod]
        public void SettingsTabArrays_HaveOneEntryPerTab()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "KeyPulse"))) dir = dir.Parent;
            Assert.IsNotNull(dir);
            var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", "MainWindow.Settings.cs"));

            foreach (var name in new[] { "tabNames", "tabDescriptions" })
            {
                var m = Regex.Match(src, @"string\[\]\s+" + name + @"\s*=\s*\{(?<body>.*?)\};", RegexOptions.Singleline);
                Assert.IsTrue(m.Success, $"{name} array not found in MainWindow.Settings.cs");
                int count = Regex.Matches(m.Groups["body"].Value, "\"(?:[^\"\\\\]|\\\\.)*\"").Count;
                Assert.AreEqual(BackupService.SettingsTabCount, count, $"{name} must have one entry per settings tab.");
            }
        }
    }
}
