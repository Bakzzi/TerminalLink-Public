param([string]$JavaHome='',[string]$AndroidSdk='',[string]$Python='python')
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $root 'tools/common.ps1')
Invoke-Native $Python @((Join-Path $root 'desktop/check-boundary.py'))
Invoke-Native dotnet @('run','--project',(Join-Path $root 'tests/fleet-host/Fixture.csproj'),'-c','Release','-p:UseSharedCompilation=false','--','--fleet-check')
& (Join-Path $root 'tests/screen-view/check.ps1') -JavaHome $JavaHome -Python $Python
& (Join-Path $root 'tests/fleet-board/check.ps1') -JavaHome $JavaHome -AndroidSdk $AndroidSdk
$java=Join-Path (Find-Java $JavaHome) 'bin'
$source=Join-Path $root 'android/src/com/terminallink/remote'
$jar=Join-Path $root 'build/tests/json-20250517.jar'
$classes=Join-Path $root 'build/tests/multi-pc'
New-Item -ItemType Directory -Path $classes -Force | Out-Null
Invoke-Native (Join-Path $java 'javac.exe') @('-J-Xmx128m','--release','8','-encoding','UTF-8','-cp',$jar,'-d',$classes,
 (Join-Path $source 'FleetDirectory.java'),(Join-Path $source 'FleetWatch.java'),(Join-Path $source 'FleetHandoff.java'),
 (Join-Path $source 'ConversationStatus.java'),(Join-Path $PSScriptRoot 'MultiPcJvm.java'))
Invoke-Native (Join-Path $java 'java.exe') @('-Xmx128m','-cp',"$classes;$jar",'com.terminallink.remote.MultiPcJvm')
