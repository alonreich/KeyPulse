# Technical Changes Log

> **AI Agent & Developer Directive**: technical changes only, under `## [Unreleased]`. `build.cmd` stamps that section with the release version. User-facing impact goes to [CHANGELOG.md](CHANGELOG.md). Rules: [index.md](index.md) > Global directives.

## [Unreleased]

### Agent rules and developer tools
- `leak-check.yml` (shared) builds the leak checker from the newest Sanitization source on GitHub and turns red when it cannot check. Before, it looked for a release in a repository that did not exist, skipped the check and stayed green.
- `ClipboardOperations_ZeroUserAndGdiHandleLeaks` measures up to 5 rounds of 50 clipboard operations and fails only when every round leaves objects behind. One object that Windows created once in the background made it fail on GitHub.
- GitHub: a push that changes only `*.md`, `docs/**/*.md` or `developer_tools/test-window.json` no longer starts the tests (`paths-ignore`). `release.requiredChecks` in `build/app.json` names the checks a release needs; after such a push the shared `build/RepoBuild` uses the checks of the last code change. `Run_Tests.cmd github` waits for the checks after a push (`AGENTS.md` step 9).
- Shared test gate: exit 6 means tests that open windows wait while a game is open. `build/RepoBuild` warns about it in a dev build and stops a release; `AGENTS.md` says what agents do then.
- Unified workflow: shared `build/RepoBuild` (`--checks` CI mode, `when: "ci"`/`"local"` steps, releases keep the newest 10 and delete older releases and tags), tests through `developer_tools\Run_Tests.cmd` (shared test overlay), shared `.github/workflows/leak-check.yml`; `Pull_Code_files.py` removed.
- Shared build tool `build/RepoBuild` updated to the merged master copy kept in the Sanitization project; Dependabot proposes package updates once a month; commits and pushes run the shared leak check.
- Agent rules: `AGENTS.md` now holds the shared order of work (docs, changelog, comments, tests, leak check, commit); new `developer_tools\Find_and_Remove_Comments.cmd` and `Sanitize_Check.cmd` run the shared native tools.

## [v2026.12.11.0954] - 2026-12-11
### Release preparation (all `.cs` files, `README.md`, `build/sanitize-allowlist.txt`, tests, docs)
- `//` and `/* */` comments removed with `developer_tools\Find_and_Remove_Comments.py`; a Roslyn token comparison of all files showed no code change. `GamingModeMenu_IsAlwaysThereAndShort` and `Audit12To20_UiGuards` no longer look for comment text.
- New `build/sanitize-allowlist.txt` with one rule: an OKLab matrix coefficient in `CrosshairContrast.cs` is reported as a phone number.
- README: three Settings tabs, crosshair, media keys, tray click.

### Settings overhaul (38 items) and media-key recording (new `ShortcutCapture.cs`, `ConfirmDialog.cs`, `ScreenBrightnessService.Persistence.cs`, `SettingsSearchIndex.cs`, `SettingsOverhaulTests.cs`; brightness, crosshair, organizer, main window, backup and tray code)
- Media keys: Razer-style keyboards send Play/Pause from a second HID device, so held Ctrl / Alt keep auto-repeating and their `KeyDown` overwrote the finished combination. `ShortcutCaptureSession` now drives both recorders. Reproduced and checked with injected keys in Dev Mode, not on the physical keyboard.
- `HotkeyManager`: `HotkeyPressedDuringCapture` replaces running the action during capture; `Register(owner)` + `DescribeOwnerInKeyPulse`; `ApplyConflictHint` names the KeyPulse owner.
- Brightness keys: schema 2 keeps removed step keys removed; `ClearDuplicate` removes one combination, not the row; `CheckNewKey` / `ShortcutRules`.
- Brightness persistence: background queue with retry, `SaveFailed` / `SaveRecovered` / `ConsumeLoadNotice`, `SaveConfigNow`, `FlushConfigToDisk` on all exits, damaged file copied aside, busy file read-only and re-read.
- `EnsureEnabledAsync` is the only way to turn brightness control on. `FeatureActive` gate removed from the crosshair; `SetCrosshairEdgeColor` keeps automatic contrast.
- Brightness window: `TabControl` (`Section`), Undo for preset delete, tray menu refreshed 600 ms after a preset slider settles. Crosshair window: hex box commits only when edited, hue slider debounced, unused rows disabled, `Open(tab)`.
- Organizer: `SaveOrRevert`; auto-restore needs an active layout; `MinHeight` 600 and a compact empty state (they overlapped the save bar with Automatic open). `ThemeBrushes.StyleExpander` replaces the theme's black / grey expander colours.
- Settings: `ConfirmDialog` everywhere (Cancel is default when dangerous), explicit `TabIndex` values removed, search results from `SettingsSearchIndex`. `ApplyBackupPayload` returns `notSaved`. One `_updateWindow`.
- New window fields (`DesktopOrganizerWindowState`, `ScreenBrightnessWindowState`, `ScreenBrightnessWindowTab`, crosshair window size / state / tab) are cloned and backed up.

### Crosshair: round independent dot, smooth sliders, preview on the gaming screen, new settings layout (`GamingCrosshair.cs`, `GamingCrosshairOverlay.cs`, `CrosshairContrast.cs`, `ScreenBrightnessService.Crosshair.cs`, `CrosshairSettingsWindow.cs`, `App.axaml.cs`, tests)
- Dot: `ShapeKind.Disc` with its own radius (`CentreDotRadius` 0.56 / `DotStyleRadius` 1.5 units) instead of a square of the line's thickness. Cause of the dead slider: the dot size multiplied the line thickness and hit the 1 px floor (4-6 distinct looks over 1-100 % with thin lines at 1080p).
- `BuildMask`: distance-based coverage instead of 4 x 4 sub-samples, fractional line and outline widths (`SnapNear` keeps whole-pixel edges crisp), `Faintness` below one pixel, per-shape alpha. `CrosshairMask` stores 0-255 coverage. `LineThickness` removed.
- Preview: `GamingCrosshairOverlay.Preview` / `EndPreview` / `PreviewStep`, `GamingCrosshair.PreviewAlpha` (5 s solid, gone at 7 s), `ScreenBrightnessService.CrosshairPreviewRequested`. Unsaved slider positions are shown through `Preview(live)`.
- Settings window: zoomed preview always on top, `TabControl` with 3 tabs, "More" expanders, shape tiles (`MakeTile` / `Selectable`), `BesideCentre` placement. Tray submenu cut to 4 items.
- Removed with the tray lists: `GamingCrosshair.Sizes` / `Palette` / `Schemes`, `SetCrosshairColor`, `SetCrosshairColors`.

### Crosshair: fast, calm automatic colour and 1-100 % sliders (`GamingCrosshair.cs`, new `CrosshairContrast.cs`, new `CrosshairColorSampler.cs`, `GamingCrosshairOverlay.cs`, `ScreenBrightnessService.Crosshair.cs`, `ScreenBrightnessService.cs`, `Models.cs`, `CrosshairSettingsWindow.cs`, `App.axaml.cs`, `GamingCrosshairTests.cs`, `SettingsAuditFixTests.cs`)
- Cause of the slow / wrong colour: 250 ms UI tick x 2 confirmations (250-500 ms), and the most common colour of a 144 px square (1080p) with the middle 49 px ignored, so an enemy under about 86 px wide was never seen. Only 6 candidates, no black.
- `CrosshairColorSampler`: own background thread at about 60 Hz (high-resolution waitable timer), GDI copy of the crosshair area only, owns its GDI objects, stops with the crosshair. `TrySampleBackground` and the UI-thread `BitBlt` are gone. `SRCCOPY` does copy our layered window under DWM (the old comment said otherwise): `ContrastRegion` masks the crosshair's own pixels instead of ignoring the whole middle.
- `ContrastPicker` / `CrosshairContrast` replace `DominantColor`, `ContrastScore`, `ContrastState`, `PickContrastColor(s)`, `ContrastCandidates`: OKLab score over the whole weighted area, 9 single colours (new: orange, blue, black with white frame) or 7 pairs, 6 % margin, 2 samples, 300 / 150 ms hold, 120 ms ease-out fade.
- `CrosshairMask` (`BuildMask` + `Compose`) splits shape from colour; `CrosshairColors.Frame`; the overlay keeps its DC / DIB between draws (`Draw`, `FreeBlit`). `GamingCrosshairOverlay.Stop()` is now called on exit and later ticks are ignored.
- Percent settings: `CrosshairSizePercent` / `DotPercent` / `ThicknessPercent` / `GapPercent` (0 = convert the old step on read; old fields kept, no migration), `SizeScale` / `DotScale` / `ThicknessScale` / `GapScale` take percent, outline shrinks below the old smallest dot / line, `MinUnit` 1 -> 0.3, `MinOpacity` 30 -> 10. Converted values keep the old size factors.
- `CrosshairSettingsWindow`: `PercentSlider` with a 150 ms trailing save (`CommitSliders`) and live preview; size radios replaced by a slider.

### Settings audit #1-#20 (`MainWindow.Settings.cs`, `MainWindow.axaml.cs`, `MainWindow.Backup.cs`, `App.axaml.cs`, `ScreenBrightnessService.cs`, `ScreenBrightnessWindow.cs`, `BackupService.cs`, `ConfigStore.cs`, `Models.cs`, `SettingsAuditFixTests.cs`)
- #1/#16: new `ScreenBrightnessService.ResetOptionsToDefaults` (+ `CopyKeptOnOptionsReset`, `CopyCrosshairSettings`) keeps `Enabled`, `DisclaimerAccepted`, `HasSeenWelcomeCard`, `TrayLeftClickOpensBrightness` and all crosshair fields, then calls `RegisterBrightnessHotkeys`. Used by Settings > Reset and `ScreenBrightnessWindow.OnRestoreDefaultsClick`; `ResetToDefaults` stays the full reset (tests / first run). Reset dialog groups rewritten (General incl. theme and tray click, Brightness, Gaming crosshair, Desktop Organizer, Updates), each listing exactly what changes.
- #2: `App` update loop always starts outside Dev Mode, waits 10 min then 24 h, and reloads the config before every check (first included); label "Check for updates automatically". #3: `RefreshUpdateChannelInteractivity` removed; channel combo always enabled.
- #4: `SyncBrightnessUi` (checkbox, status, tray-click checkbox, crosshair summary) runs on `ScreenBrightnessService.StateChanged` (subscribed for the dialog's lifetime), after reset / restore / disclaimer; declined disclaimer resyncs instead of hand-unticking.
- #5: reset never calls `StartupElevationService.SetStartup`; `ResetBehavioralDefaults` result and exceptions are collected and reported ("⚠ Could not reset: ...").
- #6: `Settings_Click` no longer calls `this.Hide()`; it opens owned + modal over a visible main window (`ShowDialogOrWindow`). `App.OpenSettings_Clicked` hides the main window first (documented tray behaviour). #7: `HandOffTo` closes Settings, then posts `ScreenBrightnessWindow.OpenWindow` / `DesktopOrganizerWindow.OpenOrganizer` (owner = main window if visible) / `CrosshairSettingsWindow.Open`.
- #8: no `Program.IsAdminTaskInstalled()` on the UI thread; the admin toggle starts disabled and is filled by `LoadStartupStateAsync`, which `SyncAllSettingsControls` re-runs (it also re-reads Start with Windows from Windows instead of `LaunchOnBoot`).
- #9: `AskBackupPassphraseAsync(owner, requirePassword)`: hides "Save without a password" and adapts copy when any `Hotkeys` entry has `IsTargetObfuscated`.
- #10/#11: 3 tabs (General, Features, Backup & updates); `RegisterSettingCard(..., order)` + sort by `tab * 1000 + order`; Start with Windows / Admin mode split into two cards (admin last as "Advanced: admin mode"); tray left-click card moved to General (disabled while brightness is off); new Features card "Gaming crosshair". `BackupService.SettingsTabCount` = 3, `MapLegacySettingsTab`, `CurrentSettingsTabLayout`; `BackupPayload.SettingsTabLayout` (written as 3; 0 = old layout, mapped in `ApplyPreferences`); `ConfigStore.CurrentSchemaVersion` = 2 with a one-time tab migration in `MigrateConfig`.
- #12/#19: typing speed is a `RadioButton` group (Fast / Normal / Safe / Custom) with the stepper visible only for Custom; `ApplyTypingDelayMs` hides the error. #13: tab ears get `AutomationControlType.TabItem`, `PositionInSet` / `SizeOfSet`, "(selected)" name + `ItemStatus`; Left / Right / Home / End switch tabs.
- #14/#15/#18: plainer copy (brightness on/off status, version line, search heading, Desktop Organizer summary, browser names), longer plain-language `?` tooltips on every card, progress statuses in the muted colour, results prefixed `✓` / `⚠`.
- #17: `CreateAppDialog(..., handleEscape)`; Settings passes false so its own handler clears the search before closing. #20: browser changes clear `UseGoogleChromeForUrls` instead of mirroring it.

### Crosshair: main screen only, exclusive-fullscreen detection, Crosshair settings window (`GamingCrosshair.cs`, `GamingCrosshairOverlay.cs`, `ScreenBrightnessService.Crosshair.cs`, `ScreenBrightnessService.cs`, `Models.cs`, `CrosshairSettingsWindow.cs`, `App.axaml.cs`)
- #52: `TargetCentre` uses only `MONITOR_DEFAULTTOPRIMARY`; new pure `GamingCrosshair.ChooseCentre(primary, gameClient, position)` (+ `PixelRect`): primary centre, or with `CrosshairPosition` = `Game` the game client centre only when it lies fully on the primary monitor. The old `coversMonitor` rule centred on spanning windows (desktop, multi-screen windows) = between screens.
- #51: `CheckExclusiveFullscreen` (every 4th tick) via `SHQueryUserNotificationState` == `QUNS_RUNNING_D3D_FULL_SCREEN`; `ExclusiveFullscreenGame` + `ExclusiveFullscreenChanged` (tray rebuild, ⚠ Gaming Mode item, banner in Crosshair settings), `DismissExclusiveFullscreenTip`. Topmost is also re-asserted once a second while the foreground window is `WS_EX_TOPMOST` (`GetWindowLongW`). No injection or hooking.
- #53: `CrosshairSettingsWindow` (single instance, unowned, remembers `CrosshairWindowX/Y`): preview on three backgrounds, style thumbnails, size, thickness, gap, dot size, 12 swatches + hue slider + validated hex box, edge colour swatches (None), automatic colour, outline, opacity, position, only-in-games, games list (Add current / Browse .exe / Remove), Reset, fullscreen guidance. New config `CrosshairThickness`, `CrosshairGap`, `CrosshairOutline`, `CrosshairOpacity`, `CrosshairPosition`, `CrosshairWindowX/Y` (cloned); setters `SetCrosshairThickness/Gap/Outline/Opacity/Position/CoreColor/EdgeColor`, `ResetCrosshairToDefaults`, `Save/GetCrosshairWindowPosition`; `CrosshairSettings` record gains the new fields. `Render(..., thickness, gap, outline, opacityPercent)` overload (`ThicknessScale`, `GapScale`, premultiplied opacity); the old overload is pixel-identical (tested). `Swatches`, `FromHue`, `IsValidHex` helpers. Tray > Gaming Mode gains "Crosshair settings…".

