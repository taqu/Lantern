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
| `Integration` | An isolated Meilisearch instance |
| `EmbeddingIntegration` | Isolated Meilisearch and a real Granite REST embedder |
| `EndToEnd` | Isolated Meilisearch, LlamaPure, and the Granite GGUF for the crawler-to-public-search scenario |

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
$env:MEILI_HOST = 'http://127.0.0.1:17700'
$env:MEILI_MASTER_KEY = [guid]::NewGuid().ToString('N')
$env:MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS = '127.0.0.1/32'
$database = New-Item -ItemType Directory -Path (Join-Path $env:TEMP "lantern-meili-$([guid]::NewGuid().ToString('N'))")
$meili = Start-Process -FilePath (Resolve-Path tools/meilisearch/meilisearch.exe).Path `
    -ArgumentList '--http-addr 127.0.0.1:17700 --db-path db --no-analytics --env production' `
    -WorkingDirectory $database.FullName -WindowStyle Hidden -PassThru
try {
    $ready = $false
    for ($i = 0; $i -lt 30 -and -not $meili.HasExited; $i++) {
        try { $ready = (Invoke-RestMethod "$env:MEILI_HOST/health" -TimeoutSec 2).status -eq 'available' } catch {}
        if ($ready) { break }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'Test Meilisearch did not become ready.' }
    dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=Integration'
    if ($LASTEXITCODE -ne 0) { throw 'Meilisearch integration tests failed.' }
} finally {
    if (-not $meili.HasExited) { Stop-Process -Id $meili.Id }
}
```

On Linux, the same `dotnet test` command applies after starting the compatible
Linux Meilisearch binary with equivalent settings and exporting
`MEILI_MASTER_KEY` and `MEILI_HOST`. `MEILI_HOST` defaults to
`http://127.0.0.1:7700`; set it explicitly when using a dedicated port.

## Embedding integration and end-to-end

Run the following with the isolated Meilisearch instance still running. When using
the PowerShell example above, run it inside the same `try` block. Meilisearch must
allow its REST embedder to connect to loopback. The tests load the Granite 97M
multilingual R2 GGUF with Lantern's LlamaPure runtime and bind to
`127.0.0.1:17703`, which must be free. Resolve the model path in the test shell.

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

## GitHub Actions

- `ci.yml` runs the default suite on Windows and Linux for pushes and pull requests.
  Its separate Meilisearch job provisions an isolated server and runs `Integration`.
- `release.yml` qualifies the default suite and real Meilisearch in separate jobs.
- `native-embedding.yml` runs `EmbeddingIntegration` and `EndToEnd` on manual dispatch.
  Model downloads and real inference are limited to this test workflow because they
  require additional time and resources.

Each test job uploads TRX results. Tests excluded by the filter are unexecuted.
