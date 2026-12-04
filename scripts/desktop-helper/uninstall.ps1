<#
.SYNOPSIS
    Removes the Lantern Desktop Helper for the current Windows user.

.DESCRIPTION
    Removes the Lantern-owned lantern: registration from HKEY_CURRENT_USER and deletes the
    installation folder. The local configuration is kept unless -RemoveConfiguration is given.
#>
[CmdletBinding()]
param(
    [string] $InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Lantern Desktop Helper'),
    [switch] $RemoveConfiguration
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Piping makes PowerShell wait for this GUI-subsystem executable; stderr must not become a terminating error.
function Invoke-Helper([string] $Exe, [string[]] $Arguments) {
    $ErrorActionPreference = 'Continue'
    return (& $Exe @Arguments 2>&1 | Out-String).Trim()
}

$exe = Join-Path $InstallDir 'lantern-helper.exe'
if (Test-Path -LiteralPath $exe) {
    $configPath = Invoke-Helper $exe @('config', 'path')
    Write-Host (Invoke-Helper $exe @('unregister'))
} else {
    # Fall back to removing the registration directly, but only when it is Lantern-owned.
    $key = 'HKCU:\Software\Classes\lantern'
    if ((Test-Path $key) -and ((Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).PSObject.Properties.Name -contains 'LanternDesktopHelper')) {
        Remove-Item -Path $key -Recurse -Force
        Write-Host 'Removed the lantern: registration.'
    }
    $configPath = Join-Path $env:LOCALAPPDATA 'Lantern\DesktopHelper\config.json'
}

if (Test-Path -LiteralPath $InstallDir) {
    # The script may run from the installation folder; remove the files we installed, then the folder if empty.
    foreach ($file in 'lantern-helper.exe', 'README.md', 'LICENSE', 'VERSION', 'config.example.json', 'lantern.ico', 'uninstall.ps1') {
        $path = Join-Path $InstallDir $file
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
    }
    if (-not (Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $InstallDir -Force }
    Write-Host "Removed $InstallDir"
}

if ($RemoveConfiguration -and $configPath) {
    $configDir = Split-Path -Parent $configPath
    if (Test-Path -LiteralPath $configDir) {
        Remove-Item -LiteralPath $configDir -Recurse -Force
        Write-Host "Removed configuration $configDir"
    }
} elseif ($configPath) {
    Write-Host "Configuration kept: $configPath (use -RemoveConfiguration to delete it)"
}
