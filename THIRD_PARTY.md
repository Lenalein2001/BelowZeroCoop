# Credits and dependencies

The [MIT license](LICENSE) covers the original code and artwork in this project. The following projects have their own authors and terms.

| Project | How Below Zero Co-op uses it |
| --- | --- |
| [Subnautica: Below Zero](https://store.steampowered.com/app/848450/) by Unknown Worlds | The game supplies its assets, Unity runtime and managed references. Players need their own copy. |
| [BZ Multiplayer](https://subnauticamultiplayer.com/) | The launcher checks the 3.0.5 files it gets from the publisher. These include the multiplayer runtime and its networking dependencies. |
| [NetBird](https://github.com/netbirdio/netbird) and [Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET) | BZ Multiplayer connects peers through NetBird. Friend joins use the Steam API shipped with the game. |
| [BepInEx for Below Zero](https://github.com/toebeann/BepInEx.SubnauticaZero), [Harmony](https://github.com/pardeike/Harmony), [Mono.Cecil](https://github.com/jbevain/cecil) and [Nautilus](https://github.com/SubnauticaModding/Nautilus) | Local build references and mod support. The launcher checks the versions of the libraries it prepares. |
| [Map 1.3.0](https://www.nexusmods.com/subnauticabelowzero/mods/15) by newman55 | The official launcher includes the ten original Map files without changes. Source builds read them from an existing installation. |
| [Tech Pistol](https://github.com/MrPurple6411/My-Subnautica-Mods/tree/d1504763a3631bae73f5031bc50e5c4924532798/TechPistol) by MrPurple6411, based on the mod by Coticvo | Setup loads the original model and icon separately. See the [bundle hash, copyright and shader notices](pack/src/Sync/TechPistol-NOTICE.txt). |
| [AutoSort Lockers](https://www.nexusmods.com/subnautica/mods/1504) by Randy Knapp, continued by Chudders and Cookay | The four original icons are excluded from the repository and release. A host can use matching local files. Obtain permission before sharing the artwork with guests. |
| [Resource Monitor](https://github.com/brett-taylor/SubnauticaResourceMonitorMod/tree/54d5ea5ce106547d5459024bc4745ab41d833334/Resources) by Brett Taylor | The two original screen icons come from a matching local installation. See the [MIT notice](pack/README.md#artwork-credits). |
| [System.Runtime.CompilerServices.Unsafe](https://www.nuget.org/packages/System.Runtime.CompilerServices.Unsafe/6.0.0) | The integration test project restores this package from NuGet. |

The [art scripts](pack/art/) generate the project's inventory icons and fallback tool mesh. They don't extract the original Tech Pistol or game assets. Game assemblies, multiplayer binaries, library archives and the original Tech Pistol bundle are excluded from this source tree.
