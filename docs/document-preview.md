# Document Preview

[日本語版](document-preview.ja.md)

The search results page can show a document preview panel next to the results, so you
can inspect a document without leaving the search or downloading the file.

## Opening a preview

Eligible results show a **Preview** button next to *Copy Path*. Selecting it opens the
preview panel:

- **Wide windows (1200 px and wider):** a side panel to the right of the results. The
  results, query, search mode, category and page stay as they are. The selected result
  is marked with a left border and its button reads **Previewing**.
- **Narrow windows:** a full-screen overlay. Keyboard focus stays inside the overlay
  until it is closed.

Close the panel with the **×** button or **Esc**. Focus returns to the Preview button
you used. Selecting another result replaces the preview; a new search, mode, category
or page closes it.

Nothing is loaded for a preview until you open it. Search results themselves never
fetch preview content.

## What is shown

| Format | Preview | Notes |
|---|---|---|
| PDF | Browser PDF viewer, plus extracted text | Requests the matching page (`#page=N`); the browser decides whether to honour it |
| PNG, JPEG, GIF, WebP | Browser image view | The crawler indexes the filename. Searching for text within an image requires a separate text source |
| DOC, DOCX, ODT | Extracted text | Paragraphs as extracted |
| PPT, PPTX, ODP | Extracted slide text | Slide numbers from the extractor |
| XLS, XLSX, ODS, CSV | Extracted worksheet text | Monospace, horizontally scrollable, sheet names preserved |
| Source code | Extracted text in monospace | Line ranges when the extractor recorded them |
| TXT, Markdown | Extracted text | Shown as plain text, never rendered as HTML or Markdown |
| Indexed web pages | Indexed text | Only when `AllowWebContentPreview` is enabled |
| Other | Search snippet and actions | No conversion is attempted |

The panel has up to three tabs:

- **Preview** – the original file rendered by the browser (PDF and images only).
- **Extracted text** – indexed passages, starting with the passage responsible for the
  search hit (marked **Related passage**). Use **Previous section** / **Next section** to
  load neighbouring passages and **Return to matching passage** to scroll back.
- **Info** – title, file name, format, source, matching location, path or URL, size,
  modification and indexing times, when available.

### Extracted text is not the original layout

Extracted text comes from the search index. It does not reproduce typography,
pagination, images, slide layout or spreadsheet formatting. Formulas, macros, scripts and
embedded objects are never executed. All document content is displayed as plain text.

### Highlights

Highlighted words in the preview are literal, case-insensitive occurrences of your search
terms (terms of two or more characters). They are a reading aid and do not show why a
result ranked where it did. In Hybrid mode, a passage may have been retrieved
semantically and contain no highlighted words.

### Source locations

Page, slide, worksheet, line and section labels are copied from the metadata recorded during
indexing. Lantern never infers them from passage order. If the extractor did not record a
location, none is shown and the Info tab says "Location unavailable". Source code, text and
worksheet passages show their original line or row numbers beside each line. Selecting the
location in a search result opens the preview at that passage. See
[Source locations](source-locations.md) for formats, precision and refreshing older indexes.

### Stale content

Extracted text reflects the last indexing run. If a file has changed since then, the
preview says so. Indexed web pages are labelled with their capture time; the live page
may differ. Opening a preview never triggers a recrawl.

## Requirements and access control

File previews require all of the following.

1. `DocumentAccess:Enabled` and `DocumentPreview:Enabled` are `true`.
2. The file crawler that indexed the document has **Allow document access** enabled.
3. The file still exists inside the crawler's root (no symbolic links, junctions or
   reparse points on the way).

If an existing result says **Preview requires crawler access**, open **Administration →
Crawlers**, edit the crawler that indexed the file, and enable **Allow Document Access**
if its root is approved for access. Existing files with intact crawl records and indexed
text can be previewed immediately. Legacy `.ppt` files use extracted text and display
slide locations when the index contains them. A new crawl picks up supported raster
images that earlier versions skipped.

Additional rules:

| Capability | Also requires |
|---|---|
| Native PDF / image preview | `DocumentPreview:AllowNativePreview` and `DocumentAccess:AllowInlinePreview` |
| Extracted text | `DocumentPreview:AllowExtractedTextPreview` and indexed text in the document or passage index |
| Web pages | `DocumentPreview:AllowWebContentPreview` (default `false`), the web crawler still exists, and the page is not marked as gone |
| Download button | `DocumentAccess:AllowDownload` |

