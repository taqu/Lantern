# Lantern UX-7 — Multiple Matching Passages

## 1. Objective

Enhance Lantern by allowing users to inspect multiple relevant passages within a single search result document.

Lantern currently aggregates matching chunks into document-level search results. This prevents duplicate documents from appearing in the ordinary search result list, but it also hides additional relevant passages originating from the same document.

UX-7 must preserve one search result per canonical document while providing an expandable list of additional matching passages.

The feature must support both Keyword Search and Hybrid Search.

Reuse the query-aware snippets introduced in UX-1, relevance configuration established in UX-2, visual design system introduced in UX-3, secure document access introduced in UX-4, document preview introduced in UX-5, and structured source location metadata introduced in UX-6.

Preserve Lantern's local, lightweight, and on-premises architecture.

## 2. Background

Technical documents frequently contain relevant information in multiple locations.

For example, a large rendering presentation may discuss Light Probes on slides 12, 28, and 46.

The existing document-level search result may display only the highest-ranked matching chunk.

Users should be able to inspect the remaining relevant passages without:

- Repeating the original search.
- Opening every source document.
- Downloading large documents.
- Manually navigating through hundreds of pages or slides.
- Receiving duplicate document-level search results.

UX-7 must expose additional relevant passages without compromising ordinary search performance or document-level result semantics.

## 3. Design Principles

The implementation must follow these principles:

- Preserve one ordinary search result per canonical document.
- Preserve the existing representative passage.
- Retrieve additional passages only when requested.
- Preserve actual retrieved content.
- Preserve reliable source location metadata.
- Apply relevance filtering to additional passages.
- Remove duplicate and overlapping passage content.
- Preserve distinct relevant information from the same source location.
- Support multilingual semantic retrieval.
- Preserve exact technical keyword matches.
- Avoid unnecessary query embedding generation.
- Avoid additional requests for every ordinary search result.
- Keep passage retrieval bounded.
- Preserve existing access control policies.
- Treat indexed content as untrusted.
- Avoid mandatory index rebuilding or embedding regeneration.
- Preserve existing Lantern functionality.

Multiple matching passages must not become an unrestricted full-document retrieval mechanism.

## 4. Implementation Stages

Complete UX-7 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| UX-7.1 | Existing retrieval architecture investigation |
| UX-7.2 | Document-scoped passage retrieval |
| UX-7.3 | Passage-level relevance filtering |
| UX-7.4 | Overlap and duplicate passage removal |
| UX-7.5 | Passage models and application interfaces |
| UX-7.6 | Expandable search result interface |
| UX-7.7 | Preview and source navigation integration |
| UX-7.8 | Security, performance, and regression verification |
| UX-7.9 | Documentation and Production release integration |

Reuse existing services wherever they satisfy the requirements.

Avoid unrelated architectural refactoring.

# UX-7.1 — Existing Retrieval Architecture Investigation

## 5. Inspect the Existing Implementation

Before making changes, inspect:

- SearchService.
- Meilisearch client integration.
- Keyword Search request construction.
- Hybrid Search request construction.
- Search configuration models.
- Effective ranking score thresholds.
- Effective semantic ratio.
- Query embedding generation.
- Embedding service integration.
- Canonical document identity.
- Chunk identity.
- Chunk ordering.
- Chunk overlap.
- Meilisearch distinct settings.
- Application-side document deduplication.
- Representative chunk selection.
- SearchPageItem and related models.
- UX-1 snippet generation.
- UX-2 relevance evaluation utilities.
- UX-5 Document Preview Service.
- UX-6 Source Location models.
- UX-6 Chunk Source Span metadata.
- Document access policies.
- Crawler-level access policies.
- Native MCP integration.
- Existing unit, integration, and browser tests.

Determine:

1. Whether document-level deduplication occurs inside Meilisearch or in Lantern.
2. Whether additional chunks are available in the original search response.
3. Whether index-level distinct settings suppress additional chunks.
4. Whether the canonical document ID is filterable.
5. Whether the active Meilisearch version supports request-level distinct control.
6. Whether document-scoped Hybrid Search is supported.
7. Whether original query vectors can be reused.
8. Whether representative passage ranking scores are available.
9. Whether source spans contain sufficient overlap information.
10. Whether source content revisions are available.
11. Whether additional indexed passages require separate authorization.
12. Whether legacy indexed documents contain sufficient metadata for safe passage deduplication.

Do not assume that all additional matching chunks are available from the ordinary document-level search response.

Document the actual retrieval architecture before selecting an implementation strategy.

## 6. Establish Baseline Behavior

Use representative technical documents containing multiple relevant passages.

Capture:

- Original search query.
- Search mode.
- Effective search configuration.
- Raw Meilisearch hits.
- Canonical document identifiers.
- Chunk identifiers.
- Ranking scores.
- Representative passage.
- Source locations.
- Document-level result count.
- Search latency.
- Query embedding request count.

Verify that the existing search result list contains one result per canonical document.

Record the baseline before implementing additional passage retrieval.

# UX-7.2 — Document-Scoped Passage Retrieval

## 7. Retrieval Architecture

Separate ordinary document search from additional passage retrieval.

Conceptual architecture:

```text
Ordinary Search
    |
    v
Ranked Chunk Retrieval
    |
    v
Document-Level Deduplication
    |
    v
Representative Document Results
    |
    | User expands a document
    v
Document-Scoped Passage Search
    |
    v
Passage Relevance Filtering
    |
    v
Overlap and Duplicate Removal
    |
    v
Bounded Matching Passage List
```

Ordinary search must remain responsible for selecting and ranking documents.

Additional passage retrieval must be responsible only for retrieving relevant passages within a selected document.

Expanding a document must not alter the ordinary result ranking.

## 8. Preserve Canonical Document Identity

Use the existing canonical document identifier to scope passage retrieval.

Do not scope retrieval using:

- Document title alone.
- Filename alone.
- Absolute filesystem path alone.
- Directory path.
- Source URL string matching alone.

Different source documents may have identical titles or filenames.

All additional passages must belong to the selected canonical document.

Verify document identity against authoritative application metadata.

Do not treat opaque document identifiers as authorization credentials.

## 9. Document-Scoped Meilisearch Query

Reuse the original search query and effective retrieval configuration.

Apply a mandatory server-generated filter restricting the search to the selected canonical document.

An illustrative Hybrid Search request is:

```json
{
  "q": "Light Probe",
  "filter": "documentId = \"document-001\"",
  "hybrid": {
    "embedder": "configured-embedder",
    "semanticRatio": 0.5
  },
  "rankingScoreThreshold": 0.6,
  "showRankingScore": true,
  "showRankingScoreDetails": true,
  "limit": 30
}
```

This request is illustrative.

Use:

- Actual indexed field names.
- Actual configured embedder.
- Effective semantic ratio.
- Effective relevance threshold.
- Existing query vector handling.
- Existing authorization filters.
- Existing query-aware snippet parameters.

The displayed values are not mandatory final settings.

Construct mandatory filters using trusted server-controlled values and safe filter expression construction.

Do not concatenate arbitrary client-supplied filter expressions into the authorization filter.

Combine the document filter with all applicable existing access restrictions.

## 10. Distinct Configuration

Ordinary search may use Meilisearch distinct processing to return one result per canonical document.

Document-scoped passage retrieval must allow multiple chunks belonging to the selected document to be retrieved.

Inspect the exact behavior of:

- Index-level distinctAttribute.
- Request-level distinct parameters.
- Application-side document aggregation.
- Native multi-search.
- Supported search engine version.

