# KeyPulse - Entry Point (READ FIRST)

> [!IMPORTANT]
> **MANDATORY FOR EVERY AI AGENT AND ENGINEER:** read this whole file before any change, then open ONLY the architecture file(s) the routing tables below send you to. Each fact lives in exactly one file.

## 1. Project overview
**KeyPulse** is a fast, lightweight Windows hotkey manager for power users.
- **Tech stack**: C# 13, .NET 9 (`net9.0-windows`), Avalonia UI 12.1.
- **Compilation**: single-file NativeAOT (no .NET runtime dependency). The NativeAOT link step needs the MSVC linker; see [dev-workflow-release.md](architecture/dev-workflow-release.md) > Release prerequisites.
- **OS target**: Windows x64 only (heavy Win32 P/Invoke).

## 2. Global directives (apply to every change)
- **Changelogs**: record every technical change under `## [Unreleased]` in [changes.md](changes.md); add plain-English user impact under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md). `build.cmd` stamps both sections with the release version. If you change a behaviour described in an architecture file, update that file in the same change.
- **NEVER use reflection**: NativeAOT app. Use source generators for JSON, Regex, or interop.
- **NEVER allow Dev Mode (`Program.IsDevMode` / `DEVDATA_01`) to read or write `%APPDATA%\KeyPulse`, `%LOCALAPPDATA%\Programs\KeyPulse`, `HKCU\...\Run\KeyPulse`, or `KeyPulse_AdminTask`.** All dev state, runtime DLLs, logs, mutexes, events, and IPC pipes stay under `%LOCALAPPDATA%\KeyPulse_DEV`, `%TMP%\KeyPulse_DEV`, and `_DEV`-suffixed kernel objects.
- **NEVER mix UI threads**: `HotKeyManager` callbacks run on a raw background thread. Wrap any Avalonia UI change in `Dispatcher.UIThread.Post(() => { ... })`.
- **NEVER delete or blind-overwrite `config.json`.** Route every read/write through `ConfigStore`.
- **NEVER use non-atomic `File.Copy(..., overwrite: true)` for configuration or state.** Route atomic writes through `AtomicFileWriter.WriteAtomic`.
- **Keep PerMonitorV2 DPI awareness in the app manifest.** Without it the UI is bitmap-stretched and blurry.
- **NEVER keep sensitive data inside the repository folder, even git-ignored.** Certificates (`.cer`, `.pfx`), keys, passwords, keystores, and recovered git objects (`.git/lost-found`) live in `..\Projects_Sensitive_Data\KeyPulse\` (override: `KEYPULSE_SENSITIVE_DIR`). `.gitignore` entries are a safety net only. Details: [paths.md](architecture/paths.md) > Sensitive Data.

> [!IMPORTANT]
> Private local files for this project belong in ..\Projects_Sensitive_Data\KeyPulse\, outside the repository. Keep this folder out of Git. Signing keys and credentials managed by the Windows certificate store, a hardware token, or a CI secret store must stay in that store. Never export or copy them into this folder. The shipped app must work without this folder.

- **Windows only**: no Linux/macOS polyfills. The app relies on `user32.dll`, `kernel32.dll`, `dxva2.dll`.

## 3. Hardware guard rails (DDC/CI and laptop backlight)
> [!CAUTION]
> Brightness talks to monitor microcontrollers over the GPU I2C bus (`dxva2.dll`) and to the laptop backlight (`\\.\LCD`). Breaking these rules can lock up monitor MCUs, wear out or corrupt EEPROM/NVRAM, flicker backlights, crash display drivers, or thrash the disk. They are mandatory, not tuning. Full detail and rationale: [screen-brightness.md](architecture/screen-brightness.md).

1. **Sequential writes only**: `ApplyProfileToHardwareDeltaOnlyAsync` runs one `foreach` over `bound.Keys.OrderBy(k => k)`. `Parallel.ForEach` is forbidden.
2. **30 ms between displays**: `await Task.Delay(30)` between physical displays, checking `token.IsCancellationRequested` before and after.
3. **50 ms command spacing, read-before-write, no auto-retry**: `DdcWriteSafety.CommandSpacingMs = 50`; every write goes through `DdcWriteSafety.WriteFeatureAsync` (read first, confirmed range only, skip unchanged values, at most one high-level set plus one raw VCP fallback, only VCP `0x10` / `0x12`). Tests never reach physical monitors.
4. **Clamp to the reported range**: `DdcWriteSafety.ToRaw`; contrast 0% = `min + 5%` (`MinContrastFloorPercent`).
5. **Settle-based scheduler**: `SettleMs = 500`, `MaxLatencyMs = 1500`; the final value always reaches hardware; `LastWrittenBrightness` / `LastWrittenContrast` change ONLY when `written == true`.
6. **No disk writes while dragging**: `RequestScreenLevelChange` only changes memory; persistence happens in the trailing-edge flush (`ExecutePendingWriteForSlotAsync`) and `ScreenBrightnessService.FlushConfig()` on close.
7. **Delta-only**: never write when `targetB == prevB && targetC == prevC`.
8. **Free every physical monitor handle**: `DestroyPhysicalMonitors` in a `finally` block.
9. **Physical monitor handle `0` is valid**: only the BOOL result of `GetPhysicalMonitorsFromHMONITOR` decides success; never compare to `IntPtr.Zero` (`PhysicalMonitorHandleZeroGuardTests`). Test with every other DDC tool closed.

## 4. Route by task

| You are changing... | Read |
|---|---|
| Startup args, Dev Mode, single-instance mutex, native DLL extraction, start-with-Windows, admin task / elevation, installer, uninstaller, updates, canary rollback | [architecture/boot-install-update.md](architecture/boot-install-update.md) |
| Main window, shortcut table, editor, search/sort, Settings dialog, `ApplyHotkeys`, extracted services (`StartupElevationService`, `BrowserDetectionService`, `HotkeyCoordinator`) | [architecture/main-window.md](architecture/main-window.md) |
| Global hotkey registration, capture mode, `RunOnThread`, typing / paste / clipboard injection | [architecture/hotkeys-input.md](architecture/hotkeys-input.md) |
| Backup export / restore, encryption, payload validation, rollback | [architecture/backup-restore.md](architecture/backup-restore.md) |
| Desktop icon layouts, auto-snapshots, Shell COM / STA worker, undo | [architecture/desktop-organizer.md](architecture/desktop-organizer.md) |
| Brightness / contrast, DDC/CI, laptop backlight, presets, overlay slider, brightness hotkeys | [architecture/screen-brightness.md](architecture/screen-brightness.md) |
| `config.json` / `ConfigStore`, `AtomicFileWriter`, DPAPI target protection, named-pipe IPC, COM activation, JSON source generation | [architecture/persistence-interop.md](architecture/persistence-interop.md) |
| `dev.cmd`, `dev_build.cmd`, `build.cmd`, release pipeline, sentinels, CI, `developer_tools\` | [architecture/dev-workflow-release.md](architecture/dev-workflow-release.md) |
| Any file, folder, registry key, pipe or event path the app creates or deletes | [architecture/paths.md](architecture/paths.md) |
| Adding / moving / deleting repository files | [architecture/repository-layout.md](architecture/repository-layout.md) |

A change that crosses subsystems (for example: a new persisted setting shown in Settings and carried in backups) reads each file it touches.

## 5. Route by source file

| File | Read |
|---|---|
| `Program.cs`, `App.axaml(.cs)`, `SetupWindow.cs`, `UpdateChecker.cs`, `AuthenticodeVerifier.cs`, `StartupElevationService.cs`, `TaskSchedulerCom.cs` | boot-install-update.md (+ main-window.md for `StartupElevationService`) |
| `MainWindow.axaml(.cs)`, `MainWindow.Actions.cs`, `MainWindow.Settings.cs`, `MainWindow.Backup.cs`, `BrowserDetectionService.cs`, `HotkeyCoordinator.cs`, `ConfirmDialog.cs`, `SettingsSearchIndex.cs`, `ThemeBrushes.cs` | main-window.md |
| `HotKeyManager.cs`, `ShortcutCapture.cs`, `InputSimulator.cs` | hotkeys-input.md |
| `BackupService.cs` | backup-restore.md |
| `DesktopOrganizerService.cs`, `DesktopOrganizerService.Shell.cs`, `DesktopOrganizerWindow.axaml(.cs)` | desktop-organizer.md |
| `ScreenBrightnessService.cs`, `ScreenBrightnessService.FocusMode.cs`, `ScreenBrightnessService.Crosshair.cs`, `ScreenBrightnessService.Persistence.cs`, `GamingCrosshair.cs`, `CrosshairContrast.cs`, `CrosshairColorSampler.cs`, `GamingCrosshairOverlay.cs`, `CrosshairSettingsWindow.cs`, `ScreenBrightnessWindow.cs`, `ScreenBrightnessWindow.Shortcuts.cs`, `ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessListReconciler.cs`, `DdcWriteSafety.cs` | screen-brightness.md |
| `Models.cs`, `ConfigStore.cs`, `CryptoHelper.cs`, `AtomicFileWriter.cs`, `IpcService.cs`, `ComActivation.cs` | persistence-interop.md |
| `build\*`, `*.cmd`, `developer_tools\*`, `.github\workflows\*` | dev-workflow-release.md |
