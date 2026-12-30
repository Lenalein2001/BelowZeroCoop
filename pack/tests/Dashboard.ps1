#requires -Version 5.1
# Measure hidden WinForms controls without running setup or taking a screenshot.
param([Parameter(Mandatory)][string]$Launcher)
$binary=(Resolve-Path -LiteralPath $Launcher).ProviderPath
$env:LOCALAPPDATA=Join-Path (Split-Path -Parent $binary) ('layout-'+[guid]::NewGuid().ToString('N'))
$game='D:\SteamLibrary\steamapps\common\SubnauticaZero'
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($binary))
$t=$a.GetType('CoopWindow')
$u=$a.GetType('Unified')
$flags=[Reflection.BindingFlags]'Instance,NonPublic'
function Set-BZField($name,$value){ $t.GetField($name,$flags).SetValue($form,$value) }
function Get-BZField($name){ $t.GetField($name,$flags).GetValue($form) }
function Invoke-BZDisplay($name){$null=$t.GetMethod($name,$flags).Invoke($form,$null)}
function Set-BZStatic($name,$value){$u.GetField($name,[Reflection.BindingFlags]'Static,NonPublic').SetValue($null,$value)}
$view=[Windows.Forms.Control].GetMethod('GetState',$flags)
$measurements=0
$problems=0
$layouts=0
foreach($mode in 'ready','pending','error','repair','waiting','vortex','netbird','changed','icons','iconreview','blocked','admin','service','timedout','playing','checking','warning','paused','guest'){
  $form=[Activator]::CreateInstance($t)
  try {
   $null=$form.Handle
   (Get-BZField 'monitor').Stop()
   if($form.Visible){throw 'Form unexpectedly visible'}
   Set-BZStatic 'Game' $game
   Set-BZStatic 'Standard' 'standard'
   Set-BZStatic 'StartupStatus' 'current'
   Set-BZStatic 'LastCheck' ([datetime]'2026-10-12T23:15:00')
   Set-BZField 'net' $(switch($mode){'repair'{12}'waiting'{22}'netbird'{10}'blocked'{11}'admin'{17}'service'{16}'timedout'{21}default{0}})
   $isPending=if($mode -eq 'pending'){'pending'}else{'ready'}
   $status=if($mode -in 'vortex','changed','iconreview'){[string[]]@('vortex','selected','shared',$isPending)}else{[string[]]@('standard','local','private',$isPending)}
   if($mode -eq 'pending'){$status+=@('other',("RadialTabs/RadialTabs.dll  (66,560 bytes)`r`nSHA-256`r`n"+('B'*64)))}
   Set-BZField 'profiles' ([string[]]$status)
   $dep=if($mode -in 'vortex','changed'){'vortex'}else{'local'}
   $state=if($mode -eq 'changed'){'changed'}elseif($mode -eq 'vortex'){'active'}else{'ready'}
   Set-BZField 'deployment' ([string[]]@('1 ready to share / 6 overlap with co-op / 15 skipped','Radial Tabs 2.0.0',$state,$dep))
   if($mode -eq 'guest'){
       Set-BZField 'profiles' ([string[]]@('custom','selected','private','ready','other','','manual',('F'*64)))
   }
   if($mode -eq 'icons'){
       Set-BZField 'deployment' ([string[]]@('Standard pack','AutosortLocker.png','none','local','sorters'))
       Set-BZField 'profiles' ([string[]]@('standard','local','shared','ready','local','','auto'))
   }
   if($mode -eq 'iconreview'){Set-BZField 'deployment' ([string[]]@('Vortex pack','ResourceMonitorBuildableSmall.png','active','vortex','review'))}
   Set-BZField 'ready' ($mode -ne 'error')
   Invoke-BZDisplay 'Display'
   if($mode -eq 'icons' -and (!(Get-BZField 'share').Enabled -or (Get-BZField 'share').Text -ne '&Stop sharing')){
     throw 'Expected automatic standard pack sharing with a stop action.'
   }
   if($mode -eq 'iconreview' -and (!(Get-BZField 'vortex').Enabled -or (Get-BZField 'vortex').Text -ne '&Review icons' -or !(Get-BZField 'play').Enabled)){
     throw 'An earlier host can review new originals without blocking play.'
   }
   if($mode -eq 'error'){
     (Get-BZField 'profile').Text=''
     (Get-BZField 'network').Text=''
     (Get-BZField 'detail').Text='Choose your SubnauticaZero folder in your Steam library.'
     (Get-BZField 'files').Enabled=$true
     (Get-BZField 'files').Text='Choose game &folder'
     (Get-BZField 'state').Text="Couldn't prepare co-op"
     (Get-BZField 'play').Text='&Try again'
   }
   if($mode -in 'pending','changed'){
     if((Get-BZField 'play').Enabled -or (Get-BZField 'page') -ne 1){throw "Review is required in $mode"}
   }
   if($mode -eq 'playing'){Invoke-BZDisplay 'ShowRunning'}
   if($mode -eq 'warning'){
     Set-BZStatic 'StartupStatus' 'unavailable'
     Invoke-BZDisplay 'Display'
   }
   if($mode -in 'paused','checking'){
     Set-BZField 'ready' $false
     Set-BZField 'busy' $true
     Set-BZField 'preparing' $true
     (Get-BZField 'profile').Text=''
     (Get-BZField 'network').Text=''
     (Get-BZField 'files').Enabled=$false
     (Get-BZField 'detail').Text='Checking BepInEx, Nautilus and Map...'
     (Get-BZField 'state').Text='Preparing co-op...'
     $null=$t.GetMethod('QueuePlay',$flags).Invoke($form,@([bool]($mode -eq 'paused')))
   }
   foreach($stateIndex in 0,1,2,3,4,5){
    $p=if($stateIndex -eq 5){1}else{$stateIndex}
    Set-BZField 'expanded' ($stateIndex -eq 5)
    Set-BZField 'page' $p
    Invoke-BZDisplay 'UpdatePage'
    $form.PerformLayout()
    if($stateIndex -eq 5 -and ((Get-BZField 'inventory').Height -lt 300 -or $form.AcceptButton)){throw 'Expanded list must hide actions'}
    $layouts++
    $seen=@()
    foreach($c in $form.Controls){
     # The parent stays hidden. Query the child's own STATE_VISIBLE flag.
     if(!$view.Invoke($c,@([int]2))){continue}
     if(!$form.ClientRectangle.Contains($c.Bounds)){throw "Outside client area in $mode $p"}
     $measurements++
     foreach($d in $seen){if($d.Bounds.IntersectsWith($c.Bounds)){"$mode $p overlap $($d.Text) with $($c.Text)";$problems++}}
     $seen+=$c
     $flagsText=[Windows.Forms.TextFormatFlags]'WordBreak,TextBoxControl'
     if($c -is [Windows.Forms.Button]){$flagsText=[Windows.Forms.TextFormatFlags]::SingleLine}
     if($c -is [Windows.Forms.TextBox] -or $c -is [Windows.Forms.ComboBox] -or $c -is [Windows.Forms.Panel]){continue}
     $w=$c.ClientSize.Width-$c.Padding.Horizontal
     $h=$c.ClientSize.Height-$c.Padding.Vertical
     $measure=[Windows.Forms.TextRenderer]::MeasureText($c.Text,$c.Font,[Drawing.Size]::new($w,1000),$flagsText)
     if($measure.Height -gt $h -or $measure.Width -gt $w){"$mode $p overflow $($c.Text) $measure vs $w x $h";$problems++}
    }
    if($p -eq 0){
        $unified=Get-BZField 'showPlay'
        if($unified -ne ($mode -in 'ready','guest','vortex','icons','iconreview','warning')){throw "Incorrect multiplayer launch state in $mode"}
        if($unified -and (
           (Get-BZField 'play').Text -cne '&Play multiplayer' -or
           $form.AcceptButton -ne (Get-BZField 'play') -or
           !$view.Invoke((Get-BZField 'playHelp'),@([int]2)) -or
           (Get-BZField 'playHelp').Text -notmatch 'Steam friend' -or
           $view.Invoke((Get-BZField 'steamFriends'),@([int]2)) -ne ($mode -ne 'warning') -or
           $view.Invoke((Get-BZField 'useMine'),@([int]2)) -ne ($mode -eq 'guest') -or
           !(Get-BZField 'goMods').Enabled)){throw "Missing unified launch controls in $mode"}
        if($mode -eq 'guest' -and (!(Get-BZField 'useMine').Enabled -or (Get-BZField 'hint').Text -notmatch 'Use my mods')){throw 'Guest pack recovery missing.'}
        if($unified -and @($seen|Where-Object {$_ -is [Windows.Forms.Button] -and $_.Text -match 'Host a|Choose a world|Find friends|Host with|Join a friend'}).Count){throw "Duplicate role selection on Play in $mode"}
        if($mode -eq 'warning' -and (!$view.Invoke((Get-BZField 'detail'),@([int]2)) -or (Get-BZField 'detail').Text -notmatch "Couldn't check")){throw 'Offline update warning hidden'}
        if($mode -eq 'repair' -and !$view.Invoke((Get-BZField 'repair'),@([int]2))){throw 'Network repair missing'}
        if($mode -in 'pending','changed','playing'){
           $jump=Get-BZField 'nextAction'
           if(!$view.Invoke($jump,@([int]2)) -or $form.AcceptButton -ne $jump -or
              $view.Invoke((Get-BZField 'play'),@([int]2))){throw "Missing next action in $mode"}
           $null=[Windows.Forms.Button].GetMethod('OnClick',$flags).Invoke($jump,@([EventArgs]::Empty))
           $target=if($mode -eq 'playing'){3}else{1}
           if((Get-BZField 'page') -ne $target){throw "Wrong next page in $mode"}
        }
        if($mode -eq 'ready'){
           $null=$t.GetMethod('ProcessCmdKey',$flags).Invoke($form,@([Windows.Forms.Message]::new(),[Windows.Forms.Keys]'Control,D4'))
           if((Get-BZField 'page') -ne 3 -or $form.AcceptButton){throw 'Settings keyboard shortcut has incorrect default action'}
           $null=$t.GetMethod('ProcessCmdKey',$flags).Invoke($form,@([Windows.Forms.Message]::new(),[Windows.Forms.Keys]'Control,D1'))
           if((Get-BZField 'page') -ne 0 -or $form.AcceptButton -ne (Get-BZField 'play')){throw 'Play keyboard shortcut failed'}
        }
    }
    if($p -eq 2){
        $action=Get-BZField 'refresh'
        $info=(Get-BZField 'lower').Text
        if($action.Text -ne '&Check for updates' -or !$view.Invoke($action,@([int]2)) -or
            $action.AccessibleDescription -notmatch 'signed launcher'){throw 'Missing update action in Setup'}
        if($mode -eq 'ready' -and (!$action.Enabled -or $info -notmatch 'up to date.*23:15')){throw 'Missing successful update check'}
        if($mode -eq 'warning' -and (!$action.Enabled -or $info -notmatch "Couldn't check for updates")){throw 'Missing offline retry'}
        if($mode -eq 'playing' -and ($action.Enabled -or $info -notmatch 'Close Below Zero')){throw 'Updates must wait for game exit'}
    }
    if($p -eq 3){
        $edit=Get-BZField 'editor'
        if($mode -in 'paused','checking'){
            if((Get-BZField 'apply').Enabled -or (Get-BZField 'resetGroup').Enabled){throw 'Settings editable during setup'}
        }elseif($edit.Controls.Count -lt 2){throw 'Settings did not load'}
        foreach($child in $edit.Controls){
            if($child.Right -gt $edit.ClientSize.Width){throw 'Settings row too wide'}
        }
    }
    if($seen.Count -lt 9){throw 'too few controls'}
   }
  }finally{$form.Dispose()}
}
"$measurements visible controls measured in $layouts hidden page layouts, $problems issues"
if($problems){throw 'Dashboard controls overlap or text does not fit.'}
"PASS launcher layout ($layouts page states, $measurements controls)"
