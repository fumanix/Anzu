#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidatePattern('^[a-fA-F0-9]{40}$')][string]$Thumbprint,
    [string]$OutputDir = (Join-Path $PSScriptRoot 'dist\development')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$app = "$repo\src\Anzu.App"
$version = ([xml](Get-Content -Raw -LiteralPath "$repo\src\Directory.Build.props")).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$') { throw 'Unexpected version' }
if (!$Thumbprint) { $Thumbprint = & "$PSScriptRoot\New-DevelopmentCertificate.ps1" }
$dir = (New-Item -ItemType Directory -Force -Path $OutputDir).FullName
$stage = Join-Path $dir "Anzu-$version-win-x64"
if ((Test-Path -LiteralPath $stage) -or (Test-Path -Path "$dir\Anzu-Setup-$version-x64*.exe")) {
    throw 'Select a fresh -OutputDir for a new development build.'
}
$publish = Join-Path "$app\bin" ("sign-" + [guid]::NewGuid().ToString('N'))
$dotnet = "$app\bin\tools\sdk\dotnet.exe"
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet.exe -CommandType Application).Source }
& $dotnet publish "$app\Anzu.csproj" -c Release --self-contained false -o $publish -p:UseSharedCompilation=false -v:q
if ($LASTEXITCODE) { throw 'Desktop publish failed' }
foreach ($file in 'Anzu.exe','Anzu.dll','Anzu.Core.dll','Anzu.Plugins.SystemTools.dll','Anzu.Plugins.Translation.dll') {
    & "$PSScriptRoot\Sign-DevelopmentFile.ps1" -Path "$publish\$file" -Thumbprint $Thumbprint
}
& "$PSScriptRoot\Build-Package.ps1" -PublishDir $publish -Version $version -OutputDir $dir
if ($version -notmatch '-preview\.') {
    & "$PSScriptRoot\Build-Update.ps1" -Stage $stage -OutputDir $dir -Thumbprint $Thumbprint -SkipUntrustedKey
}
& "$PSScriptRoot\Build-Installer.ps1" -Stage $stage -OutputDir $dir -DevelopmentThumbprint $Thumbprint
$cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
[IO.File]::WriteAllBytes("$dir\Anzu-Development.cer",$cert.RawData)
Write-Host "Public certificate SHA-256: $($cert.GetCertHashString('SHA256'))"
