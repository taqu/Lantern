# Fix Duplicate Document Results in Hybrid Search

## 1. Objective

Fix a regression in Lantern where Hybrid Search returns duplicate search results for the same source document.

Hybrid Search must return document-level search results rather than exposing multiple independently ranked chunks belonging to the same document.

Preserve the relevance benefits of chunk-based indexing and semantic search.

Do not disable chunk indexing or reduce hybrid search to keyword-only search as a workaround.

## 2. Investigate the Root Cause

Inspect the existing implementation of:

- Hybrid Search.
- Keyword Search.
- SearchService and related search services.
- Meilisearch search request construction.
- SearchPageItem construction.
- Chunk indexing.
- Document and chunk identity management.
- Search result aggregation.
- Search result pagination.
- Index synchronization.
- Search results UI state management.

Determine whether duplicate results originate from:

1. Multiple matching chunks belonging to the same source document.
2. Duplicate results returned by keyword and semantic retrieval.
3. Incorrect merging of search results.
4. Incorrect document identity mapping.
5. Duplicate or stale indexed chunks.
6. Pagination performed before document-level aggregation.
7. Incorrect UI result accumulation.

Inspect raw Meilisearch responses and the final search service response to identify the layer where duplication occurs.

Do not assume that all duplicate results are caused by chunk indexing.

## 3. Establish Document Identity

Identify the existing canonical document identifier.

Conceptually, indexed chunks should have the following identity structure:

```json
{
  "id": "document-123-chunk-004",
  "documentId": "document-123",
  "chunkIndex": 4,
  "content": "...",
  "sourcePath": "/documents/rendering.pdf"
}
```

This schema is illustrative. Reuse the actual existing field names and identifiers.

Ensure that:

- Each indexed chunk has a unique chunk identifier.
- All chunks belonging to the same document share a stable document identifier.
- Document identifiers remain stable across indexing operations.
- Different documents are not incorrectly merged.
- Files with identical names in different directories remain distinct.
- Filesystem documents and web documents retain their appropriate source identities.

Do not deduplicate results using document titles or filenames alone.

If a canonical document identifier does not exist, introduce one using the existing document identity architecture.

## 4. Implement Document-Level Search Results

Search results must contain at most one result per canonical document identifier.

When multiple chunks from the same document match a search query:

1. Identify the highest-ranked matching chunk.
2. Use that chunk as the representative search hit.
3. Preserve the document metadata.
4. Generate the search snippet from the representative chunk.
5. Preserve the relative ranking of unique documents.

Prefer preserving the ranking returned by Meilisearch rather than introducing an unrelated custom ranking algorithm.

If ranking scores are explicitly used, ensure that they are comparable before aggregating them.

Do not sum the ranking scores of every matching chunk.

Documents containing many chunks must not receive an artificial ranking advantage merely because they are longer.

## 5. Evaluate Meilisearch Native Distinct Functionality

Investigate whether the currently bundled Meilisearch version supports document-level distinct results for the existing Hybrid Search configuration.

Evaluate:

- Index-level distinct attribute configuration.
- Search-time distinct configuration, if supported.
- Required index attribute settings.
- Compatibility with hybrid and vector search.
- Ranking behavior.
- Pagination behavior.
- Total hit counts.
- Facet distribution behavior.
- Index configuration migration requirements.

Prefer native Meilisearch document-level deduplication if it satisfies the requirements.

Do not upgrade Meilisearch solely to obtain distinct functionality without evaluating compatibility and migration implications.

If native distinct functionality is unsuitable, implement document-level aggregation in the search service.

Document the reason for the selected approach.

## 6. Search Service Aggregation Fallback

If application-side aggregation is required, perform aggregation in the backend search service rather than the UI.

The conceptual algorithm is:

```csharp
var seenDocuments = new HashSet<string>();
var uniqueResults = new List<SearchPageItem>();

foreach (var hit in rankedHits)
{
    var documentId = ResolveDocumentId(hit);

    if (!seenDocuments.Add(documentId))
    {
        continue;
    }

    uniqueResults.Add(CreateSearchPageItem(hit));
}
```

This example illustrates ranking-preserving deduplication only.

It is not a complete pagination implementation.

Adapt it to the actual search models and service architecture.

Handle missing or invalid document identifiers explicitly. Do not group unrelated documents under a shared empty identifier.

Ensure that the existing ranking order is preserved.

## 7. Correct Pagination

Pagination must operate on unique documents, not raw chunk hits.

The following implementation is insufficient:

1. Retrieve one page of chunk hits.
2. Remove duplicate documents.
3. Return the remaining hits.

This approach produces incomplete pages and duplicate documents across subsequent pages.

Ensure that:

- Page size represents unique documents.
- The same document does not appear on multiple pages for an unchanged query and stable index.
- Page boundaries are calculated after document-level deduplication.
- Result ordering remains deterministic.
- The final page may contain fewer results than the configured page size.

If application-side aggregation is necessary, evaluate bounded candidate retrieval and over-fetching.

Do not retrieve the entire index for every search.

Do not introduce unbounded memory consumption or retrieval loops.

If backend retrieval limits prevent exact document-level pagination, explicitly document the limitation and avoid presenting inaccurate pagination metadata.

## 8. Correct Search Result Counts and Facets

Inspect all search metadata exposed to the user.

Ensure that the UI does not incorrectly present the raw number of matching chunks as the number of matching documents.

Verify:

- Total search result count.
- Estimated total hits.
- Page count.
- Category counts.
- Facet distribution.
- Pagination controls.

Where exact document-level counts cannot be obtained efficiently, provide an accurate estimated count or an explicitly documented limited-count representation.

