# Below Zero Co-op

Play **Subnautica: Below Zero** with friends on Steam for Windows. The same launcher sets up BZ Multiplayer and the co-op pack for the host and every guest.

[**Download BelowZeroCoop-0.14.0.exe**](https://github.com/Lenalein2001/BelowZeroCoop/releases/download/v0.14.0/BelowZeroCoop-0.14.0.exe) · [Release notes](https://github.com/Lenalein2001/BelowZeroCoop/releases/tag/v0.14.0) · [Player guide](pack/README.md) · [Build from source](CONTRIBUTING.md) · [Report a problem](https://github.com/Lenalein2001/BelowZeroCoop/issues)

## Play together

1. Close the game and open the launcher on each PC. The first run downloads BZ Multiplayer 3.0.5 and its dependencies. If you see **Set up NetBird**, select it and approve the Windows prompt.
2. Choose **Play multiplayer**. On the game’s Multiplayer menu, the host selects **Host a world** and opens a new or saved world.
3. Guests choose the host under **Steam friends**, or select **Join Game** in Steam. **Join by code** is also available. Review a mod download before accepting it. If the game needs to restart, follow the prompt to rejoin.

Each player needs their own Steam copy of Below Zero on Windows x64, build 20245197. Back up your save before adding mods. Keep the pack installed for worlds that use its storage or equipment upgrades.

## Updates

The launcher and its **Play Below Zero Co-op** shortcut check GitHub on startup. A newer signed version installs automatically before play. To check now, close the game and choose **Setup → Check for updates**.

**Coming from 0.13.0?** Get this release once from the download link above or accept the signed update from your Steam host. The old launcher can read the update notice but can’t follow the download after the repository moved. If you tested a private 0.14.0 build, run the public EXE once on each PC. Compare the **Build** label if you’re unsure whether everyone has the same file.

## What the pack adds

- The host changes gameplay rules in the launcher’s **Settings** or in **Options → Mods**. Supported changes reach connected guests during play.
- The pack includes a map with coordinates, vehicle upgrades, sorting lockers, Resource Monitors, dock unloaders, bulk crafting and the Tech Pistol.
- The launcher detects supported Vortex deployments. Check **Mods** to see what’s shared. Only share files and icons you have permission to distribute, and only accept plugins from people you trust. Plugins run code on your PC.

Use this pack with trusted friends. Live settings and projectile messages were tested with two local guest processes. A Steam join between two physical PCs remains unverified.

## Explore the source

| Area | Start here |
| --- | --- |
| Windows launcher and NetBird setup | [Launcher](pack/launcher/) |
| Setup, profile transfers and updates | [Sync helper](pack/src/Sync/) |
| Multiplayer integration and host rules | [Co-op](pack/src/Coop/) |
| Gameplay, solo mode and readouts | [Shared code](pack/src/Shared/), [Solo](pack/src/Solo/), [Readouts](pack/src/Readouts/) |
| Plugin compatibility and settings | [Managed plugins](pack/src/Managed/) |
| Tests and original artwork | [Tests](pack/tests/), [Art tools](pack/art/) |

The [v0.14.0 tag](https://github.com/Lenalein2001/BelowZeroCoop/tree/v0.14.0) includes the source for this release. The launcher checks `BelowZeroCoop.receipt` on `main` to find new signed builds.

This unofficial community project is independent of Unknown Worlds and the BZ Multiplayer team. The project's original code and artwork are available under the [MIT license](LICENSE). See [credits and third-party notices](THIRD_PARTY.md) for the other components.
