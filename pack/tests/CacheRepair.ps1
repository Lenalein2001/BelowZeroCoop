param([string]$Launcher,[string]$Game,[string]$Scratch)
$ErrorActionPreference='Stop'
$Scratch=[IO.Path]::GetFullPath($Scratch)
if ($Scratch -notlike "$env:TEMP\CodexTaskScratch\*\u*" -or (Split-Path $Scratch -Leaf) -cnotmatch '^u[0-9a-f]{8}$' -or
    $env:LOCALAPPDATA -ne "$Scratch\l" -or $env:APPDATA -ne "$Scratch\r" -or
    $Game -ne "$Scratch\steamapps\common\SubnauticaZero") { throw 'Expected isolated Unified fixture.' }
$root="$Scratch\l\BelowZeroCoopMods"
$sync="$root\BepInEx\Sync"
$shared="$root\Shared\0.14.0"
$cached="$shared\BelowZeroCoop.exe"
$receipt="$root\Updates\Active.receipt"
$pin="$sync\Launcher.sha256"
$runtime="$sync\SharedRuntime.txt"
$paths=@("$shared\BZModSync.exe",$cached,$pin,$runtime,$receipt)
function Assert-IsolatedFile([string]$path) {
    if(![IO.Path]::GetFullPath($path).StartsWith("$Scratch\",[StringComparison]::OrdinalIgnoreCase)){throw 'Invalid test path'}
    $item=Get-Item -LiteralPath $path -Force
    while($item){
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked test path.'}
        $item=if($item -is [IO.FileInfo]){$item.Directory}else{$item.Parent}
    }
}
$original=@{}
foreach($path in $paths){
    Assert-IsolatedFile $path
    $original[$path]="$Scratch\$([IO.Path]::GetFileName($path)).original"
    Copy-File $path $original[$path]
}
function Damage([string]$path){
    [IO.File]::WriteAllText($path,"damage-$([guid]::NewGuid())")
    Copy-File $path "$($original[$path]).bad"
}
foreach($path in $paths){
    Damage $path
    Invoke-Launcher '--check' $Game 1
    Assert-Same $path "$($original[$path]).bad"
    Invoke-Launcher '--prepare' $Game 0
    Assert-Same $path $original[$path]
    $hash=(Get-FileHash "$($original[$path]).bad").Hash
    $backup=Get-ChildItem "$root\Backups\Repair" -Recurse -Filter "$([IO.Path]::GetFileName($path)).bak" |
        Where-Object { (Get-FileHash $_.FullName).Hash -eq $hash }
    if(!$backup){throw "Missing repair backup for $path"}
}
Damage $runtime
Damage $receipt
Damage $pin
Invoke-Launcher '--prepare' $Game 1
foreach($path in @($runtime,$receipt,$pin)){
    Assert-Same $path "$($original[$path]).bad"
    Copy-File $original[$path] $path
}
$older="$PSScriptRoot\..\out\BelowZeroCoop-0.13.0.exe"
if((Get-FileHash $older).Hash -ceq 'FD6B2C5B5D7DB8BF4A5638BD7E60E96705C1FC8FAD8A16B9915C98C6760B2AD3'){
    Copy-File $older $cached
    Invoke-Launcher '--prepare' $Game 1
    Assert-Same $cached $older
    Copy-File $original[$cached] $cached
} else { throw 'Expected signed 0.13.0 fixture.' }
# Switch-BZ checks the solo backup after staging the repair. A late
# switch failure must leave the damaged file unchanged for diagnosis.
$solo="$root\Solo\20245197\Assembly-CSharp.dll"
Assert-IsolatedFile $solo
Copy-File $solo "$Scratch\solo.original"
Damage $paths[0]
try {
    [IO.File]::WriteAllText($solo,'simulated late failure')
    Invoke-Launcher '--prepare' $Game 1
    Assert-Same $paths[0] "$($original[$paths[0]]).bad"
} finally {
    Copy-File "$Scratch\solo.original" $solo
    Copy-File $original[$paths[0]] $paths[0]
}
Invoke-Launcher '--check' $Game 0
Write-Output 'PASS cache repair restored five files with backups and rolled back failed activation'

$mp="$Scratch\r\.botbenson\Subnautica Below Zero\Game"
$id=[IO.File]::ReadAllText($runtime).Trim()
if($id -cnotmatch '^[A-F0-9]{64}$'){throw 'Invalid runtime fixture'}
$missing=@("$sync\Runtime\$id\plugins\SubnauticaMap_BZ\maps\default\palette.dds",
    "$mp\Core\NetBird\netbird_temp.exe","$mp\Core\Assembly-CSharp.dll")
$image=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Launcher))
function ResourceBytes([string]$name){
    $stream=$image.GetManifestResourceStream($name)
    try {
        $buffer=[IO.MemoryStream]::new()
        $stream.CopyTo($buffer)
        return ,$buffer.ToArray()
    } finally { $stream.Dispose() }
}
$helper=ResourceBytes 'Sync'
$standard=ResourceBytes 'Standard'
$method=[Reflection.Assembly]::Load($helper).GetType('BelowZeroMods.GuestSetup').GetMethod('PrepareShared')
$proxy=[Net.WebRequest]::DefaultWebProxy
try {
    [Net.WebRequest]::DefaultWebProxy=[Net.WebProxy]::new('http://127.0.0.1:1')
    foreach($path in $missing){
        Assert-IsolatedFile $path
        [IO.File]::Move($path,"$Scratch\$([IO.Path]::GetFileName($path)).offline")
    }
    $null=$method.Invoke($null,@($standard,$helper,$Game,$false,$null,$Launcher))
    foreach($path in $missing){Assert-Same $path "$Scratch\$([IO.Path]::GetFileName($path)).offline"}
} finally { [Net.WebRequest]::DefaultWebProxy=$proxy }
Invoke-Launcher '--check' $Game 0
Write-Output 'PASS offline repair restored Map, NetBird and MP Core from local files'