Determine whether distinct processing can be disabled or overridden for a document-scoped query.

Do not assume that omitting a request-level distinct parameter disables an index-level distinct configuration.

Do not assume that passing null removes the existing distinct behavior.

Verify actual behavior using the bundled Meilisearch version.

Never temporarily modify Production index distinct settings while handling an individual request.

Do not introduce a global index setting race between ordinary search and passage retrieval.

If the existing distinct architecture prevents document-scoped retrieval, evaluate the smallest safe architectural adjustment.

Potential approaches include:

1. Reusing the existing raw chunk search path.
2. Using a supported request-level distinct mechanism.
3. Adapting existing application-side document aggregation.
4. Introducing a separately designed chunk retrieval index only when necessary.

Do not duplicate the entire indexed corpus or rebuild Production indexes without demonstrating that simpler approaches are insufficient.

Report any required architectural change explicitly.

## 11. Filterable Document Identity

Verify that the canonical document identifier can be used as a Meilisearch filter.

If the field is not currently filterable, evaluate the minimum required settings change.

Requirements:

- Preserve existing filterable attributes.
- Preserve the current index primary key.
- Preserve existing search settings.
- Preserve existing embeddings where possible.
- Wait for applicable indexing tasks to complete.
- Avoid unnecessary changes to unrelated index settings.

Determine whether adding a filterable attribute triggers internal reindexing in the bundled Meilisearch version.

Do not assume that a settings update is computationally free.

Do not silently delete and recreate the index.

## 12. Preserve Original Search Context

Additional passage retrieval must use the search context associated with the selected result.

Preserve applicable values:

- Original query.
- Search mode.
- Selected category.
- Mandatory access restrictions.
- Effective semantic ratio.
- Effective ranking score threshold.
- Embedder identity.
- Query vector.
- Search configuration revision.
- Selected canonical document.
- Representative chunk identifier.

Use validated server-owned search context wherever practical.

If search context identifiers are introduced:

- Bind them to the appropriate authorization scope.
- Apply an expiration policy.
- Bound storage requirements.
- Prevent cross-user context access.
- Invalidate incompatible contexts after relevant configuration changes.

Do not trust arbitrary client-supplied relevance or authorization parameters.

If the original search context is no longer available, require a safe refresh or reconstruct the search using validated current configuration.

Do not silently execute a materially different search.

## 13. Query Embedding Reuse

For Hybrid Search, reuse the original query embedding when possible.

Do not regenerate the same query vector every time a user expands a document.

Evaluate existing query embedding cache infrastructure.

If a bounded cache is required, account for:

- Exact effective query text.
- Embedding model identity.
- Embedding model revision.
- Pooling configuration.
- Tokenization and preprocessing configuration.
- Embedding compatibility fingerprint.

Where applicable, also account for authorization boundaries when caching search context or retrieved content.

Do not introduce unbounded caches.

If native Meilisearch query embedding generation does not expose reusable query vectors, document the limitation and measure the resulting overhead.

Do not claim vector reuse unless it is verified.

Do not modify embedding generation solely to support an unnecessary caching abstraction.

## 14. Lazy Passage Retrieval

Additional passages must be loaded lazily.

The ordinary search result page must not automatically execute one additional passage search per displayed document.

On document expansion:

1. Validate the selected document and search context.
2. Retrieve a bounded number of matching candidates.
3. Apply passage relevance policy.
4. Remove duplicate and overlapping candidates.
5. Return a bounded passage list.
6. Update only the expanded search result.

If the user collapses the result while retrieval is running, cancel unnecessary processing where supported.

A passage retrieval failure must not cause the ordinary search page to fail.

# UX-7.3 — Passage-Level Relevance Filtering

## 15. Passage Ranking

Preserve the actual search engine ranking of retrieved passage candidates.

Do not rank passages solely by:

- Page number.
- Slide number.
- Chunk sequence.
- Number of literal keyword occurrences.
- Passage length.
- File size.

Use the ranking behavior established by the existing Keyword and Hybrid Search implementations.

Apply stable deterministic ordering for equal-ranked candidates where practical.

Do not interpret ranking scores as probabilities of correctness.

## 16. Keyword Search Passages

For Keyword Search:

- Use the original lexical search query.
- Preserve the engine's matching semantics.
- Preserve supported prefix matching.
- Preserve supported typo tolerance.
- Preserve supported synonym matching.
- Preserve query-aware snippets.
- Preserve actual highlighted terms.

Do not replace Meilisearch matching with an independent substring-based retrieval algorithm.

If the document matches only through its title or metadata, do not classify every body chunk as a matching passage merely because the same title is repeated in each indexed record.

Distinguish document metadata matches from actual passage-body matches.

Where necessary, evaluate body-specific search attributes for additional passage retrieval.

Do not modify the ordinary Keyword Search configuration unintentionally.

## 17. Hybrid Search Passages

For Hybrid Search:

- Preserve the effective embedder.
- Preserve the effective semantic ratio.
- Preserve the validated UX-2 relevance policy.
- Retrieve meaningful semantic passages.
- Preserve cross-language retrieval.
- Display actual indexed text.
- Avoid fabricated lexical highlights.

A relevant Japanese passage may be retrieved for an English query without containing the literal query terms.

For example:

```text
Query:
Light Probe

Relevant passage:
空間内に配置したサンプル点から間接照明の情報を取得し、
動的オブジェクトの位置に応じて補間する。
```

Such a passage must remain eligible when its retrieval relevance satisfies the configured policy.

Do not require literal keyword matches for every Hybrid Search passage.

Do not label a result as exclusively semantic unless the available retrieval metadata supports that conclusion.

## 18. Passage Relevance Threshold

Reuse the validated UX-2 relevance threshold as the initial Hybrid passage retrieval policy.

A separate passage threshold may be introduced if evaluation demonstrates a need for stricter filtering.

Conceptual configuration:

```json
{
  "Search": {
    "MatchingPassages": {
      "RankingScoreThreshold": null
    }
  }
}
```

A null value may indicate inheritance from the effective Hybrid Search configuration.

Requirements:

- Validate configured threshold values.
- Preserve existing administrator overrides.
- Do not silently weaken the existing Hybrid relevance policy.
- Avoid returning irrelevant passages merely to fill a configured passage count.
- Preserve useful multilingual semantic matches.
- Select any new defaults using the UX-2 evaluation framework.

If the original document-level search and document-scoped search produce differently calibrated scores, investigate the difference before comparing scores across requests.

Do not assume that ranking scores from separate search requests are always directly comparable.

Use native relevance filtering where supported.

## 19. Relative Relevance Filtering

Evaluate optional relative relevance filtering only if an absolute threshold proves insufficient.

Potential approaches include:

- Score difference from the best passage in the document-scoped retrieval.
- Minimum relative relevance within the same search response.
- A validated relevance drop-off strategy.

Any such strategy must be justified by measured results.

Do not compare scores from differently configured searches without establishing comparability.

Do not use relative filtering as a substitute for correcting invalid embedding generation.

Keep the initial implementation simple.

If absolute filtering provides acceptable quality, do not introduce additional heuristics.

## 20. Low-Information Passages

Preserve the low-information content policy established in UX-2.

Examples of potentially irrelevant passages include:

```text
最後に 御清聴ありがとうございました
動画:
デモ デモ 2
Libre Writer
test 無題１
```

Do not reintroduce previously identified semantic noise by using a weaker threshold for additional passages.

