# Search UX Enhancement — Query-Aware Snippets and Highlighting

## 1. Objective

Improve the search result presentation in Lantern by introducing Google-style query-aware snippets and keyword highlighting.

Currently, search results display an arbitrary excerpt from the source document, which may not explain why the document was returned.

Replace this behavior with relevant excerpts that help users understand the relationship between their query and each search result.

This task is a search UX enhancement, not a search engine redesign.

Preserve the existing search architecture, ranking behavior, document-level deduplication, and indexing pipeline wherever possible.

## 2. Design Principles

The implementation must follow these principles:

- Search results should communicate relevance at a glance.
- Display passages that are related to the current search query.
- Highlight matching search terms using bold text.
- Preserve the original wording of indexed documents.
- Do not generate artificial search explanations.
- Do not require an LLM to generate snippets.
- Keep search result presentation compact and readable.
- Support English, Japanese, and mixed-language documents.
- Preserve search performance.
- Maintain safe rendering of untrusted indexed content.

## 3. Investigate Existing Implementation

Inspect the following areas:

- SearchService and related search services.
- Meilisearch search request construction.
- Meilisearch response deserialization.
- SearchPageItem and related result models.
- Document and chunk indexing models.
- Document-level result aggregation.
- Search result Razor components.
- Search result CSS.
- Existing snippet generation.
- Existing clipboard actions.
- Existing localization resources.

Determine:

1. How the current excerpt is generated.
2. Whether excerpts are taken from the document beginning or a representative chunk.
3. Whether Meilisearch formatted results are already requested.
4. Whether the formatted results are discarded during mapping or aggregation.
5. Whether the selected Meilisearch .NET client supports the required search parameters.
6. Whether document location metadata is already available.

Reuse existing implementations where appropriate.

## 4. Implement Meilisearch Highlighting and Cropping

Prefer native Meilisearch highlighting and cropping functionality over custom keyword matching.

Use the following search parameters where supported by the bundled Meilisearch version and .NET client:

- `attributesToHighlight`
- `attributesToCrop`
- `cropLength`
- `cropMarker`
- `highlightPreTag`
- `highlightPostTag`
- `showMatchesPosition`, when required

The following request illustrates the intended behavior:

```json
{
  "q": "Light",
  "attributesToHighlight": [
    "title",
    "content"
  ],
  "attributesToCrop": [
    "content"
  ],
  "cropLength": 40,
  "cropMarker": "…",
  "highlightPreTag": "<strong>",
  "highlightPostTag": "</strong>"
}
```

This request is illustrative.

Use the actual indexed field names and existing search request architecture.

Use collision-safe highlighting markers or validated match positions in the final implementation.

Preserve existing filters, pagination, ranking parameters, distinct configuration, and hybrid search parameters.

Do not change searchable attributes or ranking rules solely to implement highlighting.

## 5. Preserve Formatted Search Responses

Update the Meilisearch response handling to preserve the `_formatted` object.

Ensure that formatted fields remain available throughout:

1. Meilisearch response deserialization.
2. Search hit conversion.
3. Document-level aggregation.
4. Representative chunk selection.
5. SearchPageItem construction.
6. Search result rendering.

Do not discard the formatted content and replace it with an unrelated document excerpt.

Verify the actual JSON response from Meilisearch.

Do not assume that the existing .NET client automatically maps `_formatted` into application models.

If the client lacks the necessary support, extend the existing response handling using the smallest appropriate change.

## 6. Introduce a Structured Snippet Model

Represent highlighted snippets as structured text segments rather than arbitrary HTML.

The following model is illustrative:

```csharp
public sealed record SnippetSegment(
    string Text,
    bool IsHighlighted
);
```

Extend the existing search result model to provide structured snippet information.

Consider representing:

- Snippet segments.
- Highlighted title segments.
- Highlighted filename segments, if displayed.
- Snippet source.
- Snippet type.
- Representative chunk identifier.
- Source location, if available.

Use existing naming conventions.

Avoid unnecessary duplication of existing search result models.

## 7. Keyword Search Behavior

For Keyword Search:

