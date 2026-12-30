#requires -Version 5.1
# Optional post-publication test. Use only a completed, disposable Unified
# fixture. An unshown wrapper reports the previous version and uses the new
# helper to fetch the public receipt. Its only possible success path is through
# the newly downloaded, verified release. It has no embedded game mod package.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$Fixture
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$Fixture=(Resolve-Path -LiteralPath $Fixture).ProviderPath
if($Fixture -notlike "$env:TEMP\CodexTaskScratch\*\u*" -or (Split-Path $Fixture -Leaf) -cnotmatch '^u[0-9a-f]{8}$'){throw 'Use a disposable Unified fixture.'}
$fixtureInfo=Get-Item -LiteralPath $Fixture
while($fixtureInfo){
    if($fixtureInfo.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked fixture path.'}
    $fixtureInfo=$fixtureInfo.Parent
}
$env:LOCALAPPDATA="$Fixture\l"
$env:APPDATA="$Fixture\r"
$game="$Fixture\steamapps\common\SubnauticaZero"
$homeDir="$env:LOCALAPPDATA\BelowZeroCoopMods"
$sync="$homeDir\BepInEx\Sync"
$old="$root\out\BelowZeroCoop-0.13.0.exe"
$version=[Reflection.AssemblyName]::GetAssemblyName($Launcher).Version.ToString(3)
$previous=Get-ChildItem -LiteralPath $Fixture -Directory -Filter 'forward-*'
if(@($previous).Count -ne 1 -or (Get-FileHash $old).Hash -cne 'FD6B2C5B5D7DB8BF4A5638BD7E60E96705C1FC8FAD8A16B9915C98C6760B2AD3'){
    throw 'Previous signed launcher or simulated older wrapper missing.'
}
$stub=Join-Path $previous.FullName 'Older.exe'
$marker="$homeDir\Updates\Active.receipt"
$pending="$homeDir\Updates\Pending.bzu"
$attempt="$homeDir\Updates\Attempt.sha256"
$target="$homeDir\Shared\$version\BelowZeroCoop.exe"
$sha=(Get-FileHash -LiteralPath $Launcher).Hash
$paths=@($marker,$target,"$sync\Standard.txt","$sync\Launcher.sha256","$homeDir\BepInEx\plugins\BelowZeroReadouts\BelowZeroReadouts.dll","$env:APPDATA\.botbenson\Subnautica Below Zero\Game\Plugins\BelowZeroCoopMods.dll")
if((Get-FileHash $target).Hash -cne $sha -or [IO.File]::ReadAllText("$sync\Launcher.sha256") -cne $sha -or
   (Test-Path $pending) -or (Test-Path $attempt) -or (Test-Path "$sync\Current.txt") -or (Test-Path "$sync\Pending.bin")){throw 'Wrong fixture state.'}
foreach($path in $paths+$stub){
    $file=Get-Item -LiteralPath $path
    while($file.FullName -ne $Fixture){
        if(!$file.FullName.StartsWith($Fixture+'\',[StringComparison]::OrdinalIgnoreCase) -or
           ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Invalid fixture path.'}
        $file=Get-Item -LiteralPath (Split-Path $file.FullName -Parent)
    }
}
$keep=Join-Path $Fixture ('online-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($keep)
function Invoke-UpdateStep([string]$Exe,[string]$Mode,[string]$Step,[int]$Expected=0){
    $info=[Diagnostics.ProcessStartInfo]::new($Exe,"$Mode ""$game""")
    $info.WorkingDirectory=$Fixture
    $info.CreateNoWindow=$true
    $info.UseShellExecute=$false
    $info.RedirectStandardOutput=$info.RedirectStandardError=$true
    $p=[Diagnostics.Process]::Start($info)
    try{
        $out=$p.StandardOutput.ReadToEndAsync()
        $err=$p.StandardError.ReadToEndAsync()
        $p.WaitForExit()
        [IO.File]::WriteAllText("$keep\$Step.log",$out.Result)
        [IO.File]::WriteAllText("$keep\$Step.err",$err.Result)
        if($p.ExitCode -ne $Expected){throw "Launch step $Step failed. $($out.Result) $($err.Result)"}
        $out.Result
    }finally{$p.Dispose()}
}
$config=(Get-FileHash "$homeDir\Coop.cfg").Hash
$moved=0
try{
    foreach($path in $paths){
        [IO.File]::Move($path,"$keep\$moved")
        $moved++
    }
    $prior=Invoke-UpdateStep $old '--prepare' 'baseline'
    if($prior -notmatch 'Verified Below Zero Co-op 0\.13\.0' -or (Test-Path $target)){throw 'No genuine 0.13.0 baseline.'}
    "PASS stock 0.13.0 prepared the disposable game with no cached new EXE"
    $download=Invoke-UpdateStep $stub '--update' 'download'
    if($download -notmatch 'Downloading Below Zero Co-op' -or $download -notmatch 'Starting the updated launcher' -or
       (Get-FileHash $target).Hash -cne $sha -or (Test-Path $pending) -or (Test-Path $attempt)){throw 'Online handoff did not complete.'}
    for($i=0;$i -lt $paths.Count;$i++){
        if((Get-FileHash $paths[$i]).Hash -cne (Get-FileHash "$keep\$i").Hash){throw "Installed content mismatch at index $i"}
    }
    if((Get-FileHash "$homeDir\Coop.cfg").Hash -cne $config){throw 'Changed player settings.'}
    "PASS older-version test wrapper fetched the live signed receipt and EXE, activated $version and preserved settings"
    $again=Invoke-UpdateStep $target '--update' 'current'
    if($again -notmatch 'Your launcher is up to date' -or $again -match 'Downloading Below Zero Co-op'){throw 'Unexpected repeat download.'}
    # The 0.13.0 wrapper returns the child's exit code but doesn't pipe
    # its output. Check both outcomes against the same installed files.
    [IO.File]::Move($marker,"$keep\control")
    try { $null=Invoke-UpdateStep $old '--check' 'no-forward' 1 }
    finally { [IO.File]::Move("$keep\control",$marker) }
    $null=Invoke-UpdateStep $old '--check' 'forward'
    if((Get-FileHash $target).Hash -cne $sha -or (Get-FileHash $marker).Hash -cne (Get-FileHash "$keep\0").Hash){
        throw 'Read-only forwarding changed the active release.'
    }
    "PASS current launcher skipped the EXE download and original 0.13.0 followed the active release"
}finally{
    for($i=0;$i -lt $moved;$i++){[IO.File]::Copy("$keep\$i",$paths[$i],$true)}
    if($moved -eq $paths.Count){
        foreach($p in $pending,$attempt){if(Test-Path -LiteralPath $p){[IO.File]::Move($p,(Join-Path $keep ([IO.Path]::GetFileName($p))))}}
    }
}
