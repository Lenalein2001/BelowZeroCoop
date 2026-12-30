param(
    [Parameter(Mandatory)][string]$Helper,
    [Parameter(Mandatory)][string]$ScratchRoot,
    [string]$Game
)
$ErrorActionPreference='Stop'
$previousLocal=$env:LOCALAPPDATA
$env:LOCALAPPDATA=Join-Path $ScratchRoot ('vortex-'+[guid]::NewGuid().ToString('N'))
$here=$env:LOCALAPPDATA
$root=Join-Path $here 'BelowZeroCoopMods\BepInEx'
$sync=Join-Path $root 'Sync'
$api=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Helper).Path)).GetType('BelowZeroMods.GuestSetup',$true)
$script:checks=0
function Check($test,[string]$why) {
    if(!$test){throw "FAIL $why"}
    ++$script:checks
}
function Reject([scriptblock]$action,[string]$why) {
    $rejected=$false
    try { & $action | Out-Null } catch { $rejected=$true }
    Check $rejected $why
}
function Status([string]$path) { $api.GetMethod('VortexStatus').Invoke($null,@($path)) }
function Offer([string]$path,[scriptblock]$approval) {
    $review=[Func[string,string,string,bool]]$approval
    $api.GetMethod('ShareVortex').Invoke($null,@($path,$review))
}
function Deploy([string]$dir,[string]$id,[string]$item,[long]$stamp) {
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $record=@{gameId=$id;version=1;deploymentTime=$stamp;files=@(@{relPath=$item;target='';source='..\private'})}
    [IO.File]::WriteAllText("$dir\vortex.deployment.bepinex-plugin.json",($record | ConvertTo-Json -Depth 4))
}
try {
    $fake="$here\BZ"
    $live="$fake\BepInEx\plugins"
    $old="$fake\BelowZeroCoop.Backups\Vortex\20261229-1807\BepInEx\plugins"
    $new="$fake\BelowZeroCoop.Backups\Vortex\20261230-180701-a0b1c2d3\BepInEx\plugins"
    $solo="$fake\BepInEx.solo\plugins"
    $bz='subnauticabelowzero'
    Deploy $old $bz 'Unknown\Unknown.dll' 1
    Deploy $new $bz 'NoShinyForYou\NoShinyForYou.dll' 2
    Deploy $solo $bz 'SnapBuilder\SnapBuilder.dll' 1
    Check ((Status $fake)[1] -match 'NoShinyForYou') 'latest saved Vortex deployment'
    Deploy $solo $bz 'SnapBuilder\SnapBuilder.dll' 4
    Check ((Status $fake)[1] -match 'placement') 'newer parked profile'
    Deploy $live $bz 'BetterScannerRoom\BetterScannerRoom.dll' 1
    Check ((Status $fake)[1] -match 'BetterScannerRoom') 'live profile wins'
    Deploy $live 'subnautica' 'RadialTabs\RadialTabs.dll' 5
    Reject {Status $fake} 'wrong game'
    foreach($name in '..\bad.dll','C:\other.dll','//outside/x.dll','RadialTabs/secret.dll:stream'){
        Deploy $live $bz $name 5
        Reject {Status $fake} "unsafe path $name"
    }
    Deploy $live $bz 'RadialTabs\RadialTabs.dll' 5
    [IO.Directory]::CreateDirectory("$live\RadialTabs") | Out-Null
    [IO.File]::WriteAllBytes("$live\RadialTabs\RadialTabs.dll",[byte[]]::new(66560))
    Check ((Status $fake)[2] -eq 'none') 'tampered DLL stays out'
    Check (!(Test-Path -LiteralPath $sync)) 'scan is read only'
    if($Game) {
        # Only the test process sees this disposable host. Read the actual
        # deployment and pinned artwork in place without touching either.
        $scan=Status $Game
        Write-Output $scan[0]
        if($scan[2] -eq 'ready'){
            $radial=$scan[1].Contains('Radial Tabs 2.0.0')
            $features=$scan[1].Contains('Synced features in this pack')
            $hud="$root\plugins\BelowZeroReadouts\BelowZeroReadouts.dll"
            [IO.Directory]::CreateDirectory((Split-Path $hud)) | Out-Null
            [IO.File]::WriteAllBytes($hud,[byte[]]@(1,2,3))
            $local="$root\plugins\Local\Local.dll"
            [IO.Directory]::CreateDirectory((Split-Path $local)) | Out-Null
            [IO.File]::WriteAllBytes($local,[byte[]]@(4,5,6))
            Check (!(Offer $Game {param($kind,$digest,$text) $false})) 'approval declined'
            Check (!(Test-Path "$sync\Current.txt") -and !(Test-Path "$sync\WorkshopIcons.txt")) 'no changes after declining'
            if($env:BZ_MONITOR_TEST_GAME -and $scan[4] -eq 'sorters') {
                $manage=$api.GetMethod('ManageShared')
                $onlyLockers=[Func[string,string,string,bool]]{
                    param($kind,$digest,$text)
                    return $kind -eq 'share' -and $text.Contains('AutosortLocker.png') -and $text.Contains('AutosortExUnload.png') -and
                        !$text.Contains('ResourceMonitorBuildable') -and !$text.Contains('AutosortLockers.dll')
                }
                Check ($manage.Invoke($null,@('share',$Game,'',$onlyLockers)) -eq 0) 'regular profile shares only the four original sorter icons'
                Check ((Get-Item "$sync\WorkshopIcons.txt").Length -eq 64 -and !(Test-Path "$sync\Current.txt")) 'separate host-only approval'
                Check ($manage.Invoke($null,@('unshare',$Game,'',$null)) -eq 0 -and !(Test-Path "$sync\WorkshopIcons.txt") -and
                    !(Test-Path "$sync\Share.txt")) 'stop sharing revokes both approvals'
            }
            $qmod=Join-Path $Game 'QMods\SwimChargeInventory\SwimChargeInventory.dll'
            if($scan[1].Contains('SwimChargeInventory - Backpack charging') -and (Test-Path $qmod)){
                $qdir="$fake\QMods"
                $testDll="$qdir\SwimChargeInventory\SwimChargeInventory.dll"
                [void][IO.Directory]::CreateDirectory((Split-Path $testDll))
                $record=@{gameId=$bz;version=1;deploymentTime=5;files=@(@{relPath='SwimChargeInventory/SwimChargeInventory.dll';target=''})}
                [IO.File]::WriteAllText("$qdir\vortex.deployment.qmodmanager-mod.json",($record | ConvertTo-Json -Depth 4))
                [IO.File]::Copy($qmod,$testDll)
                $review=Status $fake
                Check ($review[2] -eq 'ready' -and $review[0] -match '0 plugin.*1 synced') 'standalone QMod feature without Radial Tabs'
                [IO.File]::Copy($qmod,$local,$true)
                Reject {Offer $fake { $true }} 'renamed gameplay DLL cannot piggyback on local mods'
                [IO.File]::WriteAllBytes($local,[byte[]]@(4,5,6))
                Reject {Offer $fake {param($kind,$digest,$text) [IO.File]::AppendAllText($testDll,'drift'); $true }} 'deployment changes during review'
                Check ((Status $fake)[2] -eq 'none' -and !(Test-Path "$sync\Current.txt")) 'tampered QMod not activated'
                [IO.File]::WriteAllBytes($testDll,[byte[]]@())
                Check ((Status $fake)[2] -eq 'none') 'partial deployment is skipped'
                [IO.File]::Copy($qmod,$testDll,$true)
                $art=Join-Path (Split-Path $Game -Parent) 'Subnautica\BepInEx\plugins\TechPistol\Assets\TechPistol'
                $assets=Join-Path (Split-Path $root -Parent) 'Assets'
                [void][IO.Directory]::CreateDirectory($assets)
                [IO.File]::Copy($art,"$assets\TechPistol")
                Check (Offer $fake {param($kind,$digest,$text) $text.Contains('Features.txt') -and !$text.Contains('RadialTabs.dll') -and !$text.Contains('SwimChargeInventory.dll')}) 'approve feature data without sharing DLL'
                Check ((Status $fake)[2] -eq 'active') 'single feature profile selected'
                [IO.File]::AppendAllText($testDll,'changed')
                Check ((Status $fake)[2] -eq 'changed') 'changed QMod requires new approval'
            }
            Check (Offer $Game {param($kind,$digest,$text)
                $kind -eq 'vortex' -and $digest.Length -eq 64 -and $text.Contains('RadialTabs.dll') -eq $radial -and $text.Contains('Local.dll') -and $text.Contains('Features.txt') -eq $features
            }) 'explicit approval'
            $id=[IO.File]::ReadAllText("$sync\Current.txt")
            Check ($id -eq [IO.File]::ReadAllText("$sync\Share.txt") -and $id -eq [IO.File]::ReadAllText("$sync\Approved\$id.txt")) 'exact digest'
            $selection=Status $Game
            Check ($selection[2] -eq 'active' -and $selection[3] -eq 'vortex') 'host role'
            if($env:BZ_MONITOR_TEST_GAME -and $scan[4] -eq 'sorters') {
                Check ($selection[4] -eq 'sorters' -and $selection[1].Contains('ResourceMonitorBuildableLarge.png') -and
                    (Get-Item "$sync\WorkshopIcons.txt").Length -eq 64) 'Vortex review shows original locker and monitor files'
                $expected=[IO.File]::ReadAllText("$sync\WorkshopIcons.txt")
                [IO.File]::WriteAllText("$sync\WorkshopIcons.txt",('A'*64))
                $changed=Status $Game
                Check ($changed[2] -eq 'active' -and $changed[4] -eq 'review') 'previous sharing approval does not grant icon sharing or block play'
                Check (Offer $Game { param($kind,$digest,$text) $text.Contains('AutosortExUnload.png') -and $text.Contains('ResourceMonitorBuildableSmall.png') }) 'approve original images'
                Check ([IO.File]::ReadAllText("$sync\WorkshopIcons.txt") -eq $expected) 'approval restored without editing mod profile'
            }
            $plugins="$sync\Profiles\$id\plugins"
            $baseline=Join-Path $PSScriptRoot '..\src\bin\BelowZeroReadouts\Release\net472\BelowZeroReadouts.dll'
            if((Test-Path -LiteralPath $baseline) -and $env:BZ_MONITOR_TEST_GAME){
                $saved=$env:LOCALAPPDATA
                try {
                    $env:LOCALAPPDATA="$here\fresh"
                    $isolated="$env:LOCALAPPDATA\BelowZeroCoopMods\BepInEx"
                    $pins="$isolated\Sync"
                    [void][IO.Directory]::CreateDirectory("$isolated\plugins\BelowZeroReadouts")
                    [void][IO.Directory]::CreateDirectory($pins)
                    [IO.File]::Copy((Resolve-Path $baseline).ProviderPath,"$isolated\plugins\BelowZeroReadouts\BelowZeroReadouts.dll")
                    $flags=[Reflection.BindingFlags]'Static,NonPublic'
                    $obj=[Reflection.BindingFlags]'Instance,NonPublic'
                    $mod=$api.Assembly.GetType('BelowZeroMods.ModSet',$true)
                    $base=$mod.GetMethod('Capture',$flags).Invoke($null,@("$isolated\plugins"))
                    $defaultSet=$mod.GetMethod('IncludePistol',$obj).Invoke($base,@())
                    $std=$mod.GetProperty('Digest',$obj).GetValue($defaultSet,$null)
                    $runtime=$api.Assembly.GetType('BelowZeroMods.GuestOffer',$true).GetMethod('RuntimeId',$flags).Invoke($null,@($true,$true))
                    [IO.File]::WriteAllText("$pins\SharedRuntime.txt",$runtime)
                    [IO.File]::WriteAllText("$pins\Standard.txt",$std)
                    $auto=$api.GetMethod('PrepareAutomaticProfile')
                    $state=$api.GetMethod('SharedStatus')
                    $action=$api.GetMethod('ManageShared')
                    [IO.File]::WriteAllText("$isolated\plugins\private.json",'private')
                    Check (!$auto.Invoke($null,@($Game)) -and !(Test-Path "$pins\Current.txt") -and
                        $state.Invoke($null,@())[2] -eq 'private') 'unreviewed additions keep the profile private'
                    [IO.File]::Move("$isolated\plugins\private.json","$here\private.json")
                    Check ($auto.Invoke($null,@($Game)) -and !(Test-Path "$pins\Share.txt") -and
                        !(Test-Path "$pins\WorkshopIcons.txt")) 'real host auto selection without prompts, Share.txt or separate icon receipts'
                    $digest=[IO.File]::ReadAllText("$pins\Current.txt")
                    $autoPlugins="$pins\Profiles\$digest\plugins"
                    Check ((Get-ChildItem -LiteralPath $autoPlugins -File -Recurse).Count -eq (1+2*[int]$radial+[int]$features) -and
                        $state.Invoke($null,@())[6] -eq 'auto' -and (Status $Game)[2] -eq 'active') 'only reviewed assets and features selected'
                    Check ($auto.Invoke($null,@($Game)) -and [IO.File]::ReadAllText("$pins\Automatic.txt") -ceq $digest) 'idempotent automatic setup'
                    Check ($action.Invoke($null,@('unshare',$Game,$std,$null)) -eq 0 -and !$auto.Invoke($null,@($Game)) -and
                        $state.Invoke($null,@())[2] -eq 'private') 'stop persists across automatic preparation'
                    Check ($action.Invoke($null,@('resume',$Game,$std,$null)) -eq 0 -and $auto.Invoke($null,@($Game))) 'host can resume without reviewing approved mods'
                    [IO.File]::WriteAllText("$pins\Pending.bin",'waiting')
                    Check ($auto.Invoke($null,@($fake)) -and [IO.File]::ReadAllText("$pins\Current.txt") -eq $digest -and
                        [IO.File]::ReadAllText("$pins\Pending.bin") -eq 'waiting') 'pending guest download always wins'
                    [IO.File]::Delete("$pins\Pending.bin")
                    Check ($auto.Invoke($null,@($fake)) -and !(Test-Path "$pins\Current.txt") -and
                        $state.Invoke($null,@())[0] -eq $std) 'removed or altered mods are no longer shared on refresh'
                    Check ($auto.Invoke($null,@($Game)) -and [IO.File]::ReadAllText("$pins\Current.txt") -eq $digest) 'reviewed deployment restores automatically'
                    Check ($action.Invoke($null,@('local',$Game,$std,$null)) -eq 0 -and $auto.Invoke($null,@($Game)) -and
                        !(Test-Path "$pins\Current.txt") -and $state.Invoke($null,@())[0] -eq $std) 'explicit standard selection retained on restart'
                } finally { $env:LOCALAPPDATA=$saved }
            }
            Check ((Get-ChildItem -LiteralPath $plugins -Recurse -File).Count -eq (2+2*[int]$radial+[int]$features)) 'only local and reviewed files'
            Check ((Test-Path "$plugins\RadialTabs\Credits.txt") -eq $radial -and (Test-Path "$plugins\BelowZeroReadouts\BelowZeroReadouts.dll")) 'credits and readouts'
            if($features) {
                $featureList=Get-Content -LiteralPath "$plugins\BelowZeroCoop\Features.txt"
                Check ($featureList[0] -eq 'Below Zero Co-op features v1' -and $featureList.Count -gt 1) 'exact feature manifest'
                Check (!($featureList -match '[\\/:=]|\.dll')) 'no paths, configuration or local binaries'
                $ruleRows=$api.GetMethod('ReadHostSettings').Invoke($null,@())
                if($featureList -contains 'SnapBuilder'){Check ([bool]($ruleRows -match '^SnapStep\|')) 'launcher shows grid settings'}
            }
            [IO.File]::WriteAllBytes($local,[byte[]]@(7,8,9))
            Check ((Status $Game)[2] -eq 'changed') 'local update needs review'
            [IO.File]::WriteAllText("$sync\Current.txt",('A'*64))
            Reject {Offer $Game { $true }} 'guest selection stays separate'
            Check ([IO.File]::ReadAllText("$sync\Share.txt") -eq $id) 'guest cannot replace approval'
        }
    }
    Write-Output "PASS Vortex ($script:checks checks)"
}
finally {
    $env:LOCALAPPDATA=$previousLocal
}
