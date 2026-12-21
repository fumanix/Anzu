#requires -Version 7.2
param([Parameter(Mandatory)][string]$Stage,
      [ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$DevelopmentThumbprint,
      [string]$OutputDir = (Join-Path $PSScriptRoot 'dist'),
      [string]$Compiler = "$PSScriptRoot\..\src\Redbrim.App\bin\tools\inno\ISCC.exe")
$ErrorActionPreference = 'Stop'
$root = Get-Item -LiteralPath $Stage
if (!$root.PSIsContainer) { throw 'Stage must be a directory' }
for ($d=$root; $null -ne $d; $d=$d.Parent) {
    if ($d.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link in staging path: $d" }
}
$folder = $root.FullName
if ($folder -match '[{}"]') { throw 'Unsupported staging path' }
# Treat staging as data only. Never run a script or compiler from the staged payload.
$release = Get-Content -Raw -LiteralPath "$folder\release.json" | ConvertFrom-Json
if ($release.auditOnly -ne $false -or $release.issues.Count) { throw 'Unverified release' }
$version = $release.version
if ($version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$') { throw 'Unexpected version' }
$manifest = Get-Content -Raw -LiteralPath "$folder\manifest.json" | ConvertFrom-Json -AsHashtable
$required = @('README.md','release.json','app\Anzu.exe','app\Anzu.dll',
    'app\Anzu.Core.dll','app\Anzu.Plugins.SystemTools.dll','app\Anzu.Plugins.Translation.dll','app\Anzu.deps.json','app\Anzu.runtimeconfig.json',
    'app\AnzuTray.ico','app\Microsoft.Search.Interop.dll','notices\THIRD-PARTY.md',
    'notices\Flow.Launcher-LICENSE.txt',"notices\sbom-$version.cdx.json",
    'notices\tlbimp-Microsoft.Search.Interop\1.0.0\LICENSE.txt','notices\ToolGood.Words.Pinyin\3.1.0.3\LICENSE')
foreach ($name in $required) {
    if (!$manifest.Contains($name)) { throw "Missing $name" }
}
foreach ($entry in Get-ChildItem -LiteralPath $folder -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link: $entry" }
    if ($entry.PSIsContainer) { continue }
    $rel = [IO.Path]::GetRelativePath($folder,$entry.FullName)
    if ($rel -eq 'manifest.json') { continue }
    if ($rel -notin $required) { throw "Unexpected file: $rel" }
    if ((Get-FileHash -LiteralPath $entry.FullName).Hash -ne $manifest[$rel]) { throw "Hash mismatch: $rel" }
    $manifest.Remove($rel)
}
if ($manifest.Count) { throw 'Manifest contains missing files' }
$compilerPath = (Get-Item -LiteralPath $Compiler).FullName
$out = (New-Item -ItemType Directory -Force -Path $OutputDir).FullName
$base = "Anzu-Setup-$version-x64"
$signOptions = @()
$signScript = Join-Path $PSScriptRoot 'Sign-DevelopmentFile.ps1'
if ($DevelopmentThumbprint) {
    foreach ($appFile in 'Anzu.exe','Anzu.dll','Anzu.Core.dll','Anzu.Plugins.SystemTools.dll','Anzu.Plugins.Translation.dll') {
        & $signScript -Path "$folder\app\$appFile" -Thumbprint $DevelopmentThumbprint -VerifyOnly
    }
    if ($version -like '*-preview.*') { $base += '-dev' }
    # Inno calls the same checked signing step for Setup, temporary copies and Uninstall.
    $command = '$q{0}$q -NoProfile -NonInteractive -File $q{1}$q -Thumbprint {2} -Path $f' -f
        "$PSHOME\pwsh.exe".Replace('$','$$'), $signScript.Replace('$','$$'), $DevelopmentThumbprint
    $signOptions = @('--define=DevelopmentSigning=1',"--signtool=AnzuDev=$command")
} elseif ((Get-AuthenticodeSignature -LiteralPath "$folder\app\Anzu.exe").SignerCertificate.Subject -eq 'CN=Anzu Development Only') {
    throw 'A development stage must use -DevelopmentThumbprint.'
}
$fileVersion = $version.Split('-')[0]
& $compilerPath --quiet --no-ide-signtools @signOptions "--output-dir=$out" "--output-filename=$base" "--define=Stage=$folder" "--define=AppVer=$version" "--define=FileVer=$fileVersion" "$PSScriptRoot\Anzu.iss"
if ($LASTEXITCODE) { throw 'Installer compilation failed' }
$exe = "$out\$base.exe"
if ($DevelopmentThumbprint) {
    & $signScript -Path $exe -Thumbprint $DevelopmentThumbprint -VerifyOnly
}
$hash = (Get-FileHash -LiteralPath $exe).Hash
"$hash  $base.exe" | Set-Content -LiteralPath "$exe.sha256" -Encoding ascii
[pscustomobject]@{ Path=$exe; Bytes=(Get-Item -LiteralPath $exe).Length; SHA256=$hash } | Format-List