- Select a passage surrounding the matched query terms.
- Highlight the matched terms.
- Preserve surrounding context.
- Indicate omitted text with an ellipsis.
- Prefer the highest-ranked representative hit.
- Preserve the original text.

For example, the query:

```text
Light
```

Should produce a snippet equivalent to:

```text
…背景以外のオブジェクトには Light Probe を用いる…
```

The matching word `Light` must be displayed in bold.

Do not simply display the first N characters of the document.

Use the actual matching information returned by the search engine.

Avoid implementing a separate substring-based matching algorithm that conflicts with Meilisearch tokenization, prefix matching, synonyms, or typo tolerance.

## 8. Hybrid Search Behavior

Hybrid Search may return documents without literal occurrences of the search terms.

Support the following cases.

### 8.1 Lexical Matches

When the selected hit contains valid query highlights:

- Display the query-aware cropped passage.
- Highlight the matching terms.
- Preserve surrounding context.

### 8.2 Semantic Results Without Lexical Matches

When no literal highlights are available:

- Display an excerpt from the highest-ranked representative chunk.
- Preserve its original wording.
- Do not display an unrelated excerpt from the beginning of the document.
- Do not fabricate highlighted terms.
- Do not generate an artificial explanation using an LLM.

Where reliable retrieval information is available, optionally display a subtle localized label indicating semantic relevance.

Do not infer the actual retrieval mechanism solely from the presence or absence of highlighted words.

Do not display fabricated relevance explanations or misleading confidence percentages.

### 8.3 Title-Only or Metadata-Only Matches

When the query matches the title, filename, or another displayed metadata field:

- Highlight the matching field.
- Display a relevant body snippet when available.
- Otherwise, display a clearly distinguishable document preview.

Do not imply that the body text matched when only metadata matched.

## 9. Integrate With Document-Level Deduplication

Preserve the existing document-level result aggregation.

When multiple chunks belonging to the same document are returned:

- Continue returning one search result per document.
- Preserve the representative chunk selected by the existing ranking strategy.
- Preserve its formatted content and matching information.
- Generate the snippet from that representative chunk.
- Preserve document metadata and source identity.

Do not introduce duplicate document results to display additional matching passages.

Do not change the document ranking merely to obtain a highlighted snippet.

Do not perform additional unbounded search requests for every result.

If native Meilisearch distinct functionality is used, verify that formatted content corresponds to the returned representative hit.

## 10. Snippet Length and Readability

Use a default Meilisearch crop length of approximately 40 words as an initial setting.

Validate this value against actual English and Japanese documents.

The rendered snippet should normally occupy approximately two to four lines.

Ensure that:

- Long documents do not produce excessively large search result cards.
- Japanese text is not truncated at invalid Unicode boundaries.
- Emoji and supplementary Unicode characters remain valid.
- Highlighted segments are not corrupted by truncation.
- Ellipses are not duplicated.
- Whitespace and line breaks are normalized appropriately.
- Search terms are not unnecessarily hidden by visual truncation.

Meilisearch crop length is based on words rather than display characters.

Apply an appropriate additional display-length policy when necessary.

Preserve highlighted portions when applying any additional truncation.

Do not introduce a complicated user-facing snippet configuration system in this phase.

## 11. Safe Rendering

Treat all indexed content as untrusted.

Lantern crawls filesystem documents and external web pages that may contain arbitrary HTML or malicious strings.

Do not directly render raw Meilisearch formatted content using `MarkupString`.

Do not disable HTML encoding.

Use a safe structured representation of highlighted text.

Render ordinary text using normal Blazor encoding and render highlighted segments using application-owned elements such as `strong`.

The following Razor code illustrates the intended approach:

```razor
@foreach (var segment in Result.SnippetSegments)
{
    if (segment.IsHighlighted)
    {
        <strong class="search-highlight">
            @segment.Text
        </strong>
    }
    else
    {
        @segment.Text
    }
}
```

If highlighting markers are used:

- Ensure that marker collisions in source text are handled safely.
- Validate marker boundaries.
- Treat unexpected or malformed markup as plain text.
- Never execute arbitrary HTML attributes or scripts.
- Preserve original document text wherever possible.

