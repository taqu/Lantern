#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][switch]$Stopped
)

$ErrorActionPreference = 'Stop'
if (-not $Stopped) { throw 'Stop Lantern and Meilisearch before running restore.' }
$exe = Join-Path (Split-Path -Parent $PSScriptRoot) 'app\Lantern.Web.exe'
& $exe restore --portable --stopped $Archive
exit $LASTEXITCODE
