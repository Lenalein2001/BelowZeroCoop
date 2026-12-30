# Building Below Zero Co-op

The `pack` directory preserves the release layout, including the player guide embedded in the launcher. Work on a copy of the game or use a separate development machine. Keep your saves and personal settings out of the checkout.

## Windows prerequisites

- Windows x64, Windows PowerShell 5.1, a recent .NET SDK and the .NET Framework 4.7.2 Developer Pack.
- A legitimate Steam installation of Below Zero, build 20245197, and [BZ Multiplayer 3.0.5](https://subnauticamultiplayer.com/download). The default multiplayer folder is `%APPDATA%\.botbenson\Subnautica Below Zero\Game`.
- [Tobey's BepInEx pack 1.10.2](https://github.com/toebeann/BepInEx.SubnauticaZero/releases/tag/v5.4.23-pack.1.10.2), [Nautilus BZ pre.57](https://github.com/SubnauticaModding/Nautilus/releases/tag/1.0.0-pre.57) and [Map 1.3.0](https://www.nexusmods.com/subnauticabelowzero/mods/15) under `BepInEx` or the parked `BepInEx.solo` directory. Keep Map's original files unchanged.
- The SDK restores the test project’s NuGet package on its first build.

## Compile and test

In Windows PowerShell at the repository root, set the game path to your Steam library.

```powershell
$game = 'D:\SteamLibrary\steamapps\common\SubnauticaZero'
.\Build.ps1 -GameDir $game -Test
```

Pass `-MpDir` if the multiplayer installation is elsewhere. The build compiles both plugins, shared gameplay code, the managed bridge, readouts, sync helper, launcher adapter, portable launcher and integration tests. Outputs go to `pack\src\bin`, `pack\tests\bin` and a fresh folder under `%TEMP%\BelowZeroCoop`. Set `-ScratchRoot` to choose another folder.

The `-Test` switch runs 16 groups of offline checks, including settings, Steam session logic, crafting, storage and equipment. These tests run without opening the game or joining anyone. To run just one group after building, use the test runner directly.

```powershell
.\pack\tests\Test.ps1 -GameDir $game -ScratchRoot "$env:TEMP\BelowZeroCoop\Tests" -Checks steam
```

The wider suite includes optional Mono tests using Python 3, asset inspection with UnityPy and original art generation with Blender. Some fixtures use additional locally installed plugins, publisher downloads or historical private release archives. `pack\Package.ps1` is the maintainer's release workflow. It requires these fixtures and the publisher's Windows key. The public build uses the same launcher sources and skips only the signing step. An unsigned build is for inspection and testing. It cannot replace a trusted release.

## Checking updates

The [release workflow](pack/launcher/UPDATES.md) describes the signed launcher and startup receipt. A local source build uses `-CompileOnly` and cannot publish or activate updates. Maintainer tests exercise download verification, interrupted upgrades, offline startup, rejoining and the active shortcut. The public release contains one Windows EXE. Keep personal profiles, private artwork and test worlds out of it.

## Sending changes

Keep each change focused. Include a regression test for behavior changes. For multiplayer features, describe what the host validates and how a guest receives the result. Say which checks you ran and distinguish local tests from a real two-PC session.

Never commit game files, third-party binaries, access tokens, private keys, saves or raw logs. For an issue, include the game, launcher and BZ MP versions, whether you hosted or joined, and a short set of steps. Remove account IDs, network addresses, invite codes and credentials before sharing any log lines.
