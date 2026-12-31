param([string]$Folder = (Split-Path -Parent $PSScriptRoot), [switch]$Fix)
$ErrorActionPreference = 'Stop'
$Folder = (Resolve-Path -LiteralPath $Folder).Path
$write = 0x2 -bor 0x4 -bor 0x40 -bor 0x10000 -bor 0x40000 -bor 0x80000 -bor 0x10000000 -bor 0x40000000
$broad = 'S-1-1-0', 'S-1-5-11', 'S-1-5-32-545'
function Get-OpenRule([string]$path) {
    (Get-Acl -LiteralPath $path).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) |
        Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -in $broad -and ([int]$_.FileSystemRights -band $write) }
}
if ($Fix) {
    $keep = Join-Path $Folder ('logs\folder-access-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.txt')
    New-Item -ItemType Directory -Force (Split-Path $keep) | Out-Null
    [IO.File]::WriteAllText($keep, (Get-Acl -LiteralPath $Folder).Sddl)
    Write-Host "[ACCESS] The old access list is saved in $keep"
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & "$env:SystemRoot\System32\icacls.exe" $Folder /inheritance:r /grant:r "*${me}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /Q
    if ($LASTEXITCODE -eq 0) { & "$env:SystemRoot\System32\icacls.exe" $Folder /remove:g '*S-1-1-0' '*S-1-5-11' '*S-1-5-32-545' /Q }
    if ($LASTEXITCODE -ne 0) { Write-Host '[ACCESS] Windows did not change the access list.'; exit 1 }
}
$open = @($Folder) + @('build', 'src', 'web', 'installer', '.git' | ForEach-Object { Join-Path $Folder $_ } | Where-Object { Test-Path -LiteralPath $_ }) | Where-Object { Get-OpenRule $_ }
if ($open) {
    $open | ForEach-Object { Write-Host "[ACCESS] Every account on this PC can change $_" }
    $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($Fix -and !$admin) { Write-Host '[ACCESS] These folders belong to the Administrators group. Run the same command again in a PowerShell window opened with "Run as administrator".' }
    Write-Host "[ACCESS] Fix: powershell -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Fix"
    exit 1
}
Write-Host '[ACCESS] Only you, Windows and administrators can change this folder.'
exit 0
