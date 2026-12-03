param(
    [string]$Configuration = 'Release',
    [string]$GameDir = 'E:\GAME\STEAM\steamapps\common\Library Of Ruina',
    [string]$BaseModAssemblyDir = 'E:\GAME\STEAM\steamapps\workshop\content\1256670\2603522001\Assemblies'
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($PSScriptRoot)
$dist = [IO.Path]::GetFullPath((Join-Path $root 'dist'))
$solution = Join-Path $root 'LoRModLoadingProgress.sln'

function Copy-Artifacts([string[]]$Sources, [string]$Destination) {
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    foreach ($source in $Sources) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "Build artifact was not found: $source"
        }
        Copy-Item -LiteralPath $source -Destination $Destination -Force
    }
}

dotnet build $solution -c $Configuration "-p:GameDir=$GameDir" "-p:BaseModAssemblyDir=$BaseModAssemblyDir"
if ($LASTEXITCODE -ne 0) {
    throw 'Solution build failed.'
}

$rootPrefix = $root.TrimEnd('\') + '\'
if (-not $dist.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clean a dist directory outside the project: $dist"
}
if (Test-Path -LiteralPath $dist) {
    Remove-Item -LiteralPath $dist -Recurse -Force
}

$coreOutput = Join-Path $root "LoRModLoadingProgress.Core\bin\$Configuration\net48"
$doorstopOutput = Join-Path $root "LoRModLoadingProgress.Doorstop\bin\$Configuration\net48"
$bepInExOutput = Join-Path $root "LoRModLoadingProgress.BepInEx\bin\$Configuration\net48"
$overlayOutput = Join-Path $root "LoRModLoadingProgress.Overlay\bin\$Configuration\net48"
$installerOutput = Join-Path $root "LoRModLoadingProgress.Installer\bin\$Configuration\net48"
$standaloneRoot = Join-Path $dist 'Standalone'
$standalonePlugin = Join-Path $standaloneRoot 'LoRModLoadingProgress'
$bepInExPlugin = Join-Path $dist 'BepInEx\LoRModLoadingProgress'
$standaloneDependencies = @(
    '0Harmony.dll',
    'MonoMod.RuntimeDetour.dll',
    'MonoMod.Utils.dll',
    'Mono.Cecil.dll',
    'Mono.Cecil.Mdb.dll',
    'Mono.Cecil.Pdb.dll',
    'Mono.Cecil.Rocks.dll'
)

$commonArtifacts = @(
    (Join-Path $coreOutput 'LoRModLoadingProgress.Core.dll'),
    (Join-Path $overlayOutput 'LoRModLoadingProgress.Overlay.exe'),
    (Join-Path $overlayOutput 'LoRModLoadingProgress.Overlay.exe.config')
)
Copy-Artifacts $commonArtifacts $standalonePlugin
Copy-Artifacts $commonArtifacts $bepInExPlugin
Copy-Artifacts @((Join-Path $doorstopOutput 'LoRModLoadingProgress.Doorstop.dll')) $standalonePlugin
Copy-Artifacts @($standaloneDependencies | ForEach-Object { Join-Path $BaseModAssemblyDir $_ }) $standalonePlugin
Copy-Artifacts @(
    (Join-Path $bepInExOutput 'LoRModLoadingProgress.BepInEx.dll')
) $bepInExPlugin

Copy-Artifacts @(
    (Join-Path $root 'doorstop_config.ini.example')
) $standaloneRoot

foreach ($doorstopFile in @('winhttp.dll', '.doorstop_version')) {
    $source = Join-Path $GameDir $doorstopFile
    if (Test-Path -LiteralPath $source -PathType Leaf) {
        Copy-Item -LiteralPath $source -Destination $standaloneRoot -Force
    }
}

$props = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
$version = [string]$props.Project.PropertyGroup.Version
$packageRoot = Join-Path $dist "Package\LoRModLoadingProgress-$version"
$packagePayload = Join-Path $packageRoot 'Payload'
$packageBepInEx = Join-Path $packagePayload 'BepInEx'
$packageStandalone = Join-Path $packagePayload 'Standalone'
New-Item -ItemType Directory -Path $packageBepInEx, $packageStandalone -Force | Out-Null

Get-ChildItem -LiteralPath $bepInExPlugin -Force | Copy-Item -Destination $packageBepInEx -Recurse -Force
Get-ChildItem -LiteralPath $standaloneRoot -Force | Copy-Item -Destination $packageStandalone -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root 'Package-Install.ps1') -Destination (Join-Path $packageRoot 'Install.ps1')
Copy-Item -LiteralPath (Join-Path $root 'Package-Install.cmd') -Destination (Join-Path $packageRoot 'Install.cmd')
Copy-Item -LiteralPath (Join-Path $root 'Package-README.txt') -Destination (Join-Path $packageRoot 'README.txt')

$zipPath = Join-Path $dist "LoRModLoadingProgress-$version.zip"
Compress-Archive -Path $packageRoot -DestinationPath $zipPath -CompressionLevel Optimal -Force

$payloadZip = Join-Path $dist 'InstallerPayload.zip'
$installerPath = Join-Path $dist "LoRModLoadingProgress-$version-Installer.exe"
$installerBase = Join-Path $installerOutput 'LoRModLoadingProgress.Installer.exe'
if (-not (Test-Path -LiteralPath $installerBase -PathType Leaf)) {
    throw "Installer executable was not found: $installerBase"
}
Compress-Archive -Path (Join-Path $packagePayload '*') -DestinationPath $payloadZip -CompressionLevel Optimal -Force
Copy-Item -LiteralPath $installerBase -Destination $installerPath -Force

$payloadBytes = [IO.File]::ReadAllBytes($payloadZip)
$stream = [IO.File]::Open($installerPath, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::None)
try {
    $stream.Write($payloadBytes, 0, $payloadBytes.Length)
    $magic = [Text.Encoding]::ASCII.GetBytes('LORMLP01')
    $stream.Write($magic, 0, $magic.Length)
    $length = [BitConverter]::GetBytes([int64]$payloadBytes.LongLength)
    $stream.Write($length, 0, $length.Length)
}
finally {
    $stream.Dispose()
    Remove-Item -LiteralPath $payloadZip -Force
}

Write-Host "Build complete: $dist"
Write-Host "Distribution package: $zipPath"
Write-Host "Single-file installer: $installerPath"
