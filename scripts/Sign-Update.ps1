#Requires -Version 7.2
# Writes <installer>.sig: the base64 ECDSA P-256 signature (SHA-256, P1363) of
# "<installer file name>\n<UPPERCASE HEX SHA-256 of the installer>".
# Purge refuses to start an update installer without a valid one.
# The private key comes from the PEM file given in -KeyFile, or else from
# $env:PURGE_UPDATE_SIGNING_KEY (PEM text). Never commit that key.
param(
    [Parameter(Mandatory)] [string] $Installer,
    [string] $KeyFile
)
$ErrorActionPreference = "Stop"
$pem = if ($KeyFile) { Get-Content -LiteralPath $KeyFile -Raw } else { $env:PURGE_UPDATE_SIGNING_KEY }
if ([string]::IsNullOrWhiteSpace($pem)) { throw "No update signing key: pass -KeyFile or set PURGE_UPDATE_SIGNING_KEY" }

$key = [System.Security.Cryptography.ECDsa]::Create()
$key.ImportFromPem($pem)

# The key must be the one whose public half is compiled into the app, or every
# client would reject the update.
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\Services\UpdateSignature.cs") -Raw
$embedded = [regex]::Match($source, '-----BEGIN PUBLIC KEY-----(?s:.*?)-----END PUBLIC KEY-----').Value
if (($embedded -replace '\s', '') -ne ($key.ExportSubjectPublicKeyInfoPem() -replace '\s', '')) {
    throw "Signing key does not match the public key embedded in Services/UpdateSignature.cs"
}

$name = Split-Path $Installer -Leaf
$hash = [System.Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($Installer))
$message = [Text.Encoding]::UTF8.GetBytes("$name`n$([Convert]::ToHexString($hash))")
$sha = [System.Security.Cryptography.HashAlgorithmName]::SHA256
$signature = [Convert]::ToBase64String($key.SignData($message, $sha))
Set-Content -LiteralPath "$Installer.sig" -Value $signature -NoNewline -Encoding ascii
if (!$key.VerifyData($message, [Convert]::FromBase64String($signature), $sha)) { throw "Signature self-check failed" }
Write-Host "  -> Signed $name"
