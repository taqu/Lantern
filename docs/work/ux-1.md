# Lantern UX-1 — Query-Aware Snippets and Keyword Highlighting

## 1. Objective

Improve the search result presentation in Lantern by introducing accurate, query-aware snippets and keyword highlighting.

Search results must help users understand why a document is relevant to their search query without requiring them to open every document.

Replace arbitrary document excerpts with relevant passages derived from actual search hits.

The intended user experience is similar to Google Search, where matching terms are emphasized and surrounding text provides meaningful context.

This phase focuses on search result presentation rather than search ranking or indexing architecture.

If query-aware snippets or highlighting have already been partially implemented, inspect and validate the existing implementation before making changes. Complete missing functionality rather than introducing a parallel implementation.

## 2. Design Principles

The implementation must follow these principles:

- Search results should communicate relevance at a glance.
- Snippets should originate from actual matching document content.
- Matching search terms should be displayed in bold.
- Original document wording must be preserved.
- Keyword and Hybrid Search must both provide meaningful snippets.
- Semantic results must not contain fabricated keyword matches.
- Search result presentation must remain compact and readable.
- English, Japanese, and mixed-language content must be supported.
- Indexed content must always be treated as untrusted.
- Existing Lantern branding and functionality must be preserved.
- No external AI service should be required for snippet generation.

Do not generate artificial explanations of search relevance.

## 3. Inspect the Existing Implementation

Before making changes, inspect:

- SearchService and related search services.
- Meilisearch client integration.
- Meilisearch search request construction.
- Search response deserialization.
- SearchPageItem and related result models.
- Document indexing models.
- Chunk indexing models.
- Canonical document identity.
- Document-level deduplication.
- Representative chunk selection.
- Existing snippet generation.
- Existing highlighting implementation.
- Search result Razor components.
- Shared Lantern UI components.
- Existing CSS design tokens.
- Document Access API integration, if present.
- English and Japanese localization.
- Existing unit, integration, and browser tests.

Determine:

1. How the currently displayed snippet is selected.
2. Whether snippets originate from the document beginning or a matching chunk.
3. Whether Meilisearch formatted responses are requested.
4. Whether `_formatted` data is preserved during response deserialization.
5. Whether formatted content is lost during document-level aggregation.
6. Whether Keyword and Hybrid Search use different snippet generation paths.
7. Whether the installed Meilisearch .NET client exposes the required formatting parameters.
8. Whether source location metadata is already available.
9. Whether previously implemented highlighting is safe against untrusted content.

Document the existing behavior before implementing corrections.

## 4. Use Native Meilisearch Highlighting and Cropping

Prefer Meilisearch's native search formatting capabilities over custom substring matching.

Inspect the currently bundled Meilisearch version and client library.

Use the following search parameters where supported:

- `attributesToHighlight`
- `attributesToCrop`
- `cropLength`
- `cropMarker`
- `highlightPreTag`
- `highlightPostTag`
- `showMatchesPosition`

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
  "highlightPostTag": "</strong>",
  "showMatchesPosition": true
}
```

This request is illustrative.

Use the actual indexed field names and existing request construction architecture.

The final implementation must use collision-safe formatting markers or validated match-position metadata.

Do not treat the returned formatting tags as trusted HTML.

Preserve all existing search parameters, including:

- Search query.
- Category filters.
- Access restrictions.
- Semantic ratio.
- Ranking score threshold.
- Embedder configuration.
- Query vectors.
- Distinct configuration.
- Pagination.
- Sorting.

Do not modify ranking behavior solely to implement snippets.

## 5. Preserve Formatted Search Responses

Meilisearch may return formatted fields through the `_formatted` property.

For example:

```json
{
  "id": "document-001-chunk-003",
  "documentId": "document-001",
  "title": "Unity Rendering Guidelines",
  "_formatted": {
    "title": "Unity Rendering Guidelines",
    "content": "…背景以外のオブジェクトには <strong>Light</strong> Probe を用いる…"
  }
}
```

Preserve the relevant formatting information throughout the search pipeline.

The expected data flow is:

```text
Meilisearch Response
        |
        v
Search Hit Deserialization
        |
        v
Document-Level Aggregation
        |
        v
Representative Chunk Selection
        |
        v
Structured Snippet Construction
        |
        v
SearchPageItem
        |
        v