Do not implement filename blacklists.

Do not implement query-specific exclusions.

Do not remove meaningful short technical content solely because of its length.

Examples of valid short passages include:

```text
BRDF
LTC
Light Probe
SV_Position
光源
```

A document may contain only one meaningful matching passage.

In such cases, return only that passage rather than adding unrelated content.

# UX-7.4 — Overlap and Duplicate Passage Removal

## 21. Duplicate Passage Problem

Chunk overlap can cause the same source passage to appear in several matching chunks.

For example:

```text
Chunk A:
Lines 100–150

Chunk B:
Lines 125–175

Chunk C:
Lines 150–200
```

These chunks may contain the same relevant text near their overlapping boundaries.

Displaying every retrieved chunk independently may create repetitive search results.

UX-7 must identify overlapping source content and produce a compact list of distinct useful passages.

Do not confuse chunk identity with source passage identity.

## 22. Source Span-Based Deduplication

Use structured source provenance introduced in UX-6.

Prefer deduplication based on:

- Canonical document identifier.
- Content revision.
- Original source block identifier.
- Original source text range.
- Verified source spans.
- Reliable line-range coordinates.
- Other reliable format-specific source positions.

Do not directly compare chunk-local character offsets between different chunks.

Chunk-local offsets must first be mapped to a common original source coordinate system.

If UX-6 currently provides only block-level provenance, use the supported granularity and document the limitation.

Do not invent original character positions.

The same source block may contain multiple distinct relevant passages.

A shared block identifier alone is not sufficient to prove duplicate passage content.

## 23. Overlap Measurement

Where reliable common source coordinates exist, calculate source overlap.

A potential measure is:

```text
OverlapRatio(A, B) =
    Length(Intersection(A, B))
    / Min(Length(A), Length(B))
```

For example:

```text
Passage A: Lines 100–150
Passage B: Lines 125–175
```

Using inclusive line ranges:

- Length of A: 51 lines.
- Length of B: 51 lines.
- Intersection: 26 lines.
- Overlap ratio: approximately 0.510.

This formula is illustrative.

For discontinuous source spans, calculate overlap using actual span intersections and unions.

Do not calculate overlap from a misleading continuous bounding range.

Do not compare ranges from different worksheets or unrelated source blocks as if they occupy the same coordinate space.

Do not use page-number equality alone as proof that two passages are duplicates.

## 24. Duplicate Detection Policy

Classify passage candidates conservatively.

Potential categories:

1. Identical indexed chunk.
2. Identical original source passage.
3. Substantially overlapping source passage.
4. Adjacent but distinct passage.
5. Repeated text at different source locations.
6. Unrelated passage.

Requirements:

- Remove identical chunk duplicates.
- Remove verified duplicate source passages.
- Evaluate substantial source overlap.
- Preserve distinct useful passages on the same page.
- Preserve distinct useful passages on the same slide.
- Preserve meaningful repeated references at different source locations where appropriate.

Do not collapse every passage from the same page into one result.

Do not collapse every passage with the same heading into one result.

Do not globally remove repeated technical terms.

## 25. Greedy Passage Selection

A simple initial strategy is to process candidates in relevance order.

Conceptual pseudocode:

```text
selected = []

for candidate in rankedCandidates:
    if candidate does not satisfy relevance policy:
        continue

    if candidate duplicates an already selected passage:
        continue

    if candidate substantially overlaps an already selected passage:
        evaluate whether it contributes distinct relevant content

        if it does not:
            continue

    selected.add(candidate)

    if selected.count reaches configured limit:
        break
```

Prefer the higher-ranked representative when candidates contain substantially the same source content.

Preserve the original representative passage from the ordinary document-level search.

If that passage belongs to an overlap group, retain its identity or a verified reference to it.

Avoid transitive overlap collapse that incorrectly combines a chain of chunks into one excessively large passage.

Do not merge an entire document merely because neighboring chunks overlap.

## 26. Optional Passage Merging

Passage merging is optional.

Implement it only when reliable source provenance and measured usability benefits justify the additional complexity.

If merging is introduced:

- Merge only compatible source regions.
- Preserve original source order.
- Preserve exact original wording.
- Remove verified duplicate overlapping content.
- Preserve source location metadata.
- Preserve original constituent chunk identifiers.
- Bound the resulting passage length.
- Preserve valid highlighting.
- Do not fabricate missing intermediate text.

A merged passage must retain a clearly defined ranking policy.

For example, the highest-ranked constituent candidate may determine display order.

Do not add individual ranking scores together.

Do not count merged constituent chunks as independent matching passages.

If safe merging cannot be guaranteed, prefer selecting the best non-duplicated candidate.

## 27. Fallback Deduplication

Legacy indexed records may lack precise source spans.

Use conservative fallback behavior.

Preferred order:

1. Identical chunk identifier.
2. Verified original source range.
3. Verified source block mapping.
4. Exact content equality within compatible source locations.
5. Conservative text-overlap detection, if validated.

Do not use a cryptographic text hash alone to assume that identical text at two different source locations represents the same occurrence.

Do not use page or slide equality as the only deduplication rule.

When reliable overlap information is unavailable, preserve potentially distinct passages rather than incorrectly removing useful content.

Document reduced deduplication precision for legacy records.

## 28. Overlap Threshold Configuration

If an overlap ratio threshold is introduced, make it configurable.

An illustrative setting is:

```json
{
  "Search": {
    "MatchingPassages": {
      "OverlapThreshold": 0.7
    }
  }
}
```

The value 0.7 is an initial evaluation candidate.

It is not a mandatory final threshold.

Evaluate overlap thresholds using controlled source-span fixtures.

Consider:

- Duplicate removal effectiveness.
- Preservation of distinct relevant content.
- Short technical passages.
- Nested source ranges.
- Long overlapping chunks.
- Multiple relevant occurrences within one page.
- Discontinuous source spans.
- Legacy metadata limitations.

Do not adopt an arbitrary overlap threshold without verification.

# UX-7.5 — Passage Models and Application Interfaces

## 29. Matching Passage Model

Introduce or extend a structured passage model.

The following C# model is illustrative:

```csharp
public sealed record MatchingPassage(
    string PassageId,
    string DocumentId,
    IReadOnlyList<string> ChunkIds,
    IReadOnlyList<SnippetSegment> Snippet,
    IReadOnlyList<SourceLocation> SourceLocations,
    double? RankingScore,
    int RelevanceRank,
    bool IsRepresentative
);
```

Reuse the existing:

- Canonical document identity.
- Snippet segment representation.
- Source location model.
- Source span model.
- Preview capability model.

Do not introduce duplicate versions of established domain types.

Keep internal ranking diagnostics separate from normal UI presentation.

Do not expose unnecessary source provenance or vector data to ordinary users.

## 30. Matching Passage Result

A passage retrieval response may conceptually contain:

```csharp
public sealed record MatchingPassageResult(
    string DocumentId,
    IReadOnlyList<MatchingPassage> Passages,
    int ReturnedPassageCount,
    bool HasMoreCandidates,
    bool IsTruncated
);
```

Adapt the response model to the existing architecture.

Distinguish:

- Number of retrieved chunk candidates.
- Number of accepted distinct passages.
- Number of displayed passages.
- Number of additional candidates, if known.
- Whether configured limits were reached.

Do not report raw chunk counts as distinct matching passage counts.

Do not claim an exact total unless the complete relevant candidate population has been evaluated using the same deduplication policy.

## 31. Matching Passage Service

