# Lantern UX-2.1 — Embedding Validation and Hybrid Relevance Calibration

## 1. Objective

Investigate and correct excessive irrelevant results in Lantern Hybrid Search.

Previous relevance threshold improvements have not sufficiently resolved the issue.

The objective is to improve search precision while preserving useful multilingual semantic retrieval.

Do not treat this issue exclusively as a threshold configuration problem.

Validate embedding correctness, search request construction, indexed content, representative chunk selection, and semantic score calibration before selecting the final solution.

## 2. Reported Problem

The query `Light` currently returns 19 document-level results.

Several highly relevant passages are returned:

- 間接光の概要
- 光源から一度以上物体に反射して届く光
- 大きな光源 小さな光源
- Additional point light shader code
- Wavelet Relighting

These results demonstrate potentially useful multilingual semantic retrieval.

However, the same search also returns apparently unrelated passages:

- 最後に 御清聴ありがとうございました
- 動画:
- デモ デモ 2
- Libre Writer
- Libre Writer。れぶれらいたー
- test 無題１
- [Sheet1] R1: test 無題１
- Imagire Day 2009

Several clearly unrelated passages appear before potentially relevant technical passages.

Increasing a global relevance threshold alone may therefore be insufficient.

Determine whether these passages are actually responsible for retrieval or whether the wrong representative chunks are being displayed.

## 3. Design Principles

- Prioritize precision for technical document search.
- Preserve multilingual semantic retrieval.
- Preserve exact keyword matching.
- Validate embedding correctness before tuning thresholds.
- Measure relevance instead of relying on assumptions.
- Do not hardcode query-specific exclusions.
- Do not blacklist reported filenames.
- Preserve document-level result semantics.
- Preserve the existing Lantern architecture wherever possible.
- Keep runtime dependencies local and lightweight.

## 4. Inspect the Existing Implementation

Inspect:

- SearchService.
- Hybrid Search request construction.
- Meilisearch indexing configuration.
- Effective application configuration.
- Hybrid ranking score threshold.
- Semantic ratio.
- Embedder configuration.
- LlamaPure integration.
- Embedding Server.
- GGUF model loading.
- Embedding context initialization.
- Tokenization.
- Pooling.
- Vector normalization.
- Chunk construction.
- Embedding input construction.
- Document-level deduplication.
- Representative chunk selection.
- Query-aware snippets.
- Source location metadata.

Identify all differences between the intended architecture and actual runtime behavior.

Do not assume that existing settings are correctly applied merely because they appear in appsettings.json.

## 5. Verify Effective Search Requests

Capture sanitized diagnostic representations of actual requests sent to Meilisearch.

Inspect:

- q
- hybrid
- embedder
- semanticRatio
- vector
- rankingScoreThreshold
- filter
- attributesToSearchOn
- distinct
- pagination parameters
- showRankingScore
- showRankingScoreDetails

Confirm that the configured ranking score threshold is serialized correctly.

Verify that:

- Production configuration does not override the intended threshold unexpectedly.
- The correct embedder is selected.
- Query vectors are generated using the intended model.
- No fallback request silently omits the threshold.
- Keyword and Hybrid modes use the intended document population.
- Search retries preserve relevance filtering.

Inspect the currently bundled Meilisearch version and .NET client implementation.

Do not expose credentials or complete embedding vectors in ordinary logs.

## 6. Isolate Keyword and Semantic Retrieval

Execute controlled searches using the same index, query, filters, and document population.

Evaluate:

| Test | Semantic Ratio | Ranking Threshold |
|---|---:|---:|
| Keyword baseline | 0.0 | 0.0 |
| Keyword-oriented Hybrid | 0.3 | 0.0 |
| Balanced Hybrid | 0.5 | 0.0 |
| Semantic-only baseline | 1.0 | 0.0 |
| Current Production configuration | Existing value | Existing value |

Enable ranking score diagnostics.

For each search, record:

- Ranked document identifiers.
- Ranked chunk identifiers.
- Representative passages.
- Ranking scores.
- Ranking score details.
- Raw hit counts.
- Unique document counts.
- Search duration.

Repeat the evaluation with distinct processing disabled in an isolated diagnostic environment where supported.

Do not change Production index settings solely to collect diagnostics.

Determine whether irrelevant results originate from:

1. Lexical retrieval.
2. Semantic retrieval.
3. Hybrid score combination.
4. Document-level aggregation.
5. Incorrect representative passage selection.
6. Missing or ineffective relevance thresholds.

## 7. Validate the Embedding Model

Lantern is expected to use the following model:

```text
granite-embedding-97m-multilingual-r2
```

Expected model characteristics:

- ModernBERT encoder architecture.
- 384-dimensional output embeddings.
- CLS pooling.
- Multilingual retrieval support.
- Programming code retrieval support.

Verify the actual loaded GGUF model and model metadata.

Record:

- Model identifier.
- Model revision.
- GGUF quantization type.
- Model file hash.
- Architecture.
- Tokenizer configuration.
- Embedding dimensions.
- Context length.
- Pooling configuration.
- Normalization configuration.
- LlamaPure version.
- llama.cpp version.

Do not assume the loaded model matches the configured filename.

Reference:

https://huggingface.co/ibm-granite/granite-embedding-97m-multilingual-r2

## 8. Verify Pooling and Embedding Inference

Inspect whether LlamaPure correctly supports the model's expected CLS pooling behavior.

Verify:

- Model-defined pooling configuration.
- Explicit pooling overrides.
- Encoder execution path.
- Tokenizer behavior.
- Special token handling.
- CLS token placement.
- Attention masks.
- Truncation behavior.
- Batch construction.
- Output-token selection.
- Embedding extraction.
- Embedding normalization.

The following historical runtime warnings must also be investigated:

```text
decode: cannot decode batches with this context
(calling encode() instead)

init: embeddings required but some input tokens
were not marked as outputs -> overriding
```

Determine whether these warnings indicate incorrect execution or harmless internal fallback behavior.

Do not modify inference code solely to suppress warnings.

Verify that the final embeddings correspond to the expected model output.

## 9. Reference Embedding Comparison

Create a development-only embedding validation utility.

Use the official IBM model through Sentence Transformers as a reference implementation.

The utility must compare:

- Official reference embeddings.
- LlamaPure GGUF embeddings.
- Embedding Server HTTP responses.

Use identical input strings and compatible preprocessing.

Do not add Sentence Transformers or Python as a required Lantern runtime dependency.

The reference utility may be implemented under the existing development scripts or tools directory.

Test:

- Embedding dimensions.
- Finite values.
- Vector norms.
- Empty or invalid vectors.
- Deterministic repeated inference.
- Query-to-passage cosine similarity.
- Similarity ranking.
- Batched versus individual inference.
- English retrieval.
- Japanese retrieval.
- Cross-language retrieval.
- Technical identifiers.

Allow reasonable differences caused by model quantization.

Do not require exact floating-point equality.

Establish and document comparison tolerances based on measured behavior.

## 10. Embedding Evaluation Corpus

Create a deterministic evaluation corpus containing positive, negative, and ambiguous passages.

For the query `Light`, include the following.

### Relevant Passages

```text
Light Probe
Directional Light
Point Light
Indirect illumination
間接光の概要
光源から一度以上物体に反射して届く光
大きな光源 小さな光源
Wavelet Relighting
```

### Potentially Related Passages

```text
望遠 広角
球面収差の補正
レンズのF値
口径食の大きさと動き
Shader Management
```

### Irrelevant Passages

```text
最後に 御清聴ありがとうございました
動画:
デモ デモ 2
Libre Writer
Libre Writer。れぶれらいたー
test 無題１
[Sheet1] R1: test 無題１
Imagire Day 2009
Collision detection and rigid body simulation
```

Evaluate additional queries:

- Light Probe
- Shader
- Shadow Map
- Global Illumination
- GPU
- Render Target
- BRDF
- 間接照明
- 光源
- 影の描画
- 動的オブジェクトの間接照明
- Natural-language technical questions

Assign relevance labels before comparing configurations.

Distinguish passage-level relevance from document-level relevance.

Do not classify an entire technical document as irrelevant solely because one displayed passage is irrelevant.

## 11. Verify Representative Chunk Selection

Investigate whether the displayed snippet corresponds to the actual ranked Meilisearch hit.

For each reported problematic result, identify:

- Canonical document identifier.
- Returned chunk identifier.
- Representative chunk identifier.
- Raw indexed chunk content.
- Embedding input text.
- Ranking score.
- Source location metadata.
- Displayed snippet.

Verify that these values refer to the same retrieved record.

