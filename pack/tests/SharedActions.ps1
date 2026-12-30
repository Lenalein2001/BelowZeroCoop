#requires -Version 5.1
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$Storage,
    [Parameter(Mandatory)][string]$Scratch
)
$ErrorActionPreference='Stop'
if (!$Storage.StartsWith($Scratch+'\') -or !$env:LOCALAPPDATA.StartsWith($Scratch+'\')) { throw 'Fixture paths required.' }
$exe=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Launcher))
$names=$exe.GetManifestResourceNames()
if ($names.Count -ne 2 -or $names -notcontains 'Sync' -or $names -notcontains 'Standard') { throw 'Unexpected launcher resources.' }
$network=$exe.GetType('NetworkSetup',$true)
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$image=$network.GetMethod('Image',$flags).Invoke($null,@($sid))
$source="$env:APPDATA\.botbenson\Subnautica Below Zero\Game\Core\NetBird"
$known=$network.GetMethod('Known',$flags)
$old='"'+$source+'\netbird.exe" service run --log-level info --daemon-addr tcp://127.0.0.1:41731 --log-file C:\ProgramData\Netbird\client.log'
foreach($path in $image,$old,$old.Replace('tcp://127.0.0.1:41731','npipe://netbird')) {
    if(!$known.Invoke($null,@($path,$source,$image))) { throw 'Expected BZ MP service registration.' }
}
foreach($path in ($image+' --extra'),$old.Replace($source,'C:\Program Files\NetBird'),$old.Replace('127.0.0.1','0.0.0.0'),$image.Replace($sid,'S-1-1-0')) {
    if($known.Invoke($null,@($path,$source,$image))) { throw 'Unexpected service accepted.' }
}
$running=$network.GetMethod('RunningResult',$flags)
foreach($case in @(
    @($false,$true,$false,21,22), @($false,$false,$false,21,22), @($false,$false,$true,21,22),
    @($false,$false,$true,0,0), @($true,$false,$true,0,0), @($true,$false,$false,21,12),
    @($true,$false,$true,21,21)
)) {
    if($running.Invoke($null,$case[0..3]) -ne $case[4]) {throw 'Network check offered an unusable repair.'}
}
Write-Output 'PASS service registration and running legacy service checks, no service installation or repair'
$stream=$exe.GetManifestResourceStream('Sync')
try {
    $buffer=[IO.MemoryStream]::new()
    $stream.CopyTo($buffer)
    $helper=[Reflection.Assembly]::Load($buffer.ToArray())
} finally { $stream.Dispose(); $buffer.Dispose() }
$api=$helper.GetType('BelowZeroMods.GuestSetup',$true)
$unified=$exe.GetType('Unified',$true)
$unified.GetField('Storage',$flags).SetValue($null,$Storage)
$unified.GetField('Game',$flags).SetValue($null,$Game)
$testDesktop=[IO.Path]::Combine($Scratch,('link-'+[Guid]::NewGuid().ToString('N').Substring(0,8)))
[void][IO.Directory]::CreateDirectory($testDesktop)
$writeLink=$exe.GetType('CoopWindow',$true).GetMethod('WriteShortcut',$flags)
$linkPath=$writeLink.Invoke($null,@($testDesktop))
if([IO.Path]::GetDirectoryName($linkPath) -cne $testDesktop){throw 'Shortcut outside test folder.'}
$link=(New-Object -ComObject WScript.Shell).CreateShortcut($linkPath)
$pinned=Join-Path ([IO.Path]::GetDirectoryName($Storage)) 'Shared\0.14.0\BelowZeroCoop.exe'
if ($link.TargetPath -ne $pinned -or $link.Arguments -cne '--play' -or
    $link.WorkingDirectory -ne [IO.Path]::GetDirectoryName($pinned)) {throw 'Wrong Play shortcut.'}
