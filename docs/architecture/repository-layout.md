# Repository Layout

> Read [`docs/index.md`](../index.md) first (mandatory rules, hardware guard rails, routing).

```
.
├── .github/                 # GitHub workflows & CI/CD automation
├── build/                   # Release pipeline, verification sentinels, and dev sandbox scripts
│   ├── RepoBuild/           # C# build/release tool run by all three .cmd wrappers
│   ├── app.json             # RepoBuild configuration (checks, build steps, versioning, release)
│   ├── Bootstrap.ps1        # Entry script the .cmd wrappers call; builds and runs RepoBuild
│   ├── DevSandbox.ps1
│   ├── sentinels.txt
│   ├── sanitize-allowlist.txt  # Confirmed false alarms of the leak scanner
│   └── VerifySentinels.ps1
├── developer_tools/         # Developer utilities, code analysis tools, logs, and scratch assets
│   ├── scratch/             # Transient icon previews, test images, and scratch artifacts
│   ├── Find_and_Remove_Comments.cmd  # Lists comments, asks y/n, removes them
│   ├── Find_and_Remove_Comments.py   # Superseded by the .cmd
│   ├── Manual_UnInstall.bat
│   ├── Pull_Code_files.py
│   ├── Redundant_Code_Finder.py
│   ├── Sanitize_Check.cmd   # Leak check before every commit
├── docs/                    # Architecture documentation, changelog, and changes history
│   ├── index.md             # ENTRY POINT: mandatory rules, hardware guard rails, task router
│   ├── architecture/        # One file per subsystem (see index.md)
│   ├── CHANGELOG.md         # Public user-facing release notes (stamped per release by build.cmd)
│   └── changes.md           # Technical change ledger (stamped per release by build.cmd)
├── src/                     # Core application source code and resources
│   └── KeyPulse/
│       ├── Assets/          # Sound effects and UI media resources
│       ├── NativeLibs/      # Native Avalonia dependencies (GZip compressed)
│       ├── App.axaml / .cs
│       ├── MainWindow.axaml / .cs (with .Actions.cs, .Backup.cs, .Settings.cs)
│       ├── DesktopOrganizerWindow.axaml / .cs
│       ├── DesktopOrganizerService.cs (+ .Shell.cs: NativeAOT-safe desktop COM)
│       ├── ScreenBrightnessService.cs (+ .FocusMode.cs, .Crosshair.cs, .Persistence.cs)
│       ├── ScreenBrightnessWindow.cs (+ .Shortcuts.cs)
│       ├── GamingCrosshair.cs / CrosshairContrast.cs / CrosshairColorSampler.cs / GamingCrosshairOverlay.cs / CrosshairSettingsWindow.cs (Gaming Mode crosshair)
│       ├── ShortcutCapture.cs (recording rules shared by both key recorders) / ConfirmDialog.cs / SettingsSearchIndex.cs / ThemeBrushes.cs
│       ├── AuthenticodeVerifier.cs / TaskSchedulerCom.cs
│       ├── KeyPulse.csproj  # Main project definition
│       ├── KeyPulse.ico     # Multi-resolution application icon
│       ├── app.manifest     # DPI & OS manifest
│       └── *.cs             # All application services, interop, and data models
├── ssl-certificate/         # Authenticode code-signing SCRIPTS only (certificates live outside the repo, see below)
├── tests/                   # Automated unit and integration test suite
│   └── KeyPulse.Tests/
│       ├── ClipboardThreadHwndLeakTests.cs
│       ├── CoreTests.cs
│       ├── DdcHardwareSafetyTests.cs
│       ├── DdcHandleAllocationRaceTests.cs
│       ├── DdcSessionBusCollisionTests.cs
│       ├── HotkeyManagerGhostRegistrationTests.cs
│       ├── HardwareConsentAndPanelGuardTests.cs
│       ├── DesktopOrganizerStaticPathSandboxLeakTests.cs
│       ├── DesktopOrganizerUiThreadComBlockTests.cs
│       ├── DesktopOrganizerUndoStateTearingTests.cs
│       ├── MainWindowServiceExtractionTests.cs
│       ├── PhysicalMonitorHandleZeroGuardTests.cs
│       ├── PreShipAuditRegressionTests.cs
│       ├── FocusModeAndDesktopIconSizeTests.cs
│       ├── ProgramAudioStreamStarvationTests.cs
│       ├── ScreenBrightnessAsyncVoidCrashTests.cs
│       ├── ScreenBrightnessAtomicPersistenceTests.cs
│       ├── ScreenBrightnessBusLockThreadStarvationTests.cs
│       ├── ScreenBrightnessHotkeyRetryTests.cs
│       ├── ScreenBrightnessMutableConfigRaceTests.cs
│       ├── ScreenBrightnessUiRenderThrashingTests.cs
│       ├── SettingsAuditFixTests.cs
│       ├── SettingsOverhaulTests.cs
│       ├── SettingsTabArrayLengthTests.cs
│       ├── UpdateReleaseNotesHashTests.cs
│       └── WakeRecoveryAndScreenOrderTests.cs
├── .gitattributes
├── .gitignore
├── AGENTS.md                # Rules for AI agents (this project + the shared order of work)
├── CLAUDE.md                # Imports AGENTS.md for Claude Code
├── build.log                # Last build log (git-ignored, rewritten every run)
├── build.cmd                # Official release and build entry point (non-interactive, pushes to GitHub)
├── dev.cmd                  # Developer sandbox entry point (watch, rebuild, trace, sandbox)
├── dev_build.cmd            # Fast local NativeAOT test compiler (no git/tag/remote operations)
├── Directory.Build.props    # Central build configuration properties
├── LICENSE                  # Project license
├── project_structure.txt    # Pointer to docs/index.md (kept for tools that look for it)
├── README.md                # Project README and quickstart guide
└── version.txt              # Calendar version yyyy.MM.dd.HHmm, stamped by build.cmd
```

**Outside the repository (never inside it, not even git-ignored):** `..\Projects_Sensitive_Data\KeyPulse\` holds the project's sensitive data - `ssl-certificate\KeyPulse_CodeSigning.cer` (public signing certificate), `ssl-certificate\private\` (optional offline `.pfx` backups), and `git-lost-found\` (old `git fsck --lost-found` recoveries). Details: [`paths.md`](paths.md) > Sensitive Data.

