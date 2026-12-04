# Lantern UX-6 — Source Location and Contextual Navigation

## 1. Objective

Improve Lantern's document search experience by introducing accurate, structured, and navigable source location metadata.

Users must be able to identify where a relevant search passage originates within its source document and navigate directly to that location whenever supported.

UX-1 introduced query-aware snippets and keyword highlighting.

UX-2 improved Hybrid Search relevance.

UX-3 established the Lantern visual identity.

UX-4 introduced secure document access.

UX-5 introduced integrated document previews.

UX-6 extends these capabilities by ensuring that retrieved passages remain associated with their actual source locations throughout document extraction, chunking, indexing, retrieval, and presentation.

The objective is to make Lantern a practical technical knowledge discovery system with reliable source attribution.

Do not fabricate source locations or infer physical document positions from unrelated chunk identifiers.

## 2. Background

Lantern already displays some source location information in existing search results.

Examples include:

- Page 9
- Slide 79
- Sheet: Sheet1

Inspect and extend the existing implementation rather than introducing a competing source location system.

Existing source location metadata may be incomplete, inconsistent across document formats, or insufficient for contextual navigation.

The implementation must establish a consistent representation while preserving format-specific location semantics.

## 3. Design Principles

The implementation must follow these principles:

- Source locations must originate from actual source document structure.
- Location metadata must remain associated with the correct extracted content.
- Chunking must preserve source provenance.
- Search results must use the representative retrieved chunk's location.
- Document previews must navigate to the corresponding source section.
- Missing location information must be handled gracefully.
- Source locations must not be fabricated.
- Existing document identities must remain stable.
- Existing search relevance behavior must be preserved.
- Source location metadata must not introduce semantic embedding noise.
- Existing access control policies must remain enforced.
- Existing installations must remain compatible.
- Migration must be controlled and non-destructive.
- Local and offline operation must remain supported.

## 4. Implementation Stages

Complete UX-6 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| UX-6.1 | Existing source location investigation |
| UX-6.2 | Unified source location model |
| UX-6.3 | Format-specific location extraction |
| UX-6.4 | Chunking and indexing integration |
| UX-6.5 | Search result location presentation |
| UX-6.6 | Contextual document navigation |
| UX-6.7 | Compatibility and migration |
| UX-6.8 | Testing, documentation, and release verification |

Reuse existing functionality wherever it already satisfies the requirements.

Avoid unrelated architectural refactoring.

# UX-6.1 — Existing Source Location Investigation

## 5. Inspect the Existing Implementation

Before making changes, inspect:

- Canonical document models.
- Document repository.
- Document extraction interfaces.
- Extracted content models.
- Structured document blocks.
- Document chunking services.
- Chunk identity generation.
- Chunk ordering.
- Meilisearch indexing models.
- MeilisearchIndexingService.
- Embedding input construction.
- SearchService.
- Search result models.
- Representative chunk selection.
- Document-level deduplication.
- Query-aware snippet generation.
- Document Access API.
- Document Preview Service.
- Existing source location metadata.
- Existing format-specific extractors.
- Native MCP integration.
- English and Japanese localization.
- Existing migration infrastructure.
- Existing unit and integration tests.

Determine:

1. Which document formats currently provide source location metadata.
2. Where location metadata is generated.
3. Whether location metadata is associated with extracted blocks or complete documents.
4. Whether location metadata survives chunk splitting.
5. Whether chunks can span multiple source locations.
6. Whether chunk ordering is preserved.
7. Whether indexed location fields are structured or formatted strings.
8. Whether search result aggregation preserves the representative chunk's location.
9. Whether preview navigation already supports source positions.
10. Whether legacy indexed records lack location metadata.
11. Whether existing extracted content is sufficient for metadata migration.
12. Whether current location metadata affects embedding generation.

Produce a source location capability matrix before implementing changes.

## 6. Establish Current Behavior

Create representative test documents for the supported formats.

Inspect the resulting:

- Extracted content.
- Structured content blocks.
- Generated chunks.
- Source location metadata.
- Indexed records.
- Search results.
- Preview responses.

Identify where source location information is lost or incorrectly transformed.

Do not assume that a displayed page or slide number is correct merely because a value exists.

Compare extracted metadata with the actual source document.

# UX-6.2 — Unified Source Location Model

## 7. Source Location Representation

Introduce or extend a structured source location model.

The model must support format-specific positions without relying on a single overloaded numeric field.

Potential location kinds include:

```csharp
public enum SourceLocationKind
{
    Unknown,
    PdfPage,
    PresentationSlide,
    DocumentSection,
    Paragraph,
    SpreadsheetRange,
    TextLineRange,
    WebSection
}
```

This enumeration is illustrative.

Adapt it to the existing Lantern domain architecture.

Do not replace existing models unnecessarily if they can be extended safely.

## 8. Format-Specific Location Data

Support structured information appropriate to each source format.

Conceptually:

```csharp
public abstract record SourceLocation(
    SourceLocationKind Kind
);

public sealed record PdfPageLocation(
    int StartPage,
    int EndPage
) : SourceLocation(SourceLocationKind.PdfPage);

public sealed record SlideLocation(
    int StartSlide,
    int EndSlide,
    string? SlideTitle
) : SourceLocation(SourceLocationKind.PresentationSlide);

public sealed record LineRangeLocation(
    int StartLine,
    int EndLine
) : SourceLocation(SourceLocationKind.TextLineRange);

public sealed record SpreadsheetLocation(
    string WorksheetName,
    int? StartRow,
    int? EndRow,
    int? StartColumn,
    int? EndColumn
) : SourceLocation(SourceLocationKind.SpreadsheetRange);

public sealed record SectionLocation(
    IReadOnlyList<string> HeadingPath,
    int? ParagraphIndex,
    string? Anchor
) : SourceLocation(SourceLocationKind.DocumentSection);
```

These types are illustrative rather than mandatory implementation signatures.

Use existing serialization and persistence conventions.

Ensure that structured locations can be represented reliably in Meilisearch documents and API responses.

Do not introduce unnecessary polymorphic serialization complexity if a validated structured object is sufficient.

## 9. Source Location Semantics

Define explicit conventions for location values.

Recommended conventions:

| Field | Convention |
|---|---|
| PDF page number | One-based physical page index |
| Presentation slide number | One-based presentation order |
| Source code line number | One-based original source line |
| Text file line number | One-based original source line |
| Spreadsheet row number | One-based original worksheet row |
| Spreadsheet column number | One-based original worksheet column |
| Range boundaries | Inclusive |
| Paragraph index | Explicitly documented convention |
| Unknown value | Null or an explicit Unknown state |

Do not mix zero-based internal indexes with one-based user-facing positions.

