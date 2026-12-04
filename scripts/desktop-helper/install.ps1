<#
.SYNOPSIS
    Installs the Lantern Desktop Helper for the current Windows user.

.DESCRIPTION
    Copies lantern-helper.exe to %LOCALAPPDATA%\Programs\Lantern Desktop Helper and registers the
    lantern: URI scheme under HKEY_CURRENT_USER. No administrator rights, service, scheduled task
    or listening port is created. Re-running the script upgrades the Helper in place; the local
    configuration (%LOCALAPPDATA%\Lantern\DesktopHelper\config.json) is kept.

    Optionally trusts one Lantern server, approves one local folder for a crawler root and sets
    the VS Code executable. Each value can also be configured later with lantern-helper commands.

.EXAMPLE
    .\install.ps1 -ServerId office -ServerUrl https://lantern.example.com -ServerName "Office Lantern"
#>
[CmdletBinding()]
param(
    [string] $InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Lantern Desktop Helper'),
    [string] $ServerId,
    [string] $ServerUrl,
    [string] $ServerName,
    [switch] $AllowLoopbackHttp,
    [string] $RootId,
    [string] $LocalRoot,
    [switch] $AllowNetworkRoot,
    [string] $EditorPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$source = Join-Path $PSScriptRoot 'lantern-helper.exe'
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "lantern-helper.exe was not found next to install.ps1." }
if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Warning 'Running elevated is not required. The Helper is installed for the current user only.'
}

# Runs the Helper with an argument vector and returns its exit code (output is shown). Piping makes
# PowerShell wait for this GUI-subsystem executable; stderr must not become a terminating error.
function Invoke-Helper([string] $Exe, [string[]] $Arguments) {
    $ErrorActionPreference = 'Continue'
    $output = & $Exe @Arguments 2>&1 | Out-String
    if ($output.Trim()) { Write-Host $output.TrimEnd() }
    return $LASTEXITCODE
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$target = Join-Path $InstallDir 'lantern-helper.exe'
# Replace atomically enough for a per-user tool: copy to a temporary name, then move over.
$temp = Join-Path $InstallDir ('lantern-helper.' + [Guid]::NewGuid().ToString('N') + '.tmp')
Copy-Item -LiteralPath $source -Destination $temp
Move-Item -LiteralPath $temp -Destination $target -Force
foreach ($file in 'uninstall.ps1', 'README.md', 'LICENSE', 'VERSION', 'config.example.json', 'lantern.ico') {
    $path = Join-Path $PSScriptRoot $file
    if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination (Join-Path $InstallDir $file) -Force }
}
Write-Host "Installed $target"

if ((Invoke-Helper $target @('register')) -ne 0) { throw 'Registering the lantern: URI scheme failed.' }

if ($ServerId -and $ServerUrl) {
    $trust = @('trust', 'add', '--id', $ServerId, '--url', $ServerUrl)
    if ($ServerName) { $trust += @('--name', $ServerName) }
    if ($AllowLoopbackHttp) { $trust += '--allow-loopback-http' }
    if ((Invoke-Helper $target $trust) -ne 0) { Write-Warning "Server '$ServerId' was not added (it may already be trusted)." }
}
if ($ServerId -and $RootId -and $LocalRoot) {
    $root = @('root', 'add', '--server', $ServerId, '--root-id', $RootId, '--path', $LocalRoot)
    if ($AllowNetworkRoot) { $root += '--allow-network' }
    if ((Invoke-Helper $target $root) -ne 0) { Write-Warning 'The local root was not added.' }
}
if ($EditorPath) {
    if ((Invoke-Helper $target @('editor', 'set', '--path', $EditorPath)) -ne 0) { Write-Warning 'The editor was not configured.' }
}

[void](Invoke-Helper $target @('status'))
Write-Host 'Lantern Desktop Helper is ready. Configure servers and folders with lantern-helper (see README.md).'
