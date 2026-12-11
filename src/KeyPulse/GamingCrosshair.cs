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

    /// <summary>The three sizes before the percent slider; only read from older settings files.</summary>
    public enum CrosshairSize
    {
        Small,
        Standard,
        Large
    }

    /// <summary>
    /// The colours of a crosshair: <see cref="Core"/> for the lines and dot, an optional <see cref="Edge"/>
    /// drawn as the inner part of the frame, and the outer <see cref="Frame"/>. Edge 0 means no edge colour,
    /// Frame 0 means black (only automatic contrast uses another frame: white around a dark core).
    /// </summary>
    public readonly record struct CrosshairColors(uint Core, uint Edge = 0, uint Frame = 0)
    {
        public bool HasEdge => Edge != 0;
    }

    /// <summary>
    /// The shape of a crosshair without its colours: per pixel, how much of it (0-255) is core, edge
    /// and frame. Recolouring (every step of a colour fade) only needs <see cref="Compose"/>, not a new render.
    /// </summary>
    public sealed class CrosshairMask
    {
        private readonly byte[] _core;
        private readonly byte[] _edge;
        private readonly byte[] _any;

        internal CrosshairMask(int size, byte[] core, byte[] edge, byte[] any)
        {
            Size = size;
            _core = core;
            _edge = edge;
            _any = any;
        }

        public int Size { get; }

        /// <summary>True when the crosshair covers (part of) this pixel; false outside the bitmap.</summary>
        public bool IsDrawn(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size && _any[y * Size + x] != 0;

        /// <summary>Writes premultiplied BGRA pixels (Size x Size) in the given colours and opacity (percent).</summary>
        public void Compose(CrosshairColors colors, int opacityPercent, Span<uint> pixels)
        {
            double opacity = GamingCrosshair.ClampOpacity(opacityPercent) / 100.0;
            uint r = (colors.Core >> 16) & 0xFF, g = (colors.Core >> 8) & 0xFF, b = colors.Core & 0xFF;
            uint er = (colors.Edge >> 16) & 0xFF, eg = (colors.Edge >> 8) & 0xFF, eb = colors.Edge & 0xFF;
            uint fr = (colors.Frame >> 16) & 0xFF, fg = (colors.Frame >> 8) & 0xFF, fb = colors.Frame & 0xFF;
            for (int i = 0; i < _any.Length; i++)
            {
                uint any = _any[i];
                if (any == 0) { pixels[i] = 0; continue; }
                uint core = _core[i], edge = _edge[i], frame = any - core - edge;
                uint a = any;
                uint pr = (r * core + er * edge + fr * frame) / 255;
                uint pg = (g * core + eg * edge + fg * frame) / 255;
                uint pb = (b * core + eb * edge + fb * frame) / 255;
                if (opacity < 1.0)
                {
                    // Premultiplied: colour channels and alpha are faded by the same opacity.
                    a = (uint)Math.Round(a * opacity);
                    pr = (uint)Math.Round(pr * opacity);
                    pg = (uint)Math.Round(pg * opacity);
                    pb = (uint)Math.Round(pb * opacity);
                }
                pixels[i] = a == 0 ? 0 : a << 24 | pr << 16 | pg << 8 | pb;
            }
        }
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
    /// Pure, hardware-free parts of the Gaming Mode crosshair: rendering, the size scales and the "is a listed
    /// game in front" rules. Automatic contrast lives in <see cref="CrosshairContrast"/>. The window that shows
    /// the bitmap lives in <see cref="GamingCrosshairOverlay"/>.
    /// </summary>
    public static class GamingCrosshair
    {
        public const CrosshairStyle DefaultStyle = CrosshairStyle.DiagonalXDot;
        public const string DefaultColor = "#39FF14";
        public const CrosshairSize DefaultSize = CrosshairSize.Standard;

        /// <summary>Colours from the stored core / edge hex (empty or invalid edge = plain black frame).</summary>
        public static CrosshairColors ParseColors(string? coreHex, string? edgeHex) =>
            new(ParseColor(coreHex), TryParseHex(edgeHex, out var edge) ? edge : 0);

        // ---- Size scales (percent sliders) --------------------------------------------------------------

        // Every slider runs 1-100 %. The pairs below are (percent, factor): straight lines in between, and the
        // points are exactly the old fixed steps, so settings from before the sliders look the same as they did.
        public const int DefaultSizePercent = 67;
        public const int DefaultDotSize = 77;
        public const int DefaultThickness = 60;
        public const int DefaultGap = 56;

        private static readonly (int Percent, double Factor)[] SizePoints = { (1, 0.15), (44, 1 / 1.5), (67, 1.0), (100, 1.5) };
        private static readonly (int Percent, double Factor)[] DotPoints =
        {
            (0, 0), (50, 0.40), (57, 0.55), (64, 0.70), (70, 0.85), (77, 1.0), (82, 1.1), (86, 1.2), (91, 1.3), (95, 1.4), (100, 1.5)
        };
        private static readonly (int Percent, double Factor)[] ThicknessPoints = { (0, 0), (40, 0.5), (50, 0.75), (60, 1.0), (80, 1.5), (100, 2.0) };
        private static readonly (int Percent, double Factor)[] GapPoints = { (0, 0), (22, 0.4), (39, 0.7), (56, 1.0), (78, 1.4), (100, 1.8) };

        private static double Interpolate((int Percent, double Factor)[] points, int percent)
        {
            for (int i = 1; i < points.Length; i++)
            {
                if (percent > points[i].Percent) continue;
                if (percent == points[i].Percent) return points[i].Factor;
                var (p0, f0) = points[i - 1];
                var (p1, f1) = points[i];
                return f0 + (f1 - f0) * Math.Max(0, percent - p0) / (p1 - p0);
            }
            return points[^1].Factor;
        }

        /// <summary>1-100; 0 and below (not set) give <paramref name="fallback"/>.</summary>
        public static int ClampPercent(int percent, int fallback) => percent < 1 ? fallback : Math.Min(percent, 100);

        /// <summary>Overall size factor; 100 % = the old Large (1.5), 67 % = Standard (1), 44 % = Small (1 / 1.5).</summary>
        public static double SizeScale(int percent) => Interpolate(SizePoints, ClampPercent(percent, DefaultSizePercent));
        /// <summary>Dot factor inside the chosen size; 100 % = the old largest (1.5), 50 % = the old smallest (0.4).</summary>
        public static double DotScale(int percent) => Interpolate(DotPoints, ClampPercent(percent, DefaultDotSize));
        /// <summary>Line thickness factor; 100 % = the old thickest (2), 40 % = the old thinnest (0.5).</summary>
        public static double ThicknessScale(int percent) => Interpolate(ThicknessPoints, ClampPercent(percent, DefaultThickness));
        /// <summary>Gap factor; 100 % = the old widest (1.8), 1 % = almost closed. The line length does not change.</summary>
        public static double GapScale(int percent) => Interpolate(GapPoints, ClampPercent(percent, DefaultGap));

        /// <summary>Below the old smallest dot (0.4) / thinnest line (0.5) the outline shrinks too; it would otherwise hide the difference.</summary>
        private const double OldSmallestDot = 0.40;
        private const double OldThinnestLine = 0.50;

        // Settings from before the percent sliders.
        public static int SizePercentFromName(string? name) => SizePercent(ParseSize(name));
        public static int SizePercent(CrosshairSize size) => size switch { CrosshairSize.Small => 44, CrosshairSize.Large => 100, _ => DefaultSizePercent };
        public static int DotPercentFromStep(int step) => step is < 1 or > 10 ? DefaultDotSize : DotPoints[step].Percent;
        public static int ThicknessPercentFromStep(int step) => step is < 1 or > 5 ? DefaultThickness : ThicknessPoints[step].Percent;
        public static int GapPercentFromStep(int step) => step is < 1 or > 5 ? DefaultGap : GapPoints[step].Percent;

        // ---- Opacity, position ----------------------------------------------------------------------------

        /// <summary>Lowest opacity: below this the crosshair is practically invisible and looks broken.</summary>
        public const int MinOpacity = 10;
        public const int MaxOpacity = 100;

        /// <summary>Centre of the main (primary) screen. Never between two screens.</summary>
        public const string PositionScreen = "Screen";
        /// <summary>Centre of the game window, but only while it sits fully on the main screen (else the main screen centre).</summary>
        public const string PositionGame = "Game";

        public static int ClampOpacity(int percent) => percent <= 0 ? MaxOpacity : Math.Clamp(percent, MinOpacity, MaxOpacity);
        public static string ParsePosition(string? value) =>
            string.Equals(value?.Trim(), PositionGame, StringComparison.OrdinalIgnoreCase) ? PositionGame : PositionScreen;

        public static readonly (CrosshairStyle Style, string Name)[] Styles =
        {
            (CrosshairStyle.ClassicCross, "Classic cross"),
            (CrosshairStyle.Dot, "Dot"),
            (CrosshairStyle.CrossDot, "Cross and dot"),
            (CrosshairStyle.CircleDot, "Circle and dot"),
            (CrosshairStyle.DiagonalXDot, "Diagonal X and dot"),
            (CrosshairStyle.BracketsDot, "Corner brackets")
        };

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

        /// <summary>True for "#RRGGBB" or "RRGGBB" (the custom colour box accepts both).</summary>
        public static bool IsValidHex(string? hex) => TryParseHex(hex, out _);

        /// <summary>Colour swatches in Crosshair settings: the six presets plus extra bright colours.</summary>
        public static readonly (string Name, string Hex)[] Swatches =
        {
            ("Green", "#39FF14"), ("Lime", "#B6FF00"), ("Yellow", "#FFE600"), ("Orange", "#FF8C00"),
            ("Red", "#FF3030"), ("Pink", "#FF6EC7"), ("Magenta", "#FF2BD6"), ("Purple", "#A855F7"),
            ("Blue", "#3B82F6"), ("Cyan", "#00E5FF"), ("White", "#FFFFFF"), ("Black", "#000000")
        };

        /// <summary>The hue (0-360) of a colour; null for black, white and grey, which have none.</summary>
        public static double? ToHue(uint argb)
        {
            double r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
            double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            if (d < 1) return null;
            double h = max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            return (h * 60 + 360) % 360;
        }

        /// <summary>A fully saturated, full-brightness colour for a hue in degrees (the colour slider).</summary>
        public static uint FromHue(double hueDegrees)
        {
            double h = ((hueDegrees % 360) + 360) % 360 / 60.0;
            double x = 1 - Math.Abs(h % 2 - 1);
            (double r, double g, double b) = (int)h switch
            {
                0 => (1.0, x, 0.0),
                1 => (x, 1.0, 0.0),
                2 => (0.0, 1.0, x),
                3 => (0.0, x, 1.0),
                4 => (x, 0.0, 1.0),
                _ => (1.0, 0.0, x)
            };
            return 0xFF000000 | (uint)Math.Round(r * 255) << 16 | (uint)Math.Round(g * 255) << 8 | (uint)Math.Round(b * 255);
        }

        // ---- Size ---------------------------------------------------------------------------------------

        /// <summary>
        /// Pixels per design unit for the Standard size on a 1080-line screen. The styles are designed in
        /// units (a line is 1 unit thick); 3 is the size chosen on a 1920 x 1080 screen.
        /// </summary>
        public const double StandardUnitAt1080 = 3.0;

        public static CrosshairSize ParseSize(string? value) =>
            Enum.TryParse<CrosshairSize>(value, ignoreCase: true, out var s) && Enum.IsDefined(s) ? s : DefaultSize;

        /// <summary>
        /// Pixels per design unit for a screen <paramref name="screenHeight"/> pixels tall. Grows with the
        /// resolution (1080 -> 3, 1440 -> 4, 2160 / 4K -> 6, 4320 / 8K -> 12 at 67 %, the standard size), so the crosshair
        /// takes the same share of the screen at any resolution, like the game's own picture. Windows
        /// display scaling (DPI) does not matter: games draw in real screen pixels.
        /// </summary>
        public static double UnitFor(int screenHeight, int sizePercent)
        {
            if (screenHeight <= 0) screenHeight = 1080;
            return Math.Clamp(StandardUnitAt1080 * screenHeight / 1080.0 * SizeScale(sizePercent), MinUnit, MaxUnit);
        }

        private const double MinUnit = 0.3;
        private const double MaxUnit = 24.0;

        // ---- Shapes -----------------------------------------------------------------------------------

        private enum ShapeKind { Rect, Segment, Ring, Disc }

        /// <summary>
        /// One part of a crosshair, in pixels relative to the crosshair centre. A rect is axis-aligned and
        /// is crisp where it lies on the pixel grid; a segment (rounded ends), a ring and a disc (the round
        /// dot) are drawn anti-aliased so diagonals and circles are smooth instead of stair-stepped.
        /// </summary>
        private readonly record struct Shape(ShapeKind Kind, double A, double B, double C, double D, double R, bool IsDot = false)
        {
            /// <summary>Distance outside the shape (negative inside). Rects use the square (Chebyshev) distance so their outline has square corners.</summary>
            public double Distance(double x, double y)
            {
                switch (Kind)
                {
                    case ShapeKind.Rect:
                        return Math.Max(Math.Max(A - x, x - C), Math.Max(B - y, y - D));
                    case ShapeKind.Segment:
                    {
                        double vx = C - A, vy = D - B;
                        double t = Math.Clamp(((x - A) * vx + (y - B) * vy) / (vx * vx + vy * vy), 0, 1);
                        double dx = x - (A + t * vx), dy = y - (B + t * vy);
                        return Math.Sqrt(dx * dx + dy * dy) - R;
                    }
                    case ShapeKind.Disc:
                        return Math.Sqrt(x * x + y * y) - R;
                    default:
                        return Math.Abs(Math.Sqrt(x * x + y * y) - A) - R;
                }
            }

            /// <summary>Largest distance from the centre that the shape reaches, in pixels.</summary>
            public double Extent => Kind switch
            {
                ShapeKind.Rect => Math.Max(Math.Max(Math.Abs(A), Math.Abs(C)), Math.Max(Math.Abs(B), Math.Abs(D))),
                ShapeKind.Segment => Math.Max(Math.Max(Math.Abs(A), Math.Abs(C)), Math.Max(Math.Abs(B), Math.Abs(D))) + R,
                ShapeKind.Disc => R,
                _ => A + R
            };
        }

        /// <summary>Black outline width in whole pixels for a unit size (at least 1), proportional to the line.</summary>
        public static int OutlineWidth(double unit) => Math.Max(1, (int)Math.Round(unit, MidpointRounding.AwayFromZero));

        /// <summary>Radius of the centre dot / of the Dot style at 100 % dot factor, in design units. Independent of the line thickness.</summary>
        private const double CentreDotRadius = 0.56;
        private const double DotStyleRadius = 1.5;

        /// <summary>
        /// Lines and dots too thin for the screen's pixels cannot get smaller, so they get fainter instead:
        /// from solid at <paramref name="limit"/> (the factor where the smallest size is reached) to 40 %.
        /// </summary>
        private static double Faintness(double factor, double limit) => factor >= limit ? 1.0 : 0.4 + 0.6 * factor / limit;

        /// <summary>Whole pixels stay whole (perfectly crisp); everything in between keeps its soft edge, so every slider step shows.</summary>
        private static double SnapNear(double value, double grid)
        {
            double whole = grid + Math.Round(value - grid, MidpointRounding.AwayFromZero);
            return Math.Abs(value - whole) <= 0.06 ? whole : value;
        }

        /// <summary>
        /// <paramref name="parity"/>: odd = the crosshair centre is the middle of a pixel, even = a pixel corner.
        /// <paramref name="lineAlpha"/> / <paramref name="dotAlpha"/>: see <see cref="Faintness"/>.
        /// </summary>
        private static List<Shape> Shapes(CrosshairStyle style, double unit, double dotScale, double thicknessScale, double gapScale,
            out int parity, out double lineAlpha, out double dotAlpha)
        {
            double line = SnapNear(Math.Max(1.0, unit * thicknessScale), 0);
            lineAlpha = Faintness(thicknessScale, Math.Min(1.0 / unit, 0.5));
            // Up to 1.75 px a line keeps a full middle pixel; spread over two it would look darker than a thinner one.
            int t = line < 1.75 ? 1 : (int)Math.Round(line, MidpointRounding.AwayFromZero);
            double h = line / 2.0;
            double Snap(double units) => SnapNear(units * unit, t / 2.0); // pixel grid lines sit at t / 2 + whole numbers
            var list = new List<Shape>();

            void Rect(double x0, double y0, double x1, double y1) => list.Add(new Shape(ShapeKind.Rect, x0, y0, x1, y1, 0));

            double dotBase = style == CrosshairStyle.Dot ? DotStyleRadius : CentreDotRadius;
            double dotRadius = dotBase * unit * dotScale;
            if (style == CrosshairStyle.Dot)
            {
                // No lines to line up with: take the centring that suits the dot, and a real middle pixel for tiny ones.
                t = dotRadius < 1.2 ? 1 : (int)Math.Round(2 * dotRadius, MidpointRounding.AwayFromZero);
            }
            // Smallest dot that still shows its colour: one pixel, or 2 x 2 when the centre is a pixel corner.
            double smallestRadius = t % 2 == 0 ? 1.0 : 0.62;
            dotAlpha = Faintness(dotScale, Math.Min(smallestRadius / (dotBase * unit), 0.5));
            void CentreDot() => list.Add(new Shape(ShapeKind.Disc, 0, 0, 0, 0, Math.Max(smallestRadius, dotRadius), IsDot: true));

            // The gap moves the lines out (or in) from the centre; their length stays the same.
            double g = gapScale;
            void Cross(double fromUnits, double toUnits)
            {
                double from = fromUnits * g, to = from + (toUnits - fromUnits);
                double a = Math.Max(h + 1, Snap(from)), b = Math.Max(a + 1, Snap(to));
                Rect(a, -h, b, h); Rect(-b, -h, -a, h); Rect(-h, a, h, b); Rect(-h, -b, h, -a);
            }

            parity = t;
            switch (style)
            {
                case CrosshairStyle.ClassicCross:
                    Cross(2.5, 7.5);
                    break;
                case CrosshairStyle.Dot:
                    CentreDot();
                    break;
                case CrosshairStyle.CrossDot:
                    Cross(2.5, 7.5);
                    CentreDot();
                    break;
                case CrosshairStyle.CircleDot:
                    list.Add(new Shape(ShapeKind.Ring, Math.Max(6 * g * unit, h * 2 + 2), 0, 0, 0, h));
                    CentreDot();
                    break;
                case CrosshairStyle.DiagonalXDot:
                {
                    double from = 3 * g, to = from + 2;
                    foreach (var sx in new[] { -1, 1 })
                        foreach (var sy in new[] { -1, 1 })
                            list.Add(new Shape(ShapeKind.Segment, sx * from * unit, sy * from * unit, sx * to * unit, sy * to * unit, h));
                    CentreDot();
                    break;
                }
                case CrosshairStyle.BracketsDot:
                {
                    // Corners 5.5 units out (moved by the gap), each arm 3 units long.
                    double outer = Snap(2.5 * g + 3);
                    double edge = outer - line;
                    double inner = Math.Min(edge, Snap(2.5 * g));
                    foreach (var sx in new[] { -1, 1 })
                        foreach (var sy in new[] { -1, 1 })
                        {
                            // Horizontal and vertical arm of the corner.
                            double x0 = sx > 0 ? inner : -outer, x1 = sx > 0 ? outer : -inner;
                            double y0 = sy > 0 ? edge : -outer, y1 = sy > 0 ? outer : -edge;
                            Rect(x0, y0, x1, y1);
                            double vx0 = sx > 0 ? edge : -outer, vx1 = sx > 0 ? outer : -edge;
                            double vy0 = sy > 0 ? inner : -outer, vy1 = sy > 0 ? outer : -inner;
                            Rect(vx0, vy0, vx1, vy1);
                        }
                    CentreDot();
                    break;
                }
            }
            return list;
        }

        /// <summary>Single colour with a black frame (see <see cref="Render(CrosshairStyle, CrosshairColors, double, int)"/>).</summary>
        public static CrosshairBitmap Render(CrosshairStyle style, uint coreArgb, double unit = StandardUnitAt1080) =>
            Render(style, new CrosshairColors(coreArgb), unit);

        /// <summary>
        /// Draws a style at <paramref name="unit"/> pixels per design unit: the lines and dot in the core colour,
        /// framed in black (or, for a two-tone preset, an edge colour then black: the edge takes a third of the
        /// frame, at least 1 px, and the frame is at least 2 px), everything else transparent. The frame goes
        /// around every shape, the centre dot included. Straight lines at the default sizes lie on whole pixels (perfectly
        /// crisp); in-between sizes, diagonals, circles and the round dot are anti-aliased. <paramref name="dotSize"/>
        /// (percent) scales only the dot. The bitmap is premultiplied BGRA; its centre point is at
        /// Size / 2 (a pixel centre when the line thickness is odd, a pixel corner when even).
        /// </summary>
        public static CrosshairBitmap Render(CrosshairStyle style, CrosshairColors colors, double unit = StandardUnitAt1080, int dotSize = DefaultDotSize) =>
            Render(style, colors, unit, dotSize, DefaultThickness, DefaultGap, outline: true, opacityPercent: MaxOpacity);

        /// <summary>
        /// Full render: <paramref name="dotSize"/>, <paramref name="thickness"/> and <paramref name="gap"/> are percentages (1-100).
        /// With <paramref name="outline"/> off there is no black frame (a two-tone edge colour is then drawn
        /// on its own). <paramref name="opacityPercent"/> (10-100) fades the whole crosshair evenly.
        /// </summary>
        public static CrosshairBitmap Render(CrosshairStyle style, CrosshairColors colors, double unit, int dotSize, int thickness, int gap, bool outline, int opacityPercent)
        {
            var mask = BuildMask(style, unit, colors.HasEdge, dotSize, thickness, gap, outline);
            var pixels = new uint[mask.Size * mask.Size];
            mask.Compose(colors, opacityPercent, pixels);
            return new CrosshairBitmap(mask.Size, pixels);
        }

        /// <summary>The expensive half of a render: everything except the colours and the opacity.</summary>
        public static CrosshairMask BuildMask(CrosshairStyle style, double unit, bool twoTone, int dotSize, int thickness, int gap, bool outline)
        {
            unit = Math.Clamp(unit, MinUnit, MaxUnit);
            double thick = ThicknessScale(thickness), dot = DotScale(dotSize);
            var shapes = Shapes(style, unit, dot, thick, GapScale(gap), out int parity, out double lineAlpha, out double dotAlpha);

            int fullFrame = FrameWidth(unit, twoTone);
            (double Frame, double Edge, double Alpha) LookOf(double scale, double alpha)
            {
                double w = Math.Max(twoTone ? 2 : 1, fullFrame * Math.Min(1.0, scale));
                double e = twoTone ? Math.Max(1.0, w * EdgeWidth(fullFrame) / fullFrame) : 0;
                return (outline ? w : e, e, alpha);
            }
            var lines = LookOf(thick / OldThinnestLine, lineAlpha);
            var dots = LookOf(dot / OldSmallestDot, dotAlpha);

            double extent = shapes.Max(s => s.Extent + (s.IsDot ? dots : lines).Frame) + 1;
            int size = 2 * (int)Math.Ceiling(extent) + (parity % 2);
            double origin = size / 2.0;

            byte[] cores = new byte[size * size], edges = new byte[size * size], all = new byte[size * size];
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    // Coverage from the distance to the pixel centre: exact for straight edges and smooth for round
                    // ones, so even a hundredth of a pixel shows. Where shapes overlap the stronger one wins.
                    double x = px + 0.5 - origin, y = py + 0.5 - origin;
                    double core = 0, inner = 0, any = 0;
                    foreach (var s in shapes)
                    {
                        double d = s.Distance(x, y);
                        var look = s.IsDot ? dots : lines;
                        if (d >= look.Frame + 0.5) continue;
                        core = Math.Max(core, look.Alpha * Math.Clamp(0.5 - d, 0, 1));
                        inner = Math.Max(inner, look.Alpha * Math.Clamp(0.5 - d + look.Edge, 0, 1));
                        any = Math.Max(any, look.Alpha * Math.Clamp(0.5 - d + look.Frame, 0, 1));
                    }
                    int i = py * size + px;
                    all[i] = (byte)Math.Round(255 * any);
                    cores[i] = (byte)Math.Round(255 * core);
                    edges[i] = (byte)(Math.Round(255 * inner) - cores[i]);
                }
            }
            return new CrosshairMask(size, cores, edges, all);
        }

        /// <summary>Whole frame width: the black outline, or at least 2 px for a two-tone preset (room for edge + black).</summary>
        public static int FrameWidth(double unit, bool twoTone) => twoTone ? Math.Max(2, OutlineWidth(unit)) : OutlineWidth(unit);

        /// <summary>Edge colour width inside a two-tone frame: a third, at least 1 px, always leaving at least 1 px of black.</summary>
        public static int EdgeWidth(int frameWidth) => Math.Clamp((int)Math.Round(frameWidth / 3.0, MidpointRounding.AwayFromZero), 1, Math.Max(1, frameWidth - 1));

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

        /// <summary>A screen rectangle in physical pixels (right / bottom exclusive).</summary>
        public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
        {
            public int Width => Right - Left;
            public int Height => Bottom - Top;
            public bool Contains(PixelRect other) =>
                other.Left >= Left && other.Top >= Top && other.Right <= Right && other.Bottom <= Bottom;
        }

        /// <summary>
        /// Where the crosshair goes. Always on the main (primary) screen, never between two or more screens:
        /// the centre of the main screen, or (position "Game") the centre of the game's client area when that
        /// area is non-empty and lies completely on the main screen. A window spanning several screens, or one
        /// on another screen, falls back to the main screen's centre.
        /// </summary>
        public static (int X, int Y) ChooseCentre(PixelRect primary, PixelRect? gameClient, string position)
        {
            if (ParsePosition(position) == PositionGame && gameClient is { } c &&
                c.Width > 0 && c.Height > 0 && primary.Contains(c))
            {
                return (c.Left + c.Width / 2, c.Top + c.Height / 2);
            }
            return (primary.Left + primary.Width / 2, primary.Top + primary.Height / 2);
        }

        // ---- Preview on the gaming screen ----------------------------------------------------------------

        public const double PreviewSolidMs = 5000;
        public const double PreviewEndMs = 7000;

        /// <summary>Preview visibility (255 = solid, 0 = over): solid for 5 seconds, then fading until second 7.</summary>
        public static byte PreviewAlpha(double elapsedMs)
        {
            if (elapsedMs < 0 || elapsedMs >= PreviewEndMs) return 0;
            if (elapsedMs <= PreviewSolidMs) return 255;
            return (byte)Math.Max(1, Math.Round(255 * (PreviewEndMs - elapsedMs) / (PreviewEndMs - PreviewSolidMs)));
        }

        /// <summary>
        /// Where a settings window may sit without covering the real crosshair: unchanged when it already keeps
        /// clear of the centre, else to the right of it, else to the left, else as far right as the screen allows.
        /// </summary>
        public static (int X, int Y) BesideCentre(PixelRect work, int centreX, int centreY, PixelRect window, int clear)
        {
            bool covers = window.Left < centreX + clear && window.Right > centreX - clear &&
                          window.Top < centreY + clear && window.Bottom > centreY - clear;
            if (!covers) return (window.Left, window.Top);
            int x = centreX + clear + window.Width <= work.Right ? centreX + clear
                : centreX - clear - window.Width >= work.Left ? centreX - clear - window.Width
                : Math.Max(work.Left, work.Right - window.Width);
            int y = Math.Max(work.Top, Math.Min(window.Top, work.Bottom - window.Height));
            return (x, y);
        }

        /// <summary>Whether the crosshair is on screen.</summary>
        public static bool ShouldShow(bool featureActive, bool enabled, bool onlyInGames, bool listedGameInFront) =>
            featureActive && enabled && (!onlyInGames || listedGameInFront);
    }
}
