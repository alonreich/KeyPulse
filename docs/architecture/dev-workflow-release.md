# Developer Workflow, CI/CD & Release

> Read [`docs/index.md`](../index.md) first (mandatory rules, hardware guard rails, routing).

## Commands (`dev.cmd`, `dev_build.cmd`, `build.cmd`)
- **Three identical, argument-free wrappers**: each sets Windows PowerShell 5.1's `PSModulePath` (a PowerShell 7 terminal would otherwise make `Get-AuthenticodeSignature` fail) and runs `build\Bootstrap.ps1 -Command <name>`, which builds and runs the C# tool `build\RepoBuild` configured by `build\app.json`. Arguments are ignored with a `[NOTE]`. Every run writes `.\build.log` (first line OK / WARN / FAIL).
- **`dev.cmd`**: runs the checks in `app.json` > `checks`, prepares the dev sandbox (`build\DevSandbox.ps1` manages `%LOCALAPPDATA%\KeyPulse_DEV\data` and `keep`, seeded once from a clean run, never copied from `%APPDATA%\KeyPulse`), closes repo-started copies, builds, and launches `KeyPulse.exe run-ui` with the `app.json` > `devRun.env` variables (`KEYPULSE_DEV_MODE=1`, `KEYPULSE_DEV_HOME`, `KEYPULSE_DEV_DATA_DIR`, `KEYPULSE_DEV_UPDATE_SOURCE`, `KEYPULSE_DEV_LOG_DIR=%TMP%\KeyPulse_DEV`).
- **`dev_build.cmd`**: full signed NativeAOT build into `.\compiled\KeyPulse.exe` with a dev version `0.<yymm>.<ddhh>.<mm>` (UTC; `Versioning.Dev`, `calver` scheme, e.g. `0.2612.214.22`). It does not touch version files, git, tags or GitHub.
- **`build.cmd`**: the official release, below. Running it is the confirmation; there is no prompt.

## Fix sentinels (`build\sentinels.txt`, `build\VerifySentinels.ps1`, `SYS-VERIFYTOOL`)
- Run before every build by all three commands; each listed regression guard must still exist in its target file before compilation starts.

## Repo-scoped process termination (`BUILDKILL_01`)
- `Steps.CloseRepoProcesses` terminates **only** processes whose executable lives inside this repository, never the installed `%LOCALAPPDATA%\Programs\KeyPulse\KeyPulse.exe`.

