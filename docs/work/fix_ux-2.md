# UX-2 Verification and Corrective Implementation
## Hybrid Search Relevance Regression

### 1. Background

The previously implemented UX-2 (Hybrid Relevance Tuning) does not appear to satisfy its intended acceptance criteria.

A manual verification using a real indexed document collection has revealed that Hybrid Search continues to return irrelevant documents.

Do not assume that UX-2 is complete merely because its configuration properties, service classes, or tests exist.

Verify the actual end-to-end runtime behavior.

### 2. Reproduction

Search query:

```text
Light
```

Keyword Search returns a relevant document:

```text
CEDEC2012.pptx
Light Light Probe 背景以外のオブジェクトには Light Probe を用いる
```

Hybrid Search additionally returns the following documents:

```text
CEDEC2009_Anti-DownsizedBufferArtifacts.ppt
平行四辺形を３つ生成して中央点と合成 六角絞りの生成例...
```

```text
無題１.odt
Libre Writer。れぶれらいたー
```

```text
テスト.xls
test 無題１
```

```text
テスト.ods
[Sheet1] R1: test 無題１
```

The Writer and spreadsheet documents have no meaningful relationship to the search query.

The CEDEC2009 document requires additional relevance evaluation because its complete contents may contain related technical material.

### 3. Objectives

- Audit the previous UX-2 implementation.
- Identify missing, incomplete, or ineffective implementations.
- Determine the root cause using measured runtime evidence.
- Correct Hybrid Search relevance.
- Preserve useful semantic retrieval.
- Prevent recurrence through regression tests.

### 4. Audit the Original UX-2 Implementation

Locate the original UX-2 requirements and inspect the corresponding implementation.

Classify each requirement as:

- Implemented and verified
- Implemented but ineffective
- Partially implemented
- Not implemented
- Not applicable

Inspect the complete execution path from the search UI to the final displayed results.

Verify configuration binding, request construction, index selection, embedding generation, score filtering, document aggregation, pagination, and snippet selection.

Do not treat the existence of a configuration property as evidence that the feature is operational.

### 5. Inspect Runtime Search Requests

Capture the actual serialized requests sent to Meilisearch.

Verify:

- Search query
- Target index
- Embedder name
- Effective semanticRatio
- Effective rankingScoreThreshold
- Filters
- Limit and offset
- Ranking score options
- Searchable attributes

Compare the runtime configuration with:

- Options class defaults
- appsettings.json
- appsettings.example.json
- Initialization-generated configuration
- Environment-specific overrides

Confirm that configured values survive serialization and are actually received by Meilisearch.

Check for configuration binding failures, incorrect property names, silent fallbacks, and hardcoded values.

Do not log API keys, credentials, or authentication headers.

### 6. Implement Search Relevance Diagnostics

Provide a developer-facing diagnostic mechanism using the same search services and configuration as the production application.

Reuse the existing UX-2 evaluation tool if available.

The diagnostic mechanism must support:

- Keyword-only search
- Semantic-only search
- Hybrid search
- Semantic ratio overrides
- Ranking score threshold overrides
- Configurable result count

For each result, report:

- Rank
- Document ID
- Chunk ID
- Document title
- Source path
- Matching chunk text
- Displayed snippet
- Ranking score
- Ranking score details, when supported
- Semantic score, when available
- Lexical match information
- Document aggregation score
- Final inclusion or exclusion decision

Use separate search requests when necessary to obtain keyword and semantic scores.

Do not misrepresent the combined ranking score as cosine similarity or a calibrated relevance probability.

Diagnostics must be disabled by default and must not expose private document contents to unauthorized users.

### 7. Perform Controlled Experiments

Evaluate the query `Light` with the following semantic ratios:

- 0.0
- 0.1
- 0.2
- 0.3
- 0.5
- 0.7
- 1.0

Evaluate ranking score thresholds:

- 0.0
- 0.3
- 0.5
- 0.6
- 0.7
- 0.8
- 0.9

Record which documents are returned for each relevant combination.

Separate index-related differences from ranking-related differences. Keyword and semantic experiments must use a comparable indexed corpus.

Determine whether irrelevant results originate from:

- Meilisearch retrieval
- Embedding similarity
- Score calibration
- Application-side filtering
- Document aggregation
- Fallback behavior
- Snippet generation

Do not select thresholds based exclusively on the query `Light`.

### 8. Validate the Embedding Pipeline

Verify the configured LlamaPure embedding pipeline and IBM granite-embedding-97M-multilingual-r2 model.

Check:

- Actual model identity
- Vector dimensions
- Pooling method
- Normalization behavior
- UTF-8 handling
- Query and document preprocessing
- Input truncation
- Model-specific input requirements
- Empty or near-empty input handling
- NaN, infinity, and zero vectors
- Consistency between indexed and query-time embeddings
- Stale embeddings generated by previous configurations

Use representative related and unrelated English and Japanese texts.

Compare the GGUF-based implementation with the official IBM model implementation where practical.

Measure cosine similarity distributions for relevant and irrelevant text pairs.

Do not assume that successful embedding generation implies correct semantic retrieval.

