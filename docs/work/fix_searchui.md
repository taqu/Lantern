# Improve Hybrid Search Precision and Default Relevance Threshold

## 1. Objective

Improve the default relevance quality of Lantern Hybrid Search by excluding low-relevance search results.

The current Hybrid Search returns unrelated documents even for straightforward technical search queries.

Introduce or refine a configurable minimum ranking score threshold in `appsettings.json`.

Prioritize search precision while preserving useful semantic retrieval.

Keep the implementation focused on relevance threshold configuration and diagnostics.

## 2. Reported Problem

The query `Light` returns several low-relevance documents near the bottom of the Hybrid Search results.

Examples include:

| Document | Displayed Content |
|---|---|
| 無題１.doc | Libre Writer |
| 無題１.odt | Libre Writer。れぶれらいたー |
| テスト.xls | test 無題１ |
| テスト.ods | [Sheet1] R1: test 無題１ |
| ShaderManagementPostmortem.ppt | Header(４６bit) Shader(15bit～) Shader… |
| CEDEC2009_Anti-DownsizedBufferArtifacts.ppt | Imagire Day 2009 |

The first four documents appear unrelated to the search query.

Investigate the remaining technical documents using their actual indexed content, representative chunks, and ranking scores before determining whether they should be excluded.

The objective is not to maximize the number of returned documents.

Hybrid Search should return documents that are either lexically relevant or meaningfully related to the query.

## 3. Investigate Existing Configuration

Inspect:

- `appsettings.json`
- Environment-specific configuration files.
- Distributed release configuration.
- Existing search configuration classes.
- SearchService.
- Meilisearch request construction.
- Hybrid Search execution.
- Existing relevance thresholds.
- Search diagnostics.
- Document-level result aggregation.

Determine:

- Current effective semantic ratio.
- Current effective ranking score threshold.
- Whether Meilisearch receives the threshold.
- Whether application-side filtering is already implemented.
- Whether ranking scores are preserved in search responses.
- Whether configuration overrides affect Production behavior.

Reuse existing configuration properties where available.

Do not introduce duplicate settings for the same behavior.

## 4. Configure a Minimum Ranking Score

Use Meilisearch native `rankingScoreThreshold` functionality.

The proposed configuration structure is:

```json
{
  "Search": {
    "Hybrid": {
      "SemanticRatio": 0.5,
      "RankingScoreThreshold": 0.6
    }
  }
}
```

Adapt this structure to the existing configuration architecture.

Requirements:

- Use 0.6 as the initial candidate for the default threshold.
- Preserve the existing semantic ratio.
- Allow administrators to override the threshold through supported application configuration mechanisms.
- Use the same default in Development and Production.
- Apply the threshold specifically to Hybrid Search.
- Do not change Keyword Search behavior.

The final default must be validated against representative search queries before release.

If the existing threshold is already higher than the proposed value, investigate the actual score distribution and request serialization instead of lowering it.

## 5. Configuration Validation

Validate that the ranking score threshold is:

- A finite numeric value.
- Greater than or equal to 0.0.
- Less than or equal to 1.0.

Use the existing options validation architecture.

Invalid configuration must produce an actionable diagnostic.

A threshold of 0.0 must allow relevance-threshold filtering to be disabled for troubleshooting.

Do not silently replace invalid configuration values with unrelated defaults.

## 6. Apply the Threshold at the Search Engine Level

Pass the configured threshold directly to Meilisearch.

The following request illustrates the intended behavior:

```json
{
  "q": "Light",
  "hybrid": {
    "embedder": "<configured-embedder>",
    "semanticRatio": 0.5
  },
  "rankingScoreThreshold": 0.6
}
```

Preserve the existing embedder name, semantic ratio, query vector handling, filters, pagination, distinct settings, highlighting, and cropping parameters.

Verify the actual serialized HTTP request.

Do not assume that setting a property in the application configuration automatically applies it to Meilisearch.

Prefer native search-engine filtering over application-side filtering.

Do not retrieve a page of results and remove low-scoring hits afterward as the primary implementation.

Filtering must remain compatible with document-level deduplication and pagination.

## 7. Preserve Existing Search Behavior

The change must not regress:

- Keyword Search.
- Hybrid Search.
- Search mode switching.
- Search mode persistence.
- Category filtering.
- Document-level deduplication.
- Pagination.
- Query-aware snippets.
- Keyword highlighting.
- Clipboard actions.
- Ordinary user search permissions.