If existing internal models use zero-based positions, perform conversion at a clearly defined boundary.

Do not use zero as an unknown page or slide number.

Distinguish physical page indexes from document-defined display labels.

For example, PDF page 12 may have a printed page label of 7.

When both values are available, preserve them separately.

Use the physical page index for browser PDF navigation.

## 10. Source Provenance

Associate extracted content with sufficient provenance to preserve its source location through subsequent processing.

A content block may conceptually include:

```csharp
public sealed record ExtractedContentBlock(
    string BlockId,
    string Text,
    int Sequence,
    SourceLocation? Location
);
```

For chunks that combine or split content blocks, preserve the relevant source spans.

Conceptually:

```csharp
public sealed record ChunkSourceSpan(
    string BlockId,
    int ChunkTextStart,
    int ChunkTextLength,
    SourceLocation Location
);
```

Define and document the offset units.

For application-owned .NET text offsets, UTF-16 code units may be appropriate.

Do not mix these offsets with UTF-8 byte offsets returned by external search APIs without explicit conversion.

Location ranges must refer to actual source content rather than estimated positions.

Preserve enough information to identify the source location of a matching passage within a multi-location chunk.

## 11. Source Location Granularity

Support multiple levels of source location precision.

Examples:

- Document-level location.
- Page-level location.
- Slide-level location.
- Section-level location.
- Paragraph-level location.
- Worksheet-level location.
- Cell-range location.
- Line-range location.

Do not require every document format to provide identical location precision.

If an extractor provides only a worksheet name, preserve the worksheet name without inventing row numbers.

If an extractor provides section headings but no physical pagination, preserve the headings.

Represent missing location details explicitly.

# UX-6.3 — Format-Specific Location Extraction

## 12. PDF Source Locations

Preserve physical PDF page positions during text extraction.

Requirements:

- Assign extracted text to its actual physical page.
- Use one-based physical page numbering in user-facing metadata.
- Preserve available PDF page labels separately.
- Preserve page order.
- Preserve empty-page positions.
- Preserve page ranges for chunks spanning multiple pages.
- Preserve page-level text boundaries where available.

Examples:

```text
Page 9
Pages 9–10
Page 12 · Printed page 7
```

Do not assign page numbers according to the number of successfully extracted pages.

If page 3 contains no extractable text, page 4 must remain page 4.

Do not assume that text extraction order within a multi-column PDF exactly matches its visual reading order.

Document extractor limitations where applicable.

Bounding boxes and visual text-coordinate highlighting are outside the initial scope of UX-6.

## 13. Microsoft PowerPoint Source Locations

Support:

- PPT.
- PPTX.

Preserve presentation structure during extraction.

Requirements:

- Use actual presentation slide order.
- Preserve slide numbers.
- Preserve available slide titles.
- Preserve hidden-slide positions.
- Preserve empty-slide positions.
- Preserve slide-level text boundaries.
- Preserve the association between extracted text and its originating slide.

Do not derive slide numbers from PowerPoint package filenames alone.

Do not assume that package part identifiers correspond to presentation order.

Do not assign slide numbers based on the number of successfully extracted slides.

When speaker notes are indexed, distinguish notes from visible slide content where existing extractors support that distinction.

Examples:

```text
Slide 79
Slide 9 · 間接光の概要
Slides 24–25
Slide 12 · Speaker notes
```

Speaker notes must retain the authorization policy applicable to the underlying source.

Do not introduce additional note extraction solely to provide location metadata.

## 14. OpenDocument Presentation Locations

Support ODP presentation source locations.

Preserve:

- Actual presentation page or slide order.
- Available slide names.
- Available slide titles.
- Extracted text associations.
- Empty-slide positions.

Use consistent user-facing presentation terminology across PPT, PPTX, and ODP.

Do not require conversion to PPTX or PDF to obtain basic slide positions.

## 15. Microsoft Word Source Locations

Support:

- DOC.
- DOCX.

Prefer logical document structure over unreliable physical pagination.

Preserve available:

- Heading hierarchy.
- Section identifiers.
- Paragraph ordering.
- Table locations.
- Bookmark identifiers.
- Explicit page-break information, when meaningful.

Example:

```text
3. Rendering
3.2 Lighting
3.2.1 Light Probe
```

Display a location such as:

```text
Rendering / Lighting / Light Probe
```

Do not fabricate physical page numbers.

Word pagination may depend on fonts, printer settings, rendering engines, and document layout.

Use physical page numbers only when the existing extraction mechanism provides a reliable rendered page mapping.

Do not introduce a full Word rendering engine solely to derive page numbers.

## 16. OpenDocument Text Locations

Support ODT logical document locations.

Preserve available:

- Heading hierarchy.
- Sections.
- Paragraph ordering.
- Bookmarks.
- Table positions.

Use the same conceptual logical-location model used for Microsoft Word where appropriate.

Do not infer physical pages from XML paragraph counts.

## 17. Microsoft Excel Source Locations

Support:

- XLS.
- XLSX.

Preserve:

- Original worksheet name.
- Worksheet order.
- Original row numbers.
- Original column numbers.
- Cell ranges.
- Available table names.
- Existing merged-cell information where relevant.

Use actual source coordinates rather than positions within a compacted extraction result.

For example, if populated cells occur in rows 1 and 100, the second extracted row must retain row number 100.

Examples:

```text
Sheet: Rendering
Rendering · Rows 12–24
Lighting · B12:D18
```

When converting numeric columns to spreadsheet notation, support:

- A
- Z
- AA
- AB
- AZ
- BA

Do not assume that worksheet names are unique across different documents.

Do not merge source locations across worksheets into a single invalid cell range.

If a chunk spans multiple worksheets, preserve the individual worksheet spans.

Do not execute spreadsheet formulas, macros, external references, or embedded objects.

Do not introduce a spreadsheet rendering engine.

## 18. OpenDocument Spreadsheet Locations

Support ODS worksheet locations.

Preserve:

- Worksheet names.
- Actual worksheet order.
- Original row positions.
- Original column positions.
- Available cell ranges.

Account for repeated-row and repeated-cell representations used by OpenDocument formats where applicable.

Do not materialize unbounded numbers of repeated empty rows or cells.

Maintain the actual logical worksheet coordinates.

Apply bounded processing to malformed or excessively large worksheets.

## 19. Source Code Locations

Support line-range metadata for indexed programming languages.

Examples include:

- C.
- C++.
- C#.
- HLSL.
- GLSL.
- Rust.
- Go.
- Python.
- Java.
- JavaScript.
- TypeScript.

Preserve original source line numbers.

Requirements:

