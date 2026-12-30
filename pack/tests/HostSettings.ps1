#requires -Version 5.1
param([Parameter(Mandatory)][string]$Launcher,[Parameter(Mandatory)][string]$ScratchRoot)
$ErrorActionPreference='Stop'
$env:LOCALAPPDATA=Join-Path $ScratchRoot ('settings-'+[guid]::NewGuid().ToString('N'))
$cfg=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\Coop.cfg'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Launcher).ProviderPath))
$t=$a.GetType('CoopWindow',$true)
$u=$a.GetType('Unified',$true)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$static=[Reflection.BindingFlags]'Static,NonPublic'
function Set-Field($name,$value){ $t.GetField($name,$flags).SetValue($form,$value) }
function Get-Field($name){ $t.GetField($name,$flags).GetValue($form) }
function Invoke-View($name){ $null=$t.GetMethod($name,$flags).Invoke($form,$null) }
function Save-Value([string]$revision,[string[]]$changes){
    $p=[object[]]::new(2)
    $p[0]=$revision
    $p[1]=$changes
    $u.GetMethod('SaveSettings',$static).Invoke($null,$p)
}
function Check($test,[string]$why){ if(!$test){throw "FAIL $why"}; ++$script:n }
function NumberBox { (Get-Field 'editor').Controls | Where-Object {$_ -is [Windows.Forms.NumericUpDown]} }
function Refresh-Settings { Set-Field 'nextRoleCheck' ([datetime]::MinValue); Invoke-View 'PollRole' }
$n=0
$form=[Activator]::CreateInstance($t)
try {
    $null=$form.Handle
    (Get-Field 'monitor').Stop()
    Set-Field 'page' 3
    Invoke-View 'UpdatePage'
    Check (!$form.Visible -and !(Test-Path -LiteralPath $cfg)) 'read-only initial view'
    Check ((Get-Field 'access') -eq 'local' -and (Get-Field 'categories').Items.Count -eq 11) 'normal pack settings only'
    (Get-Field 'findSetting').Text='Bulk'
    Check ((NumberBox).Value -eq 10 -and !(Get-Field 'categories').Enabled) 'cross-category key search'
    (NumberBox).Value=9
    Check ((Get-Field 'apply').Enabled) 'save enabled for changes'
    Set-Field 'page' 2
    Invoke-View 'UpdatePage'
    $null=[Windows.Forms.Button].GetMethod('OnClick',$flags).Invoke((Get-Field 'refresh'),@([EventArgs]::Empty))
    Check ((Get-Field 'page') -eq 3 -and !(Get-Field 'busy') -and (NumberBox).Value -eq 9 -and
        (Get-Field 'editing').Text -match 'Save your changes' -and !(Test-Path $cfg)) 'manual update preserves unsaved settings'
    Invoke-View 'SaveRules'
    Check ((Get-Content -LiteralPath $cfg) -contains 'Bulk=9' -and !(Get-Field 'apply').Enabled) 'save visible rules'
    $revision=Get-Field 'stamp'
    foreach($invalid in 'Bulk=100','Drive1=121','NoShiny=1','NoSuch=1','1=2','Bulk=2,Bulk=3'){
        $ok=$false
        try { $null=Save-Value $revision ($invalid.Split(',')) }catch{ $ok=$_.Exception.GetBaseException().Message -match 'Check your setting' }
        Check $ok "reject $invalid"
    }
    $new=Save-Value $revision @('Bulk=7','SteamJoin=0')
    Refresh-Settings
    Check ((NumberBox).Value -eq 7 -and (Get-Field 'stamp') -eq $new[0]) 'reload external change'
    $sync=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\BepInEx\Sync'
    [void][IO.Directory]::CreateDirectory($sync)
    [IO.File]::WriteAllText("$sync\Current.txt",('A'*64))
    $refused=$false
    try { $null=Save-Value $new[0] @('Bulk=2') }catch { $refused=$_.Exception.GetBaseException().Message.Contains('Reload before saving') }
    Check ($refused -and (Get-Content $cfg) -contains 'Bulk=7') 'profile switch invalidates open editor'
    [IO.File]::Delete("$sync\Current.txt")
    (NumberBox).Value=6
    $next=Save-Value $new[0] @('Bulk=4')
    Refresh-Settings
    Check ((NumberBox).Value -eq 6 -and (Get-Field 'stamp') -ne $next[0]) 'keep unsaved draft'
    Invoke-View 'SaveRules'
    Check ((Get-Field 'editing').Text -match 'Reload before saving' -and (Get-Content $cfg) -contains 'Bulk=4') 'stale save rejected'
    Set-Field 'access' 'locked'
    Invoke-View 'BuildRows'
    Check (!(Get-Field 'editor').Enabled -and !(Get-Field 'apply').Enabled -and !(Get-Field 'resetGroup').Enabled) 'guest editor locked'
    Set-Field 'page' 4
    Invoke-View 'UpdatePage'
    $console=Get-Field 'activity'
    Check ($console.ReadOnly -and $console.Text.Contains('Saved 1 host setting.') -and !$console.Text.Contains($cfg)) 'read-only activity'
    foreach($line in ('Preparing Steam joins'+[char]0x2026),'Downloading Below Zero Co-op PRIVATE-TEST','PRIVATE-TEST'){
        $null=$t.GetMethod('RecordSetup',$flags).Invoke($form,@($line))
    }
    Check ($console.Text.Contains('Preparing Steam joins') -and $console.Text.Contains('Downloading a launcher update.') -and !$console.Text.Contains('PRIVATE-TEST')) 'setup progress omits private details'
    1..125 | ForEach-Object {$null=$t.GetMethod('Record',$flags).Invoke($form,@("Message $_"))}
    Check ($console.Lines.Count -eq 120 -and $console.Lines[-1].EndsWith('Message 125')) 'bounded session history'
    [IO.File]::WriteAllText($cfg,'Bulk=4')
    $refused=$false
    try { $null=Save-Value $next[0] @('Bulk=3') }catch { $refused=$_.Exception.GetBaseException().Message.Contains('Coop.cfg') }
    Check ($refused -and [IO.File]::ReadAllText($cfg) -eq 'Bulk=4') 'invalid partial input preserved'
    Check (!$form.Visible) 'no visible UI'
    "PASS launcher settings and console ($n checks)"
} finally { $form.Dispose() }
