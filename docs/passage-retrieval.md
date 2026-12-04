# Passage Retrieval (developer reference)

[日本語版](passage-retrieval.ja.md) · User guide: [matching-passages.md](matching-passages.md)

## Architecture

```
Ordinary search (unchanged)        SearchChunksPageAsync: chunk index, distinct=documentId
   └─ SearchPageResponse.Context   SearchContext: query, mode, filters, embedder, ratio, threshold
User expands a result
   └─ MatchingPassageList (Blazor) ─ IMatchingPassageService.GetPassagesAsync(context, item)
        1. feature + context checks
        2. IDocumentAccessService.AuthorizeSourceAsync + Document Preview text policy (every request)
        3. hybrid only: query vector captured once per context (IQueryEmbeddingProvider)
        4. IDocumentPassageSearch.SearchDocumentPassagesAsync  (one Meilisearch request, bounded)
        5. revision check, hybrid passage policy, PassageDeduplicator, limits
```

Findings that shaped it (Meilisearch 1.57.0, verified):

- Document-level deduplication is a **request-level** `distinct: "documentId"` on the chunk
  index; the index has no `distinctAttribute`. A document-scoped request simply omits `distinct`;
  no index setting is touched. `documentId` was already filterable: no settings change.
- Every hybrid request embeds the query again (no engine-side cache; filters and
  `attributesToSearchOn` do not change that). `retrieveVectors` returns a `queryVector`, but the
  .NET SDK 0.20 does not expose it and it also returns every hit's vectors. A supplied `vector`
  makes zero embedder calls.
- Hybrid `_rankingScoreDetails` only reports `vectorSort`, so keyword evidence is taken from the
  engine's highlights.

## Search context and query vector reuse

`SearchContext` is created by ordinary search and lives in the user's Blazor circuit (server
memory). It is never serialized to or accepted from the browser, so there is no context
identifier to forge, no cross-user access, and no separate cache to bound or expire: it ends with
the search or the session. Passage retrieval uses exactly its values; no client-supplied filter,
index, mode, threshold or vector is accepted.

On the first hybrid expansion of a context, `QueryEmbeddingClient` (Lantern.Web) embeds the query
once with Lantern's local embedding server — the same endpoint, `{"text": …}` request and model as
Meilisearch's REST embedder — and stores it in the context; later expansions send it as `vector`.
Verified with the real Granite model: same candidates and ranking scores (to 6 decimals) as when
Meilisearch embeds the query. Measured in Production: first expansion 1 embedding call, later
expansions 0 (without reuse every expansion would make one). Ordinary search is unchanged (1 call
per hybrid search, 0 per keyword search). If the embedding call fails, Meilisearch embeds the
query as before.

## Document-scoped request

```json
{
  "q": "<original query>",
  "filter": "documentId = \"<authorized id>\" AND <original category filter>",
  "attributesToSearchOn": ["content"],
  "attributesToRetrieve": ["id", "documentId", "content", "chunkIndex", "…location fields…", "sourceSpans"],
  "attributesToCrop": ["content"], "attributesToHighlight": ["content"], "cropLength": 40,
  "showRankingScore": true, "limit": CandidateLimit + 1,
  "hybrid": { "embedder": "<context embedder>", "semanticRatio": <context ratio> },
  "vector": [ … ],  "rankingScoreThreshold": max(configured, context threshold)
}
```

- The `documentId` clause is built on the server from the authorized identifier, with quotes and
  backslashes escaped; injection attempts match nothing (tested against real Meilisearch).
  Returned hits with another `documentId` are discarded.
- Keyword matching uses `content` only, so a title match repeated in every chunk does not make
  every chunk a passage. Ordinary search keeps its searchable attributes.
- Ranking scores in Meilisearch are per document, independent of the other hits, so the same
  threshold value applies in the scoped request; the representative chunk's score is not compared
  across requests.

## Passage policy (hybrid)

`MatchingPassageService.PassesHybridPolicy`: keep a candidate when a highlighted fragment occurs
literally in the query (NFKC, case-insensitive; typo-tolerant matches such as "proce" for "probe"
do not count) or when its score ≥ `SemanticOnlyThreshold` (0.86). Chosen with
`PassageRelevanceEvaluation` (category `Evaluation`; set `LANTERN_EVAL_OUTPUT` to write the report):
on 3 documents, 17 passages, 7 queries, the inherited 0.6 threshold alone showed 104 irrelevant of
119 passages (precision 0.13); the default policy shows 14 with 10 relevant (precision 0.71,
recall 0.67). Keyword mode has no extra policy.

## Duplicate removal

`PassageDeduplicator.Select` (greedy, relevance order, each candidate compared only with passages
already kept — no transitive merging; no passage merging):

1. same chunk ID;
2. overlap of **verified** source coordinates ≥ `OverlapThreshold`: `|A ∩ B| / min(|A|, |B|)` over
   the original lines (or rows of one worksheet) reproduced by each chunk, from UX-6 `sourceSpans`.
   Discontinuous spans are compared line by line, never as a bounding range;
3. identical text at the same recorded location.

Line ranges without spans are not used: pieces of one long split line share a range but hold
different text, and legacy records have only ranges. Page or slide equality is never proof.
The representative chunk is considered first so an overlapping candidate never displaces it.
Lantern's chunker does not overlap chunks (`ChunkingOptions.OverlapTokens` is unused), so in
practice the overlap rule rarely fires; it protects against duplicated records and future
overlapping chunkers.

## Revisions

Chunks carry the document's indexed modification time. If any candidate differs from the time
shown in the search result by more than one second, the result is `Stale` and nothing is mixed.

## Tests

| Area | Tests |
|---|---|
| Options, context, deduplication (spec fixtures A–D ranges, discontinuous spans, worksheets), ordering | `tests/Lantern.Core.Tests/Search/MatchingPassageTests.cs` |
| Service: authorization (restricted, web opt-in, revocation, deletion, forged IDs), limits, policy, vector reuse, stale revisions, config | `MatchingPassages/MatchingPassageServiceTests.cs` |
| Real Meilisearch: fixtures A (PDF pages 12/28/46), C (two passages on one slide), F (title only), G (identical titles), I (legacy), filter injection, category, concurrency, deterministic-vector hybrid | `MatchingPassages/PassageSearchIntegrationTests.cs` (`MeilisearchIntegration`) |
| Real model: vector reuse equivalence, multilingual, low-information | `MatchingPassages/PassageEmbeddingIntegrationTests.cs` (`EmbeddingIntegration`) |
| UI rendering and laziness | `MatchingPassages/MatchingPassageUiTests.cs` |

## MCP

Unchanged. The service is internal and not exposed through MCP.
