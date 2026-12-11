using System;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace KeyPulse
{
    /// <summary>
    /// Shows the Gaming Mode crosshair as a separate, click-through, never-focused, always-on-top layered
    /// window owned by KeyPulse. It never touches the game: no injection, no hooks, no reading of game
    /// memory. A 250 ms UI-thread timer decides visibility (crosshair on, listed game in
    /// front) and places the crosshair. With automatic contrast on, <see cref="CrosshairColorSampler"/> picks
    /// the colour on a background thread; this class only draws the colours it reports, on the UI thread.
    /// After a settings change <see cref="Preview"/> shows the crosshair for a few seconds even without a game.
    /// Native work only happens when something changed; nothing runs in tests.
    /// </summary>
    public static unsafe class GamingCrosshairOverlay
    {
        private const int TickMs = 250;

        private static DispatcherTimer? _timer;
        private static IntPtr _hwnd;
        private static bool _visible;
        private static bool _stopped;
        private static bool _shownNormally;
        private static (CrosshairStyle Style, bool TwoTone, double Unit, int DotSize, int Thickness, int Gap, bool Outline) _maskKey;
        private static CrosshairMask? _mask;
        private static (CrosshairColors Colors, int Opacity, byte Alpha) _drawn;
        private static byte _alpha = 255;
        private static (int X, int Y) _position = (int.MinValue, int.MinValue);
        private static IntPtr _lastForeground;
        private static uint _lastPid;
        private static string? _lastExe;
        private static CrosshairColorSampler? _sampler;
        private static CrosshairColors _autoColors;
        private static CrosshairColors _autoBase;
        private static Tuple<CrosshairColorSampler, CrosshairColors>? _reported;
        private static int _framePosted;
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
            ScreenBrightnessService.CrosshairPreviewRequested += show => Dispatcher.UIThread.Post(() =>
            {
                if (show) Preview();
                else EndPreview();
            });
        }

        // ---- Preview ---------------------------------------------------------------------------------------

        private static readonly DispatcherTimer PreviewTimer = CreatePreviewTimer();
        private static long _previewStart;
        private static bool _previewing;
        private static ScreenBrightnessService.CrosshairSettings? _live;

        private static DispatcherTimer CreatePreviewTimer()
        {
            var t = new DispatcherTimer(DispatcherPriority.Render);
            t.Tick += (_, _) => PreviewStep();
            return t;
        }

        private static double PreviewElapsedMs => System.Diagnostics.Stopwatch.GetElapsedTime(_previewStart).TotalMilliseconds;

        /// <summary>
        /// Shows the real crosshair at its real place for 5 seconds and fades it out until second 7, also while
        /// it would normally be hidden (no game in front). Called after every change of a crosshair setting; each
        /// call starts over. A crosshair that is visible anyway just stays. <paramref name="live"/>: a look that
        /// is not saved yet (a slider being dragged), used until the next call. UI thread only.
        /// </summary>
        public static void Preview(ScreenBrightnessService.CrosshairSettings? live = null)
        {
            if (_timer == null || _stopped) return;
            _live = live;
            _previewing = true;
            _previewStart = System.Diagnostics.Stopwatch.GetTimestamp();
            Tick();
            PreviewTimer.Stop();
            PreviewTimer.Interval = TimeSpan.FromMilliseconds(GamingCrosshair.PreviewSolidMs);
            PreviewTimer.Start();
        }

        private static void EndPreview()
        {
            PreviewTimer.Stop();
            _previewing = false;
            _live = null;
            if (!_stopped) Tick();
        }

        private static void PreviewStep()
        {
            if (!_previewing || _stopped) { PreviewTimer.Stop(); return; }
            PreviewTimer.Interval = TimeSpan.FromMilliseconds(16);
            byte alpha = GamingCrosshair.PreviewAlpha(PreviewElapsedMs);
            if (alpha == 0) { EndPreview(); return; }
            // 255 while the crosshair is visible anyway (see Tick): nothing to fade then.
            if (_alpha == 255 && _shownNormally) return;
            _alpha = alpha;
            if (_visible && _mask != null && _hwnd != IntPtr.Zero) Draw(_drawn.Colors, _drawn.Opacity);
        }

        public static void Stop()
        {
            _timer?.Stop();
            _timer = null;
            _stopped = true;
            PreviewTimer.Stop();
            StopSampler();
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            _visible = false;
            _mask = null;
            FreeBlit();
        }

        private static void Tick()
        {
            if (_stopped) return; // a settings change queued before Stop must not create the window again
            try
            {
                var s = _live ?? ScreenBrightnessService.GetCrosshairSettings();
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
                _shownNormally = GamingCrosshair.ShouldShow(true, s.Enabled, s.OnlyInGames, game);
                _alpha = _shownNormally ? (byte)255 : _previewing ? GamingCrosshair.PreviewAlpha(PreviewElapsedMs) : (byte)0;
                if (_alpha == 0)
                {
                    Hide();
                    return;
                }

                CheckExclusiveFullscreen(exe);

                var (cx, cy, screenHeight) = TargetCentre(fg, game, s.Position);
                // Size follows the monitor's resolution (not Windows scaling): same share of the screen at 1080p, 1440p, 4K or 8K.
                double unit = GamingCrosshair.UnitFor(screenHeight, s.Size);

                if (!s.AutoContrast)
                {
                    StopSampler();
                    _autoBase = default;
                }
                else if (_autoBase != s.Colors)
                {
                    StopSampler();
                    _autoBase = _autoColors = s.Colors;
                }

                ShowAt(s, s.AutoContrast ? _autoColors : s.Colors, unit, cx, cy, fg);
                if (s.AutoContrast) RunSampler(s.Colors, screenHeight);
            }
            catch (Exception ex)
            {
                Program.LogDebug("[Crosshair] tick failed: " + ex.Message);
            }
        }

        // ---- Automatic contrast (the choosing happens on the sampler's own thread) ----------------------

        private static void RunSampler(CrosshairColors chosen, int screenHeight)
        {
            if (!_visible || _mask == null) return;
            var sampler = _sampler ?? new CrosshairColorSampler(chosen, _autoColors, OnColorsReported);
            sampler.SetTarget(_position.X, _position.Y, _mask, ContrastRegion.MarginFor(screenHeight));
            if (_sampler != null) return;
            sampler.Start();
            _sampler = sampler;
        }

        private static void StopSampler()
        {
            _sampler?.Stop();
            _sampler = null;
        }

        /// <summary>Sampler thread. At most one draw is queued: a busy UI thread skips fade steps instead of piling them up.</summary>
        private static void OnColorsReported(CrosshairColorSampler sampler, CrosshairColors colors)
        {
            System.Threading.Volatile.Write(ref _reported, Tuple.Create(sampler, colors));
            if (System.Threading.Interlocked.Exchange(ref _framePosted, 1) == 0)
            {
                Dispatcher.UIThread.Post(DrawReported, DispatcherPriority.Render);
            }
        }

        private static void DrawReported()
        {
            System.Threading.Interlocked.Exchange(ref _framePosted, 0);
            try
            {
                var report = System.Threading.Volatile.Read(ref _reported);
                // A sampler that was stopped or replaced may still report once: ignored.
                if (report == null || _sampler == null || !ReferenceEquals(report.Item1, _sampler)) return;
                _autoColors = report.Item2;
                if (_visible && _mask != null && _hwnd != IntPtr.Zero) Draw(_autoColors, _drawn.Opacity);
            }
            catch (Exception ex)
            {
                Program.LogDebug("[Crosshair] colour change failed: " + ex.Message);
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
        /// Always on the main (primary) screen: its centre, or with position "Game" the centre of the game's
        /// client area when that area lies completely on the main screen (<see cref="GamingCrosshair.ChooseCentre"/>).
        /// The old code centred on any window covering "its" monitor, so the desktop or a window stretched over
        /// two or three screens put the crosshair on the seam between them. Also returns the main screen's height.
        /// </summary>
        private static (int X, int Y, int ScreenHeight) TargetCentre(IntPtr fg, bool game, string position)
        {
            var primaryMon = MonitorFromPoint(new POINT(), MONITOR_DEFAULTTOPRIMARY);
            var pmi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (primaryMon == IntPtr.Zero || !GetMonitorInfoW(primaryMon, ref pmi)) return (0, 0, 0);
            var primary = new GamingCrosshair.PixelRect(pmi.rcMonitor.Left, pmi.rcMonitor.Top, pmi.rcMonitor.Right, pmi.rcMonitor.Bottom);

            GamingCrosshair.PixelRect? client = null;
            if (fg != IntPtr.Zero && GamingCrosshair.ParsePosition(position) == GamingCrosshair.PositionGame &&
                GetWindowRect(fg, out var wr))
            {
                bool coversPrimary = wr.Left <= primary.Left && wr.Top <= primary.Top && wr.Right >= primary.Right && wr.Bottom >= primary.Bottom;
                if ((game || coversPrimary) && GetClientRect(fg, out var cr) && cr.Right > 0 && cr.Bottom > 0)
                {
                    var origin = new POINT();
                    if (ClientToScreen(fg, ref origin))
                    {
                        client = new GamingCrosshair.PixelRect(origin.X, origin.Y, origin.X + cr.Right, origin.Y + cr.Bottom);
                    }
                }
            }

            var (x, y) = GamingCrosshair.ChooseCentre(primary, client, position);
            return (x, y, primary.Height);
        }

        // ---- Exclusive fullscreen ------------------------------------------------------------------------

        private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
        private static int _fullscreenTick;

        /// <summary>
        /// Program file name of the game last seen running in EXCLUSIVE fullscreen (Windows draws nothing on
        /// top of it, so the crosshair cannot show); null while none is. Shown in Crosshair settings and the tray.
        /// </summary>
        public static string? ExclusiveFullscreenGame { get; private set; }

        /// <summary>Raised on the UI thread when <see cref="ExclusiveFullscreenGame"/> changes.</summary>
        public static event Action? ExclusiveFullscreenChanged;

        /// <summary>
        /// Asks Windows (SHQueryUserNotificationState, about once a second) whether a Direct3D program runs in
        /// exclusive fullscreen. Borderless "windowed fullscreen" reports differently, so this only fires for
        /// the one mode no overlay can draw over.
        /// </summary>
        private static void CheckExclusiveFullscreen(string? exe)
        {
            if (++_fullscreenTick % 4 != 0) return;
            string? now = null;
            if (exe != null && SHQueryUserNotificationState(out int state) == 0 && state == QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                now = System.IO.Path.GetFileName(exe);
            }
            if (string.Equals(now, ExclusiveFullscreenGame, StringComparison.OrdinalIgnoreCase)) return;
            // The tip stays (so it can still be read after Alt+Tab) until that same game is seen in front
            // WITHOUT exclusive fullscreen, another game takes its place, or the user dismisses it.
            if (now == null && (exe == null ||
                !string.Equals(System.IO.Path.GetFileName(exe), ExclusiveFullscreenGame, StringComparison.OrdinalIgnoreCase))) return;
            ExclusiveFullscreenGame = now;
            if (now != null) Program.LogDebug("[Crosshair] " + now + " runs in exclusive fullscreen: the crosshair cannot be drawn over it.");
            ExclusiveFullscreenChanged?.Invoke();
        }

        /// <summary>Clears the exclusive-fullscreen tip (Crosshair settings > "Got it").</summary>
        public static void DismissExclusiveFullscreenTip()
        {
            if (ExclusiveFullscreenGame == null) return;
            ExclusiveFullscreenGame = null;
            ExclusiveFullscreenChanged?.Invoke();
        }

        private static int _topmostTick;

        private static void ShowAt(ScreenBrightnessService.CrosshairSettings s, CrosshairColors color, double unit, int cx, int cy, IntPtr fg)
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
                _mask = null;
            }

            var key = (s.Style, color.HasEdge, unit, s.DotSize, s.Thickness, s.Gap, s.Outline);
            bool reshaped = _mask == null || key != _maskKey;
            if (reshaped)
            {
                _mask = GamingCrosshair.BuildMask(s.Style, unit, color.HasEdge, s.DotSize, s.Thickness, s.Gap, s.Outline);
                _maskKey = key;
            }
            // The bitmap's centre point is Size / 2: a pixel centre (odd size) or a pixel corner (even size).
            var pos = (X: cx - _mask!.Size / 2, Y: cy - _mask.Size / 2);
            if (reshaped || _drawn != (color, s.Opacity, _alpha))
            {
                _position = pos;
                Draw(color, s.Opacity);
            }
            else if (pos != _position)
            {
                _position = pos;
                SetWindowPos(_hwnd, HWND_TOPMOST, pos.X, pos.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            }

            if (!_visible)
            {
                ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                _visible = true;
            }
            else if (fg != _lastForeground)
            {
                // Re-assert the top position when the foreground window changed.
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                _topmostTick = 0;
            }
            else if (fg != IntPtr.Zero && ++_topmostTick >= 4 && (GetWindowLongW(fg, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
            {
                // Fullscreen games often make themselves topmost after starting (or after a resolution change),
                // which hides the crosshair behind them. Once a second, only while such a window is in front,
                // put the crosshair back on top. One cheap z-order call, no redraw.
                _topmostTick = 0;
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            _lastForeground = fg;
        }

        private static void Hide()
        {
            StopSampler();
            if (_visible && _hwnd != IntPtr.Zero)
            {
                ShowWindow(_hwnd, SW_HIDE);
            }
            _visible = false;
            _lastForeground = IntPtr.Zero;
        }

        // ---- Drawing (the DC and bitmap are kept between draws, so a fade creates no GDI objects) -------

        private static IntPtr _blitDc;
        private static IntPtr _blitDib;
        private static IntPtr _blitOld;
        private static IntPtr _blitBits;
        private static int _blitSize;

        /// <summary>Draws the current shape in these colours at the current position.</summary>
        private static void Draw(CrosshairColors colors, int opacity)
        {
            int n = _mask!.Size;
            IntPtr screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return;
            try
            {
                if (_blitSize != n)
                {
                    FreeBlit();
                    _blitDc = CreateCompatibleDC(screen);
                    if (_blitDc == IntPtr.Zero) return;
                    var bi = new BITMAPINFOHEADER
                    {
                        biSize = (uint)sizeof(BITMAPINFOHEADER),
                        biWidth = n,
                        biHeight = -n, // top-down
                        biPlanes = 1,
                        biBitCount = 32
                    };
                    _blitDib = CreateDIBSection(screen, ref bi, 0, out _blitBits, IntPtr.Zero, 0);
                    if (_blitDib == IntPtr.Zero) { FreeBlit(); return; }
                    _blitOld = SelectObject(_blitDc, _blitDib);
                    _blitSize = n;
                }

                _mask.Compose(colors, opacity, new Span<uint>((void*)_blitBits, n * n));
                var pos = new POINT { X = _position.X, Y = _position.Y };
                var size = new SIZE { cx = n, cy = n };
                var srcPt = new POINT();
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = _alpha, AlphaFormat = 1 };
                if (UpdateLayeredWindow(_hwnd, screen, ref pos, ref size, _blitDc, ref srcPt, 0, ref blend, ULW_ALPHA))
                {
                    _drawn = (colors, opacity, _alpha);
                }
                else
                {
                    _drawn = default; // the next tick tries again
                    Program.LogDebug("[Crosshair] UpdateLayeredWindow failed, error " + Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private static void FreeBlit()
        {
            if (_blitDc != IntPtr.Zero)
            {
                if (_blitOld != IntPtr.Zero) SelectObject(_blitDc, _blitOld);
                DeleteDC(_blitDc);
            }
            if (_blitDib != IntPtr.Zero) DeleteObject(_blitDib);
            _blitDc = _blitDib = _blitOld = _blitBits = IntPtr.Zero;
            _blitSize = 0;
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
        private const int GWL_EXSTYLE = -20;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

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
        [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hWnd, int index);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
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

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, char* buffer, ref uint size);

        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
