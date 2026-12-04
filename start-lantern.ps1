#Requires -Version 5.1
<#
.SYNOPSIS
    Unified Lantern startup script for Windows.

.DESCRIPTION
    On first run, initialises the data directory, generates Meilisearch secrets
    securely, copies the configuration template, and prompts for the initial
    administrator credentials.

    On subsequent runs, starts Lantern directly without any prompts.

    Lantern manages the bundled Meilisearch process internally.  This script
    starts Lantern.Web.exe and waits for it to report ready, then displays the
    application URL.  Press Ctrl+C to stop.

.PARAMETER DataRoot
    Override the persistent data directory.  Defaults to %ProgramData%\Lantern.

.EXAMPLE
    .\start-lantern.ps1

.EXAMPLE
    .\start-lantern.ps1 -DataRoot D:\LanternData
#>
[CmdletBinding()]
param(
    [string]$DataRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ── Path constants ─────────────────────────────────────────────────────────────

$InstallRoot     = $PSScriptRoot
$AppDir          = Join-Path $InstallRoot 'app'
$AppExe          = Join-Path $AppDir      'Lantern.Web.exe'
$MeiliExe        = Join-Path $InstallRoot 'bin\meilisearch\meilisearch.exe'
$ModelFile       = Join-Path $InstallRoot 'models\granite-embedding-97M-multilingual-r2.gguf'

# Determine configuration file and data root with portable-first precedence:
#   1. Portable: config alongside this script (config\appsettings.json)
#   2. Legacy:   %ProgramData%\Lantern  (existing installation from a previous version)
#   3. Default:  portable (fresh install)
$PortableConfigFile = Join-Path $InstallRoot 'config\appsettings.json'
$LegacyConfigFile   = Join-Path $env:ProgramData 'Lantern\config\appsettings.json'

if (Test-Path -LiteralPath $PortableConfigFile -PathType Leaf) {
    $ConfigFile = $PortableConfigFile
    if (-not $DataRoot) { $DataRoot = $InstallRoot }
} elseif (Test-Path -LiteralPath $LegacyConfigFile -PathType Leaf) {
    $ConfigFile = $LegacyConfigFile
    if (-not $DataRoot) { $DataRoot = Join-Path $env:ProgramData 'Lantern' }
    Write-Host "    WARN Legacy installation detected at: $(Split-Path $LegacyConfigFile -Parent)" -ForegroundColor Yellow
    Write-Host "    WARN Run Migrate-Lantern.ps1 to move data into this installation directory." -ForegroundColor Yellow
} else {
    # Fresh install: use portable defaults
    $ConfigFile = $PortableConfigFile
    if (-not $DataRoot) { $DataRoot = $InstallRoot }
}

# ── Helpers ────────────────────────────────────────────────────────────────────

function Write-Step([string]$msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-OK([string]$msg)   { Write-Host "    OK   $msg" -ForegroundColor Green }
function Write-Warn([string]$msg) { Write-Host "    WARN $msg" -ForegroundColor Yellow }
function Fail([string]$msg)       { Write-Host "`nERROR: $msg`n" -ForegroundColor Red; exit 1 }

# ── Validate installation ──────────────────────────────────────────────────────

Write-Step "Validating installation..."

if (-not (Test-Path $AppExe)) {
    Fail "Lantern executable not found: $AppExe"
}
if (-not (Test-Path $MeiliExe)) {
    Fail "Meilisearch executable not found: $MeiliExe"
}
if (-not (Test-Path $ModelFile)) {
    Write-Warn "Granite embedding model not found — hybrid search will be unavailable."
    Write-Warn "  Expected: $ModelFile"
}

Write-OK "Installation verified."

# ── First-run setup ────────────────────────────────────────────────────────────

$isFirstRun = -not (Test-Path -LiteralPath $ConfigFile -PathType Leaf)
if ($isFirstRun) {
    Write-Step "First-run initialisation..."
    Push-Location -LiteralPath $AppDir
    try {
        & $AppExe setup --data-dir $DataRoot
        if ($LASTEXITCODE -ne 0) { Fail "Lantern setup failed (exit code $LASTEXITCODE)." }
    } finally {
        Pop-Location
    }
}

# ── Read the application URL from configuration ────────────────────────────────

$lanternUrl = 'http://127.0.0.1:5000'
$requireHttps = $false
foreach ($urlConfigFile in @($ConfigFile)) {
    if (-not (Test-Path -LiteralPath $urlConfigFile -PathType Leaf)) { continue }
    try {
        $settings = Get-Content -LiteralPath $urlConfigFile -Raw | ConvertFrom-Json
        $cfgUrls = $settings.PSObject.Properties['Urls']
        if ($cfgUrls -and $cfgUrls.Value) {
            $lanternUrl = $cfgUrls.Value.Split(';')[0].Trim().TrimEnd('/')
        }
        $security = $settings.PSObject.Properties['Security']
        if ($security -and $security.Value) {
            $https = $security.Value.PSObject.Properties['RequireHttps']
            if ($https) { $requireHttps = [bool]::Parse([string]$https.Value) }
        }
    } catch {
        Write-Warn "Could not read transport settings from $urlConfigFile"
    }
}

# ── Launch Lantern ─────────────────────────────────────────────────────────────

Write-Host ""
Write-Step "Starting Lantern..."

$psi                  = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName         = $AppExe
$psi.WorkingDirectory = $AppDir
$psi.UseShellExecute  = $false   # inherit current console; no new window

$proc = [System.Diagnostics.Process]::Start($psi)
if (-not $proc) { Fail "Failed to start Lantern." }

Write-OK "Lantern started (PID $($proc.Id))."

# ── Wait for readiness ─────────────────────────────────────────────────────────

if (-not $requireHttps) {
    Write-Step "Waiting for Lantern to become ready..."

    $healthUrl  = "$lanternUrl/api/health"
    $deadline   = [DateTime]::UtcNow.AddSeconds(120)
    $ready      = $false

    while ([DateTime]::UtcNow -lt $deadline -and -not $proc.HasExited) {
        try {
            $response = Invoke-RestMethod -Uri $healthUrl -Method GET -ErrorAction Stop
            if ($response.status -in 'healthy', 'degraded') {
                $ready = $true
                break
            }
        } catch { }
        Start-Sleep -Milliseconds 1000
    }

    if ($proc.HasExited) {
        Fail "Lantern exited unexpectedly during startup (exit code $($proc.ExitCode))."
    }
    if (-not $ready) {
        Write-Warn "Lantern did not report ready within 120 seconds.  It may still be starting."
    }
}

# ── Display status ─────────────────────────────────────────────────────────────

Write-Host ""
if ($requireHttps) {
    Write-Host "  When Lantern is ready, open the configured HTTPS endpoint or proxy URL." -ForegroundColor Green
} else {
    Write-Host "  Lantern is running at: $lanternUrl" -ForegroundColor Green
}
if ($isFirstRun) {
    Write-Host "  Log in with the administrator account you just created." -ForegroundColor Cyan
}
Write-Host "  Press Ctrl+C to stop." -ForegroundColor Gray
Write-Host ""

# ── Wait for exit and handle shutdown ─────────────────────────────────────────

try {
    while (-not $proc.HasExited) {
        Start-Sleep -Milliseconds 500
    }
    if ($proc.ExitCode -ne 0) {
        Write-Warn "Lantern exited with code $($proc.ExitCode)."
    }
}
finally {
    # Reached on normal exit or when Ctrl+C interrupts Start-Sleep.
    if (-not $proc.HasExited) {
        Write-Host ""
        Write-Step "Stopping Lantern..."
        try { [void]$proc.CloseMainWindow() } catch { }
        if (-not $proc.WaitForExit(15000)) {
            Write-Warn "Lantern did not stop within 15 s; terminating."
            try { $proc.Kill() } catch { }
        } else {
            Write-OK "Lantern stopped."
        }
    }
    $proc.Dispose()
}
