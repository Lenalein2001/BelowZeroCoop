#requires -Version 5.1
# Offscreen regression test for an already prepared, closed 0.14.0 installation.
# The harness exercises setup but never opens the game or requests elevation.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$ScratchRoot
)
$ErrorActionPreference='Stop'
$Launcher=(Resolve-Path -LiteralPath $Launcher).ProviderPath
if(Get-Process -Name 'SubnauticaZero','Subnautica.Multiplayer','BelowZeroCoop*','BZCoopLauncher' -ErrorAction SilentlyContinue) {
    throw 'Close the game and launcher first.'
}
$sync=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\BepInEx\Sync'
if([Reflection.AssemblyName]::GetAssemblyName($Launcher).Version -ne [version]'0.14.0.0' -or
    (Get-FileHash -LiteralPath $Launcher).Hash -cne [IO.File]::ReadAllText("$sync\Launcher.sha256")){
    throw 'Use the same 0.14.0 launcher you installed.'
}
foreach ($file in 'Rejoin.request','Rejoin.ack','Rejoin.ready'){
    if(Test-Path -LiteralPath "$sync\$file"){throw 'Finish the pending rejoin first.'}
}
if(Test-Path -LiteralPath "$sync\Pending.bin"){ throw 'Resolve the pending profile first.' }
$runtime=[IO.File]::ReadAllText("$sync\SharedRuntime.txt")
if($runtime -cnotmatch '\A[A-F0-9]{64}\z'){throw 'Invalid shared runtime.'}
$cecil="$sync\Runtime\$runtime\core\Mono.Cecil.dll"
if((Get-FileHash -LiteralPath $cecil).Hash -ne '7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6'){
    throw 'Unexpected Mono.Cecil build.'
}
foreach($flag in '--check','--network-check'){
    $result=Start-Process -FilePath $Launcher -ArgumentList $flag -Wait -WindowStyle Hidden -PassThru
    if($result.ExitCode -ne 0){throw "$flag failed. Check this installation before testing."}
}
$dir=Join-Path $ScratchRoot ('offscreen-'+[guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($dir)
[IO.File]::Copy($cecil,"$dir\Mono.Cecil.dll")
$compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:exe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$dir\Mono.Cecil.dll" "/out:$dir\LauncherSmoke.exe" "$PSScriptRoot\LauncherSmoke.fixture"
if($LASTEXITCODE){throw 'Launcher probe did not build.'}
& "$dir\LauncherSmoke.exe" $Launcher
if($LASTEXITCODE){throw 'Launcher probe failed.'}