For example, if a document contains a highly relevant lighting passage but the UI displays its final thank-you slide, the issue may be incorrect representative chunk selection rather than incorrect semantic retrieval.

Preserve the representative hit selected by the established document-level ranking strategy.

Do not replace a relevant matching chunk with an unrelated document preview.

Maintain the UX-1 query-aware snippet behavior.

## 12. Verify Embedding Input Construction

Inspect the exact text used to generate stored document embeddings.

Determine whether the following fields are included:

- Chunk body.
- Section heading.
- Slide title.
- Document title.
- Filename.
- Absolute filesystem path.
- Directory path.
- Category.
- File extension.
- Page number.
- Modification timestamp.
- Other metadata.

Evaluate whether unrelated metadata introduces semantic noise.

Prefer meaningful source content.

As an initial policy:

- Include actual chunk content.
- Include meaningful local headings where appropriate.
- Evaluate document title inclusion.
- Exclude absolute filesystem paths from embedding input.
- Exclude directory paths from embedding input.
- Exclude administrative metadata.
- Exclude timestamps and file extensions unless explicitly justified.

Preserve metadata for keyword search, filtering, sorting, and presentation.

Do not remove useful metadata from the indexed document merely because it should not participate in semantic embedding generation.

If Lantern uses externally generated vectors, inspect the actual application-side embedding input construction rather than assuming Meilisearch documentTemplate controls it.

Measure relevance before changing the embedding input format.

## 13. Investigate Low-Information Chunks

Evaluate chunks containing:

- Empty headings.
- Closing remarks.
- Presentation acknowledgements.
- Video placeholders.
- Demo placeholders.
- Repeated boilerplate.
- Other low-information text.

Determine whether they introduce disproportionate semantic noise.

Do not implement a simple minimum character count as the only exclusion rule.

Short technical terms can be highly relevant:

```text
BRDF
LTC
Light Probe
SV_Position
光源
```

Preserve meaningful short passages.

If low-information chunk filtering is necessary:

- Prefer content-based criteria.
- Preserve canonical document metadata.
- Preserve keyword discoverability.
- Preserve source location metadata.
- Avoid language-specific behavior that removes valid Japanese content.
- Verify compatibility with the bundled Meilisearch version.
- Evaluate how documents without semantic vectors participate in Hybrid Search.

Do not introduce broad indexing changes until embedding correctness has been verified.

Report any required migration separately.

## 14. Analyze Semantic Score Distribution

Collect empirical score distributions for:

- Highly relevant passages.
- Partially relevant passages.
- Irrelevant passages.
- English passages.
- Japanese passages.
- Cross-language matches.
- Short technical terms.
- Low-information chunks.
- Long technical passages.

Record both:

- Raw cosine similarities calculated directly from embeddings.
- Meilisearch ranking scores.

Do not assume that these scores are interchangeable.

Generate diagnostic CSV or JSON reports using the existing development tooling.

Include descriptive statistics and score quantiles.

Determine whether unrelated passages receive systematically high semantic scores.

Identify whether the problem is:

1. Poor ranking separation.
2. Poor absolute score calibration.
3. Incorrect embeddings.
4. Incorrect indexed content.
5. Incorrect search request configuration.

## 15. Evaluate Meilisearch Distribution Calibration

Inspect the current embedder distribution configuration.

Meilisearch supports distribution-based calibration of semantic ranking scores.

Evaluate the supported configuration for the bundled version.

Conceptually:

```json
{
  "distribution": {
    "mean": 0.7,
    "sigma": 0.2
  }
}
```

The example values are illustrative only.

Do not hardcode these values as Granite-specific defaults.

Derive candidate configuration values from measured retrieval behavior.

Evaluate the effect on:

- Semantic score distribution.
- Hybrid result ordering.
- Relative lexical and semantic relevance.
- Ranking score threshold behavior.
- Relevant multilingual matches.
- Irrelevant result exclusion.

Verify whether changing distribution settings triggers any indexing tasks or embedding regeneration in the bundled Meilisearch version.

Avoid unnecessary reindexing.

Do not use distribution calibration to hide incorrect embedding generation.

Reference:

https://www.meilisearch.com/blog/fixing-hybrid-search

## 16. Relevance Threshold Calibration

After verifying embedding correctness, evaluate the minimum relevance threshold.

Test:

```text
0.0
0.4
0.5
0.6
0.65
0.7
0.75
0.8
0.85
0.9
```