$before=(Get-FileHash -LiteralPath $linkPath).Hash
$rejected=$false
try { $writeLink.Invoke($null,@($testDesktop)) } catch {$rejected=$true}
if(!$rejected -or $before -cne (Get-FileHash -LiteralPath $linkPath).Hash) {throw 'Shortcut collision.'}
Write-Output 'PASS one-click shortcut in isolated folder, target, play switch and existing shortcut preserved'
$oldExe=Join-Path (Split-Path $PSScriptRoot -Parent) 'out\BelowZeroCoop-0.10.0.exe'
$older=Join-Path ([IO.Path]::GetDirectoryName($Storage)) 'Shared\0.10.0\BelowZeroCoop.exe'
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($older))
[IO.File]::Copy($oldExe,$older)
$upgradeLink=$exe.GetType('CoopWindow',$true).GetMethod('UpdateShortcut',$flags)
$link.TargetPath=$older
$link.WorkingDirectory=[IO.Path]::GetDirectoryName($older)
$link.Arguments='--custom'
$link.Save()
$customHash=(Get-FileHash -LiteralPath $linkPath).Hash
$upgradeLink.Invoke($null,@($testDesktop))
if((Get-FileHash -LiteralPath $linkPath).Hash -cne $customHash){throw 'Custom shortcut changed.'}
$link.Arguments='--play'
$link.Save()
$upgradeLink.Invoke($null,@($testDesktop))
$updated=(New-Object -ComObject WScript.Shell).CreateShortcut($linkPath)
if($updated.TargetPath -ne $pinned -or $updated.Arguments -cne '--play' -or
    $updated.WorkingDirectory -ne [IO.Path]::GetDirectoryName($pinned)){throw 'Old play shortcut was not updated.'}
Write-Output 'PASS managed 0.10.0 desktop shortcut upgraded and customized shortcut preserved'
$manage=$api.GetMethod('ManageShared')
$status=$api.GetMethod('SharedStatus')
$standard=[IO.File]::ReadAllText("$Storage\Sync\Standard.txt")
$active=$status.Invoke($null,@())
if($active[0] -cne $standard -or $active[1] -ne 'local' -or $active[2] -ne 'shared' -or
    $active[6] -ne 'auto' -or (Test-Path "$Storage\Sync\Share.txt")) {throw 'Expected automatic standard profile sharing.'}
