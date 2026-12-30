#requires -Version 5.1
# Validate the public payload and extract the signed 440-byte startup receipt.
# This script never signs, commits, uploads or opens a launcher.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$Stage
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$Launcher=(Resolve-Path -LiteralPath $Launcher).ProviderPath
$Stage=[IO.Path]::GetFullPath($Stage)
if(Test-Path -LiteralPath $Stage){throw 'Use a fresh release staging directory.'}
if((Get-Item -LiteralPath $Launcher).Length -gt 32MB){throw 'Unexpected launcher size.'}
$image=[IO.File]::ReadAllBytes($Launcher)
$size=$image.Length-440
if($size -lt 4096){throw 'Missing signed receipt.'}
[byte[]]$receipt=$image[$size..($image.Length-1)]
[byte[]]$statement=$receipt[0..55]
[byte[]]$signature=$receipt[56..439]
$public=[regex]::Match([IO.File]::ReadAllText("$root\src\Coop\LauncherRelease.cs"),'const string Publisher="([a-zA-Z0-9+/=]+)"').Groups[1].Value
$parameters=New-Object Security.Cryptography.RSAParameters
$parameters.Modulus=[Convert]::FromBase64String($public)
$parameters.Exponent=[byte[]](1,0,1)
$rsa=[Security.Cryptography.RSA]::Create()
$hash=[Security.Cryptography.SHA256]::Create()
try{
    $rsa.ImportParameters($parameters)
    if($rsa.KeySize -ne 3072 -or [Text.Encoding]::ASCII.GetString($statement,0,16) -cne 'BZCoopLauncher01' -or
        [BitConverter]::ToInt32($statement,20) -ne $size -or
        !$rsa.VerifyData($statement,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1) -or
        [BitConverter]::ToString($statement,24,32) -cne [BitConverter]::ToString($hash.ComputeHash($image,0,$size))){
        throw 'Launcher signature or digest mismatch.'
    }
}finally{$rsa.Dispose();$hash.Dispose()}
$exe=[Reflection.Assembly]::Load($image)
$v=$exe.GetName().Version
$label=$v.ToString(3)
if($v.Revision -ne 0 -or $v.Major -gt 999 -or $v.Minor -gt 999 -or $v.Build -gt 999 -or
   [BitConverter]::ToInt32($receipt,16) -ne ($v.Major*1000000+$v.Minor*1000+$v.Build) -or
   [IO.Path]::GetFileName($Launcher) -cne "BelowZeroCoop-$label.exe"){
    throw 'Unexpected release name or version.'
}
function Read-ReleaseResource($Assembly,[string]$Name){
    $stream=$Assembly.GetManifestResourceStream($Name)
    $out=[IO.MemoryStream]::new()
    try{$stream.CopyTo($out);return ,$out.ToArray()}finally{$stream.Dispose();$out.Dispose()}
}
function Test-ReleaseNames($Assembly,[string[]]$Expected){
    if(Compare-Object -ReferenceObject $Expected -DifferenceObject $Assembly.GetManifestResourceNames() -CaseSensitive){
        throw "Unexpected resources in $($Assembly.GetName().Name)."
    }
}
function Test-ReleaseBytes([string]$Name,[byte[]]$Data,[string]$Source){
    $stream=[IO.MemoryStream]::new($Data,$false)
    try{$digest=(Get-FileHash -InputStream $stream).Hash}finally{$stream.Dispose()}
    if($Source -and $digest -cne (Get-FileHash -LiteralPath $Source).Hash){throw "Unexpected content in $Name"}
    "$Name $($Data.Length) $digest"
}
function Test-ReleasePrivacy([string]$Name,[byte[]]$Data){
    foreach($encoding in [Text.Encoding]::ASCII,[Text.Encoding]::Unicode) {
        if($encoding.GetString($Data) -match '(?i)[a-z]:\\Users\\|[a-z]:\\SteamLibrary\\|github_pat_|gh[pousr]_[a-z0-9]{32}|-----BEGIN [A-Z ]*PRIVATE KEY-----|CodexTaskScratch|[a-z]:\\.*?\.pdb\b'){
            throw "Check personal paths or credentials in $Name."
        }
    }
}
Test-ReleaseNames $exe @('Sync','Standard')
$tools=Read-ReleaseResource $exe 'Sync'
$standard=Read-ReleaseResource $exe 'Standard'
Test-ReleaseBytes 'Sync' $tools "$root\src\bin\BZModSync\Release\net472\BZModSync.exe"
Test-ReleaseBytes 'Standard' $standard
Test-ReleasePrivacy 'launcher' $image
$sync=[Reflection.Assembly]::Load($tools)
$guest=@('Open-BZMP.ps1','Switch-BZ.ps1','Open BZ MP.cmd','Check BZ Mods.cmd','Use Local BZ Mods.cmd','Share BZ Mods.cmd','Stop Sharing BZ Mods.cmd','BZ Coop.cmd','BZ Solo.cmd','README.md')
Test-ReleaseNames $sync (@('Guest.BZCoopLauncher.exe','TechPistol-NOTICE.txt','GuestCorePin','GuestReadoutsPin')+@($guest|ForEach-Object {"Guest.$_"}))
foreach($name in $guest){Test-ReleaseBytes $name (Read-ReleaseResource $sync "Guest.$name") "$root\$name"}
$guide=[Text.Encoding]::UTF8.GetString((Read-ReleaseResource $sync 'Guest.README.md'))
if(!$guide.Contains("BelowZeroCoop-$label.exe") -or !$guide.Contains('Check for updates') -or
   $guide -match '(?i)hit at release|damage can register just before|local test build|public release is still'){
    throw 'The embedded guide does not describe the public launcher.'
}
"PASS embedded player guide and public version $label"
Test-ReleaseBytes 'TechPistol-NOTICE.txt' (Read-ReleaseResource $sync 'TechPistol-NOTICE.txt') "$root\src\Sync\TechPistol-NOTICE.txt"
Test-ReleaseBytes 'BZCoopLauncher.exe' (Read-ReleaseResource $sync 'Guest.BZCoopLauncher.exe') "$root\src\obj\BZModSync\Release\guest\BZCoopLauncher.exe"
foreach($name in 'GuestCorePin','GuestReadoutsPin'){Test-ReleaseBytes $name (Read-ReleaseResource $sync $name)}
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
function Read-ReleaseField($Object,[string]$Name){return ,$Object.GetType().GetField($Name,$flags).GetValue($Object)}
# Parsing checks every Map hash, the complete mod list and both executable pins.
$offer=$sync.GetType('BelowZeroMods.GuestOffer',$true).GetConstructors($flags)[0].Invoke([object[]](,$standard))
$bundleType=$sync.GetType('BelowZeroMods.GuestBundle',$true)
$ctor=$bundleType.GetConstructors($flags)|Where-Object {$_.GetParameters().Length -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'GuestOffer'}
$bundle=$ctor.Invoke([object[]]@($offer))
$profile=Read-ReleaseField $bundle 'Profile'
$maps=Read-ReleaseField $bundle 'Maps'
$files=Read-ReleaseField $profile 'Files'
if(!$bundleType.GetMethod('IsStandard',$flags).Invoke($bundle,@()) -or $files.Count -ne 1 -or $maps.Count -ne 10 -or
    !(Read-ReleaseField $profile 'RequiresPistol') -or !(Read-ReleaseField $bundle 'Nautilus')){throw 'Unexpected mod bundle.'}
