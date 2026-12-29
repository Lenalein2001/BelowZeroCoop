#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$MpDir,
    [Parameter(Mandatory)][string]$ScratchRoot,
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\SubnauticaZero',
    [string]$InspectParkedGame = ''
)
$ErrorActionPreference = 'Stop'
$fixture = Join-Path $ScratchRoot "scanner-$([guid]::NewGuid().ToString('N'))"
$game = Join-Path $fixture SubnauticaZero
if ($InspectParkedGame) { $game = $InspectParkedGame }
$assembly = "$game\SubnauticaZero_Data\Managed\Assembly-CSharp.dll"
if (!$InspectParkedGame) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($assembly))
    [IO.File]::Copy("$MpDir\Core\Assembly-CSharp.dll",$assembly)
}
foreach ($path in "$GameDir\SubnauticaZero_Data\Managed\UnityEngine.CoreModule.dll","$MpDir\Dependencies\Newtonsoft.Json.dll","$MpDir\Dependencies\Subnautica.API.dll",$assembly) {
    if ([Reflection.Assembly]::LoadFrom($path).Location -ne $path) { throw "Unexpected assembly at $path" }
}
[Subnautica.API.Features.Paths]::SetCustomAppDataPath($fixture)
$apiFile = [Subnautica.API.Features.Paths]::GetLauncherApiFilePath()
if (!$apiFile.StartsWith("$fixture\",[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid fixture root.' }
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($apiFile))
[IO.File]::Copy((Join-Path (Split-Path -Parent $MpDir) 'App\Api.json'),$apiFile)
if (![Subnautica.API.Features.Settings]::InitializeApiFromCache() -or
    [Subnautica.API.Features.Settings]::Api.Response.Version -ne '3.0.5' -or
    [Subnautica.API.Features.Settings]::Api.GetDownloadFiles().Count -ne 26) { throw 'Invalid launcher cache.' }
'PASS 3.0.5 API opened the launcher cache with 26 downloads'
$mode = if ($InspectParkedGame) { 'inspect' } else { 'fixture' }
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$fixture\Detector.exe" "$PSScriptRoot\Detector.fixture"
if ($LASTEXITCODE) { throw 'Detector harness build failed.' }
& "$fixture\Detector.exe" $game "$GameDir\SubnauticaZero_Data\Managed\UnityEngine.CoreModule.dll" "$MpDir\Dependencies\Subnautica.API.dll" $mode
if ($LASTEXITCODE) { throw 'BepInEx detection check failed.' }
