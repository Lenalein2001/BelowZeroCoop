# Below Zero Co-op 0.10.0

You can now restart and rejoin your Steam friend from the main menu after downloading mods.

## Before you update

- Close Below Zero and BZ MP. Everyone should run `BelowZeroCoop-0.10.0.exe` once with BZ MP 3.0.5 installed. Hosts and guests use the same file.

## Added

- Choose **Play when ready** during setup or **Create shortcut** for one-click starts from your desktop.
- Use **Open mods folder** and **Check setup** to add and check extra plugins.
- Accept the restart prompt to return to the same Steam session. The launcher asks before enabling unfamiliar plugins.

## Changed

- Steam joins wait for the game's NetBird connection. The launcher's local copy can handle a restart even after you move or delete the original download.
- Host settings still sync while you play. Changing a supported setting doesn't require a restart.

## Security

- The game waits for the launcher to acknowledge your choice before it exits. Rejoining checks your account, friend, session and mod profile again. The request expires after five minutes.

## Known issues

- A changed plugin set needs a game restart. If a session ends or the restart times out, select **Join Game** again in Steam.
- Joining and restarting between two real Steam accounts still need a live test.
