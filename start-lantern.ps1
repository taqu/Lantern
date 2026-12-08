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
    Override the portable persistent data directory for this launch.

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
$LegacyConfigFile   = if ($env:ProgramData) { Join-Path $env:ProgramData 'Lantern\config\appsettings.json' }

$isPortable = $true
$ConfigFile = $PortableConfigFile
if (-not (Test-Path -LiteralPath $PortableConfigFile) -and $LegacyConfigFile -and
    (Test-Path -LiteralPath $LegacyConfigFile -PathType Leaf)) {
    $isPortable = $false
    $ConfigFile = $LegacyConfigFile
    Write-Host "    WARN Legacy installation detected at: $(Split-Path $LegacyConfigFile -Parent)" -ForegroundColor Yellow
    Write-Host "    WARN Run Migrate-Lantern.ps1 to move data into this installation directory." -ForegroundColor Yellow
}
if ($isPortable -and $DataRoot) { $DataRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataRoot) }

# ── Helpers ────────────────────────────────────────────────────────────────────

function Write-Step([string]$msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-OK([string]$msg)   { Write-Host "    OK   $msg" -ForegroundColor Green }
function Write-Warn([string]$msg) { Write-Host "    WARN $msg" -ForegroundColor Yellow }
function Fail([string]$msg)       { Write-Host "`nERROR: $msg`n" -ForegroundColor Red; exit 1 }

function Read-Configuration([byte[]]$bytes) {
    $json = [System.Text.UTF8Encoding]::new($false, $true).GetString($bytes).TrimStart([char]0xFEFF)
    # Match the application's support for comments and trailing commas.
    $json = [regex]::Replace($json, '"(?:[^"\\]|\\.)*"|//[^\r\n]*|/\*[\s\S]*?\*/', {
        param($match)
        if ($match.Value.StartsWith('/')) { return ' ' }
        return $match.Value
    })
    $json = [regex]::Replace($json, '"(?:[^"\\]|\\.)*"|,(?=\s*[}\]])', {
        param($match)
        if ($match.Value -eq ',') { return '' }
        return $match.Value
    })
    if (-not $json.TrimStart().StartsWith('{')) { throw 'Expected a UTF-8 JSON object.' }
    ConvertFrom-Json -InputObject $json -ErrorAction Stop
}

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

$configDirectory = Split-Path -LiteralPath $ConfigFile
$setupPending = Join-Path $configDirectory '.setup-pending'
if (-not (Test-Path -LiteralPath $ConfigFile)) {
    $template = Join-Path $configDirectory 'appsettings.example.json'
    try {
        $templateBytes = [IO.File]::ReadAllBytes($template)
        $null = Read-Configuration $templateBytes
    } catch {
        Fail "Cannot use configuration template '$template'. Restore a readable, valid UTF-8 JSON template from the release archive."
    }
    $temporaryConfig = Join-Path $configDirectory ([IO.Path]::GetRandomFileName())
    try {
        [IO.File]::WriteAllBytes($temporaryConfig, $templateBytes)
        [IO.File]::Open($setupPending, [IO.FileMode]::OpenOrCreate).Dispose()
        [IO.File]::Move($temporaryConfig, $ConfigFile)
        Write-OK "Created initial configuration: $ConfigFile"
    } catch {
        Fail "Cannot create '$ConfigFile'. Check that the configuration directory is writable and the destination is available."
    } finally {
        if ([IO.File]::Exists($temporaryConfig)) { [IO.File]::Delete($temporaryConfig) }
    }
}

try {
    $settings = Read-Configuration ([IO.File]::ReadAllBytes($ConfigFile))
} catch {
    Fail "Cannot read configuration '$ConfigFile'. Check permissions and correct the UTF-8 JSON before retrying."
}

$isFirstRun = $isPortable -and (Test-Path -LiteralPath $setupPending -PathType Leaf)
if ($isFirstRun) {
    Write-Step "First-run initialisation..."
    $previousStorageRoot = $env:LANTERN_STORAGE_ROOT
    Push-Location -LiteralPath $AppDir
    try {
        if ($DataRoot) { $env:LANTERN_STORAGE_ROOT = $DataRoot }
        & $AppExe setup --portable
        if ($LASTEXITCODE -ne 0) { Fail "Lantern setup failed (exit code $LASTEXITCODE). Resolve the setup error and rerun this script." }
        Remove-Item -LiteralPath $setupPending
    } finally {
        $env:LANTERN_STORAGE_ROOT = $previousStorageRoot
        Pop-Location
    }
}

# ── Read the application URL from configuration ────────────────────────────────

$lanternUrl = 'http://127.0.0.1:5000'
$requireHttps = $false
$cfgUrls = $settings.PSObject.Properties['Urls']
if ($cfgUrls -and $cfgUrls.Value -is [string] -and $cfgUrls.Value) {
    $lanternUrl = $cfgUrls.Value.Split(';')[0].Trim().TrimEnd('/')
}
$security = $settings.PSObject.Properties['Security']
if ($security -and $security.Value) {
    $https = $security.Value.PSObject.Properties['RequireHttps']
    if ($https) { $requireHttps = [string]$https.Value -eq 'true' }
}

# ── Launch Lantern ─────────────────────────────────────────────────────────────

Write-Host ""
Write-Step "Starting Lantern..."

$psi                  = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName         = $AppExe
$psi.WorkingDirectory = $AppDir
$psi.UseShellExecute  = $false   # inherit current console; no new window
if ($isPortable) {
    $psi.Arguments = '--portable'
    if ($DataRoot) { $psi.EnvironmentVariables['LANTERN_STORAGE_ROOT'] = $DataRoot }
}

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
