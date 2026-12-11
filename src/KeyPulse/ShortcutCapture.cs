using System;
using System.Collections.Generic;

namespace KeyPulse
{
    internal enum ShortcutCaptureKind
    {
        /// <summary>Nothing to show: a repeated or leftover modifier key.</summary>
        Ignore,
        /// <summary>Only modifiers are held so far; <see cref="ShortcutCaptureResult.Text"/> is e.g. "Ctrl+Alt+".</summary>
        Partial,
        /// <summary>A whole shortcut, e.g. "Ctrl+Alt+MediaPlayPause".</summary>
        Complete,
        /// <summary>The modifiers were let go before a key was pressed: show the saved shortcut again.</summary>
        Revert
    }

    internal readonly record struct ShortcutCaptureResult(ShortcutCaptureKind Kind, string Text);

    /// <summary>
    /// Turns the key events of one shortcut box into a shortcut. Shared by the main editor and the Brightness
    /// shortcuts so both record the same way. No UI and no Win32 calls, so it is unit tested directly.
    ///
    /// Media keys (Play/Pause, volume, mute) on many keyboards, Razer included, are sent by a second, separate
    /// keyboard device. Pressing one therefore does NOT stop the key repeat of a held Ctrl or Alt, as a normal
    /// key would: Windows keeps sending "Alt down" right after it. Treating that repeat as a new press replaced
    /// "Ctrl+Alt+MediaPlayPause" with "Ctrl+Alt+" within milliseconds. Once a shortcut is complete, modifier
    /// presses that add nothing new are ignored until every modifier has been released.
    /// </summary>
    internal sealed class ShortcutCaptureSession
    {
        private uint _completedModifiers;
        private bool _completed;
        private bool _partialShown;

        /// <summary>Call when the box gains or loses focus; key-ups that happen elsewhere are never seen.</summary>
        public void Reset()
        {
            _completed = false;
            _completedModifiers = 0;
            _partialShown = false;
        }

        public ShortcutCaptureResult KeyDown(uint vk, uint modifiers)
        {
            uint own = ModifierOf(vk);
            if (own == 0)
            {
                _completed = true;
                _completedModifiers = modifiers;
                _partialShown = false;
                return new ShortcutCaptureResult(ShortcutCaptureKind.Complete, HotkeyManager.DescribeCombo(modifiers, vk));
            }

            modifiers |= own;
            if (_completed && (modifiers & ~_completedModifiers) == 0)
                return new ShortcutCaptureResult(ShortcutCaptureKind.Ignore, string.Empty);

            _completed = false;
            _partialShown = true;
            return new ShortcutCaptureResult(ShortcutCaptureKind.Partial, DescribeModifiers(modifiers));
        }

        /// <param name="modifiersStillDown">Modifiers physically held after this key-up.</param>
        public ShortcutCaptureResult KeyUp(uint vk, uint modifiersStillDown)
        {
            uint own = ModifierOf(vk);
            if (own == 0 || (modifiersStillDown & ~own) != 0)
                return new ShortcutCaptureResult(ShortcutCaptureKind.Ignore, string.Empty);

            bool revert = _partialShown;
            Reset();
            return new ShortcutCaptureResult(revert ? ShortcutCaptureKind.Revert : ShortcutCaptureKind.Ignore, string.Empty);
        }

        internal static uint ModifierOf(uint vk) => vk switch
        {
            0x11 or 0xA2 or 0xA3 => HotkeyManager.ModCtrl,
            0x12 or 0xA4 or 0xA5 => HotkeyManager.ModAlt,
            0x10 or 0xA0 or 0xA1 => HotkeyManager.ModShift,
            0x5B or 0x5C => HotkeyManager.ModWin,
            _ => 0
        };

        private static string DescribeModifiers(uint modifiers)
        {
            var parts = new List<string>(4);
            if ((modifiers & HotkeyManager.ModCtrl) != 0) parts.Add("Ctrl");
            if ((modifiers & HotkeyManager.ModAlt) != 0) parts.Add("Alt");
            if ((modifiers & HotkeyManager.ModShift) != 0) parts.Add("Shift");
            if ((modifiers & HotkeyManager.ModWin) != 0) parts.Add("Win");
            return string.Join("+", parts) + "+";
        }

        /// <summary>The virtual key of an Avalonia key, modifier keys included (0 = KeyPulse cannot use it).</summary>
        public static uint VirtualKeyOf(Avalonia.Input.Key key) => key switch
        {
            Avalonia.Input.Key.LeftCtrl => 0xA2,
            Avalonia.Input.Key.RightCtrl => 0xA3,
            Avalonia.Input.Key.LeftAlt => 0xA4,
            Avalonia.Input.Key.RightAlt => 0xA5,
            Avalonia.Input.Key.LeftShift => 0xA0,
            Avalonia.Input.Key.RightShift => 0xA1,
            Avalonia.Input.Key.LWin => 0x5B,
            Avalonia.Input.Key.RWin => 0x5C,
            _ => MainWindow.MapAvaloniaKeyToVirtualKey(key)
        };

