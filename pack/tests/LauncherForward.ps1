param(
    [Parameter(Mandatory=$true)][string]$Launcher,
    [Parameter(Mandatory=$true)][string]$Game,
    [Parameter(Mandatory=$true)][string]$Scratch
)
$ErrorActionPreference='Stop'
$Scratch=[IO.Path]::GetFullPath($Scratch)
if ((Split-Path $Scratch -Leaf) -cnotmatch '^u[0-9a-f]{8}$' -or
    $env:LOCALAPPDATA -ne "$Scratch\l" -or $env:APPDATA -ne "$Scratch\r" -or
    $Game -ne "$Scratch\steamapps\common\SubnauticaZero") {
    throw 'Run LauncherForward inside the isolated Unified fixture.'
}
$root="$Scratch\l\BelowZeroCoopMods"
$marker="$root\Updates\Active.receipt"
$pending="$root\Updates\Pending.bzu"
$pin="$root\BepInEx\Sync\Launcher.sha256"
$target="$root\Shared\0.14.0\BelowZeroCoop.exe"
$work=Join-Path $Scratch ('forward-' + [guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $work | Out-Null
$stub="$work\Older.exe"
$source=Get-Content -Raw -LiteralPath "$PSScriptRoot\..\launcher\NetworkSetup.cs"
$older=$source.Replace('AssemblyVersion("0.14.0.0")','AssemblyVersion("0.13.0.0")')
if ($source -ceq $older) { throw 'Update the regression fixture version.' }
[IO.File]::WriteAllText("$work\NetworkSetup.cs",$older)
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Launcher))
$stream=$assembly.GetManifestResourceStream('Sync')
try {
    $outFile=[IO.File]::Create("$work\Sync.dll")
    try { $stream.CopyTo($outFile) } finally { $outFile.Dispose() }
} finally { $stream.Dispose() }
# Missing Standard makes any fallback to the old wrapper fail.
& "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /main:Unified `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll `
    "/out:$stub" "/resource:$work\Sync.dll,Sync" "$work\NetworkSetup.cs" "$PSScriptRoot\..\launcher\Unified.cs" "$PSScriptRoot\..\launcher\Dashboard.cs" "$PSScriptRoot\..\launcher\Tools.cs"
if ($LASTEXITCODE) { throw 'Older wrapper compilation failed.' }

