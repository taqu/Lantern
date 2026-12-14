# Search and indexing foundation (Phase 2)

`Lantern.Core.Search.SearchDocument` is the shared representation for already extracted
file and web content. No crawler, extraction pipeline or database is involved.
Resolve `IDocumentIndexingService` through `AddLanternInfrastructure`; it does not depend
on Blazor. Call `UpsertAsync`, `UpsertBatchAsync`, `DeleteAsync`, `DeleteBatchAsync`, or
`RebuildAsync`. Collection operations accept lazy `IEnumerable` sources and enumerate once.

## Schema and identity

The JSON fields are `id`, `sourceId`, `sourceType`, `title`, `uri`, `path`, `content`,
`extension`, `mimeType`, `size`, `modifiedAt`, and `indexedAt`.
Unknown metadata is null. Source types are the literal strings `file` and `web`.
Timestamps are UTC `DateTimeOffset` values; the caller can supply the indexing timestamp,
which otherwise defaults to creation time. IDs can be omitted on input; supplied IDs
must match the computed value.

`DocumentIdentity` hashes a JSON array of source type, source ID and canonical location
with SHA-256, producing 64 lowercase hexadecimal characters. Array encoding prevents
component-boundary collisions. Source IDs are case-sensitive, opaque identifiers;
surrounding whitespace and control characters are rejected. Separate source definitions
remain separate even when they reference the same physical document.

File locations must be absolute Windows drive or UNC share paths. `Path.GetFullPath`
resolves separators and dot segments without accessing the file. Identity uses invariant
uppercase, while display paths retain their case. Device paths and drive-relative paths
are rejected. This targets ordinary case-insensitive Windows filesystems, not NTFS
directories explicitly configured for case sensitivity. File URIs derive from the path.

Web locations must be absolute HTTP(S) URLs without embedded credentials. .NET URI
canonicalization normalizes scheme, host and default ports; fragments are removed.
Path case, query values and query ordering remain meaningful. No query parameter
stripping, sorting, redirect following or trailing-slash merging occurs.

Normalization trims titles, removes invalid control characters, changes CRLF/CR to LF,
and preserves tabs, indentation, punctuation, Japanese and English text. Extensions and
MIME types become lowercase. Negative sizes and inconsistent IDs are rejected. The
Phase 0 properties remain available to existing callers but are excluded from JSON;
new writes use the normalized fields. Search also reads old Phase 1 JSON fields.

## Configuration and completion

Use the existing `Meilisearch` section in server configuration:

```json
{
  "Meilisearch": {
    "Url": "http://127.0.0.1:7700",
    "IndexName": "lantern-documents",
    "MaxDocumentsPerBatch": 100,
    "MaxPayloadBytesPerBatch": 4194304,
    "TaskTimeoutSeconds": 60
  }
}
```

The application reads `MEILI_API_KEY` server-side. The development seeder and integration
tests retain their existing `MEILI_MASTER_KEY` / `MEILI_HOST` convention. Use a key with
index creation, settings, document, task, swap and cleanup permissions for indexing.
No credentials are delivered to browser clients.

Initialization creates a missing index with primary key `id`, rejects an incompatible
primary key and applies settings without clearing documents. Searchable attributes are
`title, content`; filterable attributes are `sourceId, sourceType, extension, mimeType`;
sortable attributes are `modifiedAt, indexedAt, size`. Displayed attributes remain `*`
to preserve UI metadata and legacy records. Settings are applied once per service
instance, with idempotent results across restarts. Changing searchable/filterable/sortable
settings can cause Meilisearch to reindex existing documents; initialization awaits this
work before permitting searches. No startup index deletion occurs.

Batches execute sequentially. The batcher accounts for serialized UTF-8 JSON item sizes,
array brackets and commas using camel-case System.Text.Json serialization. It bounds both
count and estimated payload bytes (conservative if the SDK uses more compact escaping).
An oversized individual item raises an explicit error. Only one bounded batch plus a
lookahead item is buffered, rather than an entire corpus. Ordinary batches are not
transactional: earlier completed batches remain if later input or indexing fails.

Synchronous indexing and maintenance operations use the SDK task poller and
`Meilisearch:TaskTimeoutSeconds`. A submitted operation can still complete after
the caller stops waiting.