Extracted-text preview works with both inline file delivery and downloads disabled.

Authorization is evaluated on every request, including PDF range requests and section
navigation. Revoking a crawler's document access takes effect on the next request.
Showing a search snippet does not imply permission to see the whole document.

Preview responses are sent with `Cache-Control: no-store, private`. Native PDF responses
may be framed by the Lantern origin only (`X-Frame-Options: SAMEORIGIN`,
`frame-ancestors 'self'`); every other response keeps `X-Frame-Options: DENY`.

Document text and passages are read from Meilisearch with a dedicated key, **Lantern Document Preview**,
that has only the `documents.get` action. Lantern provisions it automatically at startup
when the Meilisearch master key is available. The key is never sent to browsers.

MCP clients do not gain access to previews.

## Configuration

```json
"DocumentPreview": {
  "Enabled": true,
  "AllowNativePreview": true,
  "AllowExtractedTextPreview": true,
  "AllowWebContentPreview": false,
  "InitialSectionCount": 3,
  "MaxSectionsPerRequest": 10,
  "MaxCharactersPerResponse": 50000
}
```

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Master switch. When `false`, every preview request returns 403 and no Preview buttons are shown |
| `AllowNativePreview` | `true` | Allow browser-native PDF and image previews |
| `AllowExtractedTextPreview` | `true` | Allow indexed passages beyond the search snippet |
| `AllowWebContentPreview` | `false` | Allow indexed text of web crawler pages |
| `InitialSectionCount` | `3` | Passages per request: the related passage and its neighbours (1–`MaxSectionsPerRequest`) |
| `MaxSectionsPerRequest` | `10` | Upper bound for `InitialSectionCount` (1–50) |
| `MaxCharactersPerResponse` | `50000` | Extracted characters per response (1,000–1,000,000). The Keyword-only view shows the beginning of the document and marks truncated text. Neighbours that do not fit are left out and remain reachable with section navigation; only the related passage itself is ever cut |

For a packaged installation, set these values in `config/appsettings.json`. Lantern
loads this file after the packaged defaults and the default ASP.NET Core configuration
providers. Invalid values stop Lantern at startup. Changes require a restart.

New installations start with document access disabled. Set `DocumentAccess:Enabled`
to `true` in the deployment configuration, restart Lantern, then select
**Allow Document Access** for the intended file crawler in Administration → Crawlers.
Use only sources whose documents may be disclosed to users of this installation.

## Upgrading

No migration, recrawl, index rebuild or re-embedding is required. Existing indexes work
as they are. Keyword-only installations use extracted text already stored in the document index.
Lantern shows up to the configured character limit in a scrollable panel. Passage-level
locations and navigation require indexed passages. If a passage is unavailable, Lantern
can still show the authorized document text.

## Browser notes

- Embedded PDF viewing uses the browser's built-in viewer. Lantern appends `#page=N` for
  the matching page; whether the viewer honours it depends on the browser, and some open
  at page 1 instead. If inline viewing is unavailable, use **Extracted text** when
  present, or an authorized open or download action.
- The native viewer is styled by the browser and is not themed. Document pages and
  images are never colour-inverted in dark mode.

## Troubleshooting

| Symptom | Cause |
|---|---|
| No Preview buttons | `DocumentAccess:Enabled` is `false`, the crawler is not approved, or `DocumentPreview:Enabled` is `false` |
| "Preview not permitted" | The source is not approved for the requested content (for example a web page with `AllowWebContentPreview` disabled) |
| "Source document unavailable" | The file was moved or deleted since indexing |
| "Extracted content unavailable" | The approved document has no indexed text. Check the file format and crawler result. |
| "Preview temporarily unavailable" or "Preview timed out" | Check Meilisearch availability, then use Retry |
| PDF area is blank | The browser has no built-in PDF viewer or blocks embedded PDFs; use Open in new tab |
| Preview service unavailable after upgrade on an external Meilisearch without a master key | Provision a key with only `documents.get` on `lantern-*` and store it as `meili-preview-key` in the secret store |

## HTTP endpoint

`GET /documents/{id}/preview` returns the same data as JSON for diagnostics and
automation. `{id}` is the base64url-encoded canonical document ID used by `/open` and
`/download`. Optional query parameters: `chunkId` (the representative passage),
`after` / `before` (continue from a passage ordinal) and `q` (terms to highlight). Only one
of `chunkId`, `after` and `before` may be given. The endpoint never accepts file paths or
URLs and never returns file bytes.