Search Result Component
```

Do not discard `_formatted` information and replace it with unrelated document excerpts.

Verify the actual serialized HTTP requests and returned JSON responses.

If the installed client library does not expose the required formatted fields, extend the existing response handling using the smallest appropriate change.

Do not replace the entire Meilisearch client solely for snippet support.

## 6. Structured Snippet Representation

Represent highlighted text as structured data rather than arbitrary HTML.

The following model is illustrative:

```csharp
public sealed record SnippetSegment(
    string Text,
    bool IsHighlighted
);
```

A search snippet may conceptually contain:

```csharp
public sealed record SearchSnippet(
    IReadOnlyList<SnippetSegment> Segments,
    SearchSnippetKind Kind
);
```

Possible snippet kinds include:

```csharp
public enum SearchSnippetKind
{
    LexicalMatch,
    RepresentativePassage,
    DocumentPreview,
    MetadataOnly
}
```

Adapt these models to the existing Lantern architecture.

Do not introduce redundant models if equivalent types already exist.

Support structured formatting for:

- Document titles.
- Filenames, where applicable.
- Document body snippets.
- Representative chunk excerpts.

Preserve the original unformatted document title and source metadata.

Formatted values must not replace canonical document identifiers, source URLs, filesystem paths, or clipboard values.

## 7. Keyword Search Snippets

For Keyword Search, generate snippets surrounding the actual matching terms.

For the query:

```text
Light
```

And the indexed content:

```text
背景にはLightmapを使用する。
背景以外のオブジェクトには Light Probe を用いる。
動的オブジェクトの間接照明には補間結果を使用する。
```

The snippet should contain the relevant matching passage rather than an arbitrary excerpt from the beginning of the document.

Requirements:

- Highlight actual engine-reported matches.
- Preserve original letter casing.
- Preserve surrounding context.
- Indicate omitted text with an ellipsis.
- Support matches located near the end of a document.
- Support multiple matching terms.
- Support multiple occurrences within the selected passage.
- Preserve relevant punctuation.
- Preserve the original document wording.

Prefer Meilisearch's matching behavior, including supported prefix matching, typo tolerance, and synonyms.

Do not introduce an independent substring matching algorithm that conflicts with the search engine's tokenization or matching behavior.

## 8. Hybrid Search Snippets

Hybrid Search requires different handling because a relevant document may not contain the literal search terms.

### 8.1 Hybrid Results With Lexical Matches

When the representative hit contains valid lexical highlights:

- Display the query-aware cropped passage.
- Highlight matching terms.
- Preserve the original wording.
- Preserve the surrounding context.

Use the same structured rendering mechanism as Keyword Search.

### 8.2 Hybrid Results Without Lexical Matches

When no lexical highlights are available:

- Display the representative passage from the selected matching chunk.
- Preserve the original indexed text.
- Do not highlight unrelated words.
- Do not fabricate matching phrases.
- Do not substitute the beginning of the source document.
- Do not generate an LLM-based relevance explanation.

The representative passage should reflect the actual retrieved chunk whenever this information is available.

Where appropriate, display a subtle localized label such as:

```text
Related passage
```

Only label a result as a semantic match when reliable retrieval metadata establishes that classification.

The absence of highlighting alone does not prove that a result was retrieved exclusively through semantic search.

### 8.3 Preserve Ranking Behavior

Do not change:

- Semantic ratio.
- Ranking score threshold.
- Embedding model.
- Existing ranking rules.
- Search candidate selection.
- Existing document-level ranking.

Snippet generation must not affect whether a document is included in the search results.

## 9. Title and Metadata Matches

A document may match the search query through its title, filename, or other indexed metadata rather than its body.

When a title contains a valid match:

- Highlight the matching title segments.
- Preserve the title's existing link behavior.
- Preserve the original title for accessibility and other application operations.

When only metadata matches:

- Highlight the relevant displayed metadata where supported.
- Display a body excerpt as a preview when available.
- Do not imply that the body excerpt itself contains a matching term.

Do not fabricate body matches when only a title or filename matches the query.

## 10. Document-Level Deduplication

Preserve the existing document-level search result semantics.

When multiple chunks belong to the same source document:

- Return one search result per canonical document.
- Preserve the existing representative chunk selection strategy.
- Preserve the selected chunk's formatted fields.
- Preserve the selected chunk's match-position information.
- Generate the snippet from the appropriate representative hit.
- Preserve document metadata and source identity.

Do not introduce duplicate document results to expose additional matching passages.

Do not change document ranking solely to obtain a more visually attractive snippet.

If a lower-ranked chunk contains a more useful lexical passage, do not substitute it silently in a way that misrepresents the representative search hit.

Multiple matching passage expansion is outside the scope of this phase.

If native Meilisearch distinct functionality is used, verify that returned formatted fields correspond to the representative record.

## 11. Snippet Length and Cropping

Use approximately 40 words as the initial Meilisearch crop-length candidate.

The normal search result snippet should occupy approximately two to four lines on a typical desktop layout.

Validate the actual presentation using English and Japanese documents.

Requirements:

- Avoid excessively long snippets.
- Avoid overly short snippets that remove useful context.
- Preserve matching terms whenever possible.
- Avoid duplicated ellipses.
- Normalize unnecessary whitespace.
- Preserve meaningful punctuation.
- Handle line breaks appropriately.
- Preserve Unicode characters.
- Avoid splitting surrogate pairs or grapheme clusters.
- Avoid cutting formatted segments in invalid positions.

Meilisearch crop length is not necessarily equivalent to the final number of displayed characters.

If an additional application-level length limit is needed, implement it using Unicode-safe text handling.

Do not allow CSS truncation to consistently hide the matching portion of a snippet.

Use existing search configuration conventions if a configurable crop length is introduced.

For example:

```json
{
  "Search": {
    "Snippets": {
      "CropLength": 40
    }
  }
}
```

This configuration structure is illustrative.

Do not introduce unnecessary configuration options.

## 12. Safe Rendering and XSS Protection

All indexed content must be treated as untrusted.

Lantern indexes local files, network documents, source code, and external web pages.

Indexed content may contain:

- HTML elements.
- JavaScript fragments.
- Malicious attributes.
- SVG markup.
- Text resembling highlight markers.
- Malformed Unicode sequences.
- Embedded formatting characters.

Never directly render arbitrary formatted search content using Blazor `MarkupString`.

The following implementation is prohibited:

```razor
@((MarkupString)Result.FormattedContent)
```

Instead, render structured text segments using normal Razor encoding.

For example:

```razor
@foreach (var segment in Result.SnippetSegments)
{
    if (segment.IsHighlighted)
    {
        <strong class="search-highlight">@segment.Text</strong>
    }
    else
    {
        @segment.Text
    }
}
```

Requirements:

- Preserve normal HTML encoding.
- Use application-owned elements for highlighting.
- Prevent arbitrary tags and attributes from executing.
- Validate formatting marker boundaries.
- Handle marker collisions safely.
- Handle malformed formatting data gracefully.
- Prevent accidental interpretation of indexed text as executable markup.

If match positions are used, verify the offset representation returned by the installed Meilisearch version.

Correctly translate byte offsets into the string indexing representation used by .NET when necessary.

Do not assume that UTF-8 byte positions are equivalent to UTF-16 character positions.

Add explicit XSS regression tests for snippets and highlighted titles.

## 13. Search Result UI

Integrate query-aware snippets into the existing Lantern search result components.

Preserve the established Lantern visual identity.

The recommended information hierarchy is:

1. Source information or breadcrumb.
2. Document title.
3. Original file path or source URL.
4. Query-aware snippet.
5. Secondary document metadata.
6. Existing document actions.

Matching terms should be rendered using bold typography.

For example:

```css
.search-highlight {
    font-weight: 700;
    color: inherit;
}
```

Use existing Lantern design tokens and typography.

Avoid:

- Large colored highlight backgrounds.
- Excessive borders.
- Large relevance badges.
- Numerical ranking scores in the normal UI.
- Unnecessary animations.
- Excessive vertical spacing.
- Unrelated search result redesign.

Search snippets should remain visually subordinate to the document title while remaining readable.

Preserve Light, Dark, and System themes where implemented.

## 14. Document Links and Clipboard Operations

Preserve all existing document access functionality.

Where the Document Access API is already implemented:

- Highlighted titles must remain clickable.
- Canonical document access URLs must remain unchanged.
- Inline preview behavior must remain unchanged.
- Download behavior must remain unchanged.
- Existing access restrictions must remain enforced.

Preserve:

- Copy Path.
- Copy Dir.
- Copy URL.
- Download actions.
- Original web document links.

Clipboard operations must continue using original source metadata rather than formatted strings.

Do not introduce highlight markers into copied filesystem paths, URLs, or filenames.

Text selection within snippets must continue to work normally.

Do not modify Document Access authorization as part of UX-1.

## 15. Source Location Metadata

Inspect whether the existing indexing pipeline preserves source location information.

Examples include:

- PDF page number.
- PowerPoint slide number.
- Word section heading.
- Spreadsheet worksheet name.
- Source code line range.
- Web page section heading.

If reliable location metadata is already available for the representative chunk, display it as compact secondary information.

Examples:

```text
PDF · Page 12
PPTX · Slide 24
HLSL · Lines 128–146
XLSX · Sheet: Rendering
```

Do not infer page numbers or line numbers from chunk indexes.

Do not fabricate source location metadata.

If reliable location metadata is unavailable, defer the necessary indexing changes to the dedicated Source Location phase.

Do not require a complete index rebuild solely for UX-1.

## 16. Fallback Behavior

Implement predictable snippet fallback behavior.

Use the following general priority:

```text
Query-aware formatted snippet
        |
        v