- Handle LF line endings.
- Handle CRLF line endings.
- Handle supported legacy line endings.
- Preserve blank lines when calculating positions.
- Preserve indentation.
- Preserve Unicode characters.
- Preserve original source ordering.
- Handle files with and without a trailing newline.
- Handle UTF-8 BOM where supported.
- Handle other supported source encodings.

Example:

```text
Lighting.hlsl
Lines 128–146
```

A chunk beginning after 127 original source lines must start at line 128 even if earlier empty lines or comments were removed from the embedding input.

If preprocessing removes content, retain a mapping to original source positions.

Do not calculate original line numbers from normalized or cropped text unless the mapping is verified.

If symbol metadata already exists, optionally preserve:

- Function name.
- Class name.
- Namespace.
- Struct name.

Do not introduce mandatory language parsers or Tree-sitter dependencies solely for UX-6.

## 20. Plain Text Locations

Preserve line ranges for plain text files.

Use the same original-source line numbering conventions as source code.

Do not discard line positions during whitespace normalization.

Preserve accurate line locations for:

- Blank lines.
- Long lines.
- Mixed-language content.
- Files containing Unicode characters.

When a long original line is split across multiple chunks, all resulting spans must retain the corresponding original line number.

## 21. Markdown Locations

Preserve:

- Heading hierarchy.
- Original source line ranges.
- Available explicit anchor identifiers.
- Code block positions.

Example:

```text
Rendering / Lighting / Light Probe
Lines 72–94
```

Do not assume that generated heading anchors are identical across all Markdown renderers.

Only expose navigable anchors when their target rendering semantics are known.

Preserve original Markdown text safely.

Do not execute embedded HTML.

## 22. Web Document Locations

Preserve logical web page structure where available.

Potential location metadata includes:

- Heading hierarchy.
- Section title.
- Existing HTML element ID.
- Named anchor.
- Paragraph ordering.
- Document fragment identifier.

Example:

```text
Unity Documentation
Lighting / Light Probes
```

When a valid original fragment identifier exists, provide a source URL such as:

```text
https://example.org/documentation#light-probes
```

Requirements:

- Preserve actual source anchor identifiers.
- Use URI-safe fragment construction.
- Preserve the original source URL.
- Validate supported URL schemes.
- Do not invent anchor identifiers from arbitrary headings.
- Do not execute indexed HTML.
- Do not fetch external resources during ordinary preview navigation.

Clearly distinguish indexed section metadata from the current live web page.

The live page may have changed since crawling.

## 23. Research Paper Locations

For PDF-based academic papers, reuse PDF physical page metadata.

Where reliable structured information is already available, preserve:

- Paper section headings.
- Subsection headings.
- Appendix headings.
- Figure captions.
- Table captions.

Example:

```text
Page 7 · 4.2 Specular Lighting
```

Do not infer section hierarchy from unreliable text patterns without validation.

Do not introduce mandatory academic paper parsing services.

Do not require external LLM inference to identify paper sections.

# UX-6.4 — Chunking and Indexing Integration

## 24. Preserve Source Metadata During Chunking

Inspect the existing chunking algorithm.

Determine how it handles:

- Content blocks.
- Maximum chunk sizes.
- Chunk overlap.
- Whitespace normalization.
- Text concatenation.
- Page boundaries.
- Slide boundaries.
- Worksheet boundaries.
- Section boundaries.
- Source code line boundaries.

Ensure that source location metadata survives all relevant transformations.

A chunk must retain provenance for the actual content it contains.

Do not assign every chunk the location of the first extracted block in the document.

Do not assign every chunk the location of the document's final block.

## 25. Chunk Boundary Policy

Prefer preserving natural source boundaries where practical.

Examples:

- PDF pages.
- Presentation slides.
- Spreadsheet worksheets.
- Document sections.
- Source code line ranges.

However, do not blindly redesign the existing chunking strategy.

Small pages or slides may need to be combined, while large pages or slides may need to be split.

Requirements:

- Preserve existing chunk size constraints.
- Preserve meaningful context.
- Preserve source provenance.
- Preserve chunk ordering.
- Preserve existing search relevance where possible.
- Avoid unnecessary changes to embedding input.

If changing chunk boundaries is required, evaluate the impact using the UX-2 relevance evaluation framework.

Do not change chunk sizes or overlap solely to simplify source location presentation.

## 26. Multi-Location Chunks

Support chunks spanning more than one source location.

For example:

```text
Chunk:
Final paragraph of PDF page 9
First paragraph of PDF page 10
```

The chunk must preserve both source locations.

Possible display:

```text
Pages 9–10
```

When reliable match-position information identifies content originating specifically from page 10, the search result may display page 10 as the primary matching location.

Distinguish:

- Complete representative chunk location.
- More precise lexical match location, when available.

For purely semantic matches, do not claim a more precise position than the actual representative source span supports.

Do not reduce a multi-location chunk to an inaccurate single page or slide number.

For discontinuous source locations, preserve individual spans rather than constructing a misleading continuous range.

## 27. Chunk Overlap

Ensure that overlapping chunks retain correct provenance.

If the same source text appears in two overlapping chunks, both chunks must reference the corresponding original location.

Do not increment source positions merely because content is repeated through overlap.

Do not treat repeated overlapping text as different source locations.

Prepare the metadata model so UX-7 can later identify overlapping matching passages.

Do not implement multiple matching passage aggregation during UX-6.

## 28. Normalization and Offset Mapping

Lantern may normalize extracted text before indexing or embedding generation.

Inspect transformations such as:

- UTF-8 normalization.
- Unicode normalization.
- Newline normalization.
- Whitespace normalization.
- Removed control characters.
- Removed headers or footers.
- Removed markup.
- Content trimming.
- Chunk overlap.

Preserve source location mappings across these transformations.

Do not assume that offsets remain unchanged after text normalization.

Where exact character mapping is unavailable, preserve the most accurate reliable block-level or range-level location.

Do not fabricate character-level precision.

## 29. Embedding Input Separation

Source location metadata must remain separate from semantic embedding input unless its semantic value is explicitly justified.

Do not automatically include:

- Page numbers.
- Slide numbers.
- Paragraph indexes.
- Row numbers.
- Column numbers.
- Line numbers.
- Internal block identifiers.
- Source location JSON.
- Administrative provenance metadata.

Preserve the UX-2 embedding input policy.

Meaningful section headings or slide titles may continue to participate in embeddings according to the existing validated configuration.

Adding location-only metadata should not change existing embedding vectors.

## 30. Meilisearch Index Representation

Extend the indexed document model with structured source location metadata.

An illustrative indexed chunk is:

