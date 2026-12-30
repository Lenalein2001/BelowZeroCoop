#requires -Version 5.1
# Optional end-to-end migration check with the ten reviewed Vortex features installed.
# Only a copy of the input settings is used. No setup, desktop capture or game launch.
param(
    [Parameter(Mandatory)][string]$Launcher,
    [Parameter(Mandatory)][string]$ScratchRoot,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$PreviousConfig
)
$ErrorActionPreference='Stop'
$existing=(Resolve-Path -LiteralPath $PreviousConfig).ProviderPath
$original=(Get-FileHash -LiteralPath $existing).Hash
$env:LOCALAPPDATA=Join-Path $ScratchRoot ('migration-'+[guid]::NewGuid().ToString('N'))
$homeDir=Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods'
$db=Join-Path $homeDir 'BepInEx\plugins\BelowZeroReadouts'
[void][IO.Directory]::CreateDirectory($db)
$cfg=Join-Path $homeDir 'Coop.cfg'
[IO.File]::Copy($existing,$cfg)
[IO.File]::Copy("$PSScriptRoot\..\src\bin\BelowZeroReadouts\Release\net472\BelowZeroReadouts.dll","$db\BelowZeroReadouts.dll")
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Launcher).ProviderPath))
$t=$a.GetType('CoopWindow',$true)
$u=$a.GetType('Unified',$true)
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
$static=[Reflection.BindingFlags]'Static,NonPublic'
function Get-Field($name){ $t.GetField($name,$flags).GetValue($form) }
function Invoke-View($name){ $null=$t.GetMethod($name,$flags).Invoke($form,$null) }
$u.GetField('Game',$static).SetValue($null,$Game)
$review=[Func[string,string,string,bool]]{
    param($type,$id,$files)
    return $type -eq 'vortex' -and $id.Length -eq 64 -and $files.Contains('Features.txt') -and !$files.Contains('TerraformingBZ.dll')
}
if(!$u.GetMethod('ShareVortex',$static).Invoke($null,@($review))){throw 'Expected isolated host selection.'}
$form=[Activator]::CreateInstance($t)
try {
    $null=$form.Handle
    (Get-Field 'monitor').Stop()
    $t.GetField('page',$flags).SetValue($form,3)
    Invoke-View 'UpdatePage'
    $groups=Get-Field 'categories'
    $editor=Get-Field 'editor'
    if($groups.Items.Count -ne 15){throw 'Expected all 15 groups.'}
    $rows=0
    for($i=0;$i -lt $groups.Items.Count;++$i){
        $groups.SelectedIndex=$i
        $form.PerformLayout()
        $allText=@($editor.Controls|Where-Object {$_ -is [Windows.Forms.Label]})
        $labels=@($allText|Where-Object {!$_.Tag})
        $hints=@($allText|Where-Object {$_.Tag -eq 'help'})
        if($labels.Count -lt 1 -or $hints.Count -ne $labels.Count -or ($editor.Controls.Count-$allText.Count) -ne $labels.Count){throw 'Missing editor or label.'}
        $rows+=$labels.Count
        foreach($label in $allText){
            $size=[Windows.Forms.TextRenderer]::MeasureText($label.Text,$label.Font,[Drawing.Size]::new($label.Width,800),[Windows.Forms.TextFormatFlags]::WordBreak)
            if($size.Height -gt $label.Height -or $size.Width -gt $label.Width){throw "Text clipped in $($groups.SelectedItem)"}
            if($label.Tag){continue}
            $entry=@($editor.Controls|Where-Object {$_.AccessibleName -eq $label.Text})
            if($entry.Count -ne 1 -or $entry[0].AccessibleDescription -notin $hints.Text){throw 'Missing accessible label or description.'}
        }
        foreach($child in $editor.Controls){if($child.Right -gt $editor.ClientSize.Width){throw 'Settings row too wide.'}}
    }
    if($rows -ne 98 -or $form.Visible -or (Get-FileHash $cfg).Hash -ne $original){throw 'Opening settings changed the file or lost controls.'}
    $search=Get-Field 'findSetting'
    $search.Text='MonitorIdle'
    $delay=$editor.Controls|Where-Object {$_ -is [Windows.Forms.NumericUpDown]}
    if(!$delay -or $delay.Increment -ne 5 -or $delay.Minimum -ne 0 -or $delay.Maximum -ne 600 -or $delay.Value -ne 20){throw 'Wrong sleep control.'}
    $delay.Value=35
    $search.Text='MonitorTake'
    $take=$editor.Controls|Where-Object {$_ -is [Windows.Forms.CheckBox]}
    if(!$take -or !$take.Checked){throw 'Expected monitor withdrawal control.'}
    $take.Checked=$false
    $search.Text='ScanRadius'
    $range=$editor.Controls|Where-Object {$_ -is [Windows.Forms.NumericUpDown]}
    if(!$range -or $range.Increment -ne 50 -or $range.Value -ne 400){throw 'Wrong scan range control.'}
    $range.Value=350
    $search.Text='StorageHints'
    $hints=$editor.Controls|Where-Object {$_ -is [Windows.Forms.CheckBox]}
    if(!$hints -or !$hints.Checked){throw 'Storage hints missing.'}
    $hints.Checked=$false
    $search.Text='SnapStep'
    $step=$editor.Controls|Where-Object {$_ -is [Windows.Forms.NumericUpDown]}
    if(!$step -or $step.Increment -ne 5 -or $step.Minimum -ne 5 -or $step.Maximum -ne 200){throw 'Wrong grid editor.'}
    $step.Value=14
    if($step.Value -ne 15){throw 'Grid increments must be respected.'}
    $search.Text='NoShiny'
    $toggle=$editor.Controls|Where-Object {$_ -is [Windows.Forms.CheckBox]}
    if(!$toggle.Checked){throw 'Expected host default.'}
    $toggle.Checked=$false
    $search.Text='No settiNg match here'
    if($editor.Controls.Count -ne 1 -or (Get-Field 'resetGroup').Enabled){throw 'Empty result should keep edits and disable reset.'}
    Invoke-View 'SaveRules'
    $result=@(Get-Content -LiteralPath $cfg)
    if($result.Count -ne 98 -or $result -notcontains 'SnapStep=15' -or $result -notcontains 'NoShiny=0'){throw 'Host save incomplete.'}
    foreach($line in 'MonitorScreens=1','MonitorIdle=35','MonitorTake=0','ScanRadius=350','StorageHints=0'){
        if($result -cnotcontains $line){throw "Missing launcher edit $line"}
    }
    'PASS signed launcher can save monitor access and sleep, scanner range and storage hints together'
    $before=@(Get-Content -LiteralPath $existing|Where-Object {$_})
    foreach($line in $before){if($result -cnotcontains $line){throw 'An existing setting changed.'}}
    if((Get-FileHash $existing).Hash -ne $original -or $form.Visible){throw 'Original profile or desktop affected.'}
    "PASS copied host file ($($before.Count) existing values preserved), 15 groups, 98 labeled settings with help, search, numeric steps, cross-group save"
} finally { $form.Dispose() }
