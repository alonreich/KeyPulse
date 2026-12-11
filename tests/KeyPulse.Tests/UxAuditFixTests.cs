using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyPulse.Tests
{
    /// <summary>
    /// Guards for the UX audit fixes (#1-#19) that live in UI code the test host cannot run:
    /// they check the source so a later edit cannot quietly bring a defect back.
    /// </summary>
    [TestClass]
    public class UxAuditFixTests
    {
        private static string Source(string file)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "KeyPulse", file))) dir = dir.Parent;
            Assert.IsNotNull(dir, "Repository root not found from " + AppContext.BaseDirectory);
            return File.ReadAllText(Path.Combine(dir!.FullName, "src", "KeyPulse", file));
        }

        [TestMethod]
        public void Audit1_AddAndSaveValidateACopyOfTheKeys()
        {
            var mw = Source("MainWindow.axaml.cs");
            StringAssert.Contains(mw, "var newCombos = BuildEditorCombos(combo, null);");
            StringAssert.Contains(mw, "var combos = BuildEditorCombos(keyText, entry);");
            // "+ Add key" adds its key only after every check passed; Add and Save never add it directly.
            Assert.AreEqual(1, Regex.Matches(mw, @"_editorCombos\.Add\(combo\);").Count,
                "Add must not put the typed key into _editorCombos before it is validated.");
            Assert.IsFalse(mw.Contains("_editorCombos.Add(keyText);"), "Save must not put the typed key into _editorCombos before it is validated.");
        }

        [TestMethod]
        public void Audit6_OnlyBareEscDeleteBackspaceClearTheShortcutBox()
        {
            var mw = Source("MainWindow.axaml.cs");
            Assert.IsTrue(Regex.IsMatch(mw, @"e\.KeyModifiers == Avalonia\.Input\.KeyModifiers\.None\s*&& \(e\.Key == Avalonia\.Input\.Key\.Escape"),
                "Ctrl/Alt/Shift + Delete or Backspace must be recordable; only the bare keys clear the box.");
        }

        [TestMethod]
        public void Audit8_NonResizableDialogsSizeToTheirContent()
        {
            StringAssert.Contains(Source("MainWindow.axaml.cs"), "if (!canResize) win.SizeToContent = SizeToContent.Height;");
        }

        [TestMethod]
        public void Audit9_BackupErrorsNeverShowRawExceptionText()
        {
            var backup = Source("BackupService.cs");
            Assert.IsFalse(Regex.IsMatch(backup, @"(Failure\(|Error = )[^;]*ex\.Message"), "Backup errors shown to the user must not contain ex.Message.");
            Assert.IsFalse(Regex.IsMatch(Source("MainWindow.Settings.cs"), @"\.Text = [^;]*ex\.Message"), "Settings status text must not contain ex.Message.");
        }

        [TestMethod]
        public void Audit4_FocusableBordersHaveAVisibleFocusRing()
        {
            StringAssert.Contains(Source("App.axaml"), "Border.FocusRing:focus-visible");
            var headers = Regex.Matches(Source("MainWindow.axaml"), "Classes=\"ShortcutGridHeaderCell FocusRing\"").Count;
            Assert.AreEqual(4, headers, "Every sortable header needs the FocusRing class.");
        }

        [TestMethod]
        public void Audit19_MainWindowTabIndexesAreUnique()
        {
            var xaml = Source("MainWindow.axaml");
            var template = xaml.IndexOf("<ListBox.ItemTemplate>", StringComparison.Ordinal);
            var templateEnd = xaml.IndexOf("</ListBox.ItemTemplate>", StringComparison.Ordinal);
            var outside = xaml.Substring(0, template) + xaml.Substring(templateEnd);
            var indexes = Regex.Matches(outside, "TabIndex=\"(\\d+)\"").Select(m => m.Groups[1].Value).ToList();
            var duplicates = indexes.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.AreEqual(0, duplicates.Count, "Duplicate TabIndex values: " + string.Join(", ", duplicates));
        }

        [TestMethod]
        public void Audit2_CodeBuiltBrushesFollowTheTheme()
        {
            foreach (var file in new[] { "MainWindow.axaml.cs", "Models.cs", "DesktopOrganizerWindow.axaml.cs", "ScreenBrightnessOverlayWindow.cs", "SetupWindow.cs" })
            {
                StringAssert.Contains(Source(file), "ThemeBrushes.Get(", file + " must resolve theme brushes through ThemeBrushes.");
            }
            StringAssert.Contains(Source("ThemeBrushes.cs"), "ActualThemeVariantChanged");
        }
    }
}
