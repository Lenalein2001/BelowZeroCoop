#requires -Version 5.1
param(
    [ValidateSet('0.1.0','0.2.0','0.3.0','0.4.0','0.5.0','0.6.0','0.6.1','0.7.0','0.8.0','0.9.0','0.10.0','0.11.0','0.12.0','0.13.0')][string]$Previous = '0.13.0',
    [Parameter(Mandatory=$true)][string]$Zip,
    [Parameter(Mandatory=$true)][string]$ScratchRoot,
    [Parameter(Mandatory=$true)][string]$GameDir,
    [Parameter(Mandatory=$true)][string]$MpDir
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\..\Switch-BZ.ps1"
$testDir = Join-Path $ScratchRoot "i-$([guid]::NewGuid().ToString('N').Substring(0,10))"
$unpack = "$testDir\files"
$testGame = "$testDir\steamapps\common\SubnauticaZero"
$testMp = "$testDir\roam\.botbenson\Subnautica Below Zero\Game"
$testDll = "$testGame\SubnauticaZero_Data\Managed\Assembly-CSharp.dll"
$actualBep = "$GameDir\BepInEx"
if (![IO.File]::Exists("$actualBep\core\BepInEx.dll")) { $actualBep += '.solo' }
$sourceGameAssembly = "$GameDir\SubnauticaZero_Data\Managed\Assembly-CSharp.dll"
$sourceGameHash = (Get-FileHash -LiteralPath $sourceGameAssembly).Hash
if ($sourceGameHash -eq $BZCoopHash) {
    $verifiedSteamAssembly = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\Solo\20245197\Assembly-CSharp.dll'
    if (!(Test-BZPath $verifiedSteamAssembly) -or (Get-FileHash -LiteralPath $verifiedSteamAssembly).Hash -ne $BZSteamHash) {
        throw 'A verified original Steam assembly is required for the installer fixture.'
    }
    $sourceGameAssembly = $verifiedSteamAssembly
    $sourceGameHash = $BZSteamHash
}
if ($sourceGameHash -ne $BZSteamHash) { throw 'Installer fixture source must be the verified Steam assembly.' }
$oldRoaming = $env:APPDATA
$oldLocal = $env:LOCALAPPDATA
function Copy-BZFixtureFile([string]$InputFile,[string]$OutputFile) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputFile))
    [IO.File]::Copy($InputFile,$OutputFile)
}
function Confirm-BZCopy([string]$Actual,[string]$Expected) {
    if ((Get-FileHash -LiteralPath $Actual).Hash -ne (Get-FileHash -LiteralPath $Expected).Hash) {
        throw "Different contents at $Actual"
    }
}
try {
    Expand-Archive -LiteralPath $Zip -DestinationPath $unpack
    $expected = 'BelowZeroCoopMods.dll','BelowZeroSolo.dll','BZ Coop.cmd','BZ Solo.cmd','Install.ps1','Install.cmd','README.md','Switch-BZ.ps1'
    $expected += 'Open BZ MP.cmd','Open-BZMP.ps1','BZCoopLauncher.exe','Check BZ Mods.cmd','BelowZeroReadouts.dll'
    $expected += 'BZModSync.exe','Share BZ Mods.cmd','Stop Sharing BZ Mods.cmd','Use Local BZ Mods.cmd'
    Confirm-BZCopy "$unpack\BZModSync.exe" "$PSScriptRoot\..\src\bin\BZModSync\Release\net472\BZModSync.exe"
    if (Compare-Object $expected (Get-ChildItem -LiteralPath $unpack -Force).Name) { throw 'Unexpected zip contents' }
    foreach ($name in 'BelowZeroCoopMods','BelowZeroSolo','BelowZeroReadouts') {
        Confirm-BZCopy "$unpack\$name.dll" "$PSScriptRoot\..\src\bin\$name\Release\net472\$name.dll"
    }
    $env:APPDATA = "$testDir\roam"
    $env:LOCALAPPDATA = "$testDir\local"
    Copy-BZFixtureFile $sourceGameAssembly $testDll
    $apps = [IO.Directory]::GetParent($GameDir).Parent.FullName
    Copy-BZFixtureFile "$apps\appmanifest_848450.acf" "$testDir\steamapps\appmanifest_848450.acf"
    Copy-BZFixtureFile "$actualBep\core\BepInEx.dll" "$testGame\BepInEx\core\BepInEx.dll"
    foreach ($path in 'Subnautica.Loader.dll','Dependencies\0Harmony.dll','Dependencies\Subnautica.API.dll','Dependencies\Subnautica.Server.dll',
        'Dependencies\Subnautica.Network.dll','Plugins\Subnautica.Client.dll','Plugins\Subnautica.Events.dll','Core\Assembly-CSharp.dll') {
        Copy-BZFixtureFile "$MpDir\$path" "$testMp\$path"
    }
    [IO.File]::WriteAllText("$testGame\winhttp.dll",'fixture')
    [IO.File]::WriteAllText("$testGame\doorstop_config.ini",'fixture')
    $solo = "$testGame\BepInEx\plugins\BelowZeroSolo\BelowZeroSolo.dll"
    $coop = "$testMp\Plugins\BelowZeroCoopMods.dll"
    [IO.File]::WriteAllText($coop,'preserve me')
    $collision = $false
    try { & "$unpack\Install.ps1" -GameDir $testGame -Install Both }
    catch {
        if ($_.Exception.Message -notlike 'A different plugin*') { throw }
        $collision = $true
    }
    if (!$collision -or [IO.File]::Exists($solo) -or [IO.File]::ReadAllText($coop) -ne 'preserve me') { throw 'Collision handling failed' }
    [IO.File]::Move($coop,"$testDir\conflict")
    $api = "$testMp\Dependencies\Subnautica.API.dll"
    [IO.File]::Move($api,"$testDir\api")
    $unsupported = $false
    try { & "$unpack\Install.ps1" -GameDir $testGame -Install Both }
    catch {
        if ($_.Exception.Message -notlike 'Co-op requires*') { throw }
        $unsupported = $true
    }
    if (!$unsupported -or [IO.File]::Exists($solo)) { throw 'Missing API handling failed' }
    [IO.File]::Move("$testDir\api",$api)
    $legacyDir = "$testDir\old"
    Expand-Archive -LiteralPath "$PSScriptRoot\..\out\BelowZeroCoopMods-$Previous-win-x64.zip" -DestinationPath $legacyDir
    Copy-BZFixtureFile "$legacyDir\BelowZeroSolo.dll" $solo
    Copy-BZFixtureFile "$legacyDir\BelowZeroCoopMods.dll" $coop
    $backup = "$testDir\local\BelowZeroCoopMods\Backups\$Previous"
    [IO.File]::WriteAllText("$testDir\blocked",'preserve')
    Copy-BZFixtureFile "$testDir\blocked" "$backup\BelowZeroCoopMods.dll"
    try {
        & "$unpack\Install.ps1" -GameDir $testGame
        throw 'Accepted conflicting backup'
    }
    catch { if ($_.Exception.Message -notlike 'A different backup*') { throw } }
    Confirm-BZCopy "$backup\BelowZeroCoopMods.dll" "$testDir\blocked"
    [IO.File]::Move("$backup\BelowZeroCoopMods.dll","$testDir\conflicting-backup")
    $lock = [IO.File]::OpenRead($coop)
    try {
        & "$unpack\Install.ps1" -GameDir $testGame
        throw 'Replaced locked file'
    }
    catch { if ($_.Exception.InnerException -isnot [IO.IOException]) { throw } }
    finally { $lock.Dispose() }
    Confirm-BZCopy $solo "$legacyDir\BelowZeroSolo.dll"
    Confirm-BZCopy $coop "$legacyDir\BelowZeroCoopMods.dll"
    & "$unpack\Install.ps1" -GameDir $testGame
    Confirm-BZCopy "$backup\BelowZeroSolo.dll" "$legacyDir\BelowZeroSolo.dll"
    Confirm-BZCopy "$backup\BelowZeroCoopMods.dll" "$legacyDir\BelowZeroCoopMods.dll"
    & "$unpack\Install.ps1" -GameDir $testGame -Install Both
    Confirm-BZCopy $solo "$unpack\BelowZeroSolo.dll"
    Confirm-BZCopy $coop "$unpack\BelowZeroCoopMods.dll"
    $launcher = Join-Path $ScratchRoot 'Subnautica.Multiplayer.exe'
    if (![IO.File]::Exists($launcher)) { $launcher = "$env:USERPROFILE\Downloads\Subnautica.Multiplayer.exe" }
    & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
    $managed = "$testDir\local\BelowZeroCoopMods\BepInEx\plugins"
    if (![IO.Directory]::Exists($managed)) { throw 'Managed folder missing' }
    foreach ($file in 'Mono.Cecil.dll','MonoMod.Utils.dll') {
        Copy-BZFixtureFile "$actualBep\core\$file" "$testGame\BepInEx\core\$file"
    }
    Copy-BZFixtureFile "$actualBep\plugins\Nautilus\Nautilus.dll" "$testGame\BepInEx\plugins\Nautilus\Nautilus.dll"
    if ($Previous -in '0.3.0','0.4.0','0.5.0','0.6.0','0.6.1','0.7.0','0.8.0','0.9.0','0.10.0','0.11.0','0.12.0','0.13.0') {
        Copy-BZFixtureFile "$legacyDir\BelowZeroReadouts.dll" "$managed\BelowZeroReadouts\BelowZeroReadouts.dll"
        Copy-BZFixtureFile "$legacyDir\BelowZeroReadouts.dll" "$testGame\BepInEx\plugins\BelowZeroReadouts\BelowZeroReadouts.dll"
    }
    & "$unpack\Install.ps1" -Install Both -GameDir $testGame
    if ($Previous -in '0.3.0','0.4.0','0.5.0','0.6.0','0.6.1','0.7.0','0.8.0','0.9.0','0.10.0','0.11.0','0.12.0','0.13.0') { Confirm-BZCopy "$backup\BelowZeroReadouts.dll" "$legacyDir\BelowZeroReadouts.dll" }
    Confirm-BZCopy "$managed\BelowZeroReadouts\BelowZeroReadouts.dll" "$unpack\BelowZeroReadouts.dll"
    Confirm-BZCopy "$testGame\BepInEx\plugins\BelowZeroReadouts\BelowZeroReadouts.dll" "$unpack\BelowZeroReadouts.dll"
    Copy-BZFixtureFile "$ScratchRoot\fixtures\Plain.dll" "$managed\Fixture\Plain.dll"
    Copy-BZFixtureFile "$ScratchRoot\fixtures\Options.dll" "$managed\Fixture\Options.dll"
    $profile = & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
    if (!($profile -match '^Nautilus BZ') -or !($profile -match '^Plain ') -or !($profile -match '^Options ')) { throw 'Plugin comparison failed' }
    Copy-BZFixtureFile "$ScratchRoot\fixtures\Plain.dll" "$managed\Same.dll"
    try {
        & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
        throw 'Duplicate assembly allowed'
    }
    catch { if ($_.Exception.Message -notlike 'Remove the extra copy*') { throw } }
    [IO.File]::Move("$managed\Same.dll","$testDir\duplicate.dll")
    $sync = "$testDir\local\BelowZeroCoopMods\BepInEx\Sync"
    $id = ($profile | Where-Object { $_ -like 'Profile SHA-256 *' } | Select-Object -First 1) -replace '^Profile SHA-256\s+',''
    if ($id -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Profile hash missing' }
    [void][IO.Directory]::CreateDirectory("$sync\Profiles\$id")
    [void][IO.Directory]::CreateDirectory("$sync\Approved")
    Copy-Item -LiteralPath $managed -Destination "$sync\Profiles\$id\plugins" -Recurse
    [IO.File]::WriteAllText("$sync\Approved\$id.txt",$id)
    [IO.File]::WriteAllText("$sync\Current.txt",$id)
    [IO.File]::WriteAllText("$sync\Pending.bin",'inert')
    [IO.File]::Move("$managed\Fixture\Options.dll","$testDir\temporary.dll")
    $check = & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
    if (!($check -match '^Options ') -or !($check -match 'ready for review') -or
        [IO.File]::ReadAllText("$sync\Pending.bin") -ne 'inert') { throw 'Preflight changed or ignored the selected profile' }
    [IO.File]::Move("$testDir\temporary.dll","$managed\Fixture\Options.dll")
    [IO.File]::Move("$sync\Current.txt","$testDir\current.txt")
    [IO.File]::Move("$sync\Pending.bin","$testDir\pending.bin")
    if ($Previous -in '0.7.0','0.8.0','0.9.0','0.10.0','0.11.0','0.12.0','0.13.0' -and $env:BZ_LOCAL_PISTOL_BUNDLE) {
        $art="$testDir\steamapps\common\Subnautica\BepInEx\plugins\TechPistol\Assets\TechPistol"
        Copy-BZFixtureFile $env:BZ_LOCAL_PISTOL_BUNDLE $art
        $preview = '' | powershell.exe -NoProfile -File "$unpack\Open-BZMP.ps1" -GameDir $testGame -Share
        $digest = ($preview | Where-Object { $_ -like 'Profile SHA-256 *' }) -replace '^Profile SHA-256\s+',''
        if ($LASTEXITCODE -or $digest -cnotmatch '\A[A-F0-9]{64}\z' -or $digest -ceq $id -or
            !($preview -match '^Artwork SHA-256') -or (Test-Path -LiteralPath "$sync\Share.txt")) { throw 'Unexpected share preview' }
        $approve = 'share ' + $digest.Substring(0,8)
        $approve | powershell.exe -NoProfile -File "$unpack\Open-BZMP.ps1" -GameDir $testGame -Share
        if ($LASTEXITCODE -or [IO.File]::ReadAllText("$sync\Share.txt") -cne $digest) { throw 'Artwork approval failed' }
        $artProfile = & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
        if (!($artProfile -match '^This profile requires the original') -or !($artProfile -match $digest)) { throw 'Different preflight profile' }
        & "$unpack\BZModSync.exe" unshare
        if ($LASTEXITCODE -or (Test-Path -LiteralPath "$sync\Share.txt")) { throw 'Could not revoke approval' }
        'PASS packaged Share command, original Tech Pistol detection, consent, preflight and revocation'
    }
    try {
        & "$unpack\Open-BZMP.ps1" -Launcher "$testDir\blocked" -GameDir $testGame -CheckOnly
        throw 'Accepted different launcher'
    }
    catch { if ($_.Exception.Message -notlike 'Expected an original BZ*') { throw } }
    if ([IO.Directory]::Exists("$testGame\BepInEx.solo")) { throw 'Read-only check changed the fixture' }
    & "$unpack\Switch-BZ.ps1" Coop -Root $testGame
    Confirm-BZCopy $testDll "$testMp\Core\Assembly-CSharp.dll"
    & "$unpack\Open-BZMP.ps1" -Launcher $launcher -GameDir $testGame -CheckOnly
    foreach ($name in 'winhttp.dll','doorstop_config.ini','BepInEx') {
        $parked = if ($name -eq 'winhttp.dll') { "$testGame\BepInEx.solo\winhttp.dll" } else { "$testGame\$name.solo" }
        if ((Test-Path -LiteralPath "$testGame\$name") -or !(Test-Path -LiteralPath $parked)) { throw "Still active $name" }
    }
    & "$unpack\Install.ps1" -GameDir $testGame -Install Solo
    & "$unpack\Switch-BZ.ps1" Solo -Root $testGame
    Confirm-BZCopy $testDll $sourceGameAssembly
    Confirm-BZCopy $solo "$unpack\BelowZeroSolo.dll"
    [IO.Directory]::Move("$testGame\BepInEx","$testDir\saved")
    foreach ($name in 'winhttp.dll','doorstop_config.ini') {
        [IO.File]::Move("$testGame\$name","$testDir\$name")
    }
    [IO.File]::Move($coop,"$testDir\first-coop.dll")
    & "$unpack\Install.ps1" -GameDir $testGame -Install Coop
    Confirm-BZCopy $coop "$unpack\BelowZeroCoopMods.dll"
    if (Test-Path -LiteralPath "$testGame\BepInEx") { throw 'Coop install created a solo loader' }
    "PASS archive, upgrade from $Previous, version guard, conflict handling and restore"
}
finally {
    $env:APPDATA = $oldRoaming
    $env:LOCALAPPDATA = $oldLocal
}