Introduce or extend an application service responsible for document-scoped passage retrieval.

Suggested name:

```text
MatchingPassageService
```

Responsibilities:

- Search context validation.
- Document identity validation.
- Authorization.
- Document-scoped search construction.
- Query vector reuse.
- Passage candidate retrieval.
- Relevance filtering.
- Duplicate detection.
- Source overlap detection.
- Snippet construction.
- Response limit enforcement.

Keep retrieval and authorization logic outside Razor components.

Reuse existing search services and request builders.

Do not implement a second independent Hybrid Search pipeline.

## 32. Application Endpoints

Introduce a dedicated endpoint only if required by the existing Blazor architecture.

An illustrative route is:

```http
POST /api/search/documents/{documentId}/passages
```

A conceptual request may contain:

```json
{
  "searchContextId": "opaque-search-context-id",
  "representativeChunkId": "chunk-003"
}
```

Adapt the implementation to existing application conventions.

An internal application service call may be preferable when the existing interactive server architecture does not require an additional HTTP endpoint.

Requirements:

- Validate document identity.
- Validate search context ownership.
- Validate representative chunk ownership.
- Enforce existing authorization.
- Enforce request and response limits.
- Support cancellation.
- Prevent arbitrary filter injection.
- Prevent arbitrary index selection.
- Prevent arbitrary query-vector injection.
- Preserve reverse proxy and PathBase compatibility where applicable.

Do not expose privileged Meilisearch credentials.

## 33. Configuration

Introduce or extend a matching passage configuration model.

An illustrative configuration is:

```json
{
  "Search": {
    "MatchingPassages": {
      "Enabled": true,
      "InitialPassageCount": 3,
      "MaxPassagesPerDocument": 10,
      "CandidateLimit": 30,
      "RankingScoreThreshold": null,
      "OverlapThreshold": 0.7,
      "MaxSnippetCharacters": 600,
      "MaxResponseCharacters": 10000
    }
  }
}
```

The numeric values are initial implementation candidates.

Evaluate them against actual search latency, document types, candidate distributions, and UI usability.

Requirements:

- Follow existing options validation conventions.
- Reject invalid ranges.
- Reject non-finite numeric values.
- Preserve existing configuration overrides.
- Document configuration precedence.
- Use consistent defaults in Development and Production.
- Include applicable defaults in distributed release configuration.

Enabling matching passage retrieval must not grant additional content access by itself.

## 34. Candidate and Output Limits

Maintain independent limits for:

- Raw candidate retrieval.
- Accepted distinct passages.
- Individual snippet length.
- Total response size.
- Additional page retrieval, if supported.

For example:

```text
Raw candidate limit: 30
Initial displayed passages: 3
Maximum distinct passages: 10
```

These values are illustrative.

Overlapping candidates may be rejected during processing.

Do not automatically issue unbounded additional search requests to fill the desired passage count.

Return fewer passages when the bounded candidate set contains insufficient distinct relevant content.

Do not weaken relevance thresholds to reach the requested count.

# UX-7.6 — Expandable Search Result Interface

## 35. Ordinary Search Result Presentation

Preserve the existing Lantern search result presentation.

Each document-level result must continue to display:

- Document title.
- Original source path or URL.
- Representative query-aware snippet.
- Representative source location.
- File type.
- Existing document actions.

Do not render every matching chunk by default.

Do not increase ordinary result card height substantially.

Preserve the existing search result count and pagination semantics.

## 36. Matching Passage Expansion Control

Add a compact expansion control to eligible document results.

Suggested labels:

```text
Show matching passages
Hide matching passages
```

If an exact distinct passage count is already available, the control may display:

```text
3 matching passages
```

Do not issue additional requests for every result solely to obtain a passage count.

If the number of matching passages is unknown, use a count-free expansion label.

Do not display speculative counts.

Avoid showing an expansion control when reliable existing metadata establishes that no additional passages can exist.

## 37. Expandable Passage List

When expanded, display a bounded list of distinct matching passages.

Each passage should display:

- Query-aware snippet.
- Available source location.
- Preview action.
- Appropriate source navigation action.
- Optional representative passage indication.

Suggested presentation:

```text
Rendering Architecture.pdf

Representative passage:
背景以外のオブジェクトには Light Probe を用いる。

Page 12

Matching passages:

Page 12 — Best match
背景以外のオブジェクトには Light Probe を用いる。

Page 46
Spherical Harmonicsを使用して間接照明を表現する。

Page 28
Light Probe の配置密度と補間精度の関係について…
```

Avoid displaying the representative snippet twice in the expanded layout.

Either include it as the first passage in the expanded list and suppress its duplicate ordinary presentation, or retain the ordinary representative snippet and display only additional passages beneath it.

Preserve a clear distinction between document-level metadata and passage-level metadata.

Do not repeat the complete document path for every passage.

## 38. Representative Passage

Preserve the original representative passage selected by ordinary search.

Do not silently replace it with another passage after expansion.

If document-scoped retrieval produces a different ranking order:

- Preserve the original representative identity.
- Display additional passages according to the selected passage ordering policy.
- Document any score differences between ordinary and document-scoped retrieval.

Do not change the document's position in the ordinary search result list.

Do not claim that a newly retrieved passage was the original reason the document was selected.

## 39. Passage Ordering

Support relevance order as the default.

Optionally support source order.

### Relevance Order

Display passages according to their established document-scoped ranking policy.

Preserve the representative passage indication.

### Source Order

Display passages according to reliable source ordering.

Examples:

- PDF physical page order.
- Presentation slide order.
- Worksheet order and cell coordinates.
- Original source code line order.
- Logical document block order.

Do not sort locations using their localized display strings.

For example, Page 100 must not incorrectly precede Page 20 due to lexical string ordering.

When source ordering is partially unavailable, use a documented stable fallback.

Changing display order must not regenerate embeddings or execute another search unnecessarily.

## 40. Additional Passage Loading

Display a small initial number of passages.

An optional Show More action may retrieve or reveal additional bounded passages.

If additional server retrieval is implemented:

- Preserve the original search context.
- Preserve document authorization.
- Preserve deterministic candidate processing.
- Avoid repeating already displayed passages.
- Apply the same relevance policy.
- Apply the same overlap policy.
- Respect the maximum per-document passage count.

If all accepted passages have already been loaded, expand the locally available list rather than performing another backend request.

Do not present unlimited document enumeration.

Do not present HasMoreCandidates as proof that more distinct relevant passages exist.

## 41. Empty Passage Results

If no additional relevant passages are found, display a concise localized message.

Suggested label:

```text
No additional matching passages.
```

Preserve the representative search result.

Do not treat this as a search failure.

Do not automatically lower relevance thresholds.

Do not automatically switch search modes.

## 42. Loading and Error States

Support:

- Loading additional passages.
- Passages available.
- No additional matching passages.
- Request cancelled.
- Search context expired.
- Document no longer available.
- Access denied.
- Temporary search service failure.

Keep failures local to the expanded result.

Do not replace the entire search page with an error.

Provide retry actions only when meaningful.

Do not expose internal exception details.

## 43. Expansion State Management

Track expansion state using the canonical document identifier and current search context.

Requirements:

- Allow users to expand and collapse results.
- Preserve current search query.
- Preserve search mode.
- Preserve category filters.
- Preserve result pagination.
- Preserve scroll position where practical.
- Prevent stale responses from replacing newer search results.
- Cancel obsolete requests.
- Bound cached passage data.
- Invalidate state after relevant authorization or content changes.

