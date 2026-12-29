# Read the built assemblies as metadata. Do not initialize Unity or BepInEx.
param(
    [string]$GameDir='D:\SteamLibrary\steamapps\common\SubnauticaZero',
    [string]$MpDir="$env:APPDATA\.botbenson\Subnautica Below Zero\Game",
    [switch]$Installed
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$bep=Join-Path $GameDir 'BepInEx'
if (![IO.File]::Exists("$bep\core\Mono.Cecil.dll")) { $bep+='.solo' }
[void][Reflection.Assembly]::LoadFrom("$bep\core\Mono.Cecil.dll")
Add-Type -AssemblyName System.Drawing
$icons=@(Get-ChildItem -LiteralPath "$root\src\Icons" -Filter '*.png' -File)
if ($icons.Count -ne 11) { throw 'Expected eleven item icons.' }
$hashes=@{}
foreach($file in $icons) {
    $bmp=[Drawing.Bitmap]::new($file.FullName)
    try {
        if ($bmp.Width -ne 128 -or $bmp.Height -ne 128 -or $bmp.PixelFormat -ne 'Format32bppArgb') { throw $file.Name }
        $minX=128; $maxX=-1; $minY=128; $maxY=-1
        for($y=0;$y -lt 128;$y++) {
            for($x=0;$x -lt 128;$x++) {
                if($bmp.GetPixel($x,$y).A -eq 0) { continue }
                if($x -eq 0 -or $x -eq 127 -or $y -eq 0 -or $y -eq 127) { throw "Clipped edge in $($file.Name)" }
                $minX=[Math]::Min($minX,$x); $maxX=[Math]::Max($maxX,$x)
                $minY=[Math]::Min($minY,$y); $maxY=[Math]::Max($maxY,$y)
            }
        }
        if([Math]::Max($maxX-$minX,$maxY-$minY) -lt 96) { throw "Small or empty icon $($file.Name)" }
    } finally { $bmp.Dispose() }
    $hashes['BelowZeroMods.'+$file.Name]=(Get-FileHash -LiteralPath $file.FullName).Hash
}
if (@($hashes.Values|Sort-Object -Unique).Count -ne 11) { throw 'Duplicate icon.' }
"PASS eleven distinct 128x128 RGBA icons with clear edges"
$hashes['BelowZeroMods.TechPistol.mesh']=(Get-FileHash -LiteralPath "$root\src\Pistol\TechPistol.mesh").Hash
foreach ($name in 'BelowZeroCoopMods','BelowZeroSolo') {
    $file="$root\src\bin\$name\Release\net472\$name.dll"
    if ($Installed) {
        $file=if($name -eq 'BelowZeroSolo') { "$bep\plugins\$name\$name.dll" } else { "$MpDir\Plugins\$name.dll" }
    }
    $mod=[Mono.Cecil.ModuleDefinition]::ReadModule($file)
    try {
        $embedded=@($mod.Resources | Where-Object { $_ -is [Mono.Cecil.EmbeddedResource] })
        if ($name -eq 'BelowZeroCoopMods') {
            # The multiplayer assembly also carries its managed bridge.
            if (@($embedded | Where-Object Name -eq 'BelowZeroManaged.dll').Count -ne 1) { throw 'Missing managed bridge.' }
            $embedded=@($embedded | Where-Object Name -ne 'BelowZeroManaged.dll')
        }
        if(Compare-Object @($hashes.Keys) @($embedded.Name)) { throw "Unexpected resources in $name" }
        foreach($res in $embedded) {
            $stream=$res.GetResourceStream()
            try { $actual=(Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if($actual -ne $hashes[$res.Name]) { throw "Changed embedded data in $name for $($res.Name)" }
        }
        "PASS $name artwork matches all eleven icon files and the original fallback mesh"
    } finally { $mod.Dispose() }
}
