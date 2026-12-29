param(
    [Parameter(Mandatory)] [string] $MpDir,
    [Parameter(Mandatory)] [string] $ScratchRoot,
    [string] $Launcher = ''
)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $ScratchRoot 'launcher'
& "$PSScriptRoot\Build.ps1" -MpDir $MpDir -OutputDir $dir
& "$dir\BZCoopLauncher.exe" | Out-Null
if ($LASTEXITCODE -ne 2) { throw 'Missing launcher argument must fail.' }
& "$PSScriptRoot\Build.ps1" -MpDir $MpDir -OutputDir $dir -OfflineTest
if (!$Launcher) { $Launcher = Join-Path $ScratchRoot Subnautica.Multiplayer.exe }
if (!(Test-Path -LiteralPath $Launcher)) { $Launcher = "$env:USERPROFILE\Downloads\Subnautica.Multiplayer.exe" }
& "$dir\OfflineTest.exe" $Launcher "$ScratchRoot\details-us.reply" $MpDir
if ($LASTEXITCODE) { throw 'Offline decoder tests failed.' }
