#Requires -Version 5.1
<#
.SYNOPSIS
    Migrates an existing Lantern installation from the legacy %ProgramData%\Lantern
    layout to the portable installation-directory layout.

.DESCRIPTION
    Detects the legacy Lantern deployment at %ProgramData%\Lantern and copies
    persistent data (configuration, secrets, database, Meilisearch data, keys) to
    the portable layout beside this script.

    Original legacy data is preserved. No files are deleted automatically.

    Run with -Confirm to perform the actual migration. Without -Confirm, a dry-run
    plan is printed.

.PARAMETER LegacyRoot
    Override the legacy source directory. Defaults to %ProgramData%\Lantern.

.PARAMETER DestinationRoot
    Override the destination (portable) root. Defaults to the directory containing
    this script ($PSScriptRoot).

.PARAMETER Confirm
    Perform the migration. Without this switch the script prints a plan and exits.

.EXAMPLE
    .\Migrate-Lantern.ps1

.EXAMPLE
    .\Migrate-Lantern.ps1 -Confirm

.EXAMPLE
    .\Migrate-Lantern.ps1 -LegacyRoot C:\OldLantern -Confirm
#>
[CmdletBinding()]
param(
    [string]$LegacyRoot = '',
    [string]$DestinationRoot = '',
    [switch]$Confirm
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Step([string]$msg)  { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-OK([string]$msg)    { Write-Host "    OK   $msg" -ForegroundColor Green }
function Write-Warn([string]$msg)  { Write-Host "    WARN $msg" -ForegroundColor Yellow }
function Write-Plan([string]$msg)  { Write-Host "    PLAN $msg" -ForegroundColor DarkCyan }
function Fail([string]$msg)        { Write-Host "`nERROR: $msg`n" -ForegroundColor Red; exit 1 }

# ── Resolve paths ──────────────────────────────────────────────────────────────

if (-not $LegacyRoot)       { $LegacyRoot       = Join-Path $env:ProgramData 'Lantern' }
if (-not $DestinationRoot)  { $DestinationRoot   = $PSScriptRoot }

$LegacyConfig     = Join-Path $LegacyRoot 'config\appsettings.json'
$LegacySecrets    = Join-Path $LegacyRoot 'secrets'
$LegacyDb         = Join-Path $LegacyRoot 'database\lantern.db'
$LegacyMeili      = Join-Path $LegacyRoot 'meilisearch'
$LegacyKeys       = Join-Path $LegacyRoot 'keys'
$LegacyLogs       = Join-Path $LegacyRoot 'logs'
$LegacyBackups    = Join-Path $LegacyRoot 'backups'

$DestConfig       = Join-Path $DestinationRoot 'config\appsettings.json'
$DestSecrets      = Join-Path $DestinationRoot 'secrets'
$DestDb           = Join-Path $DestinationRoot 'data\lantern\lantern.db'
$DestMeili        = Join-Path $DestinationRoot 'data\meilisearch'
$DestKeys         = Join-Path $DestinationRoot 'secrets\data-protection'
$DestLogs         = Join-Path $DestinationRoot 'logs'
$DestBackups      = Join-Path $DestinationRoot 'backups'

# ── Preflight ─────────────────────────────────────────────────────────────────

Write-Step "Migration preflight check..."

if (-not (Test-Path $LegacyConfig)) {
    Fail "Legacy configuration not found at: $LegacyConfig`nSpecify -LegacyRoot if the legacy installation is in a different location."
}
if (Test-Path $DestConfig) {
    Fail "Destination already has a configuration file: $DestConfig`nIf this is an initialized portable installation, migration is not needed."
}

Write-OK "Legacy source: $LegacyRoot"
Write-OK "Destination  : $DestinationRoot"

# ── Migration plan ────────────────────────────────────────────────────────────

Write-Step "Migration plan:"
Write-Plan "Configuration  : $LegacyConfig -> $DestConfig"
Write-Plan "Secrets        : $LegacySecrets -> $DestSecrets"
Write-Plan "Data Protection: $LegacyKeys -> $DestKeys"
Write-Plan "Lantern DB     : $LegacyDb -> $DestDb"
Write-Plan "Meilisearch    : $LegacyMeili -> $DestMeili"
Write-Plan "Logs           : $LegacyLogs -> $DestLogs  (optional)"
Write-Plan "Backups        : $LegacyBackups -> $DestBackups  (optional)"

if (-not $Confirm) {
    Write-Host ""
    Write-Host "Dry-run complete. Add -Confirm to perform the migration." -ForegroundColor Yellow
    Write-Host "Ensure Lantern is stopped before running with -Confirm." -ForegroundColor Yellow
    exit 0
}

# ── Perform migration ─────────────────────────────────────────────────────────

if (Test-Path -LiteralPath "$LegacyDb-wal") {
    Fail "The legacy SQLite WAL is present. Start and cleanly stop the legacy installation before retrying."
}
foreach ($path in @($DestSecrets, $DestDb, $DestMeili, $DestKeys)) {
    if (Test-Path -LiteralPath $path) {
        Fail "The migration destination already contains data. Use a fresh extraction."
    }
}
Write-Step "Migrating..."

function Copy-Item-Safe([string]$src, [string]$dst) {
    if (-not (Test-Path $src)) { Write-Warn "Source not found, skipping: $src"; return }
    $dstDir = Split-Path $dst -Parent
    if (-not (Test-Path $dstDir)) { [void](New-Item -ItemType Directory -Path $dstDir -Force) }
    if (Test-Path $dst) { Write-Warn "Destination exists, skipping: $dst"; return }
    Copy-Item -LiteralPath $src -Destination $dst -Force
    Write-OK "Copied: $(Split-Path $src -Leaf)"
}

function Copy-Dir-Safe([string]$src, [string]$dst) {
    if (-not (Test-Path $src)) { Write-Warn "Source directory not found, skipping: $src"; return }
    if (Test-Path $dst) { Write-Warn "Destination directory exists, skipping: $dst"; return }
    Copy-Item -LiteralPath $src -Destination $dst -Recurse -Force
    Write-OK "Copied directory: $(Split-Path $src -Leaf)"
}

# Secrets (master key and API keys)
Copy-Dir-Safe $LegacySecrets $DestSecrets

# Data Protection keys
Copy-Dir-Safe $LegacyKeys $DestKeys

# Lantern application database
Copy-Item-Safe $LegacyDb $DestDb

# Meilisearch database (requires Lantern and Meilisearch to be stopped)
Copy-Dir-Safe $LegacyMeili $DestMeili

# Logs (optional)
if (Test-Path $LegacyLogs) {
    Copy-Dir-Safe $LegacyLogs $DestLogs
}

# Backups (optional)
if (Test-Path $LegacyBackups) {
    Copy-Dir-Safe $LegacyBackups $DestBackups
}

# Publish the configuration only after copying data.
Copy-Item-Safe $LegacyConfig $DestConfig

# ── Post-migration guidance ───────────────────────────────────────────────────

Write-Host ""
Write-Step "Migration complete."
Write-OK "Data copied to: $DestinationRoot"
Write-Host ""
Write-Host "Next steps:" -ForegroundColor Cyan
Write-Host "  1. Review the paths in the copied configuration before starting Lantern from the destination." -ForegroundColor White
Write-Host "  2. Verify that existing search results, crawlers, and admin login work." -ForegroundColor White
Write-Host "  3. After verification, the original data at $LegacyRoot can be removed manually." -ForegroundColor White
Write-Host ""
Write-Warn "The original legacy data has been preserved at: $LegacyRoot"
Write-Warn "Do not delete it until the new installation has been verified."
