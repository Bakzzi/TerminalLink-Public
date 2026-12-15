param([string]$JavaHome='',[string]$Python='python')
$ErrorActionPreference='Stop'
$root=Resolve-Path (Join-Path $PSScriptRoot '../..')
. (Join-Path $root 'tools/common.ps1')
Invoke-Native $Python @((Join-Path $root 'desktop/check-boundary.py'))
Invoke-Native dotnet @('run','--project',(Join-Path $PSScriptRoot 'Fixture.csproj'),'-p:UseSharedCompilation=false')
$java=Join-Path (Find-Java $JavaHome) 'bin'
$source=Join-Path $root 'android/src/com/terminallink/remote/ScreenViewRequests.java'
$out=Join-Path $root 'build/tests/screen-view'
New-Item -ItemType Directory -Path $out -Force | Out-Null
Invoke-Native (Join-Path $java 'javac.exe') @('-encoding','UTF-8','-d',$out,$source,(Join-Path $PSScriptRoot 'ScreenViewJvm.java'))
Invoke-Native (Join-Path $java 'java.exe') @('-cp',$out,'com.terminallink.remote.ScreenViewJvm')
