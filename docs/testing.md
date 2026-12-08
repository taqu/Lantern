# Testing

[日本語版](testing.ja.md)

Install the .NET 10 SDK and Git LFS. From the repository root, fetch the checked-in
document fixtures and run the default suite on Windows or Linux.

```shell
git lfs pull --include="tests/Lantern.IntegrationTests/data/**,samples/documents/**" --exclude=""
dotnet test Lantern.slnx --configuration Release
```

| Project | Coverage |
|---|---|
| `Lantern.Core.Tests` | Domain types, validation, search identity and paths |
| `Lantern.Embedding.Tests` | Embedding options, inference queue, HTTP request and response handling with fake vectors |
| `Lantern.IntegrationTests` | Infrastructure unit and component tests, real Meilisearch, real embedding, and end-to-end scenarios |

The xUnit `Category` trait controls selection. `tests/default.runsettings` selects
`Unit` and `Component` for plain `dotnet test`. An explicit `--filter` replaces
that selection.

| Category | Prerequisites |
|---|---|
| `Unit` | Deterministic inputs and test doubles |
| `Component` | In-process HTTP, temporary files, isolated SQLite databases, or fake external clients |
| `MeilisearchIntegration` | An isolated Meilisearch instance |
| `Browser` | Playwright Chromium. Preview cases also require Meilisearch. No embedding runtime or model needed. |
| `ExternalEmbedding` | LlamaPure runtime, the Granite GGUF model, and an isolated Meilisearch instance. Not run in standard CI or release; use `native-embedding.yml` in a provisioned environment. |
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
dotnet test Lantern.slnx -c Release --collect "XPlat Code Coverage"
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
    dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=MeilisearchIntegration'
    if ($LASTEXITCODE -ne 0) { throw 'Meilisearch integration tests failed.' }
} finally {
    if (-not $meili.HasExited) { Stop-Process -Id $meili.Id }
}
```

On Linux, the same `dotnet test` command applies after starting the compatible
Linux Meilisearch binary with the equivalent settings and exporting
`LANTERN_TEST_MEILI_URL` and `LANTERN_TEST_MEILI_API_KEY` for the tests.

## Embedding integration and end-to-end

Run the following with the isolated Meilisearch instance still running. When using
the PowerShell example above, run it inside the same `try` block. Meilisearch must
allow its REST embedder to connect to loopback. The tests load the Granite 97M
multilingual R2 GGUF with Lantern's LlamaPure runtime and bind to
`127.0.0.1:17703`, which must be free. Resolve the model path in the test shell.
Set `LANTERN_TEST_EMBEDDING_PORT` when a parallel test installation needs a
different port. On Linux, include the self-contained package's `app/` directory
in `LD_LIBRARY_PATH` so the native runtime can resolve its versioned ggml libraries.

```powershell
$env:MODEL_PATH = (Resolve-Path 'resources/granite-embedding-97M-multilingual-r2.gguf').Path
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=EmbeddingIntegration|Category=EndToEnd'
```

For `EmbeddingIntegration` alone, you can set `MEILI_EMBED_URL` to a compatible live
Granite endpoint (for example `http://127.0.0.1:17703/embed`) reachable by
Meilisearch. `EndToEnd` always starts the local model so it can exercise
readiness, a controlled outage, indexing task reconciliation, and public search.
`MEILI_API_KEY` is covered by isolated configuration tests which supply and
restore their own values.

## Standard CI and release test commands

The standard CI and release workflows run every test except `ExternalEmbedding`:

```shell
# Mandatory suite — no external embedding components required
dotnet test Lantern.slnx --configuration Release --filter "Category!=ExternalEmbedding"
```

The individual jobs use more targeted filters:

```shell
dotnet test Lantern.slnx --configuration Release --filter "Category=Unit|Category=Component"
dotnet test tests/Lantern.IntegrationTests -c Release --filter "Category=MeilisearchIntegration"
dotnet test tests/Lantern.IntegrationTests -c Release --filter "Category=Browser"
```

## External embedding tests

Tests in the `ExternalEmbedding` category require LlamaPure, the Granite GGUF model,
and an isolated Meilisearch instance. They are not run in standard CI or release workflows.

Trigger `native-embedding.yml` via `workflow_dispatch` on a runner where the GGUF model
is available (see `docs/release-qualification.md`).

```shell
# Requires MODEL_PATH, LANTERN_TEST_MEILI_URL, LANTERN_TEST_MEILI_API_KEY
$env:MODEL_PATH = (Resolve-Path 'resources/granite-embedding-97M-multilingual-r2.gguf').Path
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=ExternalEmbedding'
```

## GitHub Actions

- `ci.yml` runs Unit, Component, Meilisearch, and Browser test suites. The standard
  suite succeeds without an external embedding runtime or model.
- `browser-tests.yml` runs Playwright Browser tests on Linux with a Meilisearch Docker
  service. Called from `ci.yml` and `release.yml`.
- `native-embedding.yml` runs `ExternalEmbedding` tests on Windows with the real
  Granite model. Triggered manually; not a dependency of the standard release.
- `release.yml` requires Unit, Component, Meilisearch, and Browser jobs before packaging.
  It smoke-tests the extracted packages and validates checksums before uploading.

Each test job uploads TRX results. Tests excluded by the filter are unexecuted.
