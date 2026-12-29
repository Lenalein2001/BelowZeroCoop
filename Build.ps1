#requires -Version 5.1
# Compile all projects and the portable Windows launcher without a signing key.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GameDir,
    [string]$MpDir = "$env:APPDATA\.botbenson\Subnautica Below Zero\Game",
    [string]$ScratchRoot = "$env:TEMP\BelowZeroCoop",
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot 'pack'
$GameDir = (Resolve-Path -LiteralPath $GameDir).ProviderPath
$MpDir = (Resolve-Path -LiteralPath $MpDir).ProviderPath
$bep = Join-Path $GameDir 'BepInEx'
if (!(Test-Path -LiteralPath "$bep\core\BepInEx.dll")) { $bep += '.solo' }
foreach ($file in "$GameDir\SubnauticaZero_Data\Managed\Assembly-CSharp.dll",
    "$MpDir\Core\Assembly-CSharp.dll","$MpDir\Plugins\Subnautica.Client.dll",
    "$bep\core\BepInEx.dll","$bep\plugins\Nautilus\Nautilus.dll",
    "$bep\plugins\SubnauticaMap_BZ\SubnauticaMap_BZ.dll") {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file. Check the dependencies in CONTRIBUTING.md." }
}
$stage = Join-Path ([IO.Path]::GetFullPath($ScratchRoot)) ([guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($stage)
foreach ($project in 'src\BelowZeroSolo.csproj','src\BZModSync.csproj','tests\Integration.csproj') {
    dotnet build (Join-Path $root $project) -c Release --nologo -v:q "-p:GameDir=$GameDir" "-p:MpDir=$MpDir"
    if ($LASTEXITCODE) { throw "Build failed for $project" }
}
$file = Join-Path $stage 'BelowZeroCoop.unsigned.exe'
& "$root\launcher\BuildUnified.ps1" -GameDir $GameDir -ScratchRoot $stage -OutputPath $file -CompileOnly
if ($Test) {
    $checks = @('settings','steam','items','slots','crafting','persistence','hooks','transport','pistol','sortbulk','workshop','autosort','custom','docks','model','survival')
    & "$root\tests\Test.ps1" -GameDir $GameDir -MpDir $MpDir -ScratchRoot $stage -Checks $checks
}
Write-Output "Compiled $file for inspection. It has no publisher signature and cannot activate a release."