If match-position metadata is used, verify its offset representation.

Correctly convert UTF-8 byte offsets to the string indexing representation used by .NET when required.

Add explicit security regression tests.

## 12. Refine the Search Result Component

Improve the visual hierarchy of the existing search result component without redesigning the entire application.

Use the following presentation order as a guideline:

1. Source information or breadcrumb.
2. Document title.
3. Query-aware snippet.
4. Document metadata.
5. Existing result actions.

The document title should remain the primary navigation element.

The snippet should be easy to read and visually subordinate to the title.

Matching terms should be rendered in bold.

Use restrained typography and spacing.

Avoid:

- Large colored highlight backgrounds.
- Excessive borders.
- Excessive badges.
- Prominent numerical relevance scores.
- Large action buttons.
- Unnecessary animations.
- Overly dense metadata.

Preserve existing light and dark themes.

Preserve existing responsive layout behavior.

Ensure that long paths and filenames do not cause horizontal overflow.

Do not change the initial search page unnecessarily.

## 13. Preserve Existing Result Actions

Preserve all existing result actions, including applicable operations for:

- Opening a source URL.
- Opening or accessing a document.
- Copying a URL.
- Copying a file path.
- Copying a directory path.

Ensure that highlighted snippets do not interfere with:

- Text selection.
- Clipboard operations.
- Navigation.
- Keyboard accessibility.
- Existing context menus.

Clipboard operations must continue to use the original source values rather than formatted display strings.

## 14. Source Location Metadata

Inspect whether the current extraction and chunking pipeline preserves source location metadata.

Examples include:

- PDF page number.
- PowerPoint slide number.
- Document section heading.
- Spreadsheet worksheet name.
- Source code line range.
- Web page section heading.

If reliable source location metadata is already available, display it as compact secondary information.

Do not infer page numbers from chunk indexes.

Do not introduce fabricated location information.

If location metadata is not currently available, document the missing capability as a future enhancement.

Do not require a complete indexing schema redesign for this phase.

## 15. Fallback Behavior

Implement predictable fallback behavior for:

- Missing `_formatted` objects.
- Empty document content.
- Missing chunk content.
- Empty search queries.
- Metadata-only matches.
- Semantic matches without keywords.
- Malformed highlight markers.
- Unsupported document formats.

Use the following general priority:

1. Query-aware formatted snippet.
2. Representative matching chunk excerpt.
3. Clearly identified document preview.
4. Available document metadata.

A missing formatted snippet must not cause the search request or result page to fail.

Do not hide otherwise valid search results.

## 16. Performance Requirements

The enhancement should not materially increase search latency.

Prefer obtaining highlighting and cropping information in the existing Meilisearch search request.

Avoid:

- One additional search request per displayed document.
- Reopening source files during search result rendering.
- Downloading source web pages during searches.
- Regenerating embeddings for snippet creation.
- Loading complete documents when a bounded passage is sufficient.
- Excessive response payload sizes.

Measure representative search latency before and after implementation.

Preserve asynchronous execution and cancellation behavior.

## 17. Localization and Accessibility

Support the existing English and Japanese UI localization.

Localize any newly introduced labels, including:

- Semantic relevance.
- Document preview.
- Page and slide location information, if applicable.

Ensure that:

- Highlighting remains visible in light and dark themes.
- Normal text remains readable.
- Color is not the only indication of matching text.
- Keyboard navigation remains functional.
- Screen reader behavior is not degraded.
- Highlighted segments do not introduce unintended whitespace.

Use semantic HTML where appropriate.

## 18. Automated Regression Tests

Add unit, integration, and component-level tests using the existing test infrastructure.

Cover at least the following scenarios:

