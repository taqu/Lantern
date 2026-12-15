[CmdletBinding()]
param(
    [switch]$NoRestore,
    [switch]$NoBuild,
    [string]$LogFileName,
    [switch]$CollectCoverage,
    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
$filter = '(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing'
$projects = @(
    'Lantern.Core.Tests',
    'Lantern.DesktopHelper.Tests',
    'Lantern.IntegrationTests'
)
$options = @('--configuration', 'Release', '--filter', $filter)
if ($NoRestore) { $options += '--no-restore' }
if ($NoBuild) { $options += '--no-build' }
if ($LogFileName) { $options += @('--logger', "trx;LogFileName=$LogFileName") }
if ($CollectCoverage) { $options += @('--collect', 'XPlat Code Coverage') }

$failedProjects = @()
foreach ($project in $projects) {
    $path = Join-Path $SourceRoot "tests/$project/$project.csproj"
    dotnet test $path @options
    if ($LASTEXITCODE -ne 0) { $failedProjects += $project }
}
if ($failedProjects) {
    throw "Standard tests failed in: $($failedProjects -join ', ')"
}
