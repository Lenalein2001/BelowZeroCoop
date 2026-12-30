#requires -Version 5.1
param(
    [ValidateSet('Auto','Solo','Coop','Both')][string]$Install = 'Auto',
    [string]$GameDir = ''
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Switch-BZ.ps1"
$game = Find-BZGame $GameDir
Invoke-BZProfile Status $game $env:LOCALAPPDATA $BZBuild $BZSteamHash $BZCoopHash
if (Get-Process -Name 'SubnauticaZero','Subnautica.Multiplayer','BZCoopLauncher' -ErrorAction SilentlyContinue) {
    throw 'Close the game and multiplayer launcher before installing.'
}
$solo = Join-Path $game 'BepInEx'
if (Test-BZPath "$solo.solo") { $solo += '.solo' }
$plan = @()
if ($Install -in 'Solo','Both' -or ($Install -eq 'Auto' -and (Test-BZPath $solo))) {
    $bep = Join-Path $solo 'core\BepInEx.dll'
    if (!(Test-BZPath $bep) -or [Reflection.AssemblyName]::GetAssemblyName($bep).Version -ne [version]'5.4.23.5') {
        throw 'Solo requires the BZ BepInEx pack with BepInEx 5.4.23.5.'
    }
    $plan += [pscustomobject]@{ Name='BelowZeroSolo.dll'; Folder="$solo\plugins\BelowZeroSolo" }
}
if ($Install -in 'Coop','Both' -or ($Install -eq 'Auto' -and (Test-BZPath $BZMultiplayer))) {
    Confirm-BZMultiplayer
    $plan += [pscustomobject]@{ Name='BelowZeroCoopMods.dll'; Folder="$BZMultiplayer\Plugins" }
}
if (!$plan) { throw 'No supported loader found. Install the solo BZ pack or BZ Multiplayer 3.0.5 first.' }

# Only known previous builds are eligible for automatic replacement.
$legacy = @{
    'BelowZeroSolo.dll' = @{
        'FB385723E2BB5593C5C8FE55D113174E82AA12F2EE9EFC4717466FE7DAD690BC' = '0.1.0'
        'D2128A80E5EF68E1AE299B23F60A6C61FC42C3E3007429DADFE0BF19CC439932' = '0.2.0'
        '1356F0E8E995A78F15CC9503A50D1D3BC4A050F76C79BAEC1ABE2574631D15CC' = '0.3.0'
        '6A6A76715BA26220657C51FABC97651F9B811D5DA46482AB1E9146C0791D82B9' = '0.4.0'
        '17AC16B963F0F3DE2B8FBAD87D0BA3C32017C9F8B596D31741E435A2095B5BF7' = '0.5.0'
        '54EF1A02F1F5E52C724B95B74D886D26218C3469CE54BDDDB37563BB7213E2E0' = '0.6.0'
        'EC2DDA5E43B02204D3E157CB9C64AF64F321585DC359A217C8C33FADAA97440E' = '0.6.1'
        'FDC05939709094833E1F87DA9BD6F50461C00649B65B5F5307C7DEECC09C73E5' = '0.7.0'
        '90DEFA887702A2115E214099E8693D57B8D5E9A185AA167F7306552E4D383E22' = '0.8.0'
        '986268482592C54D99FC325359BA10C6A8812CC3BB9F416E143C72060D1F102C' = '0.9.0'
        'BE083F84995D8AB8B32E275CED7C9E6461A57E7B618F1D83D41F6EFE2B9B868F' = '0.10.0'
        'D17B7EAB008FC9458535729286F433101AF62E54E72A9387A3AB2D3457BD297D' = '0.11.0'
        'C87CBFD0CA19556C484E523EAE78B4780C7E9DDF1FE49D1D3C6E96A2542B7BF8' = '0.12.0'
        '4F55AB6EA75F02895E6C72D73A25604B1D0B0B8958D42F19DC8E9D0E967C9EB8' = '0.13.0'
    }
    'BelowZeroCoopMods.dll' = @{
        '13535A782515B6D27848BEA12033A7B32FA21AAAF8F3C83F7CDB342D4033B7B9' = '0.1.0'
        '0987ED22D1238768E03E0BEEF06F05238601F09EE357651BFFE62B1D07E9B697' = '0.2.0'
        '12E06A5C03D0DC43FD2C86447EE91AEC659228CFBE6144686ED93A3201C2093B' = '0.3.0'
        'D39DE9ACBC58F13A6E9478388048F7ED52596CB08C6157F6A89BC416972B9D50' = '0.4.0'
        'F3D56FCE429DAEDA40A75206B0E42432A729B01EEE9FE865DC268E6D4B0CB9A3' = '0.5.0'
        '9BF21E6F26F468D1208CF14A1EF5FD999F08BD07585450D31102FC7314EFCFD7' = '0.6.0'
        'B00F53044EEED067684692492801F40BE004CB9B1D02DD5D616FFE1D1ADBD0AA' = '0.6.1'
        'A75AF51757BCA2930F791EB7C6A19676F184ED652F4CE16027E69929C461DC81' = '0.7.0'
        'FD943B72E2C9A7CDE620BD33D8D9247BC1EB5D58D87AA62A97D311025AD977BF' = '0.8.0'
        '366D3C4C3A24AF8E6F7FE84D72E2DE8B873772CB1207DA8ECFC6E3B588AFA485' = '0.9.0'
        '03605A3A00CE9281EA04C772D0806D73C36B37E1672A73A446004F9B95ED8994' = '0.10.0'
        '3665E0AB871B3CE99251D398CDD7A77F3A62839916E65FAEB8D98D0B585571AE' = '0.11.0'
        'B07A73A48770B70D6B45B34ECB9A3BFE2D55DC9A5B5350B3F33072E096FEDF91' = '0.12.0'
        'CD3441EE0B9E67AC9BF8FD335B7C04A1D877E51176AD5B84946A73F453F3A276' = '0.13.0'
    }
    'BelowZeroReadouts.dll' = @{
        'A1C85598EB0704DCCDD727F707962FCD1E4C9C5747935E9E6D7403C931082684' = '0.3.0'
        '98153F41DF65AD7BE696CE8D4EF5BED6754605ECD65C3E2048F8E8E3AB50C486' = '0.4.0'
        'F06DFB7AC4D6FCC1E0E550EB8576B92776599AC282900186C72E52D2F19962DE' = '0.5.0'
        'BE7B89B0D60326185E8EEF97D043EA1DE1CD5A5EFB5CEFA2D0B665785CDE95FB' = '0.6.0'
        '35D13F7A62C3F928321C254B341296929ECBEFF79D446CCA6A61794056E3006F' = '0.6.1'
        '4BC5E34AC7B6F02034A954BD321DB62663E7CE5A8FEB9D77E91932D7B0B1A3BA' = '0.7.0'
        '7EE4AADEB0607D0B2CC1353C735395633487F149EA9AF673212C18031C8D6608' = '0.8.0'
        '94305AAE7797370880616DE10DE08DD12C47F394C9DD3F2FE28BF225E57A85F7' = '0.9.0'
        'FBD80C7BCA507E0E7F31442B2511D00641AB524DB10BC6B818C9EA3FA56CEED9' = '0.10.0'
        '327242AA22779D970FCAECEF314D5AD1BF0141C40026B186F9E28B4E49346827' = '0.11.0'
        'F8727D91340E9F335BE20C1CB6DE722D8B8DA009F236578C7599A5847EBF1F83' = '0.12.0'
        '1B4CE20FE6701B258557D43991855A94A62875AF67020AA5D6E1D75495F7A683' = '0.13.0'
    }
}
$managedPlugins = Join-Path $env:LOCALAPPDATA 'BelowZeroCoopMods\BepInEx\plugins'
$nautilus = Join-Path $solo 'plugins\Nautilus\Nautilus.dll'
if ((Test-BZPath $nautilus) -and (Get-FileHash -LiteralPath $nautilus).Hash -eq '5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154') {
    if ($plan.Name -contains 'BelowZeroSolo.dll') {
        $plan += [pscustomobject]@{ Name='BelowZeroReadouts.dll'; Folder="$solo\plugins\BelowZeroReadouts" }
    }
    if ($plan.Name -contains 'BelowZeroCoopMods.dll') {
        $plan += [pscustomobject]@{ Name='BelowZeroReadouts.dll'; Folder="$managedPlugins\BelowZeroReadouts" }
    }
} else {
    'PDA and vitals is optional. Install Nautilus BZ 1.0.0-pre.57 to use it.'
}
if ($plan.Name -contains 'BelowZeroCoopMods.dll' -and (Test-BZPath $managedPlugins) -and ![IO.Directory]::Exists($managedPlugins)) {
    throw "Expected a co-op plugin folder at $managedPlugins"
}
$copy = @()
foreach ($item in $plan) {
    $from = Join-Path $PSScriptRoot $item.Name
    $to = Join-Path $item.Folder $item.Name
    if (!(Test-BZPath $from)) { throw "Extract the full zip first. Missing $from" }
    $hash = (Get-FileHash -LiteralPath $from).Hash
    $identity = [Reflection.AssemblyName]::GetAssemblyName($from)
    if ($identity.Name + '.dll' -ne $item.Name -or $identity.Version -ne [version]'0.14.0.0') {
        throw "Unexpected plugin in $from"
    }
    $backup = $null
    $current = $null
    if (Test-BZPath $to) {
        $current = (Get-FileHash -LiteralPath $to).Hash
        if ($current -eq $hash) {
            "Already installed at $to"
            continue
        }
        $previous = if ($legacy.ContainsKey($item.Name)) { $legacy[$item.Name][$current] }
        if (!$previous) { throw "A different plugin is already at $to. Keep a backup before replacing it." }
        $backup = Join-Path $env:LOCALAPPDATA "BelowZeroCoopMods\Backups\$previous\$($item.Name)"
        if ((Test-BZPath $backup) -and (Get-FileHash -LiteralPath $backup).Hash -ne $current) {
            throw "A different backup exists at $backup"
        }
    }
    $copy += [pscustomobject]@{ From=$from; To=$to; Hash=$hash; Backup=$backup; OldHash=$current }
}
$done = @()
try {
    if ($plan.Name -contains 'BelowZeroCoopMods.dll') {
        [void][IO.Directory]::CreateDirectory($managedPlugins)
        "Additional co-op plugins go in $managedPlugins"
    }
    foreach ($item in $copy) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($item.To))
        if ($item.Backup) {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($item.Backup))
            if (!(Test-BZPath $item.Backup)) { [IO.File]::Copy($item.To, $item.Backup) }
            if ((Get-FileHash -LiteralPath $item.Backup).Hash -ne $item.OldHash) {
                throw "Backup verification failed at $($item.Backup)"
            }
            "Verified backup at $($item.Backup)"
            $stage = "$($item.To).$([guid]::NewGuid()).tmp"
            [IO.File]::Copy($item.From, $stage)
            try {
                if ((Get-FileHash -LiteralPath $stage).Hash -ne $item.Hash -or
                    (Get-FileHash -LiteralPath $item.To).Hash -ne $item.OldHash) {
                    throw "Plugin changed during install at $($item.To)"
                }
                [IO.File]::Replace($stage, $item.To, "$stage.previous")
                try { [IO.File]::Delete("$stage.previous") }
                catch { Write-Warning "Previous plugin remains at $stage.previous" }
            }
            finally { [IO.File]::Delete($stage) }
        }
        else { [IO.File]::Copy($item.From, $item.To, $false) }
        $done = @($item) + $done
        if ((Get-FileHash -LiteralPath $item.To).Hash -ne $item.Hash) { throw "Copy failed at $($item.To)" }
        "Installed $($item.To)"
    }
}
catch {
    foreach ($item in $done) {
        try {
            if ((Test-BZPath $item.To) -and (Get-FileHash -LiteralPath $item.To).Hash -eq $item.Hash) {
                if ($item.Backup) {
                    if ((Get-FileHash -LiteralPath $item.Backup).Hash -ne $item.OldHash) { throw 'Backup changed' }
                    [IO.File]::Copy($item.Backup, $item.To, $true)
                }
                else { [IO.File]::Delete($item.To) }
            }
        }
        catch { Write-Warning "Could not roll back $($item.To). $($_.Exception.Message)" }
    }
    throw
}
'Install complete. Your current profile is unchanged.'
