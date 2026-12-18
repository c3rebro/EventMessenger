# Phase 0 spike driver. Usage:  powershell -File spike.ps1 -Step build|register|probe|pipe|cleanup|unregister
# Everything is per-user and reversible (Developer Mode must be on for 'register').
param([Parameter(Mandatory)][ValidateSet('build', 'pack', 'register', 'probe', 'pipe', 'cleanup', 'unregister')][string]$Step)

$ErrorActionPreference = 'Stop'
$root   = $PSScriptRoot
$build  = 'C:\TEMP\em_spike_build'
$layout = Join-Path $build 'layout'
$out    = 'C:\TEMP\em_spike'
$lsm    = 'C:\ProgramData\SimonsVoss\LockSysMgr\config'
$kit    = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.*\x64\makeappx.exe' | Sort-Object FullName | Select-Object -Last 1

switch ($Step) {
    'build' {
        Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory "$layout\Assets" -Force | Out-Null
        dotnet publish "$root\SpikeApp\SpikeApp.csproj" -c Release -o $layout --nologo -v:m
        if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
        Add-Type -AssemblyName System.Drawing
        foreach ($s in 44, 150) {
            $bmp = New-Object System.Drawing.Bitmap $s, $s
            $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::SteelBlue)
            $bmp.Save("$layout\Assets\logo$s.png", [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()
        }
        Copy-Item "$root\Package\AppxManifest.xml" $layout -Force
        Get-ChildItem $layout -Recurse | Select-Object FullName, Length
    }
    'pack' {   # validates the manifest schema; the resulting (unsigned) msix is only for inspection
        & $kit.FullName pack /d $layout /p "$build\spike.msix" /o
    }
    'register' {
        Add-AppxPackage -Register "$layout\AppxManifest.xml"
        Get-AppxPackage EventMessenger.Spike | Format-List Name, PackageFullName, InstallLocation, SignatureKind
    }
    'probe'  { New-Item -ItemType Directory $out -Force | Out-Null; & em_spike.exe probe }
    'pipe'   { & em_spike.exe pipe 60 }
    'cleanup' {
        & em_spike.exe cleanup
        Remove-Item "$lsm\em_spike_connector.exe" -ErrorAction SilentlyContinue
    }
    'unregister' { Get-AppxPackage EventMessenger.Spike | Remove-AppxPackage }
}