$fixtureMod="$Storage\plugins\extra.txt"
[IO.File]::WriteAllText($fixtureMod,'fixture '+[guid]::NewGuid().ToString('N'))
$id=$status.Invoke($null,@())[0]
if ($id -ceq $standard) {throw 'Mod change missed.'}
if($status.Invoke($null,@())[2] -ne 'private') {throw 'Custom files were automatically shared.'}
$decline=[Func[string,string,string,bool]]{param($kind,$digest,$files) return $false}
$approve=[Func[string,string,string,bool]]{param($kind,$digest,$files)
    return ($kind -in 'share','trust' -and $digest -ceq $id -and $files.Contains('extra.txt'))
}
function Invoke-ProfileAction([string]$Command,$Consent,[int]$ExitCode) {
    $result=$manage.Invoke($null,@($Command,$Game,$standard,$Consent))
    if($result -ne $ExitCode) {throw "Unexpected result for $Command ($result)."}
}
Invoke-ProfileAction 'share' $decline 1
if(Test-Path "$Storage\Sync\Share.txt"){throw 'Share cancellation ignored.'}
Invoke-ProfileAction 'share' $approve 0
if($status.Invoke($null,@())[2] -ne 'shared' -or (Test-Path "$Storage\Sync\Invites")) {throw 'Expected sharing without a ZIP.'}
Invoke-ProfileAction 'unshare' $null 0
if(!(Test-Path "$Storage\Sync\NoShare.txt") -or $status.Invoke($null,@())[2] -ne 'private'){throw 'Stop sharing was ignored.'}
$type=$helper.GetType('BelowZeroMods.ModSet',$true)
$set=$type.GetMethod('Capture',$flags).Invoke($null,@("$Storage\plugins"))
$obj=[Reflection.BindingFlags]'Instance,NonPublic'
$full=$type.GetMethod('IncludePistol',$obj).Invoke($set,@())
$type.GetMethod('Stage',$obj).Invoke($full,@($Storage))
[IO.File]::Delete($fixtureMod)
if($status.Invoke($null,@())[2] -ne 'private') {throw 'Returning to standard cleared the opt-out.'}
Invoke-ProfileAction 'resume' $null 0
if($status.Invoke($null,@())[2] -ne 'shared' -or (Test-Path "$Storage\Sync\NoShare.txt")){throw 'Standard pack did not resume.'}
Write-Output 'PASS automatic standard mod sharing, private extras and persistent Stop sharing'
$requestPath=Join-Path $Storage 'Sync\Rejoin.request'
$readyPath=Join-Path $Storage 'Sync\Rejoin.ready'
$digestPath=Join-Path $Storage 'Sync\SteamPending.txt'
$take=$api.GetMethod('TakeRejoin')
$arm=$api.GetMethod('ArmRejoin')
function New-TestReturn([long]$Time,[string]$Digest) {
    'BZ1|'+$Time+'|76561198000000002|+bzfriend 76561198000000001.'+[guid]::NewGuid().ToString('N')+'|'+$Digest
}
function Assert-NoRejoin([string]$Record) {
    $blocked=$false
    try { $arm.Invoke($null,@($Record)) } catch { $blocked=$true }
    if(!$blocked -or (Test-Path -LiteralPath $readyPath)){throw 'Invalid rejoin accepted.'}
}
$request=New-TestReturn ([datetime]::UtcNow.Ticks) $id
$old=New-TestReturn ([datetime]::UtcNow.AddMinutes(-6).Ticks) $id
[IO.File]::WriteAllText($requestPath,$request)
if ($api.GetMethod('AcknowledgeRejoin').Invoke($null,@())) {throw 'Acknowledged without a Steam receipt.'}
if ($take.Invoke($null,@()) -or (Test-Path -LiteralPath $requestPath)) {throw 'No Steam download receipt required.'}
[IO.File]::WriteAllText($digestPath,$id)
foreach ($invalid in @($old,($request+' --extra'),(New-TestReturn ([datetime]::UtcNow.Ticks) $standard))) {
    [IO.File]::WriteAllText($requestPath,$invalid)
    if ($take.Invoke($null,@()) -or (Test-Path -LiteralPath $requestPath)) {throw 'Accepted an invalid request.'}
}
[IO.File]::WriteAllText($requestPath,$request)
if (!$api.GetMethod('AcknowledgeRejoin').Invoke($null,@()) -or
    [IO.File]::ReadAllText("$Storage\Sync\Rejoin.ack") -cne $request) {throw 'No exact acknowledgement.'}
if ($take.Invoke($null,@()) -cne $request -or $take.Invoke($null,@())) {throw 'Expected exactly one rejoin offer.'}
if (Test-Path -LiteralPath "$Storage\Sync\Rejoin.ack"){throw 'Stale acknowledgement.'}
Assert-NoRejoin $request
Invoke-ProfileAction 'review' $null 1
Invoke-ProfileAction 'review' $decline 1
Assert-NoRejoin $request
if($status.Invoke($null,@())[0] -cne $standard -or !(Test-Path "$Storage\Sync\Pending.bin")) {throw 'Unapproved files activated.'}
$preview=$status.Invoke($null,@())[5]
if(!$preview.Contains('extra.txt') -or !$preview.Contains($id)) {throw 'Pending file list and digest missing from Mods.'}
Invoke-ProfileAction 'review' $approve 0
Assert-NoRejoin $old
Assert-NoRejoin (New-TestReturn ([datetime]::UtcNow.Ticks) $standard)
$arm.Invoke($null,@($request))
if([IO.File]::ReadAllText($readyPath) -cne $request) {throw 'Rejoin did not match the reviewed profile.'}
if($status.Invoke($null,@())[0] -cne $id -or (Test-Path "$Storage\Sync\Pending.bin")) {throw 'Trusted file selection failed.'}
Invoke-ProfileAction 'local' $null 0
if(Test-Path -LiteralPath $readyPath){throw 'Use my mods retained a rejoin request.'}
Write-Output 'PASS launcher rejoin only after matching Steam receipt and consent, expiry, cancellation and reset'
$type.GetMethod('Stage',$obj).Invoke($full,@($Storage))
Invoke-ProfileAction 'review' $null 0
if($status.Invoke($null,@())[0] -cne $id) {throw 'Previously approved files did not resume.'}
Invoke-ProfileAction 'local' $null 0
if($status.Invoke($null,@())[0] -cne $standard) {throw 'Local selection failed.'}
Write-Output 'PASS launcher actions, no-ZIP sharing, consent, decline, reuse and restore'