File crawls keep at most one outstanding indexing task per file worker. The
worker records each accepted task UID in SQLite before polling. It confirms the
parent document, obsolete passage removals, and all passage writes before the
file can count as indexed. Passage writes use the Meilisearch batch limits for
document count and serialized payload size. Stable passage IDs preserve vectors
when the text supplied to the embedder stays the same.

The observation limit uses `Meilisearch:CrawlTaskNoProgressTimeoutSeconds`.
A task state change or an earlier completion while the task is enqueued resets
the limit. Temporary status-request failures trigger backoff on the same UID.
Each status request has its own HTTP deadline. Cancellation ends local polling.
An interrupted job can resume its recorded tasks after restart. An unresolved
job retains its UIDs for background reconciliation and can be retried from the
job page. If a submission response is lost before Lantern receives a UID, use
Meilisearch task history and the reported document ID to investigate the write.

Meilisearch calls the configured REST embedder from within passage tasks. The
Lantern-hosted embedder applies backpressure through its bounded inference
channel. The inference response deadline begins when the native worker starts.
Callers can cancel queueing independently by closing their HTTP requests. The
file queue is also bounded and consumes no embedding or indexing deadline while
a file is waiting for a worker.

## Rebuild and concurrency

`RebuildAsync` accepts the complete explicitly supplied corpus; an empty collection
intentionally publishes an empty index. It builds a uniquely named temporary index,
applies settings, indexes every bounded batch and waits for completion. Only then does it
swap the temporary and logical active index via Meilisearch index swapping. Searches
keep the same logical index name and see the old or new corpus. The active corpus is
never deleted before replacement. A pre-promotion failure removes only the temporary
index. After confirmed promotion, cleanup removes the old corpus from the temporary name.

If promotion is submitted but its completion cannot be confirmed, the temporary index is
retained and its name logged for operator inspection. Do not blindly swap again: inspect
Meilisearch tasks and index contents first. Cleanup failures are logged without hiding
the primary failure or undoing a successful promotion; operators may remove the logged
temporary index after verifying its identity and the active corpus.

A singleton semaphore serializes initialization, ordinary writes and rebuilds within
the process. Searches wait for initial settings and may wait behind a running write or
rebuild at that readiness gate. Meilisearch processes already submitted tasks even after
client cancellation. Coordination across multiple Lantern processes or external writers
is outside Phase 2; use one indexing owner. Legacy `ISearchService.IndexDocumentAsync`
delegates to this service for the configured index. Explicit whole-index deletion remains
a legacy API and should not be used concurrently with indexing; future crawlers should
use only `IDocumentIndexingService`.

The seeder now upserts stable `development-seed` IDs without dropping the active index.
Old `doc-001`-style records are not silently deleted. To migrate an existing development
corpus completely, explicitly rebuild it from the desired normalized collection.

## Verification

The default test command verifies indexing logic with controlled dependencies.
For real Meilisearch verification, provision an isolated instance, set
`MEILI_MASTER_KEY` and optionally `MEILI_HOST`, then select `Category=Integration`.
The real-service tests create and remove uniquely named indexes. See [Testing](testing.md).

```powershell
dotnet build Lantern.slnx --artifacts-path artifacts\phase2
dotnet test Lantern.slnx --artifacts-path artifacts\phase2 --no-build
dotnet test tests/Lantern.IntegrationTests --artifacts-path artifacts\phase2 --no-build --filter 'Category=Integration'
```

Core tests cover identity and normalization. The integration test project contains batch
unit tests and controlled timeout/cancellation tests, plus real-server tests for settings,
idempotent initialization, upserts, duplicate prevention, metadata, search, deletion,
successful rebuild, failed rebuild preservation and asynchronous task failure. The
controlled task handler is used only to make nonterminal waiting deterministic; actual
production and end-to-end integration operations use the official SDK and real server.

## Hybrid Search and Embedding Architecture

Lantern implements Option A: **Meilisearch REST Embedder**. The local embedding model runs
as a sidecar HTTP server; Meilisearch calls it autonomously to generate vectors for indexed
chunks and for each incoming hybrid query. Lantern never generates embeddings directly for
ordinary indexing or search.

### Component responsibilities

