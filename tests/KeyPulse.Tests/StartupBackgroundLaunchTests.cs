using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// User-reported: at Windows sign-in the KeyPulse window sometimes pops up although KeyPulse starts
    /// in the background (--hidden). Two causes:
    /// (1) a second startup launch (two startup entries, or a startup entry plus another start) found the
    ///     first copy running and always asked it to show its window;
    /// (2) the desktop lifetime shows the main window once at start before it is hidden again.
    /// </summary>
    [TestClass]
    public class StartupBackgroundLaunchTests
    {
        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file));
        }

        [TestMethod]
        public void SecondBackgroundLaunch_DoesNotAskTheRunningCopyToShowItsWindow()
        {
            Assert.IsFalse(Program.ShouldSignalExistingInstance(new[] { "--hidden" }, null),
                "A startup (--hidden) launch that finds KeyPulse running must exit quietly.");
        }

        [TestMethod]
        public void SecondUserLaunch_StillBringsTheWindowForward()
        {
            Assert.IsTrue(Program.ShouldSignalExistingInstance(Array.Empty<string>(), null));
        }

        [TestMethod]
        public void AddToKeyPulseFromExplorer_StillOpensTheWindow_EvenIfHidden()
        {
            Assert.IsTrue(Program.ShouldSignalExistingInstance(new[] { "--hidden" }, @"C:\Some\File.txt"));
        }

        [TestMethod]
        public void MainEntry_UsesTheBackgroundLaunchRule()
        {
            var program = Source("Program.cs");
            StringAssert.Contains(program, "if (!ShouldSignalExistingInstance(args, addTarget))",
                "Program.Main must consult ShouldSignalExistingInstance before signalling the running copy.");
        }

        [TestMethod]
        public void HiddenStart_FirstShowIsInvisibleAndUnfocused_AndBringToFrontRestoresIt()
        {
            var mw = Source("MainWindow.axaml.cs");
            var ctor = Regex.Match(mw, @"public MainWindow\(bool startHidden\)\s*\{(?<body>[\s\S]*?)InitializeComponent\(\);");
            Assert.IsTrue(ctor.Success, "MainWindow(bool startHidden) constructor not found.");
            StringAssert.Contains(ctor.Groups["body"].Value, "Opacity = 0;", "A hidden start must keep the lifetime's first Show() invisible.");
            StringAssert.Contains(ctor.Groups["body"].Value, "ShowActivated = false;", "A hidden start must not take focus.");

            var bring = Regex.Match(mw, @"public void BringToFront\(\)\s*\{(?<body>[\s\S]*?)Show\(\);");
            Assert.IsTrue(bring.Success, "BringToFront() not found.");
            StringAssert.Contains(bring.Groups["body"].Value, "Opacity = 1;", "BringToFront must make the window visible again before Show().");
            StringAssert.Contains(bring.Groups["body"].Value, "ShowActivated = true;");
        }
    }
}