| Scenario | Expected behavior |
|---|---|
| Query appears near document beginning | Relevant highlighted snippet |
| Query appears near document end | Snippet centered around the match |
| Query appears multiple times | Valid occurrences highlighted within the selected snippet |
| Multiple query terms | Matching terms highlighted |
| Case-insensitive match | Original text casing preserved |
| Prefix match | Engine-provided highlighting preserved |
| Typo-tolerant match | Engine-provided highlighting preserved |
| English and Japanese mixed text | Correct highlighting |
| Japanese query | Readable relevant snippet |
| Unicode supplementary characters | No corrupted text |
| Title-only match | Title highlighted |
| Filename-only match | Filename highlighted when displayed |
| Hybrid lexical match | Highlighted relevant snippet |
| Hybrid semantic-only result | Representative passage without fabricated highlights |
| Multiple matching chunks | One document result |
| Missing formatted content | Safe fallback |
| Empty query | No invalid highlighting |
| Empty document body | Metadata fallback |
| Malformed highlighting markers | Safe rendering |
| Source text contains highlight markers | No incorrect marker interpretation |
| Source text contains HTML | Rendered as safe text |
| Source text contains script elements | No script execution |
| Long source path | No horizontal overflow |
| Search mode switching | Snippets reflect the current query |
| Pagination | Correct snippets on every page |

Include actual Meilisearch integration tests to validate the native highlighting and cropping behavior.

Do not rely exclusively on mocked search responses.

## 19. Production Release Verification

Verify the enhancement using the published release package running in Production.

Prepare representative documents containing:

- English technical documentation.
- Japanese technical documentation.
- Mixed English and Japanese text.
- Long PDF documents.
- PowerPoint documents.
- Multiple matching chunks.
- HTML-like content.
- Source code, where supported.

Execute representative Keyword and Hybrid queries.

Verify that:

- Relevant passages are displayed.
- Search terms are highlighted correctly.
- Semantic results remain understandable without literal keyword matches.
- No duplicate documents are introduced.
- Search mode selection remains available.
- Pagination and filters continue to work.
- Existing clipboard actions remain functional.
- Administrator and ordinary-user search behavior remains correct.
- Untrusted content is rendered safely.

Do not force Development mode.

Preserve the existing release smoke test infrastructure.

## 20. Documentation Updates

Update relevant English and Japanese documentation.

Explain:

- Query-aware snippets.
- Keyword highlighting.
- Semantic-result passages.
- The distinction between keyword matches and semantic relevance.
- Available source location information.

Update search UI screenshots if the repository already maintains screenshots.

Do not claim that semantic snippets provide a complete explanation of the embedding model's ranking decisions.

## 21. Non-Goals

The following items are outside the scope of this phase:

- LLM-generated search summaries.
- Retrieval-Augmented Generation chat.
- New embedding models.
- Search ranking redesign.
- Semantic ratio optimization.
- Cross-encoder reranking.
- Full document preview panels.
- Multiple passage expansion per result.
- Complete search page redesign.
- New user accounts or authorization changes.
- Mandatory index rebuilding.
- Automatic deletion of existing indexes.

## 22. Acceptance Criteria

The implementation is complete when:

1. Keyword Search displays excerpts surrounding actual matching terms.
2. Matching terms are rendered in bold.
3. Matches far from the beginning of a document are presented correctly.
4. Hybrid Search displays relevant representative passages.
5. Semantic-only results do not contain fabricated highlights.
6. Title and metadata matches are presented correctly.
7. Document-level deduplication remains functional.
8. Existing search ranking and pagination behavior is preserved.
9. English and Japanese text is rendered correctly.
10. Indexed HTML and malicious content cannot execute in the browser.
11. Search result cards are compact and readable.
12. Existing clipboard actions remain functional.
13. Search latency remains acceptable.
14. Regression tests pass.
15. The published Production release package is verified.

## 23. Implementation Report

Provide a final implementation report containing:

- Existing snippet generation behavior.
- Selected snippet generation strategy.
- Meilisearch search parameter changes.
- Search result model changes.
- Document-level aggregation changes, if any.
- HTML rendering and security design.
- UI improvements.
- Before-and-after screenshots.
- Modified files.
- Regression test results.
- Search performance measurements.
- Whether index migration is required.
- Production release verification results.
- Remaining limitations.
- Recommended future search UX enhancements.

Keep this implementation focused on improving search result relevance presentation.