Representative matching chunk
        |
        v
Clearly identified document preview
        |
        v
Available document metadata
```

Handle:

- Missing `_formatted` data.
- Empty formatted content.
- Empty document bodies.
- Missing representative chunks.
- Metadata-only matches.
- Semantic results without lexical matches.
- Empty search queries.
- Malformed formatting markers.
- Unsupported source formats.

A missing snippet must not cause a search request to fail.

A formatting error must not remove an otherwise valid search result.

Do not present an arbitrary document preview as evidence of a keyword or semantic match.

## 17. Configuration and Backward Compatibility

Preserve existing search configuration.

If new snippet settings are required:

- Use validated defaults.
- Follow the existing application configuration architecture.
- Preserve explicit user overrides.
- Use consistent defaults in Development and Production.
- Include applicable settings in distributed release configuration.

Existing installations must remain functional without configuration changes.

Preserve:

- Existing document databases.
- Existing document identifiers.
- Existing crawler definitions.
- Existing search indexes.
- Existing embeddings.
- Existing administrator credentials.
- Existing search access policies.

Do not automatically delete or rebuild indexes.

Do not regenerate embeddings solely for highlighting or cropping.

If existing indexed content is insufficient for snippet generation, identify the limitation and document the minimum required migration separately.

## 18. Performance Requirements

Snippet generation must not materially degrade search latency.

Prefer obtaining formatted content through the existing Meilisearch search request.

Avoid:

- One additional search request per displayed document.
- Reopening source files during result rendering.
- Downloading web pages during searches.
- Generating new embeddings for snippets.
- LLM inference for result explanations.
- Loading entire documents when bounded passages are sufficient.
- Unbounded snippet processing.
- Excessively large search response payloads.

Preserve asynchronous execution and cancellation support.

Measure:

- End-to-end search latency.
- Search engine response size.
- Search service processing time.
- Snippet parsing and construction time.
- Number of backend requests per search.
- Memory consumption where practical.

Compare representative measurements before and after implementation.

## 19. Localization

Preserve the existing English and Japanese UI localization.

Localize newly introduced labels where applicable.

Examples:

| English | Japanese |
|---|---|
| Related passage | 関連する文章 |
| Document preview | 文書プレビュー |
| Page | ページ |
| Slide | スライド |
| Lines | 行 |
| Worksheet | ワークシート |

Use existing localization resources and conventions.

Do not translate indexed document content.

Preserve original English and Japanese search terms.

Ensure that mixed-language text is rendered correctly.

## 20. Accessibility

Verify that:

- Highlighted terms remain readable in all supported themes.
- Color is not the only indication of a match.
- Screen readers can read complete snippets naturally.
- Highlighted title segments remain accessible links.
- Text selection remains functional.
- Keyboard navigation remains functional.
- Focus indicators remain visible.
- Browser zoom does not break the result layout.
- Long filenames and paths do not cause horizontal overflow.
- Highlighted segments do not introduce unintended whitespace.

Use semantic HTML where appropriate.

Preserve existing accessibility behavior.

## 21. Regression Fixtures

Create deterministic test documents.

### Fixture A — Mixed English and Japanese Content

```text
Light Light Probe 背景以外のオブジェクトには Light Probe を用いる
```

Query:

```text
Light
```

Expected:

- The document remains discoverable through Keyword Search.
- The snippet contains the relevant passage.
- Engine-reported matches are highlighted.

### Fixture B — Match Near the End of a Document

Create a long document with unrelated introductory content and the following passage near the end:

```text
Dynamic objects receive indirect illumination using Light Probes.
```

Expected:

- The snippet contains the matching passage.
- The unrelated document beginning is not used as the primary snippet.

### Fixture C — Semantic Passage

```text
空間内に配置したサンプル点から間接照明の情報を取得し、動的オブジェクトの位置に応じて補間する。
```

Query:

```text
Light Probe
```

Use controlled semantic retrieval fixtures.

Expected:

- If the document is retrieved by Hybrid Search, its representative passage is displayed.
- No fabricated keyword highlights are introduced.

Do not assume that an arbitrary embedding model will always retrieve this fixture above the configured relevance threshold.

### Fixture D — Title-Only Match

Title:

```text
Light Probe Configuration
```

Body:

```text
This document describes the configuration process.
```

Expected:

- The title contains valid highlights.
- The body is not presented as a lexical match.

### Fixture E — Multiple Matching Chunks

Create a document containing several relevant chunks.

Expected:

- One document-level result.
- A snippet corresponding to the selected representative hit.
- No duplicate documents.

### Fixture F — Untrusted Content

Include text containing:

```html
<script>alert('test')</script>
<img src=x onerror=alert('test')>
<svg onload=alert('test')></svg>
<strong>Light</strong>
```

Expected:

- All source content is treated as untrusted text.
- No script execution.
- No arbitrary HTML injection.
- Only application-generated highlighting elements are rendered as markup.

## 22. Automated Regression Tests

Add or update tests using the existing test infrastructure.

### 22.1 Keyword Search Tests

- Exact keyword match.
- Case-insensitive match.
- Multiple query terms.
- Multiple occurrences.
- Prefix matching.
- Typo-tolerant matching.
- Supported synonym matching.
- Match near document beginning.
- Match near document end.
- Title-only match.
- Filename-only match.
- Body-only match.

### 22.2 Hybrid Search Tests

- Hybrid result with lexical highlights.
- Hybrid result without lexical highlights.
- Representative chunk preservation.
- Multiple chunks belonging to one document.
- Existing relevance threshold behavior.
- Empty Hybrid Search results.
- Search behavior when formatting metadata is unavailable.

### 22.3 Unicode Tests

- English text.
- Japanese text.
- Mixed English and Japanese text.
- Full-width characters.
- Emoji.
- Supplementary Unicode characters.
- Combining characters.
- Unicode-safe cropping.
- Correct match-position conversion.

### 22.4 Security Tests

- HTML injection.
- Script injection.
- Malicious image attributes.
- SVG injection.
- Highlight marker collisions.
- Unbalanced formatting markers.
- Malformed formatted responses.
- Highlighted title injection.

### 22.5 UI Regression Tests

- Highlighted snippets.
- Highlighted document titles.
- Light theme.
- Dark theme.
- Search mode switching.
- Pagination.
- Category filtering.
- Empty results.
- Long snippets.
- Long paths.
- Existing document links.
- Existing clipboard actions.
- Keyboard accessibility.

### 22.6 Meilisearch Integration Tests

Use the actual bundled Meilisearch version to verify:

- Search parameter serialization.
- Native highlighting.
- Native cropping.
- `_formatted` response handling.
- Representative hit selection.
- Distinct behavior where applicable.
- Document-level deduplication.
- Keyword and Hybrid Search compatibility.

Mock-only tests are insufficient for validating search-engine-specific formatting behavior.

## 23. Production Release Verification

Verify the actual published Lantern release package.

Run in Production without forcing:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify Windows and Linux packages where supported by the existing infrastructure.

Test representative documents containing:

- PDF technical documentation.
- PowerPoint presentations.
- Word documents.
- Japanese technical documentation.
- Mixed-language documents.
- Source code.
- Long documents.
- Multiple matching chunks.
- Untrusted HTML-like text.

Verify:

1. Keyword Search displays matching passages.
2. Keyword highlighting is correct.
3. Hybrid Search displays relevant representative passages.
4. Semantic results do not contain fabricated highlights.
5. Duplicate document results are not introduced.
6. Existing relevance thresholds remain effective.
7. Search mode switching remains functional.
8. Pagination and filters remain functional.
9. Document access links remain functional where implemented.
10. Clipboard actions remain functional.
11. Ordinary users can search without administrator permissions.
12. Light and Dark themes remain readable.
13. Untrusted content cannot execute in the browser.

Extend the existing release smoke tests with deterministic formatting verification where practical.

Do not disable or weaken existing release validation.

## 24. Documentation Updates

Update relevant English and Japanese documentation.

Explain:

- Query-aware snippets.
- Keyword highlighting.
- Representative passages in Hybrid Search.
- Title-only and metadata-only matches.
- Snippet fallback behavior.
- Applicable snippet configuration.
- Source location information, if available.
- The distinction between displayed passages and complete ranking explanations.

Update search result screenshots where the repository already maintains screenshots.

Document that a semantic passage is representative retrieved content, not necessarily a complete explanation of the embedding model's ranking decision.

## 25. Non-Goals

The following items are outside the scope of UX-1:

- LLM-generated document summaries.
- LLM-generated relevance explanations.
- Retrieval-Augmented Generation chat.
- Search ranking redesign.
- Semantic ratio optimization.
- Ranking score threshold changes.
- Embedding model replacement.
- Embedding regeneration.
- Cross-encoder reranking.
- Full document preview panels.
- Multiple matching passage expansion.
- New source location indexing architecture.
- PDF page-level navigation.
- Source code line-level navigation.
- Document Access API redesign.
- Authentication redesign.
- Complete search UI redesign.
- Mandatory index rebuilding.

Keep the implementation focused on search result relevance presentation.

## 26. Prohibited Workarounds

Do not:

- Always display the first N characters of a document.
- Replace actual matching passages with unrelated excerpts.
- Fabricate keyword highlights.
- Treat the absence of keywords as proof of semantic retrieval.
- Generate artificial search explanations.
- Render untrusted formatted content through raw MarkupString.
- Disable HTML encoding.
- Change relevance thresholds to improve snippet appearance.
- Disable document-level deduplication.
- Introduce duplicate document results.
- Perform one additional search request per result.
- Automatically rebuild existing production indexes.
- Regenerate embeddings unnecessarily.
- Require administrator privileges for ordinary search.
- Introduce external runtime dependencies.
- Force Development mode.
- Disable existing regression tests.

## 27. Acceptance Criteria

UX-1 is complete when:

- [ ] Keyword Search displays excerpts surrounding actual matching terms.
- [ ] Matching terms are rendered in bold.
- [ ] Matches far from the beginning of a document are displayed correctly.
- [ ] Document title highlighting works correctly.
- [ ] Hybrid Search displays representative matching passages.
- [ ] Semantic results do not contain fabricated highlights.
- [ ] Metadata-only matches are presented accurately.
- [ ] Document-level deduplication remains functional.
- [ ] Existing ranking behavior remains unchanged.
- [ ] Existing relevance threshold configuration remains unchanged.
- [ ] Pagination and category filters remain functional.
- [ ] English and Japanese content is displayed correctly.
- [ ] Unicode-safe cropping is verified.
- [ ] Indexed malicious content cannot execute in the browser.
- [ ] Existing document links remain functional where implemented.
- [ ] Existing clipboard operations remain functional.
- [ ] Lantern branding and themes are preserved.
- [ ] Search latency remains acceptable.
- [ ] Automated regression tests pass.
- [ ] Production release verification succeeds.
- [ ] English and Japanese documentation is updated.

## 28. Implementation Report

Provide a final implementation report containing:

1. Existing snippet generation behavior.
2. Identified limitations in the current implementation.
3. Selected snippet generation strategy.
4. Meilisearch request parameter changes.
5. Formatted response handling.
6. Structured snippet model changes.
7. Keyword Search behavior.
8. Hybrid Search behavior.
9. Representative chunk selection behavior.
10. Document-level aggregation changes, if any.
11. HTML rendering and XSS protection strategy.
12. UI changes.
13. Configuration changes.
14. Modified files.
15. Before-and-after screenshots.
16. Unit test results.
17. Integration test results.
18. Security test results.
19. Search performance measurements.
20. Index migration requirements, if any.
21. Windows and Linux release verification results.
22. Remaining limitations.
23. Recommended follow-up work.

Clearly distinguish verified implementation results from assumptions and untested scenarios.

If an existing feature already satisfies a requirement, report the verification result rather than unnecessarily rewriting it.
