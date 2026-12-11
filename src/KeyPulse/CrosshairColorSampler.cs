using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace KeyPulse
{
    /// <summary>
    /// Automatic contrast worker: about 60 times a second, on its own background thread, copies the small area
    /// around the crosshair (plain GDI screen copy, never the game's memory), lets <see cref="ContrastPicker"/>
    /// choose, and reports the colour to draw. It runs only while the crosshair is visible with automatic
    /// contrast on. It never touches a window: the owner draws on the UI thread.
    /// A copy waits a few milliseconds for the screen, which is why it must stay off the UI thread.
    /// Each instance is used once; its thread creates and frees its own GDI objects, so stopping never waits.
    /// </summary>
    internal sealed unsafe class CrosshairColorSampler
    {
        internal const int IntervalMs = 16;
        /// <summary>Pause after a failed copy (lock screen, UAC prompt, display change).</summary>
        private const int RetryMs = 250;

        private sealed record Target(int Left, int Top, ContrastRegion Region);

        private readonly ContrastPicker _picker;
        private readonly Action<CrosshairColorSampler, CrosshairColors> _onColors;
        private readonly ContrastHistogram _histogram = new();
        private volatile Target? _target;
        private volatile bool _stopped;
        private CrosshairColors _reported;
        private CrosshairMask? _mask;

        private IntPtr _dc;
        private IntPtr _dib;
        private IntPtr _oldBitmap;
        private IntPtr _bits;
        private int _size;
        private IntPtr _timer;

        /// <param name="chosen">The user's own colours: decide between single colours and two-tone pairs.</param>
        /// <param name="shown">The colours on screen right now; the first change fades from these.</param>
        /// <param name="onColors">Called on the worker thread whenever the colours to draw changed.</param>
        public CrosshairColorSampler(CrosshairColors chosen, CrosshairColors shown, Action<CrosshairColorSampler, CrosshairColors> onColors)
        {
            Chosen = chosen;
            _reported = shown;
            _picker = new ContrastPicker(CrosshairContrast.Candidates(chosen), shown);
            _onColors = onColors;
        }

        public CrosshairColors Chosen { get; }

        /// <summary>Samples taken so far (diagnostics).</summary>
        internal long Samples;

        /// <summary>Where the crosshair bitmap is on screen. Call before <see cref="Start"/> and on every change; cheap when nothing changed.</summary>
        public void SetTarget(int left, int top, CrosshairMask mask, int margin)
        {
            var t = _target;
            if (t != null && ReferenceEquals(mask, _mask) && t.Region.Margin == margin && t.Left == left - margin && t.Top == top - margin) return;
            var region = t != null && ReferenceEquals(mask, _mask) && t.Region.Margin == margin ? t.Region : new ContrastRegion(mask, margin);
            _mask = mask;
            _target = new Target(left - margin, top - margin, region);
        }

        public void Start() =>
            new Thread(Run) { IsBackground = true, Name = "KeyPulse crosshair colour" }.Start();

        /// <summary>Returns at once; the thread ends by itself after its current wait (at most <see cref="RetryMs"/>).</summary>
        public void Stop() => _stopped = true;

        private void Run()
        {
            bool failed = false;
            // A normal wait lasts 15-31 ms whatever is asked for, which would halve the sample rate.
            _timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_MODIFY_STATE | SYNCHRONIZE);
            try
            {
                while (!_stopped)
                {
                    long start = Stopwatch.GetTimestamp();
                    bool ok = false;
                    try
                    {
                        ok = Step(start * 1000.0 / Stopwatch.Frequency);
                        failed &= !ok;
                    }
                    catch (Exception ex)
                    {
                        if (!failed) Program.LogDebug("[Crosshair] colour sampling failed: " + ex.Message);
                        failed = true;
                    }
                    int wait = ok ? IntervalMs - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds : RetryMs;
                    if (!_stopped) Pause(Math.Max(1, wait));
                }
            }
            finally
            {
                Free();
                if (_timer != IntPtr.Zero) CloseHandle(_timer);
                _timer = IntPtr.Zero;
            }
        }

        private void Pause(int ms)
        {
            long due = -10_000L * ms; // negative = relative, in 100 ns units
            if (_timer == IntPtr.Zero || !SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false) ||
                WaitForSingleObject(_timer, 1000) != 0)
            {
                Thread.Sleep(ms);
            }
        }

        private bool Step(double nowMs)
        {
            var target = _target;
            if (target == null) return false;
            bool ok = Capture(target);
            if (ok)
            {
                target.Region.Measure(new ReadOnlySpan<uint>((void*)_bits, _size * _size), _histogram);
                _picker.Update(_histogram, nowMs);
                Samples++;
            }
            // Also after a failed copy, so a fade that has started always finishes.
            var colors = _picker.Shown(nowMs);
            if (colors != _reported && !_stopped)
            {
                _reported = colors;
                _onColors(this, colors);
            }
            return ok || colors != _picker.Target;
        }

        private bool Capture(Target target)
        {
            int size = target.Region.Size;
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            try
            {
                if (_size != size)
                {
                    Free();
                    _dc = CreateCompatibleDC(screen);
                    if (_dc == IntPtr.Zero) return false;
                    var bi = new BITMAPINFOHEADER
                    {
                        biSize = (uint)sizeof(BITMAPINFOHEADER),
                        biWidth = size,
                        biHeight = -size, // top-down
                        biPlanes = 1,
                        biBitCount = 32
                    };
                    _dib = CreateDIBSection(screen, ref bi, 0, out _bits, IntPtr.Zero, 0);
                    if (_dib == IntPtr.Zero) { Free(); return false; }
                    _oldBitmap = SelectObject(_dc, _dib);
                    _size = size;
                }
                if (!BitBlt(_dc, 0, 0, size, size, screen, target.Left, target.Top, SRCCOPY)) return false;
                GdiFlush();
                return true;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private void Free()
        {
            if (_dc != IntPtr.Zero)
            {
                if (_oldBitmap != IntPtr.Zero) SelectObject(_dc, _oldBitmap);
                DeleteDC(_dc);
            }
            if (_dib != IntPtr.Zero) DeleteObject(_dib);
            _dc = _dib = _oldBitmap = _bits = IntPtr.Zero;
            _size = 0;
        }

        private const uint SRCCOPY = 0x00CC0020;
        private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2;
        private const uint TIMER_MODIFY_STATE = 0x2;
        private const uint SYNCHRONIZE = 0x00100000;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool GdiFlush();
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr dst, int x, int y, int cx, int cy, IntPtr src, int x1, int y1, uint rop);
        [DllImport("kernel32.dll")] private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);
        [DllImport("kernel32.dll")]
        private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr routine, IntPtr argument, bool resume);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
