<#
.SYNOPSIS
    Creates a self-signed code-signing certificate for TEST packages (CN=EventMessengerDev, the default publisher of build-msix.ps1).

.DESCRIPTION
    Store uploads are not signed by you (Partner Center signs them). This certificate is only for installing a signed .msix on a
    test machine. Windows trusts it only after it was imported into "Trusted People" of the local machine, which needs an
    administrator: the command is printed at the end. Remove it again when the test is over.
#>
param(
    [string] $Subject = 'CN=EventMessengerDev',
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$out = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'artifacts' }
New-Item -ItemType Directory -Force -Path $out | Out-Null

$certificate = New-SelfSignedCertificate -Type Custom -Subject $Subject -KeyUsage DigitalSignature -FriendlyName 'EventMessenger development' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(2) `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')

$cer = Join-Path $out 'EventMessengerDev.cer'
Export-Certificate -Cert $certificate -FilePath $cer | Out-Null

Write-Host "Certificate created in Cert:\CurrentUser\My"
Write-Host "  Subject:    $($certificate.Subject)"
Write-Host "  Thumbprint: $($certificate.Thumbprint)"
Write-Host "  Public part: $cer"
Write-Host ""
Write-Host "Sign a package:      .\tools\build-msix.ps1 -CertificateThumbprint $($certificate.Thumbprint)"
Write-Host "Trust it (elevated): Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
Write-Host "Remove it later:     Remove-Item Cert:\CurrentUser\My\$($certificate.Thumbprint); (and in an elevated shell) Remove-Item Cert:\LocalMachine\TrustedPeople\$($certificate.Thumbprint)"
