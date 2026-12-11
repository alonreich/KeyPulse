using System;
using System.Collections.Generic;

namespace KeyPulse
{
    /// <summary>
    /// Weighted colour statistics of the screen area behind the crosshair: 64 coarse colour groups, each with
    /// its average colour. One instance is reused for every sample, so sampling allocates nothing.
    /// </summary>
    public sealed class ContrastHistogram
    {
        internal const int Buckets = 64;
        internal readonly long[] Weight = new long[Buckets];
        private readonly long[] _r = new long[Buckets];
        private readonly long[] _g = new long[Buckets];
        private readonly long[] _b = new long[Buckets];

        public long Total { get; private set; }

        public void Clear()
        {
            Array.Clear(Weight);
            Array.Clear(_r);
            Array.Clear(_g);
            Array.Clear(_b);
            Total = 0;
        }

        /// <summary>Adds one 0xRRGGBB pixel (the top byte is ignored, GDI leaves it undefined).</summary>
        public void Add(uint pixel, int weight)
        {
            if (weight <= 0) return;
            int r = (int)((pixel >> 16) & 0xFF), g = (int)((pixel >> 8) & 0xFF), b = (int)(pixel & 0xFF);
            int i = (r >> 6) << 4 | (g >> 6) << 2 | (b >> 6);
            Weight[i] += weight;
            _r[i] += (long)r * weight;
            _g[i] += (long)g * weight;
            _b[i] += (long)b * weight;
            Total += weight;
        }

        internal uint Average(int bucket)
        {
            long w = Weight[bucket];
            return 0xFF000000 | (uint)(_r[bucket] / w) << 16 | (uint)(_g[bucket] / w) << 8 | (uint)(_b[bucket] / w);
        }
    }

    /// <summary>
    /// Which pixels around the crosshair count, and how much. The crosshair's own pixels count 0 (a screen copy
    /// contains the crosshair itself, so without this it would react to its own colour); the gaps between its
    /// lines count most, and the weight falls off towards the edge of the area.
    /// </summary>
    public sealed class ContrastRegion
    {
        public const int MaxWeight = 32;
        /// <summary>Extra pixels around the crosshair on a 1080-line screen; grows with the resolution.</summary>
        public const int MarginAt1080 = 12;

        public int Size { get; }
        public int Margin { get; }
        private readonly byte[] _weights;