```json
{
  "id": "document-001-chunk-003",
  "documentId": "document-001",
  "title": "Rendering Guidelines",
  "content": "背景以外のオブジェクトには Light Probe を用いる。",
  "chunkSequence": 3,
  "sourceLocation": {
    "kind": "PdfPage",
    "startPage": 9,
    "endPage": 9
  },
  "sourceLocationVersion": 1
}
```

The actual structure must follow existing Lantern conventions and the capabilities of the bundled Meilisearch version.

Requirements:

- Preserve the current primary key.
- Preserve canonical document identifiers.
- Preserve existing chunk identifiers when content and chunk identity remain unchanged.
- Preserve existing vector fields.
- Preserve existing search settings.
- Preserve existing filterable attributes.
- Preserve existing displayed attributes unless an intentional change is required.

Do not configure source location metadata as searchable text by default.

Do not expose unnecessary internal provenance fields through public search or MCP responses.

Use structured metadata for application presentation rather than storing only localized display strings.

## 31. Source Location Schema Versioning

Introduce a lightweight metadata schema version if necessary.

For example:

```text
sourceLocationVersion = 1
```

Use versioning to distinguish:

- Legacy location metadata.
- Current structured metadata.
- Records requiring metadata enrichment.

Missing version information must not make legacy documents unsearchable.

Do not unnecessarily redesign the entire document schema.

Preserve compatibility with existing indexes.

# UX-6.5 — Search Result Location Presentation

## 32. Search Result Mapping

Extend existing search result models with structured source locations.

Preserve:

- Canonical document ID.
- Representative chunk ID.
- Representative passage.
- Ranking score.
- Formatted snippet.
- Source location.
- Source span information where required.
- Existing document actions.

The representative passage and its source location must originate from the same retrieved content.

Do not obtain the displayed location from an unrelated chunk.

Do not use the first indexed chunk as the location source for every document-level result.

## 33. Document-Level Deduplication

Preserve the existing document-level aggregation strategy.

When several chunks match the same document:

- Preserve one ordinary search result per canonical document.
- Preserve the selected representative chunk.
- Preserve its source location.
- Preserve the associated snippet.
- Preserve the existing document ranking.

Do not change representative selection merely because another chunk has more complete location metadata.

If the representative chunk lacks location information, display an appropriate unavailable state or omit the location.

Do not substitute an unrelated page or slide.

## 34. Source Location Display Formatting

Introduce or reuse a centralized source location formatter.

Suggested English labels:

| Location Type | Example |
|---|---|
| PDF page | Page 9 |
| PDF page range | Pages 9–10 |
| Slide | Slide 79 |
| Slide range | Slides 24–25 |
| Line range | Lines 128–146 |
| Worksheet | Sheet: Lighting |
| Spreadsheet range | Lighting · B12:D18 |
| Document section | Rendering / Lighting |
| Web section | Light Probes |

Use structured location metadata as input.

Generate localized display text at the presentation boundary.

Do not persist localized English or Japanese labels as the authoritative metadata.

Format ranges consistently.

Handle single-position ranges without unnecessary duplication.

For example, display Page 9 rather than Pages 9–9.

## 35. Search Result UI Integration

Integrate source location information into the existing Lantern search result components.

Maintain the visual hierarchy:

1. Source information.
2. Document title.
3. Original source path or URL.
4. Query-aware snippet.
5. Source location and document format.
6. Existing document actions.

Use compact typography and the existing Lantern icon system.

A location marker may use an existing icon such as MapPin or LocateFixed.

Make the location actionable only when a corresponding authorized navigation capability exists.

Do not display broken or misleading links for unsupported location types.

## 36. Preserve UX-1 and UX-2

Source location presentation must preserve:

- Query-aware snippets.
- Keyword highlighting.
- Representative semantic passages.
- Existing ranking behavior.
- Hybrid semantic ratio.
- Ranking score thresholds.
- Embedder configuration.
- Document-level deduplication.

Do not change which documents are returned solely to improve source location completeness.

Do not display location metadata as an artificial relevance explanation.

# UX-6.6 — Contextual Document Navigation

## 37. Navigation Architecture

Integrate source locations with the UX-5 Document Preview functionality.

Use structured source location data rather than parsing localized display strings.

The conceptual navigation request should contain:

```text
Canonical Document ID
Representative Chunk ID
Validated Source Location
```

The backend must verify that:

- The requested document exists.
- The requested chunk belongs to the document.
- The requested source location belongs to the document.
- The requested location is supported.
- The current user is authorized to retrieve the relevant content.

Do not allow arbitrary source paths or external URLs to be supplied as navigation targets.

## 38. PDF Page Navigation

When native PDF preview is authorized, navigate to the corresponding physical PDF page.

Example:

```text
/documents/{documentId}/open#page=9
```

Requirements:

- Use the actual physical PDF page number.
- Preserve the existing Document Access API.
- Preserve authorization on file requests.
- Preserve HTTP range support.
- Validate the target page where reliable page-count metadata exists.
- Handle browser-specific PDF fragment behavior.
- Preserve the current search results page.

If the browser does not support the requested embedded page navigation, provide an appropriate fallback.

Extracted text preview should remain available when authorized.

Do not claim that the browser navigated successfully unless the behavior can be verified.

For page ranges, navigate initially to the first relevant page or a more precise verified lexical match location.

## 39. Presentation Slide Navigation

For PPT, PPTX, and ODP, navigate to the corresponding extracted slide content in the Document Preview panel.

Requirements:

- Preserve the actual slide number.
- Display available slide titles.
- Display extracted text associated with the selected slide.
- Support existing previous and next section navigation.
- Preserve the representative matching passage.
- Handle empty or unavailable slides.

Do not attempt to launch Microsoft PowerPoint at a specific slide through an unsupported browser mechanism.

Do not require Office automation.

Full slide image rendering remains outside the scope of UX-6.

## 40. Spreadsheet Navigation

For spreadsheet documents, navigate to the relevant worksheet and available cell range.

Requirements:

- Select the correct worksheet.
- Display the relevant row or cell range.
- Preserve source row numbers.
- Preserve source column identifiers.
- Bound the number of displayed cells.
- Preserve safe extracted values.
- Support worksheet names containing Unicode and spaces.

Do not fetch entire workbooks merely to navigate to a small indexed range.

When only worksheet-level metadata exists, navigate to the corresponding authorized extracted worksheet content without inventing coordinates.

## 41. Source Code Navigation

For source code documents, navigate to the relevant original line range.

Display line numbers where reliable.

Example:

```text
128  float3 EvaluateLighting(
129      Material material,
130      Light light)
131  {
132      return EvaluateBRDF(material, light);
133  }
```

Requirements:

- Preserve indentation.
- Preserve original line numbering.
- Display relevant surrounding lines when available and authorized.
- Highlight actual lexical matches using UX-1-compatible rendering.
- Visually distinguish the requested line range from surrounding context.
- Support returning to the representative matching passage.

