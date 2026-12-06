using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using KeyPulse;

namespace KeyPulse.Tests
{
    /// <summary>
    /// QA #3: when a restore fails half-way, MainWindow rolls back with
    /// RestoreConfigSnapshot(CloneConfig(previous)) and saves the result. Every persisted AppConfig
    /// setting must survive that round trip, or the "rollback" silently changes the user's
    /// preferences (browser, update channel, auto-update, skipped version, data from newer versions).
    /// CloneConfig is private to the window; it is reached by reflection (tests are JIT, the
    /// no-reflection rule applies to the NativeAOT app only).
    /// </summary>
    [TestClass]
    public class RestoreRollbackTests
    {
        private static AppConfig InvokeCloneConfig(AppConfig source)
        {
            var method = typeof(MainWindow).GetMethod("CloneConfig", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "MainWindow.CloneConfig not found; update this test if the rollback snapshot moved.");
            return (AppConfig)method!.Invoke(null, new object[] { source })!;
        }

        /// <summary>Every public settable AppConfig property, set to a value different from its default.</summary>
        private static AppConfig FullyCustomisedConfig(out List<PropertyInfo> persisted)
        {
            var cfg = new AppConfig();
            var defaults = new AppConfig();
            persisted = typeof(AppConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite && p.Name != nameof(AppConfig.Hotkeys))
                .ToList();

            foreach (var p in persisted)
            {
                object? value = p.PropertyType switch
                {
                    Type t when t == typeof(bool) => !(bool)p.GetValue(defaults)!,
                    Type t when t == typeof(int) => (int)p.GetValue(defaults)! + 3,
                    Type t when t == typeof(double) => 1234.5,
                    Type t when t == typeof(string) => "qa-" + p.Name,
                    Type t when t == typeof(Dictionary<string, JsonElement>) => new Dictionary<string, JsonElement>
                    {
                        ["SettingFromANewerKeyPulse"] = JsonDocument.Parse("{\"x\":1}").RootElement.Clone()
                    },
                    _ => throw new AssertInconclusiveException($"Add a sample value for AppConfig.{p.Name} ({p.PropertyType.Name}).")
                };
                p.SetValue(cfg, value);
            }

            cfg.Hotkeys.Add(new HotkeyEntry { Id = "row1", KeyCombination = "Ctrl+Alt+R", Action = ActionType.OpenFolder, Target = @"C:\Row1" });
            return cfg;
        }

        private static bool SameValue(object? a, object? b)
        {
            if (a is Dictionary<string, JsonElement> da && b is Dictionary<string, JsonElement> db)
            {
                return da.Count == db.Count && da.All(kv => db.TryGetValue(kv.Key, out var v) && v.GetRawText() == kv.Value.GetRawText());
            }
            return Equals(a, b);
        }

        /// <summary>Coverage: shortcuts survive the rollback snapshot as independent copies.</summary>
        [TestMethod]
        public void RollbackSnapshot_CopiesShortcutsDeeply()
        {
            var source = FullyCustomisedConfig(out _);
            var clone = InvokeCloneConfig(source);

            Assert.AreEqual(1, clone.Hotkeys.Count);
            Assert.AreNotSame(source.Hotkeys[0], clone.Hotkeys[0]);
            Assert.AreEqual(@"C:\Row1", clone.Hotkeys[0].Target);
            Assert.AreEqual("Ctrl+Alt+R", clone.Hotkeys[0].KeyCombination);
        }

        /// <summary>QA #3 regression: the rollback snapshot must carry every persisted preference.</summary>
        [TestMethod]
        public void RollbackSnapshot_KeepsEveryPersistedPreference()
        {
            var source = FullyCustomisedConfig(out var persisted);
            var clone = InvokeCloneConfig(source);

            var lost = persisted
                .Where(p => !SameValue(p.GetValue(source), p.GetValue(clone)))
                .Select(p => $"{p.Name} (was {Describe(p.GetValue(source))}, rolled back to {Describe(p.GetValue(clone))})")
                .ToList();

            Assert.AreEqual(0, lost.Count, "Rollback after a failed restore changes these settings: " + string.Join("; ", lost));
        }

        private static string Describe(object? v) => v switch
        {
            null => "null",
            Dictionary<string, JsonElement> d => $"{d.Count} extra field(s)",
            _ => v.ToString() ?? "null"
        };
    }
}