When the query or search mode changes, invalidate passage results associated with the previous search context.

Do not display passages from an old query under a newly executed search.

# UX-7.7 — Preview and Source Navigation Integration

## 44. UX-5 Document Preview Integration

Integrate individual matching passages with the existing Document Preview panel.

Selecting a passage must open the correct document and focus on the corresponding source content.

Pass the appropriate:

- Canonical document identifier.
- Selected passage identifier.
- Constituent or representative chunk identifier.
- Validated source location.
- Applicable content revision.

Reuse the existing preview services and state management.

Do not introduce a second independent preview panel.

Do not open a separate browser tab merely to display extracted passage content.

## 45. UX-6 Source Location Integration

Preserve source locations for every additional matching passage.

Examples:

```text
PDF · Page 12

PPTX · Slide 79

HLSL · Lines 128–146

XLSX · Lighting · B12:D18

DOCX · Rendering / Light Probe
```

Requirements:

- Preserve structured source locations.
- Preserve multi-location passage ranges.
- Preserve reliable original source order.
- Support authorized source navigation.
- Handle missing source location metadata gracefully.
- Preserve source location precision.
- Do not fabricate page or line numbers.

Use the centralized source location formatting introduced in UX-6.

Do not parse localized display strings to construct navigation requests.

## 46. Multiple Passages on the Same Page

A single page or slide may contain several independent relevant passages.

For example:

```text
Page 12:
Light Probe placement strategy.

Page 12:
Light Probe interpolation algorithm.
```

Both passages may contain distinct useful information.

Do not discard the second passage solely because both share Page 12.

Use available source spans and passage content to determine whether the passages are duplicates.

If precise source ranges are unavailable, preserve the distinct passages and navigate to the same page with the appropriate extracted text context where possible.

## 47. Multi-Location Passages

A matching passage may span several source locations.

For example:

```text
Pages 9–10

Slides 24–25

Lines 128–146
```

Preserve all verified source locations.

When navigating to the passage:

- Prefer a verified precise lexical match location when available.
- Otherwise use the representative source span.
- Do not claim exact semantic match positions without supporting metadata.

For discontinuous source spans, preserve the individual locations rather than constructing an inaccurate continuous range.

## 48. Keyword Highlighting

Reuse UX-1 structured snippet generation.

Requirements:

- Preserve original wording.
- Highlight actual supported lexical matches.
- Preserve Unicode text.
- Preserve technical identifiers.
- Preserve punctuation.
- Preserve safe text rendering.
- Display related semantic passages without fabricated highlighting.

Do not inject application-generated HTML into untrusted passage content.

Do not introduce a separate incompatible highlighting system.

When merged or cropped content changes text offsets, validate highlight boundaries against the final displayed text.

# UX-7.8 — Security, Performance, and Regression Verification

## 49. Passage Retrieval Authorization

Apply authorization independently to additional passage retrieval.

Distinguish:

- Document-level search visibility.
- Representative snippet visibility.
- Additional matching passage visibility.
- Extended extracted document content.
- Original file viewing.
- Original file downloading.

A user who can see a short representative snippet is not automatically authorized to retrieve unlimited indexed document text.

Reuse existing UX-4 and UX-5 access policies.

If additional passage disclosure requires an explicit shared-source policy, enforce that policy.

If authorization cannot be established, deny additional passage retrieval.

Enabling UX-7 must not broaden existing document disclosure permissions.

## 50. Prevent Authorization Bypass

Verify that additional passage retrieval cannot expose unauthorized data through:

- Modified document identifiers.
- Modified chunk identifiers.
- Modified passage identifiers.
- Cross-document source locations.
- Cross-user search context identifiers.
- Arbitrary filters.
- Arbitrary index identifiers.
- Modified search modes.
- User-controlled relevance settings.
- Excessive result limits.
- Repeated passage requests.
- Stale cached responses.
- Revoked source access.

Do not rely on client-side visibility of expansion controls.

Enforce mandatory restrictions in the backend.

Do not use privileged indexing permissions to bypass search or preview authorization.

## 51. Safe Content Rendering

Treat retrieved passage content as untrusted.

Preserve UX-1 rendering protections.

Do not render arbitrary indexed content using raw Blazor MarkupString.

Use structured text segments and normal Razor encoding.

Prevent:

- HTML injection.
- JavaScript injection.
- Malicious SVG.
- Attribute injection.
- Unsafe hyperlinks.
- Invalid highlight marker handling.
- Unapproved remote resource loading.

Source location labels, headings, filenames, and worksheet names must also remain safely encoded.

## 52. Content Revision and Stale Results

Additional passages must correspond to the intended indexed document revision wherever revision metadata is available.

If a document has been recrawled or replaced since the original search:

- Detect the revision difference where possible.
- Avoid combining incompatible source spans.
- Avoid displaying old locations as if they refer to the current source.
- Refresh or invalidate the affected passage data.
- Preserve appropriate user feedback.

Do not combine chunks from incompatible document revisions.

Validate deletion and access revocation against current authoritative metadata.

Do not expose removed content merely because a cached search context still references it.

## 53. Performance Requirements

Ordinary search must not become materially slower because matching passage expansion is available.

Avoid:

- One additional search request per displayed document.
- Eager passage loading.
- One additional database request per candidate.
- One query embedding request per passage.
- Reopening source files during passage retrieval.
- Recrawling documents.
- Re-extracting Office documents.
- Unbounded candidate retrieval.
- Unbounded overlap comparisons.
- Unbounded result buffering.
- Runtime LLM inference.
- Mandatory cross-encoder inference.

Use bounded candidate sets and efficient duplicate detection.

For small bounded candidate sets, a straightforward greedy comparison algorithm may be sufficient.

Do not introduce a complex interval indexing structure unless measurements demonstrate a need.

## 54. Caching and Cancellation

Reuse existing caching infrastructure where practical.

An optional bounded matching passage cache may account for:

- Search context.
- Canonical document identity.
- Content revision.
- Effective search configuration.
- Authorization scope.
- Passage retrieval policy.

Do not cache private passage text across incompatible authorization scopes.

Apply expiration and size limits.

Support cancellation when:

- A document is collapsed.
- Another search is submitted.
- Search mode changes.
- The user navigates away.
- The application is shutting down.

Prevent outdated requests from overwriting current UI state.

## 55. Search Quality Evaluation

Reuse the UX-2 evaluation framework.

Extend it to support passage-level evaluation.

Measure:

- Document-level Precision@K.
- Document-level nDCG@K.
- Passage-level Precision@K.
- Passage-level recall against a fully or explicitly judged fixture set.
- Passage-level nDCG.
- Duplicate passage rate.
- Relevant source location coverage.
- Number of distinct relevant passages retained.
- Number of useful passages incorrectly removed.
- Number of irrelevant passages displayed.

Evaluate both lexical and semantic retrieval.

Use separate judgments for document relevance and passage relevance.

A highly relevant document may contain irrelevant passages.

Do not assume that every chunk in a relevant document is independently relevant.

## 56. Overlap Evaluation

Create controlled fixtures with known source spans.

Example:

```text
Passage A: Lines 100–150
Passage B: Lines 105–145
Passage C: Lines 140–190
Passage D: Lines 250–280
```

Include:

- Identical ranges.
- Contained ranges.
- Partial overlap.
- Adjacent non-overlapping ranges.
- Discontinuous ranges.
- Different passages on the same page.
- Identical text at different source locations.
- Multiple chunks from a single source block.
- Chunks from different document revisions.
- Missing source span metadata.