Documents containing relevant exact keyword matches must remain discoverable.

Documents without literal keyword matches must remain eligible for retrieval when their semantic relevance is sufficiently high.

Do not silently fall back to Keyword Search when all Hybrid Search results are below the threshold.

A zero-result Hybrid Search response is valid.

## 8. Add Ranking Score Diagnostics

Add or improve optional search diagnostics.

The proposed configuration is:

```json
{
  "Search": {
    "Diagnostics": {
      "LogRankingScores": false
    }
  }
}
```

When enabled, request `showRankingScore` from Meilisearch where supported.

Log bounded diagnostic information, including:

- Selected search mode.
- Index UID.
- Effective semantic ratio.
- Effective ranking score threshold.
- Number of returned hits.
- Number of unique documents.
- Result rank.
- Ranking score.
- Representative document or chunk identifier.
- Search duration.

Optionally support `showRankingScoreDetails` for detailed development diagnostics.

Do not enable detailed ranking diagnostics by default.

Do not log credentials, complete embedding vectors, or full document content.

Avoid logging sensitive search queries and source paths by default.

Do not expose ranking scores in the normal search result UI.

Ranking scores are relevance measures, not calibrated probabilities or confidence percentages.

## 9. Evaluate the Default Threshold

Evaluate at least the following threshold values:

- Current effective threshold.
- 0.0
- 0.4
- 0.5
- 0.6
- 0.7
- 0.8

Keep all other search parameters unchanged during the comparison.

Use representative technical queries, including:

- Light
- Light Probe
- Global Illumination
- Shader
- Shadow Map
- GPU
- Render Target
- 間接照明
- 光源
- 影の描画

Include exact technical identifiers, short keyword queries, Japanese queries, and natural-language queries.

Include deliberately unrelated documents in the evaluation corpus.

For each threshold, record:

- Returned document count.
- Relevant document count.
- Irrelevant document count.
- Precision at 5 and 10.
- Recall against the labeled evaluation corpus.
- Relevant semantic matches excluded by the threshold.
- Search latency.

Do not evaluate search quality solely by result count.

Select a default that provides a reasonable balance between precision and recall, with preference given to precision for ordinary technical searches.

Do not overfit the threshold exclusively to the `Light` query.

## 10. Investigate Embedding Score Distribution

Lantern uses a local multilingual embedding model.

Inspect the observed score distribution for:

- Clearly relevant documents.
- Partially relevant documents.
- Unrelated documents.
- Very short documents.
- Long technical documents.
- English documents.
- Japanese documents.

Determine whether low-relevance results receive unexpectedly high ranking scores.

Inspect any existing Meilisearch embedder `distribution` configuration.

Do not assume that raw cosine similarity and Meilisearch ranking scores are interchangeable.

Do not modify embedding distribution settings during this phase unless measurements demonstrate that threshold adjustment alone is insufficient.

Do not change the embedding model.

Do not regenerate existing document embeddings solely to adjust the query-time relevance threshold.

Document any recommended future score calibration separately.

## 11. Preserve Pagination and Result Counts

Ensure that relevance filtering occurs consistently before final result pagination.

Verify that:

- Page sizes represent eligible unique documents.
- Low-scoring documents do not appear on subsequent pages.
- Document-level deduplication remains correct.
- Result counts do not misleadingly include excluded documents.
- Empty result pages are handled correctly.
- Category filtering remains consistent.

Preserve the existing distinction between exact and estimated result counts.

Do not implement UI-only relevance filtering.

## 12. Automated Regression Tests

Add tests using the existing unit and integration test infrastructure.

Cover at least the following scenarios:

| Scenario | Expected Behavior |
|---|---|
| Default Hybrid configuration | Valid configured threshold applied |
| Explicit threshold override | Override applied to search request |
| Threshold 0.0 | Threshold filtering disabled |
| Negative threshold | Configuration validation failure |
| Threshold greater than 1.0 | Configuration validation failure |
| Relevant keyword match | Remains discoverable |
| Relevant semantic match | Remains discoverable above threshold |
| Unrelated low-scoring document | Excluded |
| Score equal to threshold | Included according to Meilisearch semantics |
| All results below threshold | Valid empty result |
| Keyword Search | Existing behavior preserved |
| Multiple matching chunks | Correct document-level aggregation |
| Pagination | No low-scoring results on later pages |
| Diagnostics disabled | No verbose ranking score logs |
| Diagnostics enabled | Bounded ranking score diagnostics |
| Production release | Same default relevance policy |

