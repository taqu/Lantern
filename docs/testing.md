# Testing

[日本語版](testing.ja.md)

Install the .NET 10 SDK, Git LFS, and PowerShell 7 for the shared test script. From the repository root, fetch the checked-in
document fixtures and run the default suite on Windows or Linux.

```shell
git lfs pull --include="tests/Lantern.IntegrationTests/data/**,samples/documents/**" --exclude=""
pwsh -File ./scripts/Test-Standard.ps1
```

| Project | Coverage |
|---|---|
| `Lantern.Core.Tests` | Domain types, validation, search identity and paths |
| `Lantern.DesktopHelper.Tests` | Desktop activation, path mapping, configuration, and launcher behavior |
| `Lantern.Embedding.Tests` | Embedding options, inference queue, HTTP request and response handling with fake vectors |
| `Lantern.IntegrationTests` | Infrastructure unit and component tests, real Meilisearch, real embedding, and end-to-end scenarios |

The xUnit `Category` trait controls selection. Tests can have multiple categories.
Plain `dotnet test` uses the standard Unit and Component filter from
`tests/default.runsettings`. An explicit `--filter` overrides it. The shared
script targets the three standard test projects and avoids a no-match message
from the dedicated embedding project.

| Category | Prerequisites |
|---|---|
| `Unit` | Deterministic inputs and test doubles |
| `Component` | In-process HTTP, temporary files, isolated SQLite databases, or fake external clients |
| `MeilisearchIntegration` | An isolated Meilisearch instance |
| `Embedding` | Embedding inference, configuration, request contracts, or embedding-dependent search and indexing |
| `HybridIndexing` | Hybrid crawl readiness, vector indexing, and recovery. May also carry `Embedding`. |
| `Browser` | Playwright Chromium. Preview cases also require Meilisearch. No embedding runtime or model needed. |
| `ExternalEmbedding` | LlamaPure runtime, the Granite GGUF model, and an isolated Meilisearch instance. Not run in standard CI or release; use the Windows native job in `embedding-validation.yml` or run `native-embedding.yml` directly. |
| `EmbeddingIntegration` | Subset of `ExternalEmbedding`. Isolated Meilisearch and a real Granite REST embedder. |
| `EndToEnd` | Subset of `ExternalEmbedding`. Isolated Meilisearch, LlamaPure, and the Granite GGUF for the crawler-to-public-search scenario. |
| `Evaluation` | Subset of `ExternalEmbedding`. Isolated Meilisearch, LlamaPure, the Granite GGUF, and versioned passage relevance fixtures. |

Default tests use no Lantern credentials, administrator setup, model, or network
service. Tests for native path syntax, Unix permissions, and filesystem link
support report explicit platform or capability skips.

SQLite component tests create databases in unique temporary directories and apply
the application migrations. Extraction cases load checked-in fixtures copied beside
the test assembly. If a fixture is missing, run the Git LFS command above again.

To collect coverage for the default suite:

```shell
pwsh -File ./scripts/Test-Standard.ps1 -CollectCoverage
```

## Meilisearch integration

Use a dedicated instance with an empty temporary database and a test master key.
Tests create unique index UIDs, verify task completion, and delete their indexes.
Explicitly selected tests fail when required infrastructure is missing.

On Windows, with the repository-compatible Meilisearch binary available:

```powershell
$env:LANTERN_TEST_MEILI_URL = 'http://127.0.0.1:17700'
$env:LANTERN_TEST_MEILI_API_KEY = [guid]::NewGuid().ToString('N')
$env:MEILI_MASTER_KEY = $env:LANTERN_TEST_MEILI_API_KEY
$env:MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS = '127.0.0.1/32'
$database = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "lantern-meili-$([guid]::NewGuid().ToString('N'))")
$meili = Start-Process -FilePath (Resolve-Path tools/meilisearch/meilisearch.exe).Path `
    -ArgumentList '--http-addr 127.0.0.1:17700 --db-path db --no-analytics --env production' `
    -WorkingDirectory $database.FullName -WindowStyle Hidden -PassThru
try {
    $ready = $false
    for ($i = 0; $i -lt 30 -and -not $meili.HasExited; $i++) {
        try {
            $headers = @{ Authorization = "Bearer $env:LANTERN_TEST_MEILI_API_KEY" }
            $ready = (Invoke-RestMethod "$env:LANTERN_TEST_MEILI_URL/version" -Headers $headers -TimeoutSec 2).pkgVersion -eq '1.57.0'
        } catch {}
        if ($ready) { break }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'Test Meilisearch did not become ready.' }
    dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing'
    if ($LASTEXITCODE -ne 0) { throw 'Meilisearch integration tests failed.' }
} finally {
    if (-not $meili.HasExited) { Stop-Process -Id $meili.Id }
}
```

