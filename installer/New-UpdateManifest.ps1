#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory)][string] $Version,
    [string] $PublicKey = (Join-Path $PSScriptRoot 'update-public-key.pem')
)

$ErrorActionPreference = 'Stop'

$setup = Get-Item -LiteralPath $Installer
if ($Version -cnotmatch '\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z' -or
    ([version]$Version).ToString(3) -cne $Version -or $setup.Name -cne "ManabiTime-Setup-$Version.exe" -or
    $setup.Length -le 0 -or $setup.Length -gt 256MB) {
    throw 'Invalid version, filename or size for the release installer.'
}
if (-not $env:UPDATE_SIGNING_KEY) {
    throw 'The UPDATE_SIGNING_KEY secret is required to publish an update.'
}
$publicPem = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $PublicKey).Path)
if ($publicPem -cnotmatch '\A-----BEGIN PUBLIC KEY-----\r?\n[A-Za-z0-9+/=\r\n]+-----END PUBLIC KEY-----\s*\z') {
    throw 'The embedded key must contain only a PEM public key.'
}

$signer = [System.Security.Cryptography.RSA]::Create()
$verifier = [System.Security.Cryptography.RSA]::Create()
try {
    $signer.ImportFromPem($env:UPDATE_SIGNING_KEY)
    $verifier.ImportFromPem($publicPem)
    $manifest = [Text.Encoding]::UTF8.GetBytes((@{
        package = 'ManabiTime-Setup-win-x64'
        version = $Version
        size = $setup.Length
        sha256 = (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash
    } | ConvertTo-Json -Compress))
    $algorithm = [System.Security.Cryptography.HashAlgorithmName]::SHA256
    $padding = [System.Security.Cryptography.RSASignaturePadding]::Pss
    $signature = $signer.SignData($manifest, $algorithm, $padding)
    if ($verifier.KeySize -lt 3072 -or -not $verifier.VerifyData($manifest, $signature, $algorithm, $padding)) {
        throw 'The signing key does not match the embedded public key, or the RSA key is smaller than 3072 bits.'
    }

    $envelope = @{
        manifest = [Convert]::ToBase64String($manifest)
        signature = [Convert]::ToBase64String($signature)
    } | ConvertTo-Json -Compress
    $path = Join-Path $setup.DirectoryName 'manabi-time-update.json'
    [IO.File]::WriteAllText($path, $envelope)
    Get-Item -LiteralPath $path
}
finally {
    $signer.Dispose()
    $verifier.Dispose()
}
