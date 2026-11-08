# ==============================================================================
# Generate Self-Signed Authenticode Code Signing Certificate for KeyPulse
# Private key stays in Cert:\CurrentUser\My; only the public .cer is tracked.
# Optional -ExportPfx writes to git-ignored ssl-certificate\private\.
# ==============================================================================
param(
    [switch]$ExportPfx,
    [int]$ValidYears = 5
)

$ErrorActionPreference = 'Stop'
$certDir = $PSScriptRoot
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
    Write-Host "[CERT] Exporting offline PFX backup to git-ignored $pfxPath..."
    Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $securePassword | Out-Null
}

Write-Host "[CERT] Exporting public CER to $cerPath..."
Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null

Write-Host "[CERT] Certificate Thumbprint: $($cert.Thumbprint)"
Write-Host "[CERT] Certificate generation completed successfully."