| Component | Responsibility |
|-----------|----------------|
| `Lantern.Embedding.EmbeddingServer` | Runs a local REST server on port 7701. Accepts `POST /embed {"text":"..."}`, returns `{"embedding":[float[384]]}`. |
| `Lantern.Embedding.InferenceWorker` | Loads the `granite-embedding-97M-multilingual` model via LlamaPure; processes inference requests from an internal queue. |
| `EmbedderSetupService` | Background service that waits for the embedding model to reach `Ready`, then calls `EmbedderConfigurationService` to register the REST embedder on the chunk index. |
| `EmbedderConfigurationService` | Sends `UpdateEmbeddersAsync` to Meilisearch. Waits up to 10 seconds for immediate success or failure; treats a still-processing task as accepted (Meilisearch re-embeds existing documents in the background). |
| `MeilisearchChunkIndexingService` | Indexes `SearchChunk` objects to the `lantern-chunks` index. When the embedder is configured, Meilisearch generates vectors automatically on ingest. |
| `MeilisearchSearchService` | For hybrid search, sets `searchQuery.Hybrid` with the embedder name and semantic ratio, then delegates to Meilisearch which calls the embedding server for the query vector. |

### Why `Lantern.Embedding` is not called directly

Document-level and query-level embedding is fully owned by Meilisearch once the embedder
is configured. Lantern.Embedding serves only as the REST endpoint that Meilisearch calls.
Direct embedding generation inside Lantern would duplicate work and risk producing
incompatible vectors (different batching, normalization, or model versions).

### Configuration

Embedding and hybrid search require two config sections:

```json
{
  "Embedding": {
    "Enabled": true,
    "ModelPath": "resources/granite-embedding-97M-multilingual-r2.gguf",
    "Port": 7701
  },
  "HybridSearch": {
    "Enabled": true,
    "EmbedderName": "lantern-granite",
    "ChunkIndexName": "lantern-chunks",
    "SemanticRatio": 0.5,
    "RankingScoreThreshold": 0.6,
    "LogRankingScores": false
  }
}
```

Both flags must be `true` for hybrid search to become available. `Embedding.Enabled = false`
with `HybridSearch.Enabled = true` creates the chunk index and enables keyword search on
chunks, but hybrid mode will be rejected by Meilisearch because no embedder is configured.

#### Hybrid search relevance threshold

`RankingScoreThreshold` (default `0.6`) sets the minimum Meilisearch ranking score for
hybrid search results. Scores below this value are excluded before pagination.

| Value | Effect |
|---|---|
| `0.0` | No threshold filtering — all results returned |
| `0.6` | Default; excludes clearly unrelated documents |
| `1.0` | Only perfect matches returned |

The threshold is passed directly to Meilisearch as `rankingScoreThreshold`. It is applied
to hybrid searches only; keyword searches are not affected.

Increasing the threshold improves precision but may exclude useful semantic matches.
Decreasing it allows more results through but may include unrelated documents.

`SemanticRatio` (default `0.5`) controls the balance between full-text BM25 and semantic
vector search. It is independent of `RankingScoreThreshold`.

Configuration changes take effect on application restart without requiring index rebuilding.

#### Embedder score distribution calibration

Meilisearch supports a `distribution` calibration that rescales raw cosine similarity
scores to improve separation between relevant and irrelevant results. This is useful
when the embedding model's raw scores cluster together, making threshold filtering
imprecise.

Configure it under `HybridSearch:Distribution`:

```json
{
  "HybridSearch": {
    "Distribution": {
      "Mean": 0.7,
      "Sigma": 0.2
    }
  }
}
```

| Field | Description |
|---|---|
| `Mean` | Expected mean cosine similarity between unrelated pairs (0.0–1.0) |
| `Sigma` | Expected standard deviation of that distribution (0.0–1.0, exclusive of 0) |

Derive these values from measured score distributions for the loaded model — do not use
the example values without measurement. Changing distribution settings does **not**
require re-embedding existing documents or rebuilding the index.

Leave `Distribution` unconfigured (the default) if the raw scores already provide
adequate separation between relevant and irrelevant results.

For background, see: https://www.meilisearch.com/blog/fixing-hybrid-search

#### Minimum chunk content length

`MinChunkContentCharacters` (default `0`, disabled) sets the minimum number of
non-whitespace characters a chunk must have to be indexed. Chunks below this threshold
are silently skipped at indexing time and a warning is logged.

