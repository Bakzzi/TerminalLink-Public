param([string]$JavaHome='', [string]$AndroidSdk='')
. (Join-Path $PSScriptRoot 'common.ps1')
$root=Split-Path $PSScriptRoot -Parent
$env:JAVA_HOME=Find-Java $JavaHome
$bt=Join-Path (Find-AndroidSdk $AndroidSdk) 'build-tools\36.1.0'
$ver=Read-Version $root
$exe=Join-Path $root 'dist\Beta\Windows\TerminalLink-Beta.exe'
$apk=Join-Path $root ("dist\Beta\Android\TerminalLink-Beta-"+$ver.name+".apk")
if((Get-Item -LiteralPath $exe).VersionInfo.ProductName -ne 'TerminalLink Beta'){throw 'Unexpected connector product.'}
Invoke-Native (Join-Path $bt 'apksigner.bat') @('verify',$apk)
$meta=& (Join-Path $bt 'aapt2.exe') dump badging $apk
if($LASTEXITCODE -or !$meta[0].StartsWith("package: name='com.terminallink.remote.beta' ") -or
    !($meta -contains "application-label:'TerminalLink Beta'") -or
    !($meta -match "^launchable-activity: name='com\.terminallink\.remote\.MainActivity'")){throw 'Beta package or label mismatch.'}
$xml=& (Join-Path $bt 'aapt2.exe') dump xmltree --file AndroidManifest.xml $apk
if($LASTEXITCODE -or !($xml -match 'android:taskAffinity\(.+?\)="com\.terminallink\.remote\.beta\.tile"')){throw 'Unexpected quick settings task.'}
$providers=@($xml | Where-Object {$_ -match 'android:authorities\('})
if(!$providers.Count -or ($providers | Where-Object {$_ -notmatch '="com\.terminallink\.remote\.beta\.[a-zA-Z0-9_.]+"'})){throw 'Unexpected provider authorities.'}
$generated=Join-Path $root 'android\build\beta-gradle\generated\source\buildConfig\release\com\terminallink\remote\BuildConfig.java'
$config=Get-Content -LiteralPath $generated -Raw -Encoding UTF8
foreach($line in @('boolean BETA = true;', 'int DEFAULT_PORT = 49444;', 'String PAIR_PREFIX = "tb1:";')){
 if(!$config.Contains($line)){throw "Unexpected pairing configuration ($line)"}
}
Write-Output 'PASS distinct Beta connector, signed APK, launcher, providers, tile, port and registration prefix'
Invoke-Native 'python' @((Join-Path $root 'desktop\check-boundary.py'))
Invoke-Native 'dotnet' @('run','--project',(Join-Path $root 'tests\fleet-host\Fixture.csproj'),'-c','Release','-p:UseSharedCompilation=false','-p:TerminalLinkBeta=true','--','--fleet-check')
Get-FileHash -LiteralPath $exe,$apk
