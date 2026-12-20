#requires -Version 7.2
# Create only on explicit request. Never add test certificates to Root or TrustedPublisher.
$ErrorActionPreference = 'Stop'
$name = 'CN=Anzu Development Only'
$existing = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object {
    $_.Subject -eq $name -and $_.Issuer -eq $name -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date)
})
if ($existing.Count -gt 1) { throw 'Multiple development certificates exist. Select a thumbprint explicitly.' }
if ($existing.Count -eq 1) { return $existing[0].Thumbprint }
$params = @{
    Type = 'CodeSigningCert'
    Subject = $name
    CertStoreLocation = 'Cert:\CurrentUser\My'
    Provider = 'Microsoft Software Key Storage Provider'
    KeyAlgorithm = 'RSA'
    KeyLength = 3072
    KeyExportPolicy = 'NonExportable'
    HashAlgorithm = 'SHA256'
    NotAfter = (Get-Date).AddYears(1)
}
(New-SelfSignedCertificate @params).Thumbprint
