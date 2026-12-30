#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$GameDir,
    [Parameter(Mandatory)][string]$ScratchRoot,
    [Parameter(Mandatory)][string]$OutputPath,
    [switch]$CompileOnly
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$bin="$root\src\bin"
$helper="$bin\BZModSync\Release\net472\BZModSync.exe"
$stage=Join-Path $ScratchRoot ('seed-'+[guid]::NewGuid().ToString('N').Substring(0,8))
$storage="$stage\local\BelowZeroCoopMods\BepInEx"
$pack="$storage\Sync\Standard.bzpack"
$plugins="$stage\roam\.botbenson\Subnautica Below Zero\Game\Plugins"
$hud="$storage\plugins\BelowZeroReadouts"
foreach($path in $plugins,$hud) { [void][IO.Directory]::CreateDirectory($path) }
Copy-Item -LiteralPath "$bin\BelowZeroCoopMods\Release\net472\BelowZeroCoopMods.dll" -Destination $plugins
Copy-Item -LiteralPath "$bin\BelowZeroReadouts\Release\net472\BelowZeroReadouts.dll" -Destination $hud
# Never bundle the host's actual profile, config, saves, loader or NetBird files.
$oldLocal=$env:LOCALAPPDATA
$oldRoam=$env:APPDATA
try {
    $env:LOCALAPPDATA="$stage\local"
    $env:APPDATA="$stage\roam"
    & $helper bundle $GameDir
    if($LASTEXITCODE) { throw 'Could not verify the standard profile.' }
} finally {
    $env:LOCALAPPDATA=$oldLocal
    $env:APPDATA=$oldRoam
}
if (Test-Path -LiteralPath $OutputPath) { throw "Launcher output already exists at $OutputPath" }
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ /main:Unified `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll `
    "/out:$OutputPath" "/resource:$helper,Sync" "/resource:$pack,Standard" `
    "$PSScriptRoot\NetworkSetup.cs" "$PSScriptRoot\Unified.cs" "$PSScriptRoot\Dashboard.cs" "$PSScriptRoot\Tools.cs"
if ($LASTEXITCODE) { throw 'Shared launcher build failed.' }
if (!$CompileOnly) { & "$PSScriptRoot\Sign-Launcher.ps1" -Path $OutputPath }
Get-FileHash -LiteralPath $OutputPath