Measure duplicate suppression and preservation of distinct relevant content.

Do not optimize only for the number of removed candidates.

Removing relevant unique passages is a relevance regression.

## 57. Performance Measurements

Record before-and-after measurements for:

- Ordinary search latency.
- Ordinary result response size.
- Query embedding request count.
- First passage expansion latency.
- Subsequent expansion latency.
- Meilisearch request count.
- Database request count.
- Candidate retrieval time.
- Deduplication processing time.
- Passage response size.
- Memory usage.
- Concurrent expansion behavior.

Report median and P95 latency where practical.

Use representative:

- Small technical documents.
- Large PDF papers.
- Large conference presentations.
- Long source code files.
- Multi-sheet spreadsheets.
- Japanese documents.
- Mixed-language documents.

Do not fabricate performance measurements.

## 58. UX-2 Relevance Regression

Preserve the validated Hybrid Search configuration.

Do not unintentionally modify:

- Semantic ratio.
- Ranking score threshold.
- Embedder distribution.
- Query embedding generation.
- Embedding model.
- Document-level ranking.
- Candidate selection.
- Existing filtering semantics.

If passage retrieval requires a separate relevance policy, document its relationship to ordinary search.

Do not weaken ordinary search relevance merely to obtain additional passage candidates.

## 59. Native MCP Compatibility

Where Integration-1 is implemented, preserve existing native MCP behavior.

Native MCP may already return multiple chunk-level results from the same document.

Do not force UI-specific passage expansion semantics onto native MCP unnecessarily.

Preserve authorized source location metadata.

Preserve existing:

- MCP index restrictions.
- MCP field exposure policy.
- MCP access modes.
- MCP rate limits.
- MCP credential management.

Do not expose the new matching passage service through MCP automatically.

A future Lantern-specific MCP tool may reuse this service, for example:

```text
get_document_passages
```

Such a tool is outside the scope of UX-7.

Keep the internal service reusable without introducing new public MCP capabilities.

## 60. Branding and Accessibility

Use the UX-3 Lantern design system.

Preserve:

- Light theme.
- Dark theme.
- System theme.
- Existing typography.
- Existing icon system.
- Existing link colors.
- Existing spacing conventions.
- Existing focus indicators.

Expansion controls must:

- Be keyboard accessible.
- Expose their expanded or collapsed state.
- Have understandable accessible names.
- Preserve visible focus.
- Avoid unnecessary layout movement.
- Remain usable at increased browser zoom.

Use appropriate semantic button elements and expansion-state attributes.

Do not rely exclusively on color or icons.

Ensure passage navigation remains understandable to screen reader users.

## 61. Localization

Preserve existing English and Japanese localization.

Suggested labels:

| English | Japanese |
|---|---|
| Matching passages | 関連する箇所 |
| Show matching passages | 関連箇所を表示 |
| Hide matching passages | 関連箇所を閉じる |
| Additional matching passages | その他の関連箇所 |
| Best match | 最も関連する箇所 |
| Related passage | 関連する文章 |
| Relevance | 関連度順 |
| Source order | 文書内の出現順 |
| Show more | さらに表示 |
| Preview this passage | この箇所をプレビュー |
| No additional matching passages | その他の関連箇所はありません |

Use existing localization resources.

Do not translate indexed document content automatically.

Preserve original Japanese and English source headings.

# UX-7.9 — Testing, Documentation, and Release Integration

## 62. Unit Tests

Add unit tests covering:

### Passage Models

- Valid passage representation.
- Multiple source locations.
- Missing source location.
- Representative passage identity.
- Constituent chunk identifiers.
- Bounded response models.

### Relevance Policy

- Inherited relevance threshold.
- Explicit stricter passage threshold.
- Invalid threshold values.
- Semantic passages without lexical matches.
- Metadata-only matches.
- Zero additional relevant candidates.

### Duplicate Detection

- Identical chunk IDs.
- Identical source spans.
- Fully contained source spans.
- Partially overlapping ranges.
- Adjacent distinct ranges.
- Different passages on the same page.
- Identical content at different source locations.
- Missing source spans.
- Discontinuous source spans.
- Different document revisions.

### Ordering

- Relevance ordering.
- Source ordering.
- Numeric page ordering.
- Numeric slide ordering.
- Worksheet and cell ordering.
- Source code line ordering.
- Stable fallback ordering.

### Limits

- Candidate count limit.
- Passage count limit.
- Individual snippet size limit.
- Total response size limit.
- Invalid configuration.

## 63. Meilisearch Integration Tests

Use the actual bundled Meilisearch version.

Verify:

- Document-scoped Keyword Search.
- Document-scoped Hybrid Search.
- Mandatory canonical document filtering.
- Filterable document identifiers.
- Distinct configuration compatibility.
- Retrieval of multiple chunks from one document.
- Preservation of ordinary document-level deduplication.
- Ranking score threshold behavior.
- Semantic ratio behavior.
- Query vector handling.
- Native highlighting and cropping.
- Source location preservation.
- Legacy indexed records.
- Missing source span metadata.

Use isolated test indexes.

Do not modify Production index settings for integration tests.

Verify that concurrent ordinary searches and passage searches do not interfere with each other.

## 64. Representative Test Fixtures

Create deterministic documents for functional and relevance tests.

### Fixture A — Multiple Relevant PDF Pages

A PDF containing relevant Light Probe passages on pages 12, 28, and 46.

Include unrelated pages.

Expected:

- Ordinary search returns one document result.
- The representative passage remains unchanged.
- Expanding the result returns distinct relevant passages.
- Each passage retains its actual page number.
- Unrelated pages are not included merely to fill the passage limit.

### Fixture B — Overlapping Source Code Chunks

A source code file containing overlapping chunks around lines 128–146.

Expected:

- Repeated source text is not presented unnecessarily.
- Distinct relevant code regions remain discoverable.
- Original line numbers remain correct.
- Source code formatting is preserved.

### Fixture C — Multiple Passages on One Slide

A presentation slide containing two separate relevant technical explanations.

Expected:

- Both passages may be returned when they contain distinct useful information.
- The passages are not discarded solely because their slide numbers are identical.

### Fixture D — Multilingual Semantic Retrieval

A document containing:

```text
Light Probe placement.

動的オブジェクトの間接照明には空間内のサンプル点を利用する。

Spherical Harmonicsによる照明情報の補間。
```

Expected:

- Relevant English and Japanese passages remain eligible.
- Semantic passages do not contain fabricated lexical highlights.

### Fixture E — Low-Information Content

A presentation containing:

```text
最後に 御清聴ありがとうございました
動画:
デモ デモ 2
```

Expected:

- Such content is not included as an additional relevant passage unless the actual query and validated relevance judgments justify it.

### Fixture F — Metadata-Only Match

A document whose title matches the query but whose body contains no relevant passage.

Expected:

- The ordinary document result follows existing search semantics.
- Repeated title metadata does not make every chunk an independently relevant body passage.

### Fixture G — Identical Titles

Two different documents with identical filenames and titles.

Expected:

- Expanding one document retrieves only that canonical document's passages.

### Fixture H — Restricted Document

A searchable document that does not permit additional indexed passage retrieval.

Expected:

- Existing authorized search information remains visible.
- Additional passage retrieval is denied.
- Preview and original file access remain restricted.

### Fixture I — Legacy Index

A legacy document containing chunks without precise source spans.

Expected:

- Search remains functional.
- Additional passage retrieval uses conservative deduplication.
- Missing locations are not fabricated.
- No automatic full-index migration is triggered.

## 65. Security Regression Tests

Add direct backend tests covering:

- Unauthorized passage retrieval.
- Disabled matching passage feature.
- Cross-document chunk access.
- Cross-document passage access.
- Invalid search context identifiers.
- Cross-user context access.
- Arbitrary index selection.
- Filter injection.
- Excessive candidate limits.
- Excessive passage limits.
- Invalid relevance configuration.
- Source access revocation.
- Deleted documents.
- Stale authorization caches.
- Stale content revisions.
- Unauthorized preview navigation.
- HTML injection.
- Script injection.
- Malicious highlight markers.
- Sensitive credential exposure.
- Incompatible cached authorization scopes.

Verify actual backend behavior.

Do not rely exclusively on UI tests.

## 66. UI Regression Tests

Verify:

- One ordinary result per canonical document.
- Expansion control visibility.
- Lazy loading behavior.
- Expansion.
- Collapse.
- Loading indicators.
- Error handling.
- Empty additional passage results.
- Representative passage preservation.
- Matching passage highlighting.
- Source location labels.
- Duplicate passage removal.
- Relevance ordering.
- Source ordering, if implemented.
- Show More behavior, if implemented.
- Passage-specific preview navigation.
- Search query preservation.
- Search mode preservation.
- Category filter preservation.
- Pagination preservation.
- Search result scroll preservation.
- Existing document links.
- Existing download actions.
- Existing clipboard actions.
- Light theme.
- Dark theme.
- System theme.
- Keyboard accessibility.
- Responsive layout behavior.

Test rapid expansion and collapse.

Test search changes while additional passage requests are running.

Verify that obsolete responses cannot overwrite the current search state.

## 67. Configuration Compatibility

Existing Lantern installations must remain functional without mandatory configuration changes.

Preserve:

- Existing document databases.
- Existing canonical document identifiers.
- Existing chunk identifiers.
- Existing search indexes.
- Existing embeddings.
- Existing crawler definitions.
- Existing administrator credentials.
- Existing search relevance settings.
- Existing document access policies.
- Existing preview configuration.
- Existing MCP configuration.

If a required canonical document filter is missing, provide a controlled index settings update.

If additional source provenance is unavailable, provide conservative legacy behavior.

Do not automatically delete or rebuild Production indexes.

Do not regenerate embeddings solely to support additional passage retrieval.

## 68. Production Release Verification

Verify the actual published Lantern release packages.

Test Windows and Linux using existing release infrastructure.

Do not force ASPNETCORE_ENVIRONMENT=Development.

Verify:

1. Lantern starts successfully.
2. Existing indexes remain compatible.
3. Ordinary Keyword Search remains functional.
4. Ordinary Hybrid Search remains functional.
5. Ordinary results remain deduplicated by canonical document.
6. Eligible results provide matching passage expansion.
7. Additional passages are retrieved lazily.
8. Relevant multilingual passages remain discoverable.
9. Overlapping source content is deduplicated correctly.
10. Distinct passages on the same source page remain discoverable.
11. Representative source locations remain correct.
12. Passage-specific document previews work.
13. Existing original document access restrictions remain enforced.
14. Unauthorized additional content cannot be retrieved.
15. Search state remains preserved.
16. Existing clipboard functionality remains operational.
17. Existing MCP behavior remains compatible.
18. Existing relevance settings remain unchanged.
19. Ordinary search performance remains acceptable.
20. Existing branding and themes remain functional.

Preserve existing release smoke tests.

Do not weaken release validation to accommodate UX-7.

## 69. GitHub Actions Integration

Extend existing CI and release validation where practical.

Add deterministic tests covering:

- Document-scoped passage retrieval.
- Multiple chunks from one document.
- Overlap removal.
- Representative passage preservation.
- Source location preservation.
- Passage authorization.
- Candidate and output limits.
- Ordinary search regression.

Use controlled fixtures.

Use deterministic vectors where appropriate.

Do not require:

- External AI providers.
- Microsoft Office.
- LibreOffice conversion.
- External document conversion services.
- Large reference model downloads during ordinary CI runs.

Keep tests bounded.

Clean up temporary indexes, files, and processes.

Preserve release archive generation and artifact publication.

## 70. Documentation Updates

Update English and Japanese documentation.

Suggested locations:

```text
docs/
    en/
        usage/
            matching-passages.md

        development/
            passage-retrieval.md

    ja/
        usage/
            matching-passages.md

        development/
            passage-retrieval.md
```

Adapt paths to existing documentation conventions.

Document:

- Multiple matching passages overview.
- Expanding search results.
- Representative passage semantics.
- Keyword passage retrieval.
- Hybrid passage retrieval.
- Source location navigation.
- Document Preview integration.
- Relevance ordering.
- Source ordering, if implemented.
- Passage limits.
- Duplicate removal.
- Chunk overlap behavior.
- Configuration reference.
- Authorization requirements.
- Legacy index limitations.
- Ranking score limitations.
- Troubleshooting.

Clearly distinguish matching passages from complete document retrieval.

Explain that displayed passage counts may be bounded rather than exhaustive.

Update MkDocs navigation.

Update relevant README sections and screenshots.

## 71. Suggested Source Organization

The following structure is illustrative:

```text
src/
    Lantern.Core/
        Search/
            MatchingPassage.cs
            MatchingPassageResult.cs
            PassageRetrievalOptions.cs

    Lantern.Infrastructure/
        Search/
            DocumentScopedSearchService.cs
            PassageDeduplicator.cs
            SourceSpanOverlapCalculator.cs

    Lantern.Web/
        Services/
            Search/
                MatchingPassageService.cs

        Components/
            Search/
                MatchingPassageList.razor
                MatchingPassageItem.razor
                MatchingPassageToggle.razor

        wwwroot/
            css/
                passages.css

tests/
    Lantern.UnitTests/
        Search/
            MatchingPassages/

    Lantern.IntegrationTests/
        Search/
            MatchingPassages/

scripts/
    evaluation/
        evaluate_passages.py

docs/
    en/
        usage/
            matching-passages.md

    ja/
        usage/
            matching-passages.md
```

Adapt the structure to actual repository conventions.

Do not create every suggested service or component unless it has a clear responsibility.

Reuse existing search request builders, source location models, highlighting components, and preview services.

## 72. Preserve Existing Features

Do not regress:

- UX-1 query-aware snippets.
- UX-1 keyword highlighting.
- UX-2 Hybrid relevance configuration.
- UX-2 embedding correctness.
- UX-3 Lantern branding.
- UX-4 Document Access API.
- UX-5 Document Preview.
- UX-6 Source Location.
- Integration-1 Native MCP integration.
- Keyword Search.
- Hybrid Search.
- Document-level result counts.
- Document-level deduplication.
- Search mode switching.
- Search mode persistence.
- Category filtering.
- Pagination.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing crawler scheduling.
- Existing administrator authentication.
- Existing document access policies.
- English and Japanese localization.

## 73. Non-Goals

The following items are outside the scope of UX-7:

- Replacing Meilisearch.
- Embedding model replacement.
- Embedding model retraining.
- Mandatory cross-encoder reranking.
- Runtime LLM-based relevance judgments.
- AI-generated passage summaries.
- AI-generated relevance explanations.
- Complete document summarization.
- RAG chat.
- Document editing.
- Source file modification.
- New document conversion services.
- Complete source location redesign.
- Desktop Helper implementation.
- Custom URI handlers.
- Custom MCP tools.
- Automatic full-index rebuilding.
- Mandatory full-corpus embedding regeneration.

