#requires -Version 5.1
param(
    [Parameter(Mandatory=$true)][string]$Launcher,
    [Parameter(Mandatory=$true)][string]$GameDir,
    [Parameter(Mandatory=$true)][string]$MpDir,
    [Parameter(Mandatory=$true)][string]$ScratchRoot,
    [string]$LegacyRoot,
    [switch]$CheckSteamSync,
    [ValidatePattern('^[0-9A-F]{64}$')][string]$SteamProfile
)
$ErrorActionPreference = 'Stop'

function Copy-File([string]$From,[string]$To) {
    if (!(Test-Path -LiteralPath $From -PathType Leaf)) { throw "Missing fixture source: $From" }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($To))
    [IO.File]::Copy($From,$To,$true)
}
function Assert-Same([string]$Left,[string]$Right) {
    if (!(Test-Path -LiteralPath $Left -PathType Leaf) -or !(Test-Path -LiteralPath $Right -PathType Leaf) -or
        (Get-FileHash -LiteralPath $Left -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath $Right -Algorithm SHA256).Hash) {
        throw "File hash mismatch: $Left"
    }
}
function Invoke-Launcher([string]$Mode,[string]$FixtureGame,[int]$ExpectedExit) {
    $log = Join-Path $fixture "$Mode-$([guid]::NewGuid().ToString('N').Substring(0,5)).out"
    $err = "$log.err"
    $quoted = '"' + $FixtureGame + '"'
    # Keep one process owner and drain both streams before checking ExitCode.
    # This avoids nested Start-Process -Wait jobs cutting off later test stages.
    $info=[Diagnostics.ProcessStartInfo]::new($Launcher,"$Mode $quoted")
    $info.WorkingDirectory=$fixture
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$info.RedirectStandardError=$true
    $p=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$p.StandardOutput.ReadToEndAsync()
        $stderr=$p.StandardError.ReadToEndAsync()
        $p.WaitForExit()
        [IO.File]::WriteAllText($log,$stdout.Result)
        [IO.File]::WriteAllText($err,$stderr.Result)
        if ($p.ExitCode -ne $ExpectedExit) {throw "$Mode returned $($p.ExitCode), expected $ExpectedExit. $($stderr.Result)"}
    } finally { $p.Dispose() }
}

