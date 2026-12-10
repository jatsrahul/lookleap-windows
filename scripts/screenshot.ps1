# Takes a picture of the whole screen (every display) and saves it as a PNG.
# Used by the build workflow to show what the app looked like on the build machine.
#   pwsh scripts/screenshot.ps1 ci-results/launch.png
param([Parameter(Mandatory = $true)][string]$Path)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$target = [System.IO.Path]::GetFullPath($Path, (Get-Location).Path)
$folder = [System.IO.Path]::GetDirectoryName($target)
if (-not (Test-Path -LiteralPath $folder)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }

$bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
$bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
try {
    $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
    $bitmap.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "screenshot: $($bounds.Width)x$($bounds.Height) saved to $target"
}
finally {
    $graphics.Dispose()
    $bitmap.Dispose()
}
