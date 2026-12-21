#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)*)?$')][string]$Version,
    [string]$OutputDir = (Join-Path $PSScriptRoot 'dist'),
    [switch]$AuditOnly
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$source = (Get-Item -LiteralPath $PublishDir).FullName
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
if (($destination + '\').StartsWith($source.TrimEnd('\') + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Output must be outside publish directory.' }
$label = "Anzu-$Version-win-x64"
if ($AuditOnly) { $label += '-AUDIT-ONLY' }
$stage = Join-Path $destination $label
$zip = "$stage.zip"
if ((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $zip)) { throw 'Select a fresh output directory or version.' }
foreach ($name in 'Anzu.exe','Anzu.dll','Anzu.deps.json','Anzu.runtimeconfig.json') {
    if (!(Test-Path -LiteralPath "$source\$name" -PathType Leaf)) { throw "Missing $name" }
}
$exe = [IO.File]::ReadAllBytes("$source\Anzu.exe")
if ([BitConverter]::ToUInt16($exe, [BitConverter]::ToInt32($exe,60)+4) -ne 0x8664) { throw 'Requires x64 apphost.' }
$runtime = Get-Content -Raw -LiteralPath "$source\Anzu.runtimeconfig.json" | ConvertFrom-Json
if (!($runtime.runtimeOptions.frameworks | Where-Object { $_.name -eq 'Microsoft.WindowsDesktop.App' -and $_.version -like '10.0.*' })) { throw 'Requires framework-dependent .NET 10 desktop publish.' }
$assets = Get-Content -Raw -LiteralPath "$repo\src\Redbrim.App\obj\project.assets.json" | ConvertFrom-Json -AsHashtable
$deps = Get-Content -Raw -LiteralPath "$source\Anzu.deps.json" | ConvertFrom-Json -AsHashtable
if (!$deps.libraries.Contains("Anzu/$Version")) { throw 'Version mismatch in Anzu.deps.json' }
$flow = Get-Content -Raw -LiteralPath "$repo\vendor\Flow.Launcher\source.json" | ConvertFrom-Json
$notices = "$stage\notices"
New-Item -ItemType Directory -Path "$stage\app\plugins",$notices -Force | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot\README.md" -Destination $stage
Copy-Item -LiteralPath "$repo\vendor\Flow.Launcher\LICENSE" -Destination "$notices\Flow.Launcher-LICENSE.txt"
Copy-Item -LiteralPath "$repo\notices\THIRD-PARTY.md" -Destination $notices
# Only runtime files that belong to the desktop application enter the package.
$plugins = @('Anzu.Plugins.SystemTools.dll','Anzu.Plugins.Translation.dll')
$appFiles = @('Anzu.exe','Anzu.dll','Anzu.Core.dll','Anzu.runtimeconfig.json',
              'Anzu.deps.json','Microsoft.Search.Interop.dll','AnzuTray.ico')
foreach ($name in $appFiles + $plugins) {
    $inputFile = Get-Item -LiteralPath "$source\$name"
    if ($inputFile.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link: $name" }
    $target = if ($name -in $plugins) { "$stage\app\plugins" } else { "$stage\app" }
    [IO.File]::Copy($inputFile.FullName,"$target\$name")
}
$missing = [Collections.Generic.List[string]]::new()
function Copy-Notices($key,$cache,$licenseFile) {
    $folder = "$notices\$key"
    $found = $false
    foreach ($root in $cache,"$repo\notices\licenses\$key") {
        if (!$root -or !(Test-Path -LiteralPath $root)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $root -File -Recurse) {
            $relative = [IO.Path]::GetRelativePath($root,$file.FullName)
            $isLicense = ($relative.Replace('\','/') -eq $licenseFile -or $file.Name -match '^(license|licence|copying)([._-].*)?$')
            if (!$isLicense -and $file.Name -notmatch '^(notice|third[-_ ]?party|copyright)') { continue }
            if ($file.Extension -notin '','.txt','.md','.rtf','.html','.htm','.pdf' -or !$file.Length) { continue }
            $target = "$folder\$relative"
            [IO.Directory]::CreateDirectory((Split-Path $target)) | Out-Null
            if (!(Test-Path -LiteralPath $target)) { [IO.File]::Copy($file.FullName,$target) }
            if ($isLicense) { $found = $true }
        }
    }
    if (!$found) { $missing.Add("$key : missing license text") }
}
$components = foreach ($key in $deps.libraries.Keys | Sort-Object) {
    $name,$ver = $key.Split('/')
    $lib = $deps.libraries[$key]
    $component = [ordered]@{type='library';name=$name;version=$ver}
    if ($lib.type -eq 'package' -or $name.StartsWith('runtimepack.')) {
        $pkg = $name -replace '^runtimepack\.',''
        $asset = $assets.libraries["$pkg/$ver"]
        if (!$asset -and $lib.type -eq 'package') { $missing.Add("$key : absent in project.assets.json") }
        if ($lib.sha512 -and $asset.sha512 -and $lib.sha512 -ne "sha512-$($asset.sha512)") { $missing.Add("$key : dependency hash mismatch") }
        $component.purl = "pkg:nuget/$pkg@$ver"
        $cache = $null
        foreach ($root in $assets.packageFolders.Keys) {
            $candidate = Join-Path $root "$pkg/$ver"
            if (Test-Path -LiteralPath $candidate) { $cache = $candidate; break }
        }
        $licenseFile = ''
        if ($cache -and (Test-Path -LiteralPath "$cache\$pkg.nuspec")) {
            [xml]$spec = Get-Content -LiteralPath "$cache\$pkg.nuspec" -Raw
            $meta = $spec.package.metadata
            $license = $meta.license
            if ($license.type -eq 'file') { $licenseFile = $license.InnerText }
            if ($license.type -eq 'expression') { $component.licenses = @(@{expression=$license.InnerText}) }
            if ($meta.copyright) { $component.copyright = [string]$meta.copyright }
        }
        Copy-Notices $key $cache $licenseFile
    } elseif ($name -like 'Flow.Launcher*') {
        $component.licenses = @(@{license=@{id='MIT'}})
        $component.properties = @(@{name='upstream:commit';value=$flow.commit})
    } elseif ($name -eq 'Anzu') { continue }
    elseif ($name -notin 'Anzu.Core','Anzu.Plugins.SystemTools','Anzu.Plugins.Translation') { $missing.Add("$key : unknown component") }
    $component
}
# The app embeds a reduced table generated from ToolGood instead of its runtime assembly.
Copy-Notices 'ToolGood.Words.Pinyin/3.1.0.3' $null ''
$components += @{type='data';name='ToolGood.Words.Pinyin';version='3.1.0.3';licenses=@(@{expression='MIT'})}
foreach ($font in Get-ChildItem -LiteralPath "$stage\app" -Recurse -File -Include '*.ttf','*.otf') {
    $components += @{type='file';name=$font.Name}
    Copy-Notices $font.Name $null ''
}
[ordered]@{
    bomFormat='CycloneDX';specVersion='1.5';version=1
    metadata=@{component=@{type='application';name='Anzu';version=$Version}}
    components=@($components)
} | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$notices\sbom-$Version.cdx.json" -Encoding utf8
[ordered]@{version=$Version;upstream=$flow.tag;commit=$flow.commit;auditOnly=[bool]$AuditOnly;issues=$missing.ToArray()} |
    ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$stage\release.json" -Encoding utf8
if ($missing.Count -and !$AuditOnly) { throw "$($missing.Count) unresolved issues. No ZIP. See $stage\release.json" }
$manifest = [ordered]@{}
foreach ($item in Get-ChildItem -LiteralPath $stage -File -Recurse -Force) {
    $manifest[[IO.Path]::GetRelativePath($stage,$item.FullName)] = (Get-FileHash -Algorithm SHA256 -LiteralPath $item.FullName).Hash
}
$manifest | ConvertTo-Json | Set-Content -LiteralPath "$stage\manifest.json" -Encoding utf8
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip)
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
"$hash  $label.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
@{archive=$zip;sha256=$hash;issues=$missing.Count;components=$components.Count;auditOnly=[bool]$AuditOnly} | ConvertTo-Json -Compress
