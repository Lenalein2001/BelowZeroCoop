# Below Zero Co-op

Play **Subnautica: Below Zero** with friends on Steam for Windows. The same launcher prepares both PCs, installs BZ Multiplayer and keeps supported gameplay settings in sync with the host.

[**Download the Windows launcher**](https://github.com/Lenalein2001/BelowZeroCoop/releases/latest) · [Player guide](pack/README.md) · [Build from source](CONTRIBUTING.md) · [Report a problem](https://github.com/Lenalein2001/BelowZeroCoop/issues)

## Play together

1. Close the game. Each player opens `BelowZeroCoop-0.13.0.exe`. The first run downloads the multiplayer files and libraries.
2. If the launcher offers **Set up NetBird**, select it and approve the Windows prompt. Wait for **Ready for Steam**.
3. The host chooses **Play Below Zero** and opens a multiplayer world. Guests right-click the host in Steam Friends & Chat and choose **Join Game**. If the option is missing, use the BZ MP invite code.

You need your own Steam copy of Below Zero, build 20245197, on Windows x64. This release targets **BZ Multiplayer 3.0.5**. Back up your save before adding mods. Keep the pack installed for worlds that use its storage or equipment upgrades.

## What the pack adds

- The host sets gameplay rules in **Options → BZ Mods**. Supported changes reach connected guests during play.
- The standard pack includes Map, vehicle upgrades, sorting lockers, dock unloaders, crafting tools and the Tech Pistol.
- Friends can receive the host's shared plugins. Review unfamiliar downloads before trusting them. Plugins run code on your PC.

## Updating from 0.13.0

This project has moved to **BelowZeroCoop**. Version 0.13.0 can read the update notice, but its downloader rejects the redirected address. When the next version ships, download it once from [Releases](https://github.com/Lenalein2001/BelowZeroCoop/releases) or join a friend running the newer signed version through Steam. You don't need to change anything today.

## Explore the source

| Area | Start here |
| --- | --- |
| Windows launcher and NetBird setup | [Launcher](pack/launcher/) |
| Setup, profile transfers and updates | [Sync helper](pack/src/Sync/) |
| Multiplayer integration and host rules | [Co-op](pack/src/Coop/) |
| Gameplay, solo mode and readouts | [Shared code](pack/src/Shared/), [Solo](pack/src/Solo/), [Readouts](pack/src/Readouts/) |
| Plugin compatibility and settings | [Managed plugins](pack/src/Managed/) |
| Tests and original artwork | [Tests](pack/tests/), [Art tools](pack/art/) |

`main` contains the source for **0.13.0**. Its original release tag predates the source publication. Use [the source on main](https://github.com/Lenalein2001/BelowZeroCoop/archive/refs/heads/main.zip) to build it. The launcher reads `BelowZeroCoop.receipt` automatically.

This unofficial community project is independent of Unknown Worlds and the BZ Multiplayer team. The project's original code and artwork are available under the [MIT license](LICENSE). See [credits and third-party notices](THIRD_PARTY.md) for the other components.
