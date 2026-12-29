param([string]$GameDir,[string]$ScratchRoot)
$ErrorActionPreference='Stop'
$bep = Join-Path $GameDir 'BepInEx'
if (!(Test-Path -LiteralPath "$bep\core\BepInEx.dll")) { $bep += '.solo' }
$dir = Join-Path $ScratchRoot 'fixtures'
[void][IO.Directory]::CreateDirectory($dir)
$managed = "$GameDir\SubnauticaZero_Data\Managed"
$refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
$opts = @('/nologo','/target:library','/optimize+',"/r:$refs\Facades\netstandard.dll","/r:$bep\core\BepInEx.dll",
    "/r:$managed\UnityEngine.dll","/r:$managed\UnityEngine.CoreModule.dll","/r:$bep\core\0Harmony.dll")
$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc @opts "/out:$dir\Plain.dll" "$PSScriptRoot\Plain.fixture"
if ($LASTEXITCODE) {throw 'Plain plugin fixture build failed.'}
& $csc @opts "/r:$bep\plugins\Nautilus\Nautilus.dll" "/out:$dir\Options.dll" "$PSScriptRoot\Options.fixture"
if ($LASTEXITCODE) {throw 'Nautilus plugin fixture build failed.'}