Keep other search parameters unchanged during each threshold comparison.

Measure:

- Precision at 5.
- Precision at 10.
- Recall against the labeled evaluation corpus.
- Mean Reciprocal Rank.
- nDCG at 10.
- Number of irrelevant results.
- Number of excluded relevant results.
- Search latency.

Select a validated default rather than relying on an arbitrary higher threshold.

A threshold that removes irrelevant documents but also removes important multilingual matches is not necessarily an improvement.

Preserve the ability to configure the threshold through appsettings.json.

Do not modify Keyword Search thresholds as an unintended side effect.

## 17. Semantic Ratio Evaluation

After threshold and embedding calibration, evaluate whether the existing semantic ratio is appropriate for Lantern's technical document search use case.

Compare:

```text
0.2
0.3
0.4
0.5
0.7
1.0
```

Evaluate short technical queries separately from longer natural-language queries.

For short queries, prioritize exact technical matches while preserving useful multilingual semantic matches.

For natural-language queries, preserve the benefits of semantic retrieval.

Do not introduce query-dependent dynamic semantic ratios until the benefits are demonstrated through measurements.

If a fixed semantic ratio is sufficient, prefer the simpler implementation.

Do not convert Hybrid Search into Keyword Search as a workaround.

## 18. Application Configuration

Reuse the existing search configuration architecture.

The conceptual structure is:

```json
{
  "Search": {
    "Hybrid": {
      "SemanticRatio": 0.5,
      "RankingScoreThreshold": 0.6
    },
    "Diagnostics": {
      "LogRankingScores": false
    }
  }
}
```

These values are existing evaluation candidates, not mandatory final values.

If embedder distribution configuration is introduced, integrate it with the existing embedder configuration model.

Requirements:

- Validate all numeric settings.
- Preserve explicit administrator overrides.
- Apply consistent defaults in Development and Production.
- Include relevant settings in distributed configuration.
- Document the selected default values and their measurement basis.
- Document whether configuration changes require a restart or indexing task.

Do not introduce redundant settings.

## 19. Embedding Compatibility and Migration

If embedding generation is found to be incorrect, determine whether stored document embeddings must be regenerated.

Potential incompatibility sources include:

- Incorrect pooling.
- Incorrect tokenizer.
- Incorrect model revision.
- Incorrect normalization.
- Incorrect embedding input construction.
- Mixed model versions.

Do not mix incompatible document and query embeddings.

Where necessary, introduce or reuse an embedding compatibility fingerprint containing relevant generation parameters.

Provide a controlled migration or administrative re-embedding workflow.

Do not automatically delete existing production indexes.

Preserve:

- Canonical document identifiers.
- Extracted document content.
- Crawler definitions.
- Source metadata.
- Keyword Search availability wherever possible.

If no embedding generation changes are required, avoid regenerating stored vectors.

## 20. Preserve Existing UX Features

Do not regress:

- Query-aware snippets.
- Keyword highlighting.
- Representative semantic passages.
- Source location metadata.
- Document-level deduplication.
- Document Access API.
- Copy Path.
- Copy Dir.
- Copy URL.
- Search mode selection.
- Category filtering.
- Pagination.
- Lantern branding.
- Light, Dark, and System themes.
- English and Japanese localization.

Do not display artificial semantic highlights or fabricated relevance explanations.

Do not expose ranking scores in the ordinary search interface.

## 21. Performance Requirements

Preserve Lantern's local and low-latency search architecture.

Avoid introducing:

- Runtime LLM-based relevance evaluation.
- External AI services.
- Mandatory cross-encoder reranking.
- Additional embedding models.
- One additional search request per displayed result.
- Unbounded candidate retrieval.
- Unnecessary embedding regeneration.

Measure search latency before and after the implementation.

Keep diagnostic evaluations separate from normal search execution.

Do not enable verbose ranking diagnostics by default.

## 22. Automated Regression Tests

Add regression coverage for:

### Embedding Correctness

- Expected embedding dimensions.
- Finite embedding values.
- Valid vector norms.
- Correct pooling configuration.
- Deterministic repeated inference.
- Batch consistency.
- English semantic retrieval.
- Japanese semantic retrieval.
- Cross-language retrieval.

### Search Request Construction

- Effective semantic ratio.
- Effective ranking score threshold.
- Correct embedder selection.
- Production configuration.
- Threshold preservation during retries.