Do not confuse a visual line wrap with an original source line break.

Do not count line wrapping in the displayed browser layout as additional source lines.

Do not launch external editors as part of UX-6.

Desktop editor integration belongs to UX-8.

## 42. Logical Section Navigation

For Word, OpenDocument text, Markdown, and web documents, support navigation to logical document sections.

Use reliable identifiers such as:

- Heading hierarchy.
- Section identifier.
- Bookmark.
- Existing anchor.
- Ordered content block identifier.

Preserve the relationship between the source location and actual extracted content.

If several sections have identical headings, use trusted structural identifiers to distinguish them.

Do not rely exclusively on heading text as a unique navigation identifier.

## 43. External Web Fragment Navigation

Where a valid original anchor exists, allow navigation to the original web page fragment.

Requirements:

- Preserve the original URL.
- Safely construct the fragment.
- Preserve query parameters where appropriate.
- Validate HTTP or HTTPS schemes.
- Use existing external navigation security conventions.

Do not assume that a source page's anchor remains available indefinitely.

Provide fallback navigation to the original page.

Do not proxy arbitrary external content through Lantern.

## 44. Preview Navigation State

Extend UX-5 preview state management where necessary.

Track applicable values:

- Selected document ID.
- Representative chunk ID.
- Active source location.
- Representative source location.
- Content revision.
- Active preview tab.
- Loading state.

Support:

- Jump to source location.
- Previous location.
- Next location.
- Return to matching location.

Preserve search query, search mode, category filters, pagination, and search result scroll position.

Cancel obsolete requests when users switch documents or locations rapidly.

Do not allow stale responses to overwrite the current preview.

## 45. Location Capability Handling

Distinguish between:

- Source location available for display.
- Source location available for extracted text navigation.
- Source location available for native document navigation.
- Source location available for external web navigation.

A valid source location does not automatically imply that every navigation mechanism is supported.

For example, a PowerPoint slide number may be available even though native slide navigation is unsupported.

Expose only applicable actions.

# UX-6.7 — Compatibility and Migration

## 46. Legacy Index Compatibility

Existing Lantern indexes may contain:

- Complete source location metadata.
- Partial source location metadata.
- Legacy formatted location strings.
- No location metadata.

Support all these cases safely.

Requirements:

- Existing documents remain searchable.
- Existing snippets remain functional.
- Existing embeddings remain usable.
- Missing location metadata does not cause search failures.
- Legacy locations are converted only when their semantics are reliable.
- Unknown locations remain unknown.

Do not assume that every legacy numeric field uses the same indexing convention.

Do not fabricate metadata during migration.

## 47. Metadata Enrichment Strategy

Determine whether existing documents can be enriched without recrawling.

Use the following preferred order:

1. Existing structured source metadata.
2. Existing persisted extracted content blocks.
3. Existing reliable extraction metadata.
4. Controlled source re-extraction.
5. Controlled recrawling where no other reliable source exists.

If existing extracted text no longer preserves page, slide, or line boundaries, do not guess the missing locations.

Provide a controlled administrative enrichment process when necessary.

Do not automatically recrawl every document when Lantern is upgraded.

## 48. Preserve Embeddings During Metadata Updates

Location-only metadata updates should preserve existing embeddings.

Determine whether updating indexed metadata triggers embedding regeneration in the actual bundled Meilisearch version and configured embedder mode.

Inspect:

- Native document templates.
- Externally supplied vectors.
- Partial document update behavior.
- Existing indexing service behavior.

Do not assume that partial updates automatically preserve all vector fields.

Verify that metadata-only updates:

- Preserve the original chunk content.
- Preserve chunk identifiers.
- Preserve existing vectors.
- Preserve document identities.
- Preserve existing index settings.

If extraction or chunk content changes, determine whether the affected embeddings must be regenerated.

Regenerate only the embeddings whose compatibility or source content has changed.

Do not mix incompatible document and query embeddings.

## 49. Controlled Migration

If migration is required, integrate it with existing administration and job scheduling mechanisms.

Support appropriate:

- Progress reporting.
- Cancellation.
- Error reporting.
- Retry behavior.
- Idempotency.
- Existing crawler scheduling.
- Recovery after interruption.

Prefer crawler-level or bounded batch processing.

Do not delete and recreate the entire Production index.

Do not modify original source documents.

Report the estimated migration scope before starting an expensive operation where practical.

Clearly identify records whose metadata could not be enriched.

## 50. Content Revision and Stale Locations

Source documents may change after indexing.

Associate source locations with the indexed content revision where existing metadata permits.

Potential revision signals include:

- Content hash.
- File modification timestamp.
- Extraction revision.
- Indexing revision.
- Last crawled timestamp.

Use these values according to their actual reliability.

Do not claim that a modification timestamp alone proves content equality.

When the original source has changed:

- Preserve the location as belonging to the indexed revision.
- Indicate that the original document may differ where the discrepancy is detected.
- Avoid claiming guaranteed native navigation to the old location.
- Prefer the corresponding indexed extracted passage when authorized.
- Follow the existing recrawl and indexing lifecycle.

Do not automatically recrawl documents in response to preview navigation.

## 51. Source Deletion and Access Revocation

Preserve existing deletion and authorization policies.

A stale source location must not allow access to:

- Deleted source documents.
- Revoked crawler content.
- Unauthorized original files.
- Unauthorized indexed content.

Validate access against current authoritative application metadata.

Do not treat stored source locations as permanent access capabilities.

# UX-6.8 — Security, Testing, Documentation, and Release Integration

## 52. Authorization Requirements

Source navigation must preserve the existing security boundaries established by UX-4 and UX-5.

Distinguish:

- Search result visibility.
- Source location metadata visibility.
- Extended extracted content access.
- Native document viewing.
- Original document downloading.

A displayed page or slide number must not grant access to the corresponding underlying content automatically.

Apply authorization to every preview and navigation request.

Do not rely on client-side link visibility as a security boundary.

## 53. Validate Navigation Parameters

Validate all externally supplied navigation parameters.

Examples:

- Document identifiers.
- Chunk identifiers.
- Page numbers.
- Slide numbers.
- Section identifiers.
- Worksheet names.
- Cell ranges.
- Line ranges.
- Anchor identifiers.
- Content revision identifiers.

Reject:

- Negative positions.
- Invalid one-based positions.
- Reversed ranges.
- Integer overflow.
- Excessively large ranges.
- Cross-document location requests.
- Arbitrary filesystem paths.
- Arbitrary external URLs.
- Unsupported URI schemes.

Apply configured response and resource limits.

