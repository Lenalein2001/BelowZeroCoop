#requires -Version 5.1
# Run only from Unified.ps1 inside its throwaway Steam and AppData tree.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$Scratch,
    [string]$LegacyRoot
)
$ErrorActionPreference='Stop'
if ([IO.Path]::GetFullPath($Scratch) -cne $Scratch -or (Split-Path $Scratch -Leaf) -cnotmatch '^u[0-9a-f]{8}$' -or
    $env:LOCALAPPDATA -cne "$Scratch\l" -or $env:APPDATA -cne "$Scratch\r" -or
    $Game -cne "$Scratch\steamapps\common\SubnauticaZero" -or !(Get-Command Invoke-Launcher -CommandType Function)) {
    throw 'Only use the disposable unified launcher fixture.'
}
$base=Join-Path $env:APPDATA '.botbenson\Subnautica Below Zero'
$mpRoot="$base\Game"
$profile=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods'
$active="$Game\SubnauticaZero_Data\Managed\Assembly-CSharp.dll"
$cache="$base\App\Api.json"
$original=[IO.File]::ReadAllBytes($cache)
$apiBytes=[Convert]::FromBase64String([IO.File]::ReadAllText($cache))
$exe=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Launcher))
$stream=$exe.GetManifestResourceStream('Sync')
try {
    $buffer=[IO.MemoryStream]::new()
    $stream.CopyTo($buffer)
    $helper=[Reflection.Assembly]::Load($buffer.ToArray())
} finally { $stream.Dispose(); $buffer.Dispose() }
$release=$helper.GetType('BelowZeroMods.MultiplayerRelease',$true)
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$pinFlags=[Reflection.BindingFlags]'Instance,NonPublic'
$manifest=$release.GetField('Game',$flags).GetValue($null)
function Confirm-MultiplayerFiles {
    if($manifest.Length -ne 26){throw 'Unexpected BZ MP release file count.'}
    foreach($pin in $manifest){
        $path=$pin.GetType().GetField('Path',$pinFlags).GetValue($pin)
        $expected=$pin.GetType().GetField('Hash',$pinFlags).GetValue($pin)
        if((Get-FileHash -LiteralPath (Join-Path $mpRoot $path)).Hash -cne $expected){throw "Incorrect BZ MP file $path"}
    }
    Assert-Same "$mpRoot\Core\Assembly-CSharp.dll" $active
}
Confirm-MultiplayerFiles
$validate=$release.GetMethod('Compatible',$flags)
function Test-Manifest([byte[]]$bytes) {
    $params=[object[]]::new(2)
    $params[0]=$bytes
    return $validate.Invoke($null,$params)
}
if(!(Test-Manifest $apiBytes)){throw 'Valid publisher response rejected.'}
foreach($field in 'version','prerelease','url','folder','length','duplicate','plugins','temporary'){
    $data=[Text.Encoding]::UTF8.GetString($apiBytes)|ConvertFrom-Json
    $downloads=$data.Response.Downloads
    switch($field){
        version {$data.Response.Version='99.0.0'}
        prerelease {$data.Response.IsPreRelease=$true}
        url {$downloads[0].RemoteUrl='https://invalid.invalid/wrong'}
        folder {$downloads[0].LocalPath='../outside'}
        length {$downloads[0].FileSize++}
        duplicate {$downloads[0]=$downloads[1]}
        plugins {$data.Response.Plugins=$null}
        temporary {$downloads[0]|Add-Member -Force NoteProperty TempName 'unknown.tmp'}
    }
    $json=[Text.Encoding]::UTF8.GetBytes(($data|ConvertTo-Json -Compress -Depth 40))
    if(Test-Manifest $json){throw "Unexpected publisher response accepted for $field"}
    if($field -eq 'version'){
        $higher=[Convert]::ToBase64String($json)
        [IO.File]::WriteAllText($cache,$higher)
        try{
            Invoke-Launcher '--prepare' $Game 1
            if([IO.File]::ReadAllText($cache) -cne $higher){throw 'Newer version was downgraded.'}
        } finally {[IO.File]::WriteAllBytes($cache,$original)}
    }
}
Write-Output 'PASS all 26 publisher file hashes, 8 incompatible feeds rejected and no downgrade'
# Simulate an unreachable publisher only within this test process. A verified
# install remains usable, while fresh or incomplete installs need a good feed.
$impl=$helper.GetType('BelowZeroMods.GuestSetup+MultiplayerInstall',$true)
$private=[Reflection.BindingFlags]'Instance,NonPublic'
$install=$impl.GetConstructors($private)[0].Invoke(@($Game,$false,$null))
$check=$impl.GetMethod('Manifest',$private)
$notice=$impl.GetField('notice',$private)
$stamp="$profile\Shared\BZMP-3.0.5.checked"
$oldDate=[IO.File]::GetLastWriteTimeUtc($stamp)
$oldProxy=[Net.WebRequest]::DefaultWebProxy
try {
    [Net.WebRequest]::DefaultWebProxy=[Net.WebProxy]::new('http://127.0.0.1:1')
    $check.Invoke($install,@($false))
    if($notice.GetValue($install)){throw 'Repeat setup did not use the recent check.'}
    [IO.File]::SetLastWriteTimeUtc($stamp,[DateTime]::UtcNow.AddHours(-13))
    $check.Invoke($install,@($false))
    if($notice.GetValue($install) -notlike '*verified BZ MP installation*'){throw 'Missing offline fallback.'}
    $blocked=$false
    try { $check.Invoke($install,@($true)) } catch {$blocked=$true}
    if(!$blocked){throw 'Offline incomplete setup did not stop.'}
} finally {
    [Net.WebRequest]::DefaultWebProxy=$oldProxy
    [IO.File]::SetLastWriteTimeUtc($stamp,$oldDate)
}
Write-Output 'PASS recent check reused, expired check offline fallback and incomplete installation stopped'
$sentinels=@("$mpRoot\Saves\fixture\world.txt","$mpRoot\servers.json","$mpRoot\Plugins\custom.txt","$mpRoot\Core\language.key")
foreach($path in $sentinels){
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    if(Test-Path -LiteralPath $path){throw 'Unexpected user file in test install.'}
    [IO.File]::WriteAllText($path,'en-US')
}
$bad="$mpRoot\Core\AssetBundles\ChatBox"
$missing="$mpRoot\Dependencies\System.Reflection.Emit.dll"
$solo="$profile\Solo\20245197\Assembly-CSharp.dll"
$clean=[IO.File]::ReadAllBytes($solo)
[IO.File]::WriteAllBytes($bad,[byte[]]::new(0))
[IO.File]::Move($missing,"$Scratch\held-dependency.dll")
Invoke-Launcher '--check' $Game 1
if ((Get-Item -LiteralPath $bad).Length -ne 0 -or (Test-Path -LiteralPath $missing)) {throw 'Check mode repaired files.'}
# Force a failure in the final switch after both downloaded files have been written.
[IO.File]::WriteAllText($solo,'invalid-solo-backup')
try {
    Invoke-Launcher '--prepare' $Game 1
    if ((Get-Item -LiteralPath $bad).Length -ne 0 -or (Test-Path -LiteralPath $missing)) {throw 'Rollback failed.'}
    if (!(Get-ChildItem -LiteralPath $Scratch -Filter '*.out.err'|Select-String -SimpleMatch 'solo backup has changed')) {
        throw 'Test failed before the expected rollback point.'
    }
} finally {[IO.File]::WriteAllBytes($solo,$clean)}
Invoke-Launcher '--prepare' $Game 0
Invoke-Launcher '--check' $Game 0
Confirm-MultiplayerFiles
Assert-Same "$Scratch\held-dependency.dll" $missing
if([Convert]::ToBase64String([IO.File]::ReadAllBytes($cache)) -cne [Convert]::ToBase64String($original)){throw 'Valid API cache changed.'}
Write-Output 'PASS offline check, late failure rollback, missing file and zero-byte repair, existing cache preserved'