### Search Relevance

- Exact technical keyword matches.
- Related Japanese passages for English queries.
- Related English passages for Japanese queries.
- Exclusion of controlled irrelevant passages.
- Meaningful short technical terms.
- Low-information passages.
- Zero-result searches.

### Result Presentation

- Correct representative chunk.
- Correct source location.
- Correct query-aware snippet.
- No duplicate source documents.
- Consistent pagination.

Use deterministic fixtures for CI.

Do not require downloading a large reference model during every ordinary unit test execution.

Keep the official model comparison as an explicit development validation or appropriately configured integration test.

## 23. Production Release Verification

Verify the actual published Lantern release package.

Run in Production without forcing Development mode.

Confirm:

1. The configured model is loaded correctly.
2. Query and document embeddings are compatible.
3. The selected relevance threshold is applied.
4. Relevant English and Japanese documents remain discoverable.
5. Controlled irrelevant documents are excluded.
6. Representative passages correspond to actual retrieval results.
7. Keyword Search remains unchanged.
8. Hybrid Search remains functional.
9. Existing UX features remain functional.
10. Search performance remains acceptable.

Preserve existing Windows and Linux release smoke tests.

Do not weaken release validation.

## 24. Documentation

Update English and Japanese documentation.

Explain:

- Hybrid relevance configuration.
- Ranking score thresholds.
- Semantic ratio.
- Embedder distribution calibration.
- Embedding compatibility.
- Ranking diagnostics.
- Relevance evaluation tooling.
- Embedding migration requirements, if applicable.
- Known limitations of short semantic queries.

Clearly distinguish raw cosine similarity from Meilisearch ranking scores.

Document the empirical basis for selected defaults.

## 25. Non-Goals

The following items are outside the scope of this phase:

- Replacing Granite Embedding without evidence of model limitations.
- Introducing an LLM-based reranker.
- Adding mandatory cross-encoder inference.
- Introducing cloud dependencies.
- Redesigning the entire search architecture.
- Replacing Meilisearch.
- Redesigning the search result UI.
- Hardcoding query-specific relevance rules.
- Blacklisting the reported test documents.
- Automatically deleting production indexes.

Treat advanced reranking as a potential follow-up only if the existing retrieval and calibration architecture cannot provide acceptable precision.

## 26. Acceptance Criteria

The implementation is complete when:

- [ ] The root cause of excessive irrelevant Hybrid Search results is identified.
- [ ] The effective Meilisearch request configuration is verified.
- [ ] Embedding dimensions and pooling behavior are validated.
- [ ] LlamaPure output is compared against the official reference implementation.
- [ ] Query and document embedding compatibility is verified.
- [ ] Representative chunks and displayed snippets are verified.
- [ ] Semantic score distributions are measured.
- [ ] The selected threshold is justified by measured relevance.
- [ ] Distribution calibration is evaluated where applicable.
- [ ] Relevant multilingual lighting passages remain discoverable.
- [ ] Controlled unrelated test passages are excluded for the Light query.
- [ ] Keyword Search remains functional and unchanged.
- [ ] Existing document-level aggregation remains correct.
- [ ] Existing UX features remain functional.
- [ ] Search performance remains acceptable.
- [ ] Automated regression tests pass.
- [ ] Production release verification succeeds.

Do not report the task as complete if irrelevant results remain unexplained.

## 27. Implementation Report

Provide a final report containing:

1. Confirmed root causes.
2. Previous effective search configuration.
3. Actual Meilisearch request analysis.
4. Loaded model metadata.
5. Pooling and inference verification.
6. Reference embedding comparison results.
7. Raw cosine similarity measurements.
8. Meilisearch ranking score measurements.
9. Representative chunk verification.
10. Embedding input analysis.
11. Low-information chunk analysis.
12. Distribution calibration results.
13. Threshold evaluation results.
14. Semantic ratio evaluation results.
15. Selected final configuration.
16. Before-and-after Light query results.
17. Precision, recall, MRR, and nDCG measurements.
18. Search latency measurements.
19. Modified files.
20. Migration or re-embedding requirements.
21. Regression test results.
22. Production release verification results.
23. Remaining limitations.

Clearly distinguish measured findings from assumptions.

If the official reference model produces similarly poor separation between relevant and irrelevant passages, report that finding explicitly rather than incorrectly attributing the problem to LlamaPure.
