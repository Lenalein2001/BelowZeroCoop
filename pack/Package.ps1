#requires -Version 5.1
param(
    [string]$ScratchRoot = "$env:TEMP\CodexTaskScratch\BelowZeroCoop",
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\SubnauticaZero',
    [string]$MpDir = "$env:APPDATA\.botbenson\Subnautica Below Zero\Game",
    [string]$LegacyRoot,
    [string]$OutputDir = (Join-Path $PSScriptRoot 'out')
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\tests\Test.ps1" -GameDir $GameDir -MpDir $MpDir -ScratchRoot $ScratchRoot
& "$PSScriptRoot\tests\Art.ps1" -GameDir $GameDir -MpDir $MpDir
& "$PSScriptRoot\tests\Profile.ps1" -ScratchRoot $ScratchRoot
& "$PSScriptRoot\tests\VortexSwitch.ps1" -ScratchRoot $ScratchRoot -GameDir $GameDir -MpDir $MpDir
& powershell.exe -NoProfile -NonInteractive -File "$PSScriptRoot\tests\Vortex.ps1" -Helper "$PSScriptRoot\src\bin\BZModSync\Release\net472\BZModSync.exe" -ScratchRoot $ScratchRoot -Game $GameDir
if ($LASTEXITCODE) { throw 'Vortex review or sharing checks failed.' }
& "$PSScriptRoot\launcher\Test.ps1" -MpDir $MpDir -ScratchRoot $ScratchRoot
& powershell.exe -NoProfile -File "$PSScriptRoot\tests\LoaderProfile.ps1" -MpDir $MpDir -ScratchRoot $ScratchRoot -GameDir $GameDir
if ($LASTEXITCODE) { throw 'Launcher cache or profile checks failed.' }
$stage = Join-Path $ScratchRoot "package-$([guid]::NewGuid().ToString('N'))"
$out = $OutputDir
[void][IO.Directory]::CreateDirectory($stage)
[void][IO.Directory]::CreateDirectory($out)
& "$PSScriptRoot\launcher\Build.ps1" -MpDir $MpDir -OutputDir $stage
Copy-Item -LiteralPath "$PSScriptRoot\src\bin\BZModSync\Release\net472\BZModSync.exe" -Destination $stage
foreach ($file in 'Share BZ Mods.cmd','Stop Sharing BZ Mods.cmd','Use Local BZ Mods.cmd') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stage
}
foreach ($file in 'README.md','Install.cmd','Install.ps1','Switch-BZ.ps1','BZ Coop.cmd','BZ Solo.cmd','Open BZ MP.cmd','Open-BZMP.ps1','Check BZ Mods.cmd') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $stage
}
foreach ($name in 'BelowZeroCoopMods','BelowZeroSolo','BelowZeroReadouts') {
    Copy-Item -LiteralPath "$PSScriptRoot\src\bin\$name\Release\net472\$name.dll" -Destination $stage
}
$zip = "$stage.zip"
Compress-Archive -LiteralPath (Get-ChildItem -LiteralPath $stage -File).FullName -DestinationPath $zip
foreach ($previous in '0.1.0','0.2.0','0.3.0','0.4.0','0.5.0','0.6.0','0.6.1','0.7.0','0.8.0','0.9.0','0.10.0','0.11.0','0.12.0','0.13.0') {
    & "$PSScriptRoot\tests\Install.ps1" -Previous $previous -Zip $zip -ScratchRoot $ScratchRoot -GameDir $GameDir -MpDir $MpDir
}
$unified="$stage.exe"
& "$PSScriptRoot\launcher\BuildUnified.ps1" -GameDir $GameDir -ScratchRoot $ScratchRoot -OutputPath $unified
& powershell.exe -STA -NoProfile -NonInteractive -File "$PSScriptRoot\tests\Dashboard.ps1" -Launcher $unified
if($LASTEXITCODE){throw 'Launcher layout checks failed.'}
& powershell.exe -STA -NoProfile -NonInteractive -File "$PSScriptRoot\tests\HostSettings.ps1" -Launcher $unified -ScratchRoot $ScratchRoot
if($LASTEXITCODE){throw 'Launcher settings checks failed.'}
$legacyArgs=@()
if($LegacyRoot){$legacyArgs=@('-LegacyRoot',$LegacyRoot)}
$evidence=& powershell.exe -NoProfile -NonInteractive -File "$PSScriptRoot\tests\Unified.ps1" -GameDir $GameDir -MpDir $MpDir -ScratchRoot $ScratchRoot -Launcher $unified -CheckSteamSync @legacyArgs
$code=$LASTEXITCODE
$evidence | Where-Object { $_ -match '^PASS |^Unified launcher fixture' }
if ($code -or !($evidence -match '^PASS unified launcher') -or !($evidence -match '^PASS launcher actions') -or
    !($evidence -match '^PASS bare Steam') -or !($evidence -match '^PASS all 26 publisher') -or
    !($evidence -match '^PASS missing game executable') -or !($evidence -match '^PASS offscreen folder') -or
    !($evidence -match '^PASS recent check reused') -or !($evidence -match '^PASS offscreen setup-play') -or
    !($evidence -match '^PASS launcher forward') -or !($evidence -match '^PASS offscreen resume-update') -or
    !($evidence -match '^PASS offscreen multiplayer Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen shortcut-play Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen guest-play Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen host-again Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen shortcut-host Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen shortcut-friends Steam dispatches=1') -or
    !($evidence -match '^PASS offscreen shortcut-restore Steam dispatches=1') -or
    !($evidence -match '^PASS return from guest to hosting') -or
    !($evidence -match '^PASS cache repair') -or !($evidence -match '^PASS offline repair') -or
    !($evidence -match '^PASS offscreen second-play') -or
    !($evidence -match '^PASS update activation failure') -or
    !($evidence -match '^PASS offscreen late-play') -or !($evidence -match '^PASS offscreen repair-play') -or
    !($evidence -match '^PASS offscreen repair-decline') -or !($evidence -match '^PASS offscreen second-cancel') -or
    !($evidence -match '^PASS startup updates') -or !($evidence -match '^PASS signed update handoff') -or
    !($evidence -match '^PASS offscreen offline') -or !($evidence -match '^PASS offscreen invalid') -or
    !($evidence -match '^PASS offscreen deferred') -or
    @($evidence -match '^PASS updates ').Count -ne 2 -or
    !($evidence -match '^PASS offline check') -or !($evidence -match '^PASS managed 0.10.0 desktop') -or
    ($LegacyRoot -and !($evidence -match '^PASS BZ MP 2.2.1 to 3.0.5')) -or
    !($evidence -match '^PASS launcher rejoin') -or !($evidence -match '^PASS steamsync') -or
    !($evidence -match '^PASS offscreen launcher actions') -or !($evidence -match '^PASS one-click shortcut')) {
    throw 'Single launcher tests failed.'
}
$launcherOutput=Join-Path $out 'BelowZeroCoop-0.14.0.exe'
if (Test-Path -LiteralPath $launcherOutput) { throw "A launcher already exists at $launcherOutput." }
$publish = Join-Path $out 'BelowZeroCoopMods-0.14.0-win-x64.zip'
if (Test-Path -LiteralPath $publish) { throw "A package already exists at $publish. The tested zip remains at $zip" }
[IO.File]::Copy($zip,$publish)
[IO.File]::Copy($unified,$launcherOutput)
Get-FileHash -LiteralPath $launcherOutput,$publish
