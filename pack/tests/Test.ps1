param(
    [string]$GameDir = 'D:\SteamLibrary\steamapps\common\SubnauticaZero',
    [string]$MpDir = "$env:APPDATA\.botbenson\Subnautica Below Zero\Game",
    [string]$ScratchRoot = "$env:TEMP\CodexTaskScratch\BelowZeroCoop",
    [string[]]$Checks = @('settings','vortex','monovortex','steam','items','slots','crafting','persistence','hooks','transport','cluster','loader','bridge','nautilus','ports','managed','dependencies','plugincluster','sync','gameplay','pistol','sortbulk','workshop','autosort','custom','docks','model','survival','monosteam','monohooks','monopistol','monosortbulk','monogameplay','monoreadouts','monoworkshop','monoautosort','monocustom','monodocks','monomodel','monosurvival','readouts','startup','solo')
)
$ErrorActionPreference = 'Stop'
if ($Checks -contains 'sync' -and $Checks -notcontains 'artsync' -and $env:BZ_LOCAL_PISTOL_BUNDLE) {
    $Checks += 'artsync','shared'
}
& "$PSScriptRoot\BuildFixtures.ps1" -GameDir $GameDir -ScratchRoot $ScratchRoot
$root = Split-Path -Parent $PSScriptRoot
foreach ($project in 'src\BelowZeroSolo.csproj','src\BelowZeroReadouts.csproj','src\BZModSync.csproj','tests\Integration.csproj') {
    dotnet build (Join-Path $root $project) -c Release --nologo -v:q "-p:GameDir=$GameDir" "-p:MpDir=$MpDir"
    if ($LASTEXITCODE) { throw "Build failed for $project" }
}
Copy-Item -LiteralPath "$root\src\bin\BelowZeroReadouts\Release\net472\BelowZeroReadouts.dll" -Destination "$ScratchRoot\fixtures\BelowZeroReadouts.dll"
Copy-Item -LiteralPath "$root\src\bin\BZModSync\Release\net472\BZModSync.exe" -Destination "$ScratchRoot\fixtures\BZModSync.exe"
$exe = Join-Path $PSScriptRoot 'bin\Integration\Release\net472\Integration.exe'
$assembly = Join-Path $root 'src\bin\BelowZeroCoopMods\Release\net472'
$failures = @()
$bep = Join-Path $GameDir 'BepInEx'
if (!(Test-Path -LiteralPath "$bep\core\BepInEx.dll")) { $bep += '.solo' }
$previous = $env:BZ_TEST_SCRATCH
try {
  $env:BZ_TEST_SCRATCH = $ScratchRoot
  foreach ($check in $Checks) {
    if ($check -eq 'startup' -or $check.StartsWith('mono')) {
        $monoMode=$check -replace '^mono',''
        # Nautilus uses generic custom attributes that the desktop CLR cannot instantiate.
        # Exercise its constructors on the game's Mono runtime in an isolated CLI process.
        & python "$PSScriptRoot\MonoRuntime.py" $GameDir $ScratchRoot $monoMode $MpDir $assembly
    } elseif ($check -eq 'solo') {
        & $exe $check "$root\src\bin\BelowZeroSolo\Release\net472" "$bep\core" "$GameDir\SubnauticaZero_Data\Managed" "$bep\plugins\SeaTruckSpeedModifier_BZ" "$bep\plugins\Nautilus" "$bep\plugins\AllItems1x1" "$bep\plugins\EasyCraft_BZ" "$bep\plugins\SubnauticaMap_BZ"
    } else {
        & $exe $check $assembly "$MpDir\Core" "$MpDir\Dependencies" "$MpDir\Plugins" "$GameDir\SubnauticaZero_Data\Managed" "$MpDir" "$bep\plugins\SubnauticaMap_BZ"
    }
    if ($LASTEXITCODE) { $failures += $check }
  }
} finally { $env:BZ_TEST_SCRATCH = $previous }
if ($failures) { throw "Checks failed for $($failures -join ', ')" }
