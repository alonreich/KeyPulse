# ==============================================================================
# Generate Self-Signed Authenticode Code Signing Certificate for KeyPulse
# Private key stays in Cert:\CurrentUser\My. The public .cer and the optional -ExportPfx backup
# are written to the sensitive-data folder outside the repo (see $certDir below).
# ==============================================================================
param(
    [switch]$ExportPfx,
    [int]$ValidYears = 5
)

$ErrorActionPreference = 'Stop'
# Certificates (public .cer and optional .pfx backups) live OUTSIDE the repo, in
# ..\Projects_Sensitive_Data\KeyPulse\ssl-certificate next to the repository folder (override: $env:KEYPULSE_SENSITIVE_DIR).
$sensitiveRoot = if ($env:KEYPULSE_SENSITIVE_DIR) { $env:KEYPULSE_SENSITIVE_DIR } else { [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\Projects_Sensitive_Data\KeyPulse')) }
$certDir = Join-Path $sensitiveRoot 'ssl-certificate'
if (-not (Test-Path -LiteralPath $certDir)) {
    New-Item -ItemType Directory -Path $certDir -Force | Out-Null
}

$cerPath = Join-Path $certDir "KeyPulse_CodeSigning.cer"

Write-Host "[CERT] Generating self-signed Authenticode Code Signing Certificate..."
$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject "CN=KeyPulse, O=KeyPulse Development, OU=Release Signing" `
    -KeyUsage DigitalSignature `
    -KeySpec Signature `
    -KeyLength 3072 `
    -KeyAlgorithm RSA `
    -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears($ValidYears) `
    -CertStoreLocation "Cert:\CurrentUser\My"

if ($ExportPfx) {
    $privateDir = Join-Path $certDir "private"
    New-Item -ItemType Directory -Path $privateDir -Force | Out-Null
    $pfxPath = Join-Path $privateDir "KeyPulse_CodeSigning.pfx"
    $securePassword = if ($env:KEYPULSE_CERT_PASSWORD) {
        ConvertTo-SecureString -String $env:KEYPULSE_CERT_PASSWORD -Force -AsPlainText
    } else {
        Read-Host 'Enter password to protect offline PFX backup' -AsSecureString
    }
    Write-Host "[CERT] Exporting offline PFX backup to $pfxPath (outside the repo)..."
    Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $securePassword | Out-Null
}

Write-Host "[CERT] Exporting public CER to $cerPath..."
Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null

Write-Host "[CERT] Certificate Thumbprint: $($cert.Thumbprint)"
Write-Host "[CERT] Certificate generation completed successfully."
