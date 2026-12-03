param(
    [string]$GameDir,
    [ValidateSet('Auto', 'BepInEx', 'Standalone')]
    [string]$Mode = 'Auto',
    [switch]$NonInteractive
)

$ErrorActionPreference = 'Stop'
$payloadRoot = Join-Path $PSScriptRoot 'Payload'

function Test-GameDirectory([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    return (Test-Path -LiteralPath (Join-Path $Path 'LibraryOfRuina.exe') -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path $Path 'LibraryOfRuina_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)
}

function Add-GameCandidate([Collections.Generic.HashSet[string]]$Candidates, [string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    try {
        $fullPath = [IO.Path]::GetFullPath($Path.Trim().Trim('"'))
        if (Test-GameDirectory $fullPath) { [void]$Candidates.Add($fullPath) }
    }
    catch { }
}

function Find-GameDirectories {
    $candidates = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $steamRoots = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $registryKeys = @(
        'HKCU:\Software\Valve\Steam',
        'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam',
        'HKLM:\SOFTWARE\Valve\Steam'
    )
    foreach ($key in $registryKeys) {
        try {
            $properties = Get-ItemProperty -LiteralPath $key -ErrorAction Stop
            foreach ($property in @('SteamPath', 'InstallPath')) {
                $value = $properties.$property
                if (-not [string]::IsNullOrWhiteSpace($value)) {
                    [void]$steamRoots.Add([IO.Path]::GetFullPath($value))
                }
            }
        }
        catch { }
    }
    $fallbacks = @()
    foreach ($programFiles in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if (-not [string]::IsNullOrWhiteSpace($programFiles)) { $fallbacks += Join-Path $programFiles 'Steam' }
    }
    foreach ($fallback in $fallbacks) {
        if (-not [string]::IsNullOrWhiteSpace($fallback) -and (Test-Path -LiteralPath $fallback -PathType Container)) {
            [void]$steamRoots.Add([IO.Path]::GetFullPath($fallback))
        }
    }

    $libraries = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($steamRoot in $steamRoots) {
        [void]$libraries.Add($steamRoot)
        $vdf = Join-Path $steamRoot 'steamapps\libraryfolders.vdf'
        if (-not (Test-Path -LiteralPath $vdf -PathType Leaf)) { continue }
        foreach ($line in Get-Content -LiteralPath $vdf) {
            if ($line -notmatch '"path"\s*"([^"]+)"') { continue }
            $library = $matches[1].Replace('\\', '\')
            if (Test-Path -LiteralPath $library -PathType Container) {
                [void]$libraries.Add([IO.Path]::GetFullPath($library))
            }
        }
    }
    foreach ($library in $libraries) {
        Add-GameCandidate $candidates (Join-Path $library 'steamapps\common\Library Of Ruina')
    }
    return @($candidates)
}

function Resolve-GameDirectory([string]$RequestedPath) {
    if (-not [string]::IsNullOrWhiteSpace($RequestedPath)) {
        $resolved = [IO.Path]::GetFullPath($RequestedPath.Trim().Trim('"'))
        if (-not (Test-GameDirectory $resolved)) { throw "Library of Ruina was not found at '$resolved'." }
        return $resolved
    }

    $detected = @(Find-GameDirectories)
    if ($detected.Count -eq 1) { return $detected[0] }
    if ($NonInteractive) {
        if ($detected.Count -eq 0) { throw 'Library of Ruina was not detected. Pass its directory through -GameDir.' }
        throw "Multiple Library of Ruina installations were detected. Pass one through -GameDir: $($detected -join '; ')"
    }
    if ($detected.Count -gt 1) {
        Write-Host 'Multiple Library of Ruina installations were detected:'
        for ($i = 0; $i -lt $detected.Count; $i++) { Write-Host "[$($i + 1)] $($detected[$i])" }
        $selection = Read-Host 'Select an installation number, or enter a full game directory'
        if ([int]::TryParse($selection, [ref]$i) -and $i -ge 1 -and $i -le $detected.Count) {
            return $detected[$i - 1]
        }
        $RequestedPath = $selection
    }
    else {
        $RequestedPath = Read-Host 'Library of Ruina was not detected. Enter the full game directory'
    }
    $resolved = [IO.Path]::GetFullPath($RequestedPath.Trim().Trim('"'))
    if (-not (Test-GameDirectory $resolved)) { throw "Library of Ruina was not found at '$resolved'." }
    return $resolved
}

function Get-DoorstopTarget([string]$ConfigPath) {
    if (-not (Test-Path -LiteralPath $ConfigPath -PathType Leaf)) { return $null }
    $content = Get-Content -LiteralPath $ConfigPath -Raw
    if ($content -match '(?m)^\s*target_assembly\s*=\s*([^\r\n#]+)') { return $matches[1].Trim().Trim('"') }
    return $null
}

function Test-BepInExTarget([string]$Target) {
    return $Target -match '^BepInEx[\\/]core[\\/]BepInEx\.Preloader\.dll$'
}

function Test-StandaloneTarget([string]$Target) {
    return $Target -match '^LoRModLoadingProgress[\\/]LoRModLoadingProgress\.Doorstop\.dll$'
}

function Copy-VerifiedFiles([string]$Source, [string]$Destination, [string[]]$Files) {
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    foreach ($file in $Files) {
        $sourcePath = Join-Path $Source $file
        $targetPath = Join-Path $Destination $file
        if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) { throw "Installer payload is incomplete: $sourcePath" }
        Copy-Item -LiteralPath $sourcePath -Destination $targetPath -Force
        if ((Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash -ne
            (Get-FileHash -LiteralPath $targetPath -Algorithm SHA256).Hash) {
            throw "Installed file verification failed: $targetPath"
        }
    }
}

function Backup-BepInExConfig([string]$ConfigPath, [string]$Root) {
    if (-not (Test-Path -LiteralPath $ConfigPath -PathType Leaf)) { return }
    $backup = Join-Path $Root 'doorstop_config.BepInEx.backup.ini'
    if (Test-Path -LiteralPath $backup -PathType Leaf) {
        if ((Get-FileHash -LiteralPath $ConfigPath -Algorithm SHA256).Hash -eq
            (Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash) { return }
        $backup = Join-Path $Root ('doorstop_config.BepInEx.backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.ini')
    }
    Copy-Item -LiteralPath $ConfigPath -Destination $backup
    Write-Host "Backed up BepInEx Doorstop configuration to '$backup'."
}

function Restore-BepInExConfig([string]$ConfigPath, [string]$Root) {
    $backups = Get-ChildItem -LiteralPath $Root -File -Filter 'doorstop_config.BepInEx.backup*.ini' |
        Sort-Object LastWriteTime -Descending
    foreach ($backup in $backups) {
        if (Test-BepInExTarget (Get-DoorstopTarget $backup.FullName)) {
            Copy-Item -LiteralPath $backup.FullName -Destination $ConfigPath -Force
            Write-Host "Restored BepInEx Doorstop configuration from '$($backup.FullName)'."
            return
        }
    }
    throw 'BepInEx is installed but no valid BepInEx Doorstop configuration or backup was found.'
}

if (-not (Test-Path -LiteralPath $payloadRoot -PathType Container)) {
    throw "Installer payload directory was not found: $payloadRoot"
}
$GameDir = Resolve-GameDirectory $GameDir
if (Get-Process -Name 'LibraryOfRuina' -ErrorAction SilentlyContinue) {
    throw 'Library of Ruina is running. Close the game before installing.'
}

$config = Join-Path $GameDir 'doorstop_config.ini'
$target = Get-DoorstopTarget $config
$bepInExInstalled = Test-Path -LiteralPath (Join-Path $GameDir 'BepInEx\core\BepInEx.dll') -PathType Leaf
if ($Mode -eq 'Auto') {
    if (Test-BepInExTarget $target) { $Mode = 'BepInEx' }
    elseif (Test-StandaloneTarget $target) { $Mode = 'Standalone' }
    elseif (-not [string]::IsNullOrWhiteSpace($target)) { throw "Unsupported Doorstop entrypoint: $target" }
    else { $Mode = 'Standalone' }
}

if ($Mode -eq 'BepInEx') {
    if (-not $bepInExInstalled) { throw "BepInEx was not found under '$GameDir'." }
    if (-not (Test-BepInExTarget $target)) {
        if (-not [string]::IsNullOrWhiteSpace($target) -and -not (Test-StandaloneTarget $target)) {
            throw "Cannot activate BepInEx from the current Doorstop entrypoint: $target"
        }
        Restore-BepInExConfig $config $GameDir
    }
    $files = @(
        'LoRModLoadingProgress.Core.dll',
        'LoRModLoadingProgress.BepInEx.dll',
        'LoRModLoadingProgress.Overlay.exe',
        'LoRModLoadingProgress.Overlay.exe.config'
    )
    Copy-VerifiedFiles (Join-Path $payloadRoot 'BepInEx') `
        (Join-Path $GameDir 'BepInEx\plugins\LoRModLoadingProgress') $files
}
else {
    if (-not [string]::IsNullOrWhiteSpace($target) -and
        -not (Test-BepInExTarget $target) -and -not (Test-StandaloneTarget $target)) {
        throw "Cannot overwrite an unsupported Doorstop entrypoint: $target"
    }
    if (Test-BepInExTarget $target) { Backup-BepInExConfig $config $GameDir }

    $standaloneRoot = Join-Path $payloadRoot 'Standalone'
    $standaloneFiles = @(
        'LoRModLoadingProgress.Core.dll',
        'LoRModLoadingProgress.Doorstop.dll',
        'LoRModLoadingProgress.Overlay.exe',
        'LoRModLoadingProgress.Overlay.exe.config',
        '0Harmony.dll',
        'MonoMod.RuntimeDetour.dll',
        'MonoMod.Utils.dll',
        'Mono.Cecil.dll',
        'Mono.Cecil.Mdb.dll',
        'Mono.Cecil.Pdb.dll',
        'Mono.Cecil.Rocks.dll'
    )
    Copy-VerifiedFiles (Join-Path $standaloneRoot 'LoRModLoadingProgress') `
        (Join-Path $GameDir 'LoRModLoadingProgress') $standaloneFiles

    $proxy = Join-Path $GameDir 'winhttp.dll'
    if (-not (Test-Path -LiteralPath $proxy -PathType Leaf)) {
        $bundledProxy = Join-Path $standaloneRoot 'winhttp.dll'
        if (-not (Test-Path -LiteralPath $bundledProxy -PathType Leaf)) {
            throw 'Unity Doorstop winhttp.dll was not found in the game or installer payload.'
        }
        Copy-Item -LiteralPath $bundledProxy -Destination $proxy
    }
    Copy-Item -LiteralPath (Join-Path $standaloneRoot 'doorstop_config.ini.example') -Destination $config -Force
    $versionMarker = Join-Path $standaloneRoot '.doorstop_version'
    if (Test-Path -LiteralPath $versionMarker -PathType Leaf) {
        Copy-Item -LiteralPath $versionMarker -Destination (Join-Path $GameDir '.doorstop_version') -Force
    }
}

Write-Host "Installed LoRModLoadingProgress in $Mode mode."
Write-Host "Game directory: $GameDir"
