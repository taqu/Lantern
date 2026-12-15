# CI Infrastructure

This document describes the GitHub Actions CI configuration for Lantern.

## Workflows

| Workflow | Trigger | Tests |
|---|---|---|
| `ci.yml` | Branch pushes, PRs to `main`, and manual runs | Standard Unit/Component (Windows + Linux) and Meilisearch integration |
| `browser-tests.yml` | Manual dispatch or reusable call | Playwright checks on Linux and Windows |
| `meilisearch-integration.yml` | Called from `ci.yml` and `release.yml` | Meilisearch integration tests on Linux |
| `release.yml` | Version tags or manual runs | Standard Unit/Component and Meilisearch, then packaging and smoke tests |
| `embedding-validation.yml` | Manual dispatch | Embedding Unit/Component and Meilisearch integration on Windows and Linux, plus the native Windows job |
| `native-embedding.yml` | Manual dispatch or reusable call | `ExternalEmbedding` tests using the Granite GGUF and LlamaPure on Windows |

Standard CI and release validation exclude `Embedding` and `HybridIndexing` tests.
Embedding validation runs independently, with separate test and coverage artifacts.

The `unit-tests` matrix runs on `windows-latest` and `ubuntu-latest`.
It restores the solution, fetches only the document fixtures from Git LFS, and uses
`scripts/Test-Standard.ps1` to build and test the three standard test projects. The
solution build also compiles production embedding code.
Publish validation runs after the matrix and smoke-tests the published
application with synthetic cached role keys and an offline search endpoint.
The format and dependency-audit jobs run independently after the build.

The .NET SDK in `global.json` specifies `10.0.100` with
`rollForward: latestFeature`. See [Testing](testing.md) for local commands
and category prerequisites.

## Meilisearch Setup

The reusable standard job starts Meilisearch 1.57.0 in Docker on Linux. It binds to
`127.0.0.1:17700`, checks the version with run-specific credentials, and uses
unique index names and test data.

The standard integration filter is
`Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing`.
An unreachable instance, missing test key, or failed Meilisearch task fails the job.

The manual embedding integration job also runs on Windows with the checksum-verified
Meilisearch binary. It allows REST requests to the loopback test provider and
uploads Meilisearch diagnostics. Test fixtures retain their provider until
outstanding tasks can be reconciled.

## NuGet Caching

NuGet packages are cached using:

```
key: {runner.os}-nuget-{hash of all .csproj files and Directory.Build.props}
```

Cache is shared across all jobs in the same workflow run that use the same OS.

## GGUF Model

The manually dispatched `native-embedding.yml` workflow checks out the Git LFS assets,
validates the model path from the `model_path` input or
`resources/granite-embedding-97M-multilingual-r2.gguf`, and provisions an isolated
Meilisearch process with loopback REST embedder access. It runs the `ExternalEmbedding`
category (which covers `EmbeddingIntegration`, `EndToEnd`, and `Evaluation`).
The selected tests start Lantern's LlamaPure embedding host and fail if the model is
unavailable.

Dispatch it directly or select `integration` or `all` in `embedding-validation.yml`.
See [Release Qualification](release-qualification.md) for the optional release checks.

## Artifact Collection

| Artifact name | Contents | Retention |
|---|---|---|
| `default-test-results-Windows` / `default-test-results-Linux` | TRX and coverage from all three test projects | 30 days |
| `integration-test-results` | TRX and coverage from real Meilisearch tests | 30 days |
| `browser-test-results` | TRX and coverage from Playwright browser tests | 30 days |
| `embedding-unit-component-<OS>` | TRX and coverage from embedding Unit and Component tests | 30 days |
| `embedding-integration-<OS>` | TRX, coverage, and Meilisearch logs from embedding integration | 30 days |
| `embedding-test-results` | TRX and coverage from `ExternalEmbedding` tests (manual run only) | 30 days |
| `dependency-audit` | `nuget-audit.txt` | 30 days |
| `publish-win-x64` | `Lantern.Web.exe` + `wwwroot/` | 7 days |
| `meilisearch-logs` | stdout/stderr (only on failure) | 7 days |
| `smoke-test-logs` | stdout/stderr (only on failure) | 7 days |

Secrets and full document content are never written to logs or artifacts.

## CI Security

- Workflows use `permissions: contents: read` (minimal).
- The Meilisearch master key is ephemeral, generated per run, and is not a secret (it controls only the temporary CI test instance).
- CI masks the generated master key and passes it to the dedicated test process.
- External binary checksums are verified before execution.
- No production credentials are required for CI.

### Pinning third-party actions to SHA

The current workflows use version tags (`@v4`). Before shipping a release, pin each action to an immutable commit SHA:

```yaml
# Example:
uses: actions/checkout@11bd71901bbe5b1630ceea73d27597364c9af683  # v4.2.2
```

Review the action source at that commit before pinning.

## Concurrency Controls

`ci.yml` uses:

```yaml
concurrency:
  group: ci-${{ github.ref }}
  cancel-in-progress: ${{ github.ref != 'refs/heads/main' }}
```

- Pull-request runs are cancelled when a newer push supersedes them.
- Runs on `main` are never cancelled.

## Upgrading Meilisearch

1. Download the new Windows x64 binary.
2. Compute its SHA-256: `certutil -hashfile meilisearch-windows-amd64.exe SHA256`
3. Update `MEILISEARCH_VERSION` and `MEILISEARCH_SHA256` in both workflow files.
4. Delete the old cache entry from the Actions cache UI or change the cache key.
5. Verify `MeiliSearch` .NET client compatibility and update the package version if needed.