# A guest download never owns the Vortex receipt. Select a different
# approved profile, recover the original, then repeat without Vortex.
$startMenu=$api.GetMethod('ChooseStartMenu')
$startMenu.Invoke($null,@('multiplayer'))
if(![IO.File]::ReadAllText("$Storage\Sync\PlayMenu.request").StartsWith('multiplayer|')){throw 'Wrong default multiplayer request.'}
$startMenu.Invoke($null,@('friends'))
$arm.Invoke($null,[object[]](,$null))
if(Test-Path "$Storage\Sync\PlayMenu.request"){throw 'Normal launch kept a stale menu request.'}
$originalBytes=[IO.File]::ReadAllBytes("$Storage\Sync\Profiles\$id\plugins\extra.txt")
$storedStandard=$type.GetMethod('Capture',$flags).Invoke($null,@("$Storage\plugins"))
$storedStandard=$type.GetMethod('IncludePistol',$obj).Invoke($storedStandard,@())
$storedStandard.GetType().GetMethod('Select',$obj).Invoke($storedStandard,@($Storage,$Game))
[IO.File]::WriteAllText("$Storage\Sync\Vortex.txt",$id)
Invoke-ProfileAction 'unshare' $null 0
Invoke-ProfileAction 'restoreHost' $null 0
if($status.Invoke($null,@())[0] -cne $id -or $status.Invoke($null,@())[2] -ne 'private'){throw 'Host switch lost the pack or the sharing opt-out.'}
if([Convert]::ToBase64String($originalBytes) -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes("$Storage\Sync\Profiles\$id\plugins\extra.txt"))){throw 'Host pack changed.'}
[IO.File]::Delete("$Storage\Sync\Vortex.txt")
Invoke-ProfileAction 'restoreHost' $null 0
if($status.Invoke($null,@())[0] -cne $standard -or $status.Invoke($null,@())[1] -ne 'local'){throw 'Did not recover local pack.'}
Invoke-ProfileAction 'resume' $null 0
Write-Output 'PASS return from guest to hosting, stored Vortex pack, sharing preference and local fallback'

