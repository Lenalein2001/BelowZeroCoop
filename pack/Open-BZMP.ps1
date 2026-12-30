#requires -Version 5.1
param(
    [string]$Launcher = "$env:USERPROFILE\Downloads\Subnautica.Multiplayer.exe",
    [string]$GameDir = '',
    [switch]$CheckOnly,
    [switch]$Share
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Switch-BZ.ps1"
$game = Find-BZGame $GameDir
$Launcher = [IO.Path]::GetFullPath($Launcher)
$helper = Join-Path $PSScriptRoot BZCoopLauncher.exe
$sync = Join-Path $PSScriptRoot BZModSync.exe
if ($Share -and $CheckOnly) { throw 'Choose either Share or CheckOnly.' }
if ($Share) {
    if (!(Test-BZPath $sync) -or [Reflection.AssemblyName]::GetAssemblyName($sync).FullName -notlike 'BZModSync, Version=0.14.0.0,*') {
        throw 'Extract the full 0.14.0 package and run Install.cmd first.'
    }
    & $sync host $game
    if ($LASTEXITCODE -eq 1) { 'Sharing settings unchanged.'; return }
    if ($LASTEXITCODE) { throw 'Could not approve this mod profile.' }
    return
}
Confirm-BZMultiplayer
foreach ($pair in @(
    @{ Path=$Launcher; Hash='3E7B093CE44BF6D783C044F91653EC17D2554C01394F1EFA225CF8E3FBABBEF0' }
    @{ Path="$BZMultiplayer\Dependencies\0Harmony.dll"; Hash='E96FC01100B6BBDC094B900EFE47850CF97AA9DF7C6A78CBE723B1DECF5A506A' }
)) {
    if (!(Test-BZPath $pair.Path) -or (Get-FileHash -LiteralPath $pair.Path).Hash -ne $pair.Hash) {
        throw "Expected an original BZ Multiplayer 3.0.5 file at $($pair.Path). Check the version and path."
    }
}
foreach ($component in @(
    @{ Path=$helper; Name='BZCoopLauncher, Version=3.0.5.0,*' }
    @{ Path=$sync; Name='BZModSync, Version=0.14.0.0,*' }
    @{ Path="$BZMultiplayer\Plugins\BelowZeroCoopMods.dll"; Name='BelowZeroCoopMods, Version=0.14.0.0,*' }
)) {
    if (!(Test-BZPath $component.Path) -or [Reflection.AssemblyName]::GetAssemblyName($component.Path).FullName -notlike $component.Name) {
        throw 'Extract the full 0.14.0 package and run Install.cmd first.'
    }
}
$storage = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\BepInEx'
$managed = Join-Path $storage 'plugins'
if (!$CheckOnly -and (Test-BZPath "$storage\Sync\Pending.bin")) {
    & $sync review $game
    if ($LASTEXITCODE) { throw 'No new mods enabled. Use Local BZ Mods to discard the download.' }
}
if ($CheckOnly) { & $sync check $game }
else { & $sync prepare $game }
if ($LASTEXITCODE) { throw 'Check the co-op profile before starting BZ.' }
if (Test-BZPath "$storage\Sync\Current.txt") {
    $current = [IO.File]::ReadAllText("$storage\Sync\Current.txt")
    if ($current -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Invalid co-op profile. Choose Use Local BZ Mods.' }
    $managed = Join-Path $storage "Sync\Profiles\$current\plugins"
}
$bep = & $sync runtime $game
if ($LASTEXITCODE -or !$bep) { throw 'Check the co-op libraries or run Join BZ Mods again.' }
$nautilus = Join-Path $bep 'plugins\Nautilus\Nautilus.dll'
$profile = @()
if (Test-BZPath $nautilus) {
    $digest = (Get-FileHash -LiteralPath $nautilus).Hash
    if ($digest -ne '5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154') {
        throw 'This co-op build requires Nautilus BZ 1.0.0-pre.57. Check the installed version.'
    }
    $profile += "Nautilus BZ 1.0.0-pre.57  $digest"
}
function Get-BZCoopLibraries([string]$Folder,[int]$Depth = 0) {
    if ($Depth -gt 8) { throw 'The co-op plugins folder is nested too deeply.' }
    foreach ($entry in Get-ChildItem -LiteralPath $Folder -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "A link needs review at $($entry.FullName)" }
        if ($entry.PSIsContainer) { Get-BZCoopLibraries $entry.FullName ($Depth + 1) }
        elseif ($entry.Extension -eq '.dll') { $entry }
    }
}
if (Test-BZPath $managed) {
    $files = @(Get-BZCoopLibraries $managed | Sort-Object Name)
    if ($files.Count -gt 128) { throw 'The co-op folder has more than 128 assemblies.' }
    $seen = @{}
    foreach ($file in $files) {
        if ($file.Length -gt 64MB) { throw "Co-op DLL exceeds 64 MiB at $($file.FullName)" }
        try { $identity = [Reflection.AssemblyName]::GetAssemblyName($file.FullName) }
        catch { throw "Expected a managed BepInEx plugin or library at $($file.FullName)" }
        if ($identity.GetPublicKeyToken().Length -gt 0) { throw "Signed library needs a compatibility review at $($file.FullName)" }
        if ($seen[$identity.Name] -or $identity.Name -in 'BelowZeroCoopMods','BelowZeroSolo','AllItems1x1','EasyCraft_BZ',
            'SeaTruckSpeedModifier_BZ','SubnauticaMap_BZ_bepinex','SubnauticaMap_BZ','Nautilus','0Harmony','BepInEx','Mono.Cecil') {
            throw "Remove the extra copy of $($identity.Name) from the co-op folder."
        }
        $seen[$identity.Name] = $true
        $profile += "$($identity.Name) $($identity.Version)  $((Get-FileHash -LiteralPath $file.FullName).Hash)"
    }
}
if ($profile.Count) {
    foreach ($lib in @(
        @{ Name='BepInEx.dll'; Hash='19EB836818955E4F86818306AAF2BAAEE989BE566D7DA697F835B429AB585149' }
        @{ Name='Mono.Cecil.dll'; Hash='7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6' }
        @{ Name='MonoMod.Utils.dll'; Hash='9D1495F147AC93C4F81F84538C1A326E8F8A6AEFC78D6289D798F3CE1162C5E9' }
    )) {
        $path = Join-Path $bep "core\$($lib.Name)"
        if (!(Test-BZPath $path) -or (Get-FileHash -LiteralPath $path).Hash -ne $lib.Hash) {
            throw "Check your BepInEx 5.4.23.5 installation. Expected the original $($lib.Name)."
        }
    }
}
if ($CheckOnly) {
    Invoke-BZProfile Status $game $env:LOCALAPPDATA $BZBuild $BZSteamHash $BZCoopHash
    Show-BZNetworkStatus
    "Active co-op plugin folder is $managed"
    if ($profile.Count) { 'Compare these files with the host.'; $profile }
    else { 'No additional co-op plugins found.' }
    'PASS launcher, multiplayer files, adapter and co-op plugin'
    return
}
Invoke-BZProfile Coop $game $env:LOCALAPPDATA $BZBuild $BZSteamHash $BZCoopHash
& $helper --launcher $Launcher
if ($LASTEXITCODE) { throw 'Could not open BZ Multiplayer. Check the message above.' }