if (!(Test-Path -LiteralPath $Launcher -PathType Leaf)) { throw "Launcher not found: $Launcher" }
$repo = Split-Path -Parent $PSScriptRoot
$sourceCoop = Join-Path $repo 'src\bin\BelowZeroCoopMods\Release\net472\BelowZeroCoopMods.dll'
$sourceReadouts = Join-Path $repo 'src\bin\BelowZeroReadouts\Release\net472\BelowZeroReadouts.dll'
$mpCoreHash = 'A29D5B635B1CA78C2923295713909173F2BEE41C2E630FB6BC13DC889A75A153'
$steamHash = '8893317746763226CF8F3976C73E8905FF52C0EA2A9D9AE09FB29FEF1B9DD93A'
$liveAssembly = Join-Path $GameDir 'SubnauticaZero_Data\Managed\Assembly-CSharp.dll'
$cleanAssembly = $liveAssembly
if ((Get-FileHash -LiteralPath $liveAssembly -Algorithm SHA256).Hash -ceq $mpCoreHash) {
    $cleanAssembly = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\Solo\20245197\Assembly-CSharp.dll'
}
if ((Get-FileHash -LiteralPath $cleanAssembly -Algorithm SHA256).Hash -cne $steamHash) {
    throw 'A verified clean Steam 20245197 Assembly-CSharp.dll is required.'
}
$apps = [IO.Directory]::GetParent([IO.Path]::GetFullPath($GameDir)).Parent.FullName
$manifest = Join-Path $apps 'appmanifest_848450.acf'
if ([IO.File]::ReadAllText($manifest) -notmatch '(?m)^\s*"buildid"\s+"20245197"\s*$') { throw 'Steam manifest is not build 20245197.' }
[void][IO.Directory]::CreateDirectory($ScratchRoot)
$fixture = Join-Path $ScratchRoot ('u' + [guid]::NewGuid().ToString('N').Substring(0,8))
$game = Join-Path $fixture 'steamapps\common\SubnauticaZero'
$managed = Join-Path $game 'SubnauticaZero_Data\Managed\Assembly-CSharp.dll'
$oldAppData = $env:APPDATA; $oldLocalAppData = $env:LOCALAPPDATA
try {
    $env:APPDATA = Join-Path $fixture 'r'
    $env:LOCALAPPDATA = Join-Path $fixture 'l'
    [void][IO.Directory]::CreateDirectory($game)
    [void][IO.Directory]::CreateDirectory($env:APPDATA)
    [void][IO.Directory]::CreateDirectory($env:LOCALAPPDATA)
    Copy-File $cleanAssembly $managed
    Copy-File $manifest (Join-Path $fixture 'steamapps\appmanifest_848450.acf')
    $testMp = Join-Path $env:APPDATA '.botbenson\Subnautica Below Zero\Game'
    if(Test-Path (Split-Path $testMp)){throw 'Bare Steam fixture unexpectedly has a BZ MP installation.'}
    if (Test-Path -LiteralPath (Join-Path $game 'BepInEx')) { throw 'Fixture unexpectedly starts with BepInEx.' }
    Invoke-Launcher '--check' $game 1
    Invoke-Launcher '--prepare' $game 1
    if((Test-Path (Split-Path $testMp)) -or !(Get-ChildItem -LiteralPath $fixture -Filter '*.out.err'|Select-String -SimpleMatch 'SubnauticaZero.exe')){
        throw 'Missing game executable should stop before any install.'
    }
    Copy-File (Join-Path $GameDir 'SubnauticaZero.exe') (Join-Path $game 'SubnauticaZero.exe')
    Invoke-Launcher '--check' $game 1
    # The Steam build must be checked before installation or download.
    $acf=Join-Path $fixture 'steamapps\appmanifest_848450.acf'
    [IO.File]::WriteAllText($acf,'invalid manifest')
    Invoke-Launcher '--prepare' $game 1
    foreach($path in "$testMp\Plugins\BelowZeroCoopMods.dll","$env:LOCALAPPDATA\BelowZeroCoopMods\BepInEx\plugins\BelowZeroReadouts\BelowZeroReadouts.dll",
        "$env:LOCALAPPDATA\BelowZeroCoopMods\BepInEx\Sync\SharedRuntime.txt","$env:LOCALAPPDATA\BelowZeroCoopMods\BepInEx\Sync\Standard.txt") {
        if(Test-Path -LiteralPath $path) {throw "Partial activation at $path"}
    }
    if(Test-Path (Split-Path $testMp)){throw 'Offline check or invalid Steam build made changes.'}
    Assert-Same $managed $cleanAssembly
    Write-Output 'PASS missing game executable and wrong Steam build blocked without installation'
    Copy-File $manifest $acf
    Invoke-Launcher '--prepare' $game 0
    Invoke-Launcher '--check' $game 0

    foreach ($entry in 'App\Api.json','App\credits.json','App\Languages\en-US.json','Game\Logs','Game\Plugins\Cache') {
        if(!(Test-Path -LiteralPath (Join-Path (Split-Path $testMp) $entry))){throw "First-run prerequisite missing: $entry"}
    }
    Assert-Same "$testMp\Core\NetBird\netbird_temp.exe" "$testMp\Core\NetBird\netbird.exe"
    Assert-Same "$testMp\Core\Assembly-CSharp.dll" $managed
    Write-Output 'PASS bare Steam game to BZ MP 3.0.5 from the publisher with no original launcher, cache, game mod or service setup'
    & "$PSScriptRoot\MultiplayerInstall.ps1" -Launcher $Launcher -Game $game -Scratch $fixture -LegacyRoot $LegacyRoot
    & powershell.exe -NoProfile -NonInteractive -File "$PSScriptRoot\LoaderProfile.ps1" -MpDir $testMp -ScratchRoot $fixture -GameDir $GameDir
    if ($LASTEXITCODE) {throw 'The new installation failed the BZ MP cache and loader tests.'}
    $storage = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\BepInEx'
    $sync = Join-Path $storage 'Sync'
    $localLauncher=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\Shared\0.14.0\BelowZeroCoop.exe'
    Assert-Same $localLauncher $Launcher
    if ([IO.File]::ReadAllText("$sync\Launcher.sha256") -cne (Get-FileHash -LiteralPath $Launcher).Hash) {
        throw 'Local launcher pin mismatch.'
    }
    $runtimeId = [IO.File]::ReadAllText((Join-Path $sync 'SharedRuntime.txt'))
    Assert-Same "$env:LOCALAPPDATA\BelowZeroCoopMods\Solo\20245197\Assembly-CSharp.dll" $cleanAssembly
    if([IO.File]::ReadAllText("$sync\Standard.txt") -cnotmatch '\A[A-F0-9]{64}\z'){throw 'Invalid standard profile digest'}
    if ($runtimeId -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Shared runtime pointer is invalid.' }
    $runtime = Join-Path $sync "Runtime\$runtimeId"
    foreach ($entry in @(
        @('core\BepInEx.dll',128512,'19EB836818955E4F86818306AAF2BAAEE989BE566D7DA697F835B429AB585149'),
        @('core\Mono.Cecil.dll',339456,'7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6'),
        @('core\MonoMod.Utils.dll',187904,'9D1495F147AC93C4F81F84538C1A326E8F8A6AEFC78D6289D798F3CE1162C5E9'),
        @('plugins\Nautilus\Nautilus.dll',877056,'5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154')
    )) {
        $path = Join-Path $runtime $entry[0]
        if ((Get-Item -LiteralPath $path).Length -ne $entry[1] -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $entry[2]) {
            throw "Shared runtime library hash mismatch: $($entry[0])"
        }
    }
    Assert-Same (Join-Path $testMp 'Plugins\BelowZeroCoopMods.dll') $sourceCoop
    Assert-Same (Join-Path $storage 'plugins\BelowZeroReadouts\BelowZeroReadouts.dll') $sourceReadouts
    $maps = @(
        @('subnauticamap',987701,'5777D42ACB68DD93432DBB6E5CEB6887EF1EEC8A3D55DC0EF309A4F1DE184A69'),
        @('SubnauticaMap_BZ_bepinex.dll',4096,'BBC2719E1CE6F237F061431F7EC5154BECAB8CBDC7C7595FDC2FD1C3E8ED2112'),
        @('SubnauticaMap_BZ_nitrox.dll',4608,'FC0D1566D6873CF809E94088489C1922A37D03AE36C963BBE5E7F05E2CCE404E'),
        @('SubnauticaMap_BZ.dll',75264,'4C7244EC3D166C26E22101266F31DC16851B2EB038BB71D3149130ED08DA2B13'),
        @('maps\default\0.json',229,'BFB288EE45A5A916944977546C9AA90DB11F0A68D28FB3889BA1A2B7AB40BE8F'),
        @('maps\default\1.json',99,'3C3879A80AACAD181364C41F8323D6BB4A314427A8613526082276225B66A504'),
        @('maps\default\base.dds',8388736,'48C7CC1D0D3BF51853D2086CC4B1FD45442339B0C5563A8F2144F023058CE9CA'),
        @('maps\default\biome.dds',8388736,'DEBD6821B4E7D0BFE4260A554FE543F919E906E97B86D26F347AC68DC04DAF14'),
        @('maps\default\depth.dds',33554560,'7CC36F279813002F4E89032E22402F62179ACE0DB24EC6236B2243864138177B'),
        @('maps\default\palette.dds',2128,'007D491FF638166D2E3DD8089442C0FEE612933F0BDA032994EBDBBA2CD1B10C')
    )
    foreach ($entry in $maps) {
        $path = Join-Path $runtime ("plugins\SubnauticaMap_BZ\" + $entry[0])
        if ((Get-Item -LiteralPath $path).Length -ne $entry[1] -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $entry[2]) {
            throw "Map runtime hash mismatch: $($entry[0])"
        }
    }
    $bundle = Join-Path $sync 'Assets\TechPistol.bundle'
    if ((Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash -cne 'E982A949F7249CE38993FACD6118B64ECC0CB05B1DFBCE3A95D2369A2E63FB3D') {
        throw 'Synced Tech Pistol bundle hash mismatch.'
    }
    foreach ($name in 'Current.txt','GuestRuntime.txt','Share.txt') {
        if (Test-Path -LiteralPath (Join-Path $sync $name)) { throw "Unexpected default profile pointer: $name" }
    }
    if ((Get-FileHash -LiteralPath $managed -Algorithm SHA256).Hash -cne $mpCoreHash) { throw 'Steam co-op assembly was not activated.' }
    $config = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\Coop.cfg'
    [IO.File]::WriteAllText($config,'keep-settings')
    $custom = Join-Path $storage 'plugins\Fixture\custom.txt'
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($custom))
    [IO.File]::WriteAllText($custom,'keep-custom')
    Invoke-Launcher '--prepare' $game 0
    if ([IO.File]::ReadAllText($config) -cne 'keep-settings' -or [IO.File]::ReadAllText($custom) -cne 'keep-custom') {
        throw 'Prepare retry changed settings or a custom file.'
    }
    $coop = Join-Path $testMp 'Plugins\BelowZeroCoopMods.dll'
    [IO.File]::WriteAllText($coop,'unknown-plugin')
    Invoke-Launcher '--prepare' $game 1
    if ([IO.File]::ReadAllText($coop) -cne 'unknown-plugin') { throw 'Unknown co-op plugin was overwritten.' }
    Copy-File $sourceCoop $coop
    [IO.File]::Delete($custom)
    Invoke-Launcher '--check' $game 0
    & "$PSScriptRoot\CacheRepair.ps1" -Launcher $Launcher -Game $game -Scratch $fixture
    & "$PSScriptRoot\SharedActions.ps1" -Launcher $Launcher -Game $game -Storage $storage -Scratch $fixture
    & "$PSScriptRoot\LauncherForward.ps1" -Launcher $Launcher -Game $game -Scratch $fixture
    $startup="$fixture\startup"
    [void][IO.Directory]::CreateDirectory($startup)
    $priorLauncher="$repo\out\BelowZeroCoop-0.13.0.exe"
    if((Get-FileHash $priorLauncher).Hash -cne 'FD6B2C5B5D7DB8BF4A5638BD7E60E96705C1FC8FAD8A16B9915C98C6760B2AD3'){throw 'Expected the signed 0.13.0 release.'}
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /warnaserror+ `
        "/out:$startup\StartupUpdates.exe" "$PSScriptRoot\StartupUpdates.fixture"
    if($LASTEXITCODE){throw 'Startup tests failed to compile.'}
    $savedLocal=$env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA="$startup\l"
        & "$startup\StartupUpdates.exe" $Launcher $priorLauncher $startup
        if($LASTEXITCODE){throw 'Startup update tests failed.'}
    } finally { $env:LOCALAPPDATA=$savedLocal }
    $priorAssembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($priorLauncher))
    $previousHelper=$priorAssembly.GetManifestResourceStream('Sync')
    try {
        $stream=[IO.File]::Create("$startup\PreviousHelper.exe")
        try { $previousHelper.CopyTo($stream) } finally { $stream.Dispose() }
    } finally { $previousHelper.Dispose() }
    & powershell.exe -NoProfile -NonInteractive -File "$PSScriptRoot\UpdateHandoff.ps1" -Launcher $Launcher `
        -EarlierHelper "$startup\PreviousHelper.exe" -Fixture $fixture
    if($LASTEXITCODE){throw 'Cross-version Steam handoff failed.'}
    Invoke-Launcher '--check' $game 0
    if ($CheckSteamSync -or $SteamProfile) {
        # The clean guest is also the source of the launcher-approved pins.
        # Tests run on loopback with isolated player objects and no game process.
        $runner=Join-Path $PSScriptRoot 'bin\Integration\Release\net472\Integration.exe'
        if (!(Test-Path -LiteralPath $runner)) {throw 'Build tests\Integration.csproj in Release first.'}
        $previousFixture=$env:BZ_TEST_LAUNCHER
        $previousProfile=$env:BZ_TEST_STEAM_PROFILE
        $previousScratch=$env:BZ_TEST_SCRATCH
        $previousSigned=$env:BZ_TEST_SIGNED_LAUNCHER
        try {
            $env:BZ_TEST_LAUNCHER=$storage
            $env:BZ_TEST_STEAM_PROFILE=if ($SteamProfile) {$SteamProfile} else {$null}
            $env:BZ_TEST_SCRATCH=$ScratchRoot
            $env:BZ_TEST_SIGNED_LAUNCHER=$Launcher
            & $runner updates "$testMp\Plugins" "$testMp\Core" "$testMp\Dependencies" "$testMp\Plugins" "$GameDir\SubnauticaZero_Data\Managed" $testMp "$runtime\plugins\SubnauticaMap_BZ"
            if ($LASTEXITCODE) {throw 'Launcher update regression failed.'}
            & python "$PSScriptRoot\MonoRuntime.py" $GameDir $ScratchRoot updates $testMp "$testMp\Plugins" $runtime
            if ($LASTEXITCODE) {throw 'Mono launcher update regression failed.'}
            & $runner steamsync "$testMp\Plugins" "$testMp\Core" "$testMp\Dependencies" "$testMp\Plugins" "$GameDir\SubnauticaZero_Data\Managed" $testMp "$runtime\plugins\SubnauticaMap_BZ"
            if ($LASTEXITCODE) {throw 'Steam mod sync regression failed.'}
            # Optional private host fixture. No source artwork is needed for
            # ordinary clean builds. Both guest processes have empty libraries.
            if ($env:BZ_MONITOR_TEST_GAME -and !$SteamProfile -and !$env:BZ_TEST_VORTEX_GAME) {
                $previousIcons=$env:BZ_TEST_CLUSTER_ICONS
                try {
                    $env:BZ_TEST_VORTEX_GAME=$env:BZ_MONITOR_TEST_GAME
                    & $runner steamsync "$testMp\Plugins" "$testMp\Core" "$testMp\Dependencies" "$testMp\Plugins" "$GameDir\SubnauticaZero_Data\Managed" $testMp "$runtime\plugins\SubnauticaMap_BZ"
                    if ($LASTEXITCODE) {throw 'Joined guest icon transfer failed.'}
                    $env:BZ_TEST_VORTEX_GAME=$null
                    $env:BZ_TEST_CLUSTER_ICONS='1'
                    & $runner cluster "$testMp\Plugins" "$testMp\Core" "$testMp\Dependencies" "$testMp\Plugins" "$GameDir\SubnauticaZero_Data\Managed" $testMp "$runtime\plugins\SubnauticaMap_BZ"
                    if ($LASTEXITCODE) {throw 'Two-guest icon sync failed.'}
                } finally {
                    $env:BZ_TEST_VORTEX_GAME=$null
                    $env:BZ_TEST_CLUSTER_ICONS=$previousIcons
                }
            }
        } finally {
            $env:BZ_TEST_SIGNED_LAUNCHER=$previousSigned
            $env:BZ_TEST_LAUNCHER=$previousFixture
            $env:BZ_TEST_STEAM_PROFILE=$previousProfile
            $env:BZ_TEST_SCRATCH=$previousScratch
        }
    }
    Write-Output 'PASS unified launcher - stock PC, publisher downloads, rollback, private runtime, map, model, repeat, settings and unknown plugin'
    Write-Output "Unified launcher fixture retained at $fixture"
}
finally {
    $env:APPDATA = $oldAppData
    $env:LOCALAPPDATA = $oldLocalAppData
}
