#requires -Version 7.2
using namespace System.Security.Cryptography.Pkcs
using namespace System.Security.Cryptography.X509Certificates
param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$Thumbprint,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$file = Get-Item -LiteralPath $Path -Force
if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Not a regular file: $Path" }
$name = 'CN=Anzu Development Only'
if (!$VerifyOnly) {
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
    if (!$cert.HasPrivateKey -or $cert.Subject -ne $name -or $cert.Issuer -ne $name -or $cert.NotAfter -le (Get-Date)) {
        throw 'A current Anzu development certificate is required.'
    }
    $tool = "$PSScriptRoot\..\src\Redbrim.App\bin\tools\sign\signtool.exe"
    if (!(Test-Path -LiteralPath $tool)) { $tool = (Get-Command signtool.exe -CommandType Application).Source }
    $sdk = Get-AuthenticodeSignature -LiteralPath $tool
    if ($sdk.Status -ne 'Valid' -or $sdk.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw 'Use a Microsoft-signed Windows SDK SignTool.'
    }
    # /sha1 selects the certificate by its Windows store identifier. File and timestamp use SHA-256.
    & $tool sign /q /sha1 $Thumbprint /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $file.FullName
    if ($LASTEXITCODE -ne 0) { throw "Signing or timestamping failed: $Path" }
}
# Hold the file read-only through the Windows file digest and CMS checks.
$stream = [IO.File]::OpenRead($file.FullName)
try {
    $sig = Get-AuthenticodeSignature -LiteralPath $file.FullName
    # A pinned development certificate may have exactly CERT_E_UNTRUSTEDROOT.
    # Do not accept general UnknownError, HashMismatch or any other trust error.
    $untrusted = $sig.Status -eq 'UnknownError' -and
        $sig.StatusMessage -eq [ComponentModel.Win32Exception]::new(0x800B0109).Message
    if (($sig.Status -ne 'Valid' -and !$untrusted) -or $sig.SignatureType -ne 'Authenticode' -or
        $sig.SignerCertificate.Thumbprint -ne $Thumbprint -or $sig.SignerCertificate.Subject -ne $name -or
        $sig.SignerCertificate.Issuer -ne $name -or !$sig.TimeStamperCertificate) {
        throw "Development signature rejected: $Path ($($sig.Status))"
    }
    $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
    $dir = $pe.PEHeaders.PEHeader.CertificateTableDirectory
    if ($dir.Size -le 8 -or $dir.Size -gt 1MB -or $dir.RelativeVirtualAddress+$dir.Size -ne $stream.Length) {
        throw "Unexpected PE certificate table: $Path"
    }
    $stream.Position = $dir.RelativeVirtualAddress + 8
    $der = [byte[]]::new($dir.Size-8)
    if ($stream.Read($der,0,$der.Length) -ne $der.Length) { throw 'Incomplete PE signature' }
    $cms = [SignedCms]::new()
    $cms.Decode($der)
    $cms.CheckSignature($true)
    $signer = $cms.SignerInfos[0]
    $sha256 = '2.16.840.1.101.3.4.2.1'
    if ($cms.SignerInfos.Count -ne 1 -or $signer.Certificate.Thumbprint -ne $Thumbprint -or
        $signer.DigestAlgorithm.Value -ne $sha256) { throw 'Unexpected CMS signer or hash algorithm' }
    $attr = @($signer.UnsignedAttributes | Where-Object { $_.Oid.Value -eq '1.3.6.1.4.1.311.3.3.1' })
    if ($attr.Count -ne 1) { throw 'Missing or ambiguous RFC 3161 timestamp' }
    $data = $attr[0].Values[0].RawData
    $token = $tsa = $null
    $read = 0
    if (![Rfc3161TimestampToken]::TryDecode([ReadOnlyMemory[byte]]::new($data),[ref]$token,[ref]$read) -or
        $read -ne $data.Length -or $token.TokenInfo.HashAlgorithmId.Value -ne $sha256 -or
        !$token.VerifySignatureForSignerInfo($signer,[ref]$tsa,$null) -or
        $tsa.Thumbprint -ne $sig.TimeStamperCertificate.Thumbprint) { throw 'Invalid RFC 3161 timestamp' }
    $at = $token.TokenInfo.Timestamp.LocalDateTime
    $chain = [X509Chain]::new()
    $chain.ChainPolicy.VerificationTime = $at
    $chain.ChainPolicy.ExtraStore.AddRange($token.AsSignedCms().Certificates)
    # Development builds verify the TSA chain offline, without querying revocation servers.
    $chain.ChainPolicy.RevocationMode = 'NoCheck'
    $chain.ChainPolicy.DisableCertificateDownloads = $true
    if (!$chain.Build($tsa) -or $at -lt $signer.Certificate.NotBefore -or $at -gt $signer.Certificate.NotAfter) {
        throw 'Untrusted timestamp authority or signing time outside certificate validity'
    }
    Write-Host "Verified dev signature + timestamp: $($file.Name) ($($token.TokenInfo.Timestamp.ToString('u')))"
} finally {
    if ($chain) { $chain.Dispose() }
    if ($pe) { $pe.Dispose() }
    $stream.Dispose()
}
