$ErrorActionPreference = 'Stop'

$connectorFolder = Join-Path $env:LOCALAPPDATA 'Programs\TerminalLink'
$connector = Join-Path $connectorFolder 'TerminalLink-PC.exe'
$installed = Get-Item -LiteralPath $connector
if ([version]$installed.VersionInfo.FileVersion -lt [version]'0.9.62.0') {
    throw 'Install TerminalLink PC 0.9.62 or later before enabling logon startup.'
}

$startup = [Environment]::GetFolderPath('Startup')
if (!$startup -or !(Test-Path -LiteralPath $startup -PathType Container)) {
    throw 'The current user Startup folder is unavailable.'
}

$path = Join-Path $startup 'TerminalLink.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($path)
if ((Test-Path -LiteralPath $path) -and $shortcut.TargetPath -ine $connector) {
    throw 'An unrelated shortcut already uses the TerminalLink startup name.'
}

$shortcut.TargetPath = $connector
$shortcut.Arguments = '--start-on-logon'
$shortcut.WorkingDirectory = $connectorFolder
$shortcut.Description = 'Start TerminalLink mobile connection after Windows sign-in'
$shortcut.WindowStyle = 7
$shortcut.Save()

$verified = $shell.CreateShortcut($path)
if ($verified.TargetPath -ine $connector -or $verified.Arguments -cne '--start-on-logon') {
    throw 'The saved TerminalLink startup shortcut does not match the connector.'
}
$path