This setting is intended to prevent low-information chunks — such as spreadsheet
placeholders, extraction artifacts, or isolated generic headings — from being embedded
with unreliable vectors. It does **not** apply to keyword-only chunk search.

The default is `0` (index all chunks). Configure it only after measuring score
distributions using the search diagnostics endpoint (see below), and only if low-info
chunks are confirmed to produce disproportionately high semantic scores.

Changing this setting affects newly indexed documents only. To exclude existing
short chunks, re-crawl the affected sources.

Do not use this as a blanket minimum to exclude all short technical identifiers.
A well-calibrated `RankingScoreThreshold` and distribution calibration are more
targeted approaches.

#### Ranking score diagnostics

Set `LogRankingScores: true` to log per-document ranking scores at `Debug` level.
When enabled, Lantern logs one line per result showing rank, document ID, and score.
Disable in production to avoid verbose logs.

Hybrid search always requests `_rankingScore` internally (regardless of `LogRankingScores`)
so that application-side filtering can reject any results that slip past Meilisearch's
threshold filter. The score is not exposed in the search results UI.

#### Search diagnostics API endpoint

A developer-facing diagnostics endpoint is available for investigating search relevance.
It is disabled by default; enable it in development or controlled administrative
environments only:

```json
{
  "SearchDiagnostics": {
    "Enabled": true
  }
}
```

**Usage:**

```
GET /api/admin/search/diagnostics
  ?q=<query>
  &mode=hybrid|keyword         (default: hybrid)
  &semanticRatio=0.5           (optional override)
  &threshold=0.6               (optional override)
  &limit=20                    (1–100, default 20)
```

Requires administrator authentication. Returns one entry per returned chunk including:

- `rank`, `chunkId`, `documentId`, `documentTitle`, `sourcePath`
- `chunkContent` (full raw chunk text)
- `displayedSnippet` (cropped highlighted text)
- `rankingScore` (Meilisearch `_rankingScore`, always requested in this endpoint)
- `sectionTitle`, `pageNumber`, `slideNumber`, `sheetName`, `startLine`, `endLine`
- `included` — `true` if the chunk passes the app-side threshold filter
- `exclusionReason` — set when `included` is `false`

Use `threshold=0.0` to see all results before any filtering. Compare scores between
relevant and irrelevant documents to determine an appropriate threshold.

The endpoint also sets `showRankingScoreDetails: true` to request per-rule score
breakdowns from Meilisearch when the server supports it.

#### Semantic ratio

`SemanticRatio` (default `0.5`) controls the balance between keyword BM25 relevance
and semantic vector relevance:

| Value | Effect |
|---|---|
| `0.0` | Keyword-only — equivalent to BM25 search with no semantic component |
| `0.3` | Keyword-oriented with mild semantic boost |
| `0.5` | Balanced (default) |
| `1.0` | Semantic-only — no keyword component |

Lower values (e.g. `0.3`) give more weight to exact keyword matches, which can improve
precision for short technical queries. Higher values improve recall for natural-language
and cross-language queries but may surface unrelated results.

The semantic ratio and ranking score threshold are independent. Adjust the threshold to
exclude low-scoring results; adjust the semantic ratio to shift the balance between
lexical and semantic retrieval.

### Crawl-to-index path

```
FileSynchronizationService.SyncAsync()
  └─ DocumentProcessingService.ProcessAsync()     → returns Document + Chunks
       ├─ MeilisearchIndexingService.UpsertAsync() → lantern-documents (parent)
       └─ MeilisearchChunkIndexingService.ReplaceDocumentChunksAsync()
              → lantern-chunks (deletes chunk IDs the document no longer produces, then upserts;
                Meilisearch calls http://127.0.0.1:7701/embed only for chunks whose
                title, section title or content changed)
```

Each chunk also carries a structured `sourceLocation` (page, slide, worksheet range, line range
or heading path), a `sourceLocationVersion` and optional `sourceSpans` line maps. These fields are
not searchable and are not part of the embedder template. See
[source-location-model.md](source-location-model.md).

The parent document index supports keyword search only. The chunk index supports both
keyword and hybrid search.

### Query path (hybrid mode)