### Agent rules (`AGENTS.md`, `CLAUDE.md`)
- New root `AGENTS.md` with the repo rules for AI agents (no `build.cmd` unless asked, read `docs/index.md` first, docs and changelogs in the same change, tests before done, private files in `..\Projects_Sensitive_Data\KeyPulse\`); `CLAUDE.md` imports it (`@AGENTS.md`). Listed in `repository-layout.md`.

### Privacy: no machine paths or PC/user names (`KeyPulse.csproj`, `tests\run-tests.ps1`, `build\RepoBuild\LeakScan.cs`, `build\RepoBuild\DevRun.cs`, `ssl-certificate\*.ps1`, `build\sentinels.txt`, docs)
- `NOPDBPATH_01`: `LinkerArg /PDBALTPATH:%_PDB%` - the NativeAOT exe's debug record holds `KeyPulse.pdb` instead of the build folder path.
- `NOTRX_01`: `run-tests.ps1` no longer passes `--logger trx`; TRX reports stored `runUser="PC\user"`.
- `LeakScan.FindScanner` falls back to `<repo>\..\Sanitization\Compiled\ai-sanitize.exe` instead of a fixed drive path; `DevRun` logs the sandbox as the unexpanded `devRun.home` (`%LOCALAPPDATA%/KeyPulse_DEV`), not the user's profile path.
- Certificate scripts default to `$PSScriptRoot\..\..\Projects_Sensitive_Data\KeyPulse` (override `KEYPULSE_SENSITIVE_DIR` unchanged); docs and `.gitignore` use the relative `..\Projects_Sensitive_Data\KeyPulse\`.

### Crosshair Two-Tone Presets, Dot Size, Contrast Fix (`GamingCrosshair.cs`, `GamingCrosshairOverlay.cs`, `ScreenBrightnessService.Crosshair.cs`, `ScreenBrightnessService.cs`, `Models.cs`, `App.axaml.cs`, `GamingCrosshairTests.cs`)
- New `CrosshairColors(Core, Edge)` (Edge 0 = plain black frame) and `GamingCrosshair.Schemes` (magenta/white, cyan/white, green/magenta, white/magenta). `Render(style, CrosshairColors, unit, dotSize)`: frame = `FrameWidth` (at least 2 px for two-tone), inner `EdgeWidth` (a third, at least 1 px, always leaving black) in the edge colour, rest black; applies to every shape, centre dot included. `Render(style, uint, unit)` is kept and renders exactly as before.
- Dot size (steps since replaced by percent, see above): scales only `CentreDot` and the Dot style; non-100 % dots get anti-aliased edges.
- Automatic contrast: `ContrastState` holds `CrosshairColors`; `PickContrastColors(background, state, ContrastCandidates(chosen))` chooses among the two-tone presets when one is chosen (score 0.65 core + 0.35 edge), else among the six colours (`PickContrastColor` kept). Fixed `ContrastScore` RGB distance using unsigned subtraction (wrapped to ~4e9 whenever a candidate channel was darker than the background, so such colours won wrongly).
- New config fields `CrosshairEdgeColor` (default empty) and `CrosshairDotSize` (default 5), cloned in `CloneConfig`; `CrosshairSettings.Color` -> `Colors` + `DotSize`; setters `SetCrosshairColors` (clears auto contrast, enables) and `SetCrosshairDotSize` (clamps, enables); `SetCrosshairColor` clears the edge. Tray > Gaming Mode: "Two-tone (most visible)" list and a "Dot size" submenu. Overlay render key includes colours and dot size.

### UX audit fixes #1-#19 (`MainWindow.axaml(.cs)`, `MainWindow.Settings.cs`, `MainWindow.Backup.cs`, `App.axaml(.cs)`, `ThemeBrushes.cs`, `Models.cs`, `ScreenBrightnessWindow*.cs`, `ScreenBrightnessOverlayWindow.cs`, `DesktopOrganizerWindow.axaml(.cs)`, `SetupWindow.cs`, `BackupService.cs`, `ConfigStore.cs`, `UpdateChecker.cs`, `DesktopOrganizerService.cs`, `UxAuditFixTests.cs`)
- #1/#7: `Add_Click` and `CommitSelectedEditorChangeAsync` validate a copy built by `BuildEditorCombos`; `_editorCombos` changes only after a successful save. `TypedKeyReplacesExisting`: on a one-key row with an untouched chip the typed key replaces it.
- #6: `KeyCombo_KeyDown` clears only on Esc / Delete / Backspace with no modifiers.
- #11/#13: confirm-remove dialog replaced by `RemoveEntryWithUndo` + `UndoDeleteBar` (10 s, `UndoLastDelete`, refused when a key was reused); `HotkeyList_KeyDown` (Delete, Ctrl+Z). `HasUncommittedEditorChanges` now also counts keys and check boxes; tray Exit (sender != null) awaits `MainWindow.ConfirmExitWithPendingEditAsync` (Save / Discard / Cancel); IPC / setup exits never prompt.
- #2: `ThemeBrushes.Get` returns one shared `SolidColorBrush` per key, recoloured on `Application.ActualThemeVariantChanged`; every `AppBrush` helper uses it first. #15: dark `AppSelectedBrush` alpha 0x33 -> 0x55 and a 3 px `AppAccentBrush` bar on `IsEditing` rows.
- #3/#5/#12: `AutomationProperties` names / `LabeledBy` on editor fields, row buttons (`ToggleAccessibleName`, `RunAccessibleName`), all brightness sliders, backup password fields; theme choice is a `RadioButton` group; chip remove button 24 x 24.
- #4: `Border.FocusRing:focus-visible` (inset BoxShadow `#3B82F6`) on sort headers, help badges and Settings tabs; `App.RegisterHelpBadgeKeyboardTips` opens a `HelpBadge` tool tip on focus.
- #8: `CreateAppDialog` sets `SizeToContent.Height` when `canResize` is false.
- #9: user-facing errors no longer contain `ex.Message`; the exception goes to `Program.LogDebug`.
- #10: instant-key card sliders persist on pointer release only (keyboard steps still persist).
- #14/#16/#17/#18/#19: wording and naming pass (tray "Shortcuts", tabs, backup = Export / Import, channel "Beta", sentence case in Setup), duplicate helper text removed, unique main-window `TabIndex` (search 13, headers 14-17, bottom bar 18-20).

### Setup Launch Folder (`SetupWindow.cs`)
- After installing, setup starts the installed app with `WorkingDirectory` = the install folder, so the app no longer keeps the folder setup was run from (e.g. `compiled`) locked; `dev_build.cmd` failed with "Could not remove ...\compiled" while the freshly installed app ran.

### Gaming Mode Crosshair (`GamingCrosshair.cs`, `GamingCrosshairOverlay.cs`, `ScreenBrightnessService.Crosshair.cs`, `App.axaml.cs`, `Models.cs`, `ScreenBrightnessService.cs`, `GamingCrosshairTests.cs`)
- New tray > Gaming Mode submenu (only while brightness control is active): crosshair on/off, 6 styles (classic cross, dot, cross and dot, circle and dot, diagonal X and dot, corner brackets), 6 colours, automatic contrast, "only while a listed game is in front", add/remove games. `SetCrosshairStyle` / `SetCrosshairColor` also set `CrosshairEnabled`; `SetCrosshairColor` clears `CrosshairAutoContrast`. Rendering rewritten from whole-pixel upscaling to shapes (`Render(style, colour, unit)`): grid-snapped rects stay crisp, X segments and the ring are anti-aliased (4 x 4 supersampling). `ScaleForDpi` / `GetDpiForMonitor` replaced by `UnitFor(monitorHeight, CrosshairSize)` = 3 x height / 1080 x (1/1.5 | 1 | 1.5). New `CrosshairSize` config field (cloned in `CloneConfig`), `SetCrosshairSize`, tray > Gaming Mode > Size. Contrast sample half-size 24 units, capped at 256 px.
- `GamingCrosshair`: pure pixel renderer (1 px lines and dots, 1 px outline, whole-pixel DPI scale), dominant-colour sampling and hysteresis contrast picker, game / visibility rules. `GamingCrosshairOverlay`: click-through layered topmost window, 250 ms UI-thread timer, foreground-program detection with limited query rights, GDI sampling for automatic contrast. No injection, hooks or game memory access.
- New `ScreenBrightnessConfig` fields (`CrosshairEnabled`, `CrosshairStyle`, `CrosshairColor`, `CrosshairAutoContrast`, `CrosshairOnlyInGames`, `CrosshairGames`), cloned in `CloneConfig`; defaults: off, `DiagonalXDot`, green, automatic contrast off.

### Window Popped Up at Sign-In; Tray Left-Click Choice (`Program.cs`, `MainWindow.axaml.cs`, `App.axaml(.cs)`, `MainWindow.Settings.cs`, `Models.cs`, `ScreenBrightnessService.cs`)
- A second launch always signalled the running copy to show its window, including `--hidden` startup launches (two startup entries, or a startup entry plus another start, racing at sign-in). New `Program.ShouldSignalExistingInstance`: a `--hidden` launch without `--add-target` exits quietly.
- A `--hidden` `MainWindow` was shown once by the desktop lifetime before `MainWindow_Opened` hid it (visible flash, focus taken). It now starts with `Opacity = 0` / `ShowActivated = false`; `BringToFront()` restores both.
- New `ScreenBrightnessConfig.TrayLeftClickOpensBrightness` (default off, cloned in `CloneConfig`, included in backups with the brightness config) and `ScreenBrightnessService.ShouldTrayLeftClickOpenBrightness()` (requires `IsFeatureActive`). The tray icon's `Clicked` now goes to `App.TrayIcon_LeftClicked`. The Settings > Brightness checkbox lives in the panel shown only while the feature is active. Tray item "Open KeyPulse" renamed "Custom Shortcut Keys".
- Tests: `StartupBackgroundLaunchTests`, `TrayLeftClickActionTests`.

### QA Audit Fixes: Save Failures, Damaged-File Lock, Restore Rollback, Untrusted Backups (`ConfigStore.cs`, `DesktopOrganizerService.cs`, `MainWindow.axaml.cs`, `MainWindow.Settings.cs`, `BackupService.cs`, `tests/*`)
- QA #1: `BackgroundSaveFailed` had no subscriber, so failed saves were only logged. `MainWindow` now subscribes to it and to the new `ConfigStore.BackgroundSaveRecovered` and shows one notice per failure streak; the exit `Flush()` logs on failure.
- QA #4: `Save()` nulled `_pendingJson` before writing and `Flush()` cleared it on failure, so a failed snapshot was lost. Pending is now cleared only after a successful write of that sequence; a failed background drain schedules a one-shot retry (`BackgroundRetryDelayMs`, 10 s).
- QA #2: with a damaged file quarantined and no LKG, the next launch saw "no file" and started blank and editable. `ConfigStore.FindUnresolvedQuarantine` / `DesktopOrganizerService.FindUnresolvedQuarantine` keep the session read-only and explained while a `*.damaged-*.json` is unresolved. Restore lifts the lock and restores it if the restore rolls back.
- QA #3: `MainWindow.CloneConfig` (restore rollback snapshot) dropped `SchemaVersion`, `AutoCheckForUpdates`, `UpdateChannel`, `SkippedUpdateVersion`, `ExtensionData`, `PreferredBrowser`, `SettingsWindowState`; all are copied now.
- QA #5: `KdfIterations` came unchecked from the backup file (int.MaxValue = about 3 min per unlock attempt, no cancel). New `BackupService.MaxKdfIterations` (10,000,000) is enforced in `Inspect` and `Open`.
- QA #6: a `null` row in a legacy settings copy made `Inspect` throw `NullReferenceException`. Null rows are dropped and counted; `Inspect` wraps `InspectCore` so it never throws.
- Tests: `ConfigSaveFailureTests`, `DamagedSettingsRelaunchTests`, `RestoreRollbackTests`, `BackupUntrustedFileTests`, `AtomicWriteChaosTests`; `KnownDefectAttribute` (expected-failure marker); `tests/run-tests.ps1` writes one log per test file to `logs\` (git-ignored); `tests/README.md`.

### Brightness Hotkeys / Master Slider Dead After Wake or Sign-In (`ScreenBrightnessService.cs`, `ScreenBrightnessWindow.cs`, `ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessMasterDeadZoneTests.cs`)
- Master moves (`RequestMasterLevelChange`, used by Ctrl+Alt+Plus/Minus in linked mode, and the master slider) start from `VirtualBrightness/Contrast`. Those could be stale (the DDC live read after wake updated `LastBrightness` only) or all past the same limit, so every step clamped to the current level and the write was skipped as unchanged. Only a single-screen drag (`ReanchorAllScreens`) recovered it.
- New `NormalizeVirtualBaselinesLocked`: re-anchors a screen whose virtual level does not clamp to its real level, and shifts a fully saturated set (gaps kept) back onto the limit. It is called by `RequestMasterLevelChange` (which drops its old `Virtual == 0` heuristic) and, through the public `NormalizeVirtualBaselines()`, by both master-slider pointer-down handlers. Their baseline fallback now re-anchors when `clamp(virtual) != brightness` instead of only when `virtual == 0`.
- The live-read write-back re-anchors the virtual level when the monitor reports a level it no longer matches.
- No change to the write path or the DDC guard rails.

## [v2026.12.02.2025] - 2026-12-02
### Publisher Name from the Git Remote Owner (`KeyPulse.csproj`, `Directory.Build.props`, `SetupWindow.cs`, `RepositorySlugTests.cs`)
- Publisher was the placeholder "Dev User" (Company / Copyright version info, Apps & Features "Publisher"). `KeyPulseGenerateRepositoryInfo` (`REPOSLUG_01`) now also derives `KeyPulseOwner` from the remote slug, generates `BuildRepositoryInfo.Owner`, and sets `Company` / `Copyright` before `GetAssemblyAttributes`. The static values were removed from `Directory.Build.props` and `KeyPulse.csproj`, so no user name is tracked and `ai-sanitize.exe scan` reports no blocking findings. New test checks `Owner`, `FileVersionInfo.CompanyName` and `LegalCopyright`.

## [v2026.12.02.1718] - 2026-12-02
### Update Check Pointed at a Placeholder Repository (`Program.cs`, `KeyPulse.csproj`, `README.md`, `build/sentinels.txt`, `RepositorySlugTests.cs`)
- Since the 2026-10-18 placeholder clean-up, `Program.RepositorySlug` was `"dev-user/KeyPulse"`, so `UpdateChecker` queried a repository with no releases ("No release found on GitHub for repository 'dev-user/KeyPulse'") and no installed copy could update. Every release from v2026.10.18.2011 to v2026.12.02.1629 carries it.
- `REPOSLUG_01`: new MSBuild target `KeyPulseGenerateRepositoryInfo` reads `git remote get-url origin`, extracts `owner/repo`, and writes `obj\...\KeyPulse.RepositoryInfo.g.cs` (`BuildRepositoryInfo.Slug` const; no reflection). Override `-p:KeyPulseRepositorySlug=`. The build errors if it cannot get a valid slug. No user name is in tracked source, so the leak scan stays clean.
- README download link made relative (`../../releases/latest/download/KeyPulse.exe`). Sentinels added for both files; `RepositorySlugTests` rejects placeholder owners.

### Docs: Versioning Statement and Remaining Past-Incident Narratives (`docs/CHANGELOG.md`, `boot-install-update.md`, `screen-brightness.md`)
- `CHANGELOG.md` header now states calendar versions (`vyyyy.MM.dd.HHmm`, UTC) instead of claiming Semantic Versioning.
- `boot-install-update.md` "Elevated uninstall retry" states the reason as a present-tense rule instead of a past failure.
- `screen-brightness.md` "Known Pitfall: Physical Monitor Handle `0` Is Valid": dated incident history (symptom story, cause story, proof) replaced by Why / What a regression looks like; Rule, Guards and How to test kept. Heading text unchanged, so existing references still resolve.

## [v2026.12.02.1629] - 2026-12-02
### Documentation Audit Fixes: One Entry Document, Release Docs Rebuilt from Code, Stamped Tech Changelog (`docs/*`, `project_structure.txt`, `build/app.json`, `build/RepoBuild/Config.cs`, `Release.cs`, `UpdateChecker.cs`, `CoreTests.cs`, `Pull_Code_files.py`)
- Entry point merged into `docs/index.md` (overview, global directives, 9 hardware guard rails as one-line rules, routing tables); `project_structure.txt` is a 2-line pointer. Architecture headers, `CoreTests` repo-root marker (`docs/index.md`), `Pull_Code_files.py`, and two code comments now point there. Guard-rail detail lives only in `screen-brightness.md` (new explicit Delta-Only Hardware Filtering bullet).
- `dev-workflow-release.md` rewritten from `build\RepoBuild`: argument-free wrappers, dev version `0.<yymm>.<ddhh>.<mm>` (`Versioning.Dev`), release prerequisites (MSVC linker, `ai-sanitize.exe`, identical-to-origin, green CI, signing key), real release order (push before draft upload), `Release.Undo` = `git reset --hard`, ILCompiler retry in `Steps.cs`, retention keep = 5. `boot-install-update.md` points there instead of repeating it; `paths.md` / `repository-layout.md` fixed (`.\build.log` at root, `build/Bootstrap.ps1`, `build/app.json`, calendar version, new tests).
- `docs/changes.md` is now stamped by `build.cmd`: `app.json` > `techChangelog` (pending `[Unreleased]`, format `## [v{version}] - {date}`); RepoBuild gained `TechChangelogFormat` (`Config.cs`) and `Release.Stamp` passes it. Shipped blocks that sat under `[Unreleased]` were re-headed under the release tag that first contained them (`git show <tag>:docs/changes.md`).
- Changelog rule kept once in `docs/index.md`; `CHANGELOG.md` / `changes.md` headers are pointers. Resolved security-incident entry removed from `CHANGELOG.md`. Past-bug narratives in `boot-install-update.md`, `hotkeys-input.md`, `main-window.md`, `persistence-interop.md` rewritten as present-tense rules.
- `UpdateChecker.TryParseSha256FromReleaseNotes` (new) also reads `- KeyPulse.exe: \`hex\`` (the format `Release.Publish` writes), so the release-notes hash fallback works again; `UpdateReleaseNotesHashTests` cover it.

### RepoBuild MSVC Toolchain Fix & Release Docs Corrected (`build/RepoBuild/Cli.cs`, `docs/architecture/dev-workflow-release.md`, `boot-install-update.md`, `README.md`)
- `Cli.EnsureMsvcToolchain` ran `cmd.exe /d /c "<VsDevCmd.bat>" ... && set` through `ProcessStartInfo.ArgumentList`, which escapes the inner quotes as `\"`; cmd.exe cannot parse that, so the VS C++ environment never loaded and every NativeAOT build without `link.exe` already on PATH stopped with "the NativeAOT C++ linker is missing". New `Cli.CaptureCmd` passes the command line verbatim (`/d /s /c "..."`). Verified: `dev_build.cmd` from a shell without `link.exe` now logs `[Toolchain] Visual Studio C++ build environment loaded` and builds.
- Docs: releases no longer ship `SHA256SUMS.txt`; documented the real flow (sign -> atomic push -> draft upload -> GitHub `digest` check -> publish), where the SHA-256 is published (asset `digest` + `### SHA-256` notes section), the updater's lookup order, and retention (`keep` = 5, all assets of older releases, no beta channel).

## [v2026.12.02.1341] - 2026-12-02

### Sensitive Data Moved Out of the Repository (`ssl-certificate/*.ps1`, `project_structure.txt`, `docs/architecture/paths.md`, `repository-layout.md`, `boot-install-update.md`, `.gitignore`)
- Git-ignored sensitive files no longer live in the repo folder: `ssl-certificate\KeyPulse_CodeSigning.cer` and `.git\lost-found\` (44 recovered objects, 45 MB) moved to `..\Projects_Sensitive_Data\KeyPulse\` (`ssl-certificate\`, `git-lost-found\`), SHA-256 verified before the originals were removed.
- `Create-SelfSignedCert.ps1` / `Install-Certificate.ps1` resolve `$certDir` to `<KEYPULSE_SENSITIVE_DIR or ..\Projects_Sensitive_Data\KeyPulse>\ssl-certificate` instead of `$PSScriptRoot`; `-ExportPfx` writes `private\` there.
- New global directive in `project_structure.txt`; `paths.md` gains a Sensitive Data section and Legacy entries for the old paths. `.gitignore` keeps `*.cer` / `*.pfx` / `ssl-certificate/private/` as a safety net.

## [v2026.12.02.1126] - 2026-12-02

### Settings Window Never Opened When the Last Tab Was Remembered (`MainWindow.Settings.cs`)
- `Settings_Click` built `tabDescriptions` with 4 entries for 5 `tabNames` (the Desktop icons description was missing and Brightness carried both). With `LastActiveSettingsTab == 4` (Backup & Updates), `tabDescriptions[activeTab]` threw `IndexOutOfRangeException` after `this.Hide()`, so the tray Settings item did nothing visible (17 hits in `keypulse_crash.txt`). Added the missing description and split the Brightness one; new `SettingsTabArrayLengthTests` asserts both arrays have `BackupService.SettingsTabCount` entries.
- CI fix: `CoreTests.ScreenBrightness_InterDisplaySync_AveragesScreensOnLink` depended on the machine's real monitor count (`GetLinkedSlotGroup` restricts to connected slots; single-monitor CI runners returned a 1-slot group). The test now sets `ForceActiveForTesting = false` around the call so the group comes from the configured screens.

### UI/UX Audit Fixes, Post-Wake Brightness Delivery & Screen Card Reordering (`MainWindow.axaml(.cs)`, `Models.cs`, `InputSimulator.cs`, `App.axaml`, `SetupWindow.cs`, `DesktopOrganizerWindow.axaml.cs`, `ScreenBrightnessService.cs`, `ScreenBrightnessWindow.cs`, `ScreenBrightnessOverlayWindow.cs`)
- **#1 Row switch wrote an edit into the wrong shortcut**: `HotkeyList_SelectionChanged` fired `CommitSelectedEditorChangeAsync` without awaiting it and loaded the next row at once; the commit wrote to `_editingEntry` after `await Task.Run(ValidateTarget)`, i.e. into the newly selected row with that row's name / combos / checkboxes. The commit now captures the entry and every editor value before its first await and writes only to that entry; the selection handler awaits the commit (`_switchingEditedRow` guard, `HasUncommittedEditorChanges`) and, if it fails, re-selects the edited row so its error stays visible.
- **#2 ▶ Run on Type / Paste text typed into KeyPulse**: `Run_Click` minimizes the main window for text actions, waits (≤ 1 s) until the foreground window belongs to another process (`InputSimulator.IsForegroundOwnProcess`, new) and refuses with an explanation when it never does.
- **#3 Light theme never applied; unreadable status colours**: Avalonia resolves keys defined directly on a `ResourceDictionary` BEFORE its `ThemeDictionaries` (verified against Avalonia 12.1.1), so the top-level "fallback" copies of the dark palette overrode every Light token. All theme-dependent tokens now live only in the Dark / Light dictionaries; top level keeps `AppAccentPressedBrush` and `AppOnAccentTextBrush`. New tokens `AppSuccessFillBrush`, `AppDangerFillBrush`, `AppMasterBarStartBrush`, `AppMasterBarEndBrush`. `AppDangerBrush` is now a text colour (dark `#f87171`, 5.7:1 on panels; light `#b91c1c`), `AppWarningBrush` light `#b45309` (was `#f59e0b`, 2.2:1 on white); `Button.Danger` and the disabled-row badge use `AppDangerFillBrush`. `SetupWindow.AppBrush` and the `MainWindow.AppBrush` fallback table resolve with the theme variant.
- **#4 Expand editor lost text on Esc / ✕ / Cancel**: `Closing` asks "Discard your changes?" when the text changed and "Use this text" was not clicked (skipped on app / OS shutdown); Ctrl+Enter applies.
- **#5 Status by colour only, ambiguous On/Off**: the status dot is replaced by `HotkeyEntry.StatusGlyph` (✓ / ! / ✕ / – / ▶) in the status colour; disabled rows use `AppTextMutedBrush`. The On/Off control is a `ToggleButton.RowToggle` two-way bound to `IsEnabled` (named "Shortcut enabled"); `Enabled_Click` only applies the bound value.
- **#6 Brightness / Organizer badges and bars ignored the theme**: master bar gradient, linked ⇄ SYNC button (`AppAccentStrongBrush` / `AppAccentBrush` / `AppOnAccentTextBrush`, label 8.5 → 10 pt), slot badge, preset cycle badge and ACTIVE badges use theme tokens with white text only on 4.5:1 fills (`ScreenBrightnessOverlayWindow.AppColor`, new). The decorative `#38BDF8 → #818CF8` border is unchanged.
- **#7 Footer cut off**: `RefreshStatusSummary` shows "N working · N not working · N waiting · N off" and moves the explanation into the tool tip.
- **#51 Brightness ignored for a few presses after sleep**: after resume / monitor-on the scaler does not answer DDC/CI for a few seconds, so each change failed its read-before-write, sent nothing and was dropped. `OnDisplayChangedOrWoken` now opens a 20 s wake window (`BeginWakeRecoveryWindow`) and invalidates the pre-sleep physical-monitor sessions (the wake probe used to hit the cached session and never touch the bus). A write that failed WITHOUT sending a set command (`DdcWriteAttempt.CommandSent`, plumbed through `TryWriteDdcMonitorAsync` / `WriteDdcMonitorOnBusAsync`; also "display not enumerated yet" and BusLock timeouts) is parked (`ParkUntilBusReady`); `WakeReadinessLoopAsync` probes parked slots once per second with a single brightness READ under BusLock (sequential, 30 ms between displays, 50 ms spacing) and, once one answers, delivers the newest pending level once via `ExecutePendingWriteForSlotAsync` (normal read-before-write policy). A command the monitor received and refused is never retried. Seams `BusReadyProbeOverrideForTesting`, `WakeProbeIntervalMsForTesting`, `EndWakeRecoveryWindowForTesting`.
- **#52 Reorder screen cards**: `ScreenHardwareSetting.DisplayPosition` (-1 = slot order; normalized to a permutation by `EnsureValidDisplayPositions`), `GetDisplayOrder`, `SwapDisplayPositions` (no hardware write; ⇄ links stay between card positions). `GetLinkedSlotGroup` walks cards in display order. `MergeUnchangedRuntimeFields` also protects `DisplayPosition` / `IsLinkedToNext` from stale snapshots. UI: grip button (`ScreenContainerView.DragHandle`, `ScreenCardReorder.Attach`) on every card in both windows: drag onto another card to swap, or click / Enter for Move left / Move right, or Left / Right arrows.
- Tests: `WakeRecoveryAndScreenOrderTests` (6). The 4 `ClipboardThreadHwndLeakTests` failures in this environment also fail on the unmodified HEAD.

## [v2026.10.24.1040] - 2026-10-24

### Release Pipeline Runs from PowerShell 7 Terminals (`build\BuildPipeline.ps1`)
- The first release attempt failed at signing: `build.cmd` -> Windows PowerShell 5.1 inherited PowerShell 7's `PSModulePath` and could not load `Microsoft.PowerShell.Security`. The pipeline now removes PowerShell 7 module folders from `PSModulePath` when running under 5.1 (reproduced through the same pwsh -> cmd -> powershell -> powershell chain and verified fixed).

### Task Scheduler COM under NativeAOT & Documentation Audit (`TaskSchedulerCom.cs` (new), `Program.cs`, `ComActivation.cs`, `README.md`, `docs/architecture/*.md`)
- **Admin logon task**: every release build logged "Task Scheduler COM query failed: COM Interop requires ComWrapper instance registered for marshalling" (27 times in one user log) because `ITaskService` / `ITaskFolder` / `IRegisteredTask` were ComImport RCWs; query, register, delete and enable/disable all silently fell back to `schtasks.exe`. `TaskSchedulerCom` calls them through their vtables (slots from `taskschd.h`; BSTR as `IntPtr`, VARIANT as a 24-byte by-value struct, VARIANT_BOOL as `short`; `CO_E_NOTINITIALIZED` -> `CoInitializeEx` retry). Missing tasks are recognised by HRESULT (`IsNotFound`: `0x80070002`, `0x80070003`, `0x80041318`). `schtasks` stays the fallback everywhere. The ComImport interfaces and `CreateTaskService` were removed, and so was `ComActivation.CreateInstance<T>` (RCW-based, unusable under NativeAOT).
- Verified by a standalone NativeAOT harness compiling `TaskSchedulerCom.cs`: it reads the real `KeyPulse_AdminTask` (enabled, XML with `RunLevel`, matching `schtasks /Query`) and reports a missing task as not found. Write paths were not run against the real task.
- Tests: `App_UsesNoBuiltInComInterop` (scans every `src/KeyPulse/*.cs` for `[ComImport`, `GetUniqueObjectForIUnknown`, `GetObjectForIUnknown(`, `ComActivation.CreateInstance<`), `TaskScheduler_MissingTask_IsReportedAsNotFound`, `TaskScheduler_NotFoundCodes`. Sentinels `TaskSchedulerCom`, `IsNotFound`.
- **Documentation audit**: README rewritten (5-tab Settings with Reset…, Brightness slider / Brightness settings, Focus Mode, icon size, signed updates, background saves). Corrected false or stale claims: the Organizer does no proportional icon scaling; `IsAutoArrangeActiveAsync` / `UndoLastRestoreAsync` do not exist; the global brightness/contrast lock is OFF by default; update staging is `%LOCALAPPDATA%\KeyPulse\updates`; `Load()` never refreshes the LKG; the self-signed certificate gives no SmartScreen reputation; there is no capture hook; the tray menu, Settings tabs and privileges UI are described as they are now; the repository layout lists every test file; the sentinel count is no longer hard-coded. Noted that `.gitignore` (`[Bb]uild[Ll]og.*`) excludes `developer_tools\BuildLog.ps1`.

### Free Release Signing, NativeAOT Desktop Shell, Desktop Icon Size, Focus Mode & UI Cleanup
- **Release signing (`build\BuildPipeline.ps1`)**: releases were unsigned because `Invoke-CodeSign` only signed when `KEYPULSE_CERT_PATH` was set. It now signs with the pinned self-signed certificate straight from `Cert:\CurrentUser\My` (thumbprint read from `AuthenticodeVerifier.cs`), timestamps via free RFC-3161 servers with fallback, verifies the signer is pinned (`Test-PinnedSignature`), is idempotent, and `Publish-GitHubRelease` stops when the exe is not signed. Verified: signed build -> `TrustedPinnedSigner`, unsigned -> `NotSigned`, tampered signed copy -> `Rejected (0x80096010)`.
- **Desktop Organizer under NativeAOT (`DesktopOrganizerService.Shell.cs`, new)**: release builds logged "COM Interop requires ComWrapper instance registered for marshalling" for every desktop operation (27 times in one user log), so Save / Restore layout failed outside the JIT. `[ComImport]` interfaces, `GetUniqueObjectForIUnknown` and `ComActivation.CreateInstance<IShellWindows>` replaced by `DesktopShellView` (vtable calls, SDK-verified slots). `DesktopOrganizerService` is now `partial`. Startup health line `LogDesktopShellHealthAsync`. Confirmed in the compiled app: "desktop shell reachable; icon size 43 px".
- **Desktop icon size (D1-D4)**: `DesktopLayoutProfile.DesktopIconSize` / `DesktopViewMode`; `IFolderView2` Get/SetViewModeAndIconSize (slots 36/35); restore sets the saved size first (`IconSizeSettleMs` 600) and reports display differences (`DescribeDisplayDifference`); Organizer `IconSizeBanner` + **Reset to normal** (does not save); Save / Update warning dialog (Reset to normal / Save at this size / Cancel); size badge per layout; Update copies the size fields.
- **Focus Mode (F1-F7, `ScreenBrightnessService.FocusMode.cs`, new)**: `ToggleFocusMode`, `PrepareForMainScreenAdjustment`, `CollapseLinkedFocusLocked`, `EndFocusModeBecauseLevelsWereSet`, `ResolvePrimarySlot`, `FocusDimLevels`; config `FocusModeHotkey` (default `Ctrl+Alt+NumPadMultiply`), `FocusModeName`, `FocusModeDimLevel`, `FocusModeLowerContrast`, `FocusModeActive`, `FocusModePrimarySlot`, `FocusModeSavedLevels` (all copied in `CreateSnapshot`). Hooks in `RequestMasterLevelChange`, `RequestIndividualOrLinkedChange`, `TriggerBrightnessStep`, both master-drag starts, `ApplyProfileAsync`, `TriggerShortcutCycleStep`, `TriggerDirectHotkey`. Tray item with checkmark, tooltip suffix (`RefreshTrayTooltip`), slider chip with **Turn off**. `HotkeyManager.DescribeComboList` (friendly names, e.g. `Num *`). `ScreenBrightnessService` is now `partial`; seam `ConnectedMonitorsOverrideForTesting`.
- **UI cleanup**: U1 "Lock relative brightness differential" -> "Keep the gap between screens". U2 duplicate toggles removed from Settings (brightness/contrast lock, organizer auto-restore / auto-backup). U3 names: "Brightness slider", "Brightness settings" (window, overlay ⚙ menu, Settings button), main button "Brightness", "Desktop Organizer". U4 `BrightnessShortcuts` table + **Advanced** expander; `CreateCycleHotkeysPanel` removed; preset / screen-shortcut rows show keys read-only. U5 jargon removed ("Hardware DDC/CI … 250ms Speed Limiter", "Shortcuts (Alternative Keys)" -> "Shortcut keys", "Add to Quick Action Menu" -> "Show in tray menu", "Instant Screen Level Hotkeys" -> "Screen shortcuts"). U7 Organizer: layouts first, save bar under them, options in a collapsed **Automatic** expander with "Reset organizer options". U8 one **Reset…** dialog (`AskResetGroupsAsync`). U9 idle "Ready." removed.
- Tests: `FocusModeAndDesktopIconSizeTests` (19).

### Pre-Ship Architectural Audit Remediation (`AuthenticodeVerifier.cs` (new), `UpdateChecker.cs`, `Program.cs`, `HotKeyManager.cs`, `ConfigStore.cs`, `MainWindow.axaml.cs`, `MainWindow.Settings.cs`, `App.axaml.cs`, `IpcService.cs`, `ScreenBrightnessService.cs`)
- **#1 Update signature**: the subject-name check (`CreateFromSignedFile` + `Subject.Contains("KeyPulse")`) validated nothing - any self-signed `CN=KeyPulse` certificate or a file modified after signing passed. New `AuthenticodeVerifier` runs `WinVerifyTrust` (`WINTRUST_ACTION_GENERIC_VERIFY_V2`, `WTD_UI_NONE`, no revocation network calls) and pins the signer thumbprint (`PinnedSignerThumbprints`). `CERT_E_UNTRUSTEDROOT` / `CERT_E_CHAINING` accepted only for a pinned signer. A signed-but-invalid or unpinned file is rejected even with a matching SHA-256; unsigned files still require a published SHA-256. Pure decision table `Evaluate` is unit tested.
- **#2 Native library fast path**: the existence-only fast path (added in `5a13158`) skipped the stamp/SHA comparison, so an update shipping new SkiaSharp/Avalonia natives loaded the previous build's DLLs and a damaged DLL was never repaired. The fast path now requires `runtime
ative.fingerprint` == `BuildNativeLibFingerprint` (app version + embedded resource names/lengths), a `.stamp` and an `MZ` header per DLL (`IsNativeLibFastPathValid`); the fingerprint is written atomically after full verification.
- **#3 Display change listener**: `WM_DISPLAYCHANGE` / `WM_POWERBROADCAST` are sent messages and never surface from `GetMessage`, so the old `msg.message` branch was dead and `ScreenBrightnessService.OnDisplayChangedOrWoken` never ran (0 log hits over a 14 h overnight log). The hotkey window is now subclassed (`SetWindowLongPtrW` -> `[UnmanagedCallersOnly] SubclassWndProc` -> `CallWindowProcW`) and registers `GUID_CONSOLE_DISPLAY_STATE`; `IsDisplayRefreshTrigger` + 750 ms `ScheduleDisplayRefresh` debounce. The registration-time state report is a baseline only. Verified under NativeAOT.
- **#4 Config writer**: `ConfigStore.QueueSave` + background drain with sequence numbers, read-your-writes `Load`, `Flush()` (exit paths, `ReleaseSingleInstanceLock`, before rollback/wipe copies, before privilege relaunch). `MainWindow.SaveConfig` no longer does disk I/O on the UI thread. Identical saves are skipped. Backups: at most one per 30 min (atomic), retention = newest 5 + newest per day for 14 days (`SelectBackupsToPrune`, timestamp from file name). Safety copy now written atomically.
- **#5 Single config owner**: `ConfigStore.RegisterLiveOwner`; with an owner, `TryUpdate` mutates the main window's live `AppConfig` instead of a disk read-modify-write that the next whole-object save overwrote (Desktop Organizer / Brightness window geometry, LaunchOnBoot mirror). `Load()` no longer writes `config.json` (missing-file LKG recovery and `TryRecoverFromLkg` no longer persist; the next save does).
- **#6 IPC hand-off**: `TrySendAddTarget` returns true only for a fully read, well-formed reply with `Success == true` (`IsPositiveAck`) and bounds the reply wait; oversize targets go to the staged file. Server serves up to 4 concurrent connections on separate pipe instances, each with a 5 s read deadline, and acknowledges after dispatch. `Program.TakeStagedAddTargets` claims `staged-add.txt` by atomic rename before reading (replaces read-then-delete under an in-process `lock(typeof(Program))`) and recovers claimed files left by a crash.
- **#7 Exit handle destruction**: `InvalidateAllSessions(lockTimeoutMs)` returns bool and no longer destroys physical monitor handles without `BusLock` after a timeout. Exit waits at most `App.ExitBusLockTimeoutMs` (1500 ms, was 5000 ms on the UI thread).
- Tests: `PreShipAuditRegressionTests` (26 tests) incl. WinVerifyTrust on a real Microsoft-signed binary, fingerprint gating, display trigger table and debounce, queued-save ordering/snapshot/read-your-writes, backup throttling and retention, live-owner routing, read-only `Load`, ACK parsing, staged-file claim under a concurrent writer, and bus-busy handle preservation.

## [v2026.10.23.1922] - 2026-10-23

### UI/UX Simplification Pass 2 (`ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`, `ScreenBrightnessService.cs`, `App.axaml(.cs)`, `MainWindow.axaml(.cs)`, `MainWindow.Settings.cs`, `BackupService.cs`, `Models.cs`)
- **Overlay ⚙ menu**: Identify Screens and Presets & Setup buttons replaced by one ⚙ `MenuFlyout` (Separate contrast sliders / Identify screens / Presets, shortcuts & setup…). `CreateScreenContainer` gains `showLockRatioToggle` (overlay passes false) and `onAssignKey`; `ScreenContainerView.ShowLockRatioToggle`.
- **⌨ Key per screen** (full window): `OnAssignScreenKey` creates/reuses a slot-specific `ScreenDirectHotkey` (current B/C, `LockRatio = false`) and focuses its recorder box.
- **Tray**: flat menu; "Brightness slider" + presets inline; "QUICK ACTIONS" -> "Quick actions"; `App.axaml` default item renamed.
- **Taken shortcuts**: `DescribeTakenBrightnessHotkeys`, `FriendlyHotkeyPurpose`; `RegisterBrightnessHotkeys` split into a notifying wrapper + `RegisterBrightnessHotkeysLocked`, raising `StateChanged` when the failed set changes. Shown in both windows.
- **Main window rows**: Remove and Duplicate buttons removed from rows (now `EditorDeleteButton` / `EditorDuplicateButton` in the editor, via `RemoveEntryAsync` / `StartDuplicate`); Run shows "▶ Run"; `ActionsColumnWidth` 310 -> 130. Status cell is a coloured `Ellipse` (`RegistrationBrush`) with the words in the tool tip; status column 56..120 (default 64).
- **Settings**: admin badge + 3-state button replaced by a `ToggleSwitch` (`TurnAdminOnAsync` / `TurnAdminOffAsync`) plus a mismatch-only "Restart as admin now" button. "Displays & Icons" split into "Brightness" and "Desktop icons"; tabs now 5 (`BackupService.SettingsTabCount`), Backup & Updates is index 4; per-tab defaults reset split accordingly.
- **Welcome card**: `ScreenBrightnessConfig.HasSeenWelcomeCard` (copied in `CloneConfig`), `BuildWelcomeText`, `CreateWelcomeCard`.
- Full-window status default text is now "Ready.".
- Tests: `TakenHotkeys_AreDescribedInPlainWords_AndClearOnceRegistered`, `WelcomeText_UsesConfiguredStepKeys`, clone test covers `HasSeenWelcomeCard`, settings-tab clamp test uses `SettingsTabCount`.

### Brightness Slider Decluttering (`ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`)
- Overlay footer removed: Quick Presets bar (`_presetsPanel`, `PopulateQuickPresetsBar`) and the "Wheel / ↑↓ supported • Esc to close" hint. Hint moved into the close button tooltip.
- Overlay header: `_headerStatusText` hidden by default (no "Reading live monitor levels..." / "N Displays Active • 250ms Hardware Limiter Ready"); shown in warning colour only for the hardware-read-failed fallback.
- Master row (overlay + full window): `SYNCED MASTER` badge removed; label `⚡ ALL DISPLAYS (SYNCED):` renamed `All screens`.
- Screen cards: `ScreenContainerView` gains `SlidersGrid` / `BrightnessLabelText`. `UpdateContrastInteractivity` hides the contrast column and collapses grid column 1 when `LockRatio` is on or contrast is unsupported; brightness label becomes `Brightness + Contrast` when synced. Sync ratio checkbox hidden when contrast is unsupported; redundant `?` help badge removed.

### Physical Monitor Handle 0 Accepted, Brightness Hotkey Retry & `=` Key Alias (`ScreenBrightnessService.cs`, `HotKeyManager.cs`)
- **Handle 0 is valid**: dxva2 numbers physical monitor handles from 0, so `GetPhysicalMonitorsFromHMONITOR` returns `hPhysicalMonitor == 0` whenever no other process (e.g. Twinkle Tray) holds one. The write path (`WriteDdcMonitorOnBusAsync`), the read path, and `GetOrCreateSession` (creation and cached-session validity) rejected 0 as a null handle, so every DDC/CI write and read was silently skipped after Twinkle Tray exited. Running Twinkle Tray made it work again because it occupied the low handle numbers. Success of `GetPhysicalMonitorsFromHMONITOR` is now the only validity check. Handles are still released in `finally`. `GetOrCreateSession_ZeroHandleReturned_CleansUpHandlesAndDoesNotStore` became `GetOrCreateSession_ZeroPhysicalHandle_IsValidAndStored`.
- **Hotkey retry**: `RegisterBrightnessHotkeys` records every parseable combo whose `RegisterHotKey` failed (typically `ERROR_HOTKEY_ALREADY_REGISTERED` while another app owns it) in `_failedBrightnessHotkeys` and starts a one-shot `System.Threading.Timer` (`HotkeyRetryIntervalMs = 10000`). `RetryFailedBrightnessHotkeys` re-attempts them under `CycleLock`, logs each recovery, raises `StateChanged`, and stops the timer once none remain. `UnregisterAllBrightnessHotkeys` clears the pending list and timer. Failure log now includes `win32Err`. Seams: `BrightnessHotkeyRegisterOverrideForTesting`, `BrightnessHotkeyUnregisterOverrideForTesting`, `RetryFailedBrightnessHotkeysForTesting`.
- **`=` key alias** (`HotKeyManager.cs` `KeyNameAliases`): `"="` now maps to `VK_OEM_PLUS` (0xBB). The shipped default `StepUpHotkey` `"Ctrl+Alt+="` was unparseable (`ParseCombo` returned false), so it never registered on any machine.
- Covered by `ScreenBrightnessHotkeyRetryTests` and `DdcHandleAllocationRaceTests`. New source-scan guard `PhysicalMonitorHandleZeroGuardTests` fails the test gate if any physical-handle-vs-`IntPtr.Zero` comparison returns to `ScreenBrightnessService.cs`. Documented as guard rail 9 in `project_structure.txt` and as a Known Pitfall in `docs/architecture/screen-brightness.md`.

## [v2026.10.23.1540] - 2026-10-23

### Documentation Split into Entry Point, Router and Subsystem Files (`project_structure.txt`, `docs/index.md`, `docs/architecture/*.md`, `developer_tools/Pull_Code_files.py`)
- **`project_structure.txt`** is now the mandatory entry point only (~7 KB, was ~120 KB): project overview, global directives (changelog, no reflection, Dev Mode isolation, UI thread, `ConfigStore`-only config, atomic writes, PerMonitorV2, Windows-only) and the full hardware I2C/DDC guard-rail block, then a pointer to `docs/index.md`.
- **`docs/index.md`** routes by task and by source file to exactly the subsystem file(s) a change needs.
- **`docs/architecture/`**: `boot-install-update`, `main-window`, `hotkeys-input`, `backup-restore`, `desktop-organizer`, `screen-brightness`, `persistence-interop`, `dev-workflow-release`, `paths`, `repository-layout`. Content moved verbatim; each subsystem's "NEVER" directives moved into its own file. Only headings and two cross-file "see below" references were rewritten as links.
- **`Pull_Code_files.py`**: manifest text names the entry point, router and `docs/architecture/*.md` (docs were already bundled first via the `docs\` group).

### Uninstaller Wipe-Copy Cleanup & Documentation Audit (`SetupWindow.cs`, `project_structure.txt`)
- **Uninstaller (`SetupWindow.cs`)**: the Step 3.5 purge of pre-wipe safety copies beside `%APPDATA%\KeyPulse` now also deletes `KeyPulse.config.lkg.before-wipe-*.json` and `KeyPulse.screen_brightness.before-wipe-*.json`; both were created by `ConfigStore.SaveAllWipeSafetyCopies` but survived uninstall.
- **Docs (`project_structure.txt`)**: corrected the config wipe-copy name (`KeyPulse.before-wipe-*.json`, plus `KeyPulse.config.lkg.before-wipe-*.json`); release staging (clean tree + `$releaseFiles`, not `git add -A`) and order (draft upload -> SHA-256 verify -> atomic push -> promote; no `--verify-tag`); `ApplyProfileToHardwareDeltaOnlyAsync` with `await Task.Delay(30)` (not `Thread.Sleep`); `WriteFeatureAsync` / `WriteSingleScreenHardwareWithRetryAsync` names; removed "unconditional blind writes" and "low-level keyboard capture" claims; contrast 5% floor; 15-minute auto-snapshot startup delay; changelog directive (`docs/changes.md` technical, `docs/CHANGELOG.md` user-facing). Documented `KEYPULSE_DEV_HOME` (also activates Dev Mode), `KEYPULSE_DEV_LOG_DIR`, `KEYPULSE_TEST_MODE`, `KEYPULSE_CERT_PATH`. Removed the dead foreground-guard directive, the non-existent `pull_code.cmd`, a duplicate monitor-handle directive and change history; added `LICENSE` to the tree.

### Hardware Consent & Laptop Backlight Guard Rails (`BackupService.cs`, `MainWindow.Backup.cs`, `MainWindow.Settings.cs`, `ScreenBrightnessService.cs`, `developer_tools/Find_and_Remove_Comments.py`)
- **Disclaimer consent is per PC (`BackupService.PrepareScreenBrightnessForRestore`)**: a restored backup used to carry `DisclaimerAccepted = true`, so whoever restored it on another PC got DDC/CI hardware control without ever seeing the disclaimer. The restored value is now replaced with this PC's answer; if this PC never accepted, Screen Brightness is restored disabled and the disclaimer is shown after a successful restore (accepting enables it and registers its hotkeys). A failed restore never prompts.
- **`\\.\LCD` only for built-in panels (`ScreenBrightnessService.GetInternalPanelDeviceNames`)**: the laptop backlight read/write fallback was gated on `IsPrimary || slotIndex == 0`, so an external primary monitor that refused DDC/CI changed the laptop panel instead (and overwrote both AC and DC power-plan brightness). It is now gated on `ConnectedMonitorDescriptor.IsInternalPanel`, resolved via `QueryDisplayConfig` + `DisplayConfigGetDeviceInfo` (output technology INTERNAL, DISPLAYPORT_EMBEDDED, UDI_EMBEDDED). Any detection failure yields an empty set, i.e. no LCD writes. Seam: `InternalPanelDeviceNamesOverrideForTesting`.
- **Brace check ignores literals (`Find_and_Remove_Comments.py`)**: `check_syntax` counted `{`/`}` inside strings and comments, flagging test files with intentionally malformed JSON as "Mismatched Braces". `strip_literals` / `skip_literal` now remove comments, char literals, regular/verbatim/interpolated (with nested holes) and raw string literals before counting.
- **Tests (`tests/KeyPulse.Tests/HardwareConsentAndPanelGuardTests.cs`)**: restore consent handling (3 cases) and built-in connector classification (8 cases).

### Dead Code Removal & CI Project Path Fix (`HotKeyManager.cs`, `MainWindow.Actions.cs`, `SetupWindow.cs`, `CryptoHelper.cs`, `DesktopOrganizerService.cs`, `BackupService.cs`, `.github/workflows/ci.yml`, `project_structure.txt`)
- **Removed remnants of the retired low-level keyboard hook (`HotKeyManager.cs`)**: `WM_KEYDOWN`/`WM_SYSKEYDOWN`/`WM_KEYUP`/`WM_SYSKEYUP`, `UpdateCaptureModifierState`, `ResetCaptureModifierState`, the `_captureCtrlDown`/`_captureAltDown`/`_captureShiftDown`/`_captureWinDown` fields (nothing ever set them to `true`, so `GetModifierSnapshot` is behaviourally unchanged), `IsKeyPulseForeground`, its `CurrentProcessId` field, and the now-unused `GetForegroundWindow`/`GetWindowThreadProcessId` P/Invokes.
- **Removed uncalled members**: `MainWindow.TryFindGoogleChrome`, the `SetupWindow.TryCreateShortcutViaPowerShell` stub (always returned `false`), `CryptoHelper.IsProtectedValue`, `DesktopOrganizerService.IsAutoArrangeActiveAsync` / `IsAutoArrangeActiveDetailedAsync` / `UndoLastRestore` / `UndoLastRestoreAsync` (the UI uses `UndoLastRestoreDetailedAsync`; internal callers use synchronous `IsAutoArrangeActive`), and the write-only `BackupInspection.DesktopProfileCount`.
- **CI (`.github/workflows/ci.yml`)**: `dotnet restore` and `dotnet publish` pointed at a non-existent root `KeyPulse.csproj`; both now target `src/KeyPulse/KeyPulse.csproj`.
- **Docs (`project_structure.txt`)**: the "Capture Hook" bullet described a `HookCallback`/`IsKeyPulseForeground` guard that no longer exists; it now describes the actual Avalonia `KeyDown` capture and the `IsCaptureMode` retry-timer gate.

### Desktop Organizer UI Thread Non-Blocking STA Dispatcher (`DesktopOrganizerService.cs`, `DesktopOrganizerWindow.axaml.cs`, `project_structure.txt`)
- **Dedicated Background STA Worker Dispatcher (`DesktopOrganizerService.cs`)**:
  - Removed short-circuit `if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return action();` which previously executed out-of-process Shell COM calls directly on Avalonia's UI dispatcher thread whenever invoked from the UI.
  - Implemented a dedicated, serialized background STA worker thread (`DesktopOrganizer_STA_Worker`) and work queue (`BlockingCollection<Action>`) via `RunInSta<T>` / `RunInStaAsync<T>` with `TaskCompletionSource<T>`, completely isolating Shell COM IPC (`IShellWindows`, `IFolderView`, `IShellBrowser`, `SelectAndPositionItems`) from the UI dispatcher.
  - Added re-entrancy bypass on the worker thread (`if (Thread.CurrentThread == _staThread) return action();`) preventing deadlocks when nested operations execute (e.g. `RestoreLayoutCore` invoking `IsAutoArrangeActive` or `CaptureCurrentLayout`).
  - Preserved COM apartment initialization flags (`CoInitializeEx` with `COINIT_APARTMENTTHREADED = 2`) and balanced cleanup (`CoUninitialize`) in guaranteed `finally` scopes.
  - Integrated cooperative `CancellationToken` checks at task dequeue, entry points, and throughout icon position loops, immediately aborting execution on cancellation without PIDL memory leaks.
  - Provided non-blocking asynchronous APIs (`CaptureCurrentLayoutAsync`, `CaptureCurrentLayoutDetailedAsync`, `RestoreLayoutAsync`, `RestoreLayoutDetailedAsync`, `UndoLastRestoreAsync`, `UndoLastRestoreDetailedAsync`, `IsAutoArrangeActiveAsync`, `IsAutoArrangeActiveDetailedAsync`) while maintaining full synchronous wrapper compatibility.
- **UI Offloading & Frame Rate Retention (`DesktopOrganizerWindow.axaml.cs`)**:
  - Refactored `restoreBtn.Click`, `updateBtn.Click`, `SaveCurrentLayout_Click`, and `Undo_Click` in `DesktopOrganizerWindow` to await `RestoreLayoutDetailedAsync`, `CaptureCurrentLayoutDetailedAsync`, and `UndoLastRestoreDetailedAsync` directly, eliminating `Task.Run` overhead and preventing UI thread frame drops.
- **Automated Regression Test Suite (`tests/KeyPulse.Tests/DesktopOrganizerUiThreadComBlockTests.cs`)**:
  - Added 14 unit tests validating STA offloading from simulated UI dispatcher threads, background worker thread configuration, nested re-entrancy without deadlocks, non-blocking asynchronous execution, cancellation token abort, and exception re-throwing semantics.

### Clipboard Thread Affinity & HWND Leak Remediation (`InputSimulator.cs`, `project_structure.txt`)
- **Persistent Dedicated Window Handle Binding (`InputSimulator.cs`)**:
  - Eliminated ephemeral thread message window instantiation via `CreateWindowEx(0, "Static", "KeyPulseClipboardWindow", ...)`.
  - Refactored `GetClipboardOwnerHwnd()` to prioritize `HotkeyManager.MessageWindowHandle`, which is hosted on a persistent STA Win32 message-loop thread with process lifecycle.
  - Added thread-safe `_clipboardHwndLock` synchronization and `IsWindow` validation to detect and discard defunct/destroyed window handles.
  - Implemented safe fallback to `IntPtr.Zero` (binding clipboard ownership to the current task/process) if `HotkeyManager.MessageWindowHandle` is not yet initialized or when the window handle is destroyed.
  - Enhanced `SafeOpenClipboard()` with exponential backoff (5 ms to 40 ms) and secondary fallback to task-level ownership (`OpenClipboard(IntPtr.Zero)`) if window-bound open fails, completely preventing `ERROR_INVALID_WINDOW_HANDLE` (1400) failures and clipboard paste starvation.
  - Added comprehensive test suite in `tests/KeyPulse.Tests/ClipboardThreadHwndLeakTests.cs` validating handle binding, defunct handle recovery, thread pool concurrency, paste injection, and zero GDI/USER object handle leaks.

### Screen Brightness Atomic Persistence & Backup Resilience (`ScreenBrightnessService.cs`, `AtomicFileWriter.cs`)
- **Atomic File Swapping via `AtomicFileWriter.WriteAtomic`**:
  - Refactored `ScreenBrightnessService.SaveConfigInternal` to utilize `AtomicFileWriter.WriteAtomic` for configuration file persistence (`screen_brightness.json`) and Last-Known-Good backup rotation (`screen_brightness.lkg.json`), removing unsafe `File.Copy(..., overwrite: true)` calls that risked 0-byte truncation on power loss.
  - Added deterministic `try...finally` cleanup in `AtomicFileWriter.WriteAtomic` and `SaveConfigInternal` (`CleanupOrphanedTempFiles`) ensuring failed or stale staging `.tmp` files are never leaked on disk.
  - Preserved a 5-attempt retry loop with exponential backoff (`40 * (attempt + 1)` ms) and structured diagnostic logging via `LogDdc` for transient file lock contention.
  - Added comprehensive test coverage in `tests/KeyPulse.Tests/ScreenBrightnessAtomicPersistenceTests.cs`.

## [v2026.10.20.2010] - 2026-10-20

### Screen Brightness, Desktop Layout Inline Editing & Input Simulation Reliability (`ScreenBrightnessService.cs`, `App.axaml.cs`, `DesktopOrganizerWindow.axaml.cs`, `InputSimulator.cs`)
- **Brightness Step Hotkeys Persistence (`ScreenBrightnessService.cs`, `App.axaml.cs`)**:
  - Removed early return bypassing `SaveConfig` in `TriggerBrightnessStep` when `cfg.LockMonitorDifferential || connectedSlots.Count == 1`.
  - Added `SaveConfigInternal(cfg)` inside `RequestMasterLevelChange` lock to guarantee immediate disk persistence for both step hotkey presses and master +/- nudge clicks.
  - Added `ScreenBrightnessService.FlushConfig()` to `App.Exit_Clicked` to ensure all in-memory brightness state is written before process termination.
- **Desktop Layout Inline Rename Cancellation (`DesktopOrganizerWindow.axaml.cs`)**:
  - Guarded `renameBox.LostFocus` by inspecting `cancelRenameBtn.IsPointerOver` and binding `cancelRenameBtn.PointerPressed` to `CancelRename()`, preventing unwanted rename commits when clicking Cancel.
  - Restored `renameBox.Text = profile.Name` upon rename cancellation.
- **Resilient Clipboard Restore (`InputSimulator.cs`)**:
  - Enhanced `RestoreClipboard` with a 40-attempt (up to 1,000 ms) retry loop around `SafeOpenClipboard` to accommodate contention from external clipboard monitors and history managers.
  - Added exception handling and detailed format restoration metrics logging.

## [v2026.10.20.1850] - 2026-10-20

### Windows Application Security & False-Positive Remediation (`HotKeyManager.cs`, `Program.cs`, `SetupWindow.cs`, `ScreenBrightnessWindow.cs`, `app.manifest`, `BuildPipeline.ps1`)
- **Keylogger Hook Elimination (`HotKeyManager.cs`, `ScreenBrightnessWindow.cs`)**:
  - Fully purged `SetWindowsHookEx(WH_KEYBOARD_LL)`, `UnhookWindowsHookEx`, `CallNextHookEx`, and low-level keyboard hook callback delegates from the codebase.
  - Migrated in-app shortcut recording in `MainWindow.axaml.cs` and `ScreenBrightnessWindow.cs` to native Avalonia `KeyDown` events with `MapAvaloniaKeyToVirtualKey`, maintaining standard Win32 `RegisterHotKey` for background global shortcuts.
  - Zero low-level keyboard hooks remain in the compiled binary PE import table, eliminating false-positive `Behavior:Win32/Keylogger` detections.
- **Dropper Pattern Fast-Path (`Program.cs`)**:
  - Implemented early fast-path check in `ExtractNativeLibs()`: verifies whether `libSkiaSharp.dll`, `av_libglesv2.dll`, and `libHarfBuzzSharp.dll` already exist in `RuntimeLibDir`.
  - When verified, skips decompression, resource reading, `.tmp` file staging, and stamp writing entirely, invoking `SetDllDirectory()` directly in < 1 ms.
- **Canary Crash Recovery File Swapping (`Program.cs`)**:
  - Replaced out-of-process `cmd.exe /c ping 127.0.0.1 -n 2 >nul & move /y ... & start ...` with native in-process C# file relocation (`File.Move` to `.old`, `File.Copy` backup, and `MoveFileEx(oldExe, null, MOVEFILE_DELAY_UNTIL_REBOOT)`).
  - Eliminates LOLBAS process creation and ping delay loops flagged by behavioral sandboxes.
- **PowerShell Bypass Removal (`SetupWindow.cs`)**:
  - Removed `TryCreateShortcutViaPowerShell` executing `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command ...`.
  - Windows shortcuts (`.lnk`) now rely exclusively on unmanaged COM VTables (`IShellLinkW` / `IPersistFile`), preventing Windows Defender Exploit Guard alerts.
- **Single-File Setup & Staging Cleanup (`Program.cs`, `App.axaml.cs`)**:
  - Removed secondary child process spawn (`--install-worker`) when running outside the installation directory. `App.axaml.cs` directly instantiates `SetupWindow` in the primary process.
  - Staged uninstaller in `%LOCALAPPDATA%\KeyPulse_Uninstall` now retains the canonical `KeyPulse.exe` name instead of `KeyPulse_Uninstaller.exe`.
- **PE Manifest & Trust Alignment (`app.manifest`, `BuildPipeline.ps1`)**:
  - Changed `app.manifest` assemblyIdentity from `KeyPulse.Desktop` to `KeyPulse`, matching `OriginalFilename` and `TargetName`.
  - Removed fallback to untrusted self-signed `.pfx` certificate in `BuildPipeline.ps1`, avoiding `CERT_E_UNTRUSTEDROOT` SmartScreen blocks while enforcing RFC-3161 SHA-256 timestamping when signing certificates are configured.

## [v2026.10.20.1705] - 2026-10-20

### Display Hardware Control Lockup & Autonomous DDC/CI Bus Recovery (`ScreenBrightnessService.cs`, `HotKeyManager.cs`)
- **Root Cause Analysis & Throttle State Machine Deadlock Fix**:
  - Investigated issue where KeyPulse monitor brightness control suddenly ceased responding after monitor sleep or idle timeouts, only recovering if Twinkle Tray was launched as Administrator.
  - Root Cause 1: In `ExecutePendingWriteForSlot`, `throttle.LastWrittenBrightness = targetB` and `throttle.LastWrittenContrast = targetC` were unconditionally updated regardless of whether `WriteSingleScreenHardwareWithRetry` succeeded. When a monitor entered DPMS sleep or had an I2C bus timeout, the write failed but the throttle recorded the target as written. Subsequent slider adjustments or hotkey presses back to that value were discarded as "targets unchanged", permanently deadlocking hardware writes.
  - Root Cause 2: KeyPulse lacked OS-level display change and power broadcast listeners. Twinkle Tray listened to `WM_DISPLAYCHANGE` and `WM_POWERBROADCAST`, issuing privileged VESA VCP wake commands (`0xDF`, `0xD6`, `0x10`) that reset the GPU display controller's I2C multiplexer. Running Twinkle Tray elevated reset the GPU driver's I2C bus, which indirectly allowed KeyPulse to communicate again.
  - Fix: In `ExecutePendingWriteForSlot`, guarded throttle updates so `LastWrittenBrightness` and `LastWrittenContrast` only update when `written == true`.
  - Added `WakeDdcBus(IntPtr hPhys)` issuing non-destructive VESA VCP `0xDF` and `0x10` handshake queries to wake dormant display scalers and synchronize I2C clocks.
  - Added physical monitor handle cache invalidation and settling delay prior to retry in `WriteSingleScreenHardwareWithRetry`.
  - Converted `HotKeyManager` message window from `HWND_MESSAGE` (`-3`) to a top-level hidden unowned window (`IntPtr.Zero`), enabling reception of broadcast `WM_DISPLAYCHANGE` (`0x007E`) and `WM_POWERBROADCAST` (`0x0218`) messages.
  - Dispatched `ScreenBrightnessService.OnDisplayChangedOrWoken()` and `DesktopOrganizerService.HandleDisplayChangeDebounced()` on broadcast events, restoring autonomous bus recovery without external dependencies.

### Master Slider Ceiling Breakthrough Virtual Level Batch Updates (`ScreenBrightnessService.cs`, `ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`)
- Added `SetScreenLevelsBatch` overload taking 5-tuples `(SlotIndex, Brightness, Contrast, VirtualBrightness, VirtualContrast)` in `ScreenBrightnessService`.
- Updated `ApplyMasterSliderMovement` in `ScreenBrightnessOverlayWindow` and `ScreenBrightnessWindow` to maintain uncompressed linear differential offsets (`vb`, `vc`) during ceiling and floor breakthrough.
- Removed destructive `ReanchorAllScreens()` call from master slider `PointerReleasedEvent`, preserving relative differential ratios seamlessly when dragging back down from 100%.

### Preset Target Sliders In-Memory Update & Pointer Release Persistence (`ScreenBrightnessWindow.cs`)
- Removed synchronous `ScreenBrightnessService.SaveConfig(cfg)` from `bSlider.PropertyChanged` and `cSlider.PropertyChanged` in preset editor rows.
- Bound persistence to `PointerReleasedEvent` and `PointerCaptureLostEvent`, updating in-memory during drag and writing to disk only upon user release.

### Dynamic Quick Presets Bar in Overlay (`ScreenBrightnessOverlayWindow.cs`)
- Promoted local `presetsPanel` to private field `_presetsPanel`.
- Wired `PopulateQuickPresetsBar(_presetsPanel)` inside `OnServiceStateChanged()`, dynamically synchronizing quick preset buttons, active highlight states, and labels upon profile switches or configuration modifications.

### Screen Direct Hotkey Default Baseline Standardization (`Models.cs`)
- Updated `ScreenDirectHotkey.Brightness` and `Contrast` initial factory defaults from 65% to 50% to align with application-wide 50% balanced baseline.

### Desktop Shell COM PIDL Leak Prevention on Cancellation (`DesktopOrganizerService.cs`)
- Wrapped `RestoreLayout` loop and unsaved item positioning in `try ... finally` blocks to guarantee `CoTaskMemFree` is called for every unmanaged `item.Pidl` pointer in `unsavedItems`, preventing shell memory leaks when layout restoration is cancelled.

## [v2026.10.20.1259] - 2026-10-20

### Master Slider Drag Boundary Physics & Breakthrough Interpolation (`ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`, `ScreenBrightnessService.cs`)
- **Two-Stage Drag Boundary Physics**:
  - Implemented `_brickWallUp` and `_brickWallDown` calculations based on drag baseline screens.
  - Phase 1 stops master slider motion firmly at the brick wall once the highest screen reaches 100% or lowest reaches 0%, preserving relative differentials.
  - Phase 2 (`_breakthroughUp` / `_breakthroughDown`) activates on the second pull/gesture past the wall, interpolating remaining displays from their brick-wall value to 100% (or 0%) smoothly.
  - Fixed premature drag session cancellation in `PointerCaptureLostEvent`.
  - Added `SetScreenLevelsBatch` in `ScreenBrightnessService` for atomic multi-screen level updates during master drag.

### Inter-Display Sync Averaging & 1:1 Lockstep Tracking (`ScreenBrightnessService.cs`, `ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`)
- **Immediate Averaging on Link (`ScreenBrightnessService.SetScreenLinkedToNext`)**:
  - When `isLinked` becomes true, calculates average brightness and contrast across all screens in the linked group and assigns both immediately.
  - Queues throttled hardware writes and notifies UI state immediately.
- **1:1 Live Lockstep (`ScreenBrightnessService.RequestIndividualOrLinkedChange`)**:
  - When dragging an individual slider in a linked pair, sets linked companion displays directly to match the dragged level 1:1.
- **Preserved `IsLinkedToNext` across Hardware Reads**:
  - Added missing `IsLinkedToNext = slotCfg.IsLinkedToNext` assignment in `ReadSingleScreenHardware` and fallback `results[i]`, preventing async hardware reads from clearing linked state.
- **Win32 Monitor Enumeration Caching**:
  - Added 250ms debounce cache to `GetConnectedSlotIndices`, eliminating high-frequency `EnumDisplayMonitors` calls during slider drag ticks.
- **Synchronous UI Dispatch on Current Thread**:
  - In `OnServiceStateChanged`, executes update synchronously if `Dispatcher.UIThread.CheckAccess()` is true, ensuring zero-latency lockstep slider animation.

### Default Preset Values Update (`ScreenBrightnessService.cs`, `Models.cs`, `ScreenBrightnessWindow.cs`)
- Updated factory shipping defaults:
  - Screen default levels: 50% across Screen A, B, C.
  - Night / Low preset: 25% brightness & contrast.
  - Balanced preset: 50% brightness & contrast.
  - Daylight / Competitive preset: 75% brightness & contrast.
  - Updated restore defaults dialog text to reflect 25%, 50%, 75%.

## [v2026.10.20.1219] - 2026-10-20

### Inter-Display Link/Sync Connectors & Real-Time Slider Propagation (Models.cs, ScreenBrightnessService.cs, ScreenBrightnessOverlayWindow.cs, ScreenBrightnessWindow.cs)
- **Pairwise Display Sync Data Model (Models.cs, ScreenBrightnessService.cs)**:
  - Added IsLinkedToNext (bool, default alse) to ScreenHardwareSetting and ScreenLiveState.
  - Added GetLinkedSlotGroup(ScreenBrightnessConfig cfg, int slotIndex) resolving transitive connected display groups across adjacent slots.
  - Added SetScreenLinkedToNext(int slotIndex, bool isLinked) persisting pairwise links and re-anchoring baseline offsets.
  - Implemented RequestIndividualOrLinkedChange(slotIndex, brightness, contrast, isBrightnessChanged, isContrastChanged): when a slider on an individual screen changes, propagates delta movements symmetrically across all linked displays in its sync group while respecting individual monitor LockRatio configurations.
- **Inter-Display Link Connector UI (ScreenBrightnessOverlayWindow.cs, ScreenBrightnessWindow.cs)**:
  - Inserted high-contrast ⇄ SYNC toggle buttons between adjacent display cards within _containersGrid (columns *, Auto, *, Auto, *).
  - Active linked state features deep sky blue #0369A1 background, electric cyan #38BDF8 border, bold white glyphs, and descriptive tooltips. Unlinked state features subtle #1E293B background and #94A3B8 foreground.
  - Narrowed display container card padding from 12, 10 to 10, 8 for sleek multi-monitor layout balance.
- **Master Slider Disk Thrashing & Boundary Stutter Elimination**:
  - Removed synchronous SaveConfig(cfg) on every drag tick in RequestMasterLevelChange, enforcing strictly in-memory updates. Disk writes are deferred to the existing background trailing-edge throttle in ExecutePendingWriteForSlot.
  - Added preserveVirtual: true in RequestScreenLevelChangeInternal so boundary clamp writes do not destroy VirtualBrightness or VirtualContrast offset memory.
  - Cached container grid configuration (_lastRenderedScreenConfig) to prevent destructive visual tree tearing (_containersGrid.Children.Clear()) on every slider tick.
- **Live Vertical Sliders Visual Tracking Fix**:
  - Removed unconditional if (view.UserTouched) return; block in ScreenContainerBuilder.SyncFromConfigState.
  - Added IsDraggingBrightness and IsDraggingContrast tracking to ScreenContainerView, ensuring vertical companion sliders glide live with master or companion slider adjustments without fighting local cursor drags.

## [v2026.10.20.0939] - 2026-10-20

### Multi-Monitor Virtual Clamping Memory & Drag Session State (`Models.cs`, `ScreenBrightnessService.cs`, `ScreenBrightnessOverlayWindow.cs`, `ScreenBrightnessWindow.cs`)
- **Virtual Clamping Offsets (`Models.cs`, `ScreenBrightnessService.cs`)**:
  - Added `VirtualBrightness` and `VirtualContrast` (default 65, clamp range `[-100, 200]`) to `ScreenHardwareSetting`.
  - In `RequestMasterLevelChange`, calculated `newVirtualB = Math.Clamp(screen.VirtualBrightness + delta, -100, 200)` and derived physical level `newPhysicalB = Math.Clamp(newVirtualB, 0, 100)`. Hardware writes clamp to valid [0, 100] DDC/CI / backlight ranges, while differential offsets are remembered even when multiple screens hit 0% or 100%.
  - Added `ReanchorAllScreens()` called on individual slider changes to synchronize `VirtualBrightness = LastBrightness` and `VirtualContrast = LastContrast`, establishing the new differential ratio without offset drift.
  - Added `_isUserDraggingMaster` drag session tracking attached via pointer capture events (`PointerPressed`, `PointerReleased`, `PointerCaptureLost`) to prevent background state synchronization from interrupting or resetting the slider thumb mid-drag.
  - Master slider baseline in both main window and overlay window now tracks the rounded average of all connected screens.

### UI Simplification & Custom Display Nickname Propagation
- **Master Stepper Controls**:
  - Replaced `−5%` / `+5%` labels with minimalist `−` / `+` bold 16pt glyphs styled with 32x30 square footprint, centered alignment, and hand cursor.
- **Consistent Display Nickname Display**:
  - In `ScreenContainerBuilder.CreateScreenContainer`, `ApplyLiveStateToContainer`, and `SyncFromConfigState`: when a custom nickname is present, `SlotBadge` is hidden (`IsVisible = !hasCustomNick`) and title displays the nickname directly.
  - In `ScreenBrightnessWindow` direct shortcut and preset editor rows: display `sCfg.CustomNickname` directly instead of prepending default slot names.
  - In `ScreenBrightnessService.ShowIdentifyBanners`: prominent identification banner shows custom nickname directly.
- **Overlay Window Renaming**:
  - Renamed "Quick Sliders (Overlay)" to "Brightness/Contrast Slider" across `App.axaml.cs` tray menu, `ScreenBrightnessWindow.cs`, and `ScreenBrightnessOverlayWindow.cs`.

### Non-Intrusive Desktop Shortcut on Update (`SetupWindow.cs`)
- In `InstallWorkerAsync` Step 5, added probe checking `(_isUpdate || isUpgrade) && desktop != null && !File.Exists(desktop)`. When detected, desktop shortcut creation is skipped (`desktop = null; shouldCreateDesktop = false`), avoiding unwanted shortcut re-creation on clean desktops. Updated `CreateShortcutsAsync` with `desktopShortcutRequested` parameter to avoid false-positive warning logs.

### Update Installer Elevation & Admin Task Preservation Resilience
- **Scheduled Task Fast-Path & Non-Elevated Protection (`Program.cs`)**:
  - In `Program.CreateOrUpdateAdminTask`, added a non-destructive fast-path querying `TryGetAdminTaskViaCom` and `RunSchtasks /Query /XML`. If `KeyPulse_AdminTask` is already registered, targets `Program.ExePath`, and possesses `<RunLevel>HighestAvailable</RunLevel>`, it verifies XML integrity without invoking destructive `RegisterTask` or `schtasks /Create /XML /F` commands that fail with `ERROR: Access is denied` under unelevated tokens.
  - Enabled non-elevated task state transitions using `schtasks /Change /TN KeyPulse_AdminTask /ENABLE` and `/DISABLE`.
  - Added elevated fallback helper invoking `ExePath --setup-admin-task --for-user "{user}"` with `Verb = "runas"` if an unelevated installer must create a fresh task.
- **Update Worker Elevation Trigger (`MainWindow.axaml.cs`)**:
  - In `ExecuteRestart()`, evaluated `shouldElevate = Program.IsElevated || Program.IsAdminTaskInstalled() || Program.GetAdminTaskState() == Program.AdminTaskState.Enabled`.
  - Configured updater child process `ProcessStartInfo` to launch with `Verb = "runas"` and append `--was-elevated` whenever administrative privileges or startup tasks are active.
- **Setup Window Progress Feedback (`SetupWindow.cs`)**:
  - Refined Step 6 logging to "Preserved Administrator privileges (logon task configured with battery restrictions disabled)."

### Settings & Preferences Information Architecture & Wiring (Audit Issues #1–#17)
- **Settings Architecture & Tab Sprawl Consolidation (#9)**: Consolidated settings from 8 tabs into 4 top-tier application categories: General (category 0: Startup, Sound, Typing delay, Web Browser, Admin mode), Appearance (category 1: Light/Dark/System theme), Displays & Icons (category 2: Screen Brightness & Desktop Organizer), and Backup & Updates (category 3: Updates, Backup/Import, Danger Zone).
- **Desktop Organizer Automation Settings (#10)**: Surfaced AutoRestoreOnDisplayChange and AutoPeriodicSnapshotEnabled checkboxes directly on the Displays & Icons preferences card in MainWindow.axaml.cs, synchronized with DesktopOrganizerService.
- **Conditional Update Channel Dimming (#11)**: Implemented RefreshUpdateChannelInteractivity() to dynamically disable and dim channelCombo (55% opacity) when AutoCheckForUpdates is disabled.
- **Typing Delay Inline Validation (#12)**: Added inline speedErrorText block validating 1–200 ms range inputs, auto-reverting to current config on invalid entries.
- **Admin Privilege Microcopy & Light Contrast (#5, #15)**: Simplified privilege elevation buttons to concise native text ("Run as Admin", "Revert to User") with WCAG AA compliant theme-aware styling.
- **Expanded Preferred Web Browser Selection (#3, #16)**: Added PreferredBrowser to AppConfig and BackupPayload, with support for "System", "Chrome", "Edge", "Firefox", and "Brave", complete with real-time detection via TryFindBrowser and automatic fallback.
- **Backup State Persistence & Settings Window Memory (#1, #8)**: Added SettingsWindowState (Normal, Maximized) and serialized PreferredBrowser, AutoCheckForUpdates, UpdateChannel, and SkippedUpdateVersion into BackupPayload and ApplyBackupPayload.
- **Password Mask/Reveal Toggle (#4)**: Added interactive 👁 toggle buttons to password fields in AskBackupPassphraseAsync and AskUnlockPassphraseAsync.
- **Modal Window Ownership & Settings Single-Instance (#6, #7)**: Added _activeSettingsWindow guard to prevent duplicate Settings instances and established modal parenting (ShowDialogOrWindowAsync(..., owner: w)) for all child dialogs.
- **Non-Topmost Dialog Focus (#17)**: Removed forced topmost flags in ConfirmSettingsActionAsync to preserve clean system Z-ordering.

### Screen Brightness & Tray Lifecycle (#50–#54)
- **Systray Navigation Auto-Hide (#50)**: In MainWindow.axaml.cs, added `this.Hide()` when opening ScreenBrightnessWindow, DesktopOrganizerWindow, or Settings from the system tray menu.
- **Differential Synced Master Brightness Slider (#51)**: Renamed master bar to ⚡ ALL DISPLAYS (SYNCED): with a SYNCED MASTER badge. Moving individual screen sliders recalibrates differential baselines (UpdateMasterBaselineFromScreens), preserving custom per-monitor offsets during master slider or hotkey adjustments.
- **Movable, Resizable & Memory-Enabled Overlay (#52)**: Enabled CanResize = true and BeginMoveDrag on ScreenBrightnessOverlayWindow. Persisted OverlayWindowX, OverlayWindowY, OverlayWindowWidth, and OverlayWindowHeight in ScreenBrightnessConfig. Fixed slider clipping by setting slider MinHeight = 110, card ClipToBounds = true, and wrapping status text.
- **Master Slider Visual Distinction (#53)**: Applied linear gradient styling (#162032 to #1e1b4b), vibrant border gradient (#38BDF8 to #818CF8), and SYNCED MASTER badge to master control bars.
- **Custom Shortcut Keys Table Alignment (#54)**: Standardized zero margins and padding in ListBox.ShortcutList in App.axaml, aligned headers in MainWindow.axaml, and synchronized horizontal scroll offsets in HotkeyList_ScrollChanged.

### Process Elevation & Admin Mode Notice
- **One-Click Admin Relaunch from Startup Notice**: Replaced static error popup in VerifyAdminModeIsRealAsync() with a dedicated dialog containing an immediate "Restart As Administrator" action button and RelaunchAsAdministrator(adminNoticeWin), enabling seamless elevation via UAC with clean state persistence and mutex handoff.

### Hardware Display Control & DDC/CI Interop
- **DDC/CI Concurrency Hardening & Direct Write Throttling (`ScreenBrightnessService.cs`)**:
  - In `TryWriteDdcMonitor`, eliminated redundant pre-write I2C read queries that previously triggered I2C bus lockups and slider freezes when run concurrently with other monitor utilities (e.g., Twinkle Tray).
  - Implemented a 3-attempt hardware write retry loop with a 35ms sleep between attempts (`Thread.Sleep(35)`) for both brightness (`SetMonitorBrightness` / VCP `0x10`) and contrast (`SetMonitorContrast` / VCP `0x12`).
  - Standardized inter-command pause between brightness and contrast writes to 40ms (`Thread.Sleep(40)`).
  - Added a 50ms pause before re-querying monitor handles via `BindMonitorsToSlots(cfg)` upon write failures.
  - In `ReadAllScreensLiveAsync`, replaced parallel polling with serialized sequential execution with a 35ms delay between physical displays (`await Task.Delay(35, ct)`), eliminating GPU I2C multiplexer bus contention.
  - Removed manual "Read Hardware" and "Cycle Next Step" buttons in `ScreenBrightnessWindow.cs` in favor of automated safe timing background polling.
- **Multi-Monitor Differential Lock with Boundary Compression**: Added `public bool LockMonitorDifferential { get; set; } = true;` to `ScreenBrightnessConfig` in `Models.cs`. In `ScreenBrightnessService.TriggerBrightnessStep`, delta adjustments clamp each display independently to `[0, 100]`. This preserves relative offsets during steps while naturally compressing when individual screens hit 0% or 100%. When disabled, `TriggerBrightnessStep` resolves cursor location via `GetCursorPos` and `MonitorFromPoint` to step only the screen with mouse cursor focus.
- **GPU I2C Bus Multiplexer Collision Guard**: Implemented `private static readonly object HardwareWriteLock = new();` in `ScreenBrightnessService.WriteSingleScreenHardwareWithRetry` with an enforced 30ms inter-command settling delay (`Thread.Sleep(30)`). This serializes physical DDC/CI I2C bus access across distinct monitor ports, preventing GPU packet drops and enabling simultaneous multi-monitor adjustments.
- **Linked "All Displays" Master Control**: Added `ScreenBrightnessService.RequestMasterLevelChange(int deltaBrightness)` and linked master slider controls in `ScreenBrightnessOverlayWindow` and `ScreenBrightnessWindow`, automatically adjusting all active displays in tandem.
- **Instant Screen Level Hotkeys System**: Added `ScreenDirectHotkey` model with `Id`, `Name`, `Hotkey`, `TargetSlotIndex` (-1 for all, 0..2 for specific displays), `Brightness`, `Contrast`, and `LockRatio`. Added NativeAOT serialization entries in `AppConfigJsonContext`. Implemented `ScreenBrightnessService.TriggerDirectHotkey(ScreenDirectHotkey)` and global hotkey registration supporting comma-separated key chords.
- **Tray Overlay Lifecycle & Auto-Close Fix**: Added `_openedUtc` timestamp and a 600ms deactivation grace window (`if ((DateTime.UtcNow - _openedUtc).TotalMilliseconds < 600) return;`) in `ScreenBrightnessOverlayWindow.OnOverlayDeactivated`, preventing Windows taskbar menu dismissal from immediately closing the overlay upon opening.
- **Virtual Key Aliasing for Minus and Hyphen**: Added mappings for `"minus"`, `"-"`, and `"oemminus"` to `0xBD` (`VK_OEM_MINUS`) in `HotkeyManager.KeyNameAliases`, enabling multi-key step bindings like `"Ctrl+Alt+=, Ctrl+Alt+NumPadAdd"` and `"Ctrl+Alt+-, Ctrl+Alt+NumPadSubtract"`.
- **Granular Multi-Display Preset Targeting**: Added `public bool Enabled { get; set; } = true;` to `ScreenCycleEntry` in `Models.cs`. In `ScreenBrightnessService.ApplyProfileToMemory` and `ApplyProfileToHardwareDeltaOnly`, slots with `target == null || !target.Enabled` are skipped, allowing presets to target a single monitor (e.g. Display A only = 60%) while leaving other displays completely untouched. Removed single-screen fallback logic that previously copied Slot 0 levels to Slot 1.
- **Direct Brightness Step Hotkeys (±5%)**: Added `StepUpHotkey`, `StepDownHotkey`, and `StepDelta` (default 5%) to `ScreenBrightnessConfig` in `Models.cs`. In `ScreenBrightnessService.TriggerBrightnessStep`, added global delta adjustment across all connected displays via `RequestScreenLevelChange`. Registered hotkeys globally in `RegisterBrightnessHotkeys()`. Added corresponding interactive hotkey recorders in `ScreenBrightnessWindow.CreateCycleHotkeysPanel`.
- **Low-Level Hook Hotkey Recording & Conflict Resolution**: In `ScreenBrightnessWindow.AttachHotkeyRecorder`, activated `HotkeyManager.EnableCaptureHook()` and raw key event listeners while a hotkey box has focus. This prevents Windows from swallowing combinations like `Ctrl+Alt+NumPadSubtract` as active OS hotkeys before they can be assigned. Added `ClearConflicting` logic across all cycle and step hotkey boxes to prevent duplicate bindings.
- **Hardware Write Throttle Loop Prevention**: In `ScreenBrightnessService.ExecutePendingWriteForSlot`, updated `throttle.LastWrittenBrightness = targetB` and `throttle.LastWrittenContrast = targetC` unconditionally upon write attempt completion. Previously, failed hardware writes left `LastWritten` unupdated, creating an infinite 250ms runaway retry loop against monitors that reject queries.
- **Bidirectional Preset Cycling**: Updated `ScreenBrightnessService.TriggerShortcutCycleStep(bool reverse = false)` to support forward and reverse cycling across ordered presets, capped to a maximum of 10 presets per sequence. Redundant no-op probe steps continue to be filtered against active displays.
- **Dedicated Global Screen Brightness Hotkey Service**: Added `CycleUpHotkey` and `CycleDownHotkey` to `ScreenBrightnessConfig` and `Hotkey` to `ScreenBrightnessProfile`. Added `ScreenBrightnessService.RegisterBrightnessHotkeys()` and `UnregisterAllBrightnessHotkeys()` to register these shortcuts globally via `HotkeyManager.Register`, decoupling brightness hotkeys from the main shortcut list. Wired lifecycle hooks into `MainWindow.RegisterAllHotkeys` and `MainWindow.OnClosed`.
- **DDC/CI Blind Write Fallback & Diagnostic Logging**: In `ScreenBrightnessService.TryWriteDdcMonitor`, if both `GetMonitorBrightness` and low-level VCP opcode `0x10` queries fail (common over certain HDMI/DisplayPort GPU driver implementations), brightness bounds now default to 0..100 and execute blind writes using both `SetMonitorBrightness` and `SetVCPFeature(hPhysical, 0x10, rawVal)`. Added `Marshal.GetLastWin32Error()` logging on write failures.
- **Hardware DDC/CI VCP Opcode Fallback Interop**: Added P/Invoke imports `SetVCPFeature(IntPtr, byte, uint)` and `GetVCPFeatureAndVCPFeatureReply(IntPtr, byte, out uint, out uint, out uint)` from `dxva2.dll` in `ScreenBrightnessService.cs`. In `TryWriteDdcMonitor` and `TryReadDdcMonitor`, added automatic fallbacks to VCP opcode `0x10` (Brightness/Luminance) and opcode `0x12` (Contrast) when standard high-level DXVA2 calls (`GetMonitorBrightness`/`SetMonitorBrightness`) fail.
- **Hardware DDC Contrast Error Decoupling**: Updated `TryWriteDdcMonitor` so failure to write contrast on monitors lacking VCP `0x12` support or with locked contrast ratios does not invalidate a successful brightness write (`wroteB`), preventing retry loops and dropped brightness commands.
- **Diagnostic Tracing Instrumentation**: Added granular `Program.LogDebug` diagnostic logging across `RequestScreenLevelChange`, `QueueThrottledHardwareWrite`, `ExecutePendingWriteForSlot`, `WriteSingleScreenHardwareWithRetry`, and `TryWriteDdcMonitor`.
- **Live User Slider Interaction Guard**: Added `if (view.UserTouched) return;` check in `ScreenContainerBuilder.SyncFromConfigState` in `ScreenBrightnessOverlayWindow.cs`, ensuring background configuration changes never overwrite slider coordinates while a user is actively dragging or wheel-scrolling.

### Shell Interop & Target Resolution
- **Shell Document & Folder Execution**: In `MainWindow.TryResolveLaunchTarget` and `TrySplitLaunchCommand`, added checks for `Directory.Exists` and non-executable `File.Exists` (e.g. `.html`, `.pdf`, `.docx`), allowing dynamic shell launching via `ProcessStartInfo` with `UseShellExecute = true`.
- **Local File Scheme Normalization**: Updated `MainWindow.TryNormalizeUrlTarget` to accept and normalize `file://` URIs and `.html`/`.htm` file paths.
- **Unsaved Shortcut Auto-Commit**: Implemented dirty-state tracking and auto-commit in `MainWindow.HotkeyList_SelectionChanged` to preserve uncommitted edits when navigating away from a row.
- **Conflict Navigation**: Enhanced duplicate key detection in `MainWindow.Add_Click` to automatically scroll to and select conflicting shortcuts.

### UI / UX & WCAG 2.2 AA Accessibility
- **Comprehensive UI/UX Audit Implementations (ISSUE_01 through ISSUE_14)**:
  - **ISSUE_01 (Accessible Help Badges)**: Implemented 24×24px minimum touch and keyboard focus targets on help badges with explicit `Focusable="True"` and descriptive `AutomationProperties.Name` across `MainWindow.axaml`, `ScreenBrightnessWindow.cs`, `DesktopOrganizerWindow.axaml`, and `SetupWindow.cs`.
  - **ISSUE_02 (Light Theme Contrast Tokens)**: Updated Light theme contrast tokens to meet WCAG 2.2 AA (>= 4.5:1 text, >= 3:1 UI): `AppAccentBrush` (`#2563eb`), `AppSuccessBrush` (`#15803d`), and `AppSuccessSoftBrush` (`#166534`) in `App.axaml`.
  - **ISSUE_03 (Ordered Tab Navigation)**: Implemented sequential `TabIndex` ordering from 0 to 18 (`KeyCombo`: 0, `AddKeyButton`: 1, `ActionCombo`: 2, `ActionNameText`: 3, `TargetText`: 4, `ObfuscateCheck`: 5, `QuickActionCheck`: 6, `ExpandTargetBtn`: 7, `BrowseBtn`: 8, `AddButton`: 9, `CancelEditButton`: 10, `SearchBox`: 11, Table Headers: 12..15, Bottom Actions: 16..18) in `MainWindow.axaml`.
  - **ISSUE_04 (Accessible Screen-Reader Names)**: Assigned explicit `AutomationProperties.Name` to table column headers, settings tabs, and the tray overlay close button.
  - **ISSUE_05 (Unsaved Draft Confirmation Guard)**: Added dirty-draft detection in `MainWindow.HotkeyList_SelectionChanged` prompting users before switching selections away from an active uncommitted new shortcut draft.
  - **ISSUE_06 (Synchronized Header Horizontal Scrolling)**: Synchronized `ShortcutHeaderGrid.Margin` with `ScrollViewer.Offset.X` in `MainWindow.axaml.cs` to prevent table column headers from drifting out of alignment with row cells during horizontal scroll.
  - **ISSUE_07 (Theme Resource Token Resolution)**: Replaced undefined `AppBgBrush` resource reference with `AppSurfaceBrush` in `ScreenBrightnessWindow.cs`.
  - **ISSUE_08 (Enter Key Desktop Layout Saving)**: Added `KeyDown` listener for `Key.Enter` on `NewProfileNameBox` in `DesktopOrganizerWindow.axaml.cs` to trigger saving without mouse interaction.
  - **ISSUE_09 (Manual Update Check Status)**: Added visible "Checking for updates..." status text when clicking "Check for Updates" in Settings.
  - **ISSUE_10 (Modal Escape Key Dismissal)**: Wired `Key.Escape` handler to dismiss the wipe confirmation dialog in `SetupWindow.cs`.
  - **ISSUE_11 (Context-Aware Setting Reset)**: Dynamically hid the non-applicable "Restore Tab Defaults" button on the Backup settings tab.
  - **ISSUE_12 (Title/Sentence Case Buttons)**: Standardized all-caps button text ("RUN", "REMOVE", "DUPLICATE") to Title/Sentence case ("Run", "Remove", "Duplicate") in `MainWindow.axaml`.
  - **ISSUE_13 (Vertical Slider Clearance)**: Added vertical margins in `ScreenBrightnessOverlayWindow.cs` (`Margin="0,0,0,8"` on percentage text, `Margin="0,6,0,8"` on sliders, `Margin="0,6,0,0"` on labels) preventing slider thumbs and text labels from overlapping numeric readouts.
  - **ISSUE_14 (Anchored Action Name Field)**: Replaced unanchored floating layout of `ActionNameText` with `HorizontalAlignment="Left"` directly beneath the "Action Name" header label in `MainWindow.axaml`.

### Security & Cryptographic Integrity
- **DPAPI Target Protection Flag Scope**: In `Models.cs` (`TargetProtectionFailed`), changed condition to `CryptoHelper.ProtectionUnavailable && IsTargetObfuscated`. In `MainWindow.axaml.cs`, restricted the startup security notice to only show when `CryptoHelper.ProtectionUnavailable && unprotected > 0` for obfuscated shortcuts. Non-secret shortcuts (e.g. standard URLs and paths) are no longer flagged as DPAPI encryption failures.
- **Mandatory Cryptographic Verification in Update Checker**: Updated `UpdateChecker.DownloadUpdateAsync` to strictly reject downloaded binaries unless either (1) the computed SHA-256 matches an expected digest, or (2) the binary contains a valid Authenticode signature with Subject matching "KeyPulse". Suppressed silent acceptance on `CryptographicException` to prevent unauthenticated code execution.
- **PE Header Pre-Validation in Stamp Cache**: Updated `Program.ExtractNativeLibs` to inspect existing unpacked DLLs for size > 64 bytes and valid PE `MZ` header (`0x4D, 0x5A`) before trusting sidecar `.stamp` hashes, preventing zero-byte or corrupted DLL bypasses.
- **Automated CI/CD Code Signing**: Enhanced `build/BuildPipeline.ps1` with Certificate Store thumbprint lookup (`$env:KEYPULSE_CERT_THUMBPRINT`) alongside environment variable password resolution (`$env:KEYPULSE_CERT_PASSWORD`), eliminating manual password entry during builds.

### Process Synchronization & Update Reliability
- **Parent Process Handshake in Update Worker**: Added `--parent-pid <PID>` CLI parameter parsing in `Program.cs`. In `--update-worker` mode, the child process waits up to 6,000ms for the parent process to cleanly terminate before acquiring setup mutexes and extracting native libraries, preventing `IOException` file locks on `%LOCALAPPDATA%\Programs\KeyPulse\runtime\*.dll`.
- **Atomic NTFS Executable Replacement**: In `SetupWindow.cs`, modified binary replacement to rename the active `KeyPulse.exe` to `KeyPulse.exe.old` and register Win32 `MoveFileEx(..., MOVEFILE_DELAY_UNTIL_REBOOT)` prior to moving `stagedExe` to `Program.ExePath`. In the recovery catch block, moved failed targets aside before restoring `backupExe`.
- **Update Binary Cleanup**: Added automated cleanup in `SetupWindow.cs` targeting `%LOCALAPPDATA%\KeyPulse\updates\KeyPulse_Update_*.exe` (and dev equivalents) during installation.
- **Downgrade Warning Enforcement**: Updated `SetupWindow.cs` so that downgrade warnings and user confirmation prompts are never bypassed in update worker mode (`!_isUpdate || isDowngrade`).
- **Elevated Privilege State Preservation**: Added `--was-elevated` parameter propagation from `MainWindow.axaml.cs` to `--update-worker`. In `SetupWindow.cs`, ensures `_preserveAdminPrivilege` defaults to true when `--was-elevated` or `Program.IsElevated` is detected, guaranteeing elevated sessions never downgrade to unprivileged standard user mode after upgrades.

### Network & Update UX
- **User-Controlled Update Restart**: In `MainWindow.axaml.cs`, replaced automatic 800ms exit with "Restart & Install Now" and "Install Later" buttons, eliminating surprise restarts after update verification.
- **GitHub API Rate Limit Handling**: In `UpdateChecker.CheckAsync`, added explicit inspection of HTTP 403 status codes and `X-RateLimit-Reset` response headers, calculating remaining reset duration and guiding the user with actionable instructions.

### UI / UX Enhancements
- **Dark Mode Settings Tab Contrast & Resilient AppBrush**: Fixed `AppBrush` in `MainWindow.axaml.cs` to resolve theme-dictionary resources through `app.TryGetResource(..., app.ActualThemeVariant)` with a deterministic solid-brush fallback dictionary for Dark/Light mode, eliminating transparent styling bugs on inactive tabs and panels. Inactive tabs now render on `AppPanelBrush` (`#182235`) with `AppBorderBrush` (`#334155`) borders and high-contrast text, while active tabs display a 3px `AppAccentBrush` (`#60a5fa`) top border connecting seamlessly with the content page container.
- **Interactive Floating Scroll Indicators & Theme Elevation Glow**: Added `ScrollMoreDownPill` (`[ ▼ X more shortcuts below ▼ ]`) and `ScrollMoreUpPill` (`[ ▲ Back to top ▲ ]`) in `MainWindow.axaml` and `MainWindow.axaml.cs` for one-click page down/top scrolling when shortcut items exceed viewport height. Replaced invisible black edge fades with `#401d4ed8` theme elevation glow and added explicit vertical scrollbar styling (`Width="10"`, `AllowAutoHide="False"`).
- **Main Shortcut Search Box Ergonomics**: Aligned the search bar to the left with a dedicated "Search:" label, constrained width between 250px and 350px, and added an integrated "✕" clear button on the right inside the input field.
- **Shortcut Editor Single-Row Layout**: Reorganized shortcut editor row in `MainWindow.axaml` to place Key Combinations (200-300px), Action Combo (200-300px), Action Name (500-600px), and Add/Cancel buttons all on a single line. Reconfigured target text box to 800px wide with text wrapping up to 3 lines (`MaxHeight="76"`).
- **Persistent Vertical Scrollbar**: Set `ScrollViewer.VerticalScrollBarVisibility="Visible"` and `ScrollViewer.AllowAutoHide="False"` on `HotkeyList` to ensure the scrollbar never auto-collapses.

### Repository Architecture & Developer Tools
- **Build Logger & Scratch Relocation**: Relocated `build.log` and `build.result.txt` generation from repository root to `developer_tools/build.log` in `developer_tools/BuildLog.ps1`, `build.cmd`, and `dev_build.cmd`. Isolated temporary preview icon artifacts into `developer_tools/scratch/` to maintain a pristine repository root directory.

### Release Pipeline & Lifecycle
- **Beta Tag SemVer Normalization**: Updated `build/BuildPipeline.ps1` to append `-beta` to `$tag` when `--beta` is specified, ensuring SemVer prerelease precedence correctly prioritizes stable releases.
- **Beta Retention Pruning Fix**: Fixed beta pruning in `build/BuildPipeline.ps1` to prune strictly by FIFO count (`$i -ge $betaReleasesKept`), preventing premature deletion of beta releases when newer stable releases exist.

### Codebase Optimization & Dead Code Pruning
- **Uncompressed Native Library Cleanup**: Deleted unreferenced uncompressed native DLLs `av_libglesv2.dll` (~5.4 MB), `libHarfBuzzSharp.dll` (~1.8 MB), and `libSkiaSharp.dll` (~11.6 MB) in `src/KeyPulse/NativeLibs/`, freeing ~18.8 MB of repository bloat left behind by embedded GZip compression.
- **Legacy Interop & Dead Code Removal in DesktopOrganizerService**: Removed unused P/Invokes `SendMessageTimeout` and `GetWindowThreadProcessId`, unused helper `SafeSendMessageTimeout`, unused ListView constants (`LVM_FIRST`, `LVM_GETITEMCOUNT`, `LVM_GETITEMPOSITION`, `LVM_SETITEMPOSITION32`, `LVM_GETITEMTEXTW`, `LVM_GETITEMSPACING`), unused memory constants (`PROCESS_VM_OPERATION`, `PROCESS_VM_READ`, `PROCESS_VM_WRITE`, `MEM_COMMIT`, `MEM_RESERVE`, `MEM_RELEASE`, `PAGE_READWRITE`), unused constant `SMTO_ABORTIFHUNG`, and unreferenced property `LastUndoProfileName`.
- **Dead Method Removal in Program.cs**: Removed unreferenced native library hashing helper `FileHashMatches`.
- **Dead Property Removal in Models.cs**: Removed unreferenced `[JsonIgnore]` property `SummaryText` from `DesktopLayoutProfile`.
- **Orphaned Test Directory Cleanup**: Removed stale MSTest output directory tree in `tests/KeyPulse.Tests/TestResults`.

## [v2026.10.18.1809] - 2026-10-18
- Implemented native unmanaged COM VTable function pointers in `SetupWindow.cs` for `IShellLinkW` and `IPersistFile`.
- Added `.gitattributes` for LF/CRLF normalization.
- Sandboxed `KeyPulse.Tests` execution against live `%APPDATA%\KeyPulse` directories.
- Added pre-overwrite configuration safety backups (`config.backup-<timestamp>.json`) and retention pruning.

## [v2026.10.18.1724] - 2026-10-18
- Redesigned multi-resolution application icon (16x16 through 256x256).
- Implemented resumable HTTP Range downloads and network retry policies in `UpdateChecker.cs`.
- Integrated Authenticode signature verification with RFC-3161 Digicert timestamping.
- Added non-blocking post-update canary crash rollback mechanism in `Program.cs`.

## [v2026.10.18.1349] - 2026-10-18
- Added Search Clear Buttons ("✕") and Escape key clear handling in `MainWindow` and `SettingsDialog`.
- Reorganized Settings into 4 categories with dedicated Property Sheet cards.
- Fixed shortcut editor target layout collision in `MainWindow.axaml`.

## [v2026.10.18.0549] - 2026-10-18
- Preserved underlying GZip stream lifetime during native library extraction.

## [v2026.10.18.0517] - 2026-10-18
- Migrated Task Scheduler integration to Windows `Schedule.Service` COM API.
- Implemented GZip compression for embedded native DLLs.
- Created `ComActivation.cs` for NativeAOT COM activation.
