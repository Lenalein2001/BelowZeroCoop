#requires -Version 5.1
param([string]$ScratchRoot = "$env:TEMP\CodexTaskScratch\BelowZeroCoop")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\..\Switch-BZ.ps1"
$base = Join-Path $ScratchRoot "profiletests\$([guid]::NewGuid())"
$game = Join-Path $base 'steamapps\common\SubnauticaZero'
$dll = Join-Path $game 'SubnauticaZero_Data\Managed\Assembly-CSharp.dll'
$storage = Join-Path $base 'local'
$backup = Join-Path $storage 'BelowZeroCoopMods\Solo\123\Assembly-CSharp.dll'
$acf = Join-Path $base 'steamapps\appmanifest_848450.acf'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dll))
[IO.File]::WriteAllText($acf, "`"buildid`" `"123`"`n`"installdir`" `"SubnauticaZero`"")
[IO.File]::WriteAllText($dll,'coop')
$mp = (Get-FileHash -LiteralPath $dll).Hash
$core = "$base\multiplayer.dll"
[IO.File]::Copy($dll,$core)
[IO.File]::WriteAllText($dll,'solo')
$clean = (Get-FileHash -LiteralPath $dll).Hash
$names = 'BepInEx','winhttp.dll','doorstop_config.ini'
[void][IO.Directory]::CreateDirectory("$game\BepInEx")
[IO.File]::WriteAllText("$game\winhttp.dll",'loader')
[IO.File]::WriteAllText("$game\doorstop_config.ini",'config')
function Switch-Fixture($Action) {
    Invoke-BZProfile $Action $game $storage '123' $clean $mp $core
}
function Reject-Fixture($Action,$Message) {
    try { Switch-Fixture $Action }
    catch {
        if ($_.Exception.Message -like $Message) { return }
        throw
    }
    throw "Expected an error matching $Message"
}
function Assert-Names($Suffix) {
    foreach ($name in $names) {
        if ($Suffix -and $name -eq 'winhttp.dll') {
            if ([IO.File]::ReadAllText("$game\BepInEx.solo\winhttp.dll") -ne 'loader' -or
                @([IO.Directory]::EnumerateFiles($game) | Where-Object { $_ -match 'winhttp' }).Count) {
                throw 'Parked proxy still conflicts with the BZ MP startup check.'
            }
            continue
        }
        if (!(Test-Path -LiteralPath "$game\$name$Suffix")) { throw "Missing $name$Suffix" }
    }
}
foreach ($name in $names) { Move-Item -LiteralPath "$game\$name" -Destination "$base\$name.saved" }
[IO.File]::WriteAllText($dll,'coop')
Switch-Fixture Coop
[void][IO.Directory]::CreateDirectory("$game\BepInEx\plugins")
Switch-Fixture Coop
if ([IO.Directory]::Exists("$game\BepInEx")) { throw 'Empty destination still blocks a stock MP guest.' }
Reject-Fixture Solo 'Missing solo backup*'
if ([IO.File]::Exists($backup) -or [IO.File]::ReadAllText($dll) -ne 'coop') { throw 'Incorrect stock MP handling' }
[IO.File]::WriteAllText($dll,'solo')
foreach ($name in $names) { Move-Item -LiteralPath "$base\$name.saved" -Destination "$game\$name" }
"PASS stock MP guest, no solo backup fabricated, solo restore still guarded"
[IO.File]::Move("$game\winhttp.dll","$game\winhttp.dll.solo")
foreach ($action in 'Solo','Coop','Status') { Reject-Fixture $action 'Incomplete solo loader*' }
[IO.File]::Move("$game\winhttp.dll.solo","$base\loader")
Reject-Fixture Coop 'Incomplete solo loader*'
[IO.File]::Move("$base\loader","$game\winhttp.dll")
Switch-Fixture Status
Switch-Fixture Solo
if (Test-Path -LiteralPath $storage) { throw 'Unexpected backup' }
[IO.File]::WriteAllText($dll,'coop')
Reject-Fixture Solo 'Missing solo backup*'
[IO.File]::WriteAllText($dll,'solo')
[IO.File]::WriteAllText($core,'changed')
Reject-Fixture Coop 'Check the BZ MP*'
Assert-Names ''
if ([IO.File]::ReadAllText($dll) -ne 'solo') { throw 'Changed Steam assembly on invalid source' }
[IO.File]::WriteAllText($core,'coop')
& {
    function Move-BZProfileEntry($Source,$Target) {
        if ($Target -like '*doorstop_config.ini.solo') { throw 'Synthetic rename failure' }
        if ([IO.Directory]::Exists($Source)) { [IO.Directory]::Move($Source,$Target) }
        else { [IO.File]::Move($Source,$Target) }
    }
    Reject-Fixture Coop 'Synthetic rename failure'
    Assert-Names ''
}
Switch-Fixture Coop
Switch-Fixture Coop
Assert-Names '.solo'
[IO.File]::WriteAllText("$game\winhttp.dll.solo",'duplicate')
Reject-Fixture Coop 'Two parked copies*'
[IO.File]::Move("$game\winhttp.dll.solo","$base\duplicate")
[IO.File]::Move("$game\BepInEx.solo\winhttp.dll","$game\winhttp.dll.solo")
Switch-Fixture Status
if (![IO.File]::Exists("$game\winhttp.dll.solo")) { throw 'Status migrated the legacy profile.' }
Switch-Fixture Coop
Assert-Names '.solo'
[IO.File]::WriteAllText("$game\backup-winhttp.old",'unknown')
Reject-Fixture Coop 'BZ Multiplayer 3.0.5 can stop*'
[IO.File]::Move("$game\backup-winhttp.old","$base\extra")
'PASS inactive proxy migration, duplicate protection and BZ MP root file check'
if ([IO.File]::ReadAllText($dll) -ne 'coop' -or [IO.File]::ReadAllText($backup) -ne 'solo') {throw 'Steam join preparation failed'}
'PASS Steam join preparation, repeat switch, invalid core and original backup'
[IO.File]::WriteAllText("$game\winhttp.dll",'redeployed')
Reject-Fixture Solo 'Both winhttp*'
if ([IO.File]::ReadAllText("$game\winhttp.dll") -ne 'redeployed') { throw 'Lost redeployment' }
[IO.File]::Move("$game\winhttp.dll","$base\redeployed")
[IO.File]::WriteAllText($backup,'changed')
Reject-Fixture Solo 'The solo backup*'
[IO.File]::WriteAllText($backup,'solo')
[IO.File]::WriteAllText($dll,'unknown')
Reject-Fixture Solo 'The game assembly*'
Assert-Names '.solo'
[IO.File]::WriteAllText($dll,'coop')
Switch-Fixture Solo
Switch-Fixture Solo
Assert-Names ''
if ([IO.File]::ReadAllText($dll) -ne 'solo') { throw 'Restore failed' }
[IO.File]::Move($acf,"$acf.original")
[IO.File]::WriteAllText($acf,'"buildid" "999"')
Reject-Fixture Coop 'This switch supports*'
[IO.File]::Copy("$acf.original",$acf,$true)
[void](New-Item -ItemType Junction -Path "$game\BepInEx.solo" -Target $storage)
Reject-Fixture Coop 'A link or junction*'
Assert-Names ''
[IO.Directory]::Delete("$game\BepInEx.solo",$false)
if (![IO.File]::Exists($backup)) { throw 'Link test lost the backup' }
"PASS profile checks in $base"
