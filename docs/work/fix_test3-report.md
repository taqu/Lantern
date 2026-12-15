# Embedding test isolation verification

## Workflow audit

| Entry point | Previous selection | Current selection |
|---|---|---|
| Windows and Linux Unit and Component in `ci.yml`, Windows qualification in `release.yml`, and optional local tests in `Build-Release.ps1` | `Category=Unit\|Category=Component` | `(Category=Unit\|Category=Component)&Category!=Embedding&Category!=HybridIndexing` |
| Shared Linux `meilisearch-integration.yml` called by CI and release | `Category=MeilisearchIntegration` | `Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing` |
| Standalone `browser-tests.yml` | Browser and visual selectors excluded `ExternalEmbedding` | Existing selectors also exclude `Embedding` and `HybridIndexing` |
| Plain `dotnet test` via `tests/default.runsettings` | `Category=Unit\|Category=Component` | Same filter as the standard Unit and Component gate |
| `native-embedding.yml` | `Category=ExternalEmbedding` | Same selector, with a new caller in the manually dispatched embedding workflow |

The shared standard script selects the three test projects that contain standard tests. It
preserves TRX output, coverage collection in CI, and failure propagation. CI still builds
the full solution. Release qualification uses the script from the workflow revision and
tests the tagged source. Neither mandatory workflow calls a native or dedicated embedding
job. The audit found five existing workflows, four xUnit projects, one test support
project, and no composite action that invokes tests.

Windows packaging skips its duplicate .NET test invocation after qualification. Linux
packaging has no .NET test invocation. Both retain the Python validator tests, runtime
publishing, archive and configuration validation, recovery and Production smoke tests,
and artifact publication. Optional model-enabled smoke scenarios are available through
the existing local script arguments. The mandatory smoke job supplies no model or test
project argument.

`embedding-validation.yml` runs only on manual dispatch. It runs the embedding Unit and
Component selection without external services, and uses isolated Meilisearch 1.57.0 for
integration on Windows and Linux. The fake REST provider belongs to the hybrid crawl
fixture. The real-model cases reuse the existing Windows native workflow. Each job has
a deadline and uploads its own results and diagnostics.

## Added classifications

`Embedding` marks tests that exercise embedder setup, embedding contracts or inference,
or embedding-dependent search and indexing. `HybridIndexing` marks tests that exercise
hybrid indexing readiness, vectors, or crawl recovery. The new traits are additive.
Ordinary keyword search, extraction, chunking, storage, and generic task tracking retain
their existing classifications.

| Class | Added traits | Scope |
|---|---|---|
| `EmbeddingOptionsTests`, `EmbeddingServerTests`, `InferenceTests` | Embedding | All |
| `HybridSearchOptionsTests` | Embedding | `DefaultDistribution_IsNull`, `GetValidationError_NullDistribution_ReturnsNull`, `GetValidationError_ValidDistribution_ReturnsNull`, `GetValidationError_InvalidDistributionMean_ReturnsError`, `GetValidationError_InvalidDistributionSigma_ReturnsError` |
| `EmbedderConfigurationHttpTests` | Embedding | Both distribution tests |
| `HybridFileCrawlTests` | Embedding, HybridIndexing | All |
| `FileCrawlerIntegrationTests` | Embedding, HybridIndexing | `ModelReadinessDoesNotTurnDiscoveredDocumentsIntoSkips`, `StoredChunkVectorsMustMatchTheConfiguredEmbedderAndDimensions`, `SharedSearchProbeDoesNotStrandSeventeenDocumentsAfterTwoSucceed` |
| `HybridSearchIntegrationTests` | Embedding | `SearchChunksPageAsync_HybridMode_EmbedderNotConfigured_ThrowsSearchException` |
| `HybridSearchIntegrationTests` | Embedding, HybridIndexing | `SearchChunksPageAsync_HybridMode_JapaneseQuery_ReturnsResults`, `SearchChunksPageAsync_HybridMode_WithEmbedder_ReturnsPopulatedHits`, `SearchChunksPageAsync_HybridMode_EmptyResults_HitsIsEmptyNotNull`, `HybridPagesContainRankedDocumentsAndStopAtTheEngineLimit` |
| `MeilisearchSearchHttpTests` | Embedding | `HybridRequestSendsScopedKeyAndMapsSearchHits`, `HybridRequest_ExplicitThreshold_SendsConfiguredValue`, `HybridRequest_ThresholdZero_OmitsThresholdFromRequest`, `HybridRequest_LogRankingScoresEnabled_SendsShowRankingScore`, `HybridRequest_AlwaysSendsShowRankingScore`, `HybridRequest_AppSideFiltering_ExcludesChunksBelowThreshold`, `HybridRequest_AppSideFiltering_IncludesChunksAtExactThreshold`, `HybridRequest_AppSideFiltering_PassesChunksWithNoScore`, `InvalidResponseSurfacesSearchError` |
| `MatchingPassageServiceTests` | Embedding | `HybridReusesTheOriginalThresholdAndEmbedsTheQueryOncePerContext`, `ConfiguredPassageThresholdCanOnlyBeStricter`, `HybridPolicyKeepsLiteralMatchesAndStrongSemanticPassagesOnly` |
| `PassageSearchIntegrationTests` | Embedding, HybridIndexing | `HybridPassagesUseTheContextVector` |
| `MultilingualSearchIntegrationTests` | Embedding, HybridIndexing | `ChunkKeywordSearchDeduplicatesAndPaginatesWithMissingVectors` |
| `NativeEmbeddingTests` | Embedding, HybridIndexing | `GraniteProducesStoredVectorsAndSemanticHits` |
| `DocumentPreviewBrowserTests` | Embedding, HybridIndexing | `HybridProductionCrawlerFilesOpenPreviews`, `HybridSearchResultsOpenAuthorizedPreviews` |
| `PassageEmbeddingIntegrationTests`, `PassageRelevanceEvaluation` | Embedding, HybridIndexing | All |