Do not derive the total document count from a single deduplicated page.

## 9. Preserve Search Snippets and Metadata

Each aggregated search result must preserve:

- Document title.
- Source URL or filesystem path.
- Directory path, where applicable.
- File type.
- Category.
- Modification timestamp.
- Existing copy-path functionality.
- Relevant search snippet.
- Existing highlighting behavior.

Use the highest-ranked matching chunk as the primary snippet source.

If multiple matching snippets are already supported, preserve them within the same document result rather than creating separate document results.

Do not introduce a new snippet UI unless necessary.

## 10. Investigate Indexing and Synchronization

Verify that duplicate results are not caused by stale or duplicate indexed records.

Inspect:

- Document ID generation.
- Chunk ID generation.
- Document updates.
- Chunk upsert behavior.
- Chunk deletion.
- File synchronization.
- Recrawling.
- Document removal.
- Changes to chunk boundaries.

When a document is updated, obsolete chunks must be removed or reconciled correctly.

For example, if a document previously contained 20 chunks and now contains 12 chunks, the eight obsolete chunks must not remain searchable.

Ensure that repeatedly indexing an unchanged document does not increase the number of indexed chunks.

Do not automatically delete or rebuild an existing production index.

If an index migration or rebuild is necessary, use the existing administrative workflow and provide clear instructions.

## 11. Preserve Keyword Search Behavior

Verify Keyword Search independently.

Both Keyword and Hybrid Search should follow consistent document-level result semantics.

Ensure that the fix does not regress:

- Keyword relevance.
- Hybrid relevance.
- Search mode selection.
- Search mode persistence.
- Category filtering.
- Pagination.
- Highlighting.
- Anonymous or ordinary user search permissions.

Do not introduce an administrator permission requirement for ordinary search operations.

## 12. Performance Requirements

Document-level aggregation must not significantly degrade search performance.

Measure:

- End-to-end search latency.
- Meilisearch request count per search.
- Number of raw chunk hits retrieved.
- Number of unique documents returned.
- Memory usage during aggregation.
- Pagination performance.

Compare representative measurements before and after the fix.

Avoid N+1 document metadata requests.

Avoid repeatedly requesting identical candidate ranges.

Preserve asynchronous execution and cancellation support.

## 13. Automated Regression Tests

Add unit and integration tests using the existing test infrastructure.

Cover at least the following scenarios:

| Scenario | Expected behavior |
|---|---|
| Multiple matching chunks from one document | One document result |
| Multiple documents with matching chunks | One result per document |
| Same filename in different directories | Separate document results |
| Keyword and semantic matches for the same document | One document result |
| Multiple chunks with different rankings | Highest-ranked chunk selected |
| Long document containing many matching chunks | No artificial ranking advantage |
| Page size of 20 with sufficient matching documents | 20 unique document results |
| Consecutive result pages | No duplicate documents across pages |
| Zero matching results | Empty result without exceptions |
| Category filtering | Correct unique document results |
| Missing document identifier | Explicit, safe handling |
| Repeated indexing | No duplicate indexed chunks |
| Document update with fewer chunks | Obsolete chunks removed |
| Document deletion | All related chunks removed |
| Ordinary non-admin user | Hybrid Search remains functional |

Use actual Meilisearch integration tests to validate distinct functionality and pagination behavior.

Mock-only tests are insufficient for verifying search-engine-specific behavior.

## 14. Production Release Verification

Verify the actual published release package.

Run Lantern in the Production environment without forcing `ASPNETCORE_ENVIRONMENT=Development`.

Prepare test documents containing:

- Multiple relevant paragraphs.
- Multiple matching chunks.
- Documents with identical filenames in different directories.
- Documents with different lengths.
- Documents that match both keyword and semantic retrieval.

Execute identical queries using Keyword and Hybrid Search.

Verify that duplicate document results are eliminated while relevant documents remain discoverable.

Test pagination, category filtering, search mode switching, and repeated search submissions.

Verify Windows and Linux release packages where supported by the existing CI infrastructure.

## 15. Prohibited Workarounds

Do not:

- Disable chunk indexing.
- Disable semantic search.
- Replace Hybrid Search with Keyword Search.
- Deduplicate using filenames or titles alone.
- Hide duplicate results using CSS or UI-only filtering.
- Apply deduplication only after pagination.
- Artificially reduce search result counts.
- Retrieve the entire index for every query.
- Introduce administrator credentials into ordinary search requests.
- Automatically delete existing production indexes.
- Introduce unrelated UI redesigns or architectural refactoring.

## 16. Acceptance Criteria

The task is complete when:

1. Hybrid Search returns no duplicate source documents.
2. Multiple matching chunks are correctly aggregated.
3. The highest-ranked matching chunk is used as the representative hit.
4. Search relevance is preserved.
5. Pagination operates consistently on unique documents.
6. Search result counts do not misleadingly represent chunk counts.
7. Different documents with identical filenames remain distinguishable.
8. Reindexing does not introduce duplicate or obsolete chunks.
9. Keyword Search continues to work correctly.
10. Ordinary users can execute Hybrid Search.
11. Search performance remains acceptable.
12. Regression tests pass.
13. The published Production release package is verified.

## 17. Implementation Report

Provide a report containing:

- Confirmed root cause.
- Raw search response analysis.
- Document and chunk identity structure.
- Selected deduplication strategy.
- Reasons for using or not using Meilisearch native distinct functionality.
- Pagination implementation.
- Search result count and facet handling.
- Modified files.
- Index migration requirements, if any.
- Regression tests added.
- Search performance measurements.
- Production release verification results.
- Remaining limitations or unresolved issues.

Clearly distinguish verified findings from suspected causes.

