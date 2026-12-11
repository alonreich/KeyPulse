using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace KeyPulse
{
    public static class HotkeyManager
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateWindowEx(
           uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
           int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
           IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern void PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        private const uint WM_HOTKEY = 0x0312;
        private const uint WM_QUIT = 0x0012;
        private const uint WM_USER = 0x0400;
        public const uint ModAlt = 0x0001;
        public const uint ModCtrl = 0x0002;
        public const uint ModShift = 0x0004;
        public const uint ModWin = 0x0008;
        private const uint ModNoRepeat = 0x4000;
        private static IntPtr _hWnd;
        public static IntPtr MessageWindowHandle => _hWnd;
        private static Thread? _thread;
        private static Dictionary<int, Action> _actions = new();
        private static int _currentId = 0;
        private static System.Collections.Concurrent.ConcurrentQueue<Action> _taskQueue = new();

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LSHIFT = 0xA0;
        private const int VK_RSHIFT = 0xA1;
        private const int VK_LCONTROL = 0xA2;
        private const int VK_RCONTROL = 0xA3;
        private const int VK_LMENU = 0xA4;
        private const int VK_RMENU = 0xA5;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        public static bool IsCaptureMode { get; set; } = false;

        /// <summary>Last Win32 error seen by a failed RegisterHotKey call.</summary>
        public static int LastRegisterError { get; private set; }


        /// <summary>
        /// Raised (hotkey thread) instead of running the action when one of KeyPulse's own registered shortcuts is
        /// pressed while a shortcut box is recording. Arguments: modifiers, virtual key.
        /// </summary>
        public static event Action<uint, uint>? HotkeyPressedDuringCapture;

        public static void EnableCaptureHook()
        {
            IsCaptureMode = true;
        }

        public static void DisableCaptureHook()
        {
            IsCaptureMode = false;
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static bool IsKeyDown(int vKey)
        {
            return (GetAsyncKeyState(vKey) & 0x8000) != 0;
        }

        private static bool IsCtrlVk(int vk)
        {
            return vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL;
        }

        private static bool IsAltVk(int vk)
        {
            return vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU;
        }

        private static bool IsShiftVk(int vk)
        {
            return vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT;
        }

        private static bool IsWinVk(int vk)
        {
            return vk == VK_LWIN || vk == VK_RWIN;
        }

        public static void GetModifierSnapshot(int currentVk, out bool ctrl, out bool alt, out bool shift, out bool win)
        {
            ctrl = IsKeyDown(VK_CONTROL) || IsKeyDown(VK_LCONTROL) || IsKeyDown(VK_RCONTROL)
                || IsCtrlVk(currentVk);
            alt = IsKeyDown(VK_MENU) || IsKeyDown(VK_LMENU) || IsKeyDown(VK_RMENU)
                || IsAltVk(currentVk);
            shift = IsKeyDown(VK_SHIFT) || IsKeyDown(VK_LSHIFT) || IsKeyDown(VK_RSHIFT)
                || IsShiftVk(currentVk);
            win = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN)
                || IsWinVk(currentVk);
        }


        public static void Start()
        {
            if (_thread != null) return;

            var tcs = new ManualResetEventSlim(false);
            _thread = new Thread(() =>
            {
                _hWnd = CreateWindowEx(0, "Static", "KeyPulseMessageWindow", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                InstallDisplayChangeListener(_hWnd);
                tcs.Set();

                int bRet;
                while ((bRet = GetMessage(out MSG msg, IntPtr.Zero, 0, 0)) != 0)
                {
                    if (bRet == -1)
                    {
                        Thread.Sleep(500);
                        continue;
                    }

                    if (msg.message == WM_HOTKEY)
                    {
                        int id = msg.wParam.ToInt32();
                        if (IsCaptureMode)
                        {
                            // A registered shortcut never reaches the focused box as a key press, so hand it over here
                            // (and do not run it: the user is choosing a key, not using it).
                            long keys = msg.lParam.ToInt64();
                            uint mods = (uint)(keys & 0xF), vk = (uint)((keys >> 16) & 0xFFFF);
                            try { HotkeyPressedDuringCapture?.Invoke(mods, vk); } catch { }
                        }
                        else if (_actions.TryGetValue(id, out var action))
                        {
                            ThreadPool.QueueUserWorkItem(_ =>
                            {
                                try { action(); } catch { }
                            });
                        }
                    }
                    else if (msg.message == WM_USER)
                    {
                        while (_taskQueue.TryDequeue(out var task))
                        {
                            try { task(); } catch { }
                        }
                    }
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                RemoveDisplayChangeListener(_hWnd);
                DestroyWindow(_hWnd);
                _hWnd = IntPtr.Zero;
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
            tcs.Wait();
            tcs.Dispose();
        }

        public static void Stop()
        {
            if (_hWnd != IntPtr.Zero)
            {
                PostMessage(_hWnd, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                _thread?.Join(2000);
                _thread = null;
            }
        }

        // WM_DISPLAYCHANGE and WM_POWERBROADCAST are SENT messages: Windows delivers them straight to
        // the window procedure and GetMessage never returns them. Checking msg.message in the loop
        // (the old approach) could never fire, so DDC bus recovery after monitor sleep never ran.
        // The "Static" window is therefore subclassed, and GUID_CONSOLE_DISPLAY_STATE is registered
        // so monitor off/on (not only system resume) is reported too.
        private const uint WM_DISPLAYCHANGE = 0x007E;
        private const uint WM_POWERBROADCAST = 0x0218;
        private const int PBT_APMRESUMESUSPEND = 0x0007;
        private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        private const int PBT_POWERSETTINGCHANGE = 0x8013;
        private const int GWLP_WNDPROC = -4;
        private const int DisplayRefreshDebounceMs = 750;
        private static Guid GuidConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

        [DllImport("user32.dll")]
        private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        private static IntPtr _originalWndProc;
        private static IntPtr _displayStateNotification;
        private static int? _lastConsoleDisplayState;
        private static Timer? _displayRefreshTimer;
        private static readonly object DisplayRefreshLock = new();

        /// <summary>Hook for tests: replaces the work done once a display event burst settles.</summary>
        internal static Action? DisplayRefreshOverrideForTesting;

        private static unsafe void InstallDisplayChangeListener(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                var proc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&SubclassWndProc;
                _originalWndProc = SetWindowLongPtr(hWnd, GWLP_WNDPROC, proc);
                if (_originalWndProc == IntPtr.Zero)
                {
                    Program.LogDebug($"[System] Could not subclass the message window (win32Err={Marshal.GetLastWin32Error()}); display change recovery is off.");
                    return;
                }

                _displayStateNotification = RegisterPowerSettingNotification(hWnd, ref GuidConsoleDisplayState, 0);
                if (_displayStateNotification == IntPtr.Zero)
                {
                    Program.LogDebug($"[System] RegisterPowerSettingNotification failed (win32Err={Marshal.GetLastWin32Error()}); only WM_DISPLAYCHANGE / resume will trigger recovery.");
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug("[System] Display change listener setup failed: " + ex.Message);
            }
        }

        private static void RemoveDisplayChangeListener(IntPtr hWnd)
        {
            try
            {
                if (_displayStateNotification != IntPtr.Zero) UnregisterPowerSettingNotification(_displayStateNotification);
                _displayStateNotification = IntPtr.Zero;
                if (_originalWndProc != IntPtr.Zero && hWnd != IntPtr.Zero) SetWindowLongPtr(hWnd, GWLP_WNDPROC, _originalWndProc);
                _originalWndProc = IntPtr.Zero;
                _lastConsoleDisplayState = null;
                lock (DisplayRefreshLock)
                {
                    _displayRefreshTimer?.Dispose();
                    _displayRefreshTimer = null;
                }
            }
            catch { }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
        private static IntPtr SubclassWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == WM_DISPLAYCHANGE || msg == WM_POWERBROADCAST)
                {
                    int? displayState = null;
                    if (msg == WM_POWERBROADCAST && wParam.ToInt64() == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
                    {
                        // POWERBROADCAST_SETTING: GUID (16 bytes), DWORD DataLength, then the data.
                        var setting = Marshal.PtrToStructure<Guid>(lParam);
                        if (setting == GuidConsoleDisplayState) displayState = Marshal.ReadInt32(lParam, 20);
                    }

                    var previous = _lastConsoleDisplayState;
                    if (displayState.HasValue) _lastConsoleDisplayState = displayState;
                    if (IsDisplayRefreshTrigger(msg, wParam, displayState, previous)) ScheduleDisplayRefresh();
                }
            }
            catch { }

            return CallWindowProc(_originalWndProc, hWnd, msg, wParam, lParam);
        }

        /// <summary>
        /// True for a display topology change, a resume from sleep, or a monitor turning back on
        /// (GUID_CONSOLE_DISPLAY_STATE: 0 = off, 1 = on, 2 = dimmed). Suspend and monitor-off are ignored.
        /// Windows reports the current display state once, immediately after registration; with no
        /// previous state that report is only a baseline, so startup does not trigger a bus refresh.
        /// </summary>
        internal static bool IsDisplayRefreshTrigger(uint msg, IntPtr wParam, int? displayState, int? previousDisplayState)
        {
            if (msg == WM_DISPLAYCHANGE) return true;
            if (msg != WM_POWERBROADCAST) return false;

            var pbt = wParam.ToInt64();
            if (pbt == PBT_APMRESUMEAUTOMATIC || pbt == PBT_APMRESUMESUSPEND) return true;
            return pbt == PBT_POWERSETTINGCHANGE && displayState == 1 && previousDisplayState.HasValue && previousDisplayState != 1;
        }

        /// <summary>Coalesces a burst of display/power events into one refresh after it settles.</summary>
        internal static void ScheduleDisplayRefresh()
        {
            lock (DisplayRefreshLock)
            {
                _displayRefreshTimer ??= new Timer(_ => RunDisplayRefresh(), null, Timeout.Infinite, Timeout.Infinite);
                _displayRefreshTimer.Change(DisplayRefreshDebounceMs, Timeout.Infinite);
            }
        }

        private static void RunDisplayRefresh()
        {
            try
            {
                if (DisplayRefreshOverrideForTesting != null)
                {
                    DisplayRefreshOverrideForTesting();
                    return;
                }

                Program.LogDebug("[System] Display change / resume / monitor-on detected. Refreshing monitors & DDC bus.");
                ScreenBrightnessService.OnDisplayChangedOrWoken();
                DesktopOrganizerService.HandleDisplayChangeDebounced();
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[System] Error handling display change: {ex.Message}");
            }
        }

        private const int WorkPending = 0;
        private const int WorkRunning = 1;
        private const int WorkCancelled = 2;
        private const int WorkCompleted = 3;
        private const int WorkAbandoned = 4;

        /// <summary>Hook for tests: overrides the 5,000 ms RunOnThread wait.</summary>
        public static int RunOnThreadTimeoutMs = 5000;

        /// <summary>Test seam exposing the cancellable queue; not used by application code.</summary>
        public static bool RunOnThreadForTesting(Action action, Action? onAbandoned = null) => RunOnThread(action, onAbandoned);

        private static bool RunOnThread(Action action) => RunOnThread(action, null);

        /// <summary>
        /// Runs <paramref name="action"/> on the hotkey thread. The queued item carries an atomic state:
        /// a caller that times out while the item is still Pending cancels it, so the action never runs;
        /// a caller that times out while it is Running abandons it, and the thread runs
        /// <paramref name="onAbandoned"/> to roll back whatever the action did. Either way a timed-out
        /// (false) call leaves no side effect behind.
        /// </summary>
        private static bool RunOnThread(Action action, Action? onAbandoned)
        {
            if (_hWnd == IntPtr.Zero)
            {
                Program.LogDebug("HotkeyManager.RunOnThread called before the message window existed.");
                return false;
            }

            if (Thread.CurrentThread == _thread)
            {
                action();
                return true;
            }

            var signal = new ManualResetEventSlim(false);
            var state = WorkPending;

            _taskQueue.Enqueue(() =>
            {
                try
                {
                    if (Interlocked.CompareExchange(ref state, WorkRunning, WorkPending) != WorkPending)
                        return;

                    try { action(); }
                    finally
                    {
                        if (Interlocked.CompareExchange(ref state, WorkCompleted, WorkRunning) == WorkAbandoned)
                        {
                            try { onAbandoned?.Invoke(); }
                            catch (Exception ex) { Program.LogDebug($"HotkeyManager.RunOnThread rollback failed: {ex.Message}"); }
                        }
                    }
                }
                finally
                {
                    signal.Set();
                }
            });

            PostMessage(_hWnd, WM_USER, IntPtr.Zero, IntPtr.Zero);

            if (signal.Wait(RunOnThreadTimeoutMs))
            {
                return Volatile.Read(ref state) == WorkCompleted;
            }

            var prior = Interlocked.CompareExchange(ref state, WorkCancelled, WorkPending);
            if (prior == WorkRunning)
                prior = Interlocked.CompareExchange(ref state, WorkAbandoned, WorkRunning);

            if (prior == WorkCompleted)
                return true;

            Program.LogDebug(prior == WorkPending
                ? "HotkeyManager.RunOnThread timed out; queued work cancelled before execution."
                : "HotkeyManager.RunOnThread timed out mid-execution; work will be rolled back.");
            return false;
        }
        private static Dictionary<int, (uint modifiers, uint vk)> _activeCombos = new();

        /// <summary>What each registered KeyPulse shortcut is for, readable from any thread.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (uint Modifiers, uint Vk, string Owner)> _owners = new();

        /// <summary>The KeyPulse shortcut that holds this combination right now, or null when KeyPulse does not own it.</summary>
        public static string? DescribeOwnerInKeyPulse(string combo)
        {
            if (!ParseCombo(combo, out uint modifiers, out uint vk)) return null;
            foreach (var o in _owners.Values)
            {
                if (o.Modifiers == modifiers && o.Vk == vk) return o.Owner;
            }
            return null;
        }

        /// <summary>
        /// Releases every hotkey. Used at shutdown only. Do NOT call this to apply an edit: ISSUE_5
        /// was exactly that - every add, edit, toggle and 30-second retry unregistered the user's
        /// whole set and re-registered it, leaving a window in which no shortcut worked at all.
        /// Use Unregister(id) / Register(...) for individual rows instead.
        /// </summary>
        public static void Clear()
        {
            RunOnThread(() => {
                foreach (var id in _actions.Keys)
                {
                    UnregisterHotKey(_hWnd, id);
                }
                _actions.Clear();
                _activeCombos.Clear();
                _owners.Clear();
            });
        }

        /// <summary>Releases a single hotkey previously handed out by Register.</summary>
        public static void Unregister(int hotkeyId)
        {
            if (hotkeyId <= 0) return;

            RunOnThread(() =>
            {
                if (!_actions.ContainsKey(hotkeyId) && !_activeCombos.ContainsKey(hotkeyId)) return;
                UnregisterHotKey(_hWnd, hotkeyId);
                _actions.Remove(hotkeyId);
                _activeCombos.Remove(hotkeyId);
                _owners.TryRemove(hotkeyId, out _);
            });
        }

        public static bool Probe(string combo)
        {
            if (!ParseCombo(combo, out uint modifiers, out uint vk)) return false;

            bool success = false;
            var completed = RunOnThread(() => {
                foreach (var active in _activeCombos.Values)
                {
                    if (active.modifiers == modifiers && active.vk == vk)
                    {
                        success = true;
                        return;
                    }
                }

                success = TestComboAvailableOnHotkeyThread(modifiers, vk);
            });

            return completed && success;
        }

        private const int ProbeHotkeyId = 99999;

        /// <summary>Must only be called on the hotkey message thread.</summary>
        private static bool TestComboAvailableOnHotkeyThread(uint modifiers, uint vk)
        {
            if (RegisterHotKey(_hWnd, ProbeHotkeyId, modifiers | ModNoRepeat, vk))
            {
                UnregisterHotKey(_hWnd, ProbeHotkeyId);
                return true;
            }

            return false;
        }

        /// <summary>
        /// ISSUE_20: when a combination is taken, offer the nearest free alternative instead of a
        /// dead-end "Conflict" message.
        /// </summary>
        public static string? SuggestAlternative(string combo)
        {
            if (!ParseCombo(combo, out uint modifiers, out uint vk)) return null;

            uint[] extras = { ModShift, ModCtrl, ModAlt, ModWin };
            string? suggestion = null;

            RunOnThread(() =>
            {
                foreach (var extra in extras)
                {
                    if ((modifiers & extra) != 0) continue;
                    var candidate = modifiers | extra;
                    if (IsComboOwnedByUs(candidate, vk)) continue;
                    if (TestComboAvailableOnHotkeyThread(candidate, vk))
                    {
                        suggestion = DescribeCombo(candidate, vk);
                        return;
                    }
                }

                foreach (var first in extras)
                {
                    if ((modifiers & first) != 0) continue;
                    foreach (var second in extras)
                    {
                        if (second == first) continue;
                        if ((modifiers & second) != 0) continue;
                        var candidate = modifiers | first | second;
                        if (IsComboOwnedByUs(candidate, vk)) continue;
                        if (TestComboAvailableOnHotkeyThread(candidate, vk))
                        {
                            suggestion = DescribeCombo(candidate, vk);
                            return;
                        }
                    }
                }
            });

            return suggestion;
        }

        private static bool IsComboOwnedByUs(uint modifiers, uint vk)
        {
            foreach (var active in _activeCombos.Values)
            {
                if (active.modifiers == modifiers && active.vk == vk) return true;
            }
            return false;
        }

        private static readonly Dictionary<uint, string> FriendlyKeyNames = new()
        {
            [0x6A] = "Num *", [0x6B] = "Num +", [0x6C] = "Num Enter", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
            [0x60] = "Num 0", [0x61] = "Num 1", [0x62] = "Num 2", [0x63] = "Num 3", [0x64] = "Num 4",
            [0x65] = "Num 5", [0x66] = "Num 6", [0x67] = "Num 7", [0x68] = "Num 8", [0x69] = "Num 9",
            [0xBB] = "=", [0xBD] = "-", [0xBC] = ",", [0xBE] = ".", [0xBF] = "/", [0xBA] = ";", [0xDE] = "'",
            [0xDB] = "[", [0xDD] = "]", [0xDC] = "\\", [0xC0] = "`", [0x2E] = "Del", [0x22] = "PgDn", [0x21] = "PgUp"
        };

        /// <summary>Human-friendly text for a comma-separated combo list, e.g. "Ctrl+Alt+Num *, Ctrl+Alt+=".</summary>
        public static string DescribeComboList(string? combos)
        {
            if (string.IsNullOrWhiteSpace(combos)) return string.Empty;
            var parts = new List<string>();
            foreach (var raw in combos.Split(','))
            {
                var combo = raw.Trim();
                if (combo.Length == 0) continue;
                if (!ParseCombo(combo, out var mods, out var vk)) { parts.Add(combo); continue; }
                var words = new List<string>();
                if ((mods & ModCtrl) != 0) words.Add("Ctrl");
                if ((mods & ModAlt) != 0) words.Add("Alt");
                if ((mods & ModShift) != 0) words.Add("Shift");
                if ((mods & ModWin) != 0) words.Add("Win");
                words.Add(FriendlyKeyNames.TryGetValue(vk, out var friendly) ? friendly : VirtualKeyToName(vk));
                parts.Add(string.Join("+", words));
            }
            return string.Join(", ", parts);
        }

        public static string DescribeCombo(uint modifiers, uint vk)
        {
            var parts = new List<string>();
            if ((modifiers & ModCtrl) != 0) parts.Add("Ctrl");
            if ((modifiers & ModAlt) != 0) parts.Add("Alt");
            if ((modifiers & ModShift) != 0) parts.Add("Shift");
            if ((modifiers & ModWin) != 0) parts.Add("Win");
            parts.Add(VirtualKeyToName(vk));
            return string.Join("+", parts);
        }


        private static readonly (uint Vk, string Name)[] CanonicalKeyNames =
        {
            (0x0D, "Enter"), (0x20, "Space"), (0x1B, "Escape"), (0x09, "Tab"), (0x08, "Back"),
            (0x2E, "Delete"), (0x2D, "Insert"), (0x24, "Home"), (0x23, "End"),
            (0x21, "PageUp"), (0x22, "PageDown"),
            (0x26, "Up"), (0x28, "Down"), (0x25, "Left"), (0x27, "Right"),
            (0x14, "CapsLock"), (0x90, "NumLock"), (0x91, "ScrollLock"),
            (0x2C, "PrintScreen"), (0x13, "Pause"), (0x5D, "Apps"),

            (0x70, "F1"), (0x71, "F2"), (0x72, "F3"), (0x73, "F4"), (0x74, "F5"), (0x75, "F6"),
            (0x76, "F7"), (0x77, "F8"), (0x78, "F9"), (0x79, "F10"), (0x7A, "F11"), (0x7B, "F12"),
            (0x7C, "F13"), (0x7D, "F14"), (0x7E, "F15"), (0x7F, "F16"), (0x80, "F17"), (0x81, "F18"),
            (0x82, "F19"), (0x83, "F20"), (0x84, "F21"), (0x85, "F22"), (0x86, "F23"), (0x87, "F24"),

            (0x60, "NumPad0"), (0x61, "NumPad1"), (0x62, "NumPad2"), (0x63, "NumPad3"),
            (0x64, "NumPad4"), (0x65, "NumPad5"), (0x66, "NumPad6"), (0x67, "NumPad7"),
            (0x68, "NumPad8"), (0x69, "NumPad9"),
            (0x6A, "NumPadMultiply"), (0x6B, "NumPadAdd"), (0x6C, "NumPadSeparator"),
            (0x6D, "NumPadSubtract"), (0x6E, "NumPadDecimal"), (0x6F, "NumPadDivide"),

            (0xBA, "OemSemicolon"), (0xBB, "OemPlus"), (0xBC, "OemComma"), (0xBD, "OemMinus"),
            (0xBE, "OemPeriod"), (0xBF, "OemQuestion"), (0xC0, "OemTilde"),
            (0xDB, "OemOpenBrackets"), (0xDC, "OemPipe"), (0xDD, "OemCloseBrackets"),
            (0xDE, "OemQuotes"), (0xDF, "Oem8"), (0xE2, "OemBackslash"),

            (0xB0, "MediaNextTrack"), (0xB1, "MediaPreviousTrack"), (0xB2, "MediaStop"),
            (0xB3, "MediaPlayPause"),
            (0xAD, "VolumeMute"), (0xAE, "VolumeDown"), (0xAF, "VolumeUp"),

            (0xA6, "BrowserBack"), (0xA7, "BrowserForward"), (0xA8, "BrowserRefresh"),
            (0xA9, "BrowserStop"), (0xAA, "BrowserSearch"), (0xAB, "BrowserFavorites"),
            (0xAC, "BrowserHome")
        };

        /// <summary>Spellings accepted on input but never produced on output.</summary>
        private static readonly (string Alias, uint Vk)[] KeyNameAliases =
        {
            ("return", 0x0D), ("spacebar", 0x20), ("esc", 0x1B), ("backspace", 0x08),
            ("del", 0x2E), ("ins", 0x2D), ("pgup", 0x21), ("pgdn", 0x22), ("prtsc", 0x2C),
            ("menu", 0x5D), ("contextmenu", 0x5D), ("capital", 0x14), ("snapshot", 0x2C),

            ("plus", 0xBB), ("+", 0xBB), ("=", 0xBB), ("equals", 0xBB), ("oemquotes", 0xDE),
            ("minus", 0xBD), ("-", 0xBD), ("oemminus", 0xBD),
            ("oem3", 0xC0), ("oem1", 0xBA), ("oem2", 0xBF), ("oem4", 0xDB), ("oem5", 0xDC),
            ("oem6", 0xDD), ("oem7", 0xDE), ("oem102", 0xE2),

            ("add", 0x6B), ("numpadplus", 0x6B), ("numpadadd", 0x6B),
            ("subtract", 0x6D), ("numpadminus", 0x6D), ("numpadsubtract", 0x6D),
            ("multiply", 0x6A), ("numpadmultiply", 0x6A),
            ("divide", 0x6F), ("numpaddivide", 0x6F),
            ("decimal", 0x6E), ("numpaddecimal", 0x6E), ("separator", 0x6C),

            ("playpause", 0xB3), ("play", 0xB3), ("medianexttrack", 0xB0),
            ("mediaprevioustrack", 0xB1), ("mediastop", 0xB2)
        };

        private static readonly Dictionary<uint, string> VkToNameMap = BuildVkToNameMap();
        private static readonly Dictionary<string, uint> NameToVkMap = BuildNameToVkMap();

        private static Dictionary<uint, string> BuildVkToNameMap()
        {
            var map = new Dictionary<uint, string>();
            foreach (var (vk, name) in CanonicalKeyNames) map[vk] = name;
            return map;
        }

        private static Dictionary<string, uint> BuildNameToVkMap()
        {
            var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var (vk, name) in CanonicalKeyNames) map[name] = vk;
            foreach (var (alias, vk) in KeyNameAliases) map[alias] = vk;

            for (uint digit = 0; digit <= 9; digit++) map["D" + digit] = 0x30 + digit;
            return map;
        }

        /// <summary>Inverse of the name table used by ParseCombo, so round-tripping is stable.</summary>
        public static string VirtualKeyToName(uint vk)
        {
            if (VkToNameMap.TryGetValue(vk, out var name)) return name;

            if ((vk >= 'A' && vk <= 'Z') || (vk >= '0' && vk <= '9'))
            {
                return ((char)vk).ToString();
            }

            return "VK" + vk;
        }

        /// <summary>Resolves one non-modifier token to a virtual key, or 0 when unknown.</summary>
        public static uint NameToVirtualKey(string token)
        {
            var trimmed = (token ?? string.Empty).Trim();
            if (trimmed.Length == 0) return 0;

            if (NameToVkMap.TryGetValue(trimmed, out var mapped)) return mapped;

            if (trimmed.Length == 1)
            {
                var c = char.ToUpperInvariant(trimmed[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
            }

            if (trimmed.StartsWith("VK", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(trimmed.AsSpan(2), out var raw) && raw > 0 && raw <= 0xFF)
            {
                return raw;
            }

            return 0;
        }

        private static bool ParseCombo(string combo, out uint modifiers, out uint vk)
        {
            modifiers = 0;
            vk = 0;

            if (string.IsNullOrWhiteSpace(combo)) return false;

            var raw = combo.Split('+');
            var parts = new List<string>();
            for (var i = 0; i < raw.Length; i++)
            {
                var token = raw[i].Trim();
                if (token.Length > 0) { parts.Add(token); continue; }
                if (i > 0 && i == raw.Length - 1) parts.Add("+");
            }

            foreach (var p in parts)
            {
                var trim = p.ToLowerInvariant();
                if (trim == "ctrl" || trim == "control") modifiers |= ModCtrl;
                else if (trim == "alt") modifiers |= ModAlt;
                else if (trim == "shift") modifiers |= ModShift;
                else if (trim == "win" || trim == "windows" || trim == "meta") modifiers |= ModWin;
                else
                {
                    var resolved = NameToVirtualKey(p);
                    if (resolved != 0) vk = resolved;
                }
            }

            return vk != 0;
        }

        public static bool TryParseCombo(string combo, out uint modifiers, out uint vk)
        {
            return ParseCombo(combo, out modifiers, out vk);
        }

        public static bool IsTypingKeyWithoutModifier(string combo)
        {
            if (!ParseCombo(combo, out uint modifiers, out uint vk)) return false;
            return modifiers == 0 && IsTypingVirtualKey(vk);
        }

        public static bool IsTypingVirtualKey(uint vk)
        {
            return (vk >= 'A' && vk <= 'Z')
                || (vk >= '0' && vk <= '9')
                || vk == 0x20
                || (vk >= 0xBA && vk <= 0xC0)
                || (vk >= 0xDB && vk <= 0xDE);
        }

        public static bool Register(string combo, Action action) => Register(combo, action, out _);

        /// <summary>
        /// Takes out one hotkey and returns the id that owns it, so the caller can release exactly
        /// that one later without disturbing any other shortcut. ISSUE_5.
        /// </summary>
        public static bool Register(string combo, Action action, out int hotkeyId, string owner = "another KeyPulse shortcut")
        {
            hotkeyId = 0;
            if (!ParseCombo(combo, out uint modifiers, out uint vk)) return false;

            bool success = false;
            int lastError = 0;
            int assignedId = 0;

            var completed = RunOnThread(() => {
                var id = ++_currentId;
                if (RegisterHotKey(_hWnd, id, modifiers | ModNoRepeat, vk))
                {
                    _actions[id] = action;
                    _activeCombos[id] = (modifiers, vk);
                    _owners[id] = (modifiers, vk, owner);
                    assignedId = id;
                    success = true;
                }
                else
                {
                    lastError = Marshal.GetLastWin32Error();
                }
            }, () => {
                var id = assignedId;
                if (id != 0)
                {
                    UnregisterHotKey(_hWnd, id);
                    _actions.Remove(id);
                    _activeCombos.Remove(id);
                    _owners.TryRemove(id, out _);
                }
            });

            LastRegisterError = success ? 0 : lastError;

            if (success)
            {
                hotkeyId = assignedId;
                return true;
            }

            return completed && success;
        }
    }
}
