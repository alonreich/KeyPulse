using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KeyPulse
{
    public sealed class ScreenLiveState
    {
        public int SlotIndex { get; set; }
        public string HardwareId { get; set; } = string.Empty;
        public string DefaultSlotLabel => SlotIndex switch { 0 => "Screen A", 1 => "Screen B", _ => "Screen C" };
        public string Nickname { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;
        public int Brightness { get; set; } = 50;
        public int Contrast { get; set; } = 50;
        public bool LockRatio { get; set; } = false;
        public bool IsLinkedToNext { get; set; }
        public bool IsConnected { get; set; }
        public bool IsPrimary { get; set; }
        public bool IsInternalLcd { get; set; }
        public bool SupportsBrightness { get; set; }
        public bool SupportsContrast { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public PixelRect Bounds { get; set; }
    }

    public static partial class ScreenBrightnessService
    {
        public const int MaxScreens = 3;
        public const int MaxTrayQuickActions = 3;
        private const int VesaInterCommandDelayMs = DdcWriteSafety.CommandSpacingMs;
        private static readonly SemaphoreSlim BusLock = new(1, 1);
        private static void LogDdc(string message) => Program.LogDebug(message);
        private static string FormatWin32Error(int err) => new System.ComponentModel.Win32Exception(err).Message;

        public static void InvalidateConfigCache()
        {
            lock (ConfigLock)
            {
                _cachedConfig = null;
                _configReadOnly = false;
            }
        }

        private static string AppDataFolder => ConfigStore.ConfigDirectory;

        public static string ConfigFilePath => Path.Combine(AppDataFolder, "screen_brightness.json");
        public static string BackupConfigFilePath => Path.Combine(AppDataFolder, "screen_brightness.lkg.json");

        private static readonly object ConfigLock = new();
        private static ScreenBrightnessConfig? _cachedConfig;

        internal static bool? ForceActiveForTesting { get; set; }

        public static bool IsFeatureActive
        {
            get
            {
                if (ForceActiveForTesting.HasValue) return ForceActiveForTesting.Value;
                if (ConfigStore.IsTestExecutionEnvironment()) return true;
                lock (ConfigLock)
                {
                    return GetLiveConfigLocked().IsFeatureActive;
                }
            }
        }

        private static readonly object CycleLock = new();
        private static readonly SemaphoreSlim HardwareWriteGate = new(1, 1);
        private const int BusLockTimeoutMs = 5000;
        private static CancellationTokenSource? _cycleCts;
        private static bool _hasStartedCycleInSession;
        private static DateTime _lastCycleRequestUtc = DateTime.MinValue;

        private sealed class ScreenWriteThrottle
        {
            public readonly object Sync = new();
            public int PendingBrightness = -1;
            public int PendingContrast = -1;
            public int LastWrittenBrightness = -1;
            public int LastWrittenContrast = -1;
            public DateTime LastWriteUtc = DateTime.MinValue;
            public DateTime LastRequestUtc = DateTime.MinValue;
            public DateTime FirstPendingUtc = DateTime.MinValue;
            public bool FlushScheduled;
            public int ConsecutiveFailures;
        }

        private static readonly ConcurrentDictionary<int, ScreenWriteThrottle> Throttles = new();

        /// <summary>
        /// Test seam: replaces the physical write inside <see cref="WriteSingleScreenHardwareWithRetryAsync"/>
        /// (slot, brightness, contrast, writeBrightness, writeContrast) -> success.
        /// </summary>
        internal static Func<int, int, int, bool, bool, bool>? HardwareWriteOverrideForTesting { get; set; }

        /// <summary>
        /// Test seam: replaces only the native DDC/CI commands inside <see cref="TryWriteDdcMonitorAsync"/>
        /// (hMonitor, brightness, contrast, writeBrightness, writeContrast) -> success. BusLock arbitration and the
        /// trailing VESA spacing still run for real around it.
        /// </summary>
        internal static Func<IntPtr, int, int, bool, bool, bool>? DdcBusWriteOverrideForTesting { get; set; }

        internal static Task<bool> TryWriteDdcMonitorForTestingAsync(IntPtr hMonitor, int brightness, int contrast, bool writeBrightness, bool writeContrast) =>
            TryWriteDdcMonitorAsync(hMonitor, brightness, contrast, writeBrightness, writeContrast);

        internal static Task<bool> WriteSingleScreenHardwareWithRetryForTestingAsync(int slotIndex, int brightness, int contrast, bool writeBrightness, bool writeContrast) =>
            WriteSingleScreenHardwareWithRetryAsync(slotIndex, brightness, contrast, writeBrightness, writeContrast);

        internal static SemaphoreSlim BusLockForTesting => BusLock;

        internal static int VesaInterCommandDelayMsForTesting => VesaInterCommandDelayMs;

        internal static void ResetWriteSchedulerForTesting() => Throttles.Clear();

        internal static bool HasPendingHardwareWritesForTesting => Throttles.Values.Any(t => { lock (t.Sync) return t.FlushScheduled; });

        private static void DdcPause(int ms)
        {
            if (PhysicalMonitorsProviderForTesting != null) return;
            Thread.Sleep(ms);
        }

        /// <summary>Non-blocking <see cref="DdcPause"/> for the asynchronous hardware write pipeline.</summary>
        private static Task DdcPauseAsync(int ms)
        {
            if (PhysicalMonitorsProviderForTesting != null) return Task.CompletedTask;
            return Task.Delay(ms);
        }

        public static event Action? StateChanged;

        public static void NotifyStateChanged()
        {
            try
            {
                StateChanged?.Invoke();
            }
            catch { }
        }

        #region Config Persistence

        /// <summary>
        /// Baseline copy of each handed-out snapshot's per-screen runtime fields, used by <see cref="SaveConfig"/>
        /// to tell "the caller changed this" apart from "the caller merely still holds an old value".
        /// </summary>
        private static readonly ConditionalWeakTable<ScreenBrightnessConfig, ScreenHardwareSetting[]> SnapshotBaselines = new();

        /// <summary>
        /// Returns the live cached configuration, loading it from disk (primary, then last-known-good backup) if needed.
        /// The returned instance is PRIVATE to this service: callers must hold <see cref="ConfigLock"/> and must never leak it.
        /// </summary>
        private static ScreenBrightnessConfig GetLiveConfigLocked()
        {
            // A busy file (see LoadConfigFromDiskLocked) is tried again every few seconds.
            if (_cachedConfig != null && !(_configReadOnly && Environment.TickCount64 >= _nextReadRetryTick))
            {
                return _cachedConfig;
            }

            _cachedConfig = LoadConfigFromDiskLocked();
            return _cachedConfig;
        }

        /// <summary>
        /// Returns an independent deep-copied snapshot of the configuration. Mutating it (including its
        /// Screens / Profiles / DirectHotkeys collections) never affects the shared cache or other threads;
        /// call <see cref="SaveConfig"/> to publish changes (copy-on-write).
        /// </summary>
        public static ScreenBrightnessConfig LoadConfig()
        {
            lock (ConfigLock)
            {
                return CreateSnapshot(GetLiveConfigLocked());
            }
        }

        private static ScreenBrightnessConfig CreateSnapshot(ScreenBrightnessConfig live)
        {
            var snapshot = CloneConfig(live);
            SnapshotBaselines.AddOrUpdate(snapshot, CloneScreens(live.Screens));
            return snapshot;
        }

        public static bool SaveConfig(ScreenBrightnessConfig config) => SaveConfigCore(config, now: false);

        private static bool SaveConfigCore(ScreenBrightnessConfig config, bool now)
        {
            lock (ConfigLock)
            {
                var incoming = CloneConfig(config);
                MergeUnchangedRuntimeFields(config, incoming);
                NormalizeConfig(incoming);
                _cachedConfig = incoming;
                SnapshotBaselines.AddOrUpdate(config, CloneScreens(incoming.Screens));
                return SaveConfigInternal(incoming, now);
            }
        }

        /// <summary>
        /// A snapshot can be stale by the time it is saved (DDC polling and hotkeys keep updating the live levels).
        /// Per-screen runtime fields the caller did NOT touch since taking the snapshot keep their current live value,
        /// so a stale whole-config save can never roll back hardware state; fields the caller changed win.
        /// </summary>
        private static void MergeUnchangedRuntimeFields(ScreenBrightnessConfig source, ScreenBrightnessConfig incoming)
        {
            var live = _cachedConfig;
            if (live == null || !SnapshotBaselines.TryGetValue(source, out var baseline)) return;

            foreach (var inc in incoming.Screens)
            {
                var b = baseline.FirstOrDefault(x => x.SlotIndex == inc.SlotIndex);
                var l = live.Screens.FirstOrDefault(x => x.SlotIndex == inc.SlotIndex);
                if (b == null || l == null) continue;

                if (inc.LastBrightness == b.LastBrightness) inc.LastBrightness = l.LastBrightness;
                if (inc.LastContrast == b.LastContrast) inc.LastContrast = l.LastContrast;
                if (inc.VirtualBrightness == b.VirtualBrightness) inc.VirtualBrightness = l.VirtualBrightness;
                if (inc.VirtualContrast == b.VirtualContrast) inc.VirtualContrast = l.VirtualContrast;
                if (string.Equals(inc.HardwareId, b.HardwareId, StringComparison.Ordinal)) inc.HardwareId = l.HardwareId;
                if (string.Equals(inc.ModelName, b.ModelName, StringComparison.Ordinal)) inc.ModelName = l.ModelName;
                // Card order and the ⇄ links are changed by SwapDisplayPositions on the live config; a stale
                // snapshot saved afterwards must not put the old order back.
                if (inc.DisplayPosition == b.DisplayPosition) inc.DisplayPosition = l.DisplayPosition;
                if (inc.IsLinkedToNext == b.IsLinkedToNext) inc.IsLinkedToNext = l.IsLinkedToNext;
            }
        }

        private static ScreenHardwareSetting CloneScreen(ScreenHardwareSetting s) => new ScreenHardwareSetting
        {
            SlotIndex = s.SlotIndex,
            HardwareId = s.HardwareId,
            ModelName = s.ModelName,
            CustomNickname = s.CustomNickname,
            LockRatio = s.LockRatio,
            LastBrightness = s.LastBrightness,
            LastContrast = s.LastContrast,
            VirtualBrightness = s.VirtualBrightness,
            VirtualContrast = s.VirtualContrast,
            IsLinkedToNext = s.IsLinkedToNext,
            DisplayPosition = s.DisplayPosition
        };

        private static ScreenHardwareSetting[] CloneScreens(List<ScreenHardwareSetting>? screens)
        {
            if (screens == null) return Array.Empty<ScreenHardwareSetting>();
            var copy = screens.ToArray();
            var result = new List<ScreenHardwareSetting>(copy.Length);
            foreach (var s in copy)
            {
                if (s != null) result.Add(CloneScreen(s));
            }
            return result.ToArray();
        }

        private static ScreenCycleEntry CloneEntry(ScreenCycleEntry t) => new ScreenCycleEntry
        {
            SlotIndex = t.SlotIndex,
            HardwareId = t.HardwareId,
            Brightness = t.Brightness,
            Contrast = t.Contrast,
            Enabled = t.Enabled
        };

        private static ScreenBrightnessProfile CloneProfile(ScreenBrightnessProfile p)
        {
            var targets = new List<ScreenCycleEntry>();
            var src = p.Targets?.ToArray();
            if (src != null)
            {
                foreach (var t in src)
                {
                    if (t != null) targets.Add(CloneEntry(t));
                }
            }
            return new ScreenBrightnessProfile
            {
                Id = p.Id,
                Name = p.Name,
                ShowInTrayQuickActions = p.ShowInTrayQuickActions,
                IncludeInCycle = p.IncludeInCycle,
                Hotkey = p.Hotkey,
                Targets = targets
            };
        }

        private static ScreenDirectHotkey CloneDirectHotkey(ScreenDirectHotkey d) => new ScreenDirectHotkey
        {
            Id = d.Id,
            Name = d.Name,
            Hotkey = d.Hotkey,
            TargetSlotIndex = d.TargetSlotIndex,
            Brightness = d.Brightness,
            Contrast = d.Contrast,
            LockRatio = d.LockRatio
        };

        /// <summary>
        /// Deep, allocation-light clone (no reflection or serializer round-trip, so NativeAOT-safe and cheap enough
        /// for high-frequency hotkey stepping). Every collection and element is a brand-new instance.
        /// </summary>
        internal static ScreenBrightnessConfig CloneConfig(ScreenBrightnessConfig src)
        {
            var screens = new List<ScreenHardwareSetting>(MaxScreens);
            var srcScreens = src.Screens?.ToArray();
            if (srcScreens != null)
            {
                foreach (var s in srcScreens)
                {
                    if (s != null) screens.Add(CloneScreen(s));
                }
            }

            var profiles = new List<ScreenBrightnessProfile>();
            var srcProfiles = src.Profiles?.ToArray();
            if (srcProfiles != null)
            {
                foreach (var p in srcProfiles)
                {
                    if (p != null) profiles.Add(CloneProfile(p));
                }
            }

            var directs = new List<ScreenDirectHotkey>();
            var srcDirects = src.DirectHotkeys?.ToArray();
            if (srcDirects != null)
            {
                foreach (var d in srcDirects)
                {
                    if (d != null) directs.Add(CloneDirectHotkey(d));
                }
            }

            return new ScreenBrightnessConfig
            {
                SchemaVersion = src.SchemaVersion,
                Enabled = src.Enabled,
                DisclaimerAccepted = src.DisclaimerAccepted,
                HasSeenWelcomeCard = src.HasSeenWelcomeCard,
                GlobalLockBrightnessContrast = src.GlobalLockBrightnessContrast,
                LastCycleProfileId = src.LastCycleProfileId,
                CycleUpHotkey = src.CycleUpHotkey,
                CycleDownHotkey = src.CycleDownHotkey,
                StepUpHotkey = src.StepUpHotkey,
                StepDownHotkey = src.StepDownHotkey,
                StepDelta = src.StepDelta,
                LockMonitorDifferential = src.LockMonitorDifferential,
                TrayLeftClickOpensBrightness = src.TrayLeftClickOpensBrightness,
                CrosshairEnabled = src.CrosshairEnabled,
                CrosshairStyle = src.CrosshairStyle,
                CrosshairSize = src.CrosshairSize,
                CrosshairColor = src.CrosshairColor,
                CrosshairEdgeColor = src.CrosshairEdgeColor,
                CrosshairDotSize = src.CrosshairDotSize,
                CrosshairAutoContrast = src.CrosshairAutoContrast,
                CrosshairOnlyInGames = src.CrosshairOnlyInGames,
                CrosshairGames = new List<string>(src.CrosshairGames ?? new List<string>()),
                CrosshairThickness = src.CrosshairThickness,
                CrosshairGap = src.CrosshairGap,
                CrosshairSizePercent = src.CrosshairSizePercent,
                CrosshairDotPercent = src.CrosshairDotPercent,
                CrosshairThicknessPercent = src.CrosshairThicknessPercent,
                CrosshairGapPercent = src.CrosshairGapPercent,
                CrosshairOutline = src.CrosshairOutline,
                CrosshairOpacity = src.CrosshairOpacity,
                CrosshairPosition = src.CrosshairPosition,
                CrosshairWindowX = src.CrosshairWindowX,
                CrosshairWindowY = src.CrosshairWindowY,
                CrosshairWindowWidth = src.CrosshairWindowWidth,
                CrosshairWindowHeight = src.CrosshairWindowHeight,
                CrosshairWindowState = src.CrosshairWindowState,
                CrosshairWindowTab = src.CrosshairWindowTab,
                FocusModeHotkey = src.FocusModeHotkey,
                FocusModeName = src.FocusModeName,
                FocusModeDimLevel = src.FocusModeDimLevel,
                FocusModeLowerContrast = src.FocusModeLowerContrast,
                FocusModeActive = src.FocusModeActive,
                FocusModePrimarySlot = src.FocusModePrimarySlot,
                FocusModeSavedLevels = (src.FocusModeSavedLevels ?? new List<ScreenCycleEntry>())
                    .Select(e => new ScreenCycleEntry { SlotIndex = e.SlotIndex, HardwareId = e.HardwareId, Brightness = e.Brightness, Contrast = e.Contrast, Enabled = e.Enabled })
                    .ToList(),
                OverlayWindowX = src.OverlayWindowX,
                OverlayWindowY = src.OverlayWindowY,
                OverlayWindowWidth = src.OverlayWindowWidth,
                OverlayWindowHeight = src.OverlayWindowHeight,
                Screens = screens,
                Profiles = profiles,
                DirectHotkeys = directs
            };
        }

        /// <summary>
        /// "Reset" from Settings or the Brightness window: presets, shortcuts, screen names and Focus Mode go back
        /// to their defaults, but everything that is not a brightness option is kept: whether the feature is on,
        /// THIS PC's hardware consent, the welcome card, the tray left-click choice and every Gaming Mode
        /// crosshair setting (that has its own reset in Crosshair settings). Brightness keys are re-registered
        /// so the old ones stop working at once.
        /// </summary>
        public static ScreenBrightnessConfig ResetOptionsToDefaults()
        {
            ScreenBrightnessConfig defaults;
            lock (ConfigLock)
            {
                var old = GetLiveConfigLocked();
                var live = CreateDefaultConfig();
                CopyKeptOnOptionsReset(old, live);
                _cachedConfig = live;
                SaveConfigInternal(live);
                defaults = CreateSnapshot(live);
            }
            RegisterBrightnessHotkeys();
            NotifyStateChanged();
            return defaults;
        }

        /// <summary>The settings an options reset keeps (see <see cref="ResetOptionsToDefaults"/>).</summary>
        internal static void CopyKeptOnOptionsReset(ScreenBrightnessConfig from, ScreenBrightnessConfig to)
        {
            to.Enabled = from.Enabled;
            to.DisclaimerAccepted = from.DisclaimerAccepted;
            to.HasSeenWelcomeCard = from.HasSeenWelcomeCard;
            to.TrayLeftClickOpensBrightness = from.TrayLeftClickOpensBrightness;
            CopyCrosshairSettings(from, to);
        }

        internal static void CopyCrosshairSettings(ScreenBrightnessConfig from, ScreenBrightnessConfig to)
        {
            to.CrosshairEnabled = from.CrosshairEnabled;
            to.CrosshairStyle = from.CrosshairStyle;
            to.CrosshairSize = from.CrosshairSize;
            to.CrosshairColor = from.CrosshairColor;
            to.CrosshairEdgeColor = from.CrosshairEdgeColor;
            to.CrosshairDotSize = from.CrosshairDotSize;
            to.CrosshairAutoContrast = from.CrosshairAutoContrast;
            to.CrosshairOnlyInGames = from.CrosshairOnlyInGames;
            to.CrosshairGames = new List<string>(from.CrosshairGames ?? new List<string>());
            to.CrosshairThickness = from.CrosshairThickness;
            to.CrosshairGap = from.CrosshairGap;
            to.CrosshairSizePercent = from.CrosshairSizePercent;
            to.CrosshairDotPercent = from.CrosshairDotPercent;
            to.CrosshairThicknessPercent = from.CrosshairThicknessPercent;
            to.CrosshairGapPercent = from.CrosshairGapPercent;
            to.CrosshairOutline = from.CrosshairOutline;
            to.CrosshairOpacity = from.CrosshairOpacity;
            to.CrosshairPosition = from.CrosshairPosition;
            to.CrosshairWindowX = from.CrosshairWindowX;
            to.CrosshairWindowY = from.CrosshairWindowY;
            to.CrosshairWindowWidth = from.CrosshairWindowWidth;
            to.CrosshairWindowHeight = from.CrosshairWindowHeight;
            to.CrosshairWindowState = from.CrosshairWindowState;
            to.CrosshairWindowTab = from.CrosshairWindowTab;
        }

        /// <summary>Full factory reset of the brightness config (consent included). Used by tests and first run.</summary>
        public static ScreenBrightnessConfig ResetToDefaults()
        {
            ScreenBrightnessConfig defaults;
            lock (ConfigLock)
            {
                var live = CreateDefaultConfig();
                _cachedConfig = live;
                SaveConfigInternal(live);
                defaults = CreateSnapshot(live);
            }
            NotifyStateChanged();
            return defaults;
        }

        internal const int CurrentSchemaVersion = 2;
        internal const string DefaultStepUpHotkey = "Ctrl+Alt+=, Ctrl+Alt+NumPadAdd";
        internal const string DefaultStepDownHotkey = "Ctrl+Alt+-, Ctrl+Alt+NumPadSubtract";

        internal static ScreenBrightnessConfig CreateDefaultConfig()
        {
            var cfg = new ScreenBrightnessConfig
            {
                Enabled = false,
                DisclaimerAccepted = false,
                GlobalLockBrightnessContrast = false,
                SchemaVersion = CurrentSchemaVersion,
                StepUpHotkey = DefaultStepUpHotkey,
                StepDownHotkey = DefaultStepDownHotkey,
                StepDelta = 5,
                LockMonitorDifferential = true,
                FocusModeHotkey = DefaultFocusModeHotkey,
                FocusModeName = DefaultFocusModeName,
                DirectHotkeys = new List<ScreenDirectHotkey>(),
                Screens = new List<ScreenHardwareSetting>
                {
                    new ScreenHardwareSetting { SlotIndex = 0, CustomNickname = "Screen A", LockRatio = false, LastBrightness = 50, LastContrast = 50, VirtualBrightness = 50, VirtualContrast = 50 },
                    new ScreenHardwareSetting { SlotIndex = 1, CustomNickname = "Screen B", LockRatio = false, LastBrightness = 50, LastContrast = 50, VirtualBrightness = 50, VirtualContrast = 50 },
                    new ScreenHardwareSetting { SlotIndex = 2, CustomNickname = "Screen C", LockRatio = false, LastBrightness = 50, LastContrast = 50, VirtualBrightness = 50, VirtualContrast = 50 }
                },
                Profiles = new List<ScreenBrightnessProfile>
                {
                    new ScreenBrightnessProfile
                    {
                        Name = "Night / Low",
                        ShowInTrayQuickActions = true,
                        IncludeInCycle = true,
                        Targets = new List<ScreenCycleEntry>
                        {
                            new ScreenCycleEntry { SlotIndex = 0, Brightness = 25, Contrast = 25 },
                            new ScreenCycleEntry { SlotIndex = 1, Brightness = 25, Contrast = 25 },
                            new ScreenCycleEntry { SlotIndex = 2, Brightness = 25, Contrast = 25 }
                        }
                    },
                    new ScreenBrightnessProfile
                    {
                        Name = "Balanced",
                        ShowInTrayQuickActions = true,
                        IncludeInCycle = true,
                        Targets = new List<ScreenCycleEntry>
                        {
                            new ScreenCycleEntry { SlotIndex = 0, Brightness = 50, Contrast = 50 },
                            new ScreenCycleEntry { SlotIndex = 1, Brightness = 50, Contrast = 50 },
                            new ScreenCycleEntry { SlotIndex = 2, Brightness = 50, Contrast = 50 }
                        }
                    },
                    new ScreenBrightnessProfile
                    {
                        Name = "Bright",
                        ShowInTrayQuickActions = true,
                        IncludeInCycle = true,
                        Targets = new List<ScreenCycleEntry>
                        {
                            new ScreenCycleEntry { SlotIndex = 0, Brightness = 75, Contrast = 75 },
                            new ScreenCycleEntry { SlotIndex = 1, Brightness = 75, Contrast = 75 },
                            new ScreenCycleEntry { SlotIndex = 2, Brightness = 75, Contrast = 75 }
                        }
                    }
                }
            };
            return cfg;
        }

        private static void NormalizeConfig(ScreenBrightnessConfig cfg)
        {
            // Only settings files from before schema 2 get the Brighter / Darker keys filled in. Doing it on every
            // save brought back a key the user had just removed: since schema 2 an empty key means "no key".
            if (cfg.SchemaVersion < CurrentSchemaVersion)
            {
                if (string.IsNullOrWhiteSpace(cfg.StepUpHotkey) || string.Equals(cfg.StepUpHotkey, "Ctrl+Alt+NumPadAdd", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.StepUpHotkey = DefaultStepUpHotkey;
                }
                if (string.IsNullOrWhiteSpace(cfg.StepDownHotkey) || string.Equals(cfg.StepDownHotkey, "Ctrl+Alt+NumPadSubtract", StringComparison.OrdinalIgnoreCase))
                {
                    cfg.StepDownHotkey = DefaultStepDownHotkey;
                }
                cfg.SchemaVersion = CurrentSchemaVersion;
            }
            cfg.StepUpHotkey ??= string.Empty;
            cfg.StepDownHotkey ??= string.Empty;
            cfg.DirectHotkeys ??= new List<ScreenDirectHotkey>();
            foreach (var dh in cfg.DirectHotkeys.ToArray())
            {
                if (string.IsNullOrWhiteSpace(dh.Id)) dh.Id = Guid.NewGuid().ToString("N");
                dh.Brightness = Math.Clamp(dh.Brightness, 0, 100);
                dh.Contrast = Math.Clamp(dh.Contrast, 0, 100);
            }

            var screens = new List<ScreenHardwareSetting>(cfg.Screens ?? new List<ScreenHardwareSetting>());
            var profiles = new List<ScreenBrightnessProfile>(cfg.Profiles ?? new List<ScreenBrightnessProfile>());

            for (int i = 0; i < MaxScreens; i++)
            {
                var existing = screens.FirstOrDefault(s => s.SlotIndex == i);
                if (existing == null)
                {
                    screens.Add(new ScreenHardwareSetting
                    {
                        SlotIndex = i,
                        CustomNickname = DefaultSlotName(i),
                        LockRatio = cfg.GlobalLockBrightnessContrast,
                        LastBrightness = 50,
                        LastContrast = 50
                    });
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(existing.CustomNickname))
                    {
                        existing.CustomNickname = DefaultSlotName(i);
                    }
                    existing.LastBrightness = Math.Clamp(existing.LastBrightness, 0, 100);
                    existing.LastContrast = Math.Clamp(existing.LastContrast, 0, 100);
                    if (existing.VirtualBrightness == 0 && existing.LastBrightness > 0) existing.VirtualBrightness = existing.LastBrightness;
                    if (existing.VirtualContrast == 0 && existing.LastContrast > 0) existing.VirtualContrast = existing.LastContrast;
                    if (existing.LockRatio)
                    {
                        existing.LastContrast = existing.LastBrightness;
                    }
                }
            }

            var orderedScreens = screens.OrderBy(s => s.SlotIndex).Take(MaxScreens).ToList();
            EnsureValidDisplayPositions(orderedScreens);
            cfg.Screens = orderedScreens;

            foreach (var p in profiles)
            {
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Brightness Preset";
                var targets = new List<ScreenCycleEntry>(p.Targets ?? new List<ScreenCycleEntry>());
                for (int i = 0; i < MaxScreens; i++)
                {
                    var t = targets.FirstOrDefault(x => x.SlotIndex == i);
                    if (t == null)
                    {
                        targets.Add(new ScreenCycleEntry { SlotIndex = i, Brightness = 50, Contrast = 50 });
                    }
                    else
                    {
                        t.Brightness = Math.Clamp(t.Brightness, 0, 100);
                        t.Contrast = Math.Clamp(t.Contrast, 0, 100);
                    }
                }
                p.Targets = targets.OrderBy(x => x.SlotIndex).Take(MaxScreens).ToList();
            }
            cfg.Profiles = profiles;
        }

        public static string DefaultSlotName(int slotIndex) => slotIndex switch
        {
            0 => "Screen A",
            1 => "Screen B",
            _ => "Screen C"
        };

        #endregion

        #region Monitor Enumeration & Stable Hardware Binding

        private sealed class ConnectedMonitorDescriptor
        {
            public IntPtr HMonitor { get; set; }
            public string DeviceName { get; set; } = string.Empty;
            public string HardwareId { get; set; } = string.Empty;
            public string ModelName { get; set; } = string.Empty;
            public bool IsPrimary { get; set; }
            /// <summary>Windows reports this output as a built-in (laptop / tablet) panel, the only kind \\.\LCD controls.</summary>
            public bool IsInternalPanel { get; set; }
            public PixelRect Bounds { get; set; }
            public bool? SupportsBrightness { get; set; }
            public bool? SupportsContrast { get; set; }
        }

        /// <summary>Test seam: fake connected monitors (HMonitor, hardware id, is Windows main display).</summary>
        internal static Func<IReadOnlyList<(IntPtr HMonitor, string HardwareId, bool IsPrimary)>>? ConnectedMonitorsOverrideForTesting { get; set; }

        private static List<ConnectedMonitorDescriptor> EnumerateConnectedMonitors()
        {
            var fake = ConnectedMonitorsOverrideForTesting;
            if (fake != null)
            {
                return fake().Select((m, i) => new ConnectedMonitorDescriptor
                {
                    HMonitor = m.HMonitor,
                    DeviceName = $@"\\.\DISPLAY{i + 1}",
                    HardwareId = m.HardwareId,
                    ModelName = "Test Display " + (i + 1),
                    IsPrimary = m.IsPrimary,
                    Bounds = new PixelRect(i * 1920, 0, 1920, 1080)
                }).Take(MaxScreens).ToList();
            }

            var raw = new List<ConnectedMonitorDescriptor>();
            var internalPanels = GetInternalPanelDeviceNames();

            MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData) =>
            {
                var mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf<MONITORINFOEX>();
                if (GetMonitorInfo(hMonitor, ref mi))
                {
                    string devName = mi.szDevice?.TrimEnd('\0') ?? string.Empty;
                    string hwId = string.Empty;
                    string model = string.Empty;

                    var dd = new DISPLAY_DEVICE();
                    dd.cb = Marshal.SizeOf<DISPLAY_DEVICE>();
                    if (EnumDisplayDevices(devName, 0, ref dd, 0))
                    {
                        string ddId = (dd.DeviceID ?? string.Empty).Trim();
                        string ddKey = (dd.DeviceKey ?? string.Empty).Trim();
                        if (!string.IsNullOrWhiteSpace(ddId) && !string.IsNullOrWhiteSpace(ddKey))
                        {
                            hwId = $"{ddId}|{ddKey}";
                        }
                        else if (!string.IsNullOrWhiteSpace(ddId))
                        {
                            hwId = ddId;
                        }
                        else
                        {
                            hwId = ddKey;
                        }
                        model = (dd.DeviceString ?? string.Empty).Trim();
                    }

                    if (string.IsNullOrWhiteSpace(hwId))
                    {
                        hwId = devName;
                    }

                    raw.Add(new ConnectedMonitorDescriptor
                    {
                        HMonitor = hMonitor,
                        DeviceName = devName,
                        HardwareId = hwId,
                        ModelName = string.IsNullOrWhiteSpace(model) ? "Display" : model,
                        IsPrimary = (mi.dwFlags & 1) != 0,
                        IsInternalPanel = internalPanels.Contains(devName),
                        Bounds = new PixelRect(
                            mi.rcMonitor.Left,
                            mi.rcMonitor.Top,
                            Math.Max(1, mi.rcMonitor.Right - mi.rcMonitor.Left),
                            Math.Max(1, mi.rcMonitor.Bottom - mi.rcMonitor.Top))
                    });
                }
                return true;
            };

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);

            return raw
                .OrderByDescending(m => m.IsPrimary)
                .ThenBy(m => m.Bounds.X)
                .ThenBy(m => m.Bounds.Y)
                .Take(MaxScreens)
                .ToList();
        }

        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED = 11;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED = 13;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

        /// <summary>Test seam: replaces the QueryDisplayConfig lookup of built-in panel GDI names (\\.\DISPLAYn).</summary>
        internal static Func<HashSet<string>>? InternalPanelDeviceNamesOverrideForTesting { get; set; }

        /// <summary>True for the connector types Windows uses for a built-in panel (eDP, embedded UDI, internal).</summary>
        internal static bool IsInternalOutputTechnology(uint outputTechnology) =>
            outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL ||
            outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED ||
            outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED;

        /// <summary>
        /// GDI device names of the active outputs that are built-in panels. \\.\LCD only ever drives the built-in
        /// backlight, so the LCD path is used for these monitors alone; any failure yields an empty set (no LCD writes).
        /// </summary>
        private static HashSet<string> GetInternalPanelDeviceNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var testOverride = InternalPanelDeviceNamesOverrideForTesting;
            if (testOverride != null) return testOverride();

            try
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0 || pathCount == 0)
                {
                    return names;
                }

                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                {
                    return names;
                }

                for (int i = 0; i < pathCount; i++)
                {
                    if (!IsInternalOutputTechnology(paths[i].targetInfo.outputTechnology)) continue;

                    var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                        adapterId = paths[i].sourceInfo.adapterId,
                        id = paths[i].sourceInfo.id
                    };
                    if (DisplayConfigGetDeviceInfo(ref source) == 0 && !string.IsNullOrWhiteSpace(source.viewGdiDeviceName))
                    {
                        names.Add(source.viewGdiDeviceName.TrimEnd('\0'));
                    }
                }
            }
            catch (Exception ex)
            {
                LogDdc($"[LCD] Built-in panel detection failed; laptop backlight control disabled for this scan: {ex.Message}");
                names.Clear();
            }
            return names;
        }

        private static bool HardwareIdsMatch(string savedId, string liveId)
        {
            if (string.IsNullOrWhiteSpace(savedId) || string.IsNullOrWhiteSpace(liveId)) return false;
            if (string.Equals(savedId, liveId, StringComparison.OrdinalIgnoreCase)) return true;
            if (liveId.StartsWith(savedId + "|", StringComparison.OrdinalIgnoreCase)) return true;
            if (savedId.StartsWith(liveId + "|", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// Maps connected physical monitors to stable SlotIndex (0 = Screen A, 1 = Screen B, 2 = Screen C)
        /// using saved HardwareId + ModelName so Windows never swaps Screen A and Screen B after reboot.
        /// </summary>
        private static Dictionary<int, ConnectedMonitorDescriptor> BindMonitorsToSlots(ScreenBrightnessConfig cfg)
        {
            if (!IsFeatureActive) return new Dictionary<int, ConnectedMonitorDescriptor>();
            var connected = EnumerateConnectedMonitors();
            var result = new Dictionary<int, ConnectedMonitorDescriptor>();
            var unassignedMonitors = new List<ConnectedMonitorDescriptor>(connected);

            lock (ConfigLock)
            {
                cfg = GetLiveConfigLocked();
                bool changedBinding = false;

                foreach (var slot in cfg.Screens.OrderBy(s => s.SlotIndex))
                {
                    if (!string.IsNullOrWhiteSpace(slot.HardwareId))
                    {
                        var match = unassignedMonitors.FirstOrDefault(m => HardwareIdsMatch(slot.HardwareId, m.HardwareId));
                        if (match != null)
                        {
                            result[slot.SlotIndex] = match;
                            unassignedMonitors.Remove(match);
                            if (!string.Equals(slot.HardwareId, match.HardwareId, StringComparison.Ordinal))
                            {
                                slot.HardwareId = match.HardwareId;
                                changedBinding = true;
                            }
                            if (!string.IsNullOrWhiteSpace(match.ModelName) && slot.ModelName != match.ModelName)
                            {
                                slot.ModelName = match.ModelName;
                                changedBinding = true;
                            }
                        }
                    }
                }

                for (int slotIdx = 0; slotIdx < MaxScreens && unassignedMonitors.Count > 0; slotIdx++)
                {
                    if (result.ContainsKey(slotIdx)) continue;
                    var nextMon = unassignedMonitors[0];
                    unassignedMonitors.RemoveAt(0);
                    result[slotIdx] = nextMon;

                    var slotSetting = cfg.Screens.First(s => s.SlotIndex == slotIdx);
                    if (string.IsNullOrWhiteSpace(slotSetting.HardwareId) || slotSetting.HardwareId != nextMon.HardwareId)
                    {
                        slotSetting.HardwareId = nextMon.HardwareId;
                        slotSetting.ModelName = nextMon.ModelName;
                        changedBinding = true;
                    }
                }

                if (changedBinding)
                {
                    SaveConfigInternal(cfg);
                }
            }

            return result;
        }

        /// <summary>
        /// Returns the sorted list of SlotIndex values (0..2) that are physically connected right now.
        /// </summary>
        private static List<int>? _cachedConnectedSlots;
        private static DateTime _lastConnectedSlotsCheck = DateTime.MinValue;

        public static void InvalidateMonitorCache()
        {
            lock (ConfigLock)
            {
                _cachedConnectedSlots = null;
                _lastConnectedSlotsCheck = DateTime.MinValue;
            }
        }

        public static void ResetThrottles()
        {
            foreach (var kvp in Throttles)
            {
                lock (kvp.Value.Sync)
                {
                    kvp.Value.LastWrittenBrightness = -1;
                    kvp.Value.LastWrittenContrast = -1;
                }
            }
        }

        #region DDC/CI Monitor Sessions & Handle Lifecycle Management

        internal sealed class DdcMonitorSession : IDisposable
        {
            public IntPtr HMonitor { get; }
            public IntPtr HPhysicalMonitor { get; }
            public string Description { get; } = string.Empty;
            public uint MinBrightness { get; set; } = 0;
            public uint MaxBrightness { get; set; } = 100;
            public uint MinContrast { get; set; } = 0;
            public uint MaxContrast { get; set; } = 100;
            public bool SupportsBrightness { get; set; }
            public bool SupportsContrast { get; set; }
            private int _isDisposed;
            public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

            private int _isInvalidated;
            public bool IsInvalidated
            {
                get => Volatile.Read(ref _isInvalidated) != 0;
                set => Interlocked.Exchange(ref _isInvalidated, value ? 1 : 0);
            }

            private readonly PHYSICAL_MONITOR[] _physicalMonitors;
            private readonly uint _count;

            public DdcMonitorSession(IntPtr hMonitor, IntPtr hPhys, string desc, PHYSICAL_MONITOR[] pms, uint count)
            {
                HMonitor = hMonitor;
                HPhysicalMonitor = hPhys;
                Description = desc;
                _physicalMonitors = pms;
                _count = count;
            }

            public void Invalidate()
            {
                Interlocked.Exchange(ref _isInvalidated, 1);
            }

            public void Dispose()
            {
                Invalidate();
                if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
                try
                {
                    if (_count > 0 && _physicalMonitors != null && _physicalMonitors.Length > 0)
                    {
                        if (DestroyPhysicalMonitorsHookForTesting != null)
                        {
                            DestroyPhysicalMonitorsHookForTesting(_count, _physicalMonitors);
                        }
                        else
                        {
                            DestroyPhysicalMonitors(_count, _physicalMonitors);
                        }
                        LogDdc($"[DDC-SESSION] Closed physical monitor handle hPhys={HPhysicalMonitor} for hMon={HMonitor}.");
                    }
                }
                catch (Exception ex)
                {
                    LogDdc($"[DDC-SESSION] Error closing physical monitors: {ex.Message}");
                }
            }
        }

        private static readonly object SessionLock = new();
        private static readonly ConcurrentDictionary<IntPtr, DdcMonitorSession> ActiveSessions = new();

        internal static int ActiveSessionCountForTesting => ActiveSessions.Count;
        internal static bool HasActiveSessionForTesting(IntPtr hMonitor) => ActiveSessions.ContainsKey(hMonitor);
        internal static IEnumerable<IntPtr> ActiveSessionKeysForTesting => ActiveSessions.Keys;
        internal static DdcMonitorSession? GetOrCreateSessionForTesting(IntPtr hMonitor) => GetOrCreateSession(hMonitor);
        internal static Func<IntPtr, (bool success, uint count, PHYSICAL_MONITOR[]? pms)>? PhysicalMonitorsProviderForTesting { get; set; }
        internal static Action<uint, PHYSICAL_MONITOR[]>? DestroyPhysicalMonitorsHookForTesting { get; set; }

        /// <summary>
        /// Audit #7: destroys cached physical monitor handles ONLY while holding BusLock. The old
        /// version went ahead without the lock after a 5 s timeout, so DestroyPhysicalMonitors could
        /// run in the middle of another thread's I2C transaction on the same handle. On timeout the
        /// handles are now left alone: the in-flight transaction finishes, and process teardown (the
        /// only caller that uses a short timeout is exit) releases them.
        /// </summary>
        public static bool InvalidateAllSessions(int lockTimeoutMs = 5000)
        {
            try
            {
                bool acquired = BusLock.Wait(lockTimeoutMs);
                if (!acquired)
                {
                    LogDdc($"[DDC-SESSION] BusLock busy for {lockTimeoutMs}ms during InvalidateAllSessions; a DDC transaction is in flight, so handles were NOT destroyed.");
                    return false;
                }

                try
                {
                    lock (SessionLock)
                    {
                        int count = ActiveSessions.Count;
                        foreach (var kvp in ActiveSessions)
                        {
                            try
                            {
                                kvp.Value.Invalidate();
                                kvp.Value.Dispose();
                            }
                            catch (Exception ex)
                            {
                                LogDdc($"[DDC-SESSION] Error disposing session for hMon={kvp.Key}: {ex.Message}");
                            }
                        }
                        ActiveSessions.Clear();
                        LogDdc($"[DDC-SESSION] All cached physical monitor sessions invalidated ({count} session(s)).");
                    }
                }
                finally
                {
                    BusLock.Release();
                }
                return true;
            }
            catch (Exception ex)
            {
                LogDdc($"[DDC-SESSION] Error during InvalidateAllSessions: {ex.Message}");
                return false;
            }
        }

        private static DdcMonitorSession? GetOrCreateSession(IntPtr hMonitor)
        {
            if (hMonitor == IntPtr.Zero) return null;

            if (ActiveSessions.TryGetValue(hMonitor, out var cached) &&
                !cached.IsDisposed && !cached.IsInvalidated)
            {
                return cached;
            }

            lock (SessionLock)
            {
                if (ActiveSessions.TryGetValue(hMonitor, out var existing))
                {
                    if (!existing.IsDisposed && !existing.IsInvalidated)
                    {
                        return existing;
                    }
                    ActiveSessions.TryRemove(hMonitor, out _);
                    existing.Dispose();
                }

                uint count;
                PHYSICAL_MONITOR[] pms;

                if (PhysicalMonitorsProviderForTesting != null)
                {
                    var result = PhysicalMonitorsProviderForTesting(hMonitor);
                    if (!result.success || result.count == 0 || result.pms == null)
                    {
                        return null;
                    }
                    count = result.count;
                    pms = result.pms;
                }
                else
                {
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out count) || count == 0)
                    {
                        int err = Marshal.GetLastWin32Error();
                        LogDdc($"[DDC-SESSION] GetNumberOfPhysicalMonitorsFromHMONITOR failed for hMon={hMonitor}: {FormatWin32Error(err)}");
                        return null;
                    }

                    pms = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, pms))
                    {
                        int err = Marshal.GetLastWin32Error();
                        LogDdc($"[DDC-SESSION] GetPhysicalMonitorsFromHMONITOR failed for hMon={hMonitor}, count={count}: {FormatWin32Error(err)}");
                        return null;
                    }
                }

                // 0 is a valid physical monitor handle: dxva2 numbers handles from 0, so it is what a process gets
                // when no other app (e.g. Twinkle Tray) holds one. Success of GetPhysicalMonitorsFromHMONITOR is the only check.
                IntPtr hPhys = pms[0].hPhysicalMonitor;

                string desc = pms[0].szPhysicalMonitorDescription?.Trim() ?? string.Empty;
                var session = new DdcMonitorSession(hMonitor, hPhys, desc, pms, count);

                try
                {
                    var rb = ReadDdcFeature(hPhys, DdcFeature.Brightness);
                    if (rb.Ok)
                    {
                        session.SupportsBrightness = true;
                        session.MinBrightness = rb.Min;
                        session.MaxBrightness = rb.Max;
                    }

                    if (PhysicalMonitorsProviderForTesting == null)
                    {
                        Thread.Sleep(VesaInterCommandDelayMs);
                    }

                    var rc = ReadDdcFeature(hPhys, DdcFeature.Contrast);
                    if (rc.Ok)
                    {
                        session.SupportsContrast = true;
                        session.MinContrast = rc.Min;
                        session.MaxContrast = rc.Max;
                    }
                }
                catch (Exception ex)
                {
                    LogDdc($"[DDC-SESSION] Error probing VESA capabilities for hMon={hMonitor}, hPhys={hPhys}: {ex.Message}");
                    session.Dispose();
                    return null;
                }

                if (ActiveSessions.TryGetValue(hMonitor, out var priorSession))
                {
                    ActiveSessions.TryRemove(hMonitor, out _);
                    priorSession.Dispose();
                }

                ActiveSessions[hMonitor] = session;
                LogDdc($"[DDC-SESSION] Created persistent session for hMon={hMonitor}, hPhys={hPhys}, desc='{desc}', supportsB={session.SupportsBrightness} [{session.MinBrightness}..{session.MaxBrightness}], supportsC={session.SupportsContrast} [{session.MinContrast}..{session.MaxContrast}].");
                return session;
            }
        }

        #endregion

        public static void WakeDdcBus(IntPtr hMonitor)
        {
            if (!IsFeatureActive || hMonitor == IntPtr.Zero) return;
            try
            {
                bool acquired = BusLock.Wait(5000);
                if (!acquired)
                {
                    LogDdc($"[DDC-WAKE] Timed out waiting for BusLock to wake hMon={hMonitor}.");
                    return;
                }

                try
                {
                    GetOrCreateSession(hMonitor);
                }
                finally
                {
                    BusLock.Release();
                }
            }
            catch (Exception ex)
            {
                LogDdc($"[DDC-WAKE] Error waking DDC bus for hMon={hMonitor}: {ex.Message}");
            }
        }

        public static void OnDisplayChangedOrWoken()
        {
            if (!IsFeatureActive) return;
            InvalidateMonitorCache();
            ResetThrottles();
            BeginWakeRecoveryWindow();
            _ = Task.Run(() =>
            {
                try
                {
                    Thread.Sleep(400);
                    // Audit #51: the physical monitor sessions from before sleep were kept, so the wake
                    // probe below found a cached session and never touched the bus. Drop them first.
                    InvalidateAllSessions(2000);
                    var cfg = LoadConfig();
                    var bound = BindMonitorsToSlots(cfg);
                    foreach (var kvp in bound)
                    {
                        WakeDdcBus(kvp.Value.HMonitor);
                    }
                    NotifyStateChanged();
                }
                catch { }
            });
        }

        #region Post-Wake DDC/CI Readiness (audit #51)

        // After sleep, or after a monitor turns back on, its scaler needs a few seconds before it answers
        // DDC/CI. Every brightness change in that gap failed its read-before-write, so NOTHING was sent and
        // the change was simply lost; the user had to press the key again and again until one landed.
        // Inside a short window after the wake event, a change that failed WITHOUT sending any command is
        // parked. Once that monitor answers a plain brightness READ, the newest value is delivered once
        // through the normal write path (read-before-write, skip-unchanged, one set + one VCP fallback).
        // A command the monitor actually received and refused is never retried, so the
        // "failed writes are not auto-retried" rule still holds.

        internal const int WakeRecoveryWindowMs = 20000;
        internal const int WakeProbeIntervalMs = 1000;
        private static long _wakeRecoveryUntilTicks;
        private static int _wakeProbeLoopRunning;
        private static readonly ConcurrentDictionary<int, byte> SlotsAwaitingBusReady = new();

        /// <summary>Test seam: replaces the readiness read (slot, hMonitor) -> monitor answered.</summary>
        internal static Func<int, IntPtr, bool>? BusReadyProbeOverrideForTesting { get; set; }

        /// <summary>Test seam: shortens the probe interval.</summary>
        internal static int? WakeProbeIntervalMsForTesting { get; set; }

        internal static bool IsInWakeRecovery => DateTime.UtcNow.Ticks < Interlocked.Read(ref _wakeRecoveryUntilTicks);

        internal static bool IsSlotAwaitingBusReadyForTesting(int slotIndex) => SlotsAwaitingBusReady.ContainsKey(slotIndex);

        internal static void BeginWakeRecoveryWindow(int windowMs = WakeRecoveryWindowMs)
        {
            Interlocked.Exchange(ref _wakeRecoveryUntilTicks, DateTime.UtcNow.AddMilliseconds(windowMs).Ticks);
        }

        internal static void EndWakeRecoveryWindowForTesting()
        {
            Interlocked.Exchange(ref _wakeRecoveryUntilTicks, 0);
            SlotsAwaitingBusReady.Clear();
        }

        /// <summary>Records what a write attempt actually put on the bus.</summary>
        internal sealed class DdcWriteAttempt
        {
            /// <summary>True once any set command (high-level or raw VCP) was sent to the monitor.</summary>
            public bool CommandSent;
        }

        internal static void ParkUntilBusReady(int slotIndex, string reason)
        {
            if (!IsInWakeRecovery) return;
            SlotsAwaitingBusReady[slotIndex] = 1;
            Program.LogDebug($"[ScreenBrightness] slot={slotIndex} not answering yet after wake ({reason}); the newest level will be sent once it does.");
            EnsureWakeReadinessLoop();
        }

        private static void EnsureWakeReadinessLoop()
        {
            if (Interlocked.CompareExchange(ref _wakeProbeLoopRunning, 1, 0) != 0) return;
            _ = Task.Run(WakeReadinessLoopAsync);
        }

        private static async Task WakeReadinessLoopAsync()
        {
            try
            {
                while (IsInWakeRecovery && !SlotsAwaitingBusReady.IsEmpty)
                {
                    await Task.Delay(WakeProbeIntervalMsForTesting ?? WakeProbeIntervalMs).ConfigureAwait(false);

                    var cfg = LoadConfig();
                    var bound = BindMonitorsToSlotsForWake(cfg);
                    bool first = true;
                    foreach (var slot in SlotsAwaitingBusReady.Keys.OrderBy(k => k).ToList())
                    {
                        if (!bound.TryGetValue(slot, out var hMonitor)) continue; // not enumerated yet; keep waiting

                        // Sequential, one display at a time, with the inter-display settle (guard rails 1 + 2).
                        if (!first) await Task.Delay(30).ConfigureAwait(false);
                        first = false;

                        if (!await ProbeBusReadyAsync(slot, hMonitor).ConfigureAwait(false)) continue;

                        SlotsAwaitingBusReady.TryRemove(slot, out _);
                        var throttle = Throttles.GetOrAdd(slot, _ => new ScreenWriteThrottle());
                        bool deliver;
                        lock (throttle.Sync)
                        {
                            deliver = !throttle.FlushScheduled
                                && throttle.PendingBrightness >= 0
                                && (throttle.PendingBrightness != throttle.LastWrittenBrightness
                                    || throttle.PendingContrast != throttle.LastWrittenContrast);
                            if (deliver)
                            {
                                throttle.FlushScheduled = true;
                                throttle.FirstPendingUtc = DateTime.UtcNow;
                            }
                        }

                        Program.LogDebug($"[ScreenBrightness] slot={slot} answers DDC/CI again after wake; deliver pending level={deliver}.");
                        if (deliver)
                        {
                            await ExecutePendingWriteForSlotAsync(slot, throttle).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug("[ScreenBrightness] Wake readiness loop failed: " + ex.Message);
            }
            finally
            {
                if (!IsInWakeRecovery) SlotsAwaitingBusReady.Clear();
                Interlocked.Exchange(ref _wakeProbeLoopRunning, 0);
                if (IsInWakeRecovery && !SlotsAwaitingBusReady.IsEmpty) EnsureWakeReadinessLoop();
            }
        }

        private static Dictionary<int, IntPtr> BindMonitorsToSlotsForWake(ScreenBrightnessConfig cfg)
        {
            if (BusReadyProbeOverrideForTesting != null)
            {
                return SlotsAwaitingBusReady.Keys.ToDictionary(k => k, k => new IntPtr(k + 1));
            }
            return BindMonitorsToSlots(cfg).ToDictionary(k => k.Key, k => k.Value.HMonitor);
        }

        /// <summary>One brightness READ under BusLock with the standard spacing. Never writes.</summary>
        private static async Task<bool> ProbeBusReadyAsync(int slotIndex, IntPtr hMonitor)
        {
            var probe = BusReadyProbeOverrideForTesting;
            if (probe != null) return probe(slotIndex, hMonitor);
            if (ConfigStore.IsTestExecutionEnvironment()) return true;
            if (hMonitor == IntPtr.Zero) return false;

            if (!await BusLock.WaitAsync(BusLockTimeoutMs).ConfigureAwait(false)) return false;
            try
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
                {
                    return TryReadInternalLcdBrightness(out _);
                }

                var physicalMonitors = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicalMonitors))
                {
                    return false;
                }

                try
                {
                    // 0 is a valid physical handle (see GetOrCreateSession); never skip it.
                    var reading = await ReadDdcFeatureAsync(physicalMonitors[0].hPhysicalMonitor, DdcFeature.Brightness).ConfigureAwait(false);
                    return reading.Ok;
                }
                finally
                {
                    DestroyPhysicalMonitors(count, physicalMonitors);
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                try
                {
                    await DdcPauseAsync(VesaInterCommandDelayMs).ConfigureAwait(false);
                }
                finally
                {
                    BusLock.Release();
                }
            }
        }

        #endregion

        public static List<int> GetConnectedSlotIndices(ScreenBrightnessConfig? cfg = null)
        {
            if (!IsFeatureActive) return new List<int>();
            lock (ConfigLock)
            {
                cfg ??= GetLiveConfigLocked();
                if (_cachedConnectedSlots != null && (DateTime.UtcNow - _lastConnectedSlotsCheck).TotalMilliseconds < 300)
                {
                    return new List<int>(_cachedConnectedSlots);
                }
                var bound = BindMonitorsToSlots(cfg);
                var list = bound.Keys.OrderBy(k => k).ToList();
                _cachedConnectedSlots = list;
                _lastConnectedSlotsCheck = DateTime.UtcNow;
                return new List<int>(list);
            }
        }

        /// <summary>
        /// Returns immediate cached snapshot for instant (0ms) UI creation before async hardware read completes.
        /// </summary>
        public static List<ScreenLiveState> GetImmediateCachedStates()
        {
            var cfg = LoadConfig();
            var bound = BindMonitorsToSlots(cfg);
            var list = new List<ScreenLiveState>(MaxScreens);

            for (int i = 0; i < MaxScreens; i++)
            {
                var s = GetSlotSettingOrDefault(cfg, i);
                bool isConn = bound.TryGetValue(i, out var mon);
                int b = Math.Clamp(s.LastBrightness, 0, 100);
                int c = s.LockRatio ? b : Math.Clamp(s.LastContrast, 0, 100);

                list.Add(new ScreenLiveState
                {
                    SlotIndex = i,
                    HardwareId = s.HardwareId,
                    Nickname = string.IsNullOrWhiteSpace(s.CustomNickname) ? DefaultSlotName(i) : s.CustomNickname,
                    ModelName = isConn && !string.IsNullOrWhiteSpace(mon!.ModelName) ? mon.ModelName : s.ModelName,
                    Brightness = b,
                    Contrast = c,
                    LockRatio = s.LockRatio,
                    IsLinkedToNext = s.IsLinkedToNext,
                    IsConnected = isConn,
                    IsPrimary = isConn && mon!.IsPrimary,
                    SupportsBrightness = isConn,
                    SupportsContrast = isConn,
                    StatusMessage = isConn ? "Reading the current level…" : "Not connected",
                    Bounds = isConn ? mon!.Bounds : default
                });
            }

            return list;
        }

        /// <summary>
        /// Reads live hardware Brightness & Contrast across all connected displays in parallel on background threads.
        /// Strictly releases all PHYSICAL_MONITOR handles in a finally block.
        /// </summary>
        public static async Task<List<ScreenLiveState>> ReadAllScreensLiveAsync(CancellationToken ct = default)
        {
            if (!IsFeatureActive) return new List<ScreenLiveState>();
            return await ReadAllScreensLiveAsyncCore(ct).ConfigureAwait(false);
        }

        public readonly record struct LiveReadOutcome(List<ScreenLiveState> States, Exception? Error)
        {
            public bool IsFallback => Error != null;
        }

        /// <summary>
        /// Test seam: replaces the live hardware read inside <see cref="ReadAllScreensLiveOrCachedAsync"/>.
        /// </summary>
        internal static Func<CancellationToken, Task<List<ScreenLiveState>>>? LiveReadOverrideForTesting;

        /// <summary>
        /// Exception boundary for the async void window-open handlers. Cancellation still propagates as
        /// <see cref="OperationCanceledException"/>; any other non-fatal failure (DDC/Win32 enumeration,
        /// unmapped slot, torn config) is logged and answered with the cached states so the window stays usable.
        /// </summary>
        public static async Task<LiveReadOutcome> ReadAllScreensLiveOrCachedAsync(CancellationToken ct = default)
        {
            try
            {
                var reader = LiveReadOverrideForTesting;
                var states = reader != null
                    ? await reader(ct).ConfigureAwait(false)
                    : await ReadAllScreensLiveAsync(ct).ConfigureAwait(false);
                return new LiveReadOutcome(states ?? new List<ScreenLiveState>(), null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (!IsFatalException(ex))
            {
                LogDdc($"[ScreenBrightness] Live hardware read failed, falling back to cached states: {ex.GetType().Name}: {ex.Message}");
                return new LiveReadOutcome(GetCachedStatesSafe(), ex);
            }
        }

        /// <summary>
        /// <see cref="GetImmediateCachedStates"/> that never throws; returns an empty list as the last resort.
        /// </summary>
        public static List<ScreenLiveState> GetCachedStatesSafe()
        {
            try
            {
                return GetImmediateCachedStates();
            }
            catch (Exception ex) when (!IsFatalException(ex))
            {
                LogDdc($"[ScreenBrightness] Cached state fallback failed: {ex.GetType().Name}: {ex.Message}");
                return new List<ScreenLiveState>();
            }
        }

        internal static bool IsFatalException(Exception ex) =>
            ex is OutOfMemoryException or InsufficientExecutionStackException or AccessViolationException;

        /// <summary>
        /// Lock-free slot lookup over a config snapshot. A missing slot yields a default setting instead of
        /// throwing <see cref="InvalidOperationException"/> the way <c>First(...)</c> did.
        /// </summary>
        internal static ScreenHardwareSetting GetSlotSettingOrDefault(ScreenBrightnessConfig cfg, int slotIndex)
        {
            var screens = cfg.Screens;
            if (screens != null)
            {
                for (int i = 0; i < screens.Count; i++)
                {
                    var s = screens[i];
                    if (s != null && s.SlotIndex == slotIndex) return s;
                }
            }
            return new ScreenHardwareSetting { SlotIndex = slotIndex, CustomNickname = DefaultSlotName(slotIndex) };
        }

        private static async Task<List<ScreenLiveState>> ReadAllScreensLiveAsyncCore(CancellationToken ct)
        {
            var cfg = LoadConfig();
            var bound = BindMonitorsToSlots(cfg);

            var results = new ScreenLiveState[MaxScreens];
            for (int i = 0; i < MaxScreens; i++)
            {
                if (ct.IsCancellationRequested) break;
                int slotIndex = i;
                var slotCfg = GetSlotSettingOrDefault(cfg, slotIndex);
                bound.TryGetValue(slotIndex, out var mon);

                results[slotIndex] = await Task.Run(() => ReadSingleScreenHardware(slotIndex, slotCfg, mon, ct), ct).ConfigureAwait(false);
                if (i < MaxScreens - 1 && !ct.IsCancellationRequested)
                {
                    await Task.Delay(35, ct).ConfigureAwait(false);
                }
            }

            for (int i = 0; i < MaxScreens; i++)
            {
                if (results[i] == null)
                {
                    var slotCfg = GetSlotSettingOrDefault(cfg, i);
                    bound.TryGetValue(i, out var mon);
                    results[i] = new ScreenLiveState
                    {
                        SlotIndex = i,
                        HardwareId = slotCfg.HardwareId,
                        Nickname = string.IsNullOrWhiteSpace(slotCfg.CustomNickname) ? DefaultSlotName(i) : slotCfg.CustomNickname,
                        ModelName = mon != null && !string.IsNullOrWhiteSpace(mon.ModelName) ? mon.ModelName : slotCfg.ModelName,
                        Brightness = Math.Clamp(slotCfg.LastBrightness, 0, 100),
                        Contrast = slotCfg.LockRatio ? Math.Clamp(slotCfg.LastBrightness, 0, 100) : Math.Clamp(slotCfg.LastContrast, 0, 100),
                        LockRatio = slotCfg.LockRatio,
                        IsLinkedToNext = slotCfg.IsLinkedToNext,
                        IsConnected = mon != null,
                        IsPrimary = mon?.IsPrimary ?? false,
                        Bounds = mon?.Bounds ?? default
                    };
                }
            }

            lock (ConfigLock)
            {
                var liveCfg = GetLiveConfigLocked();
                bool updated = false;
                foreach (var res in results)
                {
                    if (!res.IsConnected || !res.SupportsBrightness) continue;
                    var slotCfg = liveCfg.Screens.FirstOrDefault(x => x.SlotIndex == res.SlotIndex);
                    if (slotCfg != null)
                    {
                        if (slotCfg.LastBrightness != res.Brightness || slotCfg.LastContrast != res.Contrast)
                        {
                            slotCfg.LastBrightness = res.Brightness;
                            slotCfg.LastContrast = res.Contrast;
                            updated = true;
                        }
                        // The monitor reported a level its virtual (master) level no longer matches, e.g.
                        // after sleep or sign-in: re-anchor, or the next master move starts from the old
                        // value and can land in a dead zone where nothing visibly changes.
                        if (Math.Clamp(slotCfg.VirtualBrightness, 0, 100) != slotCfg.LastBrightness)
                        {
                            slotCfg.VirtualBrightness = slotCfg.LastBrightness;
                            updated = true;
                        }
                        if (Math.Clamp(slotCfg.VirtualContrast, 0, 100) != slotCfg.LastContrast)
                        {
                            slotCfg.VirtualContrast = slotCfg.LastContrast;
                            updated = true;
                        }
                        if (!string.IsNullOrWhiteSpace(res.ModelName) && slotCfg.ModelName != res.ModelName)
                        {
                            slotCfg.ModelName = res.ModelName;
                            updated = true;
                        }
                    }

                    var throttle = Throttles.GetOrAdd(res.SlotIndex, _ => new ScreenWriteThrottle());
                    lock (throttle.Sync)
                    {
                        throttle.LastWrittenBrightness = res.Brightness;
                        throttle.LastWrittenContrast = res.Contrast;
                    }
                }

                if (updated)
                {
                    SaveConfigInternal(liveCfg);
                }
            }

            return results.OrderBy(r => r.SlotIndex).ToList();
        }

        private static ScreenLiveState ReadSingleScreenHardware(
            int slotIndex,
            ScreenHardwareSetting slotCfg,
            ConnectedMonitorDescriptor? mon,
            CancellationToken ct)
        {
            var state = new ScreenLiveState
            {
                SlotIndex = slotIndex,
                HardwareId = slotCfg.HardwareId,
                Nickname = string.IsNullOrWhiteSpace(slotCfg.CustomNickname) ? DefaultSlotName(slotIndex) : slotCfg.CustomNickname,
                ModelName = mon != null && !string.IsNullOrWhiteSpace(mon.ModelName) ? mon.ModelName : slotCfg.ModelName,
                Brightness = Math.Clamp(slotCfg.LastBrightness, 0, 100),
                Contrast = slotCfg.LockRatio ? Math.Clamp(slotCfg.LastBrightness, 0, 100) : Math.Clamp(slotCfg.LastContrast, 0, 100),
                LockRatio = slotCfg.LockRatio,
                IsLinkedToNext = slotCfg.IsLinkedToNext,
                IsConnected = mon != null,
                IsPrimary = mon?.IsPrimary ?? false,
                Bounds = mon?.Bounds ?? default
            };

            if (mon == null || ct.IsCancellationRequested)
            {
                state.StatusMessage = "Not connected";
                return state;
            }

            if (TryReadDdcMonitor(mon.HMonitor, out int ddcBrightness, out int ddcContrast, out bool hasBrightness, out bool hasContrast, out string ddcDesc))
            {
                if (!string.IsNullOrWhiteSpace(ddcDesc) && (string.IsNullOrWhiteSpace(state.ModelName) || state.ModelName == "Generic PnP Monitor" || state.ModelName == "Display"))
                {
                    state.ModelName = ddcDesc;
                }
                state.SupportsBrightness = hasBrightness;
                state.SupportsContrast = hasContrast;
                mon.SupportsBrightness = hasBrightness;
                mon.SupportsContrast = hasContrast;
                if (hasBrightness) state.Brightness = ddcBrightness;
                if (hasContrast)
                {
                    state.Contrast = state.LockRatio ? state.Brightness : ddcContrast;
                }
                else
                {
                    state.Contrast = state.Brightness;
                }
                state.StatusMessage = hasContrast ? "Ready" : "Ready (brightness only)";
                return state;
            }

            if (mon.IsInternalPanel && TryReadInternalLcdBrightness(out int lcdPercent))
            {
                state.IsInternalLcd = true;
                state.SupportsBrightness = true;
                state.SupportsContrast = false;
                state.Brightness = lcdPercent;
                state.Contrast = lcdPercent;
                state.StatusMessage = "Ready (built-in screen)";
                return state;
            }

            state.SupportsBrightness = false;
            state.SupportsContrast = false;
            state.StatusMessage = "Can't be controlled. Turn on DDC/CI in the monitor's own menu.";
            return state;
        }

        #endregion

        #region Throttled Hardware Writes (250ms Speed Limiter + Trailing-Edge Flush + Delta-Only)

        /// <summary>
        /// Queues a hardware update for a specific screen slot, enforcing the 250ms speed limiter,
        /// trailing-edge final flush, lock-ratio rule, and delta-only writes.
        /// </summary>
        public static void RequestScreenLevelChange(int slotIndex, int brightness, int contrast, bool updateContrastFromLock = true)
        {
            if (!IsFeatureActive) return;
            RequestScreenLevelChangeInternal(slotIndex, brightness, contrast, updateContrastFromLock, preserveVirtual: false);
        }

        private static void RequestScreenLevelChangeInternal(int slotIndex, int brightness, int contrast, bool updateContrastFromLock, bool preserveVirtual)
        {
            if (slotIndex < 0 || slotIndex >= MaxScreens) return;

            brightness = Math.Clamp(brightness, 0, 100);
            contrast = Math.Clamp(contrast, 0, 100);

            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                var slotCfg = cfg.Screens.First(s => s.SlotIndex == slotIndex);
                if (slotCfg.LockRatio && updateContrastFromLock)
                {
                    contrast = brightness;
                }
                slotCfg.LastBrightness = brightness;
                slotCfg.LastContrast = contrast;
                if (!preserveVirtual)
                {
                    slotCfg.VirtualBrightness = brightness;
                    slotCfg.VirtualContrast = contrast;
    
                }

            }

            Program.LogDebug($"[ScreenBrightness] RequestScreenLevelChange slot={slotIndex} b={brightness} c={contrast} updateContrastFromLock={updateContrastFromLock}");
            QueueThrottledHardwareWrite(slotIndex, brightness, contrast);
        }

        private static void QueueThrottledHardwareWrite(int slotIndex, int brightness, int contrast)
        {
            var throttle = Throttles.GetOrAdd(slotIndex, _ => new ScreenWriteThrottle());
            DdcScheduleDecision decision;

            lock (throttle.Sync)
            {
                var now = DateTime.UtcNow;
                throttle.PendingBrightness = brightness;
                throttle.PendingContrast = contrast;
                throttle.ConsecutiveFailures = 0;
                throttle.LastRequestUtc = now;

                decision = DdcWriteSafety.DecideSchedule(now, throttle.LastWriteUtc, throttle.FlushScheduled);
                if (decision == DdcScheduleDecision.AlreadyScheduled) return;
                throttle.FlushScheduled = true;
                throttle.FirstPendingUtc = now;
                if (decision == DdcScheduleDecision.WriteNow) throttle.LastWriteUtc = now;
            }

            Program.LogDebug($"[ScreenBrightness] QueueThrottledHardwareWrite slot={slotIndex} b={brightness} c={contrast} decision={decision}");
            if (decision == DdcScheduleDecision.WriteNow)
            {
                _ = Task.Run(() => ExecutePendingWriteForSlotAsync(slotIndex, throttle));
            }
            else
            {
                _ = Task.Run(() => RunSettledFlushAsync(slotIndex, throttle));
            }
        }

        /// <summary>
        /// Waits until input has been still for <see cref="DdcWriteSafety.SettleMs"/> (or the burst hit
        /// <see cref="DdcWriteSafety.MaxLatencyMs"/>) and then writes only the newest value, so a held hotkey or
        /// slider drag costs a handful of monitor NVRAM writes instead of several per second.
        /// </summary>
        private static async Task RunSettledFlushAsync(int slotIndex, ScreenWriteThrottle throttle)
        {
            while (true)
            {
                int wait;
                lock (throttle.Sync)
                {
                    wait = DdcWriteSafety.ComputeFlushDelayMs(DateTime.UtcNow, throttle.LastRequestUtc, throttle.FirstPendingUtc);
                }
                if (wait <= 0) break;
                await Task.Delay(wait).ConfigureAwait(false);
            }
            await ExecutePendingWriteForSlotAsync(slotIndex, throttle).ConfigureAwait(false);
        }

        private static async Task ExecutePendingWriteForSlotAsync(int slotIndex, ScreenWriteThrottle throttle)
        {
            int targetB;
            int targetC;
            int prevB;
            int prevC;

            lock (throttle.Sync)
            {
                throttle.FlushScheduled = false;
                throttle.LastWriteUtc = DateTime.UtcNow;
                targetB = throttle.PendingBrightness;
                targetC = throttle.PendingContrast;
                prevB = throttle.LastWrittenBrightness;
                prevC = throttle.LastWrittenContrast;

                if (targetB == prevB && targetC == prevC)
                {
                    Program.LogDebug($"[ScreenBrightness] ExecutePendingWriteForSlotAsync slot={slotIndex} targets unchanged ({targetB}/{targetC})");
                    _ = Task.Run(() =>
                    {
                        var cfg = LoadConfig();
                        lock (ConfigLock)
                        {
                            SaveConfigInternal(cfg);
                        }
                    });
                    return;
                }
            }

            bool changeB = targetB != prevB && targetB >= 0;
            bool changeC = targetC != prevC && targetC >= 0;

            Program.LogDebug($"[ScreenBrightness] ExecutePendingWriteForSlotAsync slot={slotIndex} writing targetB={targetB} targetC={targetC} changeB={changeB} changeC={changeC}");
            bool written = await WriteSingleScreenHardwareWithRetryAsync(slotIndex, targetB, targetC, changeB, changeC).ConfigureAwait(false);
            Program.LogDebug($"[ScreenBrightness] ExecutePendingWriteForSlotAsync slot={slotIndex} write result={written}");

            if (written)
            {
                lock (throttle.Sync)
                {
                    throttle.LastWrittenBrightness = targetB;
                    throttle.LastWrittenContrast = targetC;
                    throttle.ConsecutiveFailures = 0;
                }
            }
            else
            {
                lock (throttle.Sync)
                {
                    throttle.ConsecutiveFailures++;
                }
            }

            bool needsFollowUp = false;
            lock (throttle.Sync)
            {
                if (written &&
                    (throttle.PendingBrightness != throttle.LastWrittenBrightness ||
                     throttle.PendingContrast != throttle.LastWrittenContrast) &&
                    !throttle.FlushScheduled)
                {
                    throttle.FlushScheduled = true;
                    throttle.FirstPendingUtc = DateTime.UtcNow;
                    needsFollowUp = true;
                }
            }

            if (needsFollowUp)
            {
                _ = Task.Run(() => RunSettledFlushAsync(slotIndex, throttle));
            }
            else
            {
                _ = Task.Run(() =>
                {
                    FlushConfig();
                });
            }
        }

        private static async Task<bool> WriteSingleScreenHardwareWithRetryAsync(int slotIndex, int brightness, int contrast, bool writeBrightness, bool writeContrast)
        {
            await HardwareWriteGate.WaitAsync().ConfigureAwait(false);
            var attempt = new DdcWriteAttempt();
            try
            {
                var testWriter = HardwareWriteOverrideForTesting;
                if (testWriter != null)
                {
                    return testWriter(slotIndex, brightness, contrast, writeBrightness, writeContrast);
                }
                if (ConfigStore.IsTestExecutionEnvironment())
                {
                    return true;
                }

                try
                {
                    var cfg = LoadConfig();
                    var bound = BindMonitorsToSlots(cfg);
                    if (!bound.TryGetValue(slotIndex, out var mon))
                    {
                        Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} not found in bound monitors (bound count={bound.Count})");
                        ParkUntilBusReady(slotIndex, "display not enumerated yet");
                        return false;
                    }

                    Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} hMon={mon.HMonitor} isPrimary={mon.IsPrimary} model={mon.ModelName}");

                    bool canWriteB = writeBrightness && (mon.SupportsBrightness ?? true);
                    bool canWriteC = writeContrast && (mon.SupportsContrast ?? true);
                    if (!canWriteB && !canWriteC)
                    {
                        Program.LogDebug($"[ScreenBrightness] slot={slotIndex} neither requested feature is supported (supportsB={mon.SupportsBrightness}, supportsC={mon.SupportsContrast}), skipping.");
                        return true;
                    }

                    if (await TryWriteDdcMonitorAsync(mon.HMonitor, brightness, contrast, canWriteB, canWriteC, attempt).ConfigureAwait(false))
                    {
                        Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} TryWriteDdcMonitorAsync succeeded");
                        await Task.Delay(30).ConfigureAwait(false);
                        return true;
                    }

                    if (mon.IsInternalPanel && writeBrightness) attempt.CommandSent = true;
                    if (mon.IsInternalPanel && writeBrightness && TryWriteInternalLcdBrightness(brightness))
                    {
                        Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} TryWriteInternalLcdBrightness succeeded");
                        await Task.Delay(30).ConfigureAwait(false);
                        return true;
                    }

                    InvalidateMonitorCache();
                    var refreshed = BindMonitorsToSlots(cfg);
                    if (refreshed.TryGetValue(slotIndex, out var freshMon) && freshMon.HMonitor != mon.HMonitor)
                    {
                        await DdcPauseAsync(DdcWriteSafety.CommandSpacingMs).ConfigureAwait(false);
                        bool freshOk = await TryWriteDdcMonitorAsync(freshMon.HMonitor, brightness, contrast, writeBrightness, writeContrast, attempt).ConfigureAwait(false);
                        Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} retry freshMon hMon={freshMon.HMonitor} result={freshOk}");
                        if (!freshOk && !attempt.CommandSent) ParkUntilBusReady(slotIndex, "no reply to the read before the write");
                        return freshOk;
                    }

                    if (!attempt.CommandSent) ParkUntilBusReady(slotIndex, "no reply to the read before the write");
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[ScreenBrightness] WriteSingleScreenHardwareWithRetryAsync slot={slotIndex} exception: {ex}");
                }
                return false;
            }
            finally
            {
                HardwareWriteGate.Release();
            }
        }

        #endregion

        #region Presets & Rapid Shortcut Key Cycling (Lowest-First + Latest-Step Wins)

        private static int GetSafeTargetBrightness(ScreenBrightnessProfile profile, int slotIndex)
        {
            var entry = profile.Targets?.FirstOrDefault(t => t.SlotIndex == slotIndex);
            return Math.Clamp(entry?.Brightness ?? 50, 0, 100);
        }

        private static double GetActiveAverageBrightness(ScreenBrightnessProfile profile, IReadOnlyList<int> activeSlots)
        {
            if (profile.Targets == null || profile.Targets.Count == 0) return 50.0;
            if (activeSlots.Count > 0)
            {
                double sum = 0;
                int count = 0;
                foreach (int slot in activeSlots)
                {
                    var t = profile.Targets.FirstOrDefault(x => x.SlotIndex == slot);
                    if (t != null)
                    {
                        sum += Math.Clamp(t.Brightness, 0, 100);
                        count++;
                    }
                }
                if (count > 0) return sum / count;
            }
            return profile.Targets.Average(t => Math.Clamp(t.Brightness, 0, 100));
        }

        private static bool ProfilesDifferOnConnectedScreens(
            ScreenBrightnessConfig cfg,
            ScreenBrightnessProfile a,
            ScreenBrightnessProfile b,
            IReadOnlyList<int> connectedSlots)
        {
            if (ReferenceEquals(a, b) || a.Id == b.Id) return false;
            var slotsToCheck = connectedSlots.Count > 0 ? connectedSlots : new[] { 0 };
            foreach (int slot in slotsToCheck)
            {
                var screenCfg = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slot);
                bool locked = screenCfg?.LockRatio ?? true;
                var ta = a.Targets?.FirstOrDefault(t => t.SlotIndex == slot);
                var tb = b.Targets?.FirstOrDefault(t => t.SlotIndex == slot);
                int ba = Math.Clamp(ta?.Brightness ?? 50, 0, 100);
                int bb = Math.Clamp(tb?.Brightness ?? 50, 0, 100);
                if (ba != bb) return true;

                int ca = locked ? ba : Math.Clamp(ta?.Contrast ?? ba, 0, 100);
                int cb = locked ? bb : Math.Clamp(tb?.Contrast ?? bb, 0, 100);
                if (ca != cb) return true;
            }
            return false;
        }

        public static List<ScreenBrightnessProfile> GetOrderedCycleProfiles(ScreenBrightnessConfig cfg)
        {
            NormalizeConfig(cfg);
            var activeSlots = GetConnectedSlotIndices(cfg);
            int primarySlot = activeSlots.Count > 0 ? activeSlots[0] : 0;

            var candidates = cfg.Profiles.Where(p => p.IncludeInCycle).ToList();
            if (candidates.Count == 0 && cfg.Profiles.Count > 0)
            {
                candidates = cfg.Profiles.ToList();
            }

            return candidates
                .OrderBy(p => GetSafeTargetBrightness(p, primarySlot))
                .ThenBy(p => GetActiveAverageBrightness(p, activeSlots))
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<ScreenBrightnessProfile> GetTrayQuickActionProfiles(ScreenBrightnessConfig cfg)
        {
            NormalizeConfig(cfg);
            var activeSlots = GetConnectedSlotIndices(cfg);
            int primarySlot = activeSlots.Count > 0 ? activeSlots[0] : 0;

            return cfg.Profiles
                .Where(p => p.ShowInTrayQuickActions)
                .OrderBy(p => GetSafeTargetBrightness(p, primarySlot))
                .ThenBy(p => GetActiveAverageBrightness(p, activeSlots))
                .Take(MaxTrayQuickActions)
                .ToList();
        }

        public static string FormatProfileSummary(ScreenBrightnessProfile profile, ScreenBrightnessConfig cfg)
        {
            var connectedSlots = GetConnectedSlotIndices(cfg);
            if (connectedSlots.Count == 0)
            {
                connectedSlots.Add(0);
            }

            var parts = new List<string>(connectedSlots.Count);
            foreach (int i in connectedSlots)
            {
                var target = profile.Targets?.FirstOrDefault(t => t.SlotIndex == i);
                if (target != null)
                {
                    if (connectedSlots.Count == 1)
                    {
                        parts.Add($"{target.Brightness}%");
                    }
                    else
                    {
                        string letter = i switch { 0 => "A", 1 => "B", _ => "C" };
                        parts.Add($"{letter}:{target.Brightness}%");
                    }
                }
            }
            return parts.Count > 0
                ? $"{profile.Name} ({string.Join(" | ", parts)})"
                : profile.Name;
        }

        /// <summary>
        /// Advances the brightness cycle step immediately in memory (Lowest first on initial press, then climbing up, then wrapping to lowest, or vice versa).
        /// Accounts for 1, 2, or 3 active displays by skipping redundant multi-display steps that do not change any currently connected monitor.
        /// Cancels any in-flight hardware command when mashed rapidly in a game and sends only the final target step.
        /// Zero UI/OSD popups so fullscreen games (Fortnite, Valorant, etc.) never lose focus.
        /// </summary>
        public static void TriggerShortcutCycleStep(bool reverse = false)
        {
            if (!IsFeatureActive) return;
            EndFocusModeBecauseLevelsWereSet();
            ScreenBrightnessProfile? targetProfile = null;
            CancellationToken token;
            int cycleApplyDelayMs = 0;

            lock (CycleLock)
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                var ordered = GetOrderedCycleProfiles(cfg);
                if (ordered.Count > 10) ordered = ordered.Take(10).ToList();
                if (ordered.Count == 0) return;

                var connectedSlots = GetConnectedSlotIndices(cfg);

                int nextIndex = 0;
                if (_hasStartedCycleInSession && !string.IsNullOrWhiteSpace(cfg.LastCycleProfileId))
                {
                    int currentIndex = ordered.FindIndex(p => p.Id == cfg.LastCycleProfileId);
                    if (currentIndex >= 0 && ordered.Count > 1)
                    {
                        var currentProfile = ordered[currentIndex];
                        int candidateIndex = reverse
                            ? (currentIndex - 1 + ordered.Count) % ordered.Count
                            : (currentIndex + 1) % ordered.Count;
                        nextIndex = candidateIndex;

                        for (int step = 0; step < ordered.Count - 1; step++)
                        {
                            int probeIdx = reverse
                                ? (currentIndex - 1 - step + ordered.Count * 2) % ordered.Count
                                : (currentIndex + 1 + step) % ordered.Count;
                            if (ProfilesDifferOnConnectedScreens(cfg, currentProfile, ordered[probeIdx], connectedSlots))
                            {
                                nextIndex = probeIdx;
                                break;
                            }
                        }
                    }
                }

                _hasStartedCycleInSession = true;
                targetProfile = CloneProfile(ordered[nextIndex]);
                cfg.LastCycleProfileId = targetProfile.Id;

                ApplyProfileToMemory(cfg, targetProfile);
                SaveConfigInternal(cfg);

                var nowUtc = DateTime.UtcNow;
                cycleApplyDelayMs = (nowUtc - _lastCycleRequestUtc).TotalMilliseconds >= DdcWriteSafety.SettleMs ? 0 : DdcWriteSafety.SettleMs;
                _lastCycleRequestUtc = nowUtc;

                _cycleCts?.Cancel();
                _cycleCts?.Dispose();
                _cycleCts = new CancellationTokenSource();
                token = _cycleCts.Token;
            }

            NotifyStateChanged();

            if (targetProfile != null)
            {
                var capturedProfile = targetProfile;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(cycleApplyDelayMs, token).ConfigureAwait(false);
                        if (token.IsCancellationRequested) return;
                        await ApplyProfileToHardwareDeltaOnlyAsync(capturedProfile, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch
                    {
                    }
                });
            }
        }

        public static void ApplyProfileAsync(ScreenBrightnessProfile profile)
        {
            if (!IsFeatureActive || profile == null) return;
            EndFocusModeBecauseLevelsWereSet();
            CancellationToken token;

            lock (CycleLock)
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                cfg.LastCycleProfileId = profile.Id;
                _hasStartedCycleInSession = true;
                ApplyProfileToMemory(cfg, profile);
                SaveConfigInternal(cfg);

                _cycleCts?.Cancel();
                _cycleCts?.Dispose();
                _cycleCts = new CancellationTokenSource();
                token = _cycleCts.Token;
            }

            NotifyStateChanged();

            _ = Task.Run(async () =>
            {
                try
                {
                    if (!token.IsCancellationRequested)
                    {
                        await ApplyProfileToHardwareDeltaOnlyAsync(profile, token).ConfigureAwait(false);
                    }
                }
                catch
                {
                }
            });
        }

        #region Hotkey Registration

        private static readonly List<int> _registeredBrightnessHotkeyIds = new();

        /// <summary>
        /// Combos another app held when they were registered (e.g. Twinkle Tray owning Ctrl+Alt+=). They are retried
        /// every <see cref="HotkeyRetryIntervalMs"/> so the shortcut starts working as soon as the other app releases it.
        /// Guarded by <see cref="CycleLock"/>.
        /// </summary>
        private static readonly List<(string Combo, Action Action, string Desc)> _failedBrightnessHotkeys = new();
        private const int HotkeyRetryIntervalMs = 10000;
        private static System.Threading.Timer? _hotkeyRetryTimer;

        /// <summary>Test seam: replaces <see cref="HotkeyManager.Register(string, Action, out int)"/>; returns the id, or 0 on failure.</summary>
        internal static Func<string, Action, int>? BrightnessHotkeyRegisterOverrideForTesting { get; set; }

        /// <summary>Test seam: replaces <see cref="HotkeyManager.Unregister"/> for brightness hotkeys.</summary>
        internal static Action<int>? BrightnessHotkeyUnregisterOverrideForTesting { get; set; }

        internal static int FailedBrightnessHotkeyCountForTesting
        {
            get { lock (CycleLock) return _failedBrightnessHotkeys.Count; }
        }

        internal static bool IsBrightnessHotkeyRetryScheduledForTesting
        {
            get { lock (CycleLock) return _hotkeyRetryTimer != null; }
        }

        internal static void RetryFailedBrightnessHotkeysForTesting() => RetryFailedBrightnessHotkeys();

        private static bool TryRegisterBrightnessHotkey(string combo, Action action, string owner, out int id)
        {
            var testRegister = BrightnessHotkeyRegisterOverrideForTesting;
            if (testRegister != null)
            {
                id = testRegister(combo, action);
                return id != 0;
            }
            return HotkeyManager.Register(combo, action, out id, owner);
        }

        public static void UnregisterAllBrightnessHotkeys()
        {
            lock (CycleLock)
            {
                var testUnregister = BrightnessHotkeyUnregisterOverrideForTesting;
                foreach (var id in _registeredBrightnessHotkeyIds)
                {
                    try
                    {
                        if (testUnregister != null) testUnregister(id);
                        else HotkeyManager.Unregister(id);
                    }
                    catch { }
                }
                _registeredBrightnessHotkeyIds.Clear();
                _failedBrightnessHotkeys.Clear();
                StopHotkeyRetryTimerLocked();
            }
        }

        private static void ScheduleHotkeyRetryLocked()
        {
            if (_failedBrightnessHotkeys.Count == 0)
            {
                StopHotkeyRetryTimerLocked();
                return;
            }
            if (_hotkeyRetryTimer == null)
            {
                _hotkeyRetryTimer = new System.Threading.Timer(_ => RetryFailedBrightnessHotkeys(), null, HotkeyRetryIntervalMs, Timeout.Infinite);
            }
            else
            {
                _hotkeyRetryTimer.Change(HotkeyRetryIntervalMs, Timeout.Infinite);
            }
        }

        private static void StopHotkeyRetryTimerLocked()
        {
            _hotkeyRetryTimer?.Dispose();
            _hotkeyRetryTimer = null;
        }

        private static void RetryFailedBrightnessHotkeys()
        {
            bool anyRecovered = false;
            try
            {
                lock (CycleLock)
                {
                    if (_failedBrightnessHotkeys.Count == 0)
                    {
                        StopHotkeyRetryTimerLocked();
                        return;
                    }
                    if (!IsFeatureActive)
                    {
                        _failedBrightnessHotkeys.Clear();
                        StopHotkeyRetryTimerLocked();
                        return;
                    }

                    for (int i = _failedBrightnessHotkeys.Count - 1; i >= 0; i--)
                    {
                        var (combo, action, desc) = _failedBrightnessHotkeys[i];
                        if (TryRegisterBrightnessHotkey(combo, action, HotkeyOwnerPrefix + FriendlyHotkeyPurpose(desc), out int id))
                        {
                            _registeredBrightnessHotkeyIds.Add(id);
                            _failedBrightnessHotkeys.RemoveAt(i);
                            anyRecovered = true;
                            Program.LogDebug($"[ScreenBrightness] Registered {desc} hotkey on retry (another app released it): {combo} (id={id})");
                        }
                    }

                    ScheduleHotkeyRetryLocked();
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[ScreenBrightness] Brightness hotkey retry failed: {ex.Message}");
            }

            if (anyRecovered) NotifyStateChanged();
        }

        /// <summary>
        /// Plain-language warning for brightness shortcuts another app currently owns, or null when all registered.
        /// Shown in both brightness windows; it clears itself once <see cref="RetryFailedBrightnessHotkeys"/> wins the key.
        /// </summary>
        public static string? DescribeTakenBrightnessHotkeys()
        {
            List<string> parts;
            lock (CycleLock)
            {
                if (_failedBrightnessHotkeys.Count == 0) return null;
                parts = _failedBrightnessHotkeys
                    .Select(f => $"{f.Combo} ({FriendlyHotkeyPurpose(f.Desc)}) is taken by {DescribeKeyOwner(f.Combo)}")
                    .Distinct().ToList();
            }
            return $"⚠️ {string.Join("; ", parts)}. KeyPulse uses a key as soon as it is free.";
        }

        internal const string HotkeyOwnerPrefix = "Brightness: ";

        /// <summary>Who holds a key KeyPulse could not get: one of its own shortcuts by name, else another app.</summary>
        internal static string DescribeKeyOwner(string combo)
        {
            var own = HotkeyManager.DescribeOwnerInKeyPulse(combo);
            return own != null ? "your KeyPulse shortcut \"" + own + "\"" : "another app";
        }

        /// <summary>True when Windows refused this brightness key the last time it was registered.</summary>
        internal static bool IsBrightnessKeyTaken(string combo)
        {
            lock (CycleLock) return _failedBrightnessHotkeys.Any(f => ShortcutRules.SameCombo(f.Combo, combo));
        }

        private static string FriendlyHotkeyPurpose(string desc) => desc switch
        {
            "StepUp" => "brighter",
            "StepDown" => "darker",
            "CycleUp" => "next preset",
            "CycleDown" => "previous preset",
            "FocusMode" => "Focus Mode",
            _ when desc.StartsWith("Direct-", StringComparison.Ordinal) => "screen key",
            _ when desc.StartsWith("Profile ", StringComparison.Ordinal) => "preset " + desc.Substring("Profile ".Length).Trim('\''),
            _ => desc
        };

        private static string FailedHotkeysSignatureLocked() =>
            string.Join("|", _failedBrightnessHotkeys.Select(f => f.Combo + "/" + f.Desc));

        public static void RegisterBrightnessHotkeys()
        {
            bool failuresChanged;
            lock (CycleLock)
            {
                string failedBefore = FailedHotkeysSignatureLocked();
                RegisterBrightnessHotkeysLocked();
                failuresChanged = failedBefore != FailedHotkeysSignatureLocked();
            }
            if (failuresChanged) NotifyStateChanged();
        }

        private static void RegisterBrightnessHotkeysLocked()
        {
            {
                UnregisterAllBrightnessHotkeys();
                if (!IsFeatureActive) return;
                var cfg = LoadConfig();

                void RegisterKeyList(string hotkeys, Action action, string desc)
                {
                    if (string.IsNullOrWhiteSpace(hotkeys)) return;
                    var parts = hotkeys.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    foreach (var combo in parts)
                    {
                        if (TryRegisterBrightnessHotkey(combo, action, HotkeyOwnerPrefix + FriendlyHotkeyPurpose(desc), out int id))
                        {
                            _registeredBrightnessHotkeyIds.Add(id);
                            Program.LogDebug($"[ScreenBrightness] Registered {desc} hotkey: {combo} (id={id})");
                        }
                        else if (HotkeyManager.TryParseCombo(combo, out _, out _))
                        {
                            _failedBrightnessHotkeys.Add((combo, action, desc));
                            Program.LogDebug($"[ScreenBrightness] Failed to register {desc} hotkey: {combo} (win32Err={HotkeyManager.LastRegisterError}); will retry every {HotkeyRetryIntervalMs / 1000}s in case another app holds it.");
                        }
                        else
                        {
                            Program.LogDebug($"[ScreenBrightness] Failed to register {desc} hotkey: {combo} (unparseable combo, not retried)");
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(cfg.CycleUpHotkey))
                {
                    RegisterKeyList(cfg.CycleUpHotkey, () => TriggerShortcutCycleStep(reverse: false), "CycleUp");
                }

                if (!string.IsNullOrWhiteSpace(cfg.CycleDownHotkey))
                {
                    RegisterKeyList(cfg.CycleDownHotkey, () => TriggerShortcutCycleStep(reverse: true), "CycleDown");
                }

                if (!string.IsNullOrWhiteSpace(cfg.StepUpHotkey))
                {
                    int delta = cfg.StepDelta > 0 ? cfg.StepDelta : 5;
                    RegisterKeyList(cfg.StepUpHotkey, () => TriggerBrightnessStep(delta), "StepUp");
                }

                if (!string.IsNullOrWhiteSpace(cfg.StepDownHotkey))
                {
                    int delta = cfg.StepDelta > 0 ? cfg.StepDelta : 5;
                    RegisterKeyList(cfg.StepDownHotkey, () => TriggerBrightnessStep(-delta), "StepDown");
                }

                if (!string.IsNullOrWhiteSpace(cfg.FocusModeHotkey))
                {
                    RegisterKeyList(cfg.FocusModeHotkey, () => ToggleFocusMode(), "FocusMode");
                }

                foreach (var profile in cfg.Profiles)
                {
                    if (!string.IsNullOrWhiteSpace(profile.Hotkey))
                    {
                        var capturedId = profile.Id;
                        RegisterKeyList(profile.Hotkey, () =>
                        {
                            var current = LoadConfig().Profiles.FirstOrDefault(x => x.Id == capturedId);
                            if (current != null) ApplyProfileAsync(current);
                        }, $"Profile '{profile.Name}'");
                    }
                }

                if (cfg.DirectHotkeys != null)
                {
                    foreach (var dh in cfg.DirectHotkeys)
                    {
                        if (!string.IsNullOrWhiteSpace(dh.Hotkey))
                        {
                            var capturedDhId = dh.Id;
                            RegisterKeyList(dh.Hotkey, () =>
                            {
                                var current = LoadConfig().DirectHotkeys.FirstOrDefault(x => x.Id == capturedDhId);
                                if (current != null) TriggerDirectHotkey(current);
                            }, $"Direct-{dh.TargetSlotIndex}");
                        }
                    }
                }

                ScheduleHotkeyRetryLocked();
            }
        }

        public static void TriggerBrightnessStep(int delta)
        {
            var cfg = LoadConfig();
            var connectedSlots = GetConnectedSlotIndices(cfg);
            if (connectedSlots.Count == 0) return;

            if (cfg.FocusModeActive && (cfg.LockMonitorDifferential || connectedSlots.Count == 1 || GetFocusedScreenSlot(cfg) == cfg.FocusModePrimarySlot))
            {
                PrepareForMainScreenAdjustment();
                cfg = LoadConfig();
            }

            if (cfg.LockMonitorDifferential || connectedSlots.Count == 1)
            {
                RequestMasterLevelChange(delta);
            }
            else
            {
                int targetSlot = GetFocusedScreenSlot(cfg);
                var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == targetSlot)
                             ?? cfg.Screens.FirstOrDefault(s => s.SlotIndex == connectedSlots[0]);
                if (screen != null)
                {
                    int newB = Math.Clamp(screen.LastBrightness + delta, 0, 100);
                    int newC = screen.LockRatio ? newB : Math.Clamp(screen.LastContrast + delta, 0, 100);
                    RequestScreenLevelChange(screen.SlotIndex, newB, newC, updateContrastFromLock: screen.LockRatio);
                }
            }

            SaveConfig(cfg);
            NotifyStateChanged();
        }

        private static int GetFocusedScreenSlot(ScreenBrightnessConfig cfg)
        {
            try
            {
                if (GetCursorPos(out POINT pt))
                {
                    var hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                    if (hMon != IntPtr.Zero)
                    {
                        var bound = BindMonitorsToSlots(cfg);
                        foreach (var kvp in bound)
                        {
                            if (kvp.Value.HMonitor == hMon)
                            {
                                return kvp.Key;
                            }
                        }
                    }
                }
            }
            catch { }

            var fallback = GetConnectedSlotIndices(cfg);
            return fallback.Count > 0 ? fallback[0] : 0;
        }

        public static void TriggerDirectHotkey(ScreenDirectHotkey dh)
        {
            EndFocusModeBecauseLevelsWereSet();
            var cfg = LoadConfig();
            int b = Math.Clamp(dh.Brightness, 0, 100);
            int c = dh.LockRatio ? b : Math.Clamp(dh.Contrast, 0, 100);

            if (dh.TargetSlotIndex >= 0 && dh.TargetSlotIndex < MaxScreens)
            {
                var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == dh.TargetSlotIndex);
                if (screen != null)
                {
                    RequestScreenLevelChange(dh.TargetSlotIndex, b, c, updateContrastFromLock: dh.LockRatio);
                }
            }
            else
            {
                var connected = GetConnectedSlotIndices(cfg);
                foreach (var slot in connected)
                {
                    var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slot);
                    if (screen != null)
                    {
                        int targetC = screen.LockRatio ? b : c;
                        RequestScreenLevelChange(slot, b, targetC, updateContrastFromLock: screen.LockRatio);
                    }
                }
            }

            SaveConfig(cfg);
            NotifyStateChanged();
        }

        /// <summary>
        /// True when a left-click on the tray icon should open the Brightness slider: the user chose it
        /// AND brightness control is on (disclaimer accepted, enabled). Otherwise the click opens
        /// Shortcuts, so turning the feature off brings the default back.
        /// </summary>
        public static bool ShouldTrayLeftClickOpenBrightness()
        {
            if (!IsFeatureActive) return false;
            lock (ConfigLock)
            {
                return GetLiveConfigLocked().TrayLeftClickOpensBrightness;
            }
        }

        public static void ReanchorAllScreens()
        {
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                foreach (var s in cfg.Screens)
                {
                    s.VirtualBrightness = s.LastBrightness;
                    s.VirtualContrast = s.LastContrast;
                }
                SaveConfigInternal(cfg);
            }
        }

        /// <summary>
        /// Brings the virtual (beyond 0..100) master levels of the connected screens back in line with
        /// their real levels before a master move (Ctrl+Alt+Plus/Minus, master slider). Two rules:
        /// <list type="number">
        /// <item>Stale: a screen whose virtual level does not clamp to its real level (the hardware was
        /// read back after sleep / sign-in, or the level was changed elsewhere) is re-anchored to the
        /// real level.</item>
        /// <item>Saturated: when every screen sits past the same limit (all at 0 or all at 100), the
        /// whole set is shifted, gaps kept, until the nearest one is back on the limit, so the next move
        /// in the other direction changes at least one screen immediately.</item>
        /// </list>
        /// Gaps that are still partly visible (one screen at the limit, another not) are left alone, so the
        /// differential-preserving master behaviour is unchanged. Returns true when anything changed.
        /// Caller holds <see cref="ConfigLock"/>.
        /// </summary>
        internal static bool NormalizeVirtualBaselinesLocked(ScreenBrightnessConfig cfg, IReadOnlyCollection<int> connectedSlots)
        {
            var screens = cfg.Screens.Where(s => s != null && connectedSlots.Contains(s.SlotIndex)).ToList();
            if (screens.Count == 0) return false;
            bool changed = false;

            foreach (var s in screens)
            {
                int vb = Math.Clamp(s.VirtualBrightness, -100, 200);
                if (Math.Clamp(vb, 0, 100) != s.LastBrightness) vb = s.LastBrightness;
                int vc = Math.Clamp(s.VirtualContrast, -100, 200);
                if (Math.Clamp(vc, 0, 100) != s.LastContrast) vc = s.LastContrast;
                if (vb != s.VirtualBrightness || vc != s.VirtualContrast)
                {
                    s.VirtualBrightness = vb;
                    s.VirtualContrast = vc;
                    changed = true;
                }
            }

            changed |= ShiftSaturatedIntoRange(screens, s => s.VirtualBrightness, (s, v) => s.VirtualBrightness = v);
            changed |= ShiftSaturatedIntoRange(screens, s => s.VirtualContrast, (s, v) => s.VirtualContrast = v);
            return changed;
        }

        private static bool ShiftSaturatedIntoRange(List<ScreenHardwareSetting> screens, Func<ScreenHardwareSetting, int> get, Action<ScreenHardwareSetting, int> set)
        {
            int max = screens.Max(get);
            int min = screens.Min(get);
            int shift = max < 0 ? -max : (min > 100 ? 100 - min : 0);
            if (shift == 0) return false;
            foreach (var s in screens) set(s, Math.Clamp(get(s) + shift, -100, 200));
            return true;
        }

        /// <summary>
        /// Public entry for the master slider: run <see cref="NormalizeVirtualBaselinesLocked"/> on the
        /// live config before the drag baselines are read.
        /// </summary>
        public static void NormalizeVirtualBaselines()
        {
            var connectedSlots = GetConnectedSlotIndices();
            if (connectedSlots.Count == 0) return;
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                if (NormalizeVirtualBaselinesLocked(cfg, connectedSlots)) SaveConfigInternal(cfg);
            }
        }

        public static void RequestMasterLevelChange(int deltaBrightness)
        {
            var connectedSlots = GetConnectedSlotIndices();
            if (connectedSlots.Count == 0 || deltaBrightness == 0) return;

            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                CollapseLinkedFocusLocked(cfg);
                // A stale or fully-saturated virtual level makes the press land inside a dead zone
                // (every screen clamps to the level it already has), so nothing visibly happens.
                NormalizeVirtualBaselinesLocked(cfg, connectedSlots);
                foreach (var slot in connectedSlots)
                {
                    var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slot);
                    if (screen != null)
                    {
                        int newVirtualB = Math.Clamp(screen.VirtualBrightness + deltaBrightness, -100, 200);
                        screen.VirtualBrightness = newVirtualB;

                        int newPhysicalB = Math.Clamp(newVirtualB, 0, 100);
                        screen.LastBrightness = newPhysicalB;

                        int newPhysicalC;
                        if (screen.LockRatio)
                        {
                            screen.VirtualContrast = newVirtualB;
                            newPhysicalC = newPhysicalB;
                            screen.LastContrast = newPhysicalC;
                        }
                        else
                        {
                            int newVirtualC = Math.Clamp(screen.VirtualContrast + deltaBrightness, -100, 200);
                            screen.VirtualContrast = newVirtualC;
                            newPhysicalC = Math.Clamp(newVirtualC, 0, 100);
                            screen.LastContrast = newPhysicalC;
                        }

                        RequestScreenLevelChangeInternal(slot, newPhysicalB, newPhysicalC, updateContrastFromLock: screen.LockRatio, preserveVirtual: true);
                    }
                }
                SaveConfigInternal(cfg);
            }

            NotifyStateChanged();
        }

        public static void RequestIndividualOrLinkedChange(int slotIndex, int brightness, int contrast, bool isBrightnessChanged, bool isContrastChanged)
        {
            if (slotIndex < 0 || slotIndex >= MaxScreens) return;

            brightness = Math.Clamp(brightness, 0, 100);
            contrast = Math.Clamp(contrast, 0, 100);

            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                var sourceSlotCfg = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slotIndex);
                if (sourceSlotCfg == null) return;

                if (cfg.FocusModeActive && (slotIndex == cfg.FocusModePrimarySlot || GetLinkedSlotGroup(cfg, cfg.FocusModePrimarySlot).Contains(slotIndex)))
                {
                    CollapseLinkedFocusLocked(cfg);
                }

                int deltaB = brightness - sourceSlotCfg.LastBrightness;
                int deltaC = contrast - sourceSlotCfg.LastContrast;

                if (sourceSlotCfg.LockRatio && isBrightnessChanged)
                {
                    contrast = brightness;
                }
                else if (sourceSlotCfg.LockRatio && isContrastChanged)
                {
                    brightness = contrast;
                }

                sourceSlotCfg.LastBrightness = brightness;
                sourceSlotCfg.LastContrast = contrast;
                sourceSlotCfg.VirtualBrightness = brightness;
                sourceSlotCfg.VirtualContrast = contrast;

                QueueThrottledHardwareWrite(slotIndex, brightness, contrast);

                var syncGroup = GetLinkedSlotGroup(cfg, slotIndex);
                if (syncGroup.Count > 1)
                {
                    foreach (var targetSlot in syncGroup)
                    {
                        if (targetSlot == slotIndex) continue;
                        var targetSlotCfg = cfg.Screens.FirstOrDefault(s => s.SlotIndex == targetSlot);
                        if (targetSlotCfg == null) continue;

                        int targetB = targetSlotCfg.LastBrightness;
                        int targetC = targetSlotCfg.LastContrast;

                        if (isBrightnessChanged)
                        {
                            targetB = brightness;
                        }

                        if (targetSlotCfg.LockRatio)
                        {
                            targetC = targetB;
                        }
                        else if (isContrastChanged)
                        {
                            targetC = contrast;
                        }

                        targetSlotCfg.LastBrightness = targetB;
                        targetSlotCfg.LastContrast = targetC;
                        targetSlotCfg.VirtualBrightness = targetB;
                        targetSlotCfg.VirtualContrast = targetC;

                        QueueThrottledHardwareWrite(targetSlot, targetB, targetC);
                    }
                }
            }

            NotifyStateChanged();
        }

        /// <summary>Slot indices (0..2) in the left-to-right order the user arranged the screen cards in.</summary>
        public static List<int> GetDisplayOrder()
        {
            lock (ConfigLock)
            {
                return OrderByDisplayPosition(GetLiveConfigLocked(), Enumerable.Range(0, MaxScreens));
            }
        }

        /// <summary>Positions must be a permutation of 0..n-1; anything else (older configs: -1) means slot order.</summary>
        private static void EnsureValidDisplayPositions(List<ScreenHardwareSetting> screens)
        {
            var positions = screens.Select(s => s.DisplayPosition).ToList();
            if (positions.Any(p => p < 0 || p >= MaxScreens) || positions.Distinct().Count() != positions.Count)
            {
                foreach (var sc in screens) sc.DisplayPosition = sc.SlotIndex;
            }
        }

        private static List<int> OrderByDisplayPosition(ScreenBrightnessConfig cfg, IEnumerable<int> slots)
        {
            return slots
                .OrderBy(slot => cfg.Screens.FirstOrDefault(s => s.SlotIndex == slot)?.DisplayPosition ?? slot)
                .ThenBy(slot => slot)
                .ToList();
        }

        /// <summary>
        /// Audit #52: swaps the on-screen positions of two screen cards and remembers it. Only the card ORDER
        /// changes: names, levels, presets and shortcuts stay with their physical monitor, and nothing is
        /// written to any monitor. The ⇄ links stay where they are drawn (between card positions), so a
        /// linked pair of positions is still linked after the move.
        /// </summary>
        public static bool SwapDisplayPositions(int slotA, int slotB)
        {
            if (slotA == slotB || slotA < 0 || slotB < 0 || slotA >= MaxScreens || slotB >= MaxScreens) return false;

            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                var a = cfg.Screens.FirstOrDefault(x => x.SlotIndex == slotA);
                var b = cfg.Screens.FirstOrDefault(x => x.SlotIndex == slotB);
                if (a == null || b == null) return false;
                EnsureValidDisplayPositions(cfg.Screens);

                var connected = GetConnectedSlotIndices(cfg);
                var visibleBefore = OrderByDisplayPosition(cfg, connected);
                var gapLinks = visibleBefore.Select(slot => cfg.Screens.First(x => x.SlotIndex == slot).IsLinkedToNext).ToList();

                (a.DisplayPosition, b.DisplayPosition) = (b.DisplayPosition, a.DisplayPosition);

                var visibleAfter = OrderByDisplayPosition(cfg, connected);
                for (int i = 0; i < visibleAfter.Count; i++)
                {
                    cfg.Screens.First(x => x.SlotIndex == visibleAfter[i]).IsLinkedToNext = gapLinks[i];
                }

                Program.LogDebug($"[ScreenBrightness] Swapped display positions of slot {slotA} and slot {slotB}; order is now {string.Join(",", OrderByDisplayPosition(cfg, Enumerable.Range(0, MaxScreens)))}.");
                SaveConfigInternal(cfg);
            }

            NotifyStateChanged();
            return true;
        }

        public static List<int> GetLinkedSlotGroup(ScreenBrightnessConfig cfg, int slotIndex)
        {
            // "Linked to next" means "linked to the card on my right", so walk the cards in display order.
            var connected = OrderByDisplayPosition(cfg, GetConnectedSlotIndices(cfg));
            if (!connected.Contains(slotIndex))
            {
                connected = OrderByDisplayPosition(cfg, cfg.Screens.Select(s => s.SlotIndex));
            }
            if (!connected.Contains(slotIndex)) return new List<int> { slotIndex };

            int idx = connected.IndexOf(slotIndex);
            int left = idx;
            while (left > 0)
            {
                var prevSlot = connected[left - 1];
                var prevScreen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == prevSlot);
                if (prevScreen != null && prevScreen.IsLinkedToNext)
                {
                    left--;
                }
                else
                {
                    break;
                }
            }

            int right = idx;
            while (right < connected.Count - 1)
            {
                var curSlot = connected[right];
                var curScreen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == curSlot);
                if (curScreen != null && curScreen.IsLinkedToNext)
                {
                    right++;
                }
                else
                {
                    break;
                }
            }

            var group = new List<int>();
            for (int k = left; k <= right; k++)
            {
                group.Add(connected[k]);
            }
            return group;
        }

        public static void SetScreenLinkedToNext(int slotIndex, bool isLinked)
        {
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                var s = cfg.Screens.FirstOrDefault(x => x.SlotIndex == slotIndex);
                if (s != null)
                {
                    s.IsLinkedToNext = isLinked;
                    if (isLinked)
                    {
                        var group = GetLinkedSlotGroup(cfg, slotIndex);
                        if (group.Count > 1)
                        {
                            var screensInGroup = cfg.Screens.Where(sc => group.Contains(sc.SlotIndex)).ToList();
                            int avgB = (int)Math.Round(screensInGroup.Average(sc => sc.LastBrightness));
                            int avgC = (int)Math.Round(screensInGroup.Average(sc => sc.LastContrast));

                            foreach (var sc in screensInGroup)
                            {
                                sc.LastBrightness = avgB;
                                sc.LastContrast = sc.LockRatio ? avgB : avgC;
                                sc.VirtualBrightness = sc.LastBrightness;
                                sc.VirtualContrast = sc.LastContrast;
                                QueueThrottledHardwareWrite(sc.SlotIndex, sc.LastBrightness, sc.LastContrast);
                            }
                        }
                    }
                    SaveConfigInternal(cfg);
                }
            }
            ReanchorAllScreens();
            NotifyStateChanged();
        }

        public static void SetScreenLevelsBatch(IReadOnlyList<(int SlotIndex, int Brightness, int Contrast, int VirtualBrightness, int VirtualContrast)> levels)
        {
            if (levels == null || levels.Count == 0) return;
            lock (ConfigLock)
            {
                var cfg = GetLiveConfigLocked();
                foreach (var (slotIndex, b, c, vb, vc) in levels)
                {
                    var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slotIndex);
                    if (screen != null)
                    {
                        screen.LastBrightness = Math.Clamp(b, 0, 100);
                        screen.LastContrast = Math.Clamp(c, 0, 100);
                        screen.VirtualBrightness = Math.Clamp(vb, -100, 200);
                        screen.VirtualContrast = Math.Clamp(vc, -100, 200);
                        QueueThrottledHardwareWrite(slotIndex, screen.LastBrightness, screen.LastContrast);
                    }
                }
            }
            NotifyStateChanged();
        }

        public static void SetScreenLevelsBatch(IReadOnlyList<(int SlotIndex, int Brightness, int Contrast)> levels)
        {
            if (levels == null || levels.Count == 0) return;
            SetScreenLevelsBatch(levels.Select(x => (x.SlotIndex, x.Brightness, x.Contrast, x.Brightness, x.Contrast)).ToList());
        }

        #endregion

        private static void ApplyProfileToMemory(ScreenBrightnessConfig cfg, ScreenBrightnessProfile profile)
        {
            for (int i = 0; i < MaxScreens; i++)
            {
                var screen = cfg.Screens.FirstOrDefault(s => s.SlotIndex == i);
                var target = profile.Targets?.FirstOrDefault(t => t.SlotIndex == i);
                if (screen != null && target != null && target.Enabled)
                {
                    int b = Math.Clamp(target.Brightness, 0, 100);
                    int c = screen.LockRatio ? b : Math.Clamp(target.Contrast, 0, 100);
                    screen.LastBrightness = b;
                    screen.LastContrast = c;
                    screen.VirtualBrightness = b;
                    screen.VirtualContrast = c;
                }
            }
        }

        private static async Task ApplyProfileToHardwareDeltaOnlyAsync(ScreenBrightnessProfile profile, CancellationToken token)
        {
            var cfg = LoadConfig();
            var bound = BindMonitorsToSlots(cfg);
            if (bound.Count == 0) return;

            var connectedSlotIndices = bound.Keys.ToArray();
            foreach (var slotIndex in connectedSlotIndices.OrderBy(k => k))
            {
                if (token.IsCancellationRequested) return;
                var screenCfg = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slotIndex);
                var target = profile.Targets?.FirstOrDefault(t => t.SlotIndex == slotIndex);
                if (screenCfg == null || target == null || !target.Enabled) continue;

                int targetB = Math.Clamp(target.Brightness, 0, 100);
                int targetC = screenCfg.LockRatio ? targetB : Math.Clamp(target.Contrast, 0, 100);

                var throttle = Throttles.GetOrAdd(slotIndex, _ => new ScreenWriteThrottle());
                lock (throttle.Sync)
                {
                    throttle.PendingBrightness = targetB;
                    throttle.PendingContrast = targetC;
                    throttle.LastWriteUtc = DateTime.UtcNow;
                }

                if (await WriteSingleScreenHardwareWithRetryAsync(slotIndex, targetB, targetC, writeBrightness: true, writeContrast: true).ConfigureAwait(false))
                {
                    lock (throttle.Sync)
                    {
                        throttle.LastWrittenBrightness = targetB;
                        throttle.LastWrittenContrast = targetC;
                    }
                }

                if (token.IsCancellationRequested) return;
                await Task.Delay(30).ConfigureAwait(false);
            }
        }

        #endregion

        #region Non-Activating Click-Through "Identify Screens" Banners

        public static void ShowIdentifyBanners()
        {
            Dispatcher.UIThread.Post(async () =>
            {
                var cfg = LoadConfig();
                var bound = BindMonitorsToSlots(cfg);
                var banners = new List<Window>();

                foreach (var kvp in bound.OrderBy(k => k.Key))
                {
                    int slotIndex = kvp.Key;
                    var mon = kvp.Value;
                    var slotCfg = cfg.Screens.FirstOrDefault(s => s.SlotIndex == slotIndex);
                    string slotLabel = DefaultSlotName(slotIndex);
                    string customName = slotCfg?.CustomNickname ?? slotLabel;
                    string displayTitle = !string.IsNullOrWhiteSpace(customName) && !string.Equals(customName, slotLabel, StringComparison.OrdinalIgnoreCase)
                        ? customName
                        : slotLabel;

                    var banner = new Window
                    {
                        Width = 360,
                        Height = 130,
                        WindowDecorations = WindowDecorations.None,
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Topmost = true,
                        CanResize = false,
                        Background = Brushes.Transparent,
                        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent },
                        WindowStartupLocation = WindowStartupLocation.Manual
                    };

                    int centerX = mon.Bounds.X + (mon.Bounds.Width - 360) / 2;
                    int centerY = mon.Bounds.Y + 80;
                    banner.Position = new PixelPoint(centerX, centerY);

                    banner.Content = new Border
                    {
                        Background = new SolidColorBrush(Color.Parse("#EB0F172A")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#38BDF8")),
                        BorderThickness = new Thickness(2.5),
                        CornerRadius = new CornerRadius(14),
                        Padding = new Thickness(20, 16),
                        Child = new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Spacing = 6,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = displayTitle,
                                    FontSize = 24,
                                    FontWeight = FontWeight.Bold,
                                    Foreground = Brushes.White,
                                    HorizontalAlignment = HorizontalAlignment.Center
                                },
                                new TextBlock
                                {
                                    Text = string.IsNullOrWhiteSpace(mon.ModelName) ? mon.DeviceName : mon.ModelName,
                                    FontSize = 13,
                                    Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
                                    HorizontalAlignment = HorizontalAlignment.Center
                                }
                            }
                        }
                    };

                    banner.Opened += (_, _) =>
                    {
                        var handle = banner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                        if (handle != IntPtr.Zero)
                        {
                            int exStyle = GetWindowLong(handle, GWL_EXSTYLE);
                            SetWindowLong(handle, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW);
                        }
                    };

                    banners.Add(banner);
                    banner.Show();
                }

                await Task.Delay(2200);
                foreach (var b in banners)
                {
                    try { b.Close(); } catch { }
                }
            });
        }

        #endregion

        #region Win32 DDC/CI (dxva2.dll) & Internal Backlight (\\.\LCD) Interop

        private static bool TryReadDdcMonitor(
            IntPtr hMonitor,
            out int normBrightness,
            out int normContrast,
            out bool supportsBrightness,
            out bool supportsContrast,
            out string description)
        {
            normBrightness = 65;
            normContrast = 65;
            supportsBrightness = false;
            supportsContrast = false;
            description = string.Empty;

            if (hMonitor == IntPtr.Zero) return false;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                return false;
            }

            var physicalMonitors = new PHYSICAL_MONITOR[count];
            bool gotHandles = false;
            try
            {
                gotHandles = GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicalMonitors);
                if (!gotHandles) return false;

                for (int i = 0; i < count; i++)
                {
                    IntPtr hPhys = physicalMonitors[i].hPhysicalMonitor;

                    if (string.IsNullOrWhiteSpace(description) && !string.IsNullOrWhiteSpace(physicalMonitors[i].szPhysicalMonitorDescription))
                    {
                        description = physicalMonitors[i].szPhysicalMonitorDescription.Trim();
                    }

                    var rb = ReadDdcFeature(hPhys, DdcFeature.Brightness);
                    if (rb.Ok)
                    {
                        supportsBrightness = true;
                        normBrightness = DdcWriteSafety.ToPercent(DdcFeature.Brightness, rb.Current, rb.Min, rb.Max);
                    }

                    DdcPause(DdcWriteSafety.CommandSpacingMs);
                    var rc = ReadDdcFeature(hPhys, DdcFeature.Contrast);
                    if (rc.Ok)
                    {
                        supportsContrast = true;
                        normContrast = DdcWriteSafety.ToPercent(DdcFeature.Contrast, rc.Current, rc.Min, rc.Max);
                    }

                    if (supportsBrightness)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (gotHandles)
                {
                    try { DestroyPhysicalMonitors(count, physicalMonitors); } catch { }
                }
            }
        }

        /// <summary>
        /// Writes one monitor while holding exclusive I2C bus access. Bus arbitration is fully asynchronous: a slot
        /// waiting for <see cref="BusLock"/> or for the VESA inter-command spacing yields its ThreadPool thread.
        /// The trailing spacing runs before the lock is released so the next bus user always gets a quiet bus.
        /// </summary>
        private static async Task<bool> TryWriteDdcMonitorAsync(IntPtr hMonitor, int brightnessPercent, int contrastPercent, bool writeBrightness, bool writeContrast, DdcWriteAttempt? attempt = null)
        {
            if (hMonitor == IntPtr.Zero || (!writeBrightness && !writeContrast)) return false;

            if (!await BusLock.WaitAsync(BusLockTimeoutMs).ConfigureAwait(false))
            {
                LogDdc($"[DDC] Timed out ({BusLockTimeoutMs}ms) waiting for BusLock to write hMon={hMonitor}; write skipped.");
                return false;
            }

            try
            {
                var busWriter = DdcBusWriteOverrideForTesting;
                if (busWriter != null)
                {
                    // A fake bus cannot say what it sent; count it as sent so tests never defer.
                    if (attempt != null) attempt.CommandSent = true;
                    return busWriter(hMonitor, brightnessPercent, contrastPercent, writeBrightness, writeContrast);
                }
                return await WriteDdcMonitorOnBusAsync(hMonitor, brightnessPercent, contrastPercent, writeBrightness, writeContrast, attempt).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[DDC] TryWriteDdcMonitorAsync exception on hMon={hMonitor}: {ex}");
                return false;
            }
            finally
            {
                try
                {
                    await DdcPauseAsync(VesaInterCommandDelayMs).ConfigureAwait(false);
                }
                finally
                {
                    BusLock.Release();
                }
            }
        }

        /// <summary>Native DDC/CI command sequence; the caller must hold <see cref="BusLock"/>.</summary>
        private static async Task<bool> WriteDdcMonitorOnBusAsync(IntPtr hMonitor, int brightnessPercent, int contrastPercent, bool writeBrightness, bool writeContrast, DdcWriteAttempt? attempt = null)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                Program.LogDebug($"[DDC] GetNumberOfPhysicalMonitorsFromHMONITOR failed or 0 for hMon={hMonitor}");
                return false;
            }

            var physicalMonitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicalMonitors))
            {
                Program.LogDebug($"[DDC] GetPhysicalMonitorsFromHMONITOR failed for hMon={hMonitor}, count={count}");
                return false;
            }

            try
            {
                bool anySucceeded = false;

                for (int i = 0; i < count; i++)
                {
                    // 0 is a valid handle (see GetOrCreateSession); never skip it.
                    IntPtr hPhysical = physicalMonitors[i].hPhysicalMonitor;

                    bool wroteB = false;
                    bool wroteC = false;

                    if (writeBrightness)
                    {
                        var outcome = await DdcWriteSafety.WriteFeatureAsync(
                            DdcFeature.Brightness,
                            brightnessPercent,
                            () => ReadDdcFeatureAsync(hPhysical, DdcFeature.Brightness),
                            v => SetMonitorBrightness(hPhysical, v),
                            v => SetVCPFeature(hPhysical, 0x10, v),
                            DdcPauseAsync).ConfigureAwait(false);
                        wroteB = DdcWriteSafety.IsSuccess(outcome);
                        if (attempt != null && (outcome == DdcWriteOutcome.Written || outcome == DdcWriteOutcome.Failed)) attempt.CommandSent = true;
                        Program.LogDebug($"[DDC] Brightness write hPhysical={hPhysical} target={brightnessPercent}% -> {outcome} (win32Err={(wroteB ? 0 : Marshal.GetLastWin32Error())})");
                    }

                    if (writeContrast)
                    {
                        if (writeBrightness)
                        {
                            await DdcPauseAsync(DdcWriteSafety.CommandSpacingMs).ConfigureAwait(false);
                        }

                        var outcome = await DdcWriteSafety.WriteFeatureAsync(
                            DdcFeature.Contrast,
                            contrastPercent,
                            () => ReadDdcFeatureAsync(hPhysical, DdcFeature.Contrast),
                            v => SetMonitorContrast(hPhysical, v),
                            v => SetVCPFeature(hPhysical, 0x12, v),
                            DdcPauseAsync).ConfigureAwait(false);
                        wroteC = DdcWriteSafety.IsSuccess(outcome);
                        if (attempt != null && (outcome == DdcWriteOutcome.Written || outcome == DdcWriteOutcome.Failed)) attempt.CommandSent = true;
                        Program.LogDebug($"[DDC] Contrast write hPhysical={hPhysical} target={contrastPercent}% -> {outcome} (win32Err={(wroteC ? 0 : Marshal.GetLastWin32Error())})");
                    }

                    if (writeBrightness && wroteB)
                    {
                        anySucceeded = true;
                    }
                    else if (!writeBrightness && writeContrast && wroteC)
                    {
                        anySucceeded = true;
                    }
                }

                Program.LogDebug($"[DDC] TryWriteDdcMonitorAsync hMon={hMonitor} count={count} writeB={writeBrightness}({brightnessPercent}%) writeC={writeContrast}({contrastPercent}%) -> anySucceeded={anySucceeded}");
                return anySucceeded;
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[DDC] TryWriteDdcMonitorAsync exception on hMon={hMonitor}: {ex}");
                return false;
            }
            finally
            {
                DestroyPhysicalMonitors(count, physicalMonitors);
            }
        }

        /// <summary>
        /// Reads the current raw value and real hardware range of a feature (high-level MCCS call, then raw VCP after a
        /// spaced pause). A failed read yields <c>Ok = false</c>; callers must then never guess a range and write.
        /// </summary>
        private static DdcFeatureReading ReadDdcFeature(IntPtr hPhysical, DdcFeature feature)
        {
            try
            {
                return DdcWriteSafety.ReadFeature(
                    () =>
                    {
                        uint mn, cur, mx;
                        bool ok = feature == DdcFeature.Brightness
                            ? GetMonitorBrightness(hPhysical, out mn, out cur, out mx)
                            : GetMonitorContrast(hPhysical, out mn, out cur, out mx);
                        return new DdcFeatureReading(ok, cur, mn, mx);
                    },
                    () =>
                    {
                        bool ok = GetVCPFeatureAndVCPFeatureReply(hPhysical, feature == DdcFeature.Brightness ? (byte)0x10 : (byte)0x12, out _, out uint cur, out uint mx);
                        return new DdcFeatureReading(ok, cur, 0, mx);
                    },
                    DdcPause);
            }
            catch
            {
                return default;
            }
        }

        /// <summary><see cref="ReadDdcFeature"/> with a non-blocking fallback pause, for the asynchronous write pipeline.</summary>
        private static async Task<DdcFeatureReading> ReadDdcFeatureAsync(IntPtr hPhysical, DdcFeature feature)
        {
            try
            {
                return await DdcWriteSafety.ReadFeatureAsync(
                    () =>
                    {
                        uint mn, cur, mx;
                        bool ok = feature == DdcFeature.Brightness
                            ? GetMonitorBrightness(hPhysical, out mn, out cur, out mx)
                            : GetMonitorContrast(hPhysical, out mn, out cur, out mx);
                        return new DdcFeatureReading(ok, cur, mn, mx);
                    },
                    () =>
                    {
                        bool ok = GetVCPFeatureAndVCPFeatureReply(hPhysical, feature == DdcFeature.Brightness ? (byte)0x10 : (byte)0x12, out _, out uint cur, out uint mx);
                        return new DdcFeatureReading(ok, cur, 0, mx);
                    },
                    DdcPauseAsync).ConfigureAwait(false);
            }
            catch
            {
                return default;
            }
        }

        private static int NormalizeTo100(uint current, uint min, uint max)
        {
            if (max <= min) return (int)Math.Clamp(current, 0, 100);
            uint clamped = Math.Clamp(current, min, max);
            double ratio = (double)(clamped - min) / (max - min);
            return (int)Math.Clamp(Math.Round(ratio * 100.0), 0, 100);
        }

        private static uint DenormalizeFrom100(int percent, uint min, uint max)
        {
            int p = Math.Clamp(percent, 0, 100);
            if (max <= min) return (uint)p;
            double raw = min + (p / 100.0) * (max - min);
            return (uint)Math.Clamp((int)Math.Round(raw), (int)min, (int)max);
        }

        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS = 0x00230494;
        private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x00230498;
        private const uint IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS = 0x0023049C;

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAY_BRIGHTNESS
        {
            public byte ucDisplayPolicy;
            public byte ucACBrightness;
            public byte ucDCBrightness;
        }

        private static bool TryReadInternalLcdBrightness(out int percent)
        {
            percent = 65;
            IntPtr hLcd = CreateFileW(@"\\.\LCD", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (hLcd == IntPtr.Zero || hLcd == new IntPtr(-1)) return false;

            try
            {
                var db = new DISPLAY_BRIGHTNESS();
                if (!DeviceIoControl(hLcd, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, IntPtr.Zero, 0, ref db, Marshal.SizeOf<DISPLAY_BRIGHTNESS>(), out _, IntPtr.Zero))
                {
                    return false;
                }

                byte rawLevel = db.ucACBrightness != 0 ? db.ucACBrightness : db.ucDCBrightness;
                byte minLevel = 0;
                byte maxLevel = 100;

                byte[] supported = new byte[256];
                if (DeviceIoControlBytes(hLcd, IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS, IntPtr.Zero, 0, supported, supported.Length, out uint bytesReturned, IntPtr.Zero) && bytesReturned > 1)
                {
                    minLevel = supported[0];
                    maxLevel = supported[bytesReturned - 1];
                    for (int i = 0; i < bytesReturned; i++)
                    {
                        if (supported[i] < minLevel) minLevel = supported[i];
                        if (supported[i] > maxLevel) maxLevel = supported[i];
                    }
                }

                percent = NormalizeTo100(rawLevel, minLevel, maxLevel);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                CloseHandle(hLcd);
            }
        }

        private static bool TryWriteInternalLcdBrightness(int percent)
        {
            IntPtr hLcd = CreateFileW(@"\\.\LCD", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (hLcd == IntPtr.Zero || hLcd == new IntPtr(-1)) return false;

            try
            {
                byte targetByte = (byte)Math.Clamp(percent, 0, 100);
                byte[] supported = new byte[256];
                if (DeviceIoControlBytes(hLcd, IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS, IntPtr.Zero, 0, supported, supported.Length, out uint bytesReturned, IntPtr.Zero) && bytesReturned > 0)
                {
                    byte minLevel = supported[0];
                    byte maxLevel = supported[bytesReturned - 1];
                    for (int i = 0; i < bytesReturned; i++)
                    {
                        if (supported[i] < minLevel) minLevel = supported[i];
                        if (supported[i] > maxLevel) maxLevel = supported[i];
                    }
                    uint denorm = DenormalizeFrom100(percent, minLevel, maxLevel);
                    byte closest = supported[0];
                    int bestDiff = Math.Abs(closest - (int)denorm);
                    for (int i = 1; i < bytesReturned; i++)
                    {
                        int d = Math.Abs(supported[i] - (int)denorm);
                        if (d < bestDiff)
                        {
                            bestDiff = d;
                            closest = supported[i];
                        }
                    }
                    targetByte = closest;
                }

                var current = new DISPLAY_BRIGHTNESS();
                if (DeviceIoControl(hLcd, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, IntPtr.Zero, 0, ref current, Marshal.SizeOf<DISPLAY_BRIGHTNESS>(), out _, IntPtr.Zero) &&
                    current.ucACBrightness == targetByte && current.ucDCBrightness == targetByte)
                {
                    return true;
                }

                var db = new DISPLAY_BRIGHTNESS
                {
                    ucDisplayPolicy = 0x03,
                    ucACBrightness = targetByte,
                    ucDCBrightness = targetByte
                };

                return DeviceIoControl(hLcd, IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS, ref db, Marshal.SizeOf<DISPLAY_BRIGHTNESS>(), IntPtr.Zero, 0, out _, IntPtr.Zero);
            }
            catch
            {
                return false;
            }
            finally
            {
                CloseHandle(hLcd);
            }
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public uint refreshRateNumerator;
            public uint refreshRateDenominator;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        /// <summary>Only sized correctly (64 bytes); the mode contents are never read.</summary>
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public uint type;
            public uint size;
            public LUID adapterId;
            public uint id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorContrast(IntPtr hMonitor, out uint pdwMinimumContrast, out uint pdwCurrentContrast, out uint pdwMaximumContrast);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetMonitorContrast(IntPtr hMonitor, uint dwNewContrast);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetVCPFeature(IntPtr hMonitor, byte bVCPCode, uint dwNewValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetVCPFeatureAndVCPFeatureReply(
            IntPtr hMonitor,
            byte bVCPCode,
            out uint pvct,
            out uint pdwCurrentValue,
            out uint pdwMaximumValue);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            int nInBufferSize,
            ref DISPLAY_BRIGHTNESS lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice,
            uint dwIoControlCode,
            ref DISPLAY_BRIGHTNESS lpInBuffer,
            int nInBufferSize,
            IntPtr lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
        private static extern bool DeviceIoControlBytes(
            IntPtr hDevice,
            uint dwIoControlCode,
            IntPtr lpInBuffer,
            int nInBufferSize,
            [Out] byte[] lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        #endregion

        #region Hardware Safety & Liability Disclaimer

        private static Task<bool>? _disclaimerPending;
        private static Window? _disclaimerWindow;

        /// <summary>
        /// Turns brightness control on. Asks the safety question only when it was never accepted on this PC;
        /// otherwise it is just switched on. Returns true when the feature is active afterwards.
        /// </summary>
        public static Task<bool> EnsureEnabledAsync(Window? owner)
        {
            if (IsFeatureActive) return Task.FromResult(true);
            if (!LoadConfig().DisclaimerAccepted) return ShowDisclaimerDialogAsync(owner);
            TurnOn(LoadConfig());
            return Task.FromResult(true);
        }

        private static void TurnOn(ScreenBrightnessConfig cfg)
        {
            cfg.Enabled = true;
            SaveConfig(cfg);
            RegisterBrightnessHotkeys();
            NotifyStateChanged();
        }

        /// <summary>The safety question. Only one can be open: asking again brings it to the front and shares its answer.</summary>
        public static async Task<bool> ShowDisclaimerDialogAsync(Window? owner = null)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                return await Dispatcher.UIThread.InvokeAsync(() => ShowDisclaimerDialogAsync(owner));
            }

            if (_disclaimerPending is not { IsCompleted: false })
            {
                _disclaimerPending = AskDisclaimerAsync(owner);
            }
            else
            {
                _disclaimerWindow?.Activate();
            }
            return await _disclaimerPending;
        }

        private const string DisclaimerDetails =
            "The Screen Brightness feature communicates directly with your physical monitor's internal scaler microcontroller over the GPU I2C bus via VESA DDC/CI (Monitor Control Command Set) and laptop display drivers.\n\n" +
            "Please understand and acknowledge the following:\n" +
            "1. Display microcontrollers, scalers, and firmware vary widely by manufacturer and panel type. Some monitors may occasionally be sensitive to hardware DDC/CI commands.\n" +
            "2. KEYPULSE AND ITS DEVELOPERS PROVIDE THIS SOFTWARE STRICTLY \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED.\n" +
            "3. THE AUTHORS AND CONTRIBUTORS ACCEPT NO LIABILITY FOR ANY DIRECT, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL HARDWARE DAMAGE, SCALER LOCKUPS, WEAR, OR LOSS OF USE.\n" +
            "4. Many monitors save every brightness/contrast change to a small internal memory (NVRAM/EEPROM) that supports a limited number of writes. Very frequent changes over a long time may wear it. To minimize this, KeyPulse only sends brightness (VCP 0x10) and contrast (VCP 0x12), reads the monitor first and skips values it already has, writes held-key / slider changes only once they settle, never auto-retries a monitor that refuses a command, and never writes to a monitor whose range it could not read.\n" +
            "5. You can completely disable this feature at any time in Settings. When disabled, KeyPulse completely halts all display queries, DDC/CI communications, and background monitor processes.\n\n" +
            "Do you understand these risks and accept these terms to activate hardware display control?";

        private static async Task<bool> AskDisclaimerAsync(Window? owner)
        {
            bool accepted = false;
            var muted = ScreenBrightnessOverlayWindow.AppBrush("AppTextMutedBrush", "#CBD5E1");
            var primary = ScreenBrightnessOverlayWindow.AppBrush("AppTextPrimaryBrush", "#F8FAFC");
            var dialog = new Window
            {
                Title = "KeyPulse — Turn on brightness control?",
                Width = 540,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                Icon = owner?.Icon,
                Background = ScreenBrightnessOverlayWindow.AppBrush("AppSurfaceBrush", "#0F172A")
            };

            var mainPanel = new StackPanel { Margin = new Thickness(24), Spacing = 14 };
            mainPanel.Children.Add(new TextBlock { Text = "Turn on brightness control?", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = primary });
            foreach (var (title, text) in new[]
            {
                ("What it does", "KeyPulse changes your monitor's own brightness and contrast, as if you pressed the buttons on the monitor."),
                ("The small risk", "Monitors differ. A few may react oddly or stop responding, and changing brightness very often for years could wear a monitor's memory. KeyPulse is careful, but there is no warranty: you use this at your own risk."),
                ("How to stop", "Turn it off any time in Settings > Features. KeyPulse then leaves your monitors alone.")
            })
            {
                var point = new StackPanel { Spacing = 2 };
                point.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = primary });
                point.Children.Add(new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = muted });
                mainPanel.Children.Add(point);
            }

            mainPanel.Children.Add(ThemeBrushes.StyleExpander(new Expander
            {
                Header = "Full details (the terms you accept)",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new ScrollViewer
                {
                    MaxHeight = 220,
                    Content = new TextBlock { Text = DisclaimerDetails, FontSize = 12, LineHeight = 18, Foreground = muted, TextWrapping = TextWrapping.Wrap }
                }
            }));

            var cancelBtn = new Button { Content = "Not now", Classes = { "Secondary" }, MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center };
            var acceptBtn = new Button { Content = "Accept & turn on", Classes = { "Primary" }, MinWidth = 150, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancelBtn.Click += (_, _) => dialog.Close();
            acceptBtn.Click += (_, _) => { accepted = true; dialog.Close(); };
            dialog.KeyDown += (_, ke) =>
            {
                if (ke.Key != Avalonia.Input.Key.Escape) return;
                ke.Handled = true;
                dialog.Close();
            };
            mainPanel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 12,
                Children = { cancelBtn, acceptBtn }
            });
            dialog.Content = mainPanel;

            _disclaimerWindow = dialog;
            try { await ConfirmDialog.ShowAsync(dialog, owner); }
            finally { _disclaimerWindow = null; }

            // The question is only asked while the feature is off, so "Not now" has nothing to undo.
            if (!accepted) return false;
            var cfg = LoadConfig();
            cfg.DisclaimerAccepted = true;
            TurnOn(cfg);
            return true;
        }

        #endregion
    }
}
