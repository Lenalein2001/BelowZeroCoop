#requires -Version 5.1
<#
.SYNOPSIS
Check or switch Below Zero profiles with the game and multiplayer launcher closed.
.EXAMPLE
.\Switch-BZ.ps1
.EXAMPLE
.\Switch-BZ.ps1 Coop -Root 'C:\Games\Steam\steamapps\common\SubnauticaZero'
.EXAMPLE
.\Switch-BZ.ps1 Solo
.DESCRIPTION
Status reads files only. Coop backs up the verified Steam assembly, parks the
solo loader and prepares the installed BZ MP core for Steam joins. Solo
restores the original assembly and loader. Neither switch launches the game.
#>
param(
    [ValidateSet('Status','Solo','Coop')][string]$Mode = 'Status',
    [string]$Root = ''
)

# Windows PowerShell can inherit a module path from another shell.
if ($PSVersionTable.PSEdition -eq 'Desktop' -and !(Get-Command Get-FileHash -ErrorAction SilentlyContinue)) {
    Import-Module "$PSHOME\Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1" -ErrorAction Stop
}

$BZBuild = '20245197'
$BZSteamHash = '8893317746763226CF8F3976C73E8905FF52C0EA2A9D9AE09FB29FEF1B9DD93A'
$BZCoopHash = 'A29D5B635B1CA78C2923295713909173F2BEE41C2E630FB6BC13DC889A75A153'
$BZMultiplayer = Join-Path $env:APPDATA '.botbenson\Subnautica Below Zero\Game'