Investigate Meilisearch embedder distribution calibration only after collecting sufficient evidence.

### 9. Investigate Document and Chunk Aggregation

Inspect the relationship between chunk-level search results and document-level presentation.

Verify that:

- Only accepted chunks contribute to document inclusion.
- Score filtering is not lost during aggregation.
- Unrelated chunks do not replace higher-ranked relevant chunks.
- The displayed snippet corresponds to a meaningful matching chunk.
- Documents without accepted chunks are not reintroduced.
- Duplicate results do not artificially inflate relevance.
- Pagination does not reintroduce rejected documents.

Do not pad the result list with irrelevant documents merely to satisfy the requested page size.

Returning fewer relevant results is preferable to returning a full page of unrelated results.

### 10. Investigate Low-Information Chunks

Evaluate the effect of chunks containing:

- Test data
- Empty text
- Short isolated words
- Spreadsheet placeholders
- Generic slide titles
- Repeated headers and footers
- Extraction artifacts

Determine whether these chunks produce disproportionately high semantic scores.

Implement evidence-based mitigation where necessary.

Do not exclude entire file formats, such as ODT, XLS, or ODS.

Do not hardcode exclusions for the filenames reported in this regression.

Do not apply a blanket minimum text-length rule that removes legitimate technical terms, identifiers, or short informative content.

### 11. Correct Hybrid Search Behavior

Apply the corrective implementation based on the measured root cause.

Possible corrective areas include:

- Configuration binding
- Search request serialization
- Ranking score filtering
- Semantic ratio defaults
- Score distribution calibration
- Embedding generation
- Chunk selection
- Document aggregation
- Low-information chunk handling

Preserve exact-match results for technical keyword queries while retaining meaningful semantic-only matches.

Do not replace Hybrid Search with Keyword Search as a workaround.

Do not require every Hybrid Search result to contain the literal query string.

Do not blindly increase rankingScoreThreshold until the reported examples disappear.

If existing embeddings must be regenerated, provide a documented and safe reindexing procedure.

### 12. Regression Evaluation Dataset

Create a deterministic evaluation corpus using synthetic documents that reproduce the reported behavior.

Include:

- Rendering documents containing Light Probe
- Rendering documents containing related lighting concepts without the exact keyword
- Unrelated Writer documents
- Unrelated spreadsheet documents
- Low-information test documents
- Japanese technical documents
- English technical documents
- Mixed Japanese and English technical documents

Evaluate representative queries, including:

```text
Light
Light Probe
Area Light
Global Illumination
ライトプローブ
間接照明
背景以外のオブジェクトの照明
```

Include queries for which no relevant documents exist.

Include short technical identifiers and natural-language queries.

Measure:

- Precision@5
- Precision@10
- Recall@10
- MRR
- nDCG@10
- False positive count
- No-match query behavior
- Search latency

Compare Keyword Search, Semantic Search, and Hybrid Search.

Record before-and-after measurements.

### 13. Automated Regression Tests

Add deterministic tests covering:

- Configuration binding
- Search request serialization
- Ranking score threshold propagation
- Semantic ratio propagation
- Score filtering
- Chunk-to-document aggregation
- Representative chunk selection
- Pagination
- Irrelevant result rejection

Use mocked or controlled search responses for deterministic application-level tests.

Add integration tests against Meilisearch where appropriate.

Keep real embedding model quality evaluations separate from deterministic unit tests if necessary.

Ensure that ordinary CI execution does not require downloading a large external model or accessing the user's private document collection.

### 14. Configuration and Documentation

Ensure that all supported UX-2 configuration options are represented in appsettings.example.json.

Document:

- Effective default values
- Supported value ranges
- Configuration precedence
- Semantic ratio behavior
- Ranking score threshold behavior
- Diagnostic procedure
- Evaluation results
- Reindexing requirements

Update both English and Japanese documentation.

Coordinate this work with the configuration completeness verification task.

### 15. Acceptance Criteria

UX-2 must not be considered complete until:

- The original UX-2 implementation has been audited.
- The root cause has been identified using runtime evidence.
- Configured search parameters are demonstrably applied.
- Relevant Light Probe documents remain among the top results for Light.
- Clearly unrelated Writer and spreadsheet documents are excluded in the reproduced regression scenario.
- Meaningful semantic-only matches remain discoverable.
- Japanese and English technical search quality is preserved.
- Keyword Search does not regress.
- Rejected results are not reintroduced during aggregation or pagination.
- Configuration and documentation are consistent.
- Automated regression tests pass.
- Before-and-after relevance measurements are provided.

### 16. Required Verification Report

Provide a report containing:

1. Original UX-2 implementation audit.
2. Root cause analysis.
3. Actual Meilisearch requests before and after correction.
4. Effective configuration values.
5. Search score measurements.
6. Embedding validation results.
7. Before-and-after search results.
8. Regression evaluation metrics.
9. Modified files.
10. Automated test results.
11. Reindexing requirements.
12. Remaining limitations.

Do not report UX-2 as complete solely because the implementation compiles or existing tests pass.

Completion requires evidence that the reported relevance regression has been corrected.
