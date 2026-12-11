# Changelog

All notable changes to KeyPulse are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and versions are calendar-based: `vyyyy.MM.dd.HHmm` (UTC build time).

> **AI Agent Directive:** user-facing impact only, in plain English, under ## [Unreleased]. Technical detail goes to [changes.md](changes.md). Rules: [index.md](index.md) > Global directives.

## [Unreleased]

## [v2026.12.11.0954] - 2026-12-11
### Added
- Every crosshair change now shows the real crosshair in the middle of your main screen, exactly as it will look in your game: solid for 5 seconds, then it fades away (if it is already showing all the time, it just stays). It works even when the crosshair is set to show only in your games, and it follows a slider while you drag it. "Show on my screen" shows it again.
- Crosshair size, line thickness, middle gap and dot size are now smooth sliders from 1% to 100%, and all of them can go smaller than before: the old smallest dot is now 50% and the old thinnest line is 40%. Very small dots and lines also get a thinner outline. Opacity goes down to 10%. Your current crosshair keeps its size.
- New Crosshair settings window (tray > Gaming Mode > Crosshair settings…, or Settings > Features): one calm window with a live preview. Pick the shape, overall size, line thickness, the gap in the middle, the dot size, any colour (12 ready colours, a colour slider or a colour code), an edge colour, the black outline, opacity, and where the crosshair sits. Every option has a plain-words "?" explanation.
- When a game runs in exclusive Fullscreen (where Windows can't draw anything on top, so no crosshair can show), KeyPulse now notices and tells you how to fix it: switch the game to Windowed Fullscreen (borderless). KeyPulse still never touches the game itself.
- Gaming Mode (right-click the tray icon): an on-screen crosshair with 6 shapes and any colour you like, drawn sharply on any monitor. It can switch colour by itself to stand out against the game (Automatic colour), and can show only while a game you added is in front. Games must run in borderless or windowed mode. KeyPulse never touches the game itself, but some games and tournaments forbid crosshair overlays, so check their rules. Picking a style or colour turns the crosshair on. Crosshairs are drawn 3 times larger than the first version, diagonals and circles are smooth lines. The size follows the screen resolution (1080p, 1440p, 4K, 8K), so the crosshair looks the same on any screen.
- Two-colour crosshairs for busy, fast scenes: choose an edge colour around your main colour (Crosshair settings > Colour > More). The edge goes around the centre dot too. With an edge colour chosen, Automatic colour picks the pair that stands out most.
- Centre dot size in Crosshair settings: make only the centre dot smaller or bigger without changing the rest of the crosshair.
- New option in Settings > General > Tray icon (available once brightness control is on): "Left-click on the tray icon opens the Brightness slider". With it on, one click on the tray icon opens the brightness sliders. Your shortcuts window stays one right-click away.
- Search in Settings now also finds options inside the Brightness, Crosshair and Desktop Organizer windows. Click a result to open the right window and tab.
- Undo after deleting a brightness preset.
### Changed
- Brightness settings now has four tabs (Screens, Presets, Shortcuts, Advanced) instead of one long page, with a "?" on every shortcut row and plainer wording. "Sync ratio" is now called "Contrast follows brightness", and the "Daylight / Competitive" preset is called "Bright" in new installs.
- The crosshair works without turning on brightness control, and Gaming Mode is always in the tray menu.
- Choosing an edge colour no longer switches off the crosshair's automatic colour.
- The Brightness and Desktop Organizer buttons no longer hide your shortcuts window.
- Desktop Organizer options have clearer names, and "Put icons back when screens change" says which layout it will use.
- The Brightness, Crosshair and Desktop Organizer windows remember if they were maximized, and Brightness and Crosshair also remember the last tab.
- In questions about deleting or resetting something, Enter now means Cancel, so nothing is deleted or reset by accident.
- The hardware notice for brightness control is short and in plain words, with the full text one click away.
- The Crosshair settings window is much tidier: a big zoomed preview stays at the top, with three tabs below it (Shape & size, Colour, When & where). Rarely used options are under "More". The window opens beside the crosshair instead of on top of it, if your screen is wide enough.
- The right-click Gaming Mode menu now has just 4 items: Crosshair, Automatic colour, Only in my games, and Crosshair settings…. Shapes, sizes and colours are in the settings window.
- The crosshair's centre dot is now round, and Centre dot size works for every shape that has a dot, whatever the line thickness.
- The line thickness and dot size sliders now make a difference along their whole length (a single 1% step can be too small to see). Below one screen pixel, lines and dots get fainter instead of thinner.
- The crosshair's automatic colour now keeps up with the game. It looks at what is right behind the crosshair about 60 times a second (it was 4) and always moves to the colour that stands out most there, whether that is an enemy, a wall, grass or the sky. The new colour fades in softly instead of snapping. It can now also use blue, orange, and black with a white outline.
- The crosshair now always sits in the middle of your main screen, never between two or three screens. For games in a smaller window you can choose "Centre of the game window" instead, which still stays on the main screen.
- Settings has 3 tabs instead of 5: General, Features and Backup & updates. The most used options are at the top; admin mode is last, under "Advanced".
- Typing speed is now a simple choice (Fast, Normal, Safe, Custom); the millisecond box only appears for Custom.
- Settings opens on top of the shortcuts window when you click its Settings button, and closing it brings you right back. "Open Brightness settings", "Open Crosshair settings" and "Open Desktop Organizer" now close Settings and open that window on its own, so it no longer disappears when Settings closes.
- The left-click tray option moved to Settings > General > Tray icon.
- Backups of shortcuts that use "Hide secret text" now always need a password, so those secrets are never saved in readable form.
- Clearer wording and longer, friendlier help texts across Settings. Progress messages no longer look like warnings.
- In Settings, Left and Right arrow keys switch tabs, and screen readers announce which tab is selected. The first Esc clears the search; the next Esc closes Settings.
- The tray menu item "Open KeyPulse" is now called "Shortcuts".
- Deleting a shortcut is instant and can be undone: select a row and press Delete (or click Delete in the editor), then click Undo or press Ctrl+Z within 10 seconds. No more confirmation dialog.
- While editing a shortcut that has one key combination, pressing new keys replaces it. Use "+ Add key" to add a second combination.
- Combinations with Delete or Backspace (for example Ctrl+Shift+Delete) can now be recorded. Esc, Delete or Backspace on their own still clear the box.
- Shorter, plainer wording across Settings, Desktop Organizer and Setup. One name per feature: "Shortcuts", "Brightness", "Desktop Organizer", "Delete", "Export backup / Import backup", and the "Beta" update channel.
- The theme choice in Settings > General is now three radio buttons.
- Error messages say what to do instead of showing technical error text.
### Fixed
- Media keys on gaming keyboards (for example the round Play/Pause key on a Razer DeathStalker) can now be recorded together with Ctrl, Alt or Shift. Before, the media key disappeared right after you pressed it and only "Ctrl+Alt+" was left.
- Pressing a shortcut that KeyPulse already uses while recording a new one no longer runs it.
- When a key is already used inside KeyPulse, the message now says by what, instead of blaming another app.
- Removing the Brighter or Darker key now really removes it; it used to come back.
- Moving a key from one brightness row to another no longer deletes the other keys of that row.
- Brightness keys that would block normal typing or common shortcuts, such as A or Ctrl+C, are refused with an explanation.
- A damaged brightness settings file is kept as a copy and you are told about it, instead of silently losing your presets. If another program has the file open, KeyPulse no longer overwrites it.
- Brightness and crosshair changes made just before exit are always saved. If saving fails, KeyPulse tells you and keeps trying.
- Importing a backup no longer says "complete" when a part could not be saved.
- Desktop Organizer no longer shows an option, name or deletion as saved when it was not.
- Opening or clicking through Crosshair settings no longer changes the colour by itself.
- Tray presets always use the latest saved levels.
- Only one update window opens, however often KeyPulse checks.
- Reset (in Settings or the Brightness window) no longer turns brightness control off or asks you to accept the hardware disclaimer again, and no longer resets your crosshair. Reset also no longer switches "Start with Windows" back on, and it tells you if something could not be reset.
- Turning automatic update checks on now works right away instead of after a restart, and a change of update channel is used by the very next check.
- The update channel can be changed even when automatic checks are off (it is used by "Check now").
- The brightness switch in Settings now always shows the real state, even when brightness was turned on or off somewhere else.
- Closing Settings no longer leaves KeyPulse with no window open.
- Settings no longer stutters when it opens while Windows is slow to answer about admin mode.
- Automatic contrast sometimes chose a colour that blended into the background (for example green on dark blue). It now rates every colour correctly.
- A key that was rejected when adding or saving a shortcut no longer stays attached to the shortcut without being shown.
- Switching between Light and Dark (in Settings or in Windows) now updates every open window right away, so text is never unreadable on an old background colour.
- Choosing Exit from the tray while a shortcut is half-edited now asks whether to save it.
- Dialogs grow to fit their text, so their buttons are never cut off.
- Screen readers now announce every editor field, which shortcut each row's On/Off and Run buttons belong to, each brightness slider's screen, the selected theme, and the backup password fields.
- Sort headers, "?" help badges and Settings tabs show a focus ring when you reach them with Tab, and a help badge shows its text while it has keyboard focus.
- The row being edited is marked with an accent bar, easy to see in both themes.
- The ✕ that removes a key combination is bigger and easier to hit.
- Tab moves through the editor buttons in order.
- Dragging a brightness slider on an instant-key card no longer saves the settings file many times per drag, so the drag stays smooth.
- KeyPulse no longer pops its window up at Windows sign-in. It starts quietly in the tray and only opens when you click it.
- After waking the PC from sleep, or the first sign-in after a restart, the brightness keys (Ctrl+Alt+Plus / Minus) and the "All screens" slider respond right away again. Before, they often did nothing until you dragged a single screen's slider.
- If KeyPulse cannot save your settings (for example because another program has the file locked), it now tells you, keeps your changes and keeps trying, instead of failing silently.
- A damaged settings or desktop layout file keeps KeyPulse in safe read-only mode after a restart too, with the explanation, instead of opening with an empty list.
- If a restore fails and KeyPulse rolls back, your browser choice, update settings and window size are kept too.
- A damaged backup file can no longer freeze the unlock dialog for minutes. Old settings copies with an empty shortcut row import correctly instead of showing a generic error.

## [v2026.12.02.2025] - 2026-12-02
### Fixed
- Windows now shows the real publisher of KeyPulse (in Apps & Features and the file's properties) instead of a placeholder name.

## [v2026.12.02.1718] - 2026-12-02
### Fixed
- "Check for Updates" works again. Earlier versions looked for updates in the wrong place and always reported "No release found on GitHub". If your copy shows that error, download this version once from the Releases page; after that, updates install by themselves again.
- The "Download KeyPulse.exe" link in the README works again.

## [v2026.12.02.1629] - 2026-12-02
### Fixed
- Update checks have a working backup way to confirm a download is genuine if GitHub ever leaves out the file's checksum.

## [v2026.12.02.1341] - 2026-12-02
### Security
- The release signing certificate and other sensitive build files are now kept outside the source folder. Nothing changes for you; updates are still signed and verified the same way.

## [v2026.12.02.1126] - 2026-12-02
### Added
- **Arrange your screens**: in the Brightness slider and Brightness settings, drag a screen's ⠿ grip onto another screen to swap them, so the order matches your desk. KeyPulse remembers it. You can also click the grip for Move left / Move right, or use the arrow keys.

### Fixed
- Settings now opens again from the tray menu. If you had last left Settings on the Backup & Updates tab, choosing Settings did nothing.
- Brightness changes right after your PC or monitor wakes up are no longer lost. KeyPulse waits until the monitor is ready and then applies your last setting.
- Clicking another shortcut while editing one no longer copies your edit into the shortcut you clicked.
- ▶ Run on a "Type text" or "Paste text" shortcut now sends the text to the app you were using, not into KeyPulse.
- Light mode now really is light, and error and warning text is easy to read in both themes.
- Closing the large text editor no longer throws away your changes without asking. Ctrl+Enter applies the text.
- Each shortcut's status shows a symbol (✓ working, ! waiting, ✕ not working, – off), not just a colour. The On/Off switch is read correctly by screen readers.
- The status line at the bottom of the main window is short enough to read in full; hover it for details.
- Brightness badges and the "All screens" bar follow your theme and are easier to read.

## [v2026.10.24.1040] - 2026-10-24

### Added
- **Focus Mode** (Ctrl+Alt+Num *): dims every screen except your main one. Press it again to bring them back; your main screen stays where it is. Linked screens (⇄) follow your main screen again as soon as you change its brightness. Rename it, pick how dark (0-30%) and the key in Brightness settings. While it is on, the tray menu shows a checkmark and the brightness slider shows a "Turn off" button.
- Desktop Organizer watches your **desktop icon size**. If Ctrl + mouse wheel changed it, you see it right away, with a **Reset to normal** button and the keys to fix it yourself. Saving a layout at an unusual size asks first.
- Every saved layout remembers its icon size, and restoring it puts that size back first, so icons land exactly where you saved them.

### Changed
- Brightness settings: all brightness shortcuts are in **one list**. Rarely used options are under **Advanced**.
- Clearer names: "Brightness slider" and "Brightness settings"; "Keep the gap between screens"; "Screen shortcuts"; "Show in tray menu".
- Settings: Brightness and Desktop Organizer options are only in their own windows now. One **Reset…** button lets you pick exactly what to reset.
- Desktop Organizer: your layouts come first; automatic options are folded under **Automatic**.
- Official releases are now digitally signed, at no cost.

### Fixed
- Desktop Organizer could not save or restore layouts in installed versions of KeyPulse. It works again.
- "Run as admin" now talks to Windows Task Scheduler directly again in installed versions, instead of always falling back to a slower command-line tool.
- Brightness control now recovers by itself after your monitors sleep and wake up, or after a display is plugged in. Before, the recovery never actually ran.
- After an update, KeyPulse makes sure its graphics components match the new version. Before, an update could start with old components and crash at startup.
- Clicking or resizing things in the main window no longer pauses while settings are saved. Saving happens in the background, and everything is still written before KeyPulse exits or restarts.
- Settings backups now cover a real history (recent ones plus one per day for two weeks) instead of the last few seconds of edits.
- Window positions of the Desktop Organizer and Brightness windows are no longer lost when the main window saves its own settings.
- "Add to KeyPulse" from Explorer no longer loses items when several are added quickly or another app is slow.
- Closing KeyPulse no longer hangs for up to 5 seconds while a monitor is busy.

### Security
- Updates are only installed when the download is signed by the KeyPulse release certificate (checked properly by Windows), or matches its published checksum. A file that merely claims to be from "KeyPulse" is rejected.

## [v2026.10.23.1922] - 2026-10-23

### Changed
- Brightness slider: extra buttons moved behind one ⚙ button (separate contrast, identify screens, presets & setup).
- New "⌨ Key" button on each screen in the full Brightness window: give one screen its own shortcut that jumps only that screen to the brightness and contrast you pick. "All screens" keeps the new gap.
- Tray menu is flat: "Brightness slider" with your presets right under it.
- If another app is using one of your brightness shortcuts, the brightness windows now say which one. It clears when KeyPulse gets the key.
- Shortcut list: each row has just On/Off and ▶ Run. Click a row to edit it; Duplicate and Delete are in the editor. Status is a coloured dot (hover for details).
- Settings: one "Run as admin" switch. The "Displays & Icons" tab is now two tabs, "Brightness" and "Desktop icons".
- First time you open the brightness slider, a short tips card shows the brightness keys. Click "Got it" and it won't come back.
- The Brightness/Contrast Slider is simpler: no preset buttons (use the tray menu), no hint line, no status text unless something is wrong.
- The master bar is now just labelled "All screens".
- Each screen shows one slider for brightness and contrast together. Want a separate Contrast slider? Slider: ⚙ > "Separate contrast sliders". Full window: untick "Sync ratio".

### Fixed
- Brightness sliders and shortcuts stopped working whenever no other brightness app (such as Twinkle Tray) was running. They now work on their own.
- The default brighten shortcut Ctrl+Alt+= now works. It was never being recognised before.
- Brightness shortcuts that another app was using when KeyPulse started now start working automatically within about 10 seconds of that app releasing them.

## [v2026.10.23.1540] - 2026-10-23

### Safety
- **Hardware consent stays with each PC**: Restoring a backup on another PC no longer switches on monitor brightness/contrast control by itself. If this PC never accepted the hardware disclaimer, Screen Brightness is restored switched off and the disclaimer is shown right after the restore.
- **Laptop screen no longer changed by mistake**: When an external main monitor refuses a brightness command, KeyPulse no longer adjusts the laptop's built-in screen (and its power-plan brightness) instead. The laptop backlight is only used for an actual built-in panel.

### Fixed
- **Uninstall leaves nothing behind**: Uninstalling now also removes the Screen Brightness and backup-settings safety copies created by a "Wipe Settings" install.
- **No more stalls while holding a hotkey**: Click sounds now play without tying up background threads, so holding a shortcut no longer slows timers or other work.
- **Smoother brightness changes with several monitors**: Waiting for the monitor connection no longer ties up background threads, so brightness changes and the rest of the app stay responsive.
- **Desktop Organizer undo is reliable**: Undo can no longer apply the same layout twice or lose a layout when a display change happens at the same moment.
- **Desktop Organizer respects the active settings folder**: Layouts are always saved to and loaded from the current settings folder.
- **Screen Brightness Atomic Persistence & Non-Truncating LKG Backup**: Replaced ad-hoc temporary file moves and non-atomic `File.Copy` overwrites in `ScreenBrightnessService.SaveConfigInternal` with unified `AtomicFileWriter.WriteAtomic`. Added deterministic `try...finally` temporary file cleanup to prevent orphaned `.tmp` file leaks, eliminated 0-byte truncation risks on `screen_brightness.lkg.json` during sudden power loss, and retained transient lock retry backoff with structured `LogDdc` diagnostics.

## [v2026.10.20.2010] - 2026-10-20

### Fixed
- **Brightness Step Hotkeys Persistence**: Fixed an issue where stepping brightness up or down via global hotkeys (`Ctrl+Alt+=` / `Ctrl+Alt+-`) or master overlay nudge buttons did not persist to disk under default differential lock or single-monitor setups, causing brightness to revert upon application restart.
- **Desktop Layout Inline Rename Cancellation**: Fixed an issue where clicking the Cancel button in the Desktop Organizer profile rename editor committed and saved unwanted name edits due to early focus loss. Clicking Cancel now reliably discards changes and restores the previous layout name.
- **Robust Clipboard Restore on InsertText**: Enhanced clipboard format restoration during `InsertText` actions by introducing resilient retry backoffs and exception isolation against external clipboard monitors and history managers.

## [v2026.10.20.1850] - 2026-10-20

### Security & False-Positive Remediation
- **Safe Win32 Hotkey Integration**: Completely removed low-level keyboard hook calls (`SetWindowsHookEx(WH_KEYBOARD_LL)`), eliminating keylogger false-positive triggers across Windows Defender and heuristic engines. Shortcut capture in the UI now relies on native Avalonia input events, while background global shortcuts continue to run safely via standard `RegisterHotKey`.
- **Eliminated Dropper Pattern with Fast-Path Runtime Loading**: Added a zero-disk-write fast-path in `ExtractNativeLibs()`. Installed launches verify existing native DLLs in `runtime\` and immediately call `SetDllDirectory()` without decompressing, writing `.tmp` files, or modifying disk contents.
- **Removed Hidden Shells & Evasion Patterns**: Replaced out-of-process `cmd.exe /c ping 127.0.0.1` file-swapping in canary crash recovery with pure in-process Win32/C# file relocation (`File.Move` + `File.Copy` + `MoveFileEx`), removing suspicious command processor execution.
- **Pure Unmanaged COM Shortcuts**: Removed all hidden `powershell.exe -ExecutionPolicy Bypass` shortcut creation fallbacks in the installer. Windows shortcuts are now generated exclusively via native unmanaged Shell COM VTables (`IShellLinkW` / `IPersistFile`).
- **Single-File Setup Direct Initialization**: Launching the standalone `KeyPulse.exe` installer now directly displays the setup UI within the primary process without launching secondary worker processes (`--install-worker`).
- **PE Metadata Alignment**: Standardized `app.manifest` assemblyIdentity to match the output binary `KeyPulse.exe` and aligned temporary uninstaller staging to `KeyPulse.exe` to prevent PE `OriginalFilename` mismatches.
- **Trust & Signing Hardening**: Removed self-signed certificate fallback in `BuildPipeline.ps1` to prevent untrusted root chain errors (`CERT_E_UNTRUSTEDROOT`), enforcing strict RFC-3161 SHA-256 timestamping when signing certificates are configured.

## [v2026.10.20.1705] - 2026-10-20

### Fixed
- **Master Slider Ceiling Differential Gap Preservation**: Fixed an issue where dragging the master horizontal slider to 100% (ceiling breakthrough) caused all monitors to collapse to identical brightness forever. Relative differential offsets are now preserved in virtual space, smoothly restoring each monitor's individual relative offset when dragging back down from 100%.
- **Eliminated Preset Target Slider Disk Thrashing**: Fixed synchronous disk writes inside preset target brightness/contrast sliders. Adjustments now update in-memory at 60 FPS during drag and flush to disk only on pointer release.
- **Dynamic Quick Presets Bar in Overlay**: The quick presets buttons at the bottom of the overlay window now dynamically update when presets are edited, renamed, or cycled.
- **Instant Hotkey Default Baseline Standardization**: New Instant Screen Level hotkey shortcuts now default to the standard 50% baseline instead of 65%.
- **Memory Safety in Desktop Organizer**: Added guaranteed `try ... finally` release for unmanaged Windows Shell COM PIDLs during layout restoration even if cancelled.
- **Active DDC/CI Bus Recovery & WM_DISPLAYCHANGE Power Listener**: Fixed monitor hardware control suddenly failing after monitor sleep or idle timeouts. Added top-level window message processing for `WM_DISPLAYCHANGE` and `WM_POWERBROADCAST`, automatic VESA DDC/CI bus wake handshakes, and fixed a throttle deadlock where failed writes permanently locked out future hardware writes.

## [v2026.10.20.1259] - 2026-10-20

### Added
- **Master Slider Brick Wall Clamping & Second-Pull Edge Breakthrough**: When adjusting the master horizontal slider across displays with differing brightness levels, the slider stops firmly at a "hard brick wall" once any display reaches 0% or 100%, preserving relative differential gaps. Pushing or dragging a second time past this brick wall allows dragging all the way to 0% or 100%, smoothly collapsing the remaining gap so all displays reach 0% or 100% in perfect sync without stuttering or 3-tick snapbacks.
- **Inter-Display Sync Averaging & 1:1 Live Tracking**: Clicking the `⇄ SYNC` toggle between displays now immediately equalizes both displays to their in-between average (for both brightness and contrast). Moving either vertical slider on linked displays moves companion displays in instantaneous 1:1 lockstep.
- **Updated Out-of-the-Box Preset Defaults**:
  - Night / Low: 25% (across all monitors)
  - Balanced: 50%
  - Daylight / Competitive: 75%
  - Factory default monitor baseline: 50%

## [v2026.10.20.1219] - 2026-10-20

### Added
- **Inter-Display Link/Sync (⇄ SYNC) Connectors**: Positioned high-contrast interactive ⇄ SYNC toggle buttons between adjacent display cards across both the tray overlay and main Screen Brightness windows. Clicking links adjacent displays together, allowing users to selectively synchronize brightness and contrast adjustments across specific displays (e.g., syncing Display 1 and 2 while leaving Display 3 independent, or chaining all displays). Moving either vertical slider on any linked display moves the corresponding slider on all other linked displays in real time.

### Fixed
- **Eliminated Master Slider Disk Thrashing & Edge Stutter**: Removed synchronous SSD file writes on every drag delta tick in RequestMasterLevelChange. Disk writes are now deferred exclusively to the background trailing-edge throttle once slider movement settles, eliminating micro-stutters and hitching when dragging or reaching slider boundaries.
- **Live Vertical Sliders Visual Tracking with Master Slider**: Fixed specific vertical sliders not moving when adjusting the horizontal master slider. Removed the permanent lock caused by iew.UserTouched inside SyncFromConfigState, scoped touch guards strictly to initial hardware queries, tracked active dragging per-slider, and resolved the stale configuration snapshot bug that reverted in-memory levels.
- **Preserved Boundary Differential Memory at 0% and 100%**: Fixed RequestScreenLevelChange wiping out VirtualBrightness and VirtualContrast during master adjustments, preserving relative differential gaps without clipping or hitching when reversing direction from boundary edges.
- **Prevented Visual Tree Destruction on Slider Ticks**: Replaced unconditional _containersGrid.Children.Clear() rebuilds on every slider tick with cached configuration diffing, ensuring display cards and sliders remain stable in the visual tree during real-time dragging.

## [v2026.10.20.0939] - 2026-10-20

### Added
- **Multi-Monitor Differential Memory with Safe Boundary Clamping**: Implemented virtual boundary tracking (`VirtualBrightness` and `VirtualContrast`) across all displays. When adjusting the synced master slider or step shortcuts, displays clamp safely at 0% or 100% to protect physical hardware and controllers, while retaining their virtual differential offsets in memory. Reversing direction unclamps monitors in the exact reverse order, flawlessly preserving custom gaps between 2, 3, or more displays. Adjusting any individual display slider immediately re-anchors the differential baseline for subsequent master adjustments.
- **Master Stepper Clear Action Buttons**: Streamlined the master stepper buttons from confusing `−5%` and `+5%` labels to clean, minimalist, high-contrast `−` and `+` square buttons with dedicated hover/pressed visual states and hand cursors.

### Changed
- **Renamed Overlay to "Brightness/Contrast Slider"**: Renamed `Quick Sliders (Overlay)` to `Brightness/Contrast Slider` across system tray menus, main window buttons, and window titles for clearer, more intuitive microcopy.
- **Custom Monitor Nicknames Everywhere**: Streamlined display identification across the entire application. When a user assigns a friendly nickname (e.g., *Samsung 4K*), it displays directly across slider card headers (hiding redundant slot badges), preset editor tables, direct hotkey dropdowns, and on-screen identify flash banners, falling back to *Screen A*, *Screen B*, *Screen C* only when no nickname is configured.
- **Non-Intrusive Desktop Shortcut Upgrades**: During application updates or upgrades, KeyPulse now inspects the user's Desktop. If `KeyPulse.lnk` is present, it is validated and updated; if absent (user intentionally deleted it), creation is skipped entirely to preserve the user's clean desktop.

## [v2026.10.20.0716] - 2026-10-20

### Fixed
- **In-App Update "Access is Denied" Scheduled Task Warning**: Eliminated update installer Step 6 throwing an `ERROR: Access is denied` warning banner during application upgrades when preserving Administrator mode. Implemented a non-elevated fast-path in `CreateOrUpdateAdminTask` that verifies existing task XML integrity and path matching, updates task enablement via `schtasks /Change` without requiring administrative rights, launches update workers with `Verb = "runas"` and `--was-elevated` when Administrator mode is active, and falls back to an elevated task setup helper to guarantee zero-warning upgrades.

## [v2026.10.20.0603] - 2026-10-20

### Added
- **One-Click Admin Relaunch from Startup Notice**: Added an immediate "Restart As Administrator" primary action button to the Administrator mode startup notice dialog, allowing users who launched KeyPulse manually via desktop shortcuts to elevate directly without opening Settings.
- **Synced All-Displays Master Slider & Gap Preservation**: Renamed master brightness bar to "ALL DISPLAYS (SYNCED)" with a dedicated "SYNCED MASTER" badge and vibrant gradient border/background. Moving individual monitor sliders now recalibrates and preserves relative differential offsets when subsequently adjusting the master synced slider or step hotkeys.
- **Movable, Resizable & Geometry-Remembering Brightness Overlay**: Enabled window resizing and title bar dragging (BeginMoveDrag) on the Quick Sliders overlay (ScreenBrightnessOverlayWindow), persisting custom window bounds and coordinates in ScreenBrightnessConfig.
- **Direct Desktop Organizer Automation in Settings**: Surfaced "Automatically restore icon positions on display or resolution change" and "Automatically create periodic backup snapshots" checkboxes directly on the Displays & Icons preferences card.
- **Step Delta Selector**: Added an interactive step size selector (1%, 2%, 5%, 10%) bound directly to cfg.StepDelta in the Screen Brightness manager.
- **Expanded Preferred Web Browser Selection**: Added browser selector dropdown supporting System Default (Recommended), Google Chrome, Microsoft Edge, Mozilla Firefox, and Brave Browser with real-time detection and fallback notices.
- **Password Show/Hide Eye Toggle**: Added an 👁 reveal/mask toggle button beside password fields in backup encryption and unlock dialogs.
- **Settings Window Single-Instance & Modal Parenting**: Guarded settings from duplicate instances and established strict modal window ownership across backup and passphrase dialogs to prevent orphaned child windows.

### Changed
- **4-Tab Categorized Settings Information Architecture**: Consolidated 8 scattered tabs into 4 top-tier application groupings: **General**, **Appearance**, **Displays & Icons**, and **Backup & Updates**, complete with full search filtering and contextual tab defaults restoration.
- **Conditional Update Channel Interactivity**: Automatically dim and disable the Update Channel dropdown when "Automatically check for updates on startup" is unchecked.
- **Admin Privilege Microcopy & Light Theme Contrast**: Replaced technical elevation labels with ultra-short, clear microcopy ("Run as Admin", "Revert to User") and enhanced badge background/border contrast for WCAG AA compliance in Light mode.

### Fixed
- **Systray Navigation Auto-Hide (#50)**: Clicking *Screen Brightness*, *Desktop Organizer*, or *Settings* from the system tray menu now immediately hides the main shortcuts window instead of leaving it stranded in the background.
- **Quick Sliders Overlay Numeric Truncation & Slider Collisions (#52)**: Fixed clipping and overlapping labels/sliders in the overlay window by constraining slider heights to 110px, enabling card clipping, and wrapping status text.
- **Visual Distinction for Synced Master Slider (#53)**: Applied distinctive gradient styling and badges to the master synced slider so users immediately distinguish it from individual monitor controls.
- **Shortcut Table Column Vertical Alignment (#54)**: Synchronized list item grid layout and horizontal scroll compensation to eliminate column header separator distortion.
- **Backup Setting Persistence & State Memory (#1, #8)**: Ensured PreferredBrowser, AutoCheckForUpdates, UpdateChannel, SkippedUpdateVersion, and SettingsWindowState are fully serialized in backup exports and remembered across app sessions.
- **Typing Delay Inline Validation (#12)**: Added inline validation messages alerting users when typing delay inputs fall outside the valid 1–200 ms range.
- **Non-Topmost Dialog Focus (#17)**: Removed forced topmost flags on confirmation dialogs to prevent broken system Z-ordering.

## [v2026.10.19.2052] - 2026-10-19

### Added
- **Comprehensive WCAG 2.2 AA Accessibility Polish**: Standardized minimum 24×24px accessible touch and keyboard focus targets on help badges across all windows with explicit `AutomationProperties.Name`, updated Light theme contrast tokens (`AppAccentBrush` `#2563eb`, `AppSuccessBrush` `#15803d`, `AppSuccessSoftBrush` `#166534`) to exceed the 4.5:1 text and 3:1 UI threshold, implemented ordered keyboard `TabIndex` traversal (0 to 18) throughout editor and action controls, added screen-reader naming to table headers and settings tabs, enabled Enter key layout creation in Desktop Organizer, and wired Escape key dismissal to the Setup wipe confirmation modal.
- **DDC/CI Concurrency Resilience & Twinkle Tray Coexistence**: Implemented a 3-attempt hardware write retry loop with 35ms settling sleep, a 40ms inter-command pause between brightness and contrast writes, direct DDC/CI writes eliminating redundant pre-write I2C reads, and serialized background multi-screen polling in `ReadAllScreensLiveAsync` to prevent GPU I2C multiplexer collisions when running alongside third-party monitor utilities.
- **Multi-Monitor Differential Lock with Boundary Compression**: Added a relative display brightness differential toggle (`Lock relative display brightness differential`, enabled by default) ensuring connected monitors step up/down in tandem while preserving their relative brightness offset (e.g. Display A stays 15% brighter than Display B). When the lower display reaches 0%, further step-downs smoothly compress the differential until all displays reach 0% (and symmetrically at 100% ceiling).
- **Linked "All Displays" Master Slider**: Added a master linked slider to both the Quick Sliders (Tray Overlay) popup and the main Screen Brightness window, featuring instant `-5%` and `+5%` stepper buttons to adjust all displays together while preserving their relative differential.
- **Instant Screen Level Hotkeys**: Added dedicated direct hotkeys in the Screen Brightness window, enabling users to bind custom shortcuts that immediately set a specific display (or all displays) to designated brightness and contrast percentages (e.g. `Ctrl+Alt+1` -> Screen A to 70%).
- **Top Number Row & Numpad Multi-Key Step Defaults**: Default out-of-the-box brightness step shortcuts now trigger from both the top number row and the numpad (`Ctrl+Alt+=, Ctrl+Alt+NumPadAdd` for Step Up; `Ctrl+Alt+-, Ctrl+Alt+NumPadSubtract` for Step Down).
- **Dedicated Granular Screen Brightness Shortcuts**: Migrated brightness shortcut configuration into the "Screen Brightness & Contrast Control" window, allowing users to assign dedicated hotkeys directly to individual presets (e.g., `Ctrl+Alt+NumPadDivide`), configure global forward/backward cycle shortcuts (e.g., `Ctrl+Alt+NumPadAdd` and `Ctrl+Alt+NumPadSubtract`), and configure direct `Step Up (+5%)` / `Step Down (-5%)` brightness adjustment shortcuts.
- **Per-Screen Independent Preset Toggles**: Presets now support individual screen checkboxes (e.g., adjust Display A to 60% while leaving Display B untouched), enabling granular multi-monitor setups without forcing uniform brightness levels across all screens.
- **Unconditional DDC/CI Blind Write Fallback**: When external displays or GPU drivers reject MCCS/VCP read queries over HDMI/DisplayPort, KeyPulse now automatically falls back to blind writes with default 0..100 ranges using both high-level DXVA2 and low-level VCP opcodes, logging Win32 error codes for deep diagnostics.
- **Low-Level DDC/CI Hardware Fallback**: Added low-level VCP opcode communication (`0x10` Luminance, `0x12` Contrast via Win32 `SetVCPFeature` and `GetVCPFeatureAndVCPFeatureReply`) to support monitors where high-level MCCS DXVA2 calls fail, restoring responsive screen brightness adjustments across a wider variety of external displays.
- **Document & Folder Launching**: Expanded the "Launch Program" action to open non-executable documents (e.g. `.html`, `.pdf`, `.txt`) and folders via Windows Shell execution, and updated file browse pickers to include HTML documents.
- **Local File Web URLs (`file:///`)**: Added support for `file:///` URLs and local `.html` file paths under the "Browse Web" action.
- **Accessible Table Keyboard Sorting**: Made shortcut table column headers focusable via keyboard (`Tab`), supporting Space/Enter to toggle sort order and Left/Right Arrow keys to navigate between columns.
- **Unencrypted Target Badge**: Added an explicit `⚠️ Unencrypted` badge in the shortcut list when Windows DPAPI account encryption is unavailable, ensuring security status is communicated accessibly beyond color alone.
- **One-Click Backup Revelation in File Explorer**: Exporting a backup now displays the full destination path and provides an immediate "Show in File Explorer" button.
- **Duplicate Shortcut Guided Resolution**: When attempting to add a shortcut that is already registered, KeyPulse now automatically navigates and scrolls directly to the existing shortcut in the list so you can edit or replace it immediately.
- **Desktop Layout Overwrite Confirmation**: Added a confirmation prompt before overwriting existing saved desktop icon profiles in the Desktop Organizer.

### Changed
- **Streamlined Screen Brightness Controls**: Removed redundant manual "Read Hardware" and "Cycle Next Step" buttons in favor of automated safe timing background polling and dedicated global preset cycling hotkeys.
- **Action Button Casing Standardization**: Converted all-caps labels ("RUN", "REMOVE", "DUPLICATE") to accessible Title/Sentence case ("Run", "Remove", "Duplicate").
- **Anchored Action Name Alignment**: Anchored the Action Name input directly beneath the header label to eliminate floating layout misalignment.
- **Context-Aware Settings Reset**: Automatically hid the non-applicable "Restore Tab Defaults" button on the Backup settings tab.
- **Independent Per-Monitor Adjustment**: Individual screen sliders can be adjusted independently at any time, immediately establishing a new differential offset for subsequent linked adjustments and global steps.
- **Mouse Focus Fallback in Unlocked Mode**: When the relative differential lock is unchecked, global brightness step shortcuts adjust only the display currently under the mouse cursor.
- **Streamlined Shortcut Action Types**: Removed "Cycle screen brightness" from the main Keys tab action dropdown in favor of the dedicated hotkey controls in the Screen Brightness window.
- **Clean Preset Creation**: Removed the redundant "Save Current Sliders as Preset" button in favor of a clean "+ Add New Preset" workflow.

### Fixed
- **Overlay Slider Text Clipping & Overlap**: Added dedicated vertical clearance margins (`Margin="0,0,0,8"` on percentage text, `Margin="0,6,0,8"` on sliders, `Margin="0,6,0,0"` on labels) in the tray Quick Sliders overlay, preventing slider thumbs and text labels from clipping into numeric readouts.
- **Shortcut Table Header Horizontal Scroll Alignment**: Synchronized the table header margin with `ScrollViewer.Offset.X` so header columns track row columns accurately during horizontal scrolling.
- **Unsaved Shortcut Draft Protection**: Added an explicit confirmation guard when clicking away to another shortcut row while an uncommitted new shortcut draft is in progress, preventing accidental data loss.
- **Theme Resource Token Resolution**: Replaced undefined `AppBgBrush` resource reference with `AppSurfaceBrush` in `ScreenBrightnessWindow`.
- **Manual Update Check Status Feedback**: Added visible "Checking for updates..." status indicators when clicking "Check for Updates" in Settings.
- **System Tray Quick Sliders Auto-Close on Tray Dismissal**: Fixed an issue where clicking "Quick Sliders (Overlay)" from the system tray menu caused the overlay to immediately close due to Windows deactivation dispatching within 20ms of the context menu dismissing. Implemented a 600ms grace window and cursor-anchored position clamping.
- **GPU I2C Bus Collisions Across Multiple Displays**: Added a global hardware lock (`HardwareWriteLock`) with a mandatory 30ms settling delay between DDC/CI monitor commands. This eliminates GPU I2C multiplexer collisions that previously dropped commands and caused multi-monitor brightness adjustments to only apply to a single display.
- **Minus and Hyphen Key Parsing in Shortcut Recorders**: Added virtual key mappings for `-`, `minus`, and `oemminus` (`0xBD`) in `HotkeyManager`, resolving failures where `Ctrl+Alt+-` could not be recorded or bound.

- **False DPAPI Security Alert on Startup**: Fixed an issue where non-secret shortcuts (e.g. plain URLs, script paths) were erroneously flagged as DPAPI encryption failures, triggering an alarming "KeyPulse security notice" on startup or update even though DPAPI was working properly.
- **Screen Brightness Hotkey Recording & Conflict Resolution**: Fixed hotkey input recording in the Screen Brightness dialog by engaging the low-level keyboard hook on focus, preventing Windows from intercepting combinations like `Ctrl+Alt+NumPadSubtract` as active actions during assignment. Reassigning a combination now automatically clears conflicting duplicates across cycle and step actions.
- **Long URL Layout Overflow**: Converted editor card layout to a constrained star column and enabled wrapping (`TextWrapping.Wrap`) across all target types, preventing long URLs and script commands from expanding past the window edge and hiding editor action buttons.
- **Hardware Write Throttle Loop Prevention**: Fixed an issue where unsuccessful hardware writes stalled state timestamps, causing an infinite 250ms retry loop against unresponsive monitor hardware.
- **Editor Target TextBox Stutter & Ballooning**: Standardized `TargetText` minimum height to a compact 34px across all action types, eliminating sudden 92px height jumps and visual stutter when selecting text typing or paste actions.
- **Shortcut Table Selection Highlight Overflow**: Constrained `ListBox.ShortcutList ListBoxItem` horizontal alignment to `Left`, preventing the blue selection highlight bar from bleeding beyond the table columns into blank space.
- **Table Grid Border Polish**: Added an explicit right-hand border to the Actions column in both the header and row templates, ensuring the shortcut table terminates cleanly without bleeding into blank space.
- **Decoupled Contrast & Brightness Writes**: Hardware brightness adjustments no longer fail or roll back if a connected monitor does not support or rejects contrast adjustments.
- **Active Slider Protection During Events**: Prevented background configuration sync events from resetting active slider positions while a user is dragging or adjusting brightness sliders.
- **Unsaved Shortcut Edit Retention**: Switching between rows in the shortcut list now auto-commits in-progress field modifications instead of silently discarding unsaved edits.
- **Dialog Escape Key Dismissal**: Enabled `Escape` key dismissal across all dynamic application dialogs.
- **Microcopy & Security Terminology Consistency**: Standardized copy across dialogs and notifications to reference "Hide secret text" instead of legacy "Blur box" phrasing, and sanitized raw exception messages in updater and backup dialogs.

## [v2026.10.18.2011] - 2026-10-18

### Added
- **Dark Mode Settings Visibility**: Redesigned Settings tabs in Dark Mode with crisp high-contrast outlines, distinct background tiles, and vibrant top accent indicators so every tab is instantly visible and easy to navigate.
- **Fluent Shortcut Search**: The main window search bar is now neatly aligned to the left with an intuitive "Search:" label, ergonomic width, and a one-click "✕" clear button right inside the box.
- **Compact Editor Layout**: Reorganized shortcut inputs onto a single horizontal line, keeping Key Combinations, Action Type, and Action Name together while expanding the text box up to 800px with smooth 3-line text wrapping.
- **Modern Scroll Overflow Shadows**: Upgraded shortcut list scroll indication with clean Windows 11-style elevation drop shadows, completely replacing old vertical arrow indicators.
- **Never-Collapsing Scrollbar**: Locked the main window scrollbar in a visible state so it remains steady and never auto-hides or jumps while scrolling.
- **Update Restart Control**: Replaced sudden automatic restarts after update downloads with clear "Restart & Install Now" and "Install Later" choices.

### Fixed
- **Zero Data Loss & Privilege Retention**: Upgrades and updates now strictly preserve all custom shortcuts, quick typing snippets, obfuscation settings, and elevated Administrator permissions.
- **Update File Lock Immunity**: Eliminated update crashes caused by Windows file locks on running executables and runtime native components during in-app updates.
- **Cryptographic Security Hardening**: Downloaded updates strictly verify published SHA-256 digests and Authenticode signatures, rejecting untrusted or corrupted binaries.
### Changed
- **Repository Optimization & Dead Code Removal**: Purged ~18.8 MB of unused uncompressed native DLL libraries, eliminated obsolete Win32 interop declarations and ListView constants, removed unreferenced properties/helpers, and pruned stale test runner directories.

## [v2026.10.18.1809] - 2026-10-18

### Added
- **NativeAOT COM VTable Shortcut Creation**: Implemented native unmanaged COM VTable function pointers (`delegate* unmanaged[Stdcall]`) in `SetupWindow.cs` for `IShellLinkW` and `IPersistFile`, backed by an autonomous PowerShell `WScript.Shell` fallback, eliminating NativeAOT `PlatformNotSupportedException` during in-app updates and installations.
- **Git Line Ending Normalization**: Added `.gitattributes` defining text attributes and end-of-line rules, eliminating Git LF/CRLF conversion warnings across environments.

### Fixed
- **Unit Test Environment Sandboxing & Automatic Detection**: Sandboxed `KeyPulse.Tests` execution and added automatic test-runner environment detection in `ConfigStore.ResolveConfigDirectory()`, guaranteeing test runs during build quality gates cannot access or overwrite live user configuration files in `%APPDATA%\KeyPulse`.
- **Pre-Overwrite Configuration Safety Backups**: Added automatic timestamped safety backups (`config.backup-<timestamp>.json`), retention pruning (keeping the 10 newest backups), and preservation of dedicated recovery copies (`config.safety-shortcuts.json`) whenever saving over existing shortcuts.
- **LKG Empty-Overwrite Protection**: Hardened `ConfigStore.UpdateLkgCopy` to reject overwriting last-known-good copies with empty shortcut configurations when valid shortcuts were previously recorded.
- **Local Code Signing Password Resolution**: Added fallback password resolution in `build/BuildPipeline.ps1` for local `KeyPulse_CodeSigning.pfx`, ensuring local builds and releases sign cleanly without warnings.
- **Non-Interactive Release Builds**: Streamlined `build.cmd` and `build/BuildPipeline.ps1` to execute release preflight and publishing directly without interactive `PUBLISH` confirmation prompts.

## [v2026.10.18.1724] - 2026-10-18

### Added
- **Active Directory-Style Property Sheet Tabs**: Overhauled Settings & Preferences with 8 dedicated property sheets (General, Hotkeys, Typing, Theme, Displays, Desktop Icons, Updates, Backup) featuring seamless top-mounted tab ears physically connected to the content page container.
- **Full-Bleed Zero-Padding Systray Icon**: Redesigned multi-resolution application icon (16x16 through 256x256) with zero padding to maximize visual clarity and size in the Windows system tray.
- **Resumable HTTP Range Downloads & Network Retries**: Update downloader automatically resumes interrupted transfers using HTTP Range requests and retries transient socket failures with exponential backoff.
- **Authenticode Signature & Mandatory Digest Verification**: Downloaded updates strictly verify Windows Authenticode code signatures and release SHA-256 digests prior to launching.
- **Non-Blocking Post-Update Crash Rollback**: Canary recovery replaces crashing binaries out-of-process, eliminating Windows in-use file lock crashes.
- **Elevated Installer Resilience**: In-app upgrade installer detects surviving elevated instances and prompts to elevate rather than failing on locked binaries.

### Fixed
- **SemVer Prerelease Comparison**: Fixed version comparison so official stable releases correctly upgrade existing beta installations.
- **Forward Schema Preservation**: Config saves preserve newer schema version numbers rather than downgrading to version 1.
- **Forward-Compatible Backup Restore**: Backups containing newer unrecognized action types skip unsupported actions with warnings rather than aborting as corrupt.
- **Atomic Release Publication Rollback**: Release pipeline pushes tags and commits only after remote asset verification, preventing remote branch desynchronization on failed publications.
- **Strict Release Staging**: Build pipeline stages only version-controlled release assets instead of indiscriminate `git add -A`.
- **Persistent Background Update Notifications**: Updates detected while running minimized to tray are retained and presented when opening the main window.

## [v2026.10.18.1349] - 2026-10-18

### Added
- **Search Clear Buttons ("✕") & Escape Key Clear**: Added prominent clear buttons to both `MainWindow` and `SettingsDialog` search inputs that appear dynamically while typing. Pressing `Escape` or clicking "✕" immediately resets the search query and returns focus.
- **Search Auto-Reset on Tray Minimize/Reopen**: Closing or hiding `MainWindow` to the system tray and reopening it now automatically clears any active search text and restores the full shortcut list.
- **Settings Information Architecture Overhaul**: Reorganized preferences into 4 clear top-tier categories (`General`, `Shortcuts & Typing`, `Appearance & Displays`, `Maintenance & About`):
  - **Tab 0 (General)**: Co-located Windows Startup and Administrator Privileges with a live session status badge and clear explanation of elevated shortcut injection.
  - **Tab 1 (Shortcuts & Typing)**: Replaced raw delay controls with 3 one-click speed presets (Fast 1ms, Normal 6ms, Compatible 18ms) plus custom millisecond stepper; replaced binary Chrome checkbox with segmented button selector and live Chrome installation detection.
  - **Tab 2 (Appearance & Displays)**: Replaced theme ComboBox with 3-way segmented buttons (Match Windows, Light, Dark); maintained direct buttons for Screen Brightness Manager and Desktop Icon Organizer.
  - **Tab 3 (Maintenance & About)**: Grouped Software Updates (with manual check button and Stable/Beta channel switch), Backup & Import Settings, and an isolated Danger Zone for Factory Reset.

### Fixed
- **Settings Danger Zone Isolation**: Removed non-destructive Administrator elevation controls from Danger Zone, reserving the red card exclusively for Factory Reset.
- **Restore Defaults Completeness**: Fixed `Restore Defaults` (both tab-level and global factory reset) to properly reset `AutoCheckForUpdates` (true), `UpdateChannel` ("Stable"), and `SkippedUpdateVersion`.
- **Settings Tab Switching Filter Collision**: Switching tabs in Settings now automatically clears active search filters to display the selected tab cleanly.
- **Shortcut Editor Target Layout Collision**: Fixed overlapping text inside the target input area caused by insufficient `RowDefinitions` in `MainWindow.axaml`, which previously caused the action hint text and error blocks to collapse directly onto the target input box.

## [v2026.10.18.0549] - 2026-10-18

### Fixed
- **Native Library Extraction Stream Lifetime**: Fixed an `ObjectDisposedException` ("Cannot access a closed Stream") during extraction of GZip-compressed native libraries by preserving underlying stream lifetime (`leaveOpen: true`) and caching resource length before stream decompression.

## [v2026.10.18.0517] - 2026-10-18

### Added
- **Self-Signed Authenticode Code Signing**: Added self-signed code signing pipeline in `build/BuildPipeline.ps1` and CI with RFC-3161 Digicert timestamping (`ssl-certificate/`).
- **High-DPI Multi-Resolution Icon & Complete PE Resources**: Added 256x256 multi-mipmap icon and verified PE metadata (`Company`, `Product`, `Copyright`, `Description`).
- **Release Channel Selector**: Users can switch between Stable and Beta release channels under Settings > About & Software Updates.
- **In-Flight Download Cancellation & Indeterminate Progress**: Users can cancel long-running updates mid-download, with smooth indeterminate progress feedback for unmetered streams.
- **Multi-Store Backup Rollback Protection**: Restore operations now automatically snapshot and roll back all secondary stores (`desktop_organizer.json`, `screen_brightness.json`) alongside `config.json`.
- **Automated Changelog Release Gate**: Preflight and CI pipelines verify that `docs/CHANGELOG.md` contains documented entries under `## [Unreleased]`

## [v2026.10.24.1040] - 2026-10-24

### Added
- **Focus Mode** (Ctrl+Alt+Num *): dims every screen except your main one. Press it again to bring them back; your main screen stays where it is. Linked screens (⇄) follow your main screen again as soon as you change its brightness. Rename it, pick how dark (0-30%) and the key in Brightness settings. While it is on, the tray menu shows a checkmark and the brightness slider shows a "Turn off" button.
- Desktop Organizer watches your **desktop icon size**. If Ctrl + mouse wheel changed it, you see it right away, with a **Reset to normal** button and the keys to fix it yourself. Saving a layout at an unusual size asks first.
- Every saved layout remembers its icon size, and restoring it puts that size back first, so icons land exactly where you saved them.

### Changed
- Brightness settings: all brightness shortcuts are in **one list**. Rarely used options are under **Advanced**.
- Clearer names: "Brightness slider" and "Brightness settings"; "Keep the gap between screens"; "Screen shortcuts"; "Show in tray menu".
- Settings: Brightness and Desktop Organizer options are only in their own windows now. One **Reset…** button lets you pick exactly what to reset.
- Desktop Organizer: your layouts come first; automatic options are folded under **Automatic**.
- Official releases are now digitally signed, at no cost.

### Fixed
- Desktop Organizer could not save or restore layouts in installed versions of KeyPulse. It works again.
- "Run as admin" now talks to Windows Task Scheduler directly again in installed versions, instead of always falling back to a slower command-line tool.
- Brightness control now recovers by itself after your monitors sleep and wake up, or after a display is plugged in. Before, the recovery never actually ran.
- After an update, KeyPulse makes sure its graphics components match the new version. Before, an update could start with old components and crash at startup.
- Clicking or resizing things in the main window no longer pauses while settings are saved. Saving happens in the background, and everything is still written before KeyPulse exits or restarts.
- Settings backups now cover a real history (recent ones plus one per day for two weeks) instead of the last few seconds of edits.
- Window positions of the Desktop Organizer and Brightness windows are no longer lost when the main window saves its own settings.
- "Add to KeyPulse" from Explorer no longer loses items when several are added quickly or another app is slow.
- Closing KeyPulse no longer hangs for up to 5 seconds while a monitor is busy.

### Security
- Updates are only installed when the download is signed by the KeyPulse release certificate (checked properly by Windows), or matches its published checksum. A file that merely claims to be from "KeyPulse" is rejected.

## [v2026.10.20.1850] - 2026-10-20

### Security & False-Positive Remediation
- **Safe Win32 Hotkey Integration**: Completely removed low-level keyboard hook calls (`SetWindowsHookEx(WH_KEYBOARD_LL)`), eliminating keylogger false-positive triggers across Windows Defender and heuristic engines. Shortcut capture in the UI now relies on native Avalonia input events, while background global shortcuts continue to run safely via standard `RegisterHotKey`.
- **Eliminated Dropper Pattern with Fast-Path Runtime Loading**: Added a zero-disk-write fast-path in `ExtractNativeLibs()`. Installed launches verify existing native DLLs in `runtime\` and immediately call `SetDllDirectory()` without decompressing, writing `.tmp` files, or modifying disk contents.
- **Removed Hidden Shells & Evasion Patterns**: Replaced out-of-process `cmd.exe /c ping 127.0.0.1` file-swapping in canary crash recovery with pure in-process Win32/C# file relocation (`File.Move` + `File.Copy` + `MoveFileEx`), removing suspicious command processor execution.
- **Pure Unmanaged COM Shortcuts**: Removed all hidden `powershell.exe -ExecutionPolicy Bypass` shortcut creation fallbacks in the installer. Windows shortcuts are now generated exclusively via native unmanaged Shell COM VTables (`IShellLinkW` / `IPersistFile`).
- **Single-File Setup Direct Initialization**: Launching the standalone `KeyPulse.exe` installer now directly displays the setup UI within the primary process without launching secondary worker processes (`--install-worker`).
- **PE Metadata Alignment**: Standardized `app.manifest` assemblyIdentity to match the output binary `KeyPulse.exe` and aligned temporary uninstaller staging to `KeyPulse.exe` to prevent PE `OriginalFilename` mismatches.
- **Trust & Signing Hardening**: Removed self-signed certificate fallback in `BuildPipeline.ps1` to prevent untrusted root chain errors (`CERT_E_UNTRUSTEDROOT`), enforcing strict RFC-3161 SHA-256 timestamping when signing certificates are configured.

## [v2026.10.20.1705] - 2026-10-20

### Fixed
- **Master Slider Ceiling Differential Gap Preservation**: Fixed an issue where dragging the master horizontal slider to 100% (ceiling breakthrough) caused all monitors to collapse to identical brightness forever. Relative differential offsets are now preserved in virtual space, smoothly restoring each monitor's individual relative offset when dragging back down from 100%.
- **Eliminated Preset Target Slider Disk Thrashing**: Fixed synchronous disk writes inside preset target brightness/contrast sliders. Adjustments now update in-memory at 60 FPS during drag and flush to disk only on pointer release.
- **Dynamic Quick Presets Bar in Overlay**: The quick presets buttons at the bottom of the overlay window now dynamically update when presets are edited, renamed, or cycled.
- **Instant Hotkey Default Baseline Standardization**: New Instant Screen Level hotkey shortcuts now default to the standard 50% baseline instead of 65%.
- **Memory Safety in Desktop Organizer**: Added guaranteed `try ... finally` release for unmanaged Windows Shell COM PIDLs during layout restoration even if cancelled.
- **Active DDC/CI Bus Recovery & WM_DISPLAYCHANGE Power Listener**: Fixed monitor hardware control suddenly failing after monitor sleep or idle timeouts. Added top-level window message processing for `WM_DISPLAYCHANGE` and `WM_POWERBROADCAST`, automatic VESA DDC/CI bus wake handshakes, and fixed a throttle deadlock where failed writes permanently locked out future hardware writes.

## [v2026.10.20.1259] - 2026-10-20

### Added
- **Master Slider Brick Wall Clamping & Second-Pull Edge Breakthrough**: When adjusting the master horizontal slider across displays with differing brightness levels, the slider stops firmly at a "hard brick wall" once any display reaches 0% or 100%, preserving relative differential gaps. Pushing or dragging a second time past this brick wall allows dragging all the way to 0% or 100%, smoothly collapsing the remaining gap so all displays reach 0% or 100% in perfect sync without stuttering or 3-tick snapbacks.
- **Inter-Display Sync Averaging & 1:1 Live Tracking**: Clicking the `⇄ SYNC` toggle between displays now immediately equalizes both displays to their in-between average (for both brightness and contrast). Moving either vertical slider on linked displays moves companion displays in instantaneous 1:1 lockstep.
- **Updated Out-of-the-Box Preset Defaults**:
  - Night / Low: 25% (across all monitors)
  - Balanced: 50%
  - Daylight / Competitive: 75%
  - Factory default monitor baseline: 50%

## [v2026.10.20.0939] - 2026-10-20

### Added
- **Multi-Monitor Differential Memory with Safe Boundary Clamping**: Implemented virtual boundary tracking (`VirtualBrightness` and `VirtualContrast`) across all displays. When adjusting the synced master slider or step shortcuts, displays clamp safely at 0% or 100% to protect physical hardware and controllers, while retaining their virtual differential offsets in memory. Reversing direction unclamps monitors in the exact reverse order, flawlessly preserving custom gaps between 2, 3, or more displays. Adjusting any individual display slider immediately re-anchors the differential baseline for subsequent master adjustments.
- **Master Stepper Clear Action Buttons**: Streamlined the master stepper buttons from confusing `−5%` and `+5%` labels to clean, minimalist, high-contrast `−` and `+` square buttons with dedicated hover/pressed visual states and hand cursors.

### Changed
- **Renamed Overlay to "Brightness/Contrast Slider"**: Renamed `Quick Sliders (Overlay)` to `Brightness/Contrast Slider` across system tray menus, main window buttons, and window titles for clearer, more intuitive microcopy.
- **Custom Monitor Nicknames Everywhere**: Streamlined display identification across the entire application. When a user assigns a friendly nickname (e.g., *Samsung 4K*), it displays directly across slider card headers (hiding redundant slot badges), preset editor tables, direct hotkey dropdowns, and on-screen identify flash banners, falling back to *Screen A*, *Screen B*, *Screen C* only when no nickname is configured.
- **Non-Intrusive Desktop Shortcut Upgrades**: During application updates or upgrades, KeyPulse now inspects the user's Desktop. If `KeyPulse.lnk` is present, it is validated and updated; if absent (user intentionally deleted it), creation is skipped entirely to preserve the user's clean desktop.

## [v2026.10.20.0716] - 2026-10-20

### Fixed
- **In-App Update "Access is Denied" Scheduled Task Warning**: Eliminated update installer Step 6 throwing an `ERROR: Access is denied` warning banner during application upgrades when preserving Administrator mode. Implemented a non-elevated fast-path in `CreateOrUpdateAdminTask` that verifies existing task XML integrity and path matching, updates task enablement via `schtasks /Change` without requiring administrative rights, launches update workers with `Verb = "runas"` and `--was-elevated` when Administrator mode is active, and falls back to an elevated task setup helper to guarantee zero-warning upgrades.

## [v2026.10.17.1515] - 2026-10-17

### Added
- Sequential multi-display brightness adjustments with 30 ms settling delays and 50 ms VESA MCCS dual-write pauses to protect GPU display controller multiplexers and monitor scalers.
- Trailing-edge flush and 250 ms hardware speed limiters for monitor brightness sliders.

### Fixed
- Fixed screen brightness DDC/CI monitor handle leaks by ensuring deterministic destruction of handles.
- Fixed Dev Mode configuration routing to eliminate cross-contamination with production settings.

## [v2026.10.17.1436] - 2026-10-17

### Fixed
- Fixed race condition in Desktop Organizer configuration saves by adding LKG backup and empty profile overwrite guards.
