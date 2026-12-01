#Requires -Version 5.1
<#
.SYNOPSIS
    Builds and packages the Lantern Windows x64 release ZIP.

.DESCRIPTION
    Publishes Lantern as a self-contained win-x64 application, assembles all
    release components, generates a manifest and checksums, and produces:

        artifacts/release/Lantern-<version>-win-x64.zip

.PARAMETER Version
    Override the version from the VERSION file.

.PARAMETER MeilisearchExe
    Optional path to the pinned meilisearch-windows-amd64.exe to bundle.
    By default, reuse artifacts\meilisearch\meilisearch.exe or download it if missing.

.PARAMETER ModelPath
    Path to the Granite GGUF model file to bundle.
    Required unless -SkipModel is set.

.PARAMETER SkipMeilisearch
    Omit Meilisearch from the archive (for CI builds without the binary).

.PARAMETER SkipModel
    Omit the GGUF model from the archive (for CI builds without the model).

.PARAMETER SkipTests
    Skip dotnet test before packaging.

.PARAMETER OutputDir
    Destination directory for the release ZIP. Default: artifacts/release.

.PARAMETER SourceRoot
    Checkout containing the application source. Defaults to this repository.
#>
[CmdletBinding()]
param(
    [string]$Version          = '',
    [string]$MeilisearchExe   = '',
    [string]$ModelPath        = '',
    [switch]$SkipMeilisearch,
    [switch]$SkipModel,
    [switch]$SkipTests,
    [string]$OutputDir        = '',
    [string]$SourceRoot       = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ToolRoot = Split-Path $PSScriptRoot -Parent
$RepoRoot = if ($SourceRoot) { (Resolve-Path -LiteralPath $SourceRoot).Path } else { $ToolRoot }
if (-not $OutputDir) { $OutputDir = Join-Path $RepoRoot 'artifacts\release' }

function Write-Step([string]$msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-OK([string]$msg)   { Write-Host "    [OK] $msg" -ForegroundColor Green }
function Write-Fail([string]$msg) { Write-Host "    [FAIL] $msg" -ForegroundColor Red; exit 1 }

# ── Version ───────────────────────────────────────────────────────────────────

if (-not $Version) {
    $versionFile = Join-Path $RepoRoot 'VERSION'
    if (-not (Test-Path $versionFile)) { Write-Fail "VERSION file not found at $versionFile" }
    $Version = (Get-Content $versionFile -Raw).Trim()
}
if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') { Write-Fail "Expected version MAJOR.MINOR.PATCH, got '$Version'." }

$Commit = (git -C $RepoRoot rev-parse --short HEAD 2>$null)
if (-not $Commit) { $Commit = 'unknown' }

Write-Host ""
Write-Host "Lantern Release Build" -ForegroundColor White
Write-Host "  Version: $Version"
Write-Host "  Commit:  $Commit"
Write-Host ""

# ── Constants ─────────────────────────────────────────────────────────────────

$MEILI_VERSION = '1.57.0'
$MEILI_SHA256  = '032CD009E73A16FF77BBBF1FC911A03D6F8672F57E02D8A43310C63732BF6888'
$embeddingProject = Join-Path $RepoRoot 'src\Lantern.Embedding\Lantern.Embedding.csproj'
$LLAMA_VERSION = (Select-Xml -Path $embeddingProject -XPath "//PackageReference[@Include='LlamaPure']/@Version").Node.Value

# ── Optional tests ────────────────────────────────────────────────────────────

$workRoot = Join-Path $RepoRoot 'artifacts\staging'
$workDir = Join-Path $workRoot "win-x64-$([Guid]::NewGuid().ToString('N'))"
$publishDir = Join-Path $workDir 'publish'

Push-Location -LiteralPath $RepoRoot
try {
    if (-not $SkipTests) {
        Write-Step "Running unit and component tests..."
        & dotnet test (Join-Path $RepoRoot "Lantern.slnx") --configuration Release 2>&1 |
            Select-String -Pattern 'Passed|Failed|Error|Skipped' | Select-Object -Last 5
        if ($LASTEXITCODE -ne 0) { Write-Fail "Unit or component tests failed" }
        Write-OK "Unit and component tests passed"
    }

    Write-Step "Publishing win-x64 self-contained..."

    & dotnet restore (Join-Path $RepoRoot 'src\Lantern.Web\Lantern.Web.csproj') --runtime win-x64
    if ($LASTEXITCODE -ne 0) { Write-Fail "dotnet restore failed" }

    & dotnet publish (Join-Path $RepoRoot 'src\Lantern.Web\Lantern.Web.csproj') `
        --configuration Release `
        --runtime win-x64 `
        --self-contained true `
        --no-restore `
        --output $publishDir `
        /p:Version=$Version `
        /p:InformationalVersion="$Version+$Commit"
    if ($LASTEXITCODE -ne 0) { Write-Fail "dotnet publish failed" }
} finally {
    Pop-Location
}
Write-OK "Published to $publishDir"

# ── Validate publish outputs ──────────────────────────────────────────────────

Write-Step "Validating publish outputs..."
$required = @(
    'Lantern.Web.exe',
    'wwwroot',
    'llama.dll',
    'ggml.dll'
)
foreach ($f in $required) {
    $p = Join-Path $publishDir $f
    if (-not (Test-Path $p)) {
        Write-Fail "Missing required publish output: $p"
    } else {
        Write-OK $f
    }
}

# ── Stage release layout ──────────────────────────────────────────────────────

$stagingDir = Join-Path $workDir 'package'
New-Item -ItemType Directory -Path $stagingDir | Out-Null

Write-Step "Assembling release layout..."

# app/
$appDir = Join-Path $stagingDir 'app'
Copy-Item -Path $publishDir -Destination $appDir -Recurse
Get-ChildItem -LiteralPath $appDir -File -Recurse -Force |
    Where-Object { $_.Name -like 'appsettings*.Local.json' -or $_.Name -eq 'appsettings.Development.json' -or $_.Name -like '.env*' } |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
Write-OK "app/ assembled"

# bin/meilisearch/
$meiliDir = Join-Path $stagingDir 'bin\meilisearch'
New-Item -ItemType Directory -Path $meiliDir | Out-Null
if (-not $SkipMeilisearch) {
    $downloadPath = $null
    $source = $MeilisearchExe
    try {
        if (-not $source) {
            $cacheDir = Join-Path $RepoRoot 'artifacts\meilisearch'
            $MeilisearchExe = Join-Path $cacheDir 'meilisearch.exe'
            $source = $MeilisearchExe
            if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
                $url = "https://github.com/meilisearch/meilisearch/releases/download/v$MEILI_VERSION/meilisearch-windows-amd64.exe"
                Write-Step "Downloading Meilisearch $MEILI_VERSION..."
                New-Item -ItemType Directory -Path $cacheDir -Force | Out-Null
                $downloadPath = Join-Path $cacheDir "meilisearch-$([Guid]::NewGuid()).tmp"
                Invoke-WebRequest -Uri $url -OutFile $downloadPath -UseBasicParsing
                $source = $downloadPath
            }
        } elseif (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            Write-Fail "Meilisearch executable not found at $source"
        }

        $hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
        if ($hash -ne $MEILI_SHA256) {
            Write-Fail "Meilisearch SHA-256 mismatch.`n  Expected: $MEILI_SHA256`n  Got:      $hash"
        }
        if ($downloadPath) {
            Move-Item -LiteralPath $downloadPath -Destination $MeilisearchExe -Force
        }
        Copy-Item -LiteralPath $MeilisearchExe -Destination (Join-Path $meiliDir 'meilisearch.exe')
        Copy-Item -LiteralPath (Join-Path $ToolRoot 'licenses\meilisearch-MIT.txt') -Destination (Join-Path $meiliDir 'LICENSE')
        Write-OK "meilisearch.exe (verified SHA-256)"
    } finally {
        if ($downloadPath -and (Test-Path -LiteralPath $downloadPath)) {
            Remove-Item -LiteralPath $downloadPath -Force
        }
    }
}

# models/
$modelsDir = Join-Path $stagingDir 'models'
New-Item -ItemType Directory -Path $modelsDir | Out-Null
if (-not $SkipModel) {
    if (-not $ModelPath) {
        $candidate = Join-Path $RepoRoot 'resources\granite-embedding-97M-multilingual-r2.gguf'
        if (Test-Path $candidate) { $ModelPath = $candidate }
    }
    if (-not $ModelPath -or -not (Test-Path $ModelPath)) {
        Write-Fail "GGUF model not found. Provide -ModelPath or place it at resources\granite-embedding-97M-multilingual-r2.gguf"
    }
    $modelDest = Join-Path $modelsDir (Split-Path $ModelPath -Leaf)
    Copy-Item $ModelPath $modelDest
    $modelHash = (Get-FileHash -Path $modelDest -Algorithm SHA256).Hash.ToUpperInvariant()
    Write-OK "GGUF model (SHA-256: $modelHash)"
}

# config/
$cfgDir = Join-Path $stagingDir 'config'
New-Item -ItemType Directory -Path $cfgDir | Out-Null
$exampleSrc = Join-Path $RepoRoot 'config\appsettings.example.json'
Copy-Item -LiteralPath $exampleSrc -Destination $cfgDir
Write-OK "config/appsettings.example.json"

# start-lantern.ps1 (root-level entry point)
$startScript = Join-Path $RepoRoot 'start-lantern.ps1'
if (Test-Path $startScript) {
    Copy-Item $startScript (Join-Path $stagingDir 'start-lantern.ps1')
    Write-OK "start-lantern.ps1"
} else {
    Write-Fail "start-lantern.ps1 not found at $startScript"
}

# reset-admin.ps1 (root-level recovery script)
$resetScript = Join-Path $RepoRoot 'reset-admin.ps1'
if (Test-Path $resetScript) {
    Copy-Item $resetScript (Join-Path $stagingDir 'reset-admin.ps1')
    Write-OK "reset-admin.ps1"
} else {
    Write-Fail "reset-admin.ps1 not found at $resetScript"
}

# scripts/ — from release\scripts if present, otherwise skip
$scriptsDir  = Join-Path $stagingDir 'scripts'
$releaseScripts = Join-Path $RepoRoot 'release\scripts'
if (Test-Path $releaseScripts) {
    Copy-Item $releaseScripts $scriptsDir -Recurse
    Write-OK "scripts/"
} else {
    New-Item -ItemType Directory -Path $scriptsDir | Out-Null
    Write-Host "    [WARN] release\scripts not found — scripts/ directory will be empty" -ForegroundColor Yellow
}

# docs/ — copy from repo docs/ (accessible on GitHub and in the release package)
$docsDir   = Join-Path $stagingDir 'docs'
$repoDocs  = Join-Path $RepoRoot 'docs'
$docFiles  = @('INSTALL.md', 'administration.md', 'operations.md', 'backup-recovery.md', 'security.md', 'dependencies.md', 'deployment.ja.md')
New-Item -ItemType Directory -Path $docsDir | Out-Null
foreach ($f in $docFiles) {
    $src = Join-Path $repoDocs $f
    if (Test-Path $src) {
        Copy-Item $src (Join-Path $docsDir $f)
    } else {
        Write-Host "    [WARN] docs/$f not found in repo docs/" -ForegroundColor Yellow
    }
}
Write-OK "docs/"

Copy-Item -LiteralPath (Join-Path $RepoRoot 'LICENSE') -Destination $stagingDir
$Version | Set-Content -LiteralPath (Join-Path $stagingDir 'VERSION') -Encoding ASCII

# ── Generate manifest ─────────────────────────────────────────────────────────

Write-Step "Generating manifest..."
$manifest = [ordered]@{
    product     = 'Lantern'
    version     = $Version
    commit      = $Commit
    buildTime   = (Get-Date -Format 'o')
    runtime     = 'win-x64'
    deployment  = 'self-contained'
    components  = [ordered]@{
        dotnet         = '10'
        meilisearch    = $MEILI_VERSION
        llamapure      = $LLAMA_VERSION
        embeddingModel = 'granite-embedding-97M-multilingual-r2.gguf'
    }
    checksums   = [ordered]@{
        meilisearch    = if ($SkipMeilisearch) { 'not-included' } else { $MEILI_SHA256 }
        embeddingModel = if ($SkipModel -or -not $modelHash) { 'not-included' } else { $modelHash }
    }
}
$manifest | ConvertTo-Json -Depth 5 |
    Set-Content -Path (Join-Path $stagingDir 'manifest.json') -Encoding UTF8
Write-OK "manifest.json"

# ── Create ZIP ────────────────────────────────────────────────────────────────

Write-Step "Creating release archive..."
if (-not (Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir | Out-Null }

$archiveName = "Lantern-$Version-win-x64.zip"
$archivePath = Join-Path $OutputDir $archiveName
$stagedArchive = Join-Path $workDir $archiveName

Compress-Archive -Path "$stagingDir\*" -DestinationPath $stagedArchive -CompressionLevel Optimal

$archiveSize = (Get-Item $stagedArchive).Length
$archiveSizeMB = [math]::Round($archiveSize / 1MB, 2)
$archiveHash = (Get-FileHash -LiteralPath $stagedArchive -Algorithm SHA256).Hash.ToUpperInvariant()

"$archiveHash  $archiveName" | Set-Content -LiteralPath "$stagedArchive.sha256" -Encoding ASCII
Move-Item -LiteralPath $stagedArchive -Destination $archivePath -Force
Move-Item -LiteralPath "$stagedArchive.sha256" -Destination "$archivePath.sha256" -Force

$resolvedWork = (Resolve-Path -LiteralPath $workDir).Path
$resolvedRoot = (Resolve-Path -LiteralPath $workRoot).Path
if (-not $resolvedWork.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Fail "Unexpected staging directory: $resolvedWork"
}
Remove-Item -LiteralPath $resolvedWork -Recurse -Force

Write-OK "Archive: $archivePath ($archiveSizeMB MB)"
Write-OK "SHA-256: $archiveHash"

Write-Host ""
Write-Host "Release build complete." -ForegroundColor Green
Write-Host "  Archive:  $archivePath"
Write-Host "  Checksum: $archivePath.sha256"
Write-Host "  Version:  $Version"
Write-Host "  Commit:   $Commit"
Write-Host ""
