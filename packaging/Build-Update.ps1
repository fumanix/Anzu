#requires -Version 7.2
using namespace System.Security.Cryptography
using namespace System.Security.Cryptography.X509Certificates
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][string]$OutputDir,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$Thumbprint,
    [switch]$SkipUntrustedKey
)
$ErrorActionPreference = 'Stop'
$Stage = (Resolve-Path -LiteralPath $Stage).Path
$release = Get-Content -LiteralPath "$Stage\release.json" -Raw | ConvertFrom-Json
$version = $release.version
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $release.auditOnly -or $release.issues.Count) {
    throw 'An audited stable release is required.'
}
$dir = (Resolve-Path -LiteralPath $OutputDir).Path
$name = "Anzu-Update-$version-x64.zip"
$path = Join-Path $dir $name
if ((Test-Path -LiteralPath $path) -or (Test-Path -LiteralPath "$path.sha256")) { throw 'Update already exists.' }
$cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
$spki = [Convert]::ToBase64String($cert.PublicKey.ExportSubjectPublicKeyInfo())
$verifier = Get-Content -Raw -LiteralPath "$PSScriptRoot\..\src\Anzu.App\UpdatePayload.cs"
if (!$verifier.Contains('private const string PublicKey = "' + $spki + '";')) {
    if ($SkipUntrustedKey) {
        Write-Warning 'Skipping update ZIP because this local development key is not trusted by the app.'
        return
    }
    throw 'This signing key is not trusted by UpdatePayload.'
}

$hashes = Get-Content -LiteralPath "$Stage\manifest.json" -Raw | ConvertFrom-Json -AsHashtable
$files = [ordered]@{}
$manifest = "Anzu-Update-x64 $version`n"
$total = 0
foreach ($file in 'Anzu.exe','Anzu.dll','Anzu.Core.dll','Anzu.runtimeconfig.json',
                  'Anzu.deps.json','Microsoft.Search.Interop.dll','AnzuTray.ico',
                  'plugins/Anzu.Plugins.SystemTools.dll','plugins/Anzu.Plugins.Translation.dll') {
    $relative = 'app\' + $file.Replace('/','\')
    $bytes = [IO.File]::ReadAllBytes("$Stage\$relative")
    $total += $bytes.Length
    $hash = [Convert]::ToHexString([SHA256]::HashData($bytes))
    if (!$bytes.Length -or $total -gt 32MB -or $hashes[$relative] -ne $hash) { throw "Invalid staged file: $file" }
    $files[$file] = $bytes
    $manifest += "$hash  $file`n"
}
$files['manifest.txt'] = [Text.Encoding]::UTF8.GetBytes($manifest)
$key = [RSACertificateExtensions]::GetRSAPrivateKey($cert)
try {
    $files['manifest.sig'] = $key.SignData($files['manifest.txt'], [HashAlgorithmName]::SHA256, [RSASignaturePadding]::Pkcs1)
} finally { $key.Dispose() }

$buffer = [IO.MemoryStream]::new()
try {
    $archive = [IO.Compression.ZipArchive]::new($buffer, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            $stream = $archive.CreateEntry($entry.Key).Open()
            try { $stream.Write($entry.Value, 0, $entry.Value.Length) } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    if ($buffer.Length -gt 8MB) { throw 'Update exceeds client download limit.' }
    $output = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
    try { $buffer.WriteTo($output) } finally { $output.Dispose() }
} finally { $buffer.Dispose() }
$hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
"$hash  $name" | Set-Content -LiteralPath "$path.sha256" -Encoding ascii
@{archive=$path;sha256=$hash} | ConvertTo-Json -Compress
