<#
.SYNOPSIS
    Creates the image files of the package (tiles, Store logo) - and optionally placeholder images for the Store listing - from the logo.

.DESCRIPTION
    The source is docs\eventmessenger_logo.png (256x256, transparent background). Everything is scaled down with high quality;
    nothing here is final artwork - replace the source image (or the generated files) when the real artwork exists.

.EXAMPLE
    .\tools\make-store-assets.ps1 -Output .\artifacts\layout\Assets
    .\tools\make-store-assets.ps1 -Output $env:TEMP\assets -StoreListing .\store\assets
#>
param(
    [Parameter(Mandatory)]
    [string] $Output,

    [string] $Source,

    # also write the placeholder images that are uploaded in Partner Center (listing), not part of the package
    [string] $StoreListing
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot

# System.Drawing resolves relative paths against the process directory, not against PowerShell's location
foreach ($name in 'Output', 'StoreListing') {
    $value = Get-Variable $name -ValueOnly
    if ($value -and -not [System.IO.Path]::IsPathRooted($value)) {
        Set-Variable $name (Join-Path (Get-Location).Path $value)
    }
}

if (-not $Source) {
    $Source = Join-Path $root 'docs\eventmessenger_logo.png'
}

if (-not (Test-Path $Source)) {
    throw "Logo not found: $Source"
}

function Save-Scaled {
    param([System.Drawing.Image] $Image, [int] $Width, [int] $Height, [string] $Path, [System.Drawing.Color] $Background = [System.Drawing.Color]::Transparent, [double] $Fill = 1.0)

    $bitmap = New-Object System.Drawing.Bitmap $Width, $Height, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)

    try {
        $g.Clear($Background)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        # square logo, centered, using $Fill of the shorter side
        $side = [Math]::Min($Width, $Height) * $Fill
        $x = ($Width - $side) / 2
        $y = ($Height - $side) / 2
        $g.DrawImage($Image, [float]$x, [float]$y, [float]$side, [float]$side)

        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path) | Out-Null
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $g.Dispose()
        $bitmap.Dispose()
    }
}

$image = [System.Drawing.Image]::FromFile((Resolve-Path $Source))

try {
    New-Item -ItemType Directory -Force -Path $Output | Out-Null

    # The logo is black with about 30% opacity and a transparent envelope: it only shows on a light background, and tiles and
    # taskbar icons appear on dark ones as well. So everything of the package gets an opaque white plate.
    $plate = [System.Drawing.Color]::White
    $light = [System.Drawing.Color]::FromArgb(255, 236, 239, 243)

    # the package: file names follow the resource qualifiers that makepri indexes (scale-*, targetsize-*)
    Save-Scaled $image 50 50 (Join-Path $Output 'StoreLogo.png') $plate 0.92
    Save-Scaled $image 100 100 (Join-Path $Output 'StoreLogo.scale-200.png') $plate 0.92

    Save-Scaled $image 150 150 (Join-Path $Output 'Square150x150Logo.png') $plate 0.8
    Save-Scaled $image 300 300 (Join-Path $Output 'Square150x150Logo.scale-200.png') $plate 0.8

    Save-Scaled $image 44 44 (Join-Path $Output 'Square44x44Logo.png') $plate 0.92
    Save-Scaled $image 88 88 (Join-Path $Output 'Square44x44Logo.scale-200.png') $plate 0.92

    foreach ($size in 16, 24, 32, 48, 256) {
        Save-Scaled $image $size $size (Join-Path $Output "Square44x44Logo.targetsize-$size.png") $plate 0.92
        # the variant Windows shows without its own plate behind the icon (taskbar, Start list)
        Save-Scaled $image $size $size (Join-Path $Output "Square44x44Logo.targetsize-${size}_altform-unplated.png") $plate 0.92
    }

    if ($StoreListing) {
        Save-Scaled $image 300 300 (Join-Path $StoreListing 'Logo_300x300.png') $plate 0.92
        Save-Scaled $image 1080 1080 (Join-Path $StoreListing 'BoxArt_1080x1080.png') $light 0.7
        Save-Scaled $image 720 1080 (Join-Path $StoreListing 'Poster_720x1080.png') $light 0.6
    }
}
finally {
    $image.Dispose()
}

Write-Host "Assets written to $Output"
