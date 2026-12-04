# Source Locations

[日本語版](source-locations.ja.md) · Developer reference: [source-location-model.md](source-location-model.md)

Search results show where the matching passage comes from in its document: a PDF page, a
slide, a worksheet range, a range of source lines or a document section. The location always
belongs to the passage that produced the result (the same passage as the snippet) and is
taken from the document's own structure during indexing. Lantern never estimates a location
from passage order, file size or snippet position; when a location is not known, none is shown.

## What you see

| Source | Example label | Notes |
|---|---|---|
| PDF | `Page 9` · `Page 12 · Printed page 7` | Physical page (the first page of the file is 1). The printed label is shown separately when the PDF defines one that differs |
| PPT, PPTX, ODP | `Slide 79 · 間接光の概要` · `Slide 12 · Speaker notes` | Presentation order, including hidden slides; empty slides keep their number |
| XLS, XLSX, ODS | `Lighting · B12:D18` · `Sheet: Lighting` | Original worksheet rows and columns; empty rows and columns are counted, never compacted |
| Source code, TXT | `Lines 128–146` | Original lines; LF, CRLF and CR line endings, blank lines and a UTF-8 BOM are handled |
| Markdown | `Rendering / Lighting · Lines 72–94` | Heading path plus original lines |
| DOCX, ODT | `Rendering / Lighting / Light Probe` | Logical heading path; Word pagination depends on rendering and is never invented |
| Web pages | `Lighting / Light Probes` | Heading path of the indexed copy |

A passage never spans two pages, slides or worksheets: those boundaries always start a new
passage. A passage can span several lines or rows; its range covers exactly the lines it
contains.

## Jumping to a location

When the document can be previewed (see [Document preview](document-preview.md)), the location
is a button with a pin icon. Selecting it — with the mouse, or Tab and Enter — opens the
preview at that passage:

- **PDF** – the browser's viewer opens at the physical page (`#page=9`). Microsoft Edge and
  Chromium-based browsers honour this; if a viewer ignores it, use the page number shown.
- **Slides, worksheets, sections** – the extracted text opens at the passage, with
  Previous/Next section and Return to matching passage as before.
- **Source code, text, worksheets** – each displayed line carries its original line (or row)
  number. Visual line wrapping never adds numbers, and blank separator lines between distant
  parts of a file are left unnumbered.

For indexed web pages with a real anchor on the original page, the location opens that section
of the live page in a new tab (`https://…/page#light-probes`). The live page may have changed
since it was indexed; if the anchor no longer exists the browser opens the page itself.

Without a navigation capability the location is shown as plain text. Search mode, query,
category, page and scroll position are unchanged when you jump.

## Access control

A location label is part of the search result. It does not grant access to anything: opening
the passage goes through the same per-request authorization as Document Preview and Document
Access. Revoking a crawler's document access takes effect on the next request, and a deleted
file cannot be reached through an old location. Clients never send locations to Lantern; the
server derives them from the authorized passage.

## Upgrading existing installations

Upgrading does not recrawl, re-extract or re-embed anything. Documents indexed by an earlier
release stay searchable and keep the page, slide, worksheet and line information they already
had; finer locations (worksheet rows and columns, Markdown and Word headings, plain-text lines,
printed PDF labels, line numbers in previews) appear once a document is re-extracted.

That happens automatically whenever a file changes. To refresh unchanged documents, open
**Administration → Crawlers → (crawler)**. The **Source locations** section reports how many
indexed files predate structured locations; **Refresh source locations…** asks for confirmation
and starts a normal crawl job for that crawler only:

- only that crawler's files indexed before structured locations are re-extracted from the
  original files (web crawlers fetch those pages again);
- progress, cancellation, retry and failure reporting are those of the crawl job; anything not
  reached stays queued for the next run, and running the refresh again is harmless;
- passages whose text is unchanged keep their embeddings — only metadata is rewritten. No
  embedding model calls are made for them (verified with Meilisearch 1.57: zero embedder
  requests while refreshing 18 documents);
- original files are never modified, and the index is never deleted or rebuilt.

## Known limitations

- The legacy PowerPoint 97–2003 (`.ppt`) extractor reads slide order from the presentation's
  persist directory. Files without one fall back to the order slides are stored in; text that
  belongs to slide masters has no slide number.
- Speaker notes are labelled where the extractor reads them (ODP). The PPTX and PPT extractors
  do not extract notes, and UX-6 does not add note extraction.
- CSV rows are recorded, but CSV files currently fail to extract (a third-party parser error
  that predates UX-6), so they do not appear in results.
- Word documents carry headings, not page numbers. DOC (Word 97–2003) files have no heading
  information and therefore no section location.
- Very long passages that are split inside a paragraph show a line range but no per-line
  numbers, because their indexed text joins sentences differently from the source.
- Markdown anchors (`<a id>`, `{#id}`) are not used for navigation: local Markdown files have no
  rendered page to navigate to.
- Location labels in the interface are English, like the rest of the interface; the formatter
  also provides Japanese labels (`9 ページ`, `スライド 79`, `128–146 行`) for future UI
  localization. Document text, headings and worksheet names are never translated.
- MCP clients receive the structured `sourceLocation` field of passages in indexes they are
  allowed to search (see [source-location-model.md](source-location-model.md#mcp)).