        /// <summary>Modifiers held right now: what the event says plus what Windows reports.</summary>
        public static uint ReadModifiers(Avalonia.Input.KeyModifiers eventModifiers)
        {
            HotkeyManager.GetModifierSnapshot(0, out var ctrl, out var alt, out var shift, out var win);
            uint mods = 0;
            if (ctrl || eventModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control)) mods |= HotkeyManager.ModCtrl;
            if (alt || eventModifiers.HasFlag(Avalonia.Input.KeyModifiers.Alt)) mods |= HotkeyManager.ModAlt;
            if (shift || eventModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift)) mods |= HotkeyManager.ModShift;
            if (win || eventModifiers.HasFlag(Avalonia.Input.KeyModifiers.Meta)) mods |= HotkeyManager.ModWin;
            return mods;
        }
    }

    /// <summary>Which shortcuts KeyPulse accepts. Shared by the main editor and the Brightness shortcuts.</summary>
    internal static class ShortcutRules
    {
        public static bool Validate(string? combo, bool checkAvailability, out string error, bool allowRiskyShortcut = false)
        {
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(combo))
            {
                error = "Shortcut required";
                return false;
            }

            if (combo.EndsWith("+", StringComparison.Ordinal))
            {
                error = "Press a non-modifier key";
                return false;
            }

            if (!HotkeyManager.TryParseCombo(combo, out var modifiers, out var vk))
            {
                error = "Invalid shortcut";
                return false;
            }

            if (HotkeyManager.IsTypingKeyWithoutModifier(combo))
            {
                error = "Use Ctrl, Alt, Shift, or Win with normal typing keys";
                return false;
            }

            if (!allowRiskyShortcut && IsRiskyTyping(modifiers, vk, out var riskyError))
            {
                error = riskyError;
                return false;
            }

            if (checkAvailability && !HotkeyManager.Probe(combo))
            {
                error = "Shortcut already taken by Windows or another app";
                return false;
            }

            return true;
        }

        public static bool IsRiskyTyping(uint modifiers, uint vk, out string error)
        {
            error = string.Empty;
            if (!HotkeyManager.IsTypingVirtualKey(vk)) return false;
            if ((modifiers & HotkeyManager.ModWin) != 0) return false;

            error = modifiers switch
            {
                HotkeyManager.ModShift => "Shift plus a typing key conflicts with normal typing",
                HotkeyManager.ModCtrl => "Ctrl plus a typing key conflicts with common app shortcuts",
                HotkeyManager.ModAlt => "Alt plus a typing key conflicts with app menus",
                _ => string.Empty
            };
            return error.Length > 0;
        }

        /// <summary>
        /// Brightness shortcuts have no "use it anyway" step, so besides the shared rules they also refuse keys
        /// that every app needs on their own (Enter, Tab, arrows, Backspace...). Function and media keys are fine.
        /// </summary>
        public static bool ValidateBrightness(string? combo, out string error)
        {
            if (!Validate(combo, false, out error))
            {
                if (!string.IsNullOrWhiteSpace(combo)) error += ". Try Ctrl + Alt + a key.";
                return false;
            }
            if (HotkeyManager.TryParseCombo(combo!, out var mods, out var vk)
                && (mods == 0 || mods == HotkeyManager.ModShift)
                && IsEditingKey(vk))
            {
                error = "Every app needs that key. Add Ctrl or Alt.";
                return false;
            }
            return true;
        }

        private static bool IsEditingKey(uint vk) =>
            vk is 0x08 or 0x09 or 0x0D or 0x1B or 0x2D or 0x2E || (vk >= 0x21 && vk <= 0x28) || (vk >= 0x60 && vk <= 0x6F);

        /// <summary>True when both name the same physical shortcut, however they are spelled ("Ctrl+Alt+=" / "Ctrl+Alt+OemPlus").</summary>
        public static bool SameCombo(string a, string b) =>
            HotkeyManager.TryParseCombo(a, out var ma, out var va)
            && HotkeyManager.TryParseCombo(b, out var mb, out var vb)
                ? ma == mb && va == vb
                : string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>The comma-separated list <paramref name="keys"/> without <paramref name="combo"/>.</summary>
        public static string RemoveCombo(string? keys, string combo)
        {
            if (string.IsNullOrWhiteSpace(keys)) return string.Empty;
            var kept = new List<string>();
            foreach (var part in keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!SameCombo(part, combo)) kept.Add(part);
            return string.Join(", ", kept);
        }

        public static bool ContainsCombo(string? keys, string combo)
        {
            if (string.IsNullOrWhiteSpace(keys)) return false;
            foreach (var part in keys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (SameCombo(part, combo)) return true;
            return false;
        }
    }
}