```
MeilisearchSearchService.SearchChunksPageAsync(mode=Hybrid)
  └─ Meilisearch internal:
       1. POST http://127.0.0.1:7701/embed {"text": query}
       2. Semantic search using returned 384-dimensional vector
       3. BM25 keyword search
       4. Merge with SemanticRatio (default 0.5)
  └─ Map MeiliChunkDocument → SearchPageItem
```

Keyword mode skips steps 1–3 and performs BM25 on the chunk index only.

### Verifying embedding readiness

The admin Status page (`/admin`) shows:
- **Embedding** — enabled or disabled (from configuration)
- **Model status** — `NotLoaded / Loading / Ready / Failed`
- **Hybrid search** — enabled or disabled
- **Chunk index** — name and current document count

A hybrid query requires all of: Embedding = Enabled, Model status = Ready, embedder task
completed on Meilisearch, and at least one chunk in the index.

For a live check, run:

```
curl http://127.0.0.1:7701/ready
curl -X POST http://127.0.0.1:7701/embed -H "Content-Type: application/json" \
  -d '{"text":"パフォーマンス計測"}'
```

The `/ready` endpoint returns 200 when the model is loaded. The `/embed` endpoint must
return a JSON object with an `"embedding"` array of 384 floats.

### Diagnosing failures

| Symptom | Likely cause |
|---------|-------------|
| Hybrid search returns `SearchException` with "null hits" | Embedder not yet configured; model not ready or task pending |
| `SearchException`: "Meilisearch returned an error" | Embedder name mismatch, API key lacking required permissions |
| Chunk index shows 0 documents | Crawl not yet run with `HybridSearch.Enabled = true` |
| Model status = Failed | LlamaPure failed to load the `.gguf` model; check path and GPU/memory |
| Embedding server unreachable | Embedding.Enabled = false or model still loading; check /health |

### Troubleshooting irrelevant hybrid search results

Hybrid search may return unrelated documents when the embedding model assigns high raw
cosine similarities to low-information chunks (placeholders, boilerplate, extraction
artifacts) or when the score distribution is poorly calibrated for the loaded model.

Lantern applies the threshold at two levels: Meilisearch filters by `rankingScoreThreshold`
before returning results, and the application additionally rejects any chunk that slips
through with a score below the configured threshold. Neither layer prevents an unrelated
document from appearing if its best chunk genuinely scores above the threshold.

**Step 1 — Use the search diagnostics endpoint**

Enable `SearchDiagnostics:Enabled: true` in configuration (see above), then call:

```
GET /api/admin/search/diagnostics?q=Light&mode=hybrid&threshold=0.0
```

This returns all hybrid results without threshold filtering, with per-chunk scores.
Examine the scores of the irrelevant documents to understand their position relative to
relevant results.

**Step 2 — Adjust the threshold**

Based on measured scores, raise `HybridSearch:RankingScoreThreshold`. Start with the
default `0.6`; increase gradually. No index rebuild is required.

Do not raise the threshold blindly until irrelevant results disappear. If the score gap
between relevant and irrelevant documents is small, threshold-only tuning may exclude
useful semantic matches (e.g., Japanese passages for English queries). In that case,
proceed to distribution calibration.

**Step 3 — Evaluate distribution calibration**

The IBM granite-embedding-97M-multilingual-r2 model may produce raw cosine similarities
that cluster in a narrow range (e.g., 0.4–0.8) for both related and unrelated pairs.
Without distribution calibration, `RankingScoreThreshold: 0.6` may not effectively
separate relevant from irrelevant documents.

Measure the actual score distribution using the diagnostics endpoint:
1. Run hybrid search with `threshold=0.0` on a diverse set of queries.
2. Record scores for documents you consider relevant and irrelevant.
3. Estimate the mean and standard deviation of scores for unrelated pairs.
4. Configure `HybridSearch:Distribution` with those measured values.

```json
{
  "HybridSearch": {
    "Distribution": {
      "Mean": 0.7,
      "Sigma": 0.2
    }
  }
}
```

Changing distribution settings does **not** require re-embedding. It affects score
normalization only.

**Step 4 — Use the evaluation scripts**

The development evaluation scripts at `scripts/evaluation/` measure precision, recall,
MRR, and nDCG against a labeled relevance dataset:

