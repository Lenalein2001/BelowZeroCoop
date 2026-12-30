# Building launcher updates

Version 0.12.0 introduced updates through Steam friends. From 0.13.0 onward the launcher checks the [public release repository](https://github.com/Lenalein2001/BelowZeroCoop) before normal startup and shortcut play. A host running the new signed version can still send it to an older friend who uses **Join Game** without opening the launcher first.

## Make a release

1. Bump the three-part version. Keep `Directory.Build.props` and `launcher/NetworkSetup.cs` in step. Update the profile switch, installer, backup hash tables, tests and packaging entries for the previous release. Never issue different files under an existing version.
2. Run `Package.ps1` from the pack workspace with its usual game, MP and scratch arguments. The release builder appends a signed receipt to the EXE. The tests use the exact resulting bytes on Windows .NET and the game's Mono runtime.
3. Before publishing, run `launcher\Stage-Release.ps1 -Launcher <path-to-versioned-exe> -Stage <fresh-directory>` under Windows PowerShell with the build outputs still in place. Review the printed resource inventory and hashes. The stage contains the exact signed `BelowZeroCoop.receipt` from the end of the EXE. The script makes no network changes.
4. For an authorized release, use the `BelowZeroCoop` repository. Commit the new binary receipt with a verified signature. Sign a tag named `vX.Y.Z` on that commit. Push the tag first. Publish the exact tested `BelowZeroCoop-X.Y.Z.exe` as the only downloadable asset on that release. Check GitHub's file size and SHA-256 digest and verify the tag and commit. Don't publish the settings, private pack workspace or local archive.
5. After the EXE is reachable, fast-forward `main` to the verified commit. Pushing `main` switches the startup channel. Confirm the raw receipt matches the signed EXE. Run `tests\OnlineStartup.ps1 -Launcher <path> -Fixture <completed-Unified-fixture>` in a separate Windows PowerShell process with the game closed. It uses a disposable installation and the test wrapper reporting the previous version to check the real download and restart. CDN caches can take a few minutes to refresh. Never replace an already published version.
6. Open the launcher on the host PC with Below Zero closed. Previous desktop shortcuts follow the new release. Keep older builds for recovery and upgrade tests.

## Startup channel

The only version source is the [signed receipt on main](https://raw.githubusercontent.com/Lenalein2001/BelowZeroCoop/main/BelowZeroCoop.receipt). No account, token or personal data is needed. The check has a six-second budget. A valid newer receipt supplies a version and digest. The launcher computes the tagged EXE address locally. It restricts HTTPS redirects to GitHub's repository and release asset hosts. A temporary download failure can retry once within the 90-second download budget. The signed size, whole image and embedded receipt must agree.

Use `--update` for unattended online preparation. Use `--prepare` for a specific local or already staged build and `--check` for read-only inspection. The update check is skipped for an active restart request, service repair or a game that's still running. **Setup → Check for updates** retries an interrupted installation. Save or reload pending host settings first. If a host is still running the older build, that host needs to update before a newer guest can join.

## Release identity

The release key is the named, non-exportable signing key `BelowZeroCoopMods.Release.v1` in the build user's Windows software key storage provider. Only the public key in `src/Coop/LauncherRelease.cs` ships to players. Protect the Windows account and the build machine. Losing the key requires distributing a new trusted launcher. There is no automatic trust of replacement keys. This is an application-level signature. Windows may still show an unknown publisher.

The signed statement is 56 bytes. It contains a fixed 16-byte product and format tag, a little-endian release number (major × 1,000,000 + minor × 1,000 + patch), the original EXE length and its SHA-256 digest. RSA-3072 with SHA-256 and PKCS#1 v1.5 signs the statement. The 384-byte signature and statement form a 440-byte receipt. Never change the signed file after packaging.

## Compatibility and recovery

Keep the Steam session version 3 handshake, the receipt, the previous release's startup arguments, and the five-minute rejoin record compatible. A signed executable is a separate transfer from ModSet. The game validates the receipt before allocating space, requests fixed-size blocks, verifies the full image and stages it under `%LOCALAPPDATA%\BelowZeroCoopMods\Updates`. Only the launcher starts the verified build from the corresponding `Shared` version folder. It holds a read lock on that file through process creation.

`--check` follows the active receipt without applying a pending file. `--prepare` installs a verified pending release with the game closed. The launcher records an attempted digest before handing off and activates the new receipt, local launcher pin and profile in a single setup transaction. After a failed attempt, reopening the prior launcher keeps the previous version usable. A new complete Steam transfer enables a retry.
