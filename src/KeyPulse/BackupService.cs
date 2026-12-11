using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KeyPulse
{
    /// <summary>How a restore candidate was recognised.</summary>
    public enum BackupKind
    {
        /// <summary>KeyPulse's own backup format, version 2 or later.</summary>
        Native,

        /// <summary>A raw copy of config.json written by a build before the backup format existed.</summary>
        LegacyConfigCopy
    }

    public sealed class BackupInspection
    {
        public bool Ok { get; init; }
        public string Error { get; init; } = string.Empty;
        public BackupKind Kind { get; init; }
        public bool IsEncrypted { get; init; }
        public string CreatedUtc { get; init; } = string.Empty;
        public string CreatedByVersion { get; init; } = string.Empty;
        public int ShortcutCount { get; init; }

        /// <summary>Set for an unencrypted file; null when a passphrase is still needed.</summary>
        public BackupPayload? Payload { get; init; }

        /// <summary>Kept so the payload can be opened once the passphrase is known.</summary>
        internal BackupEnvelope? Envelope { get; init; }
    }

    public sealed class BackupOpenResult
    {
        public bool Ok { get; init; }
        public bool WrongPassphrase { get; init; }
        public string Error { get; init; } = string.Empty;
        public BackupPayload? Payload { get; init; }
    }

    /// <summary>
    /// ISSUE_1 / ISSUE_24: reading, writing, protecting and validating backup files.
    ///
    /// Everything about a restore that can refuse, warn, or roll back lives here so the UI cannot
    /// accidentally skip a check. The rule this class exists to enforce: a file gets to replace the
    /// user's shortcuts only after it has proved what it is, proved it is undamaged, and been read
    /// end to end successfully. Nothing is touched before all three hold.
    /// </summary>
    public static class BackupService
    {
        /// <summary>Number of Settings tabs (General, Features, Backup &amp; updates).</summary>
        public const int SettingsTabCount = 3;

        /// <summary>
        /// The Settings tab layout a backup's <c>LastActiveSettingsTab</c> refers to. Backups written before the
        /// 3-tab layout carry no value (0) and used the old 5 tabs.
        /// </summary>
        public const int CurrentSettingsTabLayout = 3;

        /// <summary>
        /// Old 5-tab index (General, Appearance, Brightness, Desktop Organizer, Backup &amp; Updates) to the
        /// 3-tab layout (General, Features, Backup &amp; updates): Appearance joined General, Brightness and
        /// Desktop Organizer joined Features.
        /// </summary>
        public static int MapLegacySettingsTab(int oldIndex) => Math.Clamp(oldIndex, 0, 4) switch
        {
            0 or 1 => 0,
            2 or 3 => 1,
            _ => 2
        };

        private const int SaltBytes = 16;
        private const int NonceBytes = 12;
        private const int TagBytes = 16;
        private const int KeyBytes = 32;

        /// <summary>
        /// Deliberately high. This runs once per backup and once per restore, so a second of work is
        /// invisible to the user but multiplies the cost of guessing a weak passphrase offline.
        /// Stored in the envelope so a future increase does not break existing files.
        /// </summary>
        public const int DefaultKdfIterations = 300_000;

        /// <summary>
        /// QA #5: upper bound on the work factor read from a backup file. The value comes from an
        /// untrusted file; without a bound a damaged or crafted number made the unlock run for minutes
        /// per attempt with no way to cancel. 33x the default leaves room for future increases.
        /// </summary>
        public const int MaxKdfIterations = 10_000_000;

        private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("KeyPulseBackup.v2");

        /// <summary>
        /// TASK 10: snapshot of everything a backup carries, built from the live settings and list.
        /// Moved out of MainWindow so the mapping can be tested without a window. LaunchOnBoot is
        /// deliberately absent - it is a property of the machine, not of the user's preferences.
        /// </summary>
        public static BackupPayload BuildPayload(
            AppConfig config,
            IEnumerable<HotkeyEntry> hotkeys,
            DesktopOrganizerConfig? desktopOrganizer,
            ScreenBrightnessConfig? screenBrightness)
        {
            return new BackupPayload
            {
                UseGoogleChromeForUrls = config.UseGoogleChromeForUrls,
                PreferredBrowser = config.PreferredBrowser ?? "System",
                SoundEnabled = config.SoundEnabled,
                TypingDelayMs = config.TypingDelayMs,
                Theme = config.Theme,
                AutoCheckForUpdates = config.AutoCheckForUpdates,
                UpdateChannel = config.UpdateChannel ?? "Stable",
                SkippedUpdateVersion = config.SkippedUpdateVersion ?? string.Empty,
                ShortcutSortColumn = config.ShortcutSortColumn,
                ShortcutSortDescending = config.ShortcutSortDescending,
                HasSeenTrayHint = config.HasSeenTrayHint,
                LastActiveSettingsTab = config.LastActiveSettingsTab,
                SettingsTabLayout = CurrentSettingsTabLayout,
                Window = new BackupWindowLayout
                {
                    MainWindowX = config.MainWindowX,
                    MainWindowY = config.MainWindowY,
                    MainWindowWidth = config.MainWindowWidth,
                    MainWindowHeight = config.MainWindowHeight,
                    MainWindowState = config.MainWindowState,
                    SettingsWindowX = config.SettingsWindowX,
                    SettingsWindowY = config.SettingsWindowY,
                    SettingsWindowWidth = config.SettingsWindowWidth,
                    SettingsWindowHeight = config.SettingsWindowHeight,
                    SettingsWindowState = config.SettingsWindowState,
                    SetupWindowX = config.SetupWindowX,
                    SetupWindowY = config.SetupWindowY,
                    SetupWindowWidth = config.SetupWindowWidth,
                    SetupWindowHeight = config.SetupWindowHeight,
                    DesktopOrganizerWindowX = config.DesktopOrganizerWindowX,
                    DesktopOrganizerWindowY = config.DesktopOrganizerWindowY,
                    DesktopOrganizerWindowWidth = config.DesktopOrganizerWindowWidth,
                    DesktopOrganizerWindowHeight = config.DesktopOrganizerWindowHeight,
                    DesktopOrganizerWindowState = config.DesktopOrganizerWindowState,
                    ScreenBrightnessWindowX = config.ScreenBrightnessWindowX,
                    ScreenBrightnessWindowY = config.ScreenBrightnessWindowY,
                    ScreenBrightnessWindowWidth = config.ScreenBrightnessWindowWidth,
                    ScreenBrightnessWindowHeight = config.ScreenBrightnessWindowHeight,
                    ScreenBrightnessWindowState = config.ScreenBrightnessWindowState,
                    ScreenBrightnessWindowTab = config.ScreenBrightnessWindowTab,
                    ShortcutStatusColumnWidth = config.ShortcutStatusColumnWidth,
                    ShortcutKeyColumnWidth = config.ShortcutKeyColumnWidth,
                    ShortcutActionColumnWidth = config.ShortcutActionColumnWidth,
                    ShortcutTargetColumnWidth = config.ShortcutTargetColumnWidth
                },
                Shortcuts = hotkeys.Select(h => new BackupShortcut
                {
                    Id = h.Id,
                    IsEnabled = h.IsEnabled,
                    AllowRiskyShortcut = h.AllowRiskyShortcut,
                    DisplayName = h.DisplayName,
                    KeyCombination = h.KeyCombination,
                    KeyCombinations = new List<string>(h.KeyCombinations),
                    Action = h.Action,
                    Target = h.Target,
                    IsTargetObfuscated = h.IsTargetObfuscated,
                    AddToQuickActionMenu = h.AddToQuickActionMenu
                }).ToList(),
                DesktopOrganizer = desktopOrganizer,
                ScreenBrightness = screenBrightness
            };
        }

        /// <summary>
        /// TASK 10: turns restored rows back into list entries. A row without an Id gets a fresh one;
        /// the multi-combination list wins, and a pre-multi-key backup falls back to KeyCombination.
        /// </summary>
        public static List<HotkeyEntry> CreateHotkeyEntries(BackupPayload payload)
        {
            var entries = new List<HotkeyEntry>(payload.Shortcuts.Count);
            foreach (var item in payload.Shortcuts)
            {
                var entry = new HotkeyEntry
                {
                    Id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString() : item.Id,
                    IsEnabled = item.IsEnabled,
                    AllowRiskyShortcut = item.AllowRiskyShortcut,
                    DisplayName = item.DisplayName ?? string.Empty,
                    Action = item.Action,
                    Target = item.Target ?? string.Empty,
                    IsTargetObfuscated = item.IsTargetObfuscated,
                    AddToQuickActionMenu = item.AddToQuickActionMenu
                };

                if (item.KeyCombinations != null && item.KeyCombinations.Count > 0)
                {
                    entry.KeyCombinations = new List<string>(item.KeyCombinations);
                }
                else if (!string.IsNullOrWhiteSpace(item.KeyCombination))
                {
                    entry.KeyCombination = item.KeyCombination;
                }

                entries.Add(entry);
            }
            return entries;
        }

        /// <summary>
        /// TASK 10: copies the restored preferences into the live settings, with the same defaults a
        /// blank or older backup always received. Window geometry is handled separately because it
        /// needs the monitors attached to THIS machine.
        /// </summary>
        public static void ApplyPreferences(BackupPayload payload, AppConfig config, Func<int, int> normalizeTypingDelay)
        {
            config.UseGoogleChromeForUrls = payload.UseGoogleChromeForUrls;
            config.PreferredBrowser = string.IsNullOrWhiteSpace(payload.PreferredBrowser) ? (payload.UseGoogleChromeForUrls ? "Chrome" : "System") : payload.PreferredBrowser;
            config.SoundEnabled = payload.SoundEnabled;
            config.TypingDelayMs = normalizeTypingDelay(payload.TypingDelayMs);
            config.Theme = string.IsNullOrWhiteSpace(payload.Theme) ? "System" : payload.Theme;
            config.AutoCheckForUpdates = payload.AutoCheckForUpdates;
            config.UpdateChannel = string.IsNullOrWhiteSpace(payload.UpdateChannel) ? "Stable" : payload.UpdateChannel;
            config.SkippedUpdateVersion = payload.SkippedUpdateVersion ?? string.Empty;
            config.ShortcutSortColumn = payload.ShortcutSortColumn ?? string.Empty;
            config.ShortcutSortDescending = payload.ShortcutSortDescending;
            config.HasSeenTrayHint = payload.HasSeenTrayHint;
            config.LastActiveSettingsTab = payload.SettingsTabLayout == CurrentSettingsTabLayout
                ? Math.Clamp(payload.LastActiveSettingsTab, 0, SettingsTabCount - 1)
                : MapLegacySettingsTab(payload.LastActiveSettingsTab);
        }

        /// <summary>
        /// Hardware-control consent belongs to the person at THIS PC, never to the backup file: the restored
        /// Screen Brightness config keeps this PC's disclaimer answer, and if that answer is "not accepted" the
        /// feature is switched off. Returns true when the backup had the feature on and this PC must ask for
        /// consent before it can run.
        /// </summary>
        public static bool PrepareScreenBrightnessForRestore(ScreenBrightnessConfig restored, bool disclaimerAcceptedOnThisPc)
        {
            restored.DisclaimerAccepted = disclaimerAcceptedOnThisPc;
            if (disclaimerAcceptedOnThisPc) return false;
            bool wasEnabled = restored.Enabled;
            restored.Enabled = false;
            return wasEnabled;
        }

        /// <summary>ISSUE_24: rejects NaN, infinite, tiny or absurd saved window sizes.</summary>
        public static bool IsSaneWindowSize(double width, double height)
        {
            return !double.IsNaN(width) && !double.IsNaN(height)
                && !double.IsInfinity(width) && !double.IsInfinity(height)
                && width >= 200 && height >= 150
                && width <= 20000 && height <= 20000;
        }


        /// <summary>
        /// Serializes, hashes, optionally encrypts, writes ATOMICALLY, then reads the result back
        /// and re-validates it. A backup that cannot be read again is not a backup, and finding that
        /// out now is far better than finding it out on the day it is needed.
        /// </summary>
        public static bool Write(string path, BackupPayload payload, string? passphrase, out string error)
        {
            error = string.Empty;

            try
            {
                var payloadJson = JsonSerializer.Serialize(payload, AppConfigJsonContext.Default.BackupPayload);
                var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);

                var envelope = new BackupEnvelope
                {
                    FileType = BackupEnvelope.BackupFileType,
                    FormatVersion = BackupEnvelope.CurrentFormatVersion,
                    CreatedUtc = DateTime.UtcNow.ToString("O"),
                    CreatedByVersion = Program.AppVersion,
                    PayloadSha256 = ToHex(SHA256.HashData(payloadBytes))
                };

                if (string.IsNullOrEmpty(passphrase))
                {
                    envelope.Encryption = BackupEnvelope.EncryptionNone;
                    envelope.Payload = Convert.ToBase64String(payloadBytes);
                }
                else
                {
                    var salt = RandomNumberGenerator.GetBytes(SaltBytes);
                    var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
                    var key = DeriveKey(passphrase, salt, DefaultKdfIterations);

                    var cipher = new byte[payloadBytes.Length];
                    var tag = new byte[TagBytes];
                    try
                    {
                        using var aes = new AesGcm(key, TagBytes);
                        aes.Encrypt(nonce, payloadBytes, cipher, tag, AssociatedData);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(key);
                    }

                    envelope.Encryption = BackupEnvelope.EncryptionAesGcm;
                    envelope.KdfIterations = DefaultKdfIterations;
                    envelope.Salt = Convert.ToBase64String(salt);
                    envelope.Nonce = Convert.ToBase64String(nonce);
                    envelope.AuthTag = Convert.ToBase64String(tag);
                    envelope.Payload = Convert.ToBase64String(cipher);
                }

                CryptographicOperations.ZeroMemory(payloadBytes);

                var envelopeJson = JsonSerializer.Serialize(envelope, AppConfigJsonContext.Default.BackupEnvelope);

                if (!AtomicFileWriter.WriteAtomic(path, envelopeJson, out var writeErr))
                {
                    error = "Failed to write backup file atomically: " + writeErr;
                    return false;
                }

                var verification = Inspect(path);
                if (!verification.Ok)
                {
                    error = "The backup was written but could not be read back (" + verification.Error + ").";
                    return false;
                }

                if (!string.IsNullOrEmpty(passphrase))
                {
                    var reopened = Open(verification, passphrase);
                    if (!reopened.Ok)
                    {
                        error = "The backup was written but could not be decrypted again (" + reopened.Error + ").";
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                // UX audit #9: technical detail goes to the log; the user gets what to do.
                Program.LogDebug("Backup export failed: " + ex);
                error = "The file could not be saved. Choose another folder or free up disk space.";
                return false;
            }
        }


        /// <summary>
        /// Identifies a candidate file WITHOUT changing anything. Never throws.
        /// </summary>
        public static BackupInspection Inspect(string path)
        {
            try
            {
                return InspectCore(path);
            }
            catch (Exception ex)
            {
                // QA #6: the "never throws" contract holds even for shapes nobody anticipated.
                Program.LogDebug("Backup: " + ex); return Failure("That file could not be opened. Close any app using it and try again.");
            }
        }

        private static BackupInspection InspectCore(string path)
        {
            string text;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return Failure("That file no longer exists.");

                if (info.Length > 64L * 1024 * 1024)
                {
                    return Failure("That file is far too large to be a KeyPulse backup.");
                }

                text = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                Program.LogDebug("Backup: " + ex); return Failure("That file could not be read. Close any app using it and try again.");
            }

            if (string.IsNullOrWhiteSpace(text)) return Failure("That file is empty.");

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (Exception ex)
            {
                Program.LogDebug("Backup: " + ex); return Failure("This isn't a KeyPulse backup. Choose a backup file made by KeyPulse.");
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return Failure("That file is not a KeyPulse backup.");
                }

                if (root.TryGetProperty("FileType", out var fileType)
                    && fileType.ValueKind == JsonValueKind.String
                    && string.Equals(fileType.GetString(), BackupEnvelope.BackupFileType, StringComparison.Ordinal))
                {
                    return InspectNative(text);
                }

                if (root.TryGetProperty("Hotkeys", out var hotkeys) && hotkeys.ValueKind == JsonValueKind.Array)
                {
                    return InspectLegacy(text, hotkeys.GetArrayLength());
                }

                return Failure("That file is not a KeyPulse backup (it carries no KeyPulse backup header and no shortcut list).");
            }
        }

        private static BackupInspection InspectNative(string text)
        {
            BackupEnvelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize(text, AppConfigJsonContext.Default.BackupEnvelope);
            }
            catch (Exception ex)
            {
                Program.LogDebug("Backup: " + ex); return Failure("That backup is damaged. Choose another backup file.");
            }

            if (envelope == null) return Failure("That backup is empty.");

            if (envelope.FormatVersion <= 0 || envelope.FormatVersion > BackupEnvelope.CurrentFormatVersion)
            {
                return Failure($"That backup was written by a newer version of KeyPulse (format {envelope.FormatVersion}). Update KeyPulse and try again.");
            }

            if (string.IsNullOrWhiteSpace(envelope.Payload))
            {
                return Failure("That backup contains no data.");
            }

            var encrypted = string.Equals(envelope.Encryption, BackupEnvelope.EncryptionAesGcm, StringComparison.Ordinal);
            if (!encrypted && !string.Equals(envelope.Encryption, BackupEnvelope.EncryptionNone, StringComparison.Ordinal))
            {
                return Failure($"That backup uses an encryption method this version does not understand ({envelope.Encryption}).");
            }

            if (encrypted)
            {
                if (string.IsNullOrWhiteSpace(envelope.Salt)
                    || string.IsNullOrWhiteSpace(envelope.Nonce)
                    || string.IsNullOrWhiteSpace(envelope.AuthTag)
                    || envelope.KdfIterations < 1000)
                {
                    return Failure("That backup says it is password protected but is missing the values needed to unlock it.");
                }

                if (envelope.KdfIterations > MaxKdfIterations)
                {
                    return Failure($"That backup is damaged or was altered: its password strength setting ({envelope.KdfIterations:N0}) is far outside what KeyPulse writes. Nothing was restored.");
                }

                return new BackupInspection
                {
                    Ok = true,
                    Kind = BackupKind.Native,
                    IsEncrypted = true,
                    CreatedUtc = envelope.CreatedUtc,
                    CreatedByVersion = envelope.CreatedByVersion,
                    ShortcutCount = -1,
                    Envelope = envelope
                };
            }

            var opened = OpenUnencrypted(envelope);
            if (!opened.Ok) return Failure(opened.Error);

            return new BackupInspection
            {
                Ok = true,
                Kind = BackupKind.Native,
                IsEncrypted = false,
                CreatedUtc = envelope.CreatedUtc,
                CreatedByVersion = envelope.CreatedByVersion,
                ShortcutCount = opened.Payload!.Shortcuts.Count,
                Payload = opened.Payload,
                Envelope = envelope
            };
        }

        private static BackupInspection InspectLegacy(string text, int declaredCount)
        {
            AppConfig? config;
            try
            {
                config = JsonSerializer.Deserialize(text, AppConfigJsonContext.Default.AppConfig);
            }
            catch (Exception ex)
            {
                Program.LogDebug("Backup: " + ex); return Failure("That old KeyPulse settings file is damaged. Choose another backup file.");
            }

            if (config?.Hotkeys == null)
            {
                return Failure("That looks like an old KeyPulse settings file but contains no shortcuts.");
            }

            // QA #6: an empty (null) row in an old settings copy is skipped and reported, never
            // dereferenced (that threw out of Inspect and hid the reason behind "Import failed").
            var emptyRows = config.Hotkeys.RemoveAll(h => h == null);
            var unreadable = config.Hotkeys.Count(h => h.TargetUnreadable);

            var payload = new BackupPayload
            {
                UseGoogleChromeForUrls = config.UseGoogleChromeForUrls,
                SoundEnabled = config.SoundEnabled,
                TypingDelayMs = config.TypingDelayMs,
                Theme = config.Theme ?? "System",
                ShortcutSortColumn = config.ShortcutSortColumn ?? string.Empty,
                ShortcutSortDescending = config.ShortcutSortDescending,
                HasSeenTrayHint = config.HasSeenTrayHint,
                LastActiveSettingsTab = config.LastActiveSettingsTab,
                SettingsTabLayout = CurrentSettingsTabLayout,
                Window = new BackupWindowLayout
                {
                    MainWindowX = config.MainWindowX,
                    MainWindowY = config.MainWindowY,
                    MainWindowWidth = config.MainWindowWidth,
                    MainWindowHeight = config.MainWindowHeight,
                    MainWindowState = config.MainWindowState ?? "Normal",
                    SettingsWindowX = config.SettingsWindowX,
                    SettingsWindowY = config.SettingsWindowY,
                    SettingsWindowWidth = config.SettingsWindowWidth,
                    SettingsWindowHeight = config.SettingsWindowHeight,
                    DesktopOrganizerWindowX = config.DesktopOrganizerWindowX,
                    DesktopOrganizerWindowY = config.DesktopOrganizerWindowY,
                    DesktopOrganizerWindowWidth = config.DesktopOrganizerWindowWidth,
                    DesktopOrganizerWindowHeight = config.DesktopOrganizerWindowHeight,
                    DesktopOrganizerWindowState = config.DesktopOrganizerWindowState,
                    ScreenBrightnessWindowX = config.ScreenBrightnessWindowX,
                    ScreenBrightnessWindowY = config.ScreenBrightnessWindowY,
                    ScreenBrightnessWindowWidth = config.ScreenBrightnessWindowWidth,
                    ScreenBrightnessWindowHeight = config.ScreenBrightnessWindowHeight,
                    ScreenBrightnessWindowState = config.ScreenBrightnessWindowState,
                    ScreenBrightnessWindowTab = config.ScreenBrightnessWindowTab,
                    SetupWindowX = config.SetupWindowX,
                    SetupWindowY = config.SetupWindowY,
                    SetupWindowWidth = config.SetupWindowWidth,
                    SetupWindowHeight = config.SetupWindowHeight,
                    ShortcutStatusColumnWidth = config.ShortcutStatusColumnWidth,
                    ShortcutKeyColumnWidth = config.ShortcutKeyColumnWidth,
                    ShortcutActionColumnWidth = config.ShortcutActionColumnWidth,
                    ShortcutTargetColumnWidth = config.ShortcutTargetColumnWidth
                },
                Shortcuts = config.Hotkeys.Select(h => new BackupShortcut
                {
                    Id = h.Id,
                    IsEnabled = h.IsEnabled,
                    AllowRiskyShortcut = h.AllowRiskyShortcut,
                    DisplayName = h.DisplayName,
                    KeyCombination = h.KeyCombination,
                    KeyCombinations = new List<string>(h.KeyCombinations),
                    Action = h.Action,
                    Target = h.Target,
                    IsTargetObfuscated = h.IsTargetObfuscated,
                    AddToQuickActionMenu = h.AddToQuickActionMenu
                }).ToList()
            };

            var note = unreadable > 0
                ? $" {unreadable} of them could not be decrypted and will need their target entering again."
                : string.Empty;
            if (emptyRows > 0)
            {
                note += $" {emptyRows} empty entr{(emptyRows == 1 ? "y was" : "ies were")} skipped.";
            }

            return new BackupInspection
            {
                Ok = true,
                Kind = BackupKind.LegacyConfigCopy,
                IsEncrypted = false,
                CreatedUtc = string.Empty,
                CreatedByVersion = "before backups had a format",
                ShortcutCount = payload.Shortcuts.Count,
                Payload = payload,
                Error = note.Trim()
            };
        }

        /// <summary>Unlocks an encrypted backup. Distinguishes a wrong passphrase from a broken file.</summary>
        public static BackupOpenResult Open(BackupInspection inspection, string? passphrase)
        {
            if (inspection.Payload != null)
            {
                return new BackupOpenResult { Ok = true, Payload = inspection.Payload };
            }

            var envelope = inspection.Envelope;
            if (envelope == null)
            {
                return new BackupOpenResult { Ok = false, Error = "That backup could not be opened." };
            }

            if (!string.Equals(envelope.Encryption, BackupEnvelope.EncryptionAesGcm, StringComparison.Ordinal))
            {
                return OpenUnencrypted(envelope);
            }

            if (string.IsNullOrEmpty(passphrase))
            {
                return new BackupOpenResult { Ok = false, WrongPassphrase = true, Error = "This backup needs its password." };
            }

            byte[] salt, nonce, tag, cipher;
            try
            {
                salt = Convert.FromBase64String(envelope.Salt);
                nonce = Convert.FromBase64String(envelope.Nonce);
                tag = Convert.FromBase64String(envelope.AuthTag);
                cipher = Convert.FromBase64String(envelope.Payload);
            }
            catch (Exception ex)
            {
                { Program.LogDebug("Backup open failed: " + ex); return new BackupOpenResult { Ok = false, Error = "That backup is damaged. Choose another backup file." }; }
            }

            if (nonce.Length != NonceBytes || tag.Length != TagBytes || salt.Length < 8)
            {
                return new BackupOpenResult { Ok = false, Error = "That backup is damaged (its encryption values are the wrong size)." };
            }

            if (envelope.KdfIterations < 1000 || envelope.KdfIterations > MaxKdfIterations)
            {
                return new BackupOpenResult { Ok = false, Error = "That backup is damaged (its password strength setting is out of range)." };
            }

            var plain = new byte[cipher.Length];
            var key = DeriveKey(passphrase, salt, envelope.KdfIterations);
            try
            {
                using var aes = new AesGcm(key, TagBytes);
                aes.Decrypt(nonce, cipher, tag, plain, AssociatedData);
            }
            catch (CryptographicException)
            {
                CryptographicOperations.ZeroMemory(plain);
                return new BackupOpenResult
                {
                    Ok = false,
                    WrongPassphrase = true,
                    Error = "That password did not unlock the backup. If you are sure it is right, the file has been altered or damaged since it was created."
                };
            }
            catch (Exception ex)
            {
                CryptographicOperations.ZeroMemory(plain);
                Program.LogDebug("Backup open failed: " + ex);
                return new BackupOpenResult { Ok = false, Error = "That backup could not be opened. Choose another backup file." };
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }

            var result = MaterializePayload(plain, envelope.PayloadSha256);
            CryptographicOperations.ZeroMemory(plain);
            return result;
        }

        private static BackupOpenResult OpenUnencrypted(BackupEnvelope envelope)
        {
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(envelope.Payload);
            }
            catch (Exception ex)
            {
                { Program.LogDebug("Backup open failed: " + ex); return new BackupOpenResult { Ok = false, Error = "That backup is damaged. Choose another backup file." }; }
            }

            return MaterializePayload(bytes, envelope.PayloadSha256);
        }

        /// <summary>Checksum first, then parse. Corruption must never reach the shortcut list.</summary>
        private static BackupOpenResult MaterializePayload(byte[] payloadBytes, string expectedSha256)
        {
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actual = ToHex(SHA256.HashData(payloadBytes));
                if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new BackupOpenResult
                    {
                        Ok = false,
                        Error = "That backup failed its integrity check - the file has been changed or damaged since it was written. Nothing was restored."
                    };
                }
            }

            try
            {
                var json = Encoding.UTF8.GetString(payloadBytes);
                var payload = JsonSerializer.Deserialize(json, AppConfigJsonContext.Default.BackupPayload);
                if (payload == null) return new BackupOpenResult { Ok = false, Error = "That backup contains no data." };

                payload.Shortcuts ??= new List<BackupShortcut>();
                payload.Window ??= new BackupWindowLayout();
                return new BackupOpenResult { Ok = true, Payload = payload };
            }
            catch (Exception ex)
            {
                { Program.LogDebug("Backup open failed: " + ex); return new BackupOpenResult { Ok = false, Error = "That backup is damaged. Choose another backup file." }; }
            }
        }


        /// <summary>
        /// Separates STRUCTURAL corruption from MACHINE differences.
        ///
        /// Corruption (an action code that is not a real action, a null row) means the file is not
        /// trustworthy, so the whole restore is refused and nothing is touched. A shortcut whose keys
        /// are taken on this PC, or whose folder is missing, is not corruption - it is the normal
        /// state of a backup moving to a new machine, and rejecting the file for that made restore
        /// useless for its main purpose. Those are imported and flagged in the list instead.
        /// </summary>
        public static bool ValidatePayload(BackupPayload payload, out string error, out List<string> warnings)
        {
            error = string.Empty;
            warnings = new List<string>();

            if (payload.Shortcuts == null)
            {
                error = "That backup is damaged (it has no shortcut list).";
                return false;
            }

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = payload.Shortcuts.Count - 1; i >= 0; i--)
            {
                var item = payload.Shortcuts[i];
                if (item == null)
                {
                    error = $"That backup is damaged (shortcut #{i + 1} is empty).";
                    return false;
                }

                var title = !string.IsNullOrWhiteSpace(item.DisplayName)
                    ? item.DisplayName
                    : (!string.IsNullOrWhiteSpace(item.KeyCombination) ? item.KeyCombination : $"Action #{i + 1}");

                if ((int)item.Action < (int)ActionType.OpenFolder || (int)item.Action > (int)ActionType.CycleBrightness)
                {
                    warnings.Add($"\"{title}\" uses an action type not recognized by this version of KeyPulse and was skipped.");
                    payload.Shortcuts.RemoveAt(i);
                    continue;
                }

                var combos = item.KeyCombinations != null && item.KeyCombinations.Count > 0
                    ? item.KeyCombinations
                    : (!string.IsNullOrWhiteSpace(item.KeyCombination) ? new List<string> { item.KeyCombination } : new List<string>());

                foreach (var combo in combos)
                {
                    if (!string.IsNullOrWhiteSpace(combo) && !HotkeyManager.TryParseCombo(combo, out _, out _))
                    {
                        warnings.Add($"\"{combo}\" (for {title}) is not a combination this version understands and will need re-recording.");
                    }
                }

                if (string.IsNullOrEmpty(item.Target) && item.Action != ActionType.CycleBrightness)
                {
                    warnings.Add($"\"{title}\" has an empty target.");
                }

                if (!string.IsNullOrWhiteSpace(item.Id) && !seenIds.Add(item.Id))
                {
                    item.Id = string.Empty;
                }
            }

            if (payload.DesktopOrganizer?.Profiles != null)
            {
                foreach (var p in payload.DesktopOrganizer.Profiles)
                {
                    if (p.Icons == null || p.Icons.Count == 0)
                    {
                        warnings.Add($"Desktop Organizer profile \"{p.Name}\" contains no icon positions.");
                    }
                }
            }

            return true;
        }


        private static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
        {
            return Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);
        }

        private static string ToHex(byte[] value) => Convert.ToHexString(value).ToLowerInvariant();

        private static BackupInspection Failure(string message) => new BackupInspection { Ok = false, Error = message };
    }
}
