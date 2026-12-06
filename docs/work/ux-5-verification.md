# UX-5 document preview verification

## Why Preview was unavailable

The search result button depended on a Document Access grant and the availability of a native viewer or a passage index. A fresh installation has `DocumentAccess:Enabled` disabled and each file crawler must be approved separately. Those authorization gates are intentional. Even after both approvals, Keyword-only installations could preview native formats but had no extracted-text source because the preview service used only the Hybrid passage index. The text already stored in the primary search index was unused.

The corrected service reads that indexed text by exact document ID after authorizing the source. Structured passages remain the first choice when present. The primary-index view uses the same response character limit and displays a truncation indicator. The crawler setup help and both guides now explain how to enable access.

## Original UX-5 compliance matrix

| Original stage | State before correction | Corrected behavior and evidence |
| --- | --- | --- |
| UX-5.1 Content and access | Implemented but inaccessible on fresh installations. Extracted text required Hybrid even for an approved Keyword-only file. | Both approval gates remain. The primary index supplies authorized text to Keyword-only results. |
| UX-5.2 Identity, API, and models | Implemented. Existing endpoints and canonical document and chunk identity were covered by integration tests. | The same authorization service gates the exact-ID lookup. Index rows must match the authorized document and crawler. Timeouts now have an explicit response. |
| UX-5.3 Native PDF and images | Partially implemented. The view embedded a PDF without checking browser support. | Chromium loaded the file through Document Access and painted a PDF page. It decoded the raster fixture. Browsers without an inline PDF viewer see the available alternatives. |
| UX-5.4 Extracted text and source code | Implemented but inaccessible to approved Keyword-only results without passages. | The tests display real indexed Office, OpenDocument, text, and source content. Keyword fallback shows text beyond the search snippet. |
| UX-5.5 Integrated panel | Implemented without a full browser acceptance test. | Actual result actions open and switch the side panel and the narrow-screen dialog. Closing preserves the results and returns focus and scroll to the opener. |
| UX-5.6 Context and source locations | Implemented with passage-level metadata. | Existing chunk identity and location navigation remain. The fallback displays document text without inventing passage locations. |
| UX-5.7 Security, accessibility, and performance | Partially implemented. Authorization, text encoding, section limits, and stale-load protection existed. A timed-out request had no distinct state. | Existing security and cancellation tests pass. An expired request now shows a retryable timeout. The browser tests verify mobile dismissal and dark theme. |
| UX-5.8 Documentation, testing, and packaging | Partially implemented. Guides existed but described Hybrid as a prerequisite for any extracted preview. | English and Japanese guides document the corrected behavior. Real browser tests run in the existing embedding workflow and support an extracted Production package. |

## UX-4 dependency and architecture

The selected result supplies a canonical document ID and, when available, the matching chunk ID. The existing Razor panel calls the shared preview service. The structured HTTP endpoint uses that same service. The service authorizes the indexed source in SQLite under the existing crawler policy before reading the Meilisearch index. Native images and PDFs use the existing `/documents/{id}/open` route and its policy checks. The primary search view never reads a path supplied by the browser to build a preview.

The UX-4 integration cases check file identity, allowed and blocked crawlers, missing files, path containment and reparse points where supported, inline versus attachment responses, byte ranges, and cache headers. The preview cases check exact chunk ownership, encoded text, response size limits, and source-location behavior. No correction to the UX-4 open or download routes was required.

## Supported formats

| Format | Preview | Coverage |
| --- | --- | --- |
| PDF | Native PDF viewer and indexed text when available | Chromium screenshot and painted-viewer assertion. The HTTP tests cover PDF ranges and matching-page URLs. |
| PNG, JPEG, GIF, WebP | Native image preview of an authorized, indexed raster | Browser verified decoded PNG dimensions and the invalid-image state. |
| DOC, DOCX, PPT, PPTX, XLS, XLSX | Extracted text | DOCX browser fixture. Existing service cases cover slide and worksheet locations. Legacy formats use the existing extractors. |
| ODT, ODP, ODS and supported templates | Extracted text | ODT browser fixture. Location metadata is preserved when present in the passage index. |
| Text, Markdown, and source code | Extracted text | TXT and HLSL browser fixtures. Whitespace and indexed line mappings are preserved where available. |
| Approved indexed web pages | Indexed text after explicit opt-in | Service tests verify opt-in and the authorized source URL. |
| Unsupported binary | Unavailable state with existing authorized file actions | Browser fixture with an indexed title and no extracted text. |