if($LegacyRoot){
    # Use only the historical publisher files from a local backup. Never run
    # the old code or copy private preferences, credentials or save data.
    if((Get-FileHash -LiteralPath "$LegacyRoot\Game\Core\Assembly-CSharp.dll").Hash -cne
        'F5A9630CFD3F50C3A67E00170D96F2B48E05019E789443F61826EF4CF85C5B99'){throw 'Expected 2.2.1 core.'}
    $overlaid=@()
    foreach($pin in $manifest){
        $path=$pin.GetType().GetField('Path',$pinFlags).GetValue($pin)
        if(!(Test-Path -LiteralPath "$LegacyRoot\Game\$path")){continue}
        Copy-File "$LegacyRoot\Game\$path" "$mpRoot\$path"
        $overlaid+=$path
    }
    if($overlaid.Count -ne 11){throw 'Expected eleven changed multiplayer files.'}
    Copy-File "$mpRoot\Core\Assembly-CSharp.dll" $active
    [IO.File]::WriteAllText($cache,'obsolete cache')
    [IO.File]::Move($solo,"$Scratch\solo-save.dll")
    try {
        Invoke-Launcher '--prepare' $Game 0
        Invoke-Launcher '--check' $Game 0
        if(Test-Path -LiteralPath $solo){throw 'Legacy active assembly was saved as solo.'}
        Confirm-MultiplayerFiles
        $old=@(Get-ChildItem -LiteralPath "$profile\Backups\BZMP" -Directory |Where-Object {Test-Path -LiteralPath "$($_.FullName)\Steam\Assembly-CSharp.dll"})
        if($old.Count -ne 1){throw 'Expected backed up legacy assembly.'}
        Assert-Same "$($old[0].FullName)\Steam\Assembly-CSharp.dll" "$LegacyRoot\Game\Core\Assembly-CSharp.dll"
        foreach($file in $overlaid){
            Assert-Same "$($old[0].FullName)\Game\$file" "$LegacyRoot\Game\$file"
        }
    } finally {if(!(Test-Path -LiteralPath $solo)){[IO.File]::Move("$Scratch\solo-save.dll",$solo)}}
    Write-Output 'PASS BZ MP 2.2.1 to 3.0.5 with old game assembly active, all eleven originals backed up and no fake solo backup'
}
foreach($path in $sentinels){
    if([IO.File]::ReadAllText($path) -cne 'en-US'){throw 'User data changed during setup.'}
    [IO.File]::Delete($path)
}
Write-Output 'PASS preserved save, server list, language selection and custom plugin data'