foreach($entry in $maps.GetEnumerator()){Test-ReleaseBytes "Map/$($entry.Key)" $entry.Value}
$core=Read-ReleaseField $bundle 'Core'
Test-ReleaseBytes 'BelowZeroCoopMods.dll' $core "$root\src\bin\BelowZeroCoopMods\Release\net472\BelowZeroCoopMods.dll"
Test-ReleasePrivacy 'co-op plugin' $core
$hud=Read-ReleaseField $profile 'Bytes'
Test-ReleasePrivacy 'Readouts' $hud
Test-ReleaseBytes 'Readouts profile' $hud
$plugin=[Reflection.Assembly]::Load($core)
$icons=@(Get-Item -LiteralPath "$root\src\Icons\BZTechPistol.png")
Test-ReleaseNames $plugin (@('BelowZeroManaged.dll','BelowZeroMods.TechPistol.mesh')+@($icons|ForEach-Object {"BelowZeroMods.$($_.Name)"}))
foreach($file in $icons){Test-ReleaseBytes $file.Name (Read-ReleaseResource $plugin "BelowZeroMods.$($file.Name)") $file.FullName}
Test-ReleaseBytes 'TechPistol.mesh' (Read-ReleaseResource $plugin 'BelowZeroMods.TechPistol.mesh') "$root\src\Pistol\TechPistol.mesh"
Test-ReleaseBytes 'BelowZeroManaged.dll' (Read-ReleaseResource $plugin 'BelowZeroManaged.dll') "$root\src\bin\BelowZeroManaged\Release\net472\BelowZeroManaged.dll"
[void][IO.Directory]::CreateDirectory($Stage)
[IO.File]::WriteAllBytes((Join-Path $Stage 'BelowZeroCoop.receipt'),$receipt)
Test-ReleaseBytes 'BelowZeroCoop.receipt' $receipt
Test-ReleaseBytes "BelowZeroCoop-$label.exe" $image $Launcher
"PASS signed $label public launcher, nested resource inventory, standard profile, 10 Map files, notices and startup receipt"