Do not allow a location range to become an unrestricted document retrieval mechanism.

## 54. Safe Metadata Rendering

Treat titles, headings, worksheet names, anchors, and other source metadata as untrusted input.

Use normal Razor encoding.

Prevent:

- HTML injection.
- JavaScript injection.
- Unsafe URI construction.
- Attribute injection.
- Malicious markup.
- Unsafe external resource loading.

Do not render raw untrusted metadata using MarkupString.

Preserve the structured highlighting approach introduced in UX-1.

## 55. Native MCP Integration Compatibility

Where Integration-1 is implemented, preserve source location metadata in authorized MCP search responses.

Potential agent-facing source attribution:

```json
{
  "documentId": "document-001",
  "title": "Rendering Guidelines",
  "sourceLocation": {
    "kind": "PdfPage",
    "startPage": 9,
    "endPage": 9
  }
}
```

This response structure is illustrative.

Requirements:

- Preserve existing MCP index access policies.
- Preserve existing field exposure policies.
- Expose only authorized source metadata.
- Avoid exposing internal provenance fields unnecessarily.
- Do not disclose private filesystem paths when prohibited.
- Preserve structured location values where supported.
- Do not fabricate source citations.

If native MCP does not support the desired response shaping, document the limitation.

Do not introduce custom MCP tools as part of UX-6.

## 56. Performance Requirements

Source location processing must remain lightweight.

Avoid:

- Additional source file reads during ordinary search.
- One additional database request per result.
- One additional Meilisearch request per result.
- Repeated document extraction.
- Repeated query embedding generation.
- Unbounded source span serialization.
- Unbounded worksheet expansion.
- Unbounded location navigation responses.
- Large unnecessary metadata payloads.

Preserve asynchronous execution and cancellation.

Measure:

- Document extraction throughput.
- Chunking throughput.
- Indexing throughput.
- Indexed metadata size.
- Search response size.
- Search latency.
- Preview navigation latency.
- Memory consumption.

Compare representative measurements against the previous implementation.

Report the storage and processing overhead introduced by structured source metadata.

## 57. Accessibility and Branding

Use the existing UX-3 design system.

Preserve:

- Light theme.
- Dark theme.
- System theme.
- Existing typography.
- Existing icon system.
- Existing link styles.
- Existing focus indicators.

Ensure that actionable source locations:

- Are keyboard accessible.
- Have descriptive accessible names.
- Have visible focus indicators.
- Do not rely exclusively on icons.
- Do not rely exclusively on color.
- Remain readable at increased browser zoom.
- Handle long Japanese headings and worksheet names.

Preserve UX-5 preview accessibility behavior.

## 58. Localization

Preserve existing English and Japanese localization.

Suggested translations:

| English | Japanese |
|---|---|
| Page | ページ |
| Pages | ページ |
| Slide | スライド |
| Slides | スライド |
| Line | 行 |
| Lines | 行 |
| Sheet | シート |
| Section | セクション |
| Jump to location | 該当箇所へ移動 |
| Return to matching location | 一致箇所に戻る |
| Location unavailable | 位置情報を利用できません |
| Indexed location | インデックス時の位置 |

Use existing localization resources.

Preserve original source heading text and worksheet names.

Do not automatically translate indexed document content.

## 59. Unit Tests

Add tests for:

### Source Location Models

- Valid page location.
- Valid slide location.
- Valid line range.
- Valid spreadsheet range.
- Valid heading hierarchy.
- Missing location.
- Unknown location kind.
- Invalid ranges.
- Serialization.
- Deserialization.
- Legacy metadata compatibility.

### Location Formatting

- Single page.
- Page range.
- Single slide.
- Slide range.
- Single line.
- Line range.
- Spreadsheet cell ranges.
- Worksheet-only location.
- Nested heading hierarchy.
- English localization.
- Japanese localization.

### Coordinate Conversion

- Zero-based internal index conversion.
- One-based display conversion.
- Spreadsheet column A.
- Spreadsheet column Z.
- Spreadsheet column AA.
- Large valid column indexes.
- Invalid coordinate rejection.

### Text Mapping

- LF.
- CRLF.
- Blank lines.
- UTF-8 BOM.
- Unicode normalization.
- Mixed-language text.
- Supplementary Unicode characters.
- Chunk splitting.
- Chunk overlap.
- Multi-location chunks.

## 60. Format-Specific Extraction Tests

Create deterministic fixtures.

### PDF Fixture

A PDF containing:

- Relevant text on page 9.
- An empty preceding page.
- A passage spanning pages 9 and 10.
- A printed page label different from its physical page number.

Verify that physical page positions remain correct.

### Presentation Fixture

A presentation containing:

- Multiple slides.
- An empty slide.
- A hidden slide.
- Reordered presentation parts.
- Relevant content on slide 79.

Verify that actual presentation order is preserved.

### Word Fixture

A document containing:

- Nested headings.
- Multiple paragraphs.
- Repeated heading names.
- A table.
- Explicit page breaks.

Verify logical section locations without fabricated physical page numbers.

### Spreadsheet Fixture

A workbook containing:

- Multiple worksheets.
- Japanese worksheet names.
- Sparse populated rows.
- Populated columns beyond Z.
- Relevant content in B12:D18.
- Empty rows between populated rows.

Verify that original worksheet coordinates are preserved.

### Source Code Fixture

A long source file containing:

- Blank lines.
- CRLF and LF test variants.
- Comments.
- Unicode text.
- Long lines.
- Relevant code at lines 128–146.
- A chunk boundary within a source line.

Verify original line numbering.

### Markdown Fixture

A document containing:

- Nested headings.
- Repeated headings.
- Code blocks.
- Explicit anchors.
- Mixed-language text.

Verify heading hierarchy and original line ranges.

### Web Fixture

An HTML document containing:

- Nested headings.
- Existing section IDs.
- Repeated headings.
- Missing anchor IDs.
- Unsafe markup.

Verify safe and accurate logical source locations.

## 61. Chunking Regression Tests

Verify:

- Single-location chunks.
- Multi-page chunks.
- Multi-slide chunks.
- Overlapping chunks.
- Multiple chunks from one source block.
- Chunks combining several source blocks.
- Discontinuous source spans.
- Worksheet transitions.
- Whitespace normalization.
- Original line mapping.
- Chunk ordering.
- Stable chunk identity where content is unchanged.

Confirm that source location metadata remains associated with the correct text.

Do not assert that all chunks must belong to exactly one page or slide.

## 62. Meilisearch Integration Tests

Use the actual bundled Meilisearch version.

Verify:

