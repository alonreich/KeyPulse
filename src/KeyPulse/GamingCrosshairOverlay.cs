using System;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace KeyPulse
{
    /// <summary>
    /// Shows the Gaming Mode crosshair as a separate, click-through, never-focused, always-on-top layered
    /// window owned by KeyPulse. It never touches the game: no injection, no hooks, no reading of game
    /// memory. A 250 ms UI-thread timer decides visibility (feature on, crosshair on, listed game in
    /// front), places the crosshair at the centre of the game's client area (or the main monitor) and,
    /// with automatic contrast on, samples a small area around the centre with a plain GDI copy of the
    /// screen (layered windows, so the crosshair itself, are not part of that copy).
    /// Native work only happens when something changed; nothing runs in tests.
    /// </summary>
    public static unsafe class GamingCrosshairOverlay
    {
        private const int TickMs = 250;
        private const int SampleHalfSizeAtScale1 = 24;

        private static DispatcherTimer? _timer;
        private static IntPtr _hwnd;
        private static bool _visible;
        private static (CrosshairStyle Style, uint Color, int Scale) _renderedKey;
        private static int _renderedSize;
        private static int _renderedCentreOffset;
        private static (int X, int Y) _position = (int.MinValue, int.MinValue);
        private static IntPtr _lastForeground;
        private static uint _lastPid;
        private static string? _lastExe;
        private static GamingCrosshair.ContrastState? _contrast;
        private static uint _contrastBase;
        private static readonly uint OwnPid = (uint)Environment.ProcessId;

        /// <summary>The last foreground program that could be added as a game (for tray > Gaming Mode > Add).</summary>
        public static string? LastGameCandidate { get; private set; }

        /// <summary>Raised on the UI thread when <see cref="LastGameCandidate"/> changes.</summary>
        public static event Action? CandidateChanged;

        public static void Start()
        {
            if (ConfigStore.IsTestExecutionEnvironment() || _timer != null) return;
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(TickMs), DispatcherPriority.Background, (_, _) => Tick());
            _timer.Start();
            ScreenBrightnessService.StateChanged += () => Dispatcher.UIThread.Post(Tick);
        }

        public static void Stop()
        {
            _timer?.Stop();
            _timer = null;
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            _visible = false;
            FreeSampler();
        }

        private static void Tick()
        {
            try
            {
                var s = ScreenBrightnessService.GetCrosshairSettings();
                if (!s.FeatureActive)
                {
                    Hide();
                    return;
                }

                var fg = GetForegroundWindow();
                string? exe = null;
                if (fg != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(fg, out uint pid);
                    if (pid != _lastPid)
                    {
                        _lastPid = pid;
                        _lastExe = pid == OwnPid ? null : QueryExe(pid);
                    }
                    exe = _lastExe;
                }

                if (exe != null && GamingCrosshair.IsAddCandidate(exe) &&
                    !string.Equals(exe, LastGameCandidate, StringComparison.OrdinalIgnoreCase))
                {
                    LastGameCandidate = exe;
                    CandidateChanged?.Invoke();
                }

                bool game = GamingCrosshair.IsListedGame(exe, s.Games);
                if (!GamingCrosshair.ShouldShow(true, s.Enabled, s.OnlyInGames, game))
                {
                    Hide();
                    return;
                }

                var (cx, cy, monitor) = TargetCentre(fg, game);
                uint dpiX = 96;
                if (monitor != IntPtr.Zero) GetDpiForMonitor(monitor, 0, out dpiX, out _);
                int scale = GamingCrosshair.ScaleForDpi(dpiX);

                uint color = s.Color;
                if (s.AutoContrast)
                {
                    if (_contrast == null || _contrastBase != s.Color)
                    {
                        _contrast = new GamingCrosshair.ContrastState(s.Color);
                        _contrastBase = s.Color;
                    }
                    if (TrySampleBackground(cx, cy, scale, out uint background))
                    {
                        color = GamingCrosshair.PickContrastColor(background, _contrast);
                    }
                    else
                    {
                        color = _contrast.Current;
                    }
                }
                else
                {
                    _contrast = null;
                    FreeSampler();
                }

                ShowAt(s.Style, color, scale, cx, cy, fg);
            }
            catch (Exception ex)
            {
                Program.LogDebug("[Crosshair] tick failed: " + ex.Message);
            }
        }

        private static string? QueryExe(uint pid)
        {
            var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                char* buffer = stackalloc char[1024];
                uint size = 1024;
                return QueryFullProcessImageNameW(h, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        /// <summary>
        /// Centre of the foreground window's client area when it is a listed game or covers its whole monitor
        /// (borderless / fullscreen); otherwise the centre of the main monitor.
        /// </summary>
        private static (int X, int Y, IntPtr Monitor) TargetCentre(IntPtr fg, bool game)
        {
            if (fg != IntPtr.Zero)
            {
                var mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
                var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
                if (mon != IntPtr.Zero && GetMonitorInfoW(mon, ref mi) && GetWindowRect(fg, out var wr))
                {
                    bool coversMonitor = wr.Left <= mi.rcMonitor.Left && wr.Top <= mi.rcMonitor.Top &&
                                         wr.Right >= mi.rcMonitor.Right && wr.Bottom >= mi.rcMonitor.Bottom;
                    if ((game || coversMonitor) && GetClientRect(fg, out var cr) && cr.Right > 0 && cr.Bottom > 0)
                    {
                        var origin = new POINT();
                        if (ClientToScreen(fg, ref origin))
                        {
                            return (origin.X + cr.Right / 2, origin.Y + cr.Bottom / 2, mon);
                        }
                    }
                }
            }

            var primary = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
            var pmi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (primary != IntPtr.Zero && GetMonitorInfoW(primary, ref pmi))
            {
                return ((pmi.rcMonitor.Left + pmi.rcMonitor.Right) / 2, (pmi.rcMonitor.Top + pmi.rcMonitor.Bottom) / 2, primary);
            }
            return (0, 0, IntPtr.Zero);
        }

        private static void ShowAt(CrosshairStyle style, uint color, int scale, int cx, int cy, IntPtr fg)
        {
            if (_hwnd == IntPtr.Zero)
            {
                _hwnd = CreateWindowExW(
                    WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                    "Static", "KeyPulse crosshair", WS_POPUP, 0, 0, 1, 1,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                {
                    Program.LogDebug("[Crosshair] could not create the overlay window, error " + Marshal.GetLastWin32Error());
                    return;
                }
                _renderedKey = default;
                _renderedSize = 0;
            }

            var key = (style, color, scale);
            bool redraw = _renderedSize == 0 || key != _renderedKey;
            if (redraw)
            {
                var bmp = GamingCrosshair.Render(style, color, scale);
                _renderedSize = bmp.Size;
                _renderedCentreOffset = (bmp.Size / scale / 2) * scale;
                _renderedKey = key;
                _position = (cx - _renderedCentreOffset, cy - _renderedCentreOffset);
                Blit(bmp, _position.X, _position.Y);
            }
            else
            {
                var pos = (cx - _renderedCentreOffset, cy - _renderedCentreOffset);
                if (pos != _position)
                {
                    _position = pos;
                    SetWindowPos(_hwnd, HWND_TOPMOST, pos.Item1, pos.Item2, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }

            if (!_visible)
            {
                ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                _visible = true;
            }
            else if (fg != _lastForeground)
            {
                // Re-assert the top position only when the foreground window changed (never in a loop).
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            _lastForeground = fg;
        }

        private static void Hide()
        {
            if (_visible && _hwnd != IntPtr.Zero)
            {
                ShowWindow(_hwnd, SW_HIDE);
            }
            _visible = false;
            _lastForeground = IntPtr.Zero;
        }

        private static void Blit(CrosshairBitmap bmp, int x, int y)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = bmp.Size,
                biHeight = -bmp.Size, // top-down
                biPlanes = 1,
                biBitCount = 32
            };
            IntPtr dib = CreateDIBSection(screen, ref bi, 0, out IntPtr bits, IntPtr.Zero, 0);
            try
            {
                if (dib == IntPtr.Zero) return;
                fixed (uint* src = bmp.Pixels)
                {
                    Buffer.MemoryCopy(src, (void*)bits, (long)bmp.Pixels.Length * 4, (long)bmp.Pixels.Length * 4);
                }
                IntPtr old = SelectObject(mem, dib);
                var pos = new POINT { X = x, Y = y };
                var size = new SIZE { cx = bmp.Size, cy = bmp.Size };
                var srcPt = new POINT();
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                if (!UpdateLayeredWindow(_hwnd, screen, ref pos, ref size, mem, ref srcPt, 0, ref blend, ULW_ALPHA))
                {
                    Program.LogDebug("[Crosshair] UpdateLayeredWindow failed, error " + Marshal.GetLastWin32Error());
                }
                SelectObject(mem, old);
            }
            finally
            {
                if (dib != IntPtr.Zero) DeleteObject(dib);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        // ---- Automatic contrast sampling (GDI copy of a small square around the centre) -----------------

        private static IntPtr _sampleDc;
        private static IntPtr _sampleDib;
        private static IntPtr _sampleOld;
        private static IntPtr _sampleBits;
        private static int _sampleSize;

        private static bool TrySampleBackground(int cx, int cy, int scale, out uint background)
        {
            background = 0;
            int half = Math.Min(SampleHalfSizeAtScale1 * scale, 96);
            int size = half * 2;
            if (_sampleSize != size) FreeSampler();

            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                if (_sampleDc == IntPtr.Zero)
                {
                    _sampleDc = CreateCompatibleDC(screen);
                    var bi = new BITMAPINFOHEADER
                    {
                        biSize = (uint)sizeof(BITMAPINFOHEADER),
                        biWidth = size,
                        biHeight = -size,
                        biPlanes = 1,
                        biBitCount = 32
                    };
                    _sampleDib = CreateDIBSection(screen, ref bi, 0, out _sampleBits, IntPtr.Zero, 0);
                    if (_sampleDib == IntPtr.Zero) { FreeSampler(); return false; }
                    _sampleOld = SelectObject(_sampleDc, _sampleDib);
                    _sampleSize = size;
                }

                // SRCCOPY without CAPTUREBLT: layered windows (the crosshair) are not copied.
                if (!BitBlt(_sampleDc, 0, 0, size, size, screen, cx - half, cy - half, SRCCOPY)) return false;
                GdiFlush();
                var pixels = new ReadOnlySpan<uint>((void*)_sampleBits, size * size);
                int exclude = (_renderedSize > 0 ? _renderedSize / 2 : 8 * scale) + scale;
                background = GamingCrosshair.DominantColor(pixels, size, size, exclude);
                return true;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private static void FreeSampler()
        {
            if (_sampleDc != IntPtr.Zero)
            {
                if (_sampleOld != IntPtr.Zero) SelectObject(_sampleDc, _sampleOld);
                DeleteDC(_sampleDc);
            }
            if (_sampleDib != IntPtr.Zero) DeleteObject(_sampleDib);
            _sampleDc = _sampleDib = _sampleOld = _sampleBits = IntPtr.Zero;
            _sampleSize = 0;
        }

        // ---- Win32 --------------------------------------------------------------------------------------

        private const uint WS_POPUP = 0x80000000;
        private const uint WS_EX_LAYERED = 0x00080000;
        private const uint WS_EX_TRANSPARENT = 0x00000020;
        private const uint WS_EX_TOPMOST = 0x00000008;
        private const uint WS_EX_TOOLWINDOW = 0x00000080;
        private const uint WS_EX_NOACTIVATE = 0x08000000;
        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;
        private static readonly IntPtr HWND_TOPMOST = new(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint ULW_ALPHA = 0x00000002;
        private const uint MONITOR_DEFAULTTOPRIMARY = 1;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx; public int cy; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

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

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint flags);

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO info);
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

        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, char* buffer, ref uint size);

        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
