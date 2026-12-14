param([Parameter(Mandatory=$true)][string]$Apk,[Parameter(Mandatory=$true)][string]$PcDirectory,[Parameter(Mandatory=$true)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedSignerSha256,[string]$Notes='',[string]$AndroidSdk='',[string]$JavaHome='')
. (Join-Path $PSScriptRoot 'common.ps1')
$env:JAVA_HOME=Find-Java $JavaHome
$bt=Join-Path (Find-AndroidSdk $AndroidSdk) 'build-tools\36.1.0'
$apkPath=(Resolve-Path -LiteralPath $Apk).Path
$pc=(Resolve-Path -LiteralPath $PcDirectory).Path
if(!(Test-Path -LiteralPath (Join-Path $pc 'TerminalLink-PC.exe'))){throw 'PcDirectory must contain TerminalLink-PC.exe.'}
if((Get-Item -LiteralPath $apkPath).Length -gt 32MB -or $Notes.Length -gt 1500){throw 'APK or release notes exceed protocol limits.'}
$updates=Join-Path $pc 'updates';New-Item -ItemType Directory $updates -Force|Out-Null
$catalog=Join-Path $updates 'release.json'
$attempt=[guid]::NewGuid().ToString('N')
$staged=Join-Path $updates ($attempt+'.partial.apk')
$manifest=Join-Path $updates ($attempt+'.partial.json')
$publicationLock=$null
try{
 # Verify the private staging copy that will be published. A build may replace
 # its output path while the release tools are reading it.
 [IO.File]::Copy($apkPath,$staged)
 $size=(Get-Item -LiteralPath $staged).Length
 if($size -lt 1 -or $size -gt 32MB){throw 'APK size exceeds protocol limits.'}
 $cert=(& (Join-Path $bt 'apksigner.bat') verify --print-certs $staged 2>&1|Out-String)
 if($LASTEXITCODE -ne 0 -or $cert -notmatch 'Signer #1 certificate SHA-256 digest: ([A-Fa-f0-9]{64})' -or $Matches[1] -ine $ExpectedSignerSha256){throw 'APK signature does not match the intended publisher.'}
 $badging=(& (Join-Path $bt 'aapt2.exe') dump badging $staged|Out-String)
 if($LASTEXITCODE -ne 0 -or $badging -notmatch "package: name='com.terminallink.remote' versionCode='(\d+)' versionName='(\d+\.\d+\.\d+)'" ){throw 'Wrong package or invalid version.'}
 $code=[int]$Matches[1];$version=$Matches[2]
 $hash=(Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash
 $publicationLock=[IO.File]::Open((Join-Path $updates 'publication.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
 if(Test-Path -LiteralPath $catalog){$old=[IO.File]::ReadAllText($catalog)|ConvertFrom-Json;if($old.versionCode -ge $code){throw 'New versionCode must increase.'}}
 $json=@{packageName='com.terminallink.remote';versionCode=$code;versionName=$version;size=$size;sha256=$hash;notes=$Notes}|ConvertTo-Json
 [IO.File]::WriteAllText($manifest,$json,(New-Object Text.UTF8Encoding($false)))
 Move-Item -LiteralPath $staged -Destination (Join-Path $updates ($hash+'.apk')) -Force
 Move-Item -LiteralPath $manifest -Destination $catalog -Force
}finally{
 if($publicationLock){$publicationLock.Dispose()}
 foreach($temp in @($staged,$manifest)){if(Test-Path -LiteralPath $temp){Remove-Item -LiteralPath $temp}}
}
Write-Output "Published $version. Auto-update-capable phones fetch it over their paired connection and install when idle; Android may require confirmation."
