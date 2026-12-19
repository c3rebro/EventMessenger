<#
.SYNOPSIS
    Builds the MSIX package of EventMessenger: connector, self-contained publish, assets, manifest, resources.pri, makeappx (and signtool).

.DESCRIPTION
    Output (under .\artifacts):
      layout-<arch>\                         the package content; Add-AppxPackage -Register layout-<arch>\AppxManifest.xml installs it loose (Developer Mode)
      EventMessenger_<version>_<arch>.msix   the package (unsigned unless a certificate is given; Partner Center signs Store uploads itself)

    The identity values default to a development identity. For a Store upload pass the values from Partner Center
    (Product management > Product identity): -IdentityName, -Publisher (CN=...), -PublisherDisplayName.
    The version comes from <Version> in EventMessenger.App.csproj with ".0" appended (the Store requires the fourth part to be 0).

.EXAMPLE
    .\tools\build-msix.ps1 -LayoutOnly                      # only the folder, for a loose registration
    .\tools\build-msix.ps1                                  # unsigned msix (what is uploaded to the Store)
    .\tools\build-msix.ps1 -CertificateThumbprint <sha1>    # msix signed with a (test) certificate, see new-test-certificate.ps1
    .\tools\build-msix.ps1 -IdentityName 12345Name.EventMessenger -Publisher 'CN=ABCD1234-...' -PublisherDisplayName 'Your name'
#>
param(
    [ValidateSet('x64', 'arm64')]
    [string] $Architecture = 'x64',

    [string] $Version,

    [string] $IdentityName = 'EventMessenger.Dev',
    [string] $Publisher = 'CN=EventMessengerDev',
    [string] $PublisherDisplayName = 'EventMessenger (development build)',

    # stop after the layout folder (no makepri/makeappx)
    [switch] $LayoutOnly,

    # sign the msix with a certificate from the CurrentUser\My store (its subject has to equal -Publisher)
    [string] $CertificateThumbprint,

    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\EventMessenger.App\EventMessenger.App.csproj'
$artifacts = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'artifacts' }
$layout = Join-Path $artifacts "layout-$Architecture"

# ---------------------------------------------------------------- version
if (-not $Version) {
    $declared = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $Version = "$declared.0"
}

if ($Version -notmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw "Version '$Version' is not of the form a.b.c.d."
}

if (-not $Version.EndsWith('.0')) {
    Write-Warning "The Store reserves the fourth part of the version; '$Version' will be rejected there."
}

# ---------------------------------------------------------------- Windows SDK tools
function Find-SdkTool([string] $name) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $found = Get-ChildItem (Join-Path $kits "10.*\x64\$name") -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1

    if (-not $found) {
        throw "$name not found. Install the Windows 10/11 SDK (the 'Windows SDK Signing Tools' and 'MSIX Packaging' parts)."
    }

    return $found.FullName
}

# ---------------------------------------------------------------- 1. connector (x86: LSM starts it, the same file runs on x64 and arm64)
Write-Host "== connector"
& (Join-Path $PSScriptRoot 'build-event-cmd.ps1') -Platform Win32
if ($LASTEXITCODE -ne 0) { throw 'The connector could not be built.' }

# ---------------------------------------------------------------- 2. the program, self-contained: the .NET runtime is not a Store framework package
Write-Host "== publish ($Architecture, self-contained)"
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }

dotnet publish $project -c Release -r "win-$Architecture" --self-contained true -o $layout -nologo -v:minimal -p:DebugType=none -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

if (-not (Test-Path (Join-Path $layout 'Connector\event_cmd.exe'))) {
    throw 'The published program does not contain Connector\event_cmd.exe.'
}

# ---------------------------------------------------------------- 3. assets and manifest
Write-Host "== assets, manifest"
& (Join-Path $PSScriptRoot 'make-store-assets.ps1') -Output (Join-Path $layout 'Assets')

$manifest = Get-Content (Join-Path $root 'package\AppxManifest.template.xml') -Raw -Encoding UTF8
$tokens = @{
    '@IDENTITY_NAME@'           = $IdentityName
    '@PUBLISHER@'               = $Publisher
    '@PUBLISHER_DISPLAY_NAME@'  = $PublisherDisplayName
    '@VERSION@'                 = $Version
    '@ARCHITECTURE@'            = $Architecture
}

foreach ($token in $tokens.Keys) {
    $manifest = $manifest.Replace($token, [System.Security.SecurityElement]::Escape($tokens[$token]))
}

if ($manifest -match '@[A-Z_]+@') {
    throw "The manifest still contains a token: $($Matches[0])"
}

[System.IO.File]::WriteAllText((Join-Path $layout 'AppxManifest.xml'), $manifest, (New-Object System.Text.UTF8Encoding($false)))

if ($LayoutOnly) {
    Write-Host "Layout: $layout"
    Write-Host "Install it loose (Developer Mode):  Add-AppxPackage -Register '$layout\AppxManifest.xml'"
    return
}

# ---------------------------------------------------------------- 4. resources.pri: only the Assets folder is indexed (the satellite folders of the runtime would be taken for languages)
Write-Host "== resources.pri"
$makepri = Find-SdkTool 'makepri.exe'
$work = Join-Path $artifacts "work-$Architecture"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $work 'priroot') | Out-Null
Copy-Item (Join-Path $layout 'Assets') (Join-Path $work 'priroot\Assets') -Recurse

& $makepri createconfig /cf (Join-Path $work 'priconfig.xml') /dq en-US /pv 10.0.0 /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig failed.' }

& $makepri new /pr (Join-Path $work 'priroot') /cf (Join-Path $work 'priconfig.xml') /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri new failed.' }

# ---------------------------------------------------------------- 5. pack (and sign)
Write-Host "== makeappx"
$makeappx = Find-SdkTool 'makeappx.exe'
$msix = Join-Path $artifacts "EventMessenger_${Version}_$Architecture.msix"
if (Test-Path $msix) { Remove-Item $msix -Force }

& $makeappx pack /d $layout /p $msix /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx pack failed.' }

if ($CertificateThumbprint) {
    Write-Host "== signtool"
    & (Find-SdkTool 'signtool.exe') sign /fd SHA256 /sha1 $CertificateThumbprint $msix
    if ($LASTEXITCODE -ne 0) { throw 'signtool failed (does the certificate subject equal -Publisher?).' }
}

Remove-Item $work -Recurse -Force

$item = Get-Item $msix
Write-Host ("Package: {0}  ({1:N1} MB)  identity {2}  {3}" -f $item.FullName, ($item.Length / 1MB), $IdentityName, $Version)