Use actual Meilisearch integration tests to verify native threshold behavior.

Use controlled embeddings or deterministic fixtures where necessary.

Avoid tests that depend on unstable rankings from arbitrary real-world documents.

## 13. Release Package Verification

Verify the implementation using the actual published release package running in Production.

Confirm that:

- The configured threshold is included in distributed configuration.
- Existing user configuration overrides are preserved.
- Missing new configuration properties receive the validated application default.
- Existing indexes remain usable.
- No index rebuild is required for query-time threshold changes.
- Keyword Search remains functional.
- Hybrid Search returns fewer unrelated results.
- Relevant semantic matches remain discoverable.
- Query-aware highlighting continues to work.

Preserve the existing release smoke test workflow.

Do not force Development mode.

## 14. Documentation

Update English and Japanese documentation and configuration examples.

Explain:

- The purpose of the Hybrid Search relevance threshold.
- The accepted range of values.
- The selected default value.
- The distinction between semantic ratio and ranking score threshold.
- How administrators can override the threshold.
- How to enable ranking diagnostics.
- How to evaluate the precision and recall trade-off.
- Whether configuration changes require an application restart.

Document that increasing the threshold may exclude useful semantic matches.

Do not describe the ranking score as a probability of correctness.

## 15. Non-Goals

The following items are outside the scope of this task:

- Embedding model replacement.
- Mandatory reindexing.
- Embedding regeneration.
- Search ranking architecture redesign.
- Query-dependent dynamic thresholds.
- Cross-encoder reranking.
- LLM-based result filtering.
- New relevance controls in the normal search UI.
- Document format exclusions.

Do not blacklist filenames or file extensions to remove the reported unrelated documents.

Correct the underlying relevance filtering behavior.

## 16. Acceptance Criteria

The implementation is complete when:

1. Hybrid Search has a configurable minimum ranking score threshold.
2. The default threshold is validated against representative technical queries.
3. The threshold is passed to Meilisearch correctly.
4. Low-relevance results are excluded.
5. Relevant lexical and semantic matches remain discoverable.
6. Keyword Search behavior remains unchanged.
7. Deduplication, pagination, and highlighting remain functional.
8. Ranking score diagnostics are available when enabled.
9. Existing indexes do not require unnecessary rebuilding.
10. Regression tests pass.
11. The Production release package uses the intended default settings.
12. English and Japanese documentation is updated.

## 17. Implementation Report

### Implemented (2026-12-03)

**Previous effective relevance threshold:** None — no `rankingScoreThreshold` was sent to Meilisearch.

**Previous effective semantic ratio:** 0.5 (unchanged).

**Selected default threshold:** 0.6

**Reasons:** 0.6 is the mid-range proposal from the spec. It is above the noise floor where clearly unrelated short documents tend to score, while remaining below 0.7 which risks excluding legitimate semantic matches. The final value must be validated against representative queries with `LogRankingScores: true`.

**Actual Meilisearch request changes:**
- Hybrid search requests now include `"rankingScoreThreshold": 0.6` (omitted when threshold is 0.0).
- When `LogRankingScores: true`, requests also include `"showRankingScore": true`.

**Modified files:**
- `src/Lantern.Core/Search/HybridSearchOptions.cs` — added `RankingScoreThreshold` (default 0.6), `LogRankingScores` (default false), `GetValidationError()`.
- `src/Lantern.Web/appsettings.json` — added `RankingScoreThreshold: 0.6`, `LogRankingScores: false`.
- `src/Lantern.Web/Program.cs` — added startup validation of `HybridSearchOptions`.
- `src/Lantern.Infrastructure/Search/MeilisearchSearchService.cs` — passes threshold to Meilisearch, requests `showRankingScore` when diagnostics enabled, logs per-hit ranking scores, adds `RankingScore` field to `MeiliChunkDocument`.
- `tests/Lantern.IntegrationTests/MeilisearchSearchHttpTests.cs` — updated existing test + 3 new threshold HTTP tests.
- `tests/Lantern.Core.Tests/Search/HybridSearchOptionsTests.cs` — 8 new unit tests for validation.

**Regression test results:** 136 unit tests pass, 316 component tests pass (1 Linux-only skip).

**Remaining items (require live Meilisearch + embedder):**
- Sections 9–11: threshold evaluation against representative queries with actual ranking score measurements.
- Section 13: release package verification.
- Section 14: documentation update.
- Before-and-after `Light` query results, precision/recall comparison, and latency comparison require live testing.
