param(
    [string]$GameDir = 'E:\GAME\STEAM\steamapps\common\Library Of Ruina',
    [string]$DoorstopProxyPath
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'dist\Standalone'
$config = Join-Path $GameDir 'doorstop_config.ini'
$proxy = Join-Path $GameDir 'winhttp.dll'
$bundledProxy = Join-Path $source 'winhttp.dll'

if (-not (Test-Path -LiteralPath $source)) {
    throw 'Build output was not found. Run .\Build.ps1 first.'
}
if (Get-Process -Name 'LibraryOfRuina' -ErrorAction SilentlyContinue) {
    throw 'Library of Ruina is running. Close the game before installing.'
}
$requiredFiles = @(
    'LoRModLoadingProgress\0Harmony.dll',
    'LoRModLoadingProgress\MonoMod.RuntimeDetour.dll',
    'LoRModLoadingProgress\MonoMod.Utils.dll',
    'LoRModLoadingProgress\Mono.Cecil.dll',
    'LoRModLoadingProgress\Mono.Cecil.Mdb.dll',
    'LoRModLoadingProgress\Mono.Cecil.Pdb.dll',
    'LoRModLoadingProgress\Mono.Cecil.Rocks.dll',
    'LoRModLoadingProgress\LoRModLoadingProgress.Core.dll',
    'LoRModLoadingProgress\LoRModLoadingProgress.Doorstop.dll',
    'LoRModLoadingProgress\LoRModLoadingProgress.Overlay.exe',
    'LoRModLoadingProgress\LoRModLoadingProgress.Overlay.exe.config',
    'doorstop_config.ini.example'
)
foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)) {
        throw "Standalone artifact was not found: $file. Run .\Build.ps1 first."
    }
}
if (Test-Path -LiteralPath $config) {
    $current = Get-Content -LiteralPath $config -Raw
    if ($current -match 'BepInEx[\\/]core[\\/]BepInEx\.Preloader\.dll') {
        throw 'This game currently uses BepInEx through Doorstop. Use Install-BepInEx.ps1 to avoid replacing its entrypoint.'
    }
    if ($current -notmatch 'LoRModLoadingProgress[\\/]LoRModLoadingProgress\.Doorstop\.dll') {
        throw "A different Doorstop configuration was found at '$config'. It was not overwritten."
    }
}
if (-not (Test-Path -LiteralPath $proxy)) {
    if (-not [string]::IsNullOrWhiteSpace($DoorstopProxyPath) -and (Test-Path -LiteralPath $DoorstopProxyPath)) {
        Copy-Item -LiteralPath $DoorstopProxyPath -Destination $proxy
    }
    elseif (Test-Path -LiteralPath $bundledProxy) {
        Copy-Item -LiteralPath $bundledProxy -Destination $proxy
    }
    else {
        throw 'A Unity Doorstop winhttp.dll is required. Rebuild beside an existing Doorstop installation or pass its path through -DoorstopProxyPath.'
    }
}

$pluginSource = Join-Path $source 'LoRModLoadingProgress'
$pluginTarget = Join-Path $GameDir 'LoRModLoadingProgress'
New-Item -ItemType Directory -Path $pluginTarget -Force | Out-Null
Get-ChildItem -LiteralPath $pluginSource -File | Copy-Item -Destination $pluginTarget -Force
Copy-Item -LiteralPath (Join-Path $source 'doorstop_config.ini.example') -Destination $config -Force
if (Test-Path -LiteralPath (Join-Path $source '.doorstop_version')) {
    Copy-Item -LiteralPath (Join-Path $source '.doorstop_version') -Destination (Join-Path $GameDir '.doorstop_version') -Force
}
Write-Host "Installed standalone loader to $GameDir"
