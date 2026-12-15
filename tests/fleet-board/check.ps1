# From the repository root: .\tests\fleet-board\check.ps1
param([string]$JavaHome='', [string]$AndroidSdk='')
. (Join-Path $PSScriptRoot '../../tools/common.ps1')
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$java = Join-Path (Find-Java $JavaHome) 'bin'
$android = Join-Path (Find-AndroidSdk $AndroidSdk) 'platforms/android-36/android.jar'
$src = Join-Path $root 'android/src/com/terminallink/remote'
$work = Join-Path $root 'build/tests'
$classes = Join-Path $work 'fleet-board'
New-Item -ItemType Directory -Path $classes -Force | Out-Null
# Reuse the same JSON-java version, artifact and checksum as tools/test.ps1.
$json = Join-Path $work 'json-20250517.jar'
if (!(Test-Path -LiteralPath $json)) {
    Invoke-WebRequest 'https://repo.maven.apache.org/maven2/org/json/json/20250517/json-20250517.jar' -OutFile $json -UseBasicParsing
}
if ((Get-FileHash -LiteralPath $json -Algorithm SHA256).Hash -ne '3EA61B2A06E31EDF1C91134FE9106B0EBB16628BE169F3DB75BC7A2B06B45796') {
    throw 'JSON-java checksum mismatch'
}
Invoke-Native (Join-Path $java 'javac.exe') @(
    '-J-Xmx128m', '--release', '8', '-encoding', 'UTF-8', '-cp', "$json;$android", '-d', $classes,
    (Join-Path $src 'FleetBoard.java'), (Join-Path $src 'FleetBoardModel.java'),
    (Join-Path $PSScriptRoot 'FleetBoardJvm.java')
)
Invoke-Native (Join-Path $java 'java.exe') @(
    '-Xmx128m', '-cp', "$classes;$json;$android", 'com.terminallink.remote.FleetBoardJvm'
)
