<#
.SYNOPSIS
    Runs the KeyPulse test suite and writes one result log per test file into .\logs\.

.DESCRIPTION
    - Builds tests\KeyPulse.Tests once (skip with -NoBuild).
    - For every test file tests\KeyPulse.Tests\<Name>.cs that declares a [TestClass], runs only that
      file's classes and writes:
        logs\<Name>.log        console output (detailed), overwritten on every run
        logs\<Name>\           artifacts (MSTest deployment folders), cleared first. No TRX report:
                               TRX files record the PC name and Windows user name (NOTRX_01).
    - No timestamps, no appending: logs\ always holds only the latest result per test file.
    - Exit code 0 when every file passed (expected failures marked [KnownDefect] count as skipped),
      1 when any file failed, 2 when the build failed.

.PARAMETER Filter
    Wildcard on the test file name, e.g. -Filter 'Backup*'. Default: all test files.

.PARAMETER NoBuild
    Reuse the last build.

.PARAMETER RepositorySlug
    GitHub owner/repo compiled into the updater. Default: read by the build from git remote origin.
    Pass it when building outside a git clone (becomes -p:KeyPulseRepositorySlug=<value>).

.PARAMETER BuildProperties
    Extra MSBuild properties for the build. From -File use the colon form, e.g.
    -BuildProperties:'-p:Configuration=Debug'.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tests\run-tests.ps1
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tests\run-tests.ps1 -Filter 'ConfigSave*' -NoBuild
#>
[CmdletBinding()]
param(
    [string]$Filter = '*',
    [switch]$NoBuild,
    [string]$RepositorySlug = '',
    [string[]]$BuildProperties = @()
)

# 'Continue', not 'Stop': Windows PowerShell 5.1 turns any stderr line of a native command
# captured with 2>&1 into a terminating error under 'Stop'.
$ErrorActionPreference = 'Continue'
$repoRoot = Split-Path -Parent $PSScriptRoot
$testProjectDir = Join-Path $PSScriptRoot 'KeyPulse.Tests'
$testProject = Join-Path $testProjectDir 'KeyPulse.Tests.csproj'
$logsDir = Join-Path $repoRoot 'logs'

New-Item -ItemType Directory -Force -Path $logsDir | Out-Null

if ($RepositorySlug) { $BuildProperties += "-p:KeyPulseRepositorySlug=$RepositorySlug" }

if (-not $NoBuild) {
    Write-Host "Building $testProject ..."
    & dotnet build $testProject --nologo -v q @BuildProperties
    if ($LASTEXITCODE -ne 0) {
        Write-Host "BUILD FAILED (exit $LASTEXITCODE). No tests were run." -ForegroundColor Red
        exit 2
    }
}

# Map each test file to the [TestClass] classes it declares.
$testFiles = Get-ChildItem -Path $testProjectDir -Filter '*.cs' -File |
    Where-Object { $_.Name -like "$Filter.cs" -or $_.BaseName -like $Filter } |
    Sort-Object Name

$anyFailed = $false
$summary = @()

foreach ($file in $testFiles) {
    $source = Get-Content -Raw -Path $file.FullName
    $classes = [regex]::Matches($source, '\[TestClass\][^{]*?\bclass\s+(\w+)') | ForEach-Object { $_.Groups[1].Value }
    if (-not $classes) { continue }

    $name = $file.BaseName
    $logFile = Join-Path $logsDir "$name.log"
    $artifactDir = Join-Path $logsDir $name

    if (Test-Path $artifactDir) { Remove-Item -Recurse -Force -Path $artifactDir }
    New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null

    $testFilter = ($classes | ForEach-Object { "FullyQualifiedName~KeyPulse.Tests.$_." }) -join '|'

    $output = & dotnet test $testProject --no-build --nologo `
        --filter $testFilter `
        --results-directory $artifactDir `
        --logger 'console;verbosity=detailed' 2>&1
    $exit = $LASTEXITCODE

    $header = @(
        "Test file : tests\KeyPulse.Tests\$($file.Name)",
        "Classes   : $($classes -join ', ')",
        "Command   : dotnet test --no-build --filter `"$testFilter`"",
        "Exit code : $exit",
        "Artifacts : logs\$name\",
        ''
    )
    ($header + ($output | ForEach-Object { "$_" })) | Out-File -FilePath $logFile -Encoding utf8

    $text = ($output | ForEach-Object { "$_" }) -join "`n"
    $counts = foreach ($k in 'Total tests', 'Passed', 'Failed', 'Skipped') {
        $m = [regex]::Match($text, "(?m)^\s*$([regex]::Escape($k)):\s*(\d+)")
        if ($m.Success) { "$k $($m.Groups[1].Value)" }
    }
    $resultLine = if ($counts) { $counts -join ', ' } else { '(no summary line - see log)' }
    $status = 'PASS'
    if ($exit -ne 0) { $status = 'FAIL'; $anyFailed = $true }
    $summary += ('{0,-4} {1,-48} {2}' -f $status, $file.Name, $resultLine.Trim())
}

Write-Host ''
$summary | ForEach-Object { Write-Host $_ }
Write-Host ''
Write-Host "Logs: $logsDir"

if ($anyFailed) { exit 1 }
exit 0
