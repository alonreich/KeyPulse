# KeyPulse tests

## Layout
- `tests\KeyPulse.Tests\` - MSTest project (`KeyPulse.Tests.csproj`, net9.0-windows) referencing `src\KeyPulse`. One `[TestClass]` per file, named `<Feature><Concern>Tests.cs`.
- Every test that touches settings sets `ConfigStore.ConfigDirectory` to a fresh `%TEMP%\kp_test_*` folder in `[TestInitialize]` and deletes it in `[TestCleanup]`. Tests never touch `%APPDATA%\KeyPulse`, the registry Run key, real monitors (DDC/CI) or the network.
- `tests\run-tests.ps1` - the documented run command (writes `logs\`).

## Prerequisites
- .NET SDK 9 (already required to build KeyPulse). NuGet packages restored once by a normal build.
- The build reads the updater's `owner/repo` from `git remote get-url origin` (REPOSLUG_01). Outside a clone, pass `-RepositorySlug owner/KeyPulse`.

## Run
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests\run-tests.ps1
```
Options: `-Filter 'Backup*'` (test file name wildcard), `-NoBuild` (reuse last build), `-RepositorySlug owner/repo`, `-BuildProperties:'-p:Name=Value'` (colon form).

The release pipeline (`build\app.json` > checks) still runs `dotnet test tests/KeyPulse.Tests/KeyPulse.Tests.csproj` directly; that works unchanged.

## Output (`logs\`, git-ignored)
- `logs\<TestFile>.log` - full detailed console output for `tests\KeyPulse.Tests\<TestFile>.cs`, overwritten on every run (no timestamps, no appending).
- `logs\<TestFile>\` - artifacts for that file (TRX report, MSTest deployment folders); cleared before each run.
- Exit code: 0 all passed, 1 a test file failed, 2 build failed.

## Known defects: `[KnownDefect("QA #n: ...")]`
MSTest has no expected-failure marker, so `KnownDefectAttribute.cs` provides one. Use it instead of `[TestMethod]` on a regression test that asserts the correct behaviour of a defect that is not fixed yet:
- defect still present -> reported as **Skipped** with `XFAIL QA #n ... known defect reproduced: <assertion message>` (suite stays green, failure stays visible in the log);
- defect fixed -> reported as **Failed** with `XPASS QA #n`; replace `[KnownDefect]` with `[TestMethod]` so the test guards the fix.
