# Below Zero Co-op 0.13.0

Hosts and guests need **Below Zero on Steam for Windows x64** (1.22.53872, build 20245197) and **the same launcher**. Start with a new test world or a copy of your save. Keep the pack installed for that world so you have room for stored items and equipped upgrades.

## Join through Steam

1. **Open [BelowZeroCoop-0.13.0.exe](https://github.com/Lenalein2001/BelowZeroCoop-Releases/releases/latest) on each PC.** Close the game and any older launcher first. The first run needs internet access to install BZ MP, the co-op pack and its dependencies. If you see **Set up NetBird**, select it and approve the Windows prompt. Wait for **Ready for Steam**. You can close the launcher then.
2. **To host**, choose **Play Below Zero** and host in BZ MP as usual. **Play when ready** queues a start while setup runs. For one-click starts later, choose **Create shortcut**. The desktop shortcut checks the pack and network before it opens Steam. **Options → BZ Mods → Allow Steam friends to join** starts on. You can turn it off without disconnecting your friends.
3. **To join**, right-click your host in Steam Friends & Chat and choose **Join Game**. Start from the desktop or the main menu. Leave any other world first. The game waits for BZ MP to finish connecting to NetBird.

**Launcher update?** If you joined directly through Steam or GitHub was unavailable, friends on 0.12.0 or later can still receive a newer signed launcher from the host. Choose **Yes** to restart and rejoin. If you choose **No**, open Below Zero Co-op after you finish playing to install the update.

**Different mods?** The host can send missing shared plugins before you enter the world. Once the download finishes, the main menu asks to restart or review. Choose **Yes** to continue. The launcher waits for the game to close, checks the pack and asks before running unfamiliar code. Choose **Trust and rejoin** only after you verify the files with your host. Known packs skip this review. Declining keeps the new code inactive.

The restart request lasts five minutes. It is local to this PC and doesn't store an invite code or network address. The game checks your Steam account, friend, session and mod profile again. If you wait too long, the host changes sessions or Steam doesn't restart, open the launcher and choose **Join Game** in Steam again. The launcher never forces the game to close.

Open the launcher again after switching to solo, verifying Steam files or deploying Vortex mods. If **Join Game** is missing, check both players are online, listed as friends, and the host has a free slot and visible game details. The normal BZ MP join code still works.

Steam's [Join Game link](https://partner.steamgames.com/doc/api/ISteamFriends#SetRichPresence) contains the host's Steam ID and a temporary session ID. A private [Steam socket](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets#ConnectP2P) checks both Steam identities and friendship before sending the invite and mod profile hash. The link leaves out the invite code, IP address and credentials. BZ MP handles its own login, NetBird, lobby and game traffic.

## Keep everyone up to date

Open **Below Zero Co-op** or the **Play Below Zero Co-op** shortcut before joining. Starting with 0.13.0, both check [GitHub Releases](https://github.com/Lenalein2001/BelowZeroCoop-Releases/releases/latest) on startup. A newer signed launcher installs before the game starts. If you already selected Play, it carries over. No GitHub account is needed.

- On 0.12.0, join a friend who's running the new build once or download the latest EXE. Earlier versions need the EXE once. A shortcut or an older download from 0.12.0 onward follows your latest installed release.
- The check requests a small signed file. It downloads the EXE only for a newer version and verifies the publisher signature and file contents before switching. Your saves, configuration and Steam credentials aren't sent to GitHub.
- If the check fails, you can still play with your verified installation. Select **Check setup** to try again. A failed installation won't repeat automatically each time you open the launcher. Reopen the previous launcher to use the last working build.
- Joining straight from Steam skips the startup check. The host can still send a newer signed launcher when you join. The host needs to update first if the guest is newer. A restart to rejoin uses the release you agreed to install.
- The host controls gameplay rules and supported live settings. You'll still be asked before enabling unfamiliar plugins. An incompatible game update or a change to the signing key may require a new copy.

## Automatic setup and BZ MP updates

This independent launcher gets [BZ MP 3.0.5](https://subnauticamultiplayer.com/download) directly from its publisher. You can skip the original launcher, guest ZIP, Subnautica 1 and separate BepInEx setup. The launcher finds your Steam library automatically. If you have several installs, choose the `SubnauticaZero` folder you want to use.

On each run the launcher verifies the installed files and downloads missing or changed ones. It checks the public release at most every 12 hours on a healthy installation. An update check can fail without blocking a verified installation. If the publisher releases a different build, get a matching co-op launcher before upgrading. This version won't downgrade a newer BZ MP installation or run untested updates.

The launcher backs up replaced multiplayer files under `%LOCALAPPDATA%\BelowZeroCoopMods\Backups\BZMP`. It leaves saves, server lists, other plugins and the original launcher in place. If setup is interrupted, run the launcher again. Existing **Play Below Zero Co-op** shortcuts made by 0.10.0 or later update automatically if you haven't customized them.

For unattended startup with the game closed, use `BelowZeroCoop-0.13.0.exe --update` to check GitHub and prepare co-op. `--prepare` applies any pending update and prepares co-op without checking GitHub for a new launcher. Use `--check` to verify files offline or `--network-check` to check the local service. These commands leave the game closed and never request an administrator prompt.

## NetBird

The launcher checks the BZ MP service and whether the current Windows user can reach the NetBird 0.85.1 daemon. Choose **Set up NetBird** on a new PC or **Repair network** if prompted. Windows may ask for administrator approval. This uses the verified NetBird files supplied with BZ MP. It can start a missing or stopped BZ MP service, set it to automatic startup and update a recognized old client. The service runs from `C:\Program Files\Below Zero Co-op Network` with a separate profile. It leaves unrelated installations and running VPNs alone. NetBird may show `NeedsLogin` until BZ MP connects.

Keep raw Steam process logs private. BZ MP may pass NetBird setup information on the command line.

Setup doesn't join a network or change the firewall. If the launcher reports different NetBird files or another service, check the installed BZ MP version and the existing network setup. Don't remove a VPN you use for other purposes.

## What syncs

The launcher provides the co-op plugin, PDA and vitals and the ten unchanged files of [Map 1.3.0 by newman55](https://www.nexusmods.com/subnauticabelowzero/mods/15). It checks local copies or gets the pinned [BepInEx 5.4.23.5 libraries](https://github.com/toebeann/BepInEx.SubnauticaZero/releases/tag/v5.4.23-pack.1.10.2), [Nautilus BZ pre.57](https://github.com/SubnauticaModding/Nautilus/releases/tag/1.0.0-pre.57) and original Tech Pistol artwork from their publishers. Co-op uses its own folder under `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\Sync`. The solo loader stays parked.

The host controls the pack's gameplay rules and supported managed settings. They sync on join and while you play. Your settings return when you leave. The standard pack needs no sharing step. The host can automatically send its exact standard profile to a friend with different plugins. The launcher never distributes your saves, solo install, Steam files, NetBird files or separate config folder.

## Add extra BZ mods

1. With the game closed, choose **Open mods folder**. Put the additional managed plugin, its assets and helper libraries here. Keep the mod's relative paths. Leave out extra copies of BepInEx, Harmony, Nautilus, game files and built-in integrations. Choose **Check setup** after changing the files.
2. Choose **Use my mods** if a guest profile is active. Click **Share extra mods** and review the files. Anyone who can reach your BZ MP server can request that exact profile. Share only files you have permission to distribute. Changes stop sharing until you approve the new set. **Stop sharing** turns off extra mod transfers.
3. Join normally. A different plugin set needs a game restart. Accept the restart prompt at the main menu. If you prefer to do it later, close the game and open the launcher. Choose **Review download** for new plugins, compare the hash with your host and approve only code you trust. Choose **Join Game** again in Steam.
4. **Use my mods** discards a pending download and restores your local plugin folder. Downloaded sets stay separate under `Sync\Profiles`. If a plugin fails to load, check `%LOCALAPPDATA%\BelowZeroCoopMods\BepInEx\Bridge.log`.

One profile can transfer up to 32 MiB including headers, 512 files and 128 DLLs. Supported file extensions are `dll`, `png`, `jpg`, `jpeg`, `bundle`, `assetbundle`, `json`, `ogg`, `wav`, `bank`, `txt` and `xml`. Stick to simple ASCII names. Links, unsafe paths and duplicates are rejected. Common config and private filenames are skipped. Always check the displayed list, especially data files. Install unsupported assets manually. Oversized sets still work with matching local installations. A partial or damaged download cannot replace the active set. Reconnect to retry.

Use trusted, managed BepInEx 5 plugins built for **Below Zero**. Start with interface and quality-of-life mods. This loader can translate common HarmonyX calls and register Nautilus APIs in memory. It cannot turn arbitrary single-player inventory, spawning, progression or save code into server operations. Mods with their own world state need multiplayer integration. Native plugins, signed assemblies requiring changes, preloader patchers, HarmonyX IL manipulators and legacy QMods are outside the supported set.

## Optional solo and manual tools

Steam friends can skip the separate installation archive. It provides solo mods and older command-line tools for PCs with BZ MP already installed. The shared launcher keeps a verified local copy and its recovery tools under `%LOCALAPPDATA%\BelowZeroCoopMods\Shared\0.13.0`. To add the solo plugin from the archive, extract it separately and run `Install.cmd`. Known older versions through 0.12.0 are backed up. Unknown files are left in place.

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

Outdoors, equip the pistol and use **H** or **Alternate Tool** to change mode. The display shows charge and the health of the creature you're aiming at. The capacitor recovers 10 points per second without spare batteries.

| Mode | Controls and defaults |
| --- | --- |
| Laser | Hold the use button for up to four pulses a second. Each pulse costs 8 charge and deals 18 damage. |
| Cannon | Hold to charge, then release within eight seconds. Full power takes one second and costs 40 charge. Damage reaches 150 at the point of impact and falls off over 5 m. |
| Big and Small | Fire to resize a creature to 150% or 65% for 20 seconds. Aim at it and press **Deconstruct** to restore its size early. The effect doesn't stack or kill it. |

In co-op the host checks the held item, inventory, aim, charge, cooldown, range and target. Only attackable creatures loaded on the host can be hit. Players, vehicles and aquarium pets are excluded. You may see a local shot before the host accepts the hit. The host sets the range, damage, blast radius and charge speed.

### Automatic storage

Open **Habitat Builder → Interior Modules**. Use **Auto sorter** or **Standing auto sorter** for deposits and **Sorting locker** or **Standing sorting locker** for receiving. Build in the same base. Each wall unit takes two titanium. Each standing unit takes two titanium and one quartz. Recipes follow the corresponding native locker blueprint unless the host enables **Unlock sorting lockers from the start**.

1. Open a dedicated locker and choose **Locker settings** or press **F4**. Name it, change the label, icon, details, buttons or door color, pause it or make it private. Choose a swatch or type a six-digit RGB code. Select **Save changes**. **Close** discards your draft.
2. Receivers start with **Ores**. Choose **Groups** or **Items** and search by name. Select up to seven filters, then select an active filter to remove it. Exact items win, followed by categories, **Match contents**, then **All materials** or **Everything**. A receiver with no filters accepts nothing. The nearest available locker wins a tie.
3. Put items into the sorter. **B** deposits up to 24 loose crafting materials. Press B again to stop. Quick Store skips quick slots, tools, batteries, equipment, food and living specimens. To sort those items, deposit them yourself and select a matching filter.
4. Close the locker. A deposit can route immediately. Each closed sorter also moves one stored item per pass, every second by default. Unmatched items stay in storage. Open, full, private and out-of-range receivers are skipped. The default sorting range is 50 m.

**Private** excludes automatic transfers and nearby crafting. People can still open the locker. **Paused** stops sorting while leaving the contents available to nearby crafting. The door shows the name, item count, status and filters within 3 m by default.

In co-op, only the host can edit lockers unless **Allow guests to customize lockers** is on. The host checks who has the locker open, distance, role, dimensions and revision, then sends the saved changes to everyone. Stale edits are rejected. BZ MP keeps the profile with the original storage metadata. Solo keeps the profiles in `BZSortingLockers.txt` inside that save slot.

The default grid is **8 × 10**. Under **Options → BZ Mods → Grid size for new lockers**, choose 5–8 columns and 6–10 rows separately for sorters and unloaders, wall receivers and standing receivers. The host’s changes apply to new construction. Existing lockers keep their size and contents.

**Older labels still work.** Hold **Left Ctrl** and select a regular wall label. Type `SORT` for an input, `+Ore` or `+Parts` for a group, `+Ti,Cu` for a list, `+Shelf` for matching samples or `+All` for remaining materials. Add `*` for privacy. **Page Up / Down** cycles groups and **Shift** cycles individual materials. Plain wall lockers keep their original grid. The host can turn off **Include regular lockers with sorting labels**. Open an older dedicated 0.5.0 locker and press F4 to switch it to the new editor.

### Dock unloader

Build a **Dock unloader** on a wall in the same base as a moonpool or Seatruck dock. It costs two titanium. Open it and press **F4** to select **Prawn**, **Seatruck** or **Prawn and Seatruck**.

- Dock the Prawn in a moonpool. For a Seatruck with trailers, use the expanded dock. A regular moonpool disconnects the cargo trailers. The unloader supports Storage and Fabricator lockers and a Prawn carried in the Docking Module.
- Only crafting materials move. Gear, upgrades, installed arms, fish and batteries stay put. End a Seatruck locker name with `*` to skip it. The dock must be settled, unoccupied and in sorting range. In co-op, transfers pause while a player is joining.
- The closest available unloader accepts one item at a time. Closed unloaders forward supplies to matching receivers. Turn off **Sort cargo after unloading** to keep everything in the buffer, or turn off **Unload docked vehicles** to stop collection. Full or unavailable storage leaves the item where it is.

### Bulk crafting

Hover over a recipe in a standard Fabricator and scroll to select a quantity. The tooltip shows total output and ingredients. Click to start or **Shift-click** for the host limit, ten crafts by default. Each craft pays its own cost. The next one waits for pickup, power and ingredients. Leave room in your backpack for transfers from nearby lockers. Close the menu or press **Escape** to stop future crafts. A limit of one disables batches. Fabricator speed has its own setting.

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

Craft the MK2 modules at the **Modification Station**. Use **Upgrades** in a fabricator, Seatruck fabricator or Vehicle Upgrade Console for the other three. Each item takes five seconds at normal speed. Items use familiar in-game upgrade models and icons. Check the names and descriptions to tell them apart.

Only the fastest drive applies. Drives add 20% propulsion power use by default. With a regulator, the combined draw is 90% of the original. Load, drag and boost still affect travel speed. In solo with Sea Truck Speed Mod BZ 2.2.2, its speed and power cost apply until you install a drive. A drive takes over both, so MK1 may feel slower than your previous settings.

## Settings and shortcuts

Use **Options → BZ Mods**. In co-op the host sets the 72 built-in rules. Guests receive them on join, reconnect and each change. Guest controls are read-only. You can also edit `%LOCALAPPDATA%\BelowZeroCoopMods\Coop.cfg` on the host. Save the complete file with all keys. The plugin checks it once per second and keeps the last valid settings if an edit is invalid. Complete settings files from earlier releases through 0.8.0 upgrade automatically. Solo uses `Solo.cfg` and ignores co-op-only settings.

- **Quick Store** — Open a built locker and press **B** to store up to 24 matching material items. Press **B** again to stop. It skips quick slots and keeps tools, batteries, food and equipment in your bag. A conflicting game binding takes priority.
- **Dynamic Scanner Blips** — Scanner Room markers gradually shrink and fade between 15 and 125 m. The scanner still decides which resources are visible.
- **PDA and vitals** — In **Options → Mods**, enable the in-game clock in the inventory heading or keep numbers visible on the health, food and water meters. The clock starts on and hides if the translated heading is too wide. Persistent numbers start off. These two settings belong to a separate standard Nautilus mod.

- Select a label to open a locker. Hold **Left Ctrl** for ordinary labels or use **F4** in a dedicated locker.
- Press **P** to pick up one visible loose item within 3 m using the normal interaction.
- Set minimum Seatruck acceleration to increase speed even without a drive. The higher value wins. Extra power use applies above 100%.
- A standard base fabricator can pull missing ingredients from closed lockers in the same base within 30 m. End a locker label with `*` to exclude it. Set the range to 0 to disable this feature. Leave space in your bag. Closing the menu, changing settings or losing access stops the craft. Items already transferred stay in your bag. Make intermediate ingredients separately.
- The host controls fog, reveal distance, transparency and coordinate display for the optional map. Explored areas and key bindings stay local. The map's multiplayer storage can share exploration across worlds on the same PC.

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

A previous 0.8.0 headless Steam run reached the multiplayer menu and passed local Steam socket checks. Joins between two real Steam accounts, gameplay, save loading and visual layout still need a live check. To remove the pack, return to Solo first and back up affected worlds. Move `BepInEx\plugins\BelowZeroSolo\BelowZeroSolo.dll` and `%APPDATA%\.botbenson\Subnautica Below Zero\Game\Plugins\BelowZeroCoopMods.dll` outside their plugin folders. If you also want to remove PDA and vitals, move the `BelowZeroReadouts` folders out of the solo and co-op plugin directories. Restore a pre-mod save before continuing without the pack.
