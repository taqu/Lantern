# Source Location Model (developer reference)

[日本語版](source-location-model.ja.md) · User guide: [source-locations.md](source-locations.md)

## Model

`Lantern.Core.Search.DocumentSourceLocation` is one validated record (no polymorphic
serialization). `Kind` is the primary position; other fields may add detail.

| Kind | Fields | Example label |
|---|---|---|
| `PdfPage` | `startPage`, `endPage`, optional `pageLabel`, `headingPath` | Page 12 · Printed page 7 |
| `PresentationSlide` | `startSlide`, `endSlide`, `slideTitle`, `speakerNotes` | Slide 9 · 間接光の概要 |
| `SpreadsheetRange` | `sheetName`, optional `startRow`/`endRow`, `startColumn`/`endColumn` | Lighting · B12:D18 |
| `TextLineRange` | `startLine`, `endLine`, optional `headingPath` | Rendering / Lighting · Lines 72–94 |
| `DocumentSection` | `headingPath` | Rendering / Lighting |
| `WebSection` | `headingPath`, optional `anchor` | Light Probes |

Conventions:

- Every position is one-based; ranges are inclusive; unknown values are `null`, never `0`.
- `startPage` is the physical page index (used for `#page=N`). `pageLabel` is the printed
  label from the PDF `/PageLabels` tree and is dropped when it equals the physical number.
- Slides use presentation order. Rows and columns are original worksheet coordinates
  (`SpreadsheetColumn` converts 1 ↔ `A`, 27 ↔ `AA`, 16384 ↔ `XFD`).
- Lines are original source lines counting LF, CRLF and a lone CR as one break each, before
  whitespace normalization. Content offsets used internally are UTF-16 code units.
- `anchor` is an identifier that exists in the original web page (heading `id`, or `id`/`name`
  of an anchor inside the heading, or the nearest enclosing heading that has one). It is never
  generated from heading text and must be usable verbatim in a URL fragment
  (`DocumentSourceLocation.IsValidAnchor`).
- `Validate()` returns a sanitized copy with `Kind` recomputed, or `null`. Stored values are
  untrusted: positions are bounded (`MaxPosition` 10,000,000, `MaxColumn` 16,384), text is
  trimmed to 300 characters without control characters, heading paths to 12 levels.
- Display text comes from `SourceLocationFormatter.Format(location, culture)` (English and
  Japanese) at the presentation boundary; localized labels are never stored.

## Provenance through extraction and chunking

`ExtractedBlock` carries `PageNumber`, `PageLabel`, `SlideNumber`, `SlideTitle`,
`IsSpeakerNotes`, `SheetName`, `StartLine`/`EndLine`, `HeadingPath`, `Anchor` and an optional
`BlockLineMap`: the source position of every `'\n'`-separated line of the block text (a line
for text formats, a row for worksheets, `0` for synthetic lines such as `[Sheet]`), with
optional first/last populated columns. Maps are only created when verified line by line:

- plain text and Markdown map each normalized line back to the original by matching non-blank
  lines in order after line-ending normalization (`SourceLineMapper`); any mismatch yields no map;
- worksheets compute each row's line count with the same normalization as the sheet text and
  drop the map if the totals disagree (`SheetLineMapBuilder`);
- source code blocks are contiguous original lines (`BlockLineMap.Contiguous`).

`StructureAwareChunker` keeps chunk text, boundaries and IDs exactly as before (verified
byte-for-byte on 39 fixture and sample files). For each chunk it records, from the blocks whose
text the chunk contains (`ChunkProvenance`):

- page/slide/sheet (page, slide and sheet changes always start a new chunk, so a chunk has one);
- line or row range: minimum and maximum mapped position of its blocks;
- heading path and anchor of the block where the chunk starts;
- `sourceSpans`: packed `[contentLine, lineCount, sourceStart, …]` triples mapping chunk content
  lines to source lines/rows, only when every mapped block reproduces its source lines verbatim.
  Discontinuous blocks produce separate spans, never one misleading range. At most 256 spans.

Blocks larger than the chunk limit are split by `TextChunkingService`, whose `StartOffset`
and `EndOffset` are now exact UTF-16 offsets of the first and last included text; the line
range of each piece is computed from those offsets through the block's line map. Such pieces
have no `sourceSpans` because their text joins sentences differently from the source.
`ChunkingOptions.OverlapTokens` is not used by the chunker, so chunks do not overlap.

## Index representation

Chunk documents gain three fields; existing fields (including the flat `pageNumber`,
`slideNumber`, `sheetName`, `startLine`, `endLine`) are unchanged and still written:

```json
{
  "sourceLocation": { "kind": "SpreadsheetRange", "sheetName": "Lighting Data", "startRow": 12, "endRow": 18, "startColumn": 2, "endColumn": 4 },
  "sourceLocationVersion": 1,
  "sourceSpans": [1, 7, 12]
}
```

- Not searchable: searchable attributes are an explicit list (`title`, `fileName`,
  `sectionTitle`, `content`). Not filterable. Displayed (`*`), as all fields.
- Not embedded: the embedder template is `{{doc.title}}\n{{doc.sectionTitle}}\n{{doc.content}}`;
  `sectionTitle` and `content` are unchanged by UX-6.
- `sourceLocationVersion` absent = legacy record. `DocumentSourceLocation.Resolve` uses the
  structured value for version ≥ 1 and converts flat fields with `FromLegacy` otherwise (legacy
  worksheet `startLine`/`endLine` were rows and become rows; a start without an end is dropped).
- Search result lists request an explicit `attributesToRetrieve` list that omits `sourceSpans`.
- Measured overhead on the scratch corpus: average chunk document 3,691 → 4,088 bytes (+10.8%).

## Replacing chunks without re-embedding

`MeilisearchChunkIndexingService.ReplaceDocumentChunksAsync` now lists the document's existing
chunk IDs, deletes only IDs the document no longer produces, then upserts the new chunks.
Earlier releases deleted every chunk of the document first, which discarded all its vectors.
Meilisearch 1.57 re-renders the embedder template on upsert and calls the embedder only when the
rendered text changed (measured with a counting REST embedder: partial update 0 of 5 texts,
same-text upsert 0 of 5, delete-then-add 5 of 5, one changed chunk 1). Unchanged passages
therefore keep their vectors on every reindex, including source-location refreshes.

## Migration and enrichment

- `CrawledFileStates.SourceLocationVersion` and `CrawledUrlStates.SourceLocationVersion`
  (migration `20261204000000_AddSourceLocationVersion`, default 0) record the schema each source
  was indexed with; crawlers set it after a successful index.
- The migration changes no data and starts no work.
- `CrawlerManagementService.GetSourceLocationScopeAsync` / `RefreshSourceLocationsAsync` back the
  admin action: crawler-scoped, refuses while a job is active, marks only `Indexed` sources with
  an older version as `PendingRetry` (web pages also drop `ETag`/`Last-Modified`), and submits a
  manual crawl job. Idempotent and resumable through the normal job lifecycle.

## Preview and navigation

`GET /documents/{id}/preview` accepts no location parameters. The location of each section is
derived from the authorized, ownership-checked chunk (`chunkId` must be the document's own
chunk), and unknown query parameters are ignored. Responses include `sourceLocation` per
section and `lineNumbers` (original line/row of each displayed line, from validated spans).
Tampered spans or positions are discarded. Native PDF previews use
`/documents/{id}/open#page={startPage}`.

## MCP

The native Meilisearch MCP gateway returns displayed chunk fields, so authorized MCP clients
receive `sourceLocation`, `sourceLocationVersion` and `sourceSpans` for indexes in
the upstream Meilisearch credential's scope, alongside `content`, `uri` and the flat location fields that were already
exposed. These fields contain no filesystem paths. Lantern does not reshape MCP responses
(no custom MCP tools), so `sourceSpans` cannot be hidden from MCP without also hiding it from
the preview store.

## Tests

| Area | Tests |
|---|---|
| Model, formatter (EN/JA), columns, spans, links | `tests/Lantern.Core.Tests/Search/SourceLocationTests.cs` |
| Fixtures (PDF with labels and an empty page, 80-slide PPTX with reordered parts, DOCX, XLSX, HLSL LF/CRLF+BOM, TXT, Markdown, HTML, ODT, ODS) | `tests/Lantern.IntegrationTests/SourceLocations/SourceLocationFixtures.cs` |
| Extraction, chunk provenance, `.ppt` persist order | `SourceLocationExtractionTests`, `ChunkProvenanceTests`, `PptSlideOrderTests` |
| Preview navigation, security, refresh, UI rendering | `SourceLocationNavigationTests`, `SourceLocationRefreshTests`, `SourceLocationLabelRenderingTests`, `DocumentPreviewPanelRenderingTests` |
| Real Meilisearch (`MeilisearchIntegration`) | `ChunkIndexingIntegrationTests` (stale-chunk replacement, structured fields not searchable, projection omits spans) |