function Invoke-Older([string]$Mode,[int]$Expected,[string]$Message='') {
    $info=[Diagnostics.ProcessStartInfo]::new($stub,"$Mode `"$Game`"")
    $info.WorkingDirectory=$work
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$info.RedirectStandardError=$true
    $process=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$process.StandardOutput.ReadToEndAsync()
        $stderr=$process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(90000)) {
            $process.Kill()
            throw "Older wrapper timed out on $Mode"
        }
        if (!$stdout.Wait(5000) -or !$stderr.Wait(5000)) { throw 'Launcher streams timed out.' }
        if ($process.ExitCode -ne $Expected -or !$stderr.Result.Contains($Message)) {
            throw "$Mode returned $($process.ExitCode), expected $Expected. $($stderr.Result)"
        }
        if ($Expected -eq 0 -and !$stdout.Result.Contains('Verified Below Zero Co-op 0.14.0. Profile ')) {
            throw "The forwarded launcher didn't report its verified version and profile."
        }
    } finally { $process.Dispose() }
}

function Assert-Active {
    Assert-Same $marker "$work\receipt"
    Assert-Same $target $Launcher
    Assert-Same $pin "$work\pin"
    if (Test-Path -LiteralPath $pending) { throw 'Pending update survived activation.' }
}

if (Test-Path -LiteralPath $pending) { throw 'Expected an empty staging slot.' }
Assert-Same $target $Launcher
Copy-Item -LiteralPath $pin -Destination "$work\pin"
[IO.File]::Move($marker,"$work\receipt")
try {
    [IO.File]::Move($target,"$work\original.exe")
    try {
        $damaged=[IO.File]::ReadAllBytes($Launcher)
        $damaged[0]=$damaged[0] -bxor 1
        [IO.File]::WriteAllBytes($pending,$damaged)
        $badHash=(Get-FileHash -LiteralPath $pending).Hash
        Invoke-Older '--prepare' 1 'This launcher is incomplete or has changed.'
        if ((Get-FileHash -LiteralPath $pending).Hash -ne $badHash -or (Test-Path $target) -or (Test-Path $marker)) {
            throw 'Damaged staged launcher was consumed or installed.'
        }
        Assert-Same $pin "$work\pin"
        [IO.File]::Copy($Launcher,$pending,$true)
        Invoke-Older '--check' 1 'This launcher is incomplete or has changed.'
        Assert-Same $pending $Launcher
        if ((Test-Path $marker) -or (Test-Path $target)) { throw '--check applied a pending update.' }
        Assert-Same $pin "$work\pin"
        # Force activation to fail after the previous co-op DLL and pin have
        # been replaced. The old wrapper must not loop on the failed digest.
        $attempt="$root\Updates\Attempt.sha256"
        $plugin="$env:APPDATA\.botbenson\Subnautica Below Zero\Game\Plugins\BelowZeroCoopMods.dll"
        $previous=Join-Path (Split-Path $PSScriptRoot -Parent) 'out\BelowZeroCoopMods-0.13.0-win-x64.zip'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive=[IO.Compression.ZipFile]::OpenRead($previous)
        try { [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('BelowZeroCoopMods.dll'),"$work\previous.dll") }
        finally {$archive.Dispose()}
        [IO.File]::Copy($plugin,"$work\current.dll")
        [IO.File]::Copy("$work\previous.dll",$plugin,$true)
        [IO.File]::WriteAllText($pin,('D'*64))
        [void][IO.Directory]::CreateDirectory($marker)
        try {
            Invoke-Older '--prepare' 1
            Assert-Same $plugin "$work\previous.dll"
            Assert-Same $target $Launcher
            Assert-Same $pending $Launcher
            if(!(Test-Path -LiteralPath $attempt) -or [IO.File]::ReadAllText($pin) -cne ('D'*64)){throw 'Failed activation left the wrong launcher selected.'}
            Assert-Same "$root\Backups\0.13.0\BelowZeroCoopMods.dll" "$work\previous.dll"
        } finally { [IO.Directory]::Delete($marker,$false) }
        Invoke-Older '--prepare' 1 'This launcher is incomplete or has changed.'
        if(Test-Path -LiteralPath $marker){throw 'Failed update was retried without a new join.'}
        Assert-Same $plugin "$work\previous.dll"
        $helper=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$work\Sync.dll"))
        $stage=$helper.GetType('BelowZeroMods.LauncherRelease',$true).GetMethod('Stage',[Reflection.BindingFlags]'Static,NonPublic')
        $values=[object[]]::new(3)
        $values[0]="$root\BepInEx"
        $values[1]=[IO.File]::ReadAllBytes($Launcher)
        $values[2]=13000
        if(!$stage.Invoke($null,$values) -or (Test-Path -LiteralPath $attempt)){throw 'A new verified Steam transfer could not retry.'}
        Invoke-Older '--prepare' 0
        Assert-Active
        Assert-Same $plugin "$work\current.dll"
        Write-Output 'PASS update activation failure rolled back plugin and pin, prevented a retry loop and allowed a fresh transfer'
        $activated=[IO.File]::GetLastWriteTimeUtc($marker)
        Invoke-Older '--check' 0
        Assert-Active
        if ([IO.File]::GetLastWriteTimeUtc($marker) -ne $activated) { throw '--check rewrote the receipt.' }

        [IO.File]::WriteAllBytes($target,$damaged)
        Invoke-Older '--check' 1 'The saved launcher changed'
        if ((Get-FileHash -LiteralPath $target).Hash -ne $badHash) { throw 'Tampered target was overwritten.' }
        Assert-Same $marker "$work\receipt"
        Assert-Same $pin "$work\pin"
    } finally {
        if(Test-Path -LiteralPath "$work\current.dll"){[IO.File]::Copy("$work\current.dll",$plugin,$true)}
        [IO.File]::Delete($pending)
        [IO.File]::Delete($target)
        [IO.File]::Move("$work\original.exe",$target)
    }
} finally {
    [IO.File]::Delete($marker)
    [IO.File]::Move("$work\receipt",$marker)
    [IO.File]::Copy("$work\pin",$pin,$true)
}
Assert-Same $target $Launcher
Write-Output 'PASS launcher forward from older wrapper, staged verification, activation and read-only checks'
