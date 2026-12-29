# Builds only. Never installs the test plugin or starts the game.
param([Parameter(Mandatory)][string]$GameDir,
      [Parameter(Mandatory)][string]$MpDir,
      [Parameter(Mandatory)][string]$ScratchRoot)
$ErrorActionPreference='Stop'
$managed="$GameDir\SubnauticaZero_Data\Managed"
$compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs=@("$MpDir\Core\Assembly-CSharp.dll","$MpDir\Dependencies\Subnautica.API.dll",
    "$managed\Unity.Timeline.dll","$managed\Assembly-CSharp-firstpass.dll",
    "$MpDir\Dependencies\0Harmony.dll","$managed\com.rlabrecque.steamworks.net.dll",
    "$managed\UnityEngine.CoreModule.dll","$managed\UnityEngine.dll","$managed\netstandard.dll")
$arguments=@($refs | ForEach-Object { "/reference:$_" })
& $compiler /nologo /target:library /platform:x64 /optimize+ "/out:$ScratchRoot\BZSteamSmoke.dll" @arguments "$PSScriptRoot\SteamSmoke.fixture"
if($LASTEXITCODE) {throw 'Local smoke build failed.'}