- Structured metadata indexing.
- Structured metadata retrieval.
- Metadata-only document updates.
- Existing vector preservation.
- Existing primary key compatibility.
- Legacy records without source locations.
- Keyword Search.
- Hybrid Search.
- Representative chunk selection.
- Document-level deduplication.
- Source location and snippet consistency.

Use isolated test indexes.

Do not modify the Production index for integration testing.

Verify that source location metadata does not unintentionally become part of searchable content or embedding input.

## 63. Navigation Integration Tests

Verify:

- PDF page navigation.
- PDF page range handling.
- Presentation slide navigation.
- Spreadsheet worksheet navigation.
- Spreadsheet cell-range navigation.
- Source code line navigation.
- Word section navigation.
- Markdown heading navigation.
- External web anchor navigation.
- Return to representative location.
- Missing location fallback.
- Stale content revision behavior.
- Source file deletion.
- Rapid document switching.
- Rapid location switching.

Test the actual preview and document access services.

## 64. Security Regression Tests

Add tests for:

- Unauthorized document location access.
- Cross-document chunk navigation.
- Cross-document section navigation.
- Invalid page numbers.
- Invalid slide numbers.
- Invalid line ranges.
- Excessive spreadsheet ranges.
- Invalid worksheet names.
- Arbitrary path injection.
- Arbitrary URL injection.
- Unsafe fragments.
- Malicious headings.
- HTML injection.
- Stale authorization.
- Revoked source access.
- Unauthorized native PDF range requests.
- Unauthorized MCP source metadata exposure.

Verify backend behavior directly.

Do not rely exclusively on UI visibility tests.

## 65. UI Regression Tests

Verify:

- Correct source location labels.
- Correct localized ranges.
- Actionable location controls.
- Non-actionable location fallback.
- Search result and preview consistency.
- PDF page navigation where supported.
- Source code line numbering.
- Worksheet and range display.
- Logical section navigation.
- Search state preservation.
- Light theme.
- Dark theme.
- System theme.
- Keyboard accessibility.
- Long Japanese headings.
- Long worksheet names.
- Long source paths.

Preserve existing document title, download, and clipboard actions.

## 66. Search Quality Regression Verification

Use the UX-2 evaluation framework where available.

Verify that introducing source location metadata does not unintentionally alter:

- Keyword Search relevance.
- Hybrid Search relevance.
- Semantic ratio.
- Ranking score thresholds.
- Embedding input.
- Document-level ranking.
- Candidate selection.
- Result counts.
- Document-level deduplication.

If extraction or chunking changes affect indexed content, evaluate the resulting relevance changes explicitly.

Do not claim search quality equivalence without verification.

## 67. Production Release Verification

Verify the actual published Lantern release packages.

Test Windows and Linux using the existing release infrastructure.

Do not force ASPNETCORE_ENVIRONMENT=Development.

Verify:

1. Existing installations remain compatible.
2. Legacy indexed documents remain searchable.
3. Newly indexed PDF documents retain correct page positions.
4. Presentation documents retain correct slide positions.
5. Word documents retain reliable logical locations.
6. Spreadsheets retain correct worksheet and cell coordinates.
7. Source code retains original line numbers.
8. Query-aware snippets remain functional.
9. Representative locations correspond to representative passages.
10. Document Preview navigation works.
11. Original document access policies remain enforced.
12. Unauthorized source locations cannot expose restricted content.
13. Existing embeddings remain usable where applicable.
14. Metadata migration is non-destructive.
15. Existing search relevance behavior is preserved or explicitly evaluated.
16. Existing clipboard functionality remains operational.
17. English and Japanese localization remains functional.

Preserve existing release smoke tests.

## 68. GitHub Actions Integration

Extend existing CI and release validation with deterministic source location coverage.

Use controlled fixture documents.

Do not require:

- Microsoft Office.
- LibreOffice conversion.
- External OCR services.
- External AI services.
- Network-dependent document fixtures.

Keep tests bounded.

Clean up temporary indexes, files, and processes.

Preserve existing release archive generation and publication.

Do not weaken mandatory release tests.

## 69. Documentation Updates

Update English and Japanese documentation.

Suggested topics:

```text
docs/
    en/
        usage/
            source-locations.md
        development/
            source-location-model.md

    ja/
        usage/
            source-locations.md
        development/
            source-location-model.md
```

Adapt paths to existing documentation conventions.

Document:

- Supported source location types.
- Format-specific location precision.
- PDF physical pages and printed page labels.
- Presentation slide positions.
- Word logical sections.
- Spreadsheet worksheet coordinates.
- Source code line ranges.
- Web section anchors.
- Document Preview navigation.
- Missing metadata behavior.
- Stale indexed content.
- Legacy index compatibility.
- Metadata migration.
- Re-embedding requirements, if any.
- Native MCP source attribution.
- Known extractor limitations.

Update MkDocs navigation.

Update relevant README sections and screenshots.

## 70. Suggested Source Organization

The following structure is illustrative:

```text
src/
    Lantern.Core/
        Documents/
            SourceLocation.cs
            SourceLocationKind.cs
            ChunkSourceSpan.cs

    Lantern.Infrastructure/
        Extraction/
            SourceLocationMapper.cs

        Indexing/
            SourceLocationIndexMapper.cs

    Lantern.Web/
        Services/
            Documents/
                SourceLocationNavigationService.cs

        Components/
            Search/
                SourceLocationLink.razor
                SourceLocationLabel.razor
                SourceCodeLocationView.razor

tests/
    Lantern.UnitTests/
        SourceLocations/

    Lantern.IntegrationTests/
        SourceLocations/

docs/
    en/
        usage/
            source-locations.md

    ja/
        usage/
            source-locations.md
```

Adapt names and responsibilities to the actual repository.

Reuse existing extractor interfaces, domain models, indexing services, and preview components.

Do not introduce unnecessary architectural layers.

## 71. Preserve Existing Features

Do not regress:

- UX-1 query-aware snippets.
- UX-2 Hybrid Search relevance.
- UX-3 Lantern branding.
- UX-4 Document Access API.
- UX-5 Document Preview.
- Integration-1 Native MCP integration.
- Keyword Search.
- Hybrid Search.
- Category filtering.
- Pagination.
- Document-level deduplication.
- Search mode persistence.
- Existing document actions.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing crawler scheduling.
- Existing administrator authentication.
- Existing access policies.
- Existing configuration overrides.
- English and Japanese localization.

## 72. Non-Goals

The following items are outside the scope of UX-6:

- Full Office document rendering.
- Full presentation image rendering.
- Mandatory LibreOffice integration.
- OCR-based location detection.
- PDF text bounding boxes.
- Pixel-level PDF match highlighting.
- AI-generated document structure.
- LLM-generated source citations.
- Multiple matching passage discovery.
- Multiple matching passage aggregation.
- Desktop Helper implementation.
- External editor launching.
- Custom URI handlers.
- Document editing.
- Source file modification.
- Search ranking redesign.
- Embedding model replacement.
- Custom MCP tools.
- Mandatory index rebuilding.
- Automatic full-corpus embedding regeneration.