function Find-BZGame([string]$Folder) {
    if ($Folder) { return [IO.Path]::GetFullPath($Folder).TrimEnd('\') }
    $steam = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction Stop).SteamPath
    $libraries = [IO.File]::ReadAllText((Join-Path $steam 'steamapps\libraryfolders.vdf'))
    $games = @(foreach ($match in [regex]::Matches($libraries, '(?im)^\s*"path"\s+"([^"]+)"')) {
        $library = $match.Groups[1].Value.Replace('\\','\')
        $game = Join-Path $library 'steamapps\common\SubnauticaZero'
        if ([IO.File]::Exists("$game\SubnauticaZero.exe")) { $game }
    })
    if ($games.Count -ne 1) { throw 'Specify your Steam SubnauticaZero folder with -Root.' }
    return $games[0]
}

function Confirm-BZMultiplayer {
    foreach ($path in 'Subnautica.Loader.dll','Dependencies\Subnautica.API.dll','Dependencies\Subnautica.Server.dll',
        'Dependencies\Subnautica.Network.dll','Plugins\Subnautica.Client.dll','Plugins\Subnautica.Events.dll') {
        $file = Join-Path $BZMultiplayer $path
        if (!(Test-BZPath $file) -or [Reflection.AssemblyName]::GetAssemblyName($file).Version -ne [version]'3.0.5.0') {
            throw "Co-op requires BZ Multiplayer 3.0.5. Check $file"
        }
    }
    $core = Join-Path $BZMultiplayer 'Core\Assembly-CSharp.dll'
    if (!(Test-BZPath $core) -or (Get-FileHash -LiteralPath $core).Hash -ne $BZCoopHash) {
        throw 'This multiplayer build has different game files. Keep the current profile.'
    }
}

function Test-BZPath([string]$Path) {
    $current = $Path
    $exists = $false
    while ($current) {
        try {
            $attributes = [IO.File]::GetAttributes($current)
            if ($attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "A link or junction needs review at $current"
            }
            if ($current -eq $Path) { $exists = $true }
        }
        catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] {
            # Missing destinations are expected. Check their parents as well.
        }
        $current = [IO.Path]::GetDirectoryName($current)
    }
    return $exists
}

function Move-BZProfileEntry([string]$Source,[string]$Target) {
    if ([IO.Directory]::Exists($Source)) { [IO.Directory]::Move($Source,$Target) }
    else { [IO.File]::Move($Source,$Target) }
}

function Show-BZNetworkStatus {
    # Play in the official launcher handles service installation and upgrades.
    # Steam's direct launch doesn't run that setup. Never change services here.
    $current = "$BZMultiplayer\Core\NetBird\netbird.exe"
    $pending = "$BZMultiplayer\Core\NetBird\netbird_temp.exe"
    try {
        $service = Get-Service -Name 'Netbird' -ErrorAction SilentlyContinue
        if ($service -and $service.Status -eq 'Running' -and (Test-BZPath $current) -and
            (!(Test-BZPath $pending) -or
            [Diagnostics.FileVersionInfo]::GetVersionInfo($current).FileVersion -eq
            [Diagnostics.FileVersionInfo]::GetVersionInfo($pending).FileVersion)) {
            'NetBird is running. Steam friends can use Join Game while you host.'
            return
        }
    } catch { }
    Write-Warning 'BZ MP needs network setup. Run Open BZ MP.cmd and select Play once before using Steam joins. The official launcher may ask for administrator approval.'
}

function Invoke-BZProfile($Mode, $Root, $Storage, $Build, $CleanHash, $CoopHash,
    $MultiplayerCore = "$BZMultiplayer\Core\Assembly-CSharp.dll") {
    $ErrorActionPreference = 'Stop'
    $game = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    if ([IO.Path]::GetFileName($game) -ne 'SubnauticaZero') {
        throw 'Choose the SubnauticaZero folder in your Steam library.'
    }
    $apps = [IO.Directory]::GetParent($game).Parent.FullName
    $manifest = Join-Path $apps 'appmanifest_848450.acf'
    $assembly = Join-Path $game 'SubnauticaZero_Data\Managed\Assembly-CSharp.dll'
    $saved = Join-Path ([IO.Path]::GetFullPath($Storage)) "BelowZeroCoopMods\Solo\$Build\Assembly-CSharp.dll"
    if ($saved.StartsWith("$game\", [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The backup must be outside the game folder.'
    }
    if (!(Test-BZPath $manifest) -or !(Test-BZPath $assembly)) {
        throw 'Check the Steam library path and verify the game files in Steam.'
    }
    $acf = [IO.File]::ReadAllText($manifest)
    if ($acf -notmatch "(?m)^\s*`"buildid`"\s+`"$Build`"\s*$" -or
        $acf -notmatch '(?m)^\s*"installdir"\s+"SubnauticaZero"\s*$') {
        throw "This switch supports Steam build $Build only. Check the installed version."
    }
    $hash = (Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash
    if ($hash -notin @($CleanHash, $CoopHash)) {
        throw 'The game assembly has changed. Check your mods and Steam files.'
    }
    $hasBackup = Test-BZPath $saved
    if ($hasBackup -and (Get-FileHash -LiteralPath $saved -Algorithm SHA256).Hash -ne $CleanHash) {
        throw "The solo backup has changed. Check $saved"
    }

    $moves = @()
    $parked = 0
    $active = 0
    # BZ MP 3.0.5 checks the full path of every file beside the game before
    # loading plugins. Even an inactive winhttp.dll.solo causes recursion.
    # Put the disabled proxy inside the parked loader, preserving hard links.
    $legacy = "$game\winhttp.dll.solo"
    $migrate = Test-BZPath $legacy
    $nested = "$game\BepInEx.solo\winhttp.dll"
    if (Test-BZPath "$game\BepInEx\winhttp.dll") { throw 'Check the extra file inside BepInEx named winhttp.dll.' }
    foreach ($name in 'BepInEx','winhttp.dll','doorstop_config.ini') {
        $live = Join-Path $game $name
        $solo = "$live.solo"
        if ($name -eq 'winhttp.dll') { $solo = $nested }
        $enabled = Test-BZPath $live
        $disabled = Test-BZPath $solo
        if ($name -eq 'winhttp.dll' -and $migrate) {
            if ($disabled) { throw 'Two parked copies of winhttp.dll exist. Keep both until you check them.' }
            $disabled = $true
        }
        if ($enabled -and $disabled) {
            throw "Both $name and a parked copy exist. Resolve the duplicate before switching."
        }
        if (!$enabled -and !$disabled) { continue }
        $source = if ($enabled) { $live } else { $solo }
        if ($name -eq 'winhttp.dll' -and $migrate) { $source = $legacy }
        if ([IO.Directory]::Exists($source) -ne ($name -eq 'BepInEx')) {
            throw "Unexpected file or folder at $source"
        }
        if ($enabled) { $active++ } else { $parked++ }
        if (($Mode -eq 'Coop' -and $source -ne $solo) -or ($disabled -and $Mode -eq 'Solo')) {
            $target = if ($Mode -eq 'Coop') { $solo } else { $live }
            $move = [pscustomobject]@{ Source = $source; Target = $target }
            if ($Mode -eq 'Solo') { $moves = @($move) + $moves }
            else { $moves += $move }
        }
    }
    if (($active + $parked) -ne 0 -and $active -ne 3 -and $parked -ne 3) {
        throw 'Incomplete solo loader. Keep BepInEx, winhttp.dll and doorstop_config.ini together, all active or all parked.'
    }
    if ($Mode -ne 'Solo') {
        foreach ($file in [IO.Directory]::EnumerateFiles($game)) {
            $leaf = [IO.Path]::GetFileName($file)
            if ($leaf -in 'winhttp.dll','winhttp.dll.solo') { continue }
            if ($file -match 'winhttp' -or $leaf -match '^o(?:.{0,4}$|....e(?:.{0,2}$|..x))') {
                throw "BZ Multiplayer 3.0.5 can stop at startup with this file in the game folder. Check $file"
            }
        }
    }
    if ($Mode -eq 'Status') {
        if ($hash -eq $CleanHash) { 'Steam assembly' } else { 'Multiplayer assembly' }
        "Solo loader entries active $active, parked $parked"
        if ($migrate) { 'Run BZ Coop.cmd before starting Steam to finish parking the old solo loader.' }
        if ($hasBackup) { "Verified backup at $saved" } else { 'No backup yet' }
        return
    }
    if (Get-Process -Name 'SubnauticaZero','Subnautica.Multiplayer','BZCoopLauncher' -ErrorAction SilentlyContinue) {
        throw 'Close Below Zero and the multiplayer launcher, then try again.'
    }
    if (!$hasBackup -and $hash -eq $CoopHash) {
        if ($Mode -eq 'Coop' -and !$active -and !$parked) {
            # A stock BZ MP guest may already have the multiplayer assembly.
            # There is no solo loader or verified Steam file to park here.
            'Multiplayer is already active. No solo files were changed.'
            Show-BZNetworkStatus
            return
        }
        throw 'Missing solo backup. Verify your game files in Steam first.'
    }
    if ($Mode -eq 'Coop' -and $hash -eq $CleanHash -and
        (!(Test-BZPath $MultiplayerCore) -or (Get-FileHash -LiteralPath $MultiplayerCore).Hash -ne $CoopHash)) {
        throw 'Check the BZ MP 3.0.5 installation before preparing Steam joins.'
    }
    if (!$hasBackup -and $Mode -eq 'Coop') {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved))
        [IO.File]::Copy($assembly, $saved)
        if ((Get-FileHash -LiteralPath $saved -Algorithm SHA256).Hash -ne $CleanHash) {
            throw "Backup verification failed. Check $saved"
        }
    }

    $done = @()
    $stage = $null
    try {
        $desired = if ($Mode -eq 'Coop') { $CoopHash } else { $CleanHash }
        if ($hash -ne $desired) {
            $from = if ($Mode -eq 'Coop') { $MultiplayerCore } else { $saved }
            $candidate = "$assembly.$([guid]::NewGuid()).tmp"
            [IO.File]::Copy($from, $candidate)
            $stage = $candidate
            if ((Get-FileHash -LiteralPath $stage -Algorithm SHA256).Hash -ne $desired) {
                throw 'Could not verify the selected game assembly.'
            }
        }
        foreach ($move in $moves) {
            Move-BZProfileEntry $move.Source $move.Target
            $done = @($move) + $done
        }
        if ($stage) {
            if ((Get-FileHash -LiteralPath $assembly -Algorithm SHA256).Hash -ne $hash -or
                (Get-FileHash -LiteralPath $saved -Algorithm SHA256).Hash -ne $CleanHash) {
                throw 'The game assembly changed during the switch. Try again.'
            }
            [IO.File]::Replace($stage, $assembly, "$stage.previous")
            $stage = $null
            try { [IO.File]::Delete("$candidate.previous") }
            catch { Write-Warning "The previous assembly remains at $candidate.previous" }
        }
    }
    catch {
        foreach ($move in $done) {
            try { Move-BZProfileEntry $move.Target $move.Source }
            catch { Write-Warning "Could not put $($move.Target) back. Check both paths." }
        }
        throw
    }
    finally {
        if ($stage) { [IO.File]::Delete($stage) }
    }
    if ($Mode -eq 'Solo') { 'Solo is ready. Open Below Zero through Steam.' }
    else {
        'Steam will start Below Zero in co-op mode.'
        Show-BZNetworkStatus
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        $ErrorActionPreference = 'Stop'
        $game = Find-BZGame $Root
        if ($Mode -eq 'Coop') {
            Confirm-BZMultiplayer
            $plugin = "$BZMultiplayer\Plugins\BelowZeroCoopMods.dll"
            if (!(Test-BZPath $plugin) -or [Reflection.AssemblyName]::GetAssemblyName($plugin).FullName -notlike 'BelowZeroCoopMods, Version=0.13.0.0,*') {
                throw 'Install Below Zero co-op mods 0.13.0 first.'
            }
        }
        Invoke-BZProfile $Mode $game $env:LOCALAPPDATA $BZBuild $BZSteamHash $BZCoopHash
    }
    catch {
        Write-Host "Couldn't switch or check the profile. $($_.Exception.Message)"
        exit 1
    }
}

