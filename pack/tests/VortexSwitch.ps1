#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$ScratchRoot,
    [Parameter(Mandatory)][string]$GameDir,
    [Parameter(Mandatory)][string]$MpDir
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\..\Switch-BZ.ps1"
# All writes and renames use synthetic files. An active co-op installation
# can already have the multiplayer assembly in both locations.
if (![IO.File]::Exists("$GameDir\SubnauticaZero_Data\Managed\Assembly-CSharp.dll") -or
    (Get-FileHash -LiteralPath "$MpDir\Core\Assembly-CSharp.dll").Hash -ne $BZCoopHash) {
    throw 'Expected the Below Zero game and supported multiplayer install.'
}
$ScratchRoot = Get-BZProfilePath $ScratchRoot
[void](Test-BZPath $ScratchRoot)
$base = Join-Path $ScratchRoot "vortex-$([guid]::NewGuid().ToString('N'))"
$game = Join-Path $base 'steamapps\common\SubnauticaZero'
$dll = "$game\SubnauticaZero_Data\Managed\Assembly-CSharp.dll"
$storage = "$base\local"
$archive = "$game\BelowZeroCoop.Backups\Vortex"
$proxy = "$game\BepInEx.solo\winhttp.dll"
$marker = "$game\BepInEx\plugins\vortex.deployment.bepinex-plugin.json"
$core = "$base\coop.dll"
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dll))
[IO.File]::WriteAllText($dll,'clean')
[IO.File]::WriteAllText($core,'multiplayer')
$cleanHash = (Get-FileHash -LiteralPath $dll).Hash
$mpHash = (Get-FileHash -LiteralPath $core).Hash
[IO.File]::WriteAllText("$base\steamapps\appmanifest_848450.acf", "`"buildid`" `"$BZBuild`"`n`"installdir`" `"SubnauticaZero`"")
function Switch-Deployment($Action) {
    Invoke-BZProfile $Action $game $storage $BZBuild $cleanHash $mpHash $core
}
function Reject-Deployment($Action,$Expected) {
    try { Switch-Deployment $Action }
    catch {
        if ($_.Exception.Message -like $Expected) { return }
        throw
    }
    throw "Expected a refusal matching $Expected"
}
function Deploy-Fixture($Label) {
    [void][IO.Directory]::CreateDirectory("$game\BepInEx\plugins")
    [IO.File]::WriteAllText("$game\BepInEx\plugins\test.dll",$Label)
    [IO.File]::WriteAllText("$game\winhttp.dll","proxy-$Label")
    [IO.File]::WriteAllText("$game\doorstop_config.ini","config-$Label")
}
function Assert-Loader($Folder,$Label) {
    if ([IO.File]::ReadAllText("$Folder\BepInEx\plugins\test.dll") -ne $Label -or
        [IO.File]::ReadAllText("$Folder\winhttp.dll") -ne "proxy-$Label" -or
        [IO.File]::ReadAllText("$Folder\doorstop_config.ini") -ne "config-$Label") {
        throw "Unexpected loader contents at $Folder"
    }
}
function Write-Deployment([string]$GameId='subnauticabelowzero',[string]$Target="$game\BepInEx\plugins") {
    $data = @{version=1; gameId=$GameId; deploymentMethod='hardlink_activator'; targetPath=$Target;
        files=@(@{relPath='test.dll'})} | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText($marker,$data)
}
function Show-BZNetworkStatus { }
Deploy-Fixture original
Switch-Deployment Coop
Deploy-Fixture first
Reject-Deployment Coop 'Both BepInEx*'
[IO.File]::WriteAllText($marker,'{')
Reject-Deployment Coop 'Both BepInEx*'
Write-Deployment 'subnautica'
Reject-Deployment Coop 'Both BepInEx*'
Write-Deployment 'subnauticabelowzero' "$base\other"
Reject-Deployment Coop 'Both BepInEx*'
Write-Deployment
[IO.File]::Move($proxy,"$base\saved.dll")
Reject-Deployment Coop 'Both BepInEx*'
[IO.File]::Move("$base\saved.dll",$proxy)
Reject-Deployment Solo 'Vortex deployed*'
Switch-Deployment Status
if ([IO.Directory]::Exists($archive)) { throw 'Status created a backup.' }
Assert-Loader $game first
if ([IO.File]::ReadAllText($proxy) -ne 'proxy-original') { throw 'Status changed the parked loader.' }
'PASS status, mismatched and partial deployments'
[void][IO.Directory]::CreateDirectory("$base\outside")
foreach ($link in "$game\BelowZeroCoop.Backups","$game\BepInEx\plugins\nested") {
    [void](New-Item -ItemType Junction -Path $link -Target "$base\outside")
    Reject-Deployment Coop 'A link or junction*'
    [IO.Directory]::Delete($link,$false)
    Assert-Loader $game first
}
if (@([IO.Directory]::EnumerateFileSystemEntries("$base\outside")).Count) { throw 'Followed a link.' }
& {
    function Move-BZProfileEntry($Source,$Target) {
        if ($Target -like '*\Vortex\*\doorstop_config.ini') { throw 'Synthetic Vortex move failure' }
        if ([IO.Directory]::Exists($Source)) { [IO.Directory]::Move($Source,$Target) }
        else { [IO.File]::Move($Source,$Target) }
    }
    Reject-Deployment Coop 'Synthetic Vortex move failure'
    Assert-Loader $game first
}
'PASS backup and nested junction guard, rollback of first two moves'
foreach ($label in 'first','second') {
    if ($label -eq 'second') { Deploy-Fixture $label; Write-Deployment }
    Switch-Deployment Coop
    Switch-Deployment Coop
    $copies = @([IO.Directory]::EnumerateDirectories($archive) | Where-Object { [IO.File]::Exists("$_\winhttp.dll") })
    $expected = if ($label -eq 'first') { 1 } else { 2 }
    if ($copies.Count -ne $expected) { throw 'Expected one backup per deployment.' }
    $copy = @($copies | Where-Object { [IO.File]::ReadAllText("$_\winhttp.dll") -eq "proxy-$label" })
    if ($copy.Count -ne 1 -or [IO.Path]::GetFileName($copy[0]) -cnotmatch '^\d{8}-\d{6}-[a-f0-9]{8}$') {
        throw 'Missing unique deployment backup.'
    }
    Assert-Loader $copy[0] $label
    if ([IO.File]::ReadAllText($proxy) -ne 'proxy-original' -or
        [IO.File]::ReadAllText("$game\doorstop_config.ini.solo") -ne 'config-original' -or
        [IO.File]::ReadAllText("$game\BepInEx.solo\plugins\test.dll") -ne 'original') {
        throw 'Parked loader changed.'
    }
}
Switch-Deployment Solo
Assert-Loader $game original
if ((Get-FileHash -LiteralPath $dll).Hash -ne $cleanHash) { throw 'Steam assembly was not restored.' }
'PASS two redeployments, repeat co-op and original solo restore'

