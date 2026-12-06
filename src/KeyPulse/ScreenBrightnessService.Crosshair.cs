using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KeyPulse
{
    /// <summary>
    /// Gaming Mode settings (tray > Gaming Mode). They live in the brightness config because Gaming Mode is
    /// only offered while brightness control is on (disclaimer accepted). Every change goes through the
    /// live config under <c>ConfigLock</c> and raises <see cref="StateChanged"/>, which rebuilds the tray
    /// menu and refreshes <see cref="GamingCrosshairOverlay"/>.
    /// </summary>
    public static partial class ScreenBrightnessService
    {
        public readonly record struct CrosshairSettings(
            bool FeatureActive,
            bool Enabled,
            CrosshairStyle Style,
            uint Color,
            bool AutoContrast,
            bool OnlyInGames,
            IReadOnlyList<string> Games);

        /// <summary>A cheap snapshot for the overlay's timer (no deep clone of the whole config).</summary>
        public static CrosshairSettings GetCrosshairSettings()
        {
            bool active = IsFeatureActive;
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                return new CrosshairSettings(
                    active,
                    c.CrosshairEnabled,
                    GamingCrosshair.ParseStyle(c.CrosshairStyle),
                    GamingCrosshair.ParseColor(c.CrosshairColor),
                    c.CrosshairAutoContrast,
                    c.CrosshairOnlyInGames,
                    (c.CrosshairGames ?? new List<string>()).ToArray());
            }
        }

        private static void UpdateCrosshair(Action<ScreenBrightnessConfig> change)
        {
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                c.CrosshairGames ??= new List<string>();
                change(c);
                SaveConfigInternal(c);
            }
            NotifyStateChanged();
        }

        public static void SetCrosshairEnabled(bool enabled) => UpdateCrosshair(c => c.CrosshairEnabled = enabled);

        /// <summary>Picking a style also turns the crosshair on: choosing one means the user wants to see it.</summary>
        public static void SetCrosshairStyle(CrosshairStyle style) => UpdateCrosshair(c =>
        {
            c.CrosshairStyle = style.ToString();
            c.CrosshairEnabled = true;
        });

        /// <summary>Picking a colour also turns the crosshair on (and turns automatic contrast off, since a fixed colour was chosen).</summary>
        public static void SetCrosshairColor(string hex) => UpdateCrosshair(c =>
        {
            c.CrosshairColor = GamingCrosshair.ToHex(GamingCrosshair.ParseColor(hex));
            c.CrosshairAutoContrast = false;
            c.CrosshairEnabled = true;
        });

        public static void SetCrosshairAutoContrast(bool on) => UpdateCrosshair(c => c.CrosshairAutoContrast = on);

        public static void SetCrosshairOnlyInGames(bool on) => UpdateCrosshair(c => c.CrosshairOnlyInGames = on);

        /// <summary>Adds a game by program file name; duplicates (any case) are ignored.</summary>
        public static void AddCrosshairGame(string exePathOrName)
        {
            var name = Path.GetFileName(exePathOrName?.Trim() ?? string.Empty);
            if (string.IsNullOrEmpty(name)) return;
            UpdateCrosshair(c =>
            {
                if (!c.CrosshairGames.Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)))
                {
                    c.CrosshairGames.Add(name);
                }
            });
        }

        public static void RemoveCrosshairGame(string name) =>
            UpdateCrosshair(c => c.CrosshairGames.RemoveAll(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)));
    }
}
