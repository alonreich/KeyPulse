using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KeyPulse
{
    /// <summary>Crosshair styles offered in tray > Gaming Mode (names are persisted).</summary>
    public enum CrosshairStyle
    {
        ClassicCross,
        Dot,
        CrossDot,
        CircleDot,
        DiagonalXDot,
        BracketsDot
    }

    /// <summary>A rendered crosshair: <see cref="Size"/> x <see cref="Size"/> premultiplied BGRA pixels, centre at Size / 2.</summary>
    public sealed class CrosshairBitmap
    {
        public CrosshairBitmap(int size, uint[] pixels)
        {
            Size = size;
            Pixels = pixels;
        }

        public int Size { get; }
        public uint[] Pixels { get; }
        public uint this[int x, int y] => Pixels[y * Size + x];
    }

    /// <summary>
    /// Pure, hardware-free parts of the Gaming Mode crosshair: pixel-exact rendering, the
    /// automatic-contrast colour choice and the "is a listed game in front" rules. The window that shows
    /// the bitmap lives in <see cref="GamingCrosshairOverlay"/>.
    /// </summary>
    public static class GamingCrosshair
    {
        public const CrosshairStyle DefaultStyle = CrosshairStyle.DiagonalXDot;
        public const string DefaultColor = "#39FF14";

        /// <summary>Preset core colours (also the candidates for automatic contrast).</summary>
        public static readonly (string Name, string Hex)[] Palette =
        {
            ("Green", "#39FF14"),
            ("Magenta", "#FF2BD6"),
            ("Cyan", "#00E5FF"),
            ("Yellow", "#FFE600"),
            ("Red", "#FF3030"),
            ("White", "#FFFFFF")
        };

        public static readonly (CrosshairStyle Style, string Name)[] Styles =
        {
            (CrosshairStyle.ClassicCross, "Classic cross"),
            (CrosshairStyle.Dot, "Dot"),
            (CrosshairStyle.CrossDot, "Cross and dot"),
            (CrosshairStyle.CircleDot, "Circle and dot"),
            (CrosshairStyle.DiagonalXDot, "Diagonal X and dot"),
            (CrosshairStyle.BracketsDot, "Corner brackets")
        };

        private const uint OutlinePixel = 0xFF000000;

        public static CrosshairStyle ParseStyle(string? value) =>
            Enum.TryParse<CrosshairStyle>(value, ignoreCase: true, out var s) && Enum.IsDefined(s) ? s : DefaultStyle;

        /// <summary>#RRGGBB -> opaque 0xFFRRGGBB; anything else -> the default colour.</summary>
        public static uint ParseColor(string? hex)
        {
            if (TryParseHex(hex, out var c)) return c;
            TryParseHex(DefaultColor, out c);
            return c;
        }

        private static bool TryParseHex(string? hex, out uint argb)
        {
            argb = 0;
            if (string.IsNullOrWhiteSpace(hex)) return false;
            var h = hex.Trim().TrimStart('#');
            if (h.Length != 6 || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return false;
            argb = 0xFF000000 | rgb;
            return true;
        }

        public static string ToHex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6");

        /// <summary>Whole-number pixel scale for a monitor DPI: 100-125 % -> 1, 150-225 % -> 2, 250 % -> 3.</summary>
        public static int ScaleForDpi(uint dpi) =>
            Math.Max(1, (int)Math.Round(dpi / 96.0, MidpointRounding.AwayFromZero));

        /// <summary>The core pixels of a style at scale 1, as offsets from the centre pixel.</summary>
        internal static List<(int X, int Y)> CorePixels(CrosshairStyle style)
        {
            var p = new List<(int, int)>();
            void Centre() => p.Add((0, 0));
            void Cross(int from, int to)
            {
                for (int k = from; k <= to; k++)
                {
                    p.Add((0, -k)); p.Add((0, k)); p.Add((-k, 0)); p.Add((k, 0));
                }
            }

            switch (style)
            {
                case CrosshairStyle.ClassicCross:
                    Cross(3, 7);
                    break;
                case CrosshairStyle.Dot:
                    for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++) p.Add((x, y));
                    break;
                case CrosshairStyle.CrossDot:
                    Cross(3, 7);
                    Centre();
                    break;
                case CrosshairStyle.CircleDot:
                {
                    // Midpoint circle, radius 6, one pixel thick.
                    int r = 6, x = r, y = 0, err = 1 - r;
                    while (x >= y)
                    {
                        foreach (var (a, b) in new[] { (x, y), (y, x), (-y, x), (-x, y), (-x, -y), (-y, -x), (y, -x), (x, -y) })
                            p.Add((a, b));
                        y++;
                        if (err < 0) err += 2 * y + 1;
                        else { x--; err += 2 * (y - x) + 1; }
                    }
                    Centre();
                    break;
                }
                case CrosshairStyle.DiagonalXDot:
                    for (int k = 3; k <= 5; k++)
                    {
                        p.Add((k, k)); p.Add((-k, -k)); p.Add((k, -k)); p.Add((-k, k));
                    }
                    Centre();
                    break;
                case CrosshairStyle.BracketsDot:
                {
                    const int h = 5, arm = 2;
                    foreach (var sx in new[] { -1, 1 })
                        foreach (var sy in new[] { -1, 1 })
                            for (int j = 0; j <= arm; j++)
                            {
                                p.Add((sx * h, sy * (h - j)));
                                p.Add((sx * (h - j), sy * h));
                            }
                    Centre();
                    break;
                }
            }
            return p.Distinct().ToList();
        }

        /// <summary>
        /// Renders a style pixel-exact: core pixels in <paramref name="coreArgb"/>, a one-pixel black
        /// outline around them (8-neighbour), everything else fully transparent. Drawn at scale 1 and
        /// enlarged by whole pixels, so lines stay one crisp screen pixel per scale step at any DPI.
        /// </summary>
        public static CrosshairBitmap Render(CrosshairStyle style, uint coreArgb, int scale = 1)
        {
            scale = Math.Clamp(scale, 1, 8);
            var core = CorePixels(style);
            int extent = core.Max(c => Math.Max(Math.Abs(c.X), Math.Abs(c.Y))) + 1; // +1 for the outline
            int n = 2 * extent + 1;
            var mask = new byte[n * n]; // 0 = clear, 1 = outline, 2 = core
            foreach (var (x, y) in core) mask[(y + extent) * n + (x + extent)] = 2;
            foreach (var (x, y) in core)
            {
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int i = (y + dy + extent) * n + (x + dx + extent);
                        if (mask[i] == 0) mask[i] = 1;
                    }
            }

            uint coreColor = 0xFF000000 | (coreArgb & 0xFFFFFF);
            int size = n * scale;
            var pixels = new uint[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    byte m = mask[(y / scale) * n + (x / scale)];
                    pixels[y * size + x] = m == 2 ? coreColor : m == 1 ? OutlinePixel : 0u;
                }
            }
            return new CrosshairBitmap(size, pixels);
        }

        // ---- Automatic contrast ------------------------------------------------------------------------

        /// <summary>Hysteresis state for <see cref="PickContrastColor"/>: a new colour must win twice in a row.</summary>
        public sealed class ContrastState
        {
            public uint Current;
            public uint Pending;
            public int PendingCount;
            public ContrastState(uint initial) { Current = initial; }
        }

        internal const int ContrastConfirmations = 2;
        internal const double ContrastSwitchMargin = 1.15;

        /// <summary>
        /// The colour that covers most of the sampled area (pixels within <paramref name="excludeRadius"/> of the
        /// centre, where the crosshair itself sits, are ignored). Pixels are 32-bit BGRA as GDI returns them.
        /// </summary>
        public static uint DominantColor(ReadOnlySpan<uint> bgra, int width, int height, int excludeRadius)
        {
            var count = new int[64];
            var sumR = new long[64];
            var sumG = new long[64];
            var sumB = new long[64];
            int cx = width / 2, cy = height / 2;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (Math.Abs(x - cx) <= excludeRadius && Math.Abs(y - cy) <= excludeRadius) continue;
                    uint px = bgra[y * width + x];
                    int r = (int)((px >> 16) & 0xFF), g = (int)((px >> 8) & 0xFF), b = (int)(px & 0xFF);
                    int bucket = (r >> 6) << 4 | (g >> 6) << 2 | (b >> 6);
                    count[bucket]++; sumR[bucket] += r; sumG[bucket] += g; sumB[bucket] += b;
                }
            }
            int best = 0;
            for (int i = 1; i < 64; i++) if (count[i] > count[best]) best = i;
            if (count[best] == 0) return 0xFF000000;
            return 0xFF000000 | (uint)(sumR[best] / count[best]) << 16 | (uint)(sumG[best] / count[best]) << 8 | (uint)(sumB[best] / count[best]);
        }

        private static double Luma(uint c) =>
            (0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF)) / 255.0;

        /// <summary>How strongly <paramref name="candidate"/> stands out against <paramref name="background"/> (0..1).</summary>
        public static double ContrastScore(uint candidate, uint background)
        {
            double dr = ((candidate >> 16) & 0xFF) - ((background >> 16) & 0xFF);
            double dg = ((candidate >> 8) & 0xFF) - ((background >> 8) & 0xFF);
            double db = (candidate & 0xFF) - (background & 0xFF);
            double distance = Math.Sqrt(dr * dr + dg * dg + db * db) / 441.67;
            return 0.6 * Math.Abs(Luma(candidate) - Luma(background)) + 0.4 * distance;
        }

        /// <summary>
        /// Picks the palette colour that stands out most against the dominant background colour. The shown
        /// colour only changes when another colour wins <see cref="ContrastConfirmations"/> samples in a row
        /// and beats the current one by <see cref="ContrastSwitchMargin"/>, so the crosshair does not flicker
        /// during explosions or fast camera turns.
        /// </summary>
        public static uint PickContrastColor(uint background, ContrastState state)
        {
            uint best = state.Current;
            double bestScore = -1;
            foreach (var (_, hex) in Palette)
            {
                uint c = ParseColor(hex);
                double score = ContrastScore(c, background);
                if (score > bestScore) { bestScore = score; best = c; }
            }

            if (best == state.Current || bestScore < ContrastScore(state.Current, background) * ContrastSwitchMargin)
            {
                state.PendingCount = 0;
                return state.Current;
            }

            if (best == state.Pending) state.PendingCount++;
            else { state.Pending = best; state.PendingCount = 1; }

            if (state.PendingCount >= ContrastConfirmations)
            {
                state.Current = best;
                state.PendingCount = 0;
            }
            return state.Current;
        }

        // ---- Games -------------------------------------------------------------------------------------

        private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
        {
            "KeyPulse.exe", "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe",
            "SearchHost.exe", "SearchApp.exe", "TextInputHost.exe", "LockApp.exe", "ApplicationFrameHost.exe",
            "SystemSettings.exe", "Taskmgr.exe"
        };

        /// <summary>True when the program file name of <paramref name="exePath"/> is in <paramref name="games"/>.</summary>
        public static bool IsListedGame(string? exePath, IEnumerable<string>? games)
        {
            if (string.IsNullOrWhiteSpace(exePath) || games == null) return false;
            var name = Path.GetFileName(exePath);
            return games.Any(g => string.Equals(Path.GetFileName(g?.Trim() ?? string.Empty), name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Programs that may be offered as "Add &lt;program&gt;" (not KeyPulse or the Windows shell).</summary>
        public static bool IsAddCandidate(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return false;
            return !NotGames.Contains(Path.GetFileName(exePath));
        }

        /// <summary>Whether the crosshair is on screen.</summary>
        public static bool ShouldShow(bool featureActive, bool enabled, bool onlyInGames, bool listedGameInFront) =>
            featureActive && enabled && (!onlyInGames || listedGameInFront);
    }
}
