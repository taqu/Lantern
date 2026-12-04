#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the Lantern Desktop Helper Windows x64 package.

.DESCRIPTION
    Publishes lantern-helper.exe as a self-contained, trimmed single file and produces

        <OutputDir>/lantern-desktop-helper-<version>-win-x64.zip
        <OutputDir>/lantern-desktop-helper-<version>-win-x64.zip.sha256

    The package is independent of the Lantern Server package. It is not code-signed.
#>
[CmdletBinding()]
param(
    [string] $Version = '',
    [string] $SourceRoot = '',
    [string] $OutputDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ToolRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$RepoRoot = if ($SourceRoot) { (Resolve-Path -LiteralPath $SourceRoot).Path } else { $ToolRoot }
if (-not $OutputDir) { $OutputDir = Join-Path $RepoRoot 'artifacts\release' }
if (-not $Version) { $Version = (Get-Content -LiteralPath (Join-Path $RepoRoot 'VERSION') -Raw).Trim() }
if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$') { throw "Invalid version '$Version'." }
$Commit = (git -C $RepoRoot rev-parse HEAD).Trim()

$work = Join-Path ([IO.Path]::GetTempPath()) ('lantern-helper-' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $work 'publish'
$stage = Join-Path $work 'lantern-desktop-helper'
New-Item -ItemType Directory -Force -Path $stage, $OutputDir | Out-Null
try {
    Write-Host '==> Publishing lantern-helper (win-x64, self-contained single file)'
    dotnet publish (Join-Path $RepoRoot 'src\Lantern.DesktopHelper\Lantern.DesktopHelper.csproj') `
        --configuration Release --runtime win-x64 --output $publish `
        "-p:Version=$Version" "-p:SourceRevisionId=$Commit" -p:DebugType=none -nologo
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

    Copy-Item -LiteralPath (Join-Path $publish 'lantern-helper.exe') -Destination $stage
    $scripts = Join-Path $RepoRoot 'scripts\desktop-helper'
    foreach ($file in 'install.ps1', 'uninstall.ps1', 'README.md', 'config.example.json') {
        Copy-Item -LiteralPath (Join-Path $scripts $file) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'LICENSE') -Destination $stage
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'src\Lantern.Web\wwwroot\branding\lantern.ico') -Destination $stage
    Set-Content -LiteralPath (Join-Path $stage 'VERSION') -Value $Version -Encoding ASCII -NoNewline
    [ordered]@{
        product = 'Lantern Desktop Helper'; version = $Version; runtime = 'win-x64'
        deployment = 'self-contained-single-file'; commit = $Commit; protocolVersion = 1; signed = $false
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'manifest.json') -Encoding UTF8

    $name = "lantern-desktop-helper-$Version-win-x64.zip"
    $archive = Join-Path $work $name
    # Write entries explicitly with '/' separators (Windows PowerShell's Compress-Archive may use '\').
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $stage -File | Sort-Object Name) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, "lantern-desktop-helper/$($file.Name)", [IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name" | Set-Content -LiteralPath "$archive.sha256" -Encoding ASCII
    Move-Item -LiteralPath $archive, "$archive.sha256" -Destination $OutputDir -Force

    $exeSize = (Get-Item (Join-Path $stage 'lantern-helper.exe')).Length
    Write-Host ("    lantern-helper.exe {0:N1} MB, package {1:N1} MB" -f ($exeSize / 1MB), ((Get-Item (Join-Path $OutputDir $name)).Length / 1MB))
    Write-Host "    $(Join-Path $OutputDir $name)"
    Write-Host "    SHA-256 $hash"
}
finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