```
cd scripts/evaluation
# Annotate live rankings for manual labeling
python evaluate_search.py --meilisearch http://127.0.0.1:7700 --api-key <key> \
    --dataset datasets/relevance-v1.json --mode hybrid --threshold 0.0 \
    --annotate datasets/annotated.json

# Evaluate a single configuration
python evaluate_search.py --dataset datasets/relevance-v1.json \
    --mode hybrid --semantic-ratio 0.5 --threshold 0.6 --report report.json

# Compare all threshold candidates
python compare_configurations.py --dataset datasets/relevance-v1.json \
    --vary threshold --fixed-ratio 0.5 --report threshold-comparison.json
```

See `scripts/evaluation/README.md` for full instructions.

**Step 5 — Validate embedding correctness**

If adjusting the threshold does not resolve the problem, run the embedding validation
utility to compare LlamaPure output against the official reference implementation:

```
python scripts/validate-embeddings.py --endpoint http://127.0.0.1:7701
```

If the reference model shows the same poor score separation, the limitation is in the
model itself rather than the LlamaPure inference path.

**Step 6 — Investigate low-information chunks**

If a specific document consistently appears at the top of irrelevant results, examine
its chunks in the diagnostics endpoint (`threshold=0.0`) to identify which chunk scored
highest. If the winning chunk contains placeholder text, test data, or extraction
artifacts, consider setting `HybridSearch:MinChunkContentCharacters` to skip very short
chunks at indexing time, then re-crawl the affected source.

### Keyword search on chunks

`SearchChunksPageAsync(mode=Keyword)` targets the chunk index without an embedder call.
This works even when embedding is disabled or the model is not ready. If the application
needs to operate without vectors, set `HybridSearch.Enabled = true` and
`Embedding.Enabled = false`; keyword search on chunks will function but hybrid will not.

### Integration test coverage

`HybridSearchIntegrationTests` (requires `MEILI_MASTER_KEY`; optional `MEILI_EMBED_URL`):

- Chunk index identity — keyword search targets the chunk index, not the document index.
- Keyword mode returns populated hits; file chunks map to `Path`, web chunks to `Url`.
- Hybrid mode without a configured embedder throws `SearchException`.
- Japanese query `パフォーマンス計測` returns expected results (requires live embedder).
- Hybrid mode with a live embedder returns populated hits and correct page navigation.
- Empty results produce zero `TotalHits` with an empty `Items` list, not null.
- Snippet highlighting — keyword matches produce highlighted `SnippetSegments`.
- Title highlighting — title matches produce highlighted `TitleSegments`.
- XSS safety — match markers in content are not interpreted as HTML.
- Location labels — `Page N`, `Slide N`, `Lines M–N` populated from chunk metadata (legacy flat fields; structured locations are covered by `ChunkIndexingIntegrationTests` and the `SourceLocations` test folder).
- Multilingual keyword — mixed EN/JA documents containing "Light" are returned.
- Document deduplication — multiple chunks from the same document produce one result.

`MeilisearchSearchHttpTests` (component tests, no live Meilisearch required):

- Hybrid request sends correct embedder, semantic ratio, and `rankingScoreThreshold`.
- Explicit threshold override is applied to the request.
- Threshold of 0.0 omits `rankingScoreThreshold` from the request.
- Keyword search never sends `rankingScoreThreshold`.
- `LogRankingScores: true` sends `showRankingScore` in the request.
- Hybrid search always sends `showRankingScore: true` (for app-side filtering).
- App-side filtering excludes chunks whose `_rankingScore` is below the threshold.
- Chunks at exactly the threshold value are included.
- Chunks without a score (`_rankingScore` absent) are not filtered.
- Keyword search does not apply app-side score filtering.
- Invalid Meilisearch responses surface as `SearchException`.

`ChunkIndexingFilterHttpTests` (component tests):

- With `MinChunkContentCharacters: 0`, all chunks are indexed regardless of length.
- Short chunks (fewer non-whitespace chars than the minimum) are filtered before upsert.
- When all chunks are filtered, the documents endpoint is not called.
- Whitespace is correctly excluded from the character count.

`EmbedderConfigurationHttpTests` (component tests):

- Distribution configuration is included in the embedder update request.
- Omitting Distribution leaves the distribution field absent from the request.