If advanced reranking is necessary to improve passage quality, propose it as a separate measured follow-up phase.

## 74. Prohibited Workarounds

Do not:

- Display every matching chunk as a separate ordinary document result.
- Disable document-level deduplication.
- Retrieve passages from unrelated canonical documents.
- Temporarily modify global distinct settings during individual requests.
- Automatically execute one passage query per search result.
- Regenerate query embeddings unnecessarily.
- Reopen original files solely to retrieve indexed matching passages.
- Recrawl documents during passage expansion.
- Weaken relevance thresholds to fill passage lists.
- Fabricate keyword highlights.
- Treat repeated title metadata as independent passage relevance.
- Treat identical page numbers as proof of duplicate content.
- Compare unrelated chunk-local offsets as original source coordinates.
- Merge entire documents through transitive chunk overlap.
- Remove distinct relevant passages solely because they overlap partially.
- Fabricate source location metadata.
- Report raw chunk counts as exact distinct passage counts.
- Accept arbitrary client-controlled index names or authorization filters.
- Bypass Document Access or Document Preview policies.
- Expose privileged Meilisearch credentials.
- Render untrusted passages as raw HTML.
- Introduce unbounded candidate retrieval.
- Introduce unbounded passage caches.
- Automatically delete Production indexes.
- Regenerate all embeddings unnecessarily.
- Force Development mode.
- Disable failing regression tests.
- Fabricate performance or relevance measurements.

## 75. Acceptance Criteria

UX-7 is complete when:

### Document-Level Search

- [ ] Ordinary search returns one result per canonical document.
- [ ] Existing document ranking remains unchanged.
- [ ] Existing result counts and pagination remain correct.
- [ ] Existing representative passages remain unchanged.
- [ ] Ordinary search does not eagerly retrieve additional passages.

### Passage Retrieval

- [ ] Eligible results provide a matching passage expansion action.
- [ ] Additional passages are retrieved within the selected canonical document.
- [ ] Keyword passage retrieval works.
- [ ] Hybrid passage retrieval works.
- [ ] Relevant multilingual passages remain discoverable.
- [ ] Existing relevance policies remain effective.
- [ ] Irrelevant candidates are not included merely to fill passage lists.
- [ ] Candidate retrieval and output are bounded.
- [ ] Actual passage counts are distinguished from raw chunk counts.

### Deduplication

- [ ] Identical chunk duplicates are removed.
- [ ] Verified duplicate source passages are removed.
- [ ] Overlapping source content is handled conservatively.
- [ ] Distinct useful passages on the same page remain discoverable.
- [ ] Multi-location passages remain correctly attributed.
- [ ] Missing source spans have predictable fallback behavior.
- [ ] Distinct relevant content is not incorrectly removed.

### Presentation and Navigation

- [ ] Users can expand and collapse matching passages.
- [ ] Relevance ordering works.
- [ ] Source ordering works if implemented.
- [ ] Query-aware snippets remain correct.
- [ ] Keyword highlights remain safe.
- [ ] Individual passage source locations remain correct.
- [ ] Passage-specific Document Preview navigation works.
- [ ] Search state remains preserved.
- [ ] Loading and error states are handled correctly.
- [ ] Stale responses cannot overwrite current results.

### Security

- [ ] Additional passage retrieval independently enforces authorization.
- [ ] Cross-document retrieval is prevented.
- [ ] Existing document access policies remain enforced.
- [ ] Existing preview authorization remains enforced.
- [ ] Search context access is validated.
- [ ] Candidate and response limits are enforced.
- [ ] Untrusted passage content cannot execute in the browser.
- [ ] Security regression tests pass.

### Performance and Compatibility

- [ ] Ordinary search performance remains acceptable.
- [ ] Additional passages are loaded lazily.
- [ ] Query embedding reuse is implemented where supported.
- [ ] Candidate processing remains bounded.
- [ ] Existing indexed records remain usable.
- [ ] Unnecessary reindexing is avoided.
- [ ] Unnecessary embedding regeneration is avoided.
- [ ] Existing MCP behavior remains compatible.
- [ ] Lantern themes and accessibility remain functional.
- [ ] Windows Production release verification succeeds.
- [ ] Linux Production release verification succeeds.
- [ ] English and Japanese documentation is updated.

Do not report UX-7 as complete if additional passage retrieval bypasses document authorization, breaks ordinary document-level deduplication, or systematically removes distinct relevant information.

## 76. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented matching passage capabilities.
- Main usability improvements.
- Selected retrieval architecture.
- Preserved existing functionality.
- Remaining limitations.

### Existing Retrieval Architecture

- Previous document-level aggregation behavior.
- Previous distinct configuration.
- Existing chunk retrieval behavior.
- Existing source span capabilities.
- Existing query embedding handling.
- Identified architectural limitations.

### Passage Retrieval

- Document-scoped search implementation.
- Canonical document filtering.
- Search context management.
- Keyword Search behavior.
- Hybrid Search behavior.
- Query vector reuse.
- Candidate retrieval policy.
- Distinct configuration handling.
- Effective relevance policy.

### Deduplication

- Duplicate detection strategy.
- Source overlap calculation.
- Selected overlap threshold, if applicable.
- Representative passage preservation.
- Optional merging behavior.
- Same-page distinct passage handling.
- Legacy metadata fallback.

### User Interface

- Expansion controls.
- Passage presentation.
- Relevance ordering.
- Source ordering, if implemented.
- Loading and error states.
- Document Preview integration.
- Source location navigation.
- Theme integration.
- Accessibility.

Provide representative before-and-after screenshots.

### Relevance Evaluation

Report measured:

- Ordinary document-level search quality.
- Passage-level precision.
- Passage-level recall where applicable.
- Duplicate passage rate.
- Relevant source location coverage.
- Relevant passages incorrectly removed.
- Irrelevant passages returned.

Include representative before-and-after examples for the Light and Light Probe queries.

### Security Verification

- Passage authorization.
- Canonical document validation.
- Search context validation.
- Cross-document prevention.
- Cache authorization boundaries.
- Stale content handling.
- Safe rendering.
- Security test results.

### Performance

Provide measured results for:

| Metric | Before | After |
|---|---|---|
| Ordinary search median latency | Measured | Measured |
| Ordinary search P95 latency | Measured | Measured |
| Query embedding requests per ordinary search | Measured | Measured |
| Ordinary search response size | Measured | Measured |

Also report:

- First expansion latency.
- Cached expansion latency, if applicable.
- Passage retrieval request count.
- Candidate processing time.
- Deduplication time.
- Passage response size.
- Memory consumption.
- Concurrent expansion behavior.

### Release Integration

- Modified files.
- New configuration settings.
- Index settings changes.
- Migration requirements.
- Re-embedding requirements.
- Unit test results.
- Integration test results.
- UI test results.
- Relevance evaluation results.
- Windows verification.
- Linux verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify remaining limitations and future improvements.

Potential follow-up work includes:

- UX-8 Desktop Helper integration.
- Advanced passage diversification.
- Optional passage reranking.
- Improved source provenance.
- Custom Lantern MCP passage retrieval tools.

Clearly distinguish verified implementation results, design decisions, assumptions, unsupported scenarios, and untested scenarios.

Never fabricate relevance measurements, performance measurements, or test results.
