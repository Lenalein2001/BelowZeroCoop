#requires -Version 5.1
# Only used on the publisher's build PC. No private key, credential or
# signing API ships in the player launcher or in the game.
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference='Stop'
$Path=(Resolve-Path -LiteralPath $Path).ProviderPath
$identity=[Reflection.AssemblyName]::GetAssemblyName($Path)
$v=$identity.Version
if ($v.Major -gt 999 -or $v.Minor -gt 999 -or $v.Build -gt 999 -or $v.Revision -ne 0) {throw 'Expected a three-part release version.'}
$number=[int]($v.Major*1000000+$v.Minor*1000+$v.Build)
$source=[IO.File]::ReadAllText("$PSScriptRoot\..\src\Coop\LauncherRelease.cs")
$public=[regex]::Match($source,'const string Publisher="([a-zA-Z0-9+/=]+)"').Groups[1].Value
$provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
$key=[Security.Cryptography.CngKey]::Open('BelowZeroCoopMods.Release.v1',$provider)
try {
    $rsa=[Security.Cryptography.RSACng]::new($key)
    try {
        $parameters=$rsa.ExportParameters($false)
        if ($number -lt 12000 -or $rsa.KeySize -ne 3072 -or [Convert]::ToBase64String($parameters.Modulus) -cne $public -or
            [Convert]::ToBase64String($parameters.Exponent) -cne 'AQAB' -or $key.ExportPolicy -ne 0 -or $key.IsMachineKey) {
            throw 'The Windows signing key does not match this launcher.'
        }
        # A freshly compiled EXE may briefly be held open by Windows. Only
        # retry acquisition. Never retry a write that may already have run.
        for($attempt=0;;$attempt++){
            try{
                $stream=[IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
                break
            }catch{
                $cause=$_.Exception.GetBaseException()
                if($attempt -ge 20 -or $cause -isnot [IO.IOException] -or ($cause.HResult -band 65535) -notin 32,33){throw}
                Start-Sleep -Milliseconds 250
            }
        }
        try {
            if ($stream.Length -lt 4096 -or $stream.Length+440 -gt 32MB){throw 'Unexpected launcher size.'}
            $stream.Position=$stream.Length-440
            $prefix=[byte[]]::new(16)
            if($stream.Read($prefix,0,16) -ne 16 -or [Text.Encoding]::ASCII.GetString($prefix) -ceq 'BZCoopLauncher01'){
                throw 'Expected an unsigned launcher. Build a fresh EXE.'
            }
            $stream.Position=0
            $sha=[Security.Cryptography.SHA256]::Create()
            try { $digest=$sha.ComputeHash($stream) } finally { $sha.Dispose() }
            [byte[]]$statement=[Text.Encoding]::ASCII.GetBytes('BZCoopLauncher01')+[BitConverter]::GetBytes($number)+[BitConverter]::GetBytes([int]$stream.Length)+$digest
            $algorithm=[Security.Cryptography.HashAlgorithmName]::SHA256
            $padding=[Security.Cryptography.RSASignaturePadding]::Pkcs1
            $signature=$rsa.SignData($statement,$algorithm,$padding)
            if ($statement.Length -ne 56 -or $signature.Length -ne 384 -or !$rsa.VerifyData($statement,$signature,$algorithm,$padding)){throw 'Release signing failed.'}
            $stream.Write($statement,0,$statement.Length)
            $stream.Write($signature,0,$signature.Length)
            $stream.Flush($true)
        } finally { $stream.Dispose() }
    } finally { $rsa.Dispose() }
} finally { $key.Dispose() }