## Native viewer and search results evidence

These images come from the freshly initialized Windows release package and an isolated Meilisearch index. The fixtures are synthetic.

| View | Screenshot |
| --- | --- |
| Keyword results with Preview actions | [Results](ux5-evidence/package/keyword-results.png) |
| Hybrid results with Preview actions | [Results](ux5-evidence/package/hybrid-results.png) |
| PDF rendered in Chromium | [Native PDF](ux5-evidence/package/keyword-pdf.png) |
| Raster image decoded in Chromium | [Native image](ux5-evidence/package/keyword-image.png) |
| Office extracted text | [DOCX](ux5-evidence/package/keyword-office.png) |
| OpenDocument extracted text | [ODT](ux5-evidence/package/keyword-opendocument.png) |
| Source code and provenance | [HLSL](ux5-evidence/package/hybrid-source.png) |
| Dark-theme mobile dialog | [Mobile](ux5-evidence/package/keyword-mobile-dark.png) |

## Tests and release verification

The selected Document Access, Preview, and Source Location component run passed 100 tests in Release, including late-response suppression, cancellation, and timeout handling. The real browser fixture runs the Lantern HTTP and Blazor pipeline against SQLite and Meilisearch. It indexes text from the repository extractors and uses the Granite embedder for Hybrid Search. Both browser scenarios passed against the development build. The checks cover a visible loading state, actual Preview actions and displayed content, PDF rendering and fallback, image decoding, Office and ODT extraction, missing and unsupported files, a switch with a pending image request, category and search state, close behavior, and a dark mobile viewport. The existing Windows embedding workflow now runs this browser suite.

The Windows x64 release script built `Lantern-1.0.2-win-x64.zip`. The release validator accepted the package and its SHA-256 sidecar. The browser suite ran against the extracted application after `setup --portable` in an isolated directory. Both browser scenarios passed, alongside three Meilisearch content-store checks. The browser exercises the packaged CSS and JavaScript, the native file endpoint, and the interactive preview workflow.

The Linux x64 release script built `Lantern-1.0.2-linux-x64.tar.gz` on Debian under WSL. Its archive and SHA-256 sidecar passed the release validator. The extracted application completed `setup --portable` in a separate directory, and both browser scenarios passed. Playwright used its Ubuntu fallback Chromium build on Debian. The PDF viewer needed additional time to paint on this host. [Native PDF](ux5-evidence/linux/keyword-pdf.png) · [Native image](ux5-evidence/linux/hybrid-image.png) · [Extracted source](ux5-evidence/linux/hybrid-source.png)

Both verification builds omit the optional Granite model. The Hybrid fixtures load it from the local test resources and expose the real embedder to the package over loopback.

## Modified files

| Area | Files |
| --- | --- |
| Preview request and indexed text | `IDocumentPreviewService.cs`, `DocumentPreviewModels.cs`, `DocumentPreviewService.cs`, `MeilisearchDocumentContentStore.cs`, `DocumentPreviewEndpoints.cs` |
| Search presentation and crawler help | `DocumentPreviewPanel.razor`, `preview.js`, `CrawlerCreate.razor`, `CrawlerEdit.razor` |
| Tests and CI | `DocumentPreviewBrowserTests.cs`, `DocumentPreviewServiceTests.cs`, `DocumentPreviewUiTests.cs`, `PreviewTestSite.cs`, `.github/workflows/native-embedding.yml` |
| Guides and evidence | `README.md`, `docs/document-preview.md`, `docs/document-preview.ja.md`, `docs/work/ux_roadmap.md`, this report, and `ux5-evidence` |

## Remaining limits

Native PDF controls and page anchors depend on the browser. Raster preview works for images already represented in the index. The standard extractors do not perform OCR or generate searchable image records. Office and OpenDocument views show indexed text and available location metadata. The primary-index fallback does not have passage-level page, slide, or line mappings. User-facing application labels follow the existing English UI. The user guides are available in English and Japanese.

The Debian WSL test image lacked fonts for some Japanese glyphs. Their display in text previews depends on fonts available to the browser.