On Linux, the same `dotnet test` command applies after starting the compatible
Linux Meilisearch binary with the equivalent settings and exporting
`LANTERN_TEST_MEILI_URL` and `LANTERN_TEST_MEILI_API_KEY` for the tests.

## Local test scopes

Run these commands from the repository root after fetching the document fixtures.

```shell
# Standard Unit and Component. Uses local fixtures and test doubles.
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing"

# Standard Meilisearch Integration. Start isolated Meilisearch 1.57.0 as shown above.
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing"

# Embedding Unit and Component. Uses test doubles and requires no services or GGUF.
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&(Category=Embedding|Category=HybridIndexing)"

# Embedding Meilisearch Integration. Start isolated Meilisearch with loopback REST access.
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&(Category=Embedding|Category=HybridIndexing)"

# All embedding tests. Provision the isolated server, model, runtime, and Chromium first.
dotnet test Lantern.slnx --configuration Release --filter "Category=Embedding|Category=HybridIndexing"
```

A solution-level filtered run can report no matching tests for assemblies outside
the selection. The hybrid crawl fixture starts its own loopback REST provider
and keeps it running during Meilisearch task cleanup. The vector tests also
cover user-provided vectors. The Meilisearch integration selection needs no GGUF.

The `ExternalEmbedding` selection needs Playwright Chromium, Lantern's LlamaPure
native runtime, the Granite 97M multilingual R2 GGUF from Git LFS, and isolated
Meilisearch with loopback REST access. Fetch the GGUF, set its absolute path, and
keep `127.0.0.1:17703` free for the test embedder. Use
`LANTERN_TEST_EMBEDDING_PORT` to choose a different port. On Linux, add the
self-contained release package's `app/` directory to `LD_LIBRARY_PATH` so
LlamaPure can resolve its versioned ggml libraries.

```powershell
git lfs pull --include="resources/granite-embedding-97M-multilingual-r2.gguf" --exclude=""
$env:MODEL_PATH = (Resolve-Path 'resources/granite-embedding-97M-multilingual-r2.gguf').Path
dotnet build tests/Lantern.IntegrationTests --configuration Release
./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install chromium
dotnet test tests/Lantern.IntegrationTests --configuration Release --filter 'Category=ExternalEmbedding'
```

For `EmbeddingIntegration` alone, applicable tests can use a compatible Granite
endpoint set in `MEILI_EMBED_URL`. The end-to-end test starts the local model to
exercise readiness, a controlled outage, task reconciliation, and public search.

## CI and release policy

- `ci.yml` runs standard Unit and Component tests on Windows and Linux and calls
  `meilisearch-integration.yml` for standard Linux Meilisearch tests.
- `release.yml` uses the same test selections, then publishes, assembles, validates,
  and smoke-tests the Windows and Linux packages. Production embedding and hybrid
  search components are built and shipped under the existing package and model policy.
- `browser-tests.yml` runs Playwright checks separately with Meilisearch for the
  live preview cases and excludes embedding scenarios.
- Manually dispatch **Embedding Validation** (`embedding-validation.yml`) with
  `unit-component`, `integration`, or `all`. The Unit and Component job uses test
  doubles. The integration scope runs the loopback Meilisearch suite on Windows
  and Linux and calls `native-embedding.yml` for the real model on Windows.
  Each integration job uses a fresh Meilisearch instance and uploads diagnostics.
  Embedding validation gates its own result independently of CI and release.

Standard CI and release validation do not certify embedding or hybrid indexing correctness.
TRX distinguishes passed, failed, and skipped tests. Tests outside the selected
filter are unexecuted. Standard and embedding coverage artifacts report their
respective runs.

## Known failure history

The two `EmbedderConfigurationHttpTests` distribution tests previously threw a
`NullReferenceException` in `MeilisearchCrawlTaskMonitor.PollAsync`. Their HTTP
fixture returned an empty object for the paginated `GET /tasks?uids=…` request.
The fixture now returns a task page with a `results` array and retains the
distribution assertions. [Meilisearch List tasks API](https://www.meilisearch.com/docs/reference/api/async-task-management/list-tasks)

Hybrid crawl runs have also reported queue contention, timeouts, cancellation,
and cleanup failures. The dedicated integration scope retains the regression
tests for those paths.

The Windows real-model test `NativeEmbeddingTests.GraniteProducesStoredVectorsAndSemanticHits`
has reported zero newly indexed files where its crawler scenario expects two.
That failure remains open and is reported by the native embedding job.
