using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KeyPulse
{
    /// <summary>
    /// Gaming Mode settings (tray > Gaming Mode). They are stored in the brightness settings file, but the crosshair
    /// works on its own: it never talks to a monitor, so it needs neither brightness control nor its safety
    /// question. Every change goes through the
    /// live config under <c>ConfigLock</c> and raises <see cref="StateChanged"/>, which rebuilds the tray
    /// menu and refreshes <see cref="GamingCrosshairOverlay"/>.
    /// </summary>
    public static partial class ScreenBrightnessService
    {
        public readonly record struct CrosshairSettings(
            bool Enabled,
            CrosshairStyle Style,
            int Size,
            CrosshairColors Colors,
            int DotSize,
            bool AutoContrast,
            bool OnlyInGames,
            IReadOnlyList<string> Games,
            int Thickness = GamingCrosshair.DefaultThickness,
            int Gap = GamingCrosshair.DefaultGap,
            bool Outline = true,
            int Opacity = GamingCrosshair.MaxOpacity,
            string Position = GamingCrosshair.PositionScreen);

        /// <summary>A cheap snapshot for the overlay's timer (no deep clone of the whole config).</summary>
        public static CrosshairSettings GetCrosshairSettings()
        {
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                return new CrosshairSettings(
                    c.CrosshairEnabled,
                    GamingCrosshair.ParseStyle(c.CrosshairStyle),
                    GamingCrosshair.ClampPercent(c.CrosshairSizePercent, GamingCrosshair.SizePercentFromName(c.CrosshairSize)),
                    GamingCrosshair.ParseColors(c.CrosshairColor, c.CrosshairEdgeColor),
                    GamingCrosshair.ClampPercent(c.CrosshairDotPercent, GamingCrosshair.DotPercentFromStep(c.CrosshairDotSize)),
                    c.CrosshairAutoContrast,
                    c.CrosshairOnlyInGames,
                    (c.CrosshairGames ?? new List<string>()).ToArray(),
                    GamingCrosshair.ClampPercent(c.CrosshairThicknessPercent, GamingCrosshair.ThicknessPercentFromStep(c.CrosshairThickness)),
                    GamingCrosshair.ClampPercent(c.CrosshairGapPercent, GamingCrosshair.GapPercentFromStep(c.CrosshairGap)),
                    c.CrosshairOutline,
                    GamingCrosshair.ClampOpacity(c.CrosshairOpacity),
                    GamingCrosshair.ParsePosition(c.CrosshairPosition));
            }
        }

        /// <summary>Line thickness 1-100 %; also turns the crosshair on.</summary>
        public static void SetCrosshairThickness(int percent) => UpdateCrosshair(c =>
        {
            c.CrosshairThicknessPercent = Math.Clamp(percent, 1, 100);
            c.CrosshairEnabled = true;
        });

        /// <summary>Gap 1-100 %; also turns the crosshair on.</summary>
        public static void SetCrosshairGap(int percent) => UpdateCrosshair(c =>
        {
            c.CrosshairGapPercent = Math.Clamp(percent, 1, 100);
            c.CrosshairEnabled = true;
        });

        public static void SetCrosshairOutline(bool on) => UpdateCrosshair(c =>
        {
            c.CrosshairOutline = on;
            c.CrosshairEnabled = true;
        });

        /// <summary>Opacity in percent (10-100); also turns the crosshair on.</summary>
        public static void SetCrosshairOpacity(int percent) => UpdateCrosshair(c =>
        {
            c.CrosshairOpacity = GamingCrosshair.ClampOpacity(percent);
            c.CrosshairEnabled = true;
        });

        /// <summary><see cref="GamingCrosshair.PositionScreen"/> or <see cref="GamingCrosshair.PositionGame"/>.</summary>
        public static void SetCrosshairPosition(string position) =>
            UpdateCrosshair(c => c.CrosshairPosition = GamingCrosshair.ParsePosition(position));

        /// <summary>
        /// Edge colour (two-tone) with the current core colour kept; empty = plain black frame. Automatic colour
        /// works together with an edge colour, so it stays as it is.
        /// </summary>
        public static void SetCrosshairEdgeColor(string? edgeHex) => UpdateCrosshair(c =>
        {
            c.CrosshairEdgeColor = GamingCrosshair.IsValidHex(edgeHex) ? GamingCrosshair.ToHex(GamingCrosshair.ParseColor(edgeHex)) : string.Empty;
            c.CrosshairEnabled = true;
        });

        /// <summary>Core colour with the current edge colour kept (custom colours from Crosshair settings).</summary>
        public static void SetCrosshairCoreColor(string hex) => UpdateCrosshair(c =>
        {
            c.CrosshairColor = GamingCrosshair.ToHex(GamingCrosshair.ParseColor(hex));
            c.CrosshairAutoContrast = false;
            c.CrosshairEnabled = true;
        });

        /// <summary>What Reset changes and keeps, shown before resetting.</summary>
        internal const string CrosshairResetSummary =
            "Shape, size, thickness, gap, dot, outline, opacity, colours and position go back to their defaults. Automatic colour and \"Only while one of my games is in front\" are turned off. Your games list and the On/Off switch are kept.";

        /// <summary>
        /// Crosshair settings > Reset: look, colours and behaviour go back to their defaults. The games list,
        /// the window position and whether the crosshair is on are kept.
        /// </summary>
        public static void ResetCrosshairToDefaults() => UpdateCrosshair(c =>
        {
            var d = new ScreenBrightnessConfig();
            c.CrosshairStyle = d.CrosshairStyle;
            c.CrosshairSize = d.CrosshairSize;
            c.CrosshairColor = d.CrosshairColor;
            c.CrosshairEdgeColor = d.CrosshairEdgeColor;
            c.CrosshairDotSize = d.CrosshairDotSize;
            c.CrosshairAutoContrast = d.CrosshairAutoContrast;
            c.CrosshairOnlyInGames = d.CrosshairOnlyInGames;
            c.CrosshairThickness = d.CrosshairThickness;
            c.CrosshairGap = d.CrosshairGap;
            c.CrosshairSizePercent = d.CrosshairSizePercent;
            c.CrosshairDotPercent = d.CrosshairDotPercent;
            c.CrosshairThicknessPercent = d.CrosshairThicknessPercent;
            c.CrosshairGapPercent = d.CrosshairGapPercent;
            c.CrosshairOutline = d.CrosshairOutline;
            c.CrosshairOpacity = d.CrosshairOpacity;
            c.CrosshairPosition = d.CrosshairPosition;
        });

        public readonly record struct CrosshairWindowPlace(double X, double Y, double Width, double Height, bool Maximized, int Tab);

        /// <summary>
        /// Remembers the Crosshair settings window (no StateChanged: nothing visible changes). A maximized window
        /// keeps the size and position it had before, so restoring it later works.
        /// </summary>
        public static void SaveCrosshairWindowPlace(CrosshairWindowPlace place)
        {
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                if (!place.Maximized)
                {
                    c.CrosshairWindowX = place.X;
                    c.CrosshairWindowY = place.Y;
                    c.CrosshairWindowWidth = place.Width;
                    c.CrosshairWindowHeight = place.Height;
                }
                c.CrosshairWindowState = place.Maximized ? "Maximized" : "Normal";
                c.CrosshairWindowTab = Math.Max(0, place.Tab);
                SaveConfigInternal(c);
            }
        }

        public static CrosshairWindowPlace GetCrosshairWindowPlace()
        {
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                return new CrosshairWindowPlace(c.CrosshairWindowX, c.CrosshairWindowY, c.CrosshairWindowWidth, c.CrosshairWindowHeight,
                    c.CrosshairWindowState == "Maximized", c.CrosshairWindowTab);
            }
        }

        /// <summary>
        /// Raised after a crosshair setting was saved: true = show the result on the gaming screen for a few
        /// seconds (<see cref="GamingCrosshairOverlay.Preview"/>), false = the crosshair was switched off, stop showing it.
        /// </summary>
        public static event Action<bool>? CrosshairPreviewRequested;

        /// <param name="preview">null for changes that do not affect what the crosshair looks like (the games list).</param>
        private static void UpdateCrosshair(Action<ScreenBrightnessConfig> change, bool? preview = true)
        {
            lock (ConfigLock)
            {
                var c = GetLiveConfigLocked();
                c.CrosshairGames ??= new List<string>();
                change(c);
                SaveConfigInternal(c);
            }
            NotifyStateChanged();
            if (preview is bool show) CrosshairPreviewRequested?.Invoke(show);
        }

        public static void SetCrosshairEnabled(bool enabled) => UpdateCrosshair(c => c.CrosshairEnabled = enabled, preview: enabled);

        /// <summary>Picking a style also turns the crosshair on: choosing one means the user wants to see it.</summary>
        public static void SetCrosshairStyle(CrosshairStyle style) => UpdateCrosshair(c =>
        {
            c.CrosshairStyle = style.ToString();
            c.CrosshairEnabled = true;
        });

        /// <summary>Overall size 1-100 %; also turns the crosshair on.</summary>
        public static void SetCrosshairSize(int percent) => UpdateCrosshair(c =>
        {
            c.CrosshairSizePercent = Math.Clamp(percent, 1, 100);
            c.CrosshairEnabled = true;
        });

        /// <summary>Dot size 1-100 % inside the chosen size; also turns the crosshair on.</summary>
        public static void SetCrosshairDotSize(int percent) => UpdateCrosshair(c =>
        {
            c.CrosshairDotPercent = Math.Clamp(percent, 1, 100);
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
            }, preview: null);
        }

        public static void RemoveCrosshairGame(string name) =>
            UpdateCrosshair(c => c.CrosshairGames.RemoveAll(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)), preview: null);
    }
}
