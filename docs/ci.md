# CI Infrastructure

This document describes the GitHub Actions CI configuration for Lantern.

## Workflows

| Workflow | Trigger | Tests |
|---|---|---|
| `ci.yml` | Branch pushes, PRs to `main`, and manual runs | Unit/Component (Windows + Linux), Meilisearch integration, Browser |
| `browser-tests.yml` | Called from `ci.yml` and `release.yml` | Playwright Browser tests on Linux with Meilisearch Docker service |
| `meilisearch-integration.yml` | Called from `ci.yml` and `release.yml` | Meilisearch integration tests on Linux |
| `release.yml` | Version tags or manual runs | Unit/Component, Meilisearch, Browser, then packaging and smoke tests |
| `native-embedding.yml` | Manual dispatch only | `ExternalEmbedding` tests (real Granite GGUF + LlamaPure). Not a release dependency. |

The standard CI and release workflows do not require the external embedding runtime or
the Granite GGUF model. All `ExternalEmbedding` tests are excluded from standard runs.

The `unit-tests` matrix runs on `windows-latest` and `ubuntu-latest`.
It restores and builds the solution, fetches only the document fixtures from
Git LFS, and runs xUnit categories `Unit` and `Component`.
Publish validation runs after the matrix and smoke-tests the published
application with synthetic cached role keys and an offline search endpoint.
The format and dependency-audit jobs run independently after the build.

The .NET SDK in `global.json` specifies `10.0.100` with
`rollForward: latestFeature`. See [Testing](testing.md) for local commands
and category prerequisites.

## Meilisearch Setup

Integration tests run against a real Meilisearch Community Edition process. Docker is not required.

### Binary

| Property | Value |
|---|---|
| Version | 1.57.0 |
| Source | Official GitHub release (`meilisearch/meilisearch`) |
| File | `meilisearch-windows-amd64.exe` |
| SHA-256 | `032CD009E73A16FF77BBBF1FC911A03D6F8672F57E02D8A43310C63732BF6888` |
| Cache key | `meilisearch-windows-amd64-{version}` |

The binary is cached in GitHub Actions by version. A cache miss downloads from the official release URL and verifies the SHA-256 before proceeding. A checksum mismatch fails the job.

### Lifecycle in CI

1. Download and verify binary (or restore from cache).
2. Generate an ephemeral master key (random 48-character alphanumeric string, not a secret).
3. Create an isolated temporary data directory under `$RUNNER_TEMP`.
4. Start the process bound to `127.0.0.1:17700 --no-analytics`.
5. Poll `/health` up to 60 seconds. Fail if Meilisearch does not become ready.
6. Export `MEILI_MASTER_KEY` and `MEILI_HOST` for the test runner.
7. Run tests.
8. Stop and clean up the process and data directory (runs even on failure).

Meilisearch stdout and stderr are captured to `$RUNNER_TEMP/meili-out.log` and `meili-err.log`. On failure these are uploaded as artifacts.

### Failure Policy

The dedicated job runs `--filter "Category=Integration"`. An unreachable
instance, missing test key, or failed Meilisearch task fails verification.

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

This workflow is not called from `ci.yml` or `release.yml`. Trigger it manually in an
environment where the GGUF model is available. See `docs/release-qualification.md` for
when to run it before tagging a release.

## Artifact Collection

| Artifact name | Contents | Retention |
|---|---|---|
| `default-test-results-Windows` / `default-test-results-Linux` | TRX and coverage from all three test projects | 30 days |
| `integration-test-results` | TRX and coverage from real Meilisearch tests | 30 days |
| `browser-test-results` | TRX and coverage from Playwright browser tests | 30 days |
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