## Reported exception

Both original `EmbedderConfigurationHttpTests` cases reproduced the
`NullReferenceException` before the fixture update. The mock handled only
`GET /tasks/{uid}` and returned an empty object for the monitor's
`GET /tasks?uids=…` request. This left the SDK's `Results` collection null. The
fixture now verifies the UID filter and returns a paginated task list. Both tests
passed on Windows and Linux with their original distribution request assertions.
[Meilisearch List tasks API](https://www.meilisearch.com/docs/reference/api/async-task-management/list-tasks)

## Verification

The checks below ran locally on Windows and Debian WSL using .NET 10 and
isolated Meilisearch 1.57.0. No hosted GitHub job was dispatched.

| Selection | Windows | Linux |
|---|---|---|
| Standard Unit and Component | 1,401 passed, 5 platform skips | 1,396 passed, 10 platform skips |
| Standard Meilisearch Integration | 54 passed | 54 passed |
| Embedding Unit and Component | 64 passed | 64 passed |
| Embedding Meilisearch Integration | 10 passed | 10 passed |
| Real-model `ExternalEmbedding` | 11 passed, 1 failed | Windows native job only |

Linux's desktop helper suite passed all 234 cases on retry after an initial TLS
timeout. The Windows Unit and Component gate passed with access to the Windows
DPAPI user profile. The local Linux gate used the same project selection and
filter via the .NET CLI. TRX comparison confirmed no overlap between standard
and embedding selections. The combined embedding filter discovered 86 cases
across 59 methods. Test filters and artifact paths were checked against the
workflow YAML and the documented commands.

The Windows release qualification command passed 1,401 cases with five platform
skips. All 34 Python startup and package validator tests passed. The Windows
and Linux x64 packages passed the release validator, including archive checksums,
configuration, and required operational scripts. Both archives contain
`Lantern.Embedding.dll`, `LlamaPure.dll`, and the platform's llama and ggml
libraries. Linux also includes the versioned native libraries. The CI package
policy continues to supply the optional GGUF model separately. The extracted
Windows and Linux packages both passed the Production and backup/recovery smoke tests.

The real-model case `NativeEmbeddingTests.GraniteProducesStoredVectorsAndSemanticHits`
reported zero newly indexed files where the crawler scenario expected two.
The serial rerun reproduced the same failure at the `crawl.IndexedFiles`
assertion. The hybrid crawl and deterministic vector regressions passed their
dedicated selection on both platforms.

## Files

- Added `.github/workflows/embedding-validation.yml`, `scripts/Test-Standard.ps1`, and this report.
- Updated `.github/workflows/ci.yml`, `release.yml`, `meilisearch-integration.yml`, and `browser-tests.yml`.
- Updated `scripts/Build-Release.ps1` and `tests/default.runsettings`.
- Updated the test files named by class above. The exception fix is in `EmbedderConfigurationHttpTests.cs`.
- Updated [Testing](../testing.md), [テストの実行](../testing.ja.md), [Development](../development.md), [CI Infrastructure](../ci.md), and [Release Qualification](../release-qualification.md).
- This task removed no files.
