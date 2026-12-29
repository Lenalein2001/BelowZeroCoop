#requires -Version 5.1
# Use the embedded helper from the previous signed release.
# Only use a disposable Unified.ps1 profile.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$EarlierHelper,
    [Parameter(Mandatory)][string]$Fixture
)
$ErrorActionPreference='Stop'
$Fixture=(Resolve-Path -LiteralPath $Fixture).ProviderPath
if ($Fixture -notlike "$env:TEMP\CodexTaskScratch\*\u*" -or (Split-Path $Fixture -Leaf) -cnotmatch '^u[0-9a-f]{8}$') {
    throw 'Expected an isolated Unified fixture.'
}
$env:LOCALAPPDATA="$Fixture\l"
$env:APPDATA="$Fixture\r"
$game="$Fixture\steamapps\common\SubnauticaZero"
$root="$env:LOCALAPPDATA\BelowZeroCoopMods"
$storage="$root\BepInEx"
$sync="$storage\Sync"
$old=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($EarlierHelper))
$image=[IO.File]::ReadAllBytes($Launcher)
$exe=[Reflection.Assembly]::Load($image)
$inputStream=$exe.GetManifestResourceStream('Sync')
try {
    $buffer=[IO.MemoryStream]::new()
    $inputStream.CopyTo($buffer)
    $new=[Reflection.Assembly]::Load($buffer.ToArray())
} finally {$inputStream.Dispose();$buffer.Dispose()}
$from=$old.GetName().Version
$to=$new.GetName().Version
if ($from -ge $to -or $to -ne $exe.GetName().Version){throw 'Use different old and new builds.'}
$prior=$old.GetType('BelowZeroMods.GuestSetup',$true)
$next=$new.GetType('BelowZeroMods.GuestSetup',$true)
$release=$old.GetType('BelowZeroMods.LauncherRelease',$true)
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$version=$release.GetField('Current',$flags).GetValue($null)
$pending="$root\Updates\Pending.bzu"
$active="$root\Updates\Active.receipt"
$pin="$sync\Launcher.sha256"
$target="$root\Shared\$($to.ToString(3))\BelowZeroCoop.exe"
$sha=(Get-FileHash -LiteralPath $Launcher).Hash
foreach ($p in $pending,"$sync\Pending.bin","$sync\Rejoin.request","$sync\Rejoin.ack","$sync\Rejoin.ready","$root\Updates\Attempt.sha256") {
    if(Test-Path -LiteralPath $p){throw 'Unexpected pending request in fixture.'}
}
if ((Get-FileHash -LiteralPath $target).Hash -cne $sha -or [IO.File]::ReadAllText($pin) -cne $sha) {throw 'Use the matching package fixture.'}
$keep=Join-Path $Fixture ('handoff-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($keep)
$receipt=[IO.File]::ReadAllBytes($active)
$expected=[BitConverter]::ToString($receipt,24,32).Replace('-','')
$hostProfile=[IO.File]::ReadAllText("$sync\Standard.txt")
$plan='BZ1|'+[DateTime]::UtcNow.Ticks+'|76561198000000002|+bzfriend 76561198000000001.'+[guid]::NewGuid().ToString('N')+'|'+$hostProfile+'|'+$expected
$ack=$prior.GetMethod('AcknowledgeRejoin')
$take=$next.GetMethod('TakeRejoin')
$arm=$next.GetMethod('ArmRejoin')
[IO.File]::Move($active,"$keep\active")
try {
    [IO.File]::WriteAllText($pin,'D'*64)
    [IO.File]::WriteAllText("$sync\Rejoin.request",$plan)
    if($ack.Invoke($null,@())){throw 'Acknowledged without a staged release.'}
    $parameters=[object[]]::new(3)
    $parameters[0]=$storage
    $parameters[1]=$image
    $parameters[2]=$version
    if(!$release.GetMethod('Stage',$flags).Invoke($null,$parameters)){throw 'Old version rejected a valid signed update.'}
    [IO.File]::WriteAllText("$sync\Rejoin.request",$plan.Replace($expected,'E'*64))
    if($ack.Invoke($null,@())){throw 'Wrong update acknowledged.'}
    [IO.File]::WriteAllText("$sync\Rejoin.request",$plan)
    if(!$ack.Invoke($null,@()) -or [IO.File]::ReadAllText("$sync\Rejoin.ack") -cne $plan){throw 'Expected an exact acknowledgment.'}
    $stream=$prior.GetMethod('NextLauncher').Invoke($null,@($from,$false))
    try {
        if($stream.Name -ne $target -or $take.Invoke($null,@()) -cne $plan -or $take.Invoke($null,@()) -or (Test-Path -LiteralPath "$sync\Rejoin.ack")){throw 'Failed one-use cross-version handoff.'}
        $blocked=$false
        try {$arm.Invoke($null,@($plan))} catch {$blocked=$true}
        if(!$blocked -or (Test-Path "$sync\Rejoin.ready")){throw 'Rejoin allowed before activation.'}
        $start=[Diagnostics.ProcessStartInfo]::new($stream.Name,"--prepare `"$game`"")
        $start.UseShellExecute=$false
        $start.CreateNoWindow=$true
        $start.WorkingDirectory=$Fixture
        $app=[Diagnostics.Process]::Start($start)
        try {
            if(!$app.WaitForExit(90000) -or $app.ExitCode -ne 0){throw 'Updated setup did not finish.'}
        } finally {$app.Dispose()}
    } finally { if($stream){$stream.Dispose()} }
    if([IO.File]::ReadAllText($pin) -cne $sha -or (Test-Path $pending) -or
        (Get-FileHash $active).Hash -cne (Get-FileHash "$keep\active").Hash){throw 'Update was not activated.'}
    $arm.Invoke($null,@($plan))
    if([IO.File]::ReadAllText("$sync\Rejoin.ready") -cne $plan){throw 'Restart lost the original Steam session or profile.'}
    Write-Output "PASS signed update handoff $from to $to, matching acknowledgement, verified activation, one-time request and same-session return"
} finally {
    [IO.File]::WriteAllText($pin,$sha)
    [IO.File]::WriteAllBytes($active,$receipt)
    foreach($p in $pending,"$sync\Rejoin.ack","$sync\Rejoin.request","$sync\Rejoin.ready","$root\Updates\Attempt.sha256"){[IO.File]::Delete($p)}
}
