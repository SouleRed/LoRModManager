param(
    [string]$GameDir = 'E:\GAME\STEAM\steamapps\common\Library Of Ruina'
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'dist\BepInEx\LoRModLoadingProgress'
$target = Join-Path $GameDir 'BepInEx\plugins\LoRModLoadingProgress'
$files = @(
    'LoRModLoadingProgress.Core.dll',
    'LoRModLoadingProgress.BepInEx.dll',
    'LoRModLoadingProgress.Overlay.exe',
    'LoRModLoadingProgress.Overlay.exe.config'
)

if (Get-Process -Name 'LibraryOfRuina' -ErrorAction SilentlyContinue) {
    throw 'Library of Ruina is running. Close the game before installing.'
}
if (-not (Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\core\BepInEx.dll') -PathType Leaf)) {
    throw "BepInEx was not found under '$GameDir'."
}
foreach ($file in $files) {
    if (-not (Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)) {
        throw "Build artifact was not found: $file. Run .\Build.ps1 first."
    }
}

New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($file in $files) {
    Copy-Item -LiteralPath (Join-Path $source $file) -Destination $target -Force
}
Write-Host "Installed to $target"
