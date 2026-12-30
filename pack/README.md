# Below Zero Co-op 0.14.0

Download [BelowZeroCoop-0.14.0.exe](https://github.com/Lenalein2001/BelowZeroCoop/releases/download/v0.14.0/BelowZeroCoop-0.14.0.exe) on each PC. The host and guests use the same launcher. Each player needs **Below Zero on Steam for Windows x64** (1.22.53872, build 20245197). The launcher sets up BZ MP 3.0.5 and the co-op pack.

Back up your world before adding mods. Keep the pack installed for that world so you have room for stored items and equipped upgrades. If your friend has a different test build, compare the eight-character **Build** label on both launchers and download the same release.

## Join through Steam

1. **Open BelowZeroCoop-0.14.0.exe on both PCs.** Close the game and any older launcher first. The first run uses the internet to install BZ MP, the co-op pack and its dependencies. If you see **Set up NetBird**, choose it and approve the Windows prompt.
2. **Choose Play multiplayer.** Everyone starts the same way. The game opens **Multiplayer** on its main menu. You can also use **Setup → Create shortcut** to start there directly.
3. **To host**, choose **Host a world**. Create a multiplayer save or open an existing one. Friends can join once the world opens. To stop new joins without disconnecting anyone, turn off **Options → Mods → General → Allow Steam friends to join**.
4. **To join**, choose your host under **Steam friends**. The list refreshes automatically. You can cancel while BZ MP is connecting to NetBird. **Join by code** opens BZ MP’s invite or address form. Steam’s **Join Game** action still works too.

Use **Back** to switch between hosting and joining. If you are already playing, leave the world and choose **Multiplayer** on the main menu. Switching roles with the current pack doesn't require a restart. To switch from a friend’s pack back to your saved Vortex or local setup, choose **Use my mods** in the launcher before playing. This keeps the downloaded pack and your sharing preference. Changing loaded plugins requires restarting the game.

Existing **--play** and **--friends** shortcuts open Multiplayer. **--host** still opens the host picker with your own pack. No shortcut selects a save or authorizes a download.

**Launcher update?** If you joined directly through Steam or GitHub was unavailable, friends on 0.12.0 or later can still receive a newer signed launcher from the host. Choose **Yes** to restart and rejoin. If you choose **No**, open Below Zero Co-op after you finish playing to install the update.

**Different mods?** When joining by Steam or code, the game asks whether to download the host’s mod pack and shows the size. Choose **No** to cancel without receiving the pack. Choose **Yes** to download. A changed profile needs a restart. Follow the Steam restart prompt, or close the game and use **Mods → Review download** before rejoining by code. Check unfamiliar plugins with the host before trusting them. Known profiles skip the extra review.

The restart request lasts five minutes. It is local to this PC and doesn't store an invite code or network address. The game checks your Steam account, friend, session and mod profile again. If you wait too long, the host changes sessions or Steam doesn't restart, open the launcher and choose **Join Game** in Steam again. The launcher never forces the game to close.

Open the launcher after switching to solo, verifying Steam files or deploying mods through Vortex. If **Join Game** is missing, start Below Zero and open **Multiplayer** on the main menu. Choose your host under **Steam friends**. Both players need to be online and Steam friends. The host needs a free slot and visible game details. The normal BZ MP invite code still works.

Steam's [Join Game link](https://partner.steamgames.com/doc/api/ISteamFriends#SetRichPresence) contains the host's Steam ID and a temporary session ID. A private [Steam socket](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets#ConnectP2P) checks both Steam identities and friendship before sending the invite and mod profile hash. The link leaves out the invite code, IP address and credentials. BZ MP handles its own login, NetBird, lobby and game traffic.

## Keep everyone up to date

Open **Below Zero Co-op** or the **Play Below Zero Co-op** shortcut before joining. The launcher checks [GitHub Releases](https://github.com/Lenalein2001/BelowZeroCoop/releases/latest) on startup. If a newer signed version is available, the launcher installs it and reopens automatically. If you already selected Play, it carries over. No GitHub account is needed.

- **Coming from 0.13.0?** Download this version once or accept the signed update from your Steam host. The old launcher can read the update notice but can’t follow the download after the repository moved. Version 0.12.0 can also update through Steam.
- To check now, close Below Zero and choose **Setup → Check for updates**. Save any host settings first. Setup shows the latest result and also checks BZ MP and NetBird.
- The check requests a small signed file. It downloads the EXE only for a newer version and verifies the publisher signature and file contents before switching. Your saves, configuration and Steam credentials aren’t sent to GitHub.
- If the check fails, you can still play with your verified installation. Retry from **Setup**. A failed installation won’t repeat automatically each time you open the launcher. Reopen the previous launcher to use the last working build.
- Joining straight from Steam skips the startup check. The host can still send a newer signed launcher when you join. The host needs to update first if the guest is newer. A restart to rejoin uses the release you agreed to install.
- The host controls gameplay rules and supported live settings. You'll still be asked before enabling unfamiliar plugins. An incompatible game update or a change to the signing key may require a new copy.

## Automatic setup and BZ MP updates

This independent launcher gets [BZ MP 3.0.5](https://subnauticamultiplayer.com/download) directly from its publisher. You can skip the original launcher, guest ZIP, Subnautica 1 and separate BepInEx setup. The launcher finds your Steam library automatically. If you have several installs, choose the `SubnauticaZero` folder you want to use.

On each run the launcher verifies the installed files and downloads missing or changed ones. It checks the public release at most every 12 hours on a healthy installation. An update check can fail without blocking a verified installation. If the publisher releases a different build, get a matching co-op launcher before upgrading. This version won't downgrade a newer BZ MP installation or run untested updates.

The launcher backs up replaced multiplayer files under `%LOCALAPPDATA%\BelowZeroCoopMods\Backups\BZMP`. It leaves saves, server lists, other plugins and the original launcher in place. If setup is interrupted, run the launcher again. Existing **Play Below Zero Co-op** shortcuts made by 0.10.0 or later update automatically if you haven't customized them.

For unattended startup with the game closed, use `BelowZeroCoop-0.14.0.exe --update` to check GitHub and prepare co-op. `--prepare` applies any pending update and prepares co-op without checking GitHub for a new launcher. Use `--check` to verify files offline or `--network-check` to check the local service. These commands leave the game closed and never request an administrator prompt.

If a cached launcher or helper file is damaged, open your signed download. Setup can rebuild verified files and keeps the originals in `%LOCALAPPDATA%\BelowZeroCoopMods\Backups\Repair`. It stops if it finds an unexpected signed build.

## NetBird

The launcher checks the BZ MP service and whether the current Windows user can reach the NetBird 0.85.1 daemon. Choose **Set up NetBird** on a new PC or **Repair network** if prompted. Windows may ask for administrator approval. This uses the verified NetBird files supplied with BZ MP. It can start a missing or stopped BZ MP service, set it to automatic startup and update a recognized old client. The service runs from `C:\Program Files\Below Zero Co-op Network` with a separate profile. It leaves unrelated installations and running VPNs alone. NetBird may show `NeedsLogin` until BZ MP connects.

Keep raw Steam process logs private. BZ MP may pass NetBird setup information on the command line.

Setup doesn't join a network or change the firewall. If the launcher reports different NetBird files or another service, check the installed BZ MP version and the existing network setup. Don't remove a VPN you use for other purposes.

## What syncs

The launcher provides the co-op plugin, PDA and vitals and the ten unchanged files of [Map 1.3.0 by newman55](https://www.nexusmods.com/subnauticabelowzero/mods/15). It checks local copies or gets the pinned [BepInEx 5.4.23.5 libraries](https://github.com/toebeann/BepInEx.SubnauticaZero/releases/tag/v5.4.23-pack.1.10.2), [Nautilus BZ pre.57](https://github.com/SubnauticaModding/Nautilus/releases/tag/1.0.0-pre.57) and original Tech Pistol artwork from their publishers. Co-op uses its own folder under `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\Sync`. The solo loader stays parked.

The host controls the gameplay rules and supported managed settings. They sync on join and while you play. Your settings return when you leave. The standard pack and supported Vortex features are ready to share as soon as you host. **Mods → Stop sharing** and **Resume sharing** control downloads. Your saves, solo install, Steam files, NetBird files and separate config folder stay private.

## Vortex mods

Close the game before deploying mods through Vortex. Open the launcher and choose **Mods → View full list** to check what the pack includes. The launcher detects reviewed versions automatically and preserves an existing guest profile, manual selection or sharing opt-out. Use **Setup → Rescan Vortex** to check changes.

The launcher recognizes specific files in the Vortex BepInEx and QMods deployment lists. It checks each gameplay DLL against the reviewed build. The standard pack plus a small `BelowZeroCoop/Features.txt` file reproduces the supported behavior. Guests don't need Vortex, QModManager or those original plugins. A guest can decline a new profile before downloading anything. Only [Radial Tabs 2.0.0 by PVD and MrPurple6411](https://www.nexusmods.com/subnauticabelowzero/mods/406) comes across as an original Vortex DLL with credits. Your Vortex database, other mods' settings and save files stay on your PC.

| Vortex mod | What you get in co-op |
| --- | --- |
| Better Scanner Room | The host sets the starting range, maximum range, scan time, both module bonuses and hologram pulse. Defaults are 400 m plus 50 m per range module, up to 500 m, and 10 seconds minus 3 per speed module, down to 1 second. |
| Better Scanner Blips BZ | Blip distances follow **Fade distant scanner blips** in General. |
| No Shiny For You | Stops new Sea Monkey thefts and gifts. Monkeys can still drop held items. |
| Resource Monitor | Build a small or large wall display, browse public storage and take items if the host allows it. Locker hover totals have their own switch. |
| SnapBuilder | Places furnishings on a 5–200 cm surface grid in bases. Middle-click to toggle snapping while building. With preview locking enabled, press **F** on a valid spot. Use **Ctrl + Numpad 4 / 6** to turn by 45° or add **Shift** to turn by 5°. |
| Aeyos QoL | Hold X for temporary free placement if the host allows it. Locker labels and P pickup have their own settings. |
| Tweaks and Fixes | Adjust cold gain, steady lit flares and dim items the open container can’t accept. Survival, tool and movement settings are also available. |
| Prawn Suit Grappling Arm Upgrade | The existing arm has faster firing, longer reach and stronger pull. It keeps its original save ID. |
| Swim Charge Inventory | Fins prioritize your held tool, then a backpack tool or optionally a spare battery. The host checks a guest's swimming and fins before granting backpack charge. Brief stops and sharp turns may slow charging. |
| UI Tweaks | Use 1–9 for visible PDA and builder tabs, right-click a PDA tab to clear its notifications and scroll over a charged inventory mineral detector to change targets. |

These are selected features. The original plugins may have additional options. The launcher handles setup, host settings and co-op updates. It uses Nautilus for the co-op pack. It doesn't load legacy QModManager, SMLHelper, Configuration Manager or VersionChecker, or update your third-party Vortex mods. Keep [Terraforming BZ](https://www.nexusmods.com/subnauticabelowzero/mods/128) in solo. Its terrain cache isn't part of a BZ MP save or join, so other players could see different ground.

## Settings and console

Choose **Open host settings** while playing, or use **Settings** to choose a group or search across all groups. **Reset shown settings** affects only the rows you're viewing. **Save changes** applies the draft to your local host profile. While hosting, the game reads the changes and sends them to connected guests. When you join another player their settings take priority and editing is locked. If the file changed during an edit, reload and reapply your changes. The launcher never overwrites a conflicting draft on its own.

Use **Ctrl+1** through **Ctrl+5** to switch tabs. In Settings, press **Ctrl+F** to search and **Ctrl+S** to save. Press **Esc** in the search box to clear it.

**Console** shows this launcher's session, including setup, profile changes and launch requests. You can copy or clear it. It doesn't run shell commands or record raw game logs. Closing the launcher clears it.

If Vortex creates an empty BepInEx folder, setup moves it to `SubnauticaZero\BelowZeroCoop.Backups\EmptyFolders`. If Vortex deploys a second complete loader over a parked solo profile, setup checks the Vortex manifest and saves that deployment under `SubnauticaZero\BelowZeroCoop.Backups\Vortex`. Solo restores the original parked loader. Keep both until you've checked your solo profile.

## Add extra BZ mods

1. With the game closed, choose **Open mods folder**. Put the additional managed plugin, its assets and helper libraries here. Keep the mod's relative paths. Leave out extra copies of BepInEx, Harmony, Nautilus, game files and built-in integrations. Choose **Setup → Check for updates** after changing the files.
2. Choose **Use my mods** if a guest profile is active. Click **Share extra mods** and review the files. Anyone who can reach your BZ MP server can request that exact profile. Share only files you have permission to distribute. Changes stop sharing until you approve the new set. **Stop sharing** turns off pack transfers, including automatic offers, until you turn sharing back on.
3. Join normally. Choose **Yes** to download the host’s pack. A different plugin set needs a game restart. Accept the restart prompt at the main menu. If you prefer to do it later, close the game and open the launcher. Choose **Review download** for new plugins, compare the hash with your host and approve only code you trust. Choose **Join Game** again in Steam.
4. **Use my mods** discards a pending download and restores your local plugin folder. Downloaded sets stay separate under `Sync\Profiles`. If a plugin fails to load, check `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\Bridge.log`.

One profile can transfer up to 32 MiB including headers, 512 files and 128 DLLs. Supported file extensions are `dll`, `png`, `jpg`, `jpeg`, `bundle`, `assetbundle`, `json`, `ogg`, `wav`, `bank`, `txt` and `xml`. Stick to simple ASCII names. Links, unsafe paths and duplicates are rejected. Common config and private filenames are skipped. Always check the displayed list, especially data files. Install unsupported assets manually. Oversized sets still work with matching local installations. A partial or damaged download cannot replace the active set. Reconnect to retry.

Use trusted, managed BepInEx 5 plugins built for **Below Zero**. Start with interface and quality-of-life mods. This loader can translate common HarmonyX calls and register Nautilus APIs in memory. It cannot turn arbitrary single-player inventory, spawning, progression or save code into server operations. Mods with their own world state need multiplayer integration. Native plugins, signed assemblies requiring changes, preloader patchers, HarmonyX IL manipulators and legacy QMods are outside the supported set.

## Optional solo and manual tools

Steam friends can skip the separate installation archive. It provides solo mods and older command-line tools for PCs with BZ MP already installed. The shared launcher keeps a verified local copy and its recovery tools under `%LOCALAPPDATA%\BelowZeroCoopMods\Shared\0.14.0`. To add the solo plugin from the archive, extract it separately and run `Install.cmd`. Known older versions through 0.13.0 are backed up. Unknown files are left in place.

### Switch profiles

Close the game and multiplayer launcher before each switch. Leave Vortex deployment alone while in co-op.

- **Multiplayer** — Use the shared launcher. For the older workflow, run `Open BZ MP.cmd`. This prepares co-op and opens the official launcher through the helper. Select Play when you're ready. For a custom path, run `.\Open-BZMP.ps1 -Launcher 'C:\Games\Subnautica.Multiplayer.exe'`.
- **Solo** — Run `BZ Solo.cmd` before opening Below Zero in Steam or deploying mods through Vortex. This restores a previously parked solo setup. If BZ MP was already active before your first setup and no original game backup exists, use Steam to verify the game files first.
- **Prepare only** — `BZ Coop.cmd` switches the profile and leaves the launcher closed. Use `.\Open-BZMP.ps1 -CheckOnly` to check both the install and profile without changing them.
- **Check** — Run `.\Switch-BZ.ps1 Status`. For either switch you can also run `.\Switch-BZ.ps1 Solo` or `.\Switch-BZ.ps1 Coop` with `-Root` and your game folder.

Co-op parks `BepInEx` and `doorstop_config.ini` by adding `.solo` to their names. The inactive proxy moves to `BepInEx.solo\winhttp.dll`. BZ MP 3.0.5 can crash if even a disabled copy remains beside the game. The switch migrates `winhttp.dll.solo` from earlier versions. It saves the verified Steam assembly under `%LOCALAPPDATA%\BelowZeroCoopMods\Solo\20245197` and copies your installed BZ MP core into place for Steam. Solo restores the original assembly and loader. Both switches leave your saves and Vortex staging alone.

The official 3.0.5 decoder expects gzip. A response from the public update service used zlib, which failed the original decoder. The helper checks the original launcher, embedded API and multiplayer Harmony library, then adds zlib support in memory for that process. The official version check and Play button still run. If the launcher changes version, the helper stops.

If a switch reports an unknown assembly or missing backup, check that the Steam build matches. For this build, use Steam's **Properties → Installed Files → Verify integrity** to restore the stock files and run `BZ Solo.cmd`. If a loader entry exists under both names, preserve both until you resolve the duplicate. Avoid deploying Vortex into a parked profile.

## Pack features

### Tech Pistol

Unlock the **Propulsion Cannon** blueprint. At a standard **Fabricator → Personal → Tools**, combine one titanium ingot, one lubricant, one advanced wiring kit and one enameled glass. The Tech Pistol has its own inventory ID, icon and quick slot. An existing 0.5.0 pistol gets the new appearance automatically.

The pack looks for the original artwork in `Subnautica\BepInEx\plugins\TechPistol\Assets\TechPistol` in the same Steam library as BZ, then at `%LOCALAPPDATA%\BelowZeroCoopMods\Assets\TechPistol`. Leave the DLL in the Subnautica 1 folder.

If you don't have the matching bundle, Mod Sync gets it directly from [MrPurple6411's repository](https://github.com/MrPurple6411/My-Subnautica-Mods/tree/d1504763a3631bae73f5031bc50e5c4924532798/TechPistol/Assets). The author credits Coticvo for the original mod. Only the model and icon bundle is needed. The first download needs access to GitHub and is about 2 MiB. The host can't change the source or the expected file hash.

The launcher verifies the file and keeps downloaded artwork under `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\Sync\Assets`. Run the launcher again to repair a missing or damaged file.

Outdoors, equip the pistol. **Alternate Tool** switches modes, **Right Hand** fires and **Deconstruct** resets a resized creature. Defaults are **F**, **right mouse** and **Q** or **D-pad up**, **right trigger** and **D-pad down**. Your bindings in Below Zero take priority. The sight shows charge. In co-op it shows health when the host confirms the targeted creature. The capacitor recovers 10 points per second.

| Mode | Controls and defaults |
| --- | --- |
| Laser | Hold to project a continuous blue beam. Each damage tick costs 8 charge and deals 18 damage, up to four times a second. |
| Cannon | Hold to charge, then release within eight seconds to fire a plasma ball. Full power takes one second and costs 40 charge. The first collision deals up to 150 direct damage, with splash falling off over 5 m. A miss fades at the range limit. |
| Big and Small | Hold for a continuous green or red beam. Big enlarges a creature to 150% and Small shrinks it to 65% for 20 seconds. Aim at it and press **Deconstruct** to restore its size early. The effect doesn't stack or kill it. |

Lead moving targets with the cannon. The host checks the ball’s path as it travels, so a creature can dodge or swim into it. Terrain blocks the shot. The host’s damage and blast settings apply at impact. Reducing the range can stop an existing shot early. Increasing it applies to the next shot. Turning off the pistol cancels shots in flight.

In co-op the host checks the held item, inventory, aim, charge, cooldown, range and target. The host tracks the plasma ball and tells everyone when it hits or expires. Switching tools after firing won’t stop it. Only attackable creatures tracked by BZ MP on the host can take damage. Players, vehicles and aquarium pets are excluded.

### Resource monitors

On the host, deploy [Resource Monitor BZ](https://www.nexusmods.com/subnauticabelowzero/mods/434) through Vortex and open the launcher. Check that ResourceMonitor appears in the list. Guests get the screen feature with the host’s profile. Leave the original plugin disabled in co-op.

Unlock the **Modification Station** blueprint, then open **Habitat Builder → Interior Modules**. Mount a **Resource monitor** on a wall inside the base. The small screen shows six item types and costs one glass, one computer chip and one advanced wiring kit. The large version shows twelve and costs two of each. Each uses the wall mount and bezel from Below Zero's picture frame. Ordinary frames keep their photo controls.

Look at the screen to refresh it. Select the arrows to change pages, or the sort button to switch between name and quantity. Use the normal interact button on an item within 2.5 m to take one. The host checks the same base, unlocked storage and backpack space. A busy locker can still appear in the total. The display excludes private lockers marked with a trailing star, sorter intakes, vehicle cargo and dock unloaders. Public sorting receivers count. Locker hover totals only include loaded storage.

Open **Settings → Resource Monitor** on the host to turn screens, withdrawals or hover totals on or off. Set the sleep delay to zero to keep the last view on while nearby. Changes reach connected guests. Rebuilds and save reloads need this version of the co-op pack.

### Automatic storage

Open **Habitat Builder → Interior Modules**. Use **Auto sorter** or **Standing auto sorter** for deposits and **Sorting locker** or **Standing sorting locker** for receiving. Build in the same base. Each wall unit takes two titanium. Each standing unit takes two titanium and one quartz. Recipes follow the corresponding native locker blueprint unless the host enables **Unlock sorting lockers from the start**.

Read the door from across the room. A fork marks an outgoing sorter, stacked bars mark a receiver, and a down arrow marks a dock unloader. The bar shows how much grid space is occupied. The text shows the item count, filter or vehicle selection, and whether transfers are paused. **Store here** means the unloader keeps cargo for collection. The screen turns off while you use the PDA.

The builder, locker displays and F4 preview use the original [AutoSortLockersSN](https://www.nexusmods.com/subnautica/mods/1504) icons when the matching mod is installed in the same Steam library. Both intakes use the red intake icon. Each receiver uses its own black locker icon. The dock uses the blue unloader. Saved icon colors stay unchanged. Choose white to show the original colors.

**In a private game**, guests automatically receive the original images available on the host. This includes guests who join by code. Check the list in **Mods**. Use **Stop sharing** before hosting if you don’t have permission to share the files with all players in the session.

Guests on this build get the original images automatically once BZ MP admits them. They don't need Subnautica 1, Vortex, or either original plugin. The images stay in memory for the session. They aren't part of the launcher, guest ZIP or pre-join download. A missing or unrecognized file falls back to local art or Below Zero's locker and picture frame icons.

The host can use the installed Subnautica 1 files, or place the four original PNGs in `%LOCALAPPDATA%\BelowZeroCoopMods\Assets\AutosortLockers` if the games are in separate libraries. The small and large [Resource Monitor](https://www.nexusmods.com/subnauticabelowzero/mods/434) icons come from the host's Vortex installation when the ResourceMonitor feature is included. See the [artwork credits](#artwork-credits).

1. Open a dedicated locker and choose **Locker settings** or press **F4**. Name it, change the label, icon, details, buttons or door color, pause it or make it private. Choose a swatch or type a six-digit RGB code. Select **Save changes**. **Close** discards your draft.
2. Receivers start with **Ores**. Choose **Groups** or **Items** and search by name. Select up to seven filters, then select an active filter to remove it. Exact items win, followed by categories, **Match contents**, then **All materials** or **Everything**. A receiver with no filters accepts nothing. The nearest available locker wins a tie.
3. Put items into the sorter. **B** deposits up to 24 loose crafting materials. Press B again to stop. Quick Store skips quick slots, tools, batteries, equipment, food and living specimens. To sort those items, deposit them yourself and select a matching filter.
4. Close the locker. A deposit can route immediately. Each closed sorter also moves one stored item per pass, every second by default. Unmatched items stay in storage. Open, full, private and out-of-range receivers are skipped. The default sorting range is 50 m.

**Private** excludes automatic transfers and nearby crafting. People can still open the locker. **Paused** stops sorting while leaving the contents available to nearby crafting. The door shows the name, item count, status and filters within 3 m by default.

In co-op, only the host can edit lockers unless **Allow guests to customize lockers** is on. The host checks who has the locker open, distance, role, dimensions and revision, then sends the saved changes to everyone. Stale edits are rejected. BZ MP keeps the profile with the original storage metadata. Solo keeps the profiles in `BZSortingLockers.txt` inside that save slot.

Sorters have red doors, receivers have gray doors and unloaders have blue doors. Their tall black displays show the routing symbol, status and load. A dock unloader shows both sorting and unloading. The default grid is **8 × 10**. Under **Options → Mods → Locker sizes**, choose 5–8 columns and 6–10 rows separately for sorters and unloaders, wall receivers and standing receivers. The host’s changes apply to new construction. Existing lockers keep their size and contents.

**Older labels still work.** Hold **Left Ctrl** and select a regular wall label. Type `SORT` for an input, `+Ore` or `+Parts` for a group, `+Ti,Cu` for a list, `+Shelf` for matching samples or `+All` for remaining materials. Add `*` for privacy. **Page Up / Down** cycles groups and **Shift** cycles individual materials. Plain wall lockers keep their original grid. The host can turn off **Include regular lockers with sorting labels**. Open an older dedicated 0.5.0 locker and press F4 to switch it to the new editor.

### Dock unloader

Build a **Dock unloader** on a wall in the same base as a moonpool or Seatruck dock. It costs two titanium. Open it and choose **Locker settings** or press **F4** to select **Prawn**, **Seatruck** or **Prawn and Seatruck**.

- Dock the Prawn in a moonpool. For a Seatruck with trailers, use the expanded dock. A regular moonpool disconnects the cargo trailers. The unloader supports Storage and Fabricator lockers and a Prawn carried in the Docking Module.
- Only crafting materials move. Gear, upgrades, installed arms, fish and batteries stay put. End a Seatruck locker name with `*` to skip it. The dock must be settled, unoccupied and in sorting range. In co-op, transfers pause while a player is joining.
- Each dock waits eight seconds after arrival. The host then moves one item per sorting interval to the closest available unloader, even when everyone is standing still. Full or unavailable storage leaves the item where it is.
- Closed unloaders forward supplies to matching receivers. Turn off **Sort cargo after unloading** to keep everything in the buffer, or turn off **Unload docked vehicles** to stop collection. The host can change both settings while you play.

### Bulk crafting

Hover over a standard Fabricator recipe and scroll to choose a quantity. Click to start or **Shift-click** for the most you can afford, up to the host limit. The Fabricator starts one timed job for the whole batch. You can close the menu and come back to collect the output. The batch uses the full materials, power and crafting time. Leave room for transfers from nearby lockers. Recipes with linked byproducts stay at one craft so the station can return every item.

### Building Tweaks

While placing supported furniture, press **T** to toggle attachment to built surfaces. The host can allow ceiling mounts for wall furnishings. In a base, press **F** on a valid preview to lock it. Use **numpad 4 / 6**, **8 / 2** and **+ / −** to move in 5 cm steps up to 50 cm from the original point. Numpad **/** resets the offset. Press F again to release.

The host can enable **G** for additional surfaces and overlap with finished furniture. This starts off because objects can clip. Structural pieces, vehicles, terrain and building costs keep their normal checks. The host can change construction speed and whether the builder uses power inside bases.

### Increased Resource Spawns

Newly generated empty resource slots get one extra mineral roll by default. Only minerals and breakable outcrops already eligible for that biome and slot can appear. This preserves existing spawns, creatures and fixed placements. It won't repopulate previously generated areas. Set extra rolls to zero to disable it.

In co-op each additional connected player adds one bonus mineral to eligible loose minerals, outcrops and Prawn drill awards, up to four total by default. That bonus follows the current player count in existing worlds. It excludes dropped items, plants, creatures and story items.

### Tweaks and Fixes

The host can tune Seaglide, swimming and walking speeds, vehicle engine power, handheld tool power, charging, knife reach and damage, oxygen use, first aid, food decay, hunger, thirst and damage. You can restrict eating and healing underwater or require tools to catch live fish and break outcrops. Meal healing starts off. Seaglide speed starts at 150% and food and water loss at 50%. Set them to 100% for BZ's usual rates.

These are adaptations of the six Subnautica 1 mods. The original plugins and Vortex deployment stay in Subnautica 1. Subnautica 1 world and creature tweaks are only partially covered.

## Vehicle upgrades

The Seatruck and Prawn each gain **two passive slots**. The Prawn retains both arm slots. Cargo and active modules stay in their regular slots. Depth limits and depth upgrades are unchanged.

| Item | Default effect | Unlock | Materials |
| --- | --- | --- | --- |
| Seatruck speed module MK1 | 135% motor acceleration | Horsepower upgrade | Wiring kit, 2 lithium, lubricant |
| Seatruck speed module MK2 | 200% motor acceleration | Horsepower upgrade | MK1, advanced wiring kit, 2 nickel, kyanite |
| Seatruck motor regulator | 25% less propulsion power | Energy efficiency upgrade | Computer chip, polyaniline, 2 magnetite |
| Prawn suit jump jet upgrade MK2 | 175% jet duration with upgraded thrust | Jump jet upgrade | Jump jet upgrade, 2 aerogel, 2 kyanite, advanced wiring kit |
| Prawn suit stride assist | 135% horizontal acceleration | Prawn suit | Wiring kit, lubricant, lithium, magnetite |

Craft the MK2 modules at the **Modification Station**. Use **Upgrades** in a fabricator, Seatruck fabricator or Vehicle Upgrade Console for the other three. Each item takes five seconds at normal speed. The Seatruck modules use the game’s horsepower, afterburner and energy efficiency icons. The Prawn modules use the jump jet and thermal reactor icons. Check the names and descriptions to tell them apart.

Only the fastest drive applies. Drives add 20% propulsion power use by default. With a regulator, the combined draw is 90% of the original. Load, drag and boost still affect travel speed. In solo with Sea Truck Speed Mod BZ 2.2.2, its speed and power cost apply until you install a drive. A drive takes over both, so MK1 may feel slower than your previous settings.

## Settings and shortcuts

Open **Options → Mods** and select a heading to expand or collapse it. Keep several groups open to compare them. Each setting has a short description. The range and default appear under each slider. In co-op the host sets 76 built-in rules and up to 22 additional Vortex settings. Guests receive them on join, reconnect and each change. Guest controls are read-only. You can also edit `%LOCALAPPDATA%\BelowZeroCoopMods\Coop.cfg` on the host. Save the complete file with all keys. The plugin checks it once per second and keeps the last valid settings if an edit is invalid. Complete settings files from earlier releases and the 88-setting local Vortex build upgrade automatically. Solo uses `Solo.cfg` and ignores co-op-only settings.

- **Quick Store** — Open a built locker and press **B** to store up to 24 matching material items. Press **B** again to stop. It skips quick slots and keeps tools, batteries, food and equipment in your bag. A conflicting game binding takes priority.
- **Dynamic Scanner Blips** — Scanner Room markers gradually shrink and fade between 15 and 125 m. The scanner still decides which resources are visible.
- **PDA and vitals** — In **Options → Mods**, enable the in-game clock in the inventory heading or keep numbers visible on the health, food and water meters. The clock starts on and hides if the translated heading is too wide. Persistent numbers start off. These two settings belong to a separate standard Nautilus mod.

- Select a label to open a locker. Hold **Left Ctrl** for ordinary labels or use **F4** in a dedicated locker.
- Press **P** to pick up one visible loose item within 3 m using the normal interaction.
- Set minimum Seatruck acceleration to increase speed even without a drive. The higher value wins. Extra power use applies above 100%.
- A standard base fabricator can pull missing ingredients from closed lockers in the same base within 30 m. End a locker label with `*` to exclude it. Set the range to 0 to disable this feature. Leave space in your bag. Closing the menu, changing settings or losing access stops the craft. Items already transferred stay in your bag. Make intermediate ingredients separately.
- Press **M** for Map. The position bar shows your X, Y, Z, depth and biome on either layer. Teammates have named markers. **Options → Mods → Map** controls the bar, markers, fog, reveal distance, transparency, icon size and cursor details. Scroll to zoom. Explored areas and key bindings stay local. The map can share exploration across worlds on the same PC.

## What loads in co-op

BZ MP owns startup and Harmony. The bridge uses the private guest libraries or the parked BepInEx libraries, loads the pinned Nautilus build when present and scans only the dedicated co-op plugin folder. Doorstop and the BepInEx preloader stay off.

Host-side BepInEx files live under `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\config`. The host can edit a supported plugin's menu or save its config. The bridge polls files once per second. It shares supported boolean, numeric and enum values from the default BepInEx config and registered Nautilus toggles, sliders and numeric or enum choices. The limit is 512 fields registered by the end of startup. Changes update guest memory and trigger standard callbacks. Disconnecting restores the guest's own values. The host's files never replace a guest's files.

For third-party plugins, free text, key bindings, colors, whole config files, framework preferences and unrecognized option formats stay local. Keep private information out of shared gameplay settings. A mod that caches a value during startup may still need a restart or its own change handler. A custom menu or separate data file may need its own integration.

| Solo mod | Co-op behavior |
| --- | --- |
| All Items 1×1 2.0.0 | Uses the original sizing function with a built-in fallback. All players use 1×1 storage for the whole session. Enlarging items in a full inventory could lose items, so there is no live size toggle. |
| SubnauticaMap BZ 1.3.0 | Uses the map's multiplayer mode. The shared launcher includes the verified release. |
| EasyCraft BZ 1.2.5 | The co-op fabricator uses multiplayer inventory transfers. The original plugin runs in solo only. |
| Sea Truck Speed Mod BZ 2.2.2 | Host acceleration and power settings replace the solo plugin in multiplayer. |
| Nautilus BZ pre.57 | Loaded from the shared private runtime or the parked solo folder through the managed bridge. The pack's original vehicle items still use BZ's own crafting and equipment APIs. |

## Limits and removal

The host checks module transfers, slots, workshop recipes, batch requests, locker edits, sorting, dock transfers, resource bonuses, special placement requests and Tech Pistol hits. BZ MP still relies on clients for pilot simulation, movement, inventory reports, normal placement and player vitals. The host sets the rules for those features, and the participating game clients run the simulation. This build is for trusted co-op partners. It won't make arbitrary BepInEx or QMods plugins multiplayer-safe. It leaves achievements alone.

Single-PC tests with simulated game controls covered building, locker transfers, monitor withdrawals, all four pistol modes and reloading a private Creative world. Two local guest processes tested live settings and projectile messages. Joining from a second PC over Steam still needs a live check.

To remove the pack, return to Solo first and back up affected worlds. Move `BepInEx\plugins\BelowZeroSolo\BelowZeroSolo.dll` and `%APPDATA%\.botbenson\Subnautica Below Zero\Game\Plugins\BelowZeroCoopMods.dll` outside their plugin folders. If you also want to remove PDA and vitals, move the `BelowZeroReadouts` folders out of the solo and co-op plugin directories. Restore a pre-mod save before continuing without the pack.

## Artwork credits

[AutoSort Lockers](https://www.nexusmods.com/subnautica/mods/1504) by Randy Knapp, continued by Chudders and Cookay. The four original images remain the authors' work. The original icons aren’t bundled with this release. Share them only with permission.

The two [Resource Monitor images](https://github.com/brett-taylor/SubnauticaResourceMonitorMod/tree/54d5ea5ce106547d5459024bc4745ab41d833334/Resources) match Brett Taylor's [MIT-licensed originals](https://github.com/brett-taylor/SubnauticaResourceMonitorMod/blob/54d5ea5ce106547d5459024bc4745ab41d833334/LICENSE).

```text
MIT License

Copyright (c) 2018 Brett Taylor

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
