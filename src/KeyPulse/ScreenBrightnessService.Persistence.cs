using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace KeyPulse
{
    /// <summary>
    /// How screen_brightness.json (brightness, presets, keys and the crosshair) is read and written.
    /// Saving: the JSON is made at once, but written by a background worker, so a locked or slow disk never
    /// freezes the window. A save that fails stays queued, is retried, and is reported once through
    /// <see cref="SaveFailed"/>. Reading: a busy file is never replaced, and a damaged one is copied aside first.
    /// </summary>
    public static partial class ScreenBrightnessService
    {
        private enum ConfigReadState { Missing, Ok, Locked, Damaged }

        private sealed record PendingSave(string Json, string Path, string BackupPath, long Seq);

        private static readonly bool IsTestHost = ConfigStore.IsTestExecutionEnvironment();

        /// <summary>Tests save at once (and see the result); set to true to test the background writer.</summary>
        internal static bool? BackgroundSavesForTesting { get; set; }
        private static bool UseBackgroundSaves => BackgroundSavesForTesting ?? !IsTestHost;

        private static readonly object PendingSaveLock = new();
        private static readonly object DiskWriteLock = new();
        private static PendingSave? _pendingSave;
        private static long _saveSeq;
        private static long _lastWrittenSeq;
        private static bool _saveDrainRunning;
        private static int _saveFailureActive;
        private static Timer? _saveRetryTimer;
        internal static int SaveRetryDelayMs = 10_000;

        /// <summary>Raised (any thread) once when saving starts to fail; the argument says why.</summary>
        public static event Action<string>? SaveFailed;

        /// <summary>Raised (any thread) when a save works again after <see cref="SaveFailed"/>.</summary>
        public static event Action? SaveRecovered;

        /// <summary>True while the settings file exists but cannot be used: nothing is saved, so nothing is lost.</summary>
        private static bool _configReadOnly;
        private static long _nextReadRetryTick;
        private static string? _loadNotice;

        /// <summary>Raised (any thread) when <see cref="ConsumeLoadNotice"/> has something new to tell.</summary>
        public static event Action? LoadNoticeAvailable;

        /// <summary>Plain-language message about a damaged or busy settings file, given out once; null = all fine.</summary>
        public static string? ConsumeLoadNotice() => Interlocked.Exchange(ref _loadNotice, null);

        private static void SetLoadNotice(string text)
        {
            Interlocked.Exchange(ref _loadNotice, text);
            // Never on this thread: the caller holds ConfigLock.
            ThreadPool.QueueUserWorkItem(_ => { try { LoadNoticeAvailable?.Invoke(); } catch { } });
        }

        // ---- Reading ------------------------------------------------------------------------------------

        private static ScreenBrightnessConfig LoadConfigFromDiskLocked()
        {
            bool wasReadOnly = _configReadOnly;
            var primaryState = ReadConfigFile(ConfigFilePath, out var loaded);
            if (primaryState == ConfigReadState.Ok)
            {
                _configReadOnly = false;
                NormalizeConfig(loaded!);
                return loaded!;
            }

            var backupState = ReadConfigFile(BackupConfigFilePath, out var backup);

            if (primaryState == ConfigReadState.Locked || backupState == ConfigReadState.Locked)
            {
                // Another program has the file open. Use the last good copy (or defaults) for now, write nothing,
                // and look again a little later (see GetLiveConfigLocked).
                _configReadOnly = true;
                _nextReadRetryTick = Environment.TickCount64 + 3000;
                if (!wasReadOnly)
                {
                    SetLoadNotice("KeyPulse can't open its brightness and crosshair settings because another program is using the file. "
                        + "Nothing was changed or deleted. KeyPulse keeps trying; changes you make now are not saved until it works.");
                }
                return Normalized(backup);
            }

            string? kept = null;
            bool safe = primaryState != ConfigReadState.Damaged || TryKeepDamagedCopy(ConfigFilePath, out kept);
            if (safe && backupState == ConfigReadState.Damaged) safe = TryKeepDamagedCopy(BackupConfigFilePath, out var keptBackup) && (kept ??= keptBackup) != null;
            if (!safe)
            {
                _configReadOnly = true;
                _nextReadRetryTick = long.MaxValue;
                SetLoadNotice("Your brightness and crosshair settings file is damaged and could not be copied to a safe place, so KeyPulse leaves it alone. Changes you make now are not saved.");
                return Normalized(backup);
            }

            _configReadOnly = false;
            var result = Normalized(backup);
            if (kept != null)
            {
                Program.LogDebug("[ScreenBrightness] Settings file damaged; kept as " + kept);
                SetLoadNotice((backup != null
                    ? "Your brightness and crosshair settings file was damaged, so KeyPulse went back to the last good copy."
                    : "Your brightness and crosshair settings file was damaged, so those settings start fresh. If you exported a backup, import it in Settings > Backup & updates.")
                    + "\n\nThe damaged file was kept as:\n" + kept);
            }
            if (backup == null || kept != null) SaveConfigInternal(result);
            return result;
        }

        private static ScreenBrightnessConfig Normalized(ScreenBrightnessConfig? config)
        {
            config ??= CreateDefaultConfig();
            NormalizeConfig(config);
            return config;
        }

        private static ConfigReadState ReadConfigFile(string path, out ScreenBrightnessConfig? config)
        {
            config = null;
            string json;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!File.Exists(path)) return ConfigReadState.Missing;
                    json = File.ReadAllText(path);
                    break;
                }
                catch (FileNotFoundException) { return ConfigReadState.Missing; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= 4)
                    {
                        Program.LogDebug("[ScreenBrightness] Settings file could not be opened: " + ex.Message);
                        return ConfigReadState.Locked;
                    }
                    Thread.Sleep(30);
                }
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(json))
                    config = JsonSerializer.Deserialize(json, AppConfigJsonContext.Default.ScreenBrightnessConfig);
            }
            catch (JsonException) { }
            return config != null ? ConfigReadState.Ok : ConfigReadState.Damaged;
        }

        private static bool TryKeepDamagedCopy(string path, out string? keptPath)
        {
            keptPath = Path.Combine(AppDataFolder, $"{Path.GetFileNameWithoutExtension(path)}.damaged-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            try
            {
                File.Copy(path, keptPath, overwrite: false);
                return true;
            }
            catch (Exception ex)
            {
                Program.LogDebug("[ScreenBrightness] Damaged settings file could not be copied aside: " + ex.Message);
                return false;
            }
        }

        // ---- Writing ------------------------------------------------------------------------------------

        /// <summary>Saves and waits for the disk, for callers that must report the real result (import).</summary>
        public static bool SaveConfigNow(ScreenBrightnessConfig config) => SaveConfigCore(config, now: true);

        /// <param name="now">false: hand the file to the background writer (returns true once queued).</param>
        private static bool SaveConfigInternal(ScreenBrightnessConfig config, bool now = false)
        {
            if (_configReadOnly) return false;

            PendingSave save;
            bool background = UseBackgroundSaves && !now;
            try
            {
                var json = JsonSerializer.Serialize(config, AppConfigJsonContext.Default.ScreenBrightnessConfig);
                if (string.IsNullOrWhiteSpace(json)) return false;
                lock (PendingSaveLock)
                {
                    save = new PendingSave(json, ConfigFilePath, BackupConfigFilePath, ++_saveSeq);
                    if (background) _pendingSave = save;
                }
            }
            catch (Exception ex)
            {
                LogDdc($"[CONFIG] Error saving config: {ex.Message}");
                return false;
            }

            if (background)
            {
                StartSaveDrain();
                return true;
            }

            if (!WriteConfigFiles(save, out var error))
            {
                ReportSaveFailed(error);
                return false;
            }
            lock (PendingSaveLock)
            {
                if (_pendingSave != null && _pendingSave.Seq < save.Seq) _pendingSave = null;
            }
            ReportSaveWorked();
            return true;
        }

        private static void StartSaveDrain()
        {
            lock (PendingSaveLock)
            {
                if (_saveDrainRunning || _pendingSave == null) return;
                _saveDrainRunning = true;
            }
            ThreadPool.QueueUserWorkItem(_ => DrainSaves());
        }

        private static void DrainSaves()
        {
            while (true)
            {
                PendingSave save;
                lock (PendingSaveLock)
                {
                    if (_pendingSave == null)
                    {
                        // Cleared under the same lock that queues, so no save can slip in between.
                        _saveDrainRunning = false;
                        return;
                    }
                    save = _pendingSave;
                }

                if (WriteConfigFiles(save, out var error))
                {
                    lock (PendingSaveLock)
                    {
                        if (_pendingSave?.Seq == save.Seq) _pendingSave = null;
                    }
                    ReportSaveWorked();
                    continue;
                }

                lock (PendingSaveLock) _saveDrainRunning = false;
                ReportSaveFailed(error);
                var retry = new Timer(_ => StartSaveDrain(), null, SaveRetryDelayMs, Timeout.Infinite);
                Interlocked.Exchange(ref _saveRetryTimer, retry)?.Dispose();
                return;
            }
        }

        private static void ReportSaveFailed(string error)
        {
            if (Interlocked.Exchange(ref _saveFailureActive, 1) == 1) return;
            try { SaveFailed?.Invoke(error); } catch { }
        }

        private static void ReportSaveWorked()
        {
            if (Interlocked.Exchange(ref _saveFailureActive, 0) == 0) return;
            try { SaveRecovered?.Invoke(); } catch { }
        }

        private static bool WriteConfigFiles(PendingSave save, out string error)
        {
            error = string.Empty;
            lock (DiskWriteLock)
            {
                if (save.Seq < _lastWrittenSeq) return true; // a newer save is already on disk
                try
                {
                    var dir = Path.GetDirectoryName(save.Path)!;
                    Directory.CreateDirectory(dir);
                    DeleteStaleTempFiles(dir);

                    bool saved = false;
                    for (int attempt = 0; attempt < 10; attempt++)
                    {
                        if (AtomicFileWriter.WriteAtomic(save.Path, save.Json, out error))
                        {
                            saved = true;
                            break;
                        }
                        Thread.Sleep(30 * (attempt + 1));
                    }

                    if (!saved)
                    {
                        DeleteStaleTempFiles(dir);
                        return false;
                    }
                    _lastWrittenSeq = save.Seq;

                    for (int attempt = 0; attempt < 5; attempt++)
                    {
                        if (AtomicFileWriter.WriteAtomic(save.BackupPath, save.Json, out _)) break;
                        Thread.Sleep(20);
                    }
                    error = string.Empty;
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    LogDdc($"[CONFIG] Error saving config: {ex.Message}");
                    return false;
                }
            }
        }

        private static void DeleteStaleTempFiles(string dir)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "screen_brightness*.tmp"))
                {
                    try { File.Delete(f); } catch { }
                }
            }
            catch { }
        }

        /// <summary>Hands the current settings to the writer (levels changed by a drag live only in memory until then).</summary>
        public static void FlushConfig()
        {
            lock (ConfigLock)
            {
                if (_cachedConfig != null) SaveConfigInternal(_cachedConfig);
            }
        }

        /// <summary>Writes everything to disk before returning. Call before the process ends.</summary>
        public static void FlushConfigToDisk()
        {
            lock (ConfigLock)
            {
                if (_cachedConfig != null) SaveConfigInternal(_cachedConfig, now: true);
            }
        }
    }
}
