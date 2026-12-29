# Below Zero Co-op 0.12.0

Steam friends can now update their launcher when they join you.

## Before you update

- Close Below Zero and the old launcher. Everyone needs to run `BelowZeroCoop-0.12.0.exe` once. Earlier versions can't receive updates.

## Added

- Open a new signed release on the host PC and start a world. Guests get it automatically through **Join Game** in Steam.
- Choose **Yes** to restart and rejoin, or **No** to install the update the next time you open the launcher.
- Your desktop shortcut and original 0.12.0 download open the latest installed release.

## Security

- The launcher verifies the pack creator's signature, version and file contents before installing an update. A host can't use this channel to substitute an unsigned program or downgrade your launcher.
- The host still controls gameplay and supported live settings. You'll still be asked before enabling unfamiliar plugins.

## Known issues

- Both players need working Steam friend joins. If an incompatible game update prevents startup, you may need a new copy of the launcher.
- Joining from two separate Steam accounts still needs a live test.