# UI event ordering, with all Steam dispatches intercepted in memory.
$flow=Join-Path $Scratch ('flow-'+[guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($flow)
$runtimeId=[IO.File]::ReadAllText("$Storage\Sync\SharedRuntime.txt")
$cecil="$Storage\Sync\Runtime\$runtimeId\core\Mono.Cecil.dll"
if ((Get-FileHash -LiteralPath $cecil).Hash -cne '7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6') {throw 'Expected verified Mono.Cecil.'}
[IO.File]::Copy($cecil,"$flow\Mono.Cecil.dll")
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:$flow\Mono.Cecil.dll" "/out:$flow\LauncherSmoke.exe" "$PSScriptRoot\LauncherSmoke.fixture"
if ($LASTEXITCODE){throw 'Offscreen launcher test did not compile.'}
function Test-OffscreenMode([string]$Mode) {
    & "$flow\LauncherSmoke.exe" $Launcher $Game $Mode
    if ($LASTEXITCODE) {throw "Launcher flow failed in $Mode."}
}
Test-OffscreenMode 'multiplayer'
Test-OffscreenMode 'shortcut-play'
Test-OffscreenMode 'shortcut-host'
Test-OffscreenMode 'shortcut-friends'
$type.GetMethod('Stage',$obj).Invoke($full,@($Storage))
Invoke-ProfileAction 'review' $null 0
if($status.Invoke($null,@())[0] -cne $id){throw 'Expected guest selection for host recovery.'}
Test-OffscreenMode 'guest-play'
if($status.Invoke($null,@())[0] -cne $id){throw 'Default Play must keep the approved guest pack.'}
Test-OffscreenMode 'host-again'
$type.GetMethod('Stage',$obj).Invoke($full,@($Storage))
Invoke-ProfileAction 'review' $null 0
if($status.Invoke($null,@())[0] -cne $id){throw 'Expected guest selection for the legacy host shortcut.'}
Test-OffscreenMode 'shortcut-restore'
if($status.Invoke($null,@())[0] -cne $standard -or !(Test-Path "$Storage\Sync\Profiles\$id\plugins\extra.txt")){throw 'Host action did not retain the guest pack.'}
Test-OffscreenMode 'fast'
Test-OffscreenMode 'second-play'
Test-OffscreenMode 'late-play'
Test-OffscreenMode 'second-cancel'
Test-OffscreenMode 'repair-only'
Test-OffscreenMode 'repair-play'
Test-OffscreenMode 'repair-decline'
Test-OffscreenMode 'offline'
Test-OffscreenMode 'invalid'
Test-OffscreenMode 'deferred'
Test-OffscreenMode 'cancel'
Test-OffscreenMode 'folder'
Test-OffscreenMode 'setup-only'
Test-OffscreenMode 'setup-decline'
Test-OffscreenMode 'setup-play'
Test-OffscreenMode 'resume-invalid'
[IO.File]::WriteAllText($fixtureMod,'review '+[guid]::NewGuid().ToString('N'))
$customId=$status.Invoke($null,@())[0]
$testSet=$type.GetMethod('Capture',$flags).Invoke($null,@("$Storage\plugins"))
$customProfile=$type.GetMethod('IncludePistol',$obj).Invoke($testSet,@())
[IO.File]::Delete($fixtureMod)
foreach ($mode in 'resume-decline','resume-accept','resume-known') {
    $type.GetMethod('Stage',$obj).Invoke($customProfile,@($Storage))
    $return=New-TestReturn ([datetime]::UtcNow.Ticks) $customId
    [IO.File]::WriteAllText($digestPath,$customId)
    [IO.File]::WriteAllText($requestPath,$return)
    Test-OffscreenMode $mode
    if($mode -ne 'resume-decline' -and [IO.File]::ReadAllText($readyPath) -cne $return){throw 'Wrong launch destination.'}
    Invoke-ProfileAction 'local' $null 0
}
$updateFolder=Join-Path ([IO.Path]::GetDirectoryName($Storage)) 'Updates'
$incoming=Join-Path $updateFolder 'Pending.bzu'
$receipt=[IO.File]::ReadAllBytes((Join-Path $updateFolder 'Active.receipt'))
$payloadHash=[BitConverter]::ToString($receipt,24,32).Replace('-','')
$upgrade=(New-TestReturn ([datetime]::UtcNow.Ticks) $customId)+'|'+$payloadHash
Assert-NoRejoin ($upgrade.Substring(0,$upgrade.Length-64)+('A'*64))
[IO.File]::WriteAllText($requestPath,$upgrade)
if($take.Invoke($null,@())){throw 'Forwarded a rejoin without the matching staged release.'}
[IO.File]::Copy($Launcher,$incoming)
try {
    [IO.File]::WriteAllText($requestPath,$upgrade)
    Test-OffscreenMode 'resume-update'
    if([IO.File]::ReadAllText($readyPath) -cne $upgrade -or $take.Invoke($null,@()) -or
        $status.Invoke($null,@())[0] -cne $standard){throw 'Update rejoin bypassed local mod controls.'}
    Invoke-ProfileAction 'local' $null 0
} finally {[IO.File]::Delete($incoming)}
Write-Output 'PASS offscreen launcher actions, queued play, cancellation, normal game exit, review and one-time rejoin'