        public ContrastRegion(CrosshairMask mask, int margin)
        {
            Margin = margin;
            Size = mask.Size + 2 * margin;
            _weights = new byte[Size * Size];
            double centre = Size / 2.0, sigma = 0.4 * centre;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (mask.IsDrawn(x - margin, y - margin)) continue;
                    double dx = x + 0.5 - centre, dy = y + 0.5 - centre;
                    double w = MaxWeight * Math.Exp(-(dx * dx + dy * dy) / (2 * sigma * sigma));
                    _weights[y * Size + x] = (byte)Math.Max(1, (int)Math.Round(w));
                }
            }
        }

        public static int MarginFor(int screenHeight) =>
            Math.Max(6, (int)Math.Round(MarginAt1080 * (screenHeight <= 0 ? 1080 : screenHeight) / 1080.0));

        public int WeightAt(int x, int y) => _weights[y * Size + x];

        /// <summary>Fills <paramref name="into"/> from a Size x Size copy of the screen. Very large areas (8K) are read every 2nd or 3rd pixel.</summary>
        public void Measure(ReadOnlySpan<uint> pixels, ContrastHistogram into)
        {
            into.Clear();
            int step = Math.Max(1, Size / 128);
            for (int y = 0; y < Size; y += step)
            {
                int row = y * Size;
                for (int x = 0; x < Size; x += step)
                {
                    into.Add(pixels[row + x], _weights[row + x]);
                }
            }
        }
    }

    /// <summary>
    /// Automatic contrast: always heads for the candidate that stands out most against whatever is behind the
    /// crosshair now (enemy, wall, sky or grass alike), but calmly. A clearly better colour must win two samples
    /// in a row, is then held for a moment, and is faded in instead of snapping. A colour that has become hard
    /// to see is replaced without the normal wait. Pure logic with the time passed in, so it is testable.
    /// </summary>
    public sealed class ContrastPicker
    {
        public const double FadeMs = 120;
        public const double HoldMs = 300;
        /// <summary>Shortest time between two changes, also when the current colour is hard to see (no strobing).</summary>
        public const double UrgentHoldMs = 150;
        /// <summary>The new colour must score this much better, so equally good colours do not alternate.</summary>
        internal const double SwitchMargin = 1.06;
        /// <summary>Below this score the current colour counts as hard to see.</summary>
        internal const double HardToSee = 0.5;
        internal const int Confirmations = 2;

        private readonly CrosshairColors[] _candidates;
        private readonly CrosshairContrast.Lab[] _cores;
        private readonly CrosshairContrast.Lab[] _edges;
        private CrosshairColors _from;
        private CrosshairColors _pending;
        private int _pendingCount;
        private double _changedAt = double.NegativeInfinity;

        public ContrastPicker(IReadOnlyList<CrosshairColors> candidates, CrosshairColors shown)
        {
            _candidates = new CrosshairColors[candidates.Count];
            _cores = new CrosshairContrast.Lab[candidates.Count];
            _edges = new CrosshairContrast.Lab[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
            {
                _candidates[i] = candidates[i];
                _cores[i] = CrosshairContrast.ToLab(candidates[i].Core);
                _edges[i] = CrosshairContrast.ToLab(candidates[i].Edge);
            }
            _from = Target = shown;
        }

        /// <summary>The colour being shown or faded to.</summary>
        public CrosshairColors Target { get; private set; }

        /// <summary>The colour to draw at <paramref name="nowMs"/>: quick at first, soft at the end of the fade.</summary>
        public CrosshairColors Shown(double nowMs)
        {
            double t = (nowMs - _changedAt) / FadeMs;
            if (t >= 1) return Target;
            if (t <= 0) return _from;
            double rest = 1 - t;
            return CrosshairContrast.Blend(_from, Target, 1 - rest * rest * rest);
        }

        /// <summary>Feeds one sample of the screen behind the crosshair.</summary>
        public void Update(ContrastHistogram area, double nowMs)
        {
            if (area.Total == 0) return;
            Span<double> scores = stackalloc double[_candidates.Length];
            scores.Clear();
            double current = 0;
            var targetCore = CrosshairContrast.ToLab(Target.Core);
            var targetEdge = CrosshairContrast.ToLab(Target.Edge);
            for (int b = 0; b < ContrastHistogram.Buckets; b++)
            {
                if (area.Weight[b] == 0) continue;
                double share = (double)area.Weight[b] / area.Total;
                var behind = CrosshairContrast.ToLab(area.Average(b));
                // Square root: a colour that blends into part of the area loses to one that is visible on all of it.
                for (int i = 0; i < scores.Length; i++)
                    scores[i] += share * Math.Sqrt(CrosshairContrast.Score(_cores[i], _edges[i], _candidates[i].HasEdge, behind));
                current += share * Math.Sqrt(CrosshairContrast.Score(targetCore, targetEdge, Target.HasEdge, behind));
            }

            int best = 0;
            for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;

            var winner = _candidates[best];
            if (winner == Target || scores[best] < current * SwitchMargin)
            {
                _pendingCount = 0;
                return;
            }
            if (winner == _pending && _pendingCount > 0) _pendingCount++;
            else { _pending = winner; _pendingCount = 1; }

            double hold = current < HardToSee ? UrgentHoldMs : HoldMs;
            if (_pendingCount < Confirmations || nowMs - _changedAt < hold) return;

            _from = Shown(nowMs);
            Target = winner;
            _changedAt = nowMs;
            _pendingCount = 0;
        }
    }

    /// <summary>Colour maths of automatic contrast (OKLab, so "far apart" means far apart to the eye).</summary>
    public static class CrosshairContrast
    {
        internal readonly record struct Lab(double L, double A, double B);

        /// <summary>Hue and saturation count more than brightness, so a coloured background gets an opposite colour and not always black or white.</summary>
        private const double ColourWeight = 1.7;
        private const double FullScore = 1.1;

        private static readonly double[] Linear = BuildLinear();

        private static double[] BuildLinear()
        {
            var t = new double[256];
            for (int i = 0; i < 256; i++)
            {
                double c = i / 255.0;
                t[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return t;
        }

        internal static Lab ToLab(uint c)
        {
            double r = Linear[(c >> 16) & 0xFF], g = Linear[(c >> 8) & 0xFF], b = Linear[c & 0xFF];
            double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
            double m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
            double s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
            return new Lab(
                0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        private static double Score(in Lab x, in Lab y)
        {
            double dl = x.L - y.L, da = (x.A - y.A) * ColourWeight, db = (x.B - y.B) * ColourWeight;
            return Math.Min(1.0, Math.Sqrt(dl * dl + da * da + db * db) / FullScore);
        }

        /// <summary>A pair counts 65 % core, 35 % edge.</summary>
        internal static double Score(in Lab core, in Lab edge, bool hasEdge, in Lab behind) =>
            hasEdge ? 0.65 * Score(core, behind) + 0.35 * Score(edge, behind) : Score(core, behind);

        /// <summary>How strongly a colour stands out against <paramref name="background"/> (0..1).</summary>
        public static double Score(uint colour, uint background) => Score(ToLab(colour), ToLab(background));

        /// <summary>Automatic single colours. Spread out on purpose: near-identical colours would only cause needless changes.</summary>
        private static readonly CrosshairColors[] Singles = Array.ConvertAll(
            new[] { "#39FF14", "#FFE600", "#FF8C00", "#FF3030", "#FF2BD6", "#3B82F6", "#00E5FF", "#FFFFFF", "#000000" },
            hex => WithFrame(new CrosshairColors(GamingCrosshair.ParseColor(hex))));

        /// <summary>Automatic two-tone pairs: the presets plus pairs for bright and strongly coloured scenes.</summary>
        private static readonly CrosshairColors[] Pairs = Array.ConvertAll(
            new[]
            {
                ("#FF2BD6", "#FFFFFF"), ("#00E5FF", "#FFFFFF"), ("#39FF14", "#FF2BD6"), ("#FFFFFF", "#FF2BD6"),
                ("#000000", "#FFFFFF"), ("#FFE600", "#3B82F6"), ("#FF3030", "#FFFFFF")
            },
            p => GamingCrosshair.ParseColors(p.Item1, p.Item2));

        /// <summary>The colours automatic contrast chooses from: pairs when the user chose a two-tone look, else single colours.</summary>
        public static IReadOnlyList<CrosshairColors> Candidates(CrosshairColors chosen) => chosen.HasEdge ? Pairs : Singles;

        /// <summary>The colours automatic contrast ends up with on a scene made of these colours in equal parts (settings preview).</summary>
        public static CrosshairColors Best(CrosshairColors chosen, params uint[] scene)
        {
            var area = new ContrastHistogram();
            foreach (uint c in scene) area.Add(c, 1);
            var picker = new ContrastPicker(Candidates(chosen), chosen);
            for (int i = 0; i < ContrastPicker.Confirmations; i++) picker.Update(area, i);
            return picker.Target;
        }

        /// <summary>A dark colour gets a white frame: black lines in a black frame would be one black blob.</summary>
        public static CrosshairColors WithFrame(CrosshairColors colors) =>
            !colors.HasEdge && ToLab(colors.Core).L < 0.5 ? colors with { Frame = 0xFFFFFFFF } : colors with { Frame = 0 };

        internal static CrosshairColors Blend(CrosshairColors from, CrosshairColors to, double t) => new(
            Mix(from.Core, to.Core, t),
            to.HasEdge ? Mix(from.HasEdge ? from.Edge : to.Edge, to.Edge, t) : 0,
            from.Frame == to.Frame ? to.Frame : Mix(from.Frame, to.Frame, t));

        private static uint Mix(uint from, uint to, double t)
        {
            uint Channel(int shift)
            {
                double a = (from >> shift) & 0xFF, b = (to >> shift) & 0xFF;
                return (uint)Math.Round(a + (b - a) * t) << shift;
            }
            return 0xFF000000 | Channel(16) | Channel(8) | Channel(0);
        }
    }
}