Multiple matching passage discovery belongs to UX-7.

Desktop application and editor integration belongs to UX-8.

## 73. Prohibited Workarounds

Do not:

- Calculate page numbers from chunk identifiers.
- Calculate slide numbers from extracted chunk counts.
- Renumber source pages after skipping empty pages.
- Renumber source slides after skipping empty slides.
- Infer Word pagination from paragraph counts.
- Infer original line numbers from cropped snippets.
- Compact sparse spreadsheet coordinates into incorrect row numbers.
- Fabricate missing source locations.
- Replace actual representative locations with unrelated metadata.
- Treat localized display strings as authoritative structured locations.
- Discard source provenance during chunking.
- Allow cross-document chunk navigation.
- Accept arbitrary source paths from clients.
- Bypass existing Document Access authorization.
- Bypass existing Document Preview authorization.
- Expose restricted source metadata through MCP.
- Render untrusted location metadata as raw HTML.
- Include administrative location metadata in embeddings without justification.
- Automatically rebuild Production indexes.
- Regenerate embeddings unnecessarily.
- Modify original source documents.
- Force Development mode.
- Disable failing regression tests.
- Fabricate extraction or performance measurements.

## 74. Acceptance Criteria

UX-6 is complete when:

### Source Location Architecture

- [ ] A consistent structured source location representation is available.
- [ ] Existing location metadata is reused where appropriate.
- [ ] Location conventions are explicitly documented.
- [ ] Source provenance survives extraction and chunking.
- [ ] Multi-location chunks preserve their actual source spans.
- [ ] Unknown locations are handled safely.

### Format Support

- [ ] PDF physical page locations are accurate.
- [ ] Presentation slide locations are accurate.
- [ ] Word logical section locations are accurate where supported.
- [ ] Spreadsheet worksheet names are accurate.
- [ ] Available spreadsheet row and column coordinates are accurate.
- [ ] Source code line ranges are accurate.
- [ ] Plain text line ranges are accurate.
- [ ] Markdown heading and line metadata is preserved.
- [ ] Supported OpenDocument locations are preserved.
- [ ] Available web section metadata is preserved.

### Search Integration

- [ ] Search result locations correspond to actual representative chunks.
- [ ] Existing query-aware snippets remain functional.
- [ ] Document-level deduplication remains correct.
- [ ] Existing search relevance behavior is preserved or explicitly evaluated.
- [ ] Source location metadata does not introduce unintended embedding noise.

### Navigation

- [ ] PDF page navigation works where browser support permits.
- [ ] Presentation slide text navigation works.
- [ ] Spreadsheet worksheet and range navigation works where metadata permits.
- [ ] Source code line navigation works.
- [ ] Logical section navigation works.
- [ ] Users can return to the representative matching location.
- [ ] Search state remains preserved.
- [ ] Unsupported navigation has predictable fallback behavior.

### Security

- [ ] Location requests enforce document authorization.
- [ ] Cross-document navigation is prevented.
- [ ] Invalid and excessive location ranges are rejected.
- [ ] Original document access policies remain enforced.
- [ ] Extended extracted content policies remain enforced.
- [ ] Untrusted metadata cannot execute in the browser.
- [ ] MCP source metadata respects existing exposure policies.

### Compatibility and Release

- [ ] Legacy records remain searchable.
- [ ] Metadata enrichment is controlled and non-destructive.
- [ ] Existing vectors are preserved for verified metadata-only updates.
- [ ] Re-embedding is performed only when required.
- [ ] Performance overhead is measured.
- [ ] Automated regression tests pass.
- [ ] Windows Production verification succeeds.
- [ ] Linux Production verification succeeds.
- [ ] English and Japanese documentation is updated.

Do not report UX-6 as complete when source locations are systematically inaccurate or source navigation bypasses existing access restrictions.

## 75. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented source location capabilities.
- Main navigation improvements.
- Existing functionality reused.
- Remaining limitations.

### Existing Architecture Analysis

- Previous source location representation.
- Existing extraction capabilities.
- Identified location inconsistencies.
- Identified provenance loss.
- Existing preview navigation capabilities.

### Source Location Architecture

- Structured location model.
- Location conventions.
- Source span representation.
- Chunk provenance.
- Offset mapping.
- Serialization.
- Schema versioning.

### Format Support Matrix

Provide a verification table:

| Format | Location Granularity | Extraction Verified | Navigation Verified | Limitations |
|---|---|---|---|---|
| PDF | Page / page range | Result | Result | Details |
| PPT / PPTX | Slide | Result | Result | Details |
| DOC / DOCX | Section / paragraph | Result | Result | Details |
| XLS / XLSX | Worksheet / cell range | Result | Result | Details |
| OpenDocument | Format-specific | Result | Result | Details |
| Source code | Line range | Result | Result | Details |
| Markdown | Heading / line range | Result | Result | Details |
| Web | Section / anchor | Result | Result | Details |

### Indexing and Embedding Impact

- Index schema changes.
- Source metadata fields.
- Chunk identity changes, if any.
- Chunking behavior changes, if any.
- Metadata storage overhead.
- Embedding input compatibility.
- Existing vector preservation.
- Required re-embedding scope.

### User Interface

- Source location display.
- Contextual navigation.
- Preview integration.
- Source code line presentation.
- Localization.
- Accessibility.

Provide representative screenshots.

### Migration

- Legacy metadata compatibility.
- Metadata enrichment strategy.
- Required migration operations.
- Required source re-extraction.
- Required recrawling.
- Required embedding regeneration.
- Recovery and cancellation behavior.

### Security Verification

- Navigation authorization.
- Chunk ownership validation.
- Location range validation.
- Stale content handling.
- Metadata rendering safety.
- MCP field exposure.
- Security regression test results.

### Performance

Provide measured before-and-after results for:

- Extraction throughput.
- Chunking throughput.
- Indexing throughput.
- Index size.
- Search latency.
- Search response size.
- Preview navigation latency.
- Memory consumption.

### Release Integration

- Modified files.
- New configuration settings, if any.
- Unit test results.
- Integration test results.
- UI test results.
- Search quality regression results.
- Windows verification.
- Linux verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify remaining source location limitations.

Describe any follow-up work that belongs to UX-7 or UX-8.

Clearly distinguish verified implementation results, design decisions, assumptions, unsupported formats, and untested scenarios.

Never fabricate source location accuracy, test results, or performance measurements.