## Release prerequisites (`build.cmd` stops with RELEASE BLOCKED without them)
- **MSVC linker**: Visual Studio 2022 (or Build Tools) with "Desktop development with C++". NativeAOT compiles C# to native code but links the exe with `link.exe` and the Windows SDK libraries; no C++ code is involved. `Cli.EnsureMsvcToolchain` finds the install with `vswhere` and loads `VsDevCmd.bat` itself (`Cli.CaptureCmd`).
- **Leak scanner `ai-sanitize.exe`**: looked up in `SANITIZE_EXE`, `developer_tools\Sanitize\`, `Compiled\`, then `..\Sanitization\Compiled\` next to the repository folder (`LeakScan.FindScanner`). Every non-low finding blocks; accept a confirmed false alarm in `build\sanitize-allowlist.txt` (one rule per line, `category=...;path=...;value=...`, `*` allowed; write the value with a `*` so the list itself is not flagged).
- **Git and GitHub state**: on `main` with a clean working tree; `main` identical to `origin/main` (push first); green CI on that exact commit (`Release.RequireGreenCi`); the tag `vyyyy.MM.dd.HHmm` unused; `gh` authenticated.
- **Signing key**: the pinned release certificate with its private key in `Cert:\CurrentUser\My` (or `LocalMachine\My`). `ssl-certificate\Create-SelfSignedCert.ps1` / `Install-Certificate.ps1` default to `..\Projects_Sensitive_Data\KeyPulse\ssl-certificate\` next to the repository folder (override: `KEYPULSE_SENSITIVE_DIR`); an optional `.pfx` backup password comes only from `KEYPULSE_CERT_PASSWORD` or a prompt, never from a file.

> [!IMPORTANT]
> Private local files for this project belong in ..\Projects_Sensitive_Data\KeyPulse\, outside the repository. Keep this folder out of Git. Signing keys and credentials managed by the Windows certificate store, a hardware token, or a CI secret store must stay in that store. Never export or copy them into this folder. The shipped app must work without this folder.

- **No machine details in outputs**: the exe's debug record names only `KeyPulse.pdb` (`NOPDBPATH_01`, `/PDBALTPATH` in `KeyPulse.csproj`); `tests\run-tests.ps1` writes no TRX reports (`NOTRX_01`, they record the PC and Windows user name); `dev.log` prints the sandbox as `%LOCALAPPDATA%\KeyPulse_DEV`.
- **Git remote**: every build (dev, CI, release) runs inside the git clone with `origin` pointing at the GitHub repo; the updater's owner/repo is read from it at build time (`REPOSLUG_01`, see boot-install-update.md).

## Release flow (`build\RepoBuild\Program.cs`, `Release.cs`, `Steps.cs`, `Signing.cs`)
1. **Preflight**: everything in Release prerequisites, including the leak scan.
2. **Checks**: fix sentinels, then `dotnet test tests\KeyPulse.Tests`. Any failure stops the release.
3. **Stamp**: calendar version `yyyy.MM.dd.HHmm` into `version.txt`, `Directory.Build.props`, `KeyPulse.csproj`, `app.manifest` (`app.json` > `version.files`); `## [Unreleased]` in `docs/CHANGELOG.md` and `docs/changes.md` gets a `## [v<version>] - <date>` header under it (`changelog` / `techChangelog`); commit `release: <tag>` with exactly those files, plus an annotated tag, both local.
4. **Build**: `dotnet publish` NativeAOT with `-p:TreatWarningsAsErrors=true`, moved to `.\compiled\KeyPulse.exe`. A .NET 9 parallel ILCompiler crash (`NativeAotFatalErrorException`, `CodeGenerationFailedException`, `error IL1013`) is retried once with `-p:IlcSingleThreaded=true` (`ILCCRASH_01`, `Steps.cs`). The build must leave the tree clean.
5. **Undo on failure before push**: `Release.Undo` deletes the local tag and runs `git reset --hard` back to the starting commit (the tree was clean at preflight, so only the release commit is lost).
6. **Sign, push, publish (`RELTAG_01` / `SIG_01`)**: signs with the certificate whose thumbprint is read from `AuthenticodeVerifier.PinnedSignerThumbprints` (`app.json` > `sign.thumbprintFiles`), `Set-AuthenticodeSignature` plus an RFC-3161 timestamp from DigiCert / Sectigo / GlobalSign (first that works); nothing is signed without a timestamp and an official release is never unsigned. Then `git push --atomic` of the release commit and tag -> `gh release create <tag> compiled\KeyPulse.exe --draft --verify-tag` -> read the draft back and compare GitHub's per-asset `digest` (`sha256:<hex>`) with the local SHA-256 -> `gh release edit --draft=false --latest`. If upload or verification fails, the commit and tag stay on GitHub and the draft stays unpublished; running `build.cmd` again on that commit finishes THIS release (`UnfinishedTag`).
7. **Hash publication (no `SHA256SUMS.txt` since RepoBuild, 2026-11-28)**: the only asset is `KeyPulse.exe` (`app.json` > `assets`). Its SHA-256 is published as GitHub's asset `digest` and as a `### SHA-256` section appended to the release notes (`- KeyPulse.exe: ` + backticked hex). Releases up to v2026.10.24.1040 still carry a `SHA256SUMS.txt` asset.
8. **Retention (`RETAIN_01`)**: keeps the newest `release.keep` = **5** published releases; for every older release, every asset is deleted (`gh release delete-asset`) while the release page, notes and tag stay. There are no beta / pre-release builds.

## Developer utilities (`developer_tools\`)
- `developer_tools\scratch\`: transient preview icons, mockups and test artifacts, keeping the repo root clean.
- `developer_tools\Find_and_Remove_Comments.cmd`: no switches; lists every comment in the uncommitted files (all files when nothing is uncommitted), then asks y/n. It knows every common language and writes a file only when its code is unchanged. Tests and sentinels must never rely on comment text: use a name or a string. It replaces the old `Find_and_Remove_Comments.py`.
- `developer_tools\Sanitize_Check.cmd`: leak check before every commit; reports only what the next push would newly publish. False alarms go into `build/sanitize-allowlist.txt`.
- `developer_tools\Pull_Code_files.py`: packs the repository into <= 10 files (architecture manifest with invariants and sentinels, file locator, capped code bundles with SHA-256 placeholders for binaries) in `%USERPROFILE%\Downloads\keypulse` for cloud AI models.
- `developer_tools\Redundant_Code_Finder.py`: fuzzy duplicate detector writing `developer_tools/redundant_code_report.html` (humans) and `developer_tools/redundant_code_report.jsonl` (AI agents).
- `developer_tools\Manual_UnInstall.bat`: standalone wiper for running `KeyPulse.exe` instances, `KeyPulse_AdminTask`, HKCU `Uninstall`/`Run` keys, shortcuts, `%LOCALAPPDATA%\Programs\KeyPulse`, `%APPDATA%\KeyPulse` and `%LOCALAPPDATA%\KeyPulse_DEV`.

## Directives

- **NEVER kill all `KeyPulse.exe` processes indiscriminately in `build\RepoBuild` (`BUILDKILL_01`).** Only terminate processes whose executable path is inside the repository, so the installed KeyPulse is never killed by a build.
- **NEVER remove or weaken a sentinel in `build/sentinels.txt` without explicit justification.** `build\VerifySentinels.ps1` checks every one before compilation.
- **NEVER open `developer_tools/redundant_code_report.html` as an AI agent.** Read `developer_tools/redundant_code_report.jsonl` instead.
