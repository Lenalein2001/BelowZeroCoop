param(
    [Parameter(Mandatory)] [string] $MpDir,
    [Parameter(Mandatory)] [string] $OutputDir,
    [switch] $OfflineTest
)
$ErrorActionPreference = 'Stop'
$refs = "${env:ProgramFiles(x86)}\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2"
$library = Join-Path $MpDir 'Dependencies\0Harmony.dll'
if ((Get-FileHash -LiteralPath $library).Hash -ne 'E96FC01100B6BBDC094B900EFE47850CF97AA9DF7C6A78CBE723B1DECF5A506A') {
    throw 'Expected the original 3.0.5 Harmony library.'
}
[IO.Directory]::CreateDirectory($OutputDir) | Out-Null
$options = @('/nologo','/nostdlib','/noconfig','/platform:x64','/optimize+',"/r:$refs\mscorlib.dll","/r:$refs\System.dll","/r:$refs\System.Core.dll","/r:$library")
if ($OfflineTest) {
    $options += @('/target:exe','/main:OfflineTest',"/out:$OutputDir\OfflineTest.exe","$PSScriptRoot\OfflineTest.cs")
} else {
    $options += @('/target:exe',"/out:$OutputDir\BZCoopLauncher.exe")
}
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @options "$PSScriptRoot\Adapter.cs" "$PSScriptRoot\..\src\Sync\LauncherData.cs"
if ($LASTEXITCODE) { throw 'Launcher adapter build failed.' }