# Opening Vortex can leave a bare plugins destination beside the parked copy.
Switch-Deployment Coop
$emptyBackups = "$game\BelowZeroCoop.Backups\EmptyFolders"
$dest = "$game\BepInEx\plugins"
[void][IO.Directory]::CreateDirectory($dest)
Switch-Deployment Status
if (![IO.Directory]::Exists($dest) -or [IO.Directory]::Exists($emptyBackups)) { throw 'Status moved an empty folder.' }
[IO.File]::WriteAllText("$dest\other.dll",'keep')
Reject-Deployment Coop 'Both BepInEx*'
[IO.File]::Move("$dest\other.dll","$base\other.dll")
[IO.Directory]::Move($dest,"$base\plugins")
[void](New-Item -ItemType Junction -Path $dest -Target "$base\outside")
Reject-Deployment Coop 'A link or junction*'
[IO.Directory]::Delete($dest,$false)
[IO.Directory]::Move("$base\plugins",$dest)
& {
    function Move-BZProfileEntry($Source,$Target) {
        [IO.Directory]::Move($Source,$Target)
        if ($Target -like '*\EmptyFolders\*') { [IO.File]::WriteAllText("$Target\plugins\late.dll",'late') }
    }
    Reject-Deployment Coop 'The mod folder changed*'
}
if ([IO.File]::ReadAllText("$dest\late.dll") -ne 'late') { throw 'Lost a file created during a switch.' }
[IO.File]::Move("$dest\late.dll","$base\late.dll")
Switch-Deployment Coop
Switch-Deployment Coop
if ([IO.Directory]::Exists("$game\BepInEx") -or
    @(Get-ChildItem -LiteralPath $emptyBackups -Directory | Where-Object { [IO.Directory]::Exists("$($_.FullName)\BepInEx\plugins") }).Count -ne 1) {
    throw 'The empty Vortex destination was not safely preserved.'
}
[void][IO.Directory]::CreateDirectory("$game\BepInEx")
Switch-Deployment Solo
Assert-Loader $game original
'PASS empty Vortex folders, status, files, junctions, race rollback and solo restore'
