# Library of Ruina Mod Loading Progress

This project observes the game's original synchronous mod loader without replacing its control flow. Harmony patches publish detailed configuration, artwork, skin, assembly, and initializer stages through a named pipe. A compact, draggable, topmost hint window remains responsive while the Unity main thread loads mods.

## Build

```powershell
.\Build.ps1
```

All four projects are built once through `LoRModLoadingProgress.sln`; the script then creates clean BepInEx and standalone packages under `dist`. It also produces a distributable `LoRModLoadingProgress-<version>.zip` with both payloads and an environment-aware installer.

After extracting the distribution package, run `Install.cmd` or use `Install.ps1`. The installer locates Steam libraries automatically, detects the active Doorstop environment, and accepts `-GameDir` and `-Mode` when an explicit installation is required.

The default paths in `Directory.Build.props` target the local Library of Ruina and BaseMod installations. Override `GameDir` or `BaseModAssemblyDir` as MSBuild properties when building elsewhere.

## Test with an existing BepInEx installation

```powershell
.\Install-BepInEx.ps1
```

The BepInEx assembly is only an early-start adapter. Progress collection is implemented in `LoRModLoadingProgress.Core.dll`; the visual UI runs in `LoRModLoadingProgress.Overlay.exe`.

## Standalone installation

The standalone package requires Unity Doorstop's native `winhttp.dll`. It must not overwrite an existing BepInEx Doorstop configuration.

```powershell
.\Install-Standalone.ps1 -DoorstopProxyPath 'C:\path\to\winhttp.dll'
```

If BepInEx is already installed, use the BepInEx adapter instead so both systems share one Doorstop entrypoint.
