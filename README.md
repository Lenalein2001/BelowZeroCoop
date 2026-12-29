# Below Zero Co-op

[Download the latest launcher for Windows](https://github.com/Lenalein2001/BelowZeroCoop-Releases/releases/latest)

Open the **BelowZeroCoop** EXE from the release. You only need the EXE. The launcher reads the small `.receipt` file automatically.

This is an unofficial co-op launcher for **Subnautica: Below Zero** on Steam for Windows x64. It targets Steam build 20245197 and [BZ Multiplayer 3.0.5](https://subnauticamultiplayer.com/download). You need your own copy of the game. Back up your save before trying the pack.

## Play with friends

1. Close the game and run the launcher on each PC. It installs the supported multiplayer files and co-op mods. The first setup needs an internet connection.
2. If you see **Set up NetBird**, select it and approve the Windows prompt. Wait for **Ready for Steam**.
3. The host chooses **Play Below Zero** and opens a multiplayer world. Guests right-click the host in Steam Friends & Chat and select **Join Game**.

Use **Options → BZ Mods** to adjust the supported rules on the host. Changes sync while you play. Only enable extra plugins from people you trust. Third-party plugins can run code on your PC.

## Updates

Open the launcher or its **Play Below Zero Co-op** shortcut before you join. Version 0.13.0 and later check the latest release here and verify its signature before installing. No GitHub account is required. If the check fails, choose **Check setup** to retry or keep using your existing installation.

Joining directly through Steam skips the startup check. Friends using 0.12.0 or later can still get a newer signed launcher from the host. Choose **Yes** to restart and rejoin, or open the launcher after playing to finish the update.

The release signature is checked by the launcher. Windows may still show an unknown publisher. Only download the first copy from this repository's [releases](https://github.com/Lenalein2001/BelowZeroCoop-Releases/releases).

## Credits

- The launcher gets multiplayer files from [BZ Multiplayer](https://subnauticamultiplayer.com/) and uses [BepInEx](https://github.com/toebeann/BepInEx.SubnauticaZero) and [Nautilus](https://github.com/SubnauticaModding/Nautilus).
- The standard pack includes [Map 1.3.0 by newman55](https://www.nexusmods.com/subnauticabelowzero/mods/15) with its original files unchanged.
- The launcher loads the [Tech Pistol artwork by MrPurple6411](https://github.com/MrPurple6411/My-Subnautica-Mods/tree/d1504763a3631bae73f5031bc50e5c4924532798/TechPistol), based on the original mod by Coticvo. License notices ship with the launcher.

This repository hosts launcher releases. The source archives GitHub creates automatically contain documentation and the update receipt.
