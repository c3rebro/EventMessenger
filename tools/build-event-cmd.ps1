<#
.SYNOPSIS
    Builds the connector src\event_cmd (plain Win32 C++, static CRT) with the MSBuild of a Visual Studio that has the v143 toolset.

.EXAMPLE
    .\tools\build-event-cmd.ps1                    # Release, Win32 and x64
    .\tools\build-event-cmd.ps1 -Platform Win32    # only the 32-bit exe
#>
param(
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',

    [ValidateSet('Win32', 'x64')]
    [string[]] $Platform = @('Win32', 'x64')
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\event_cmd\event_cmd.vcxproj'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'

if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found. Install Visual Studio 2022 with the 'Desktop development with C++' workload."
}

# the project asks for the v143 toolset: use the first installation that has it (VS 2022, or a newer VS with the v143 component)
$msbuild = $null

foreach ($installation in (& $vswhere -all -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath)) {
    $toolset = Join-Path $installation 'MSBuild\Microsoft\VC\v170\Platforms\Win32\PlatformToolsets\v143'
    $candidate = Join-Path $installation 'MSBuild\Current\Bin\MSBuild.exe'

    if ((Test-Path $toolset) -and (Test-Path $candidate)) {
        $msbuild = $candidate
        break
    }
}

if (-not $msbuild) {
    throw "No Visual Studio with the C++ toolset v143 found (Visual Studio 2022, workload 'Desktop development with C++')."
}

foreach ($p in $Platform) {
    Write-Host "Building event_cmd $Configuration|$p ..."
    & $msbuild $project -nologo -verbosity:minimal "-p:Configuration=$Configuration" "-p:Platform=$p"

    if ($LASTEXITCODE -ne 0) {
        throw "MSBuild failed for $Configuration|$p (exit code $LASTEXITCODE)."
    }

    $exe = Join-Path $root "src\event_cmd\bin\$p\$Configuration\event_cmd.exe"
    $item = Get-Item $exe
    Write-Host ("  {0}  {1:N0} bytes  version {2}" -f $exe, $item.Length, $item.VersionInfo.FileVersion)
}
