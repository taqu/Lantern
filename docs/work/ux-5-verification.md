# UX-5 document preview verification

## Production search and upgrade correction

### Reported installation

The installed Windows app is `D:\Projects\CSharp\Lantern-1.0.2-win-x64\app\Lantern.Web.exe`, build `1.0.2+9f695f7.9f695f74d21c90da6831fd8879f35df05382f174`. Its packaged Razor search page has the Preview action. The installed `wwwroot/js/preview.js` has the same SHA-256 as the rebuilt package, `6D1F0DB7C11DF0DCFD03848237C6F1F462278E7179A06B48C052560241A0ADB6`. No Lantern process was running when inspection began. Browser verification launched a copy of that installed executable with copies of its SQLite database and Meilisearch data.

The installation configuration enables Document Access, inline delivery, downloads, Document Preview, native and extracted-text preview, and Hybrid Search. It targets `lantern-documents` for Keyword Search and `lantern-chunks` for Hybrid Search. The SQLite crawler profile for `CEDEC2005_Kawase.ppt` had `AllowDocumentAccess = false`. The crawl state was `Indexed` and its canonical ID matched the parent and 589 passages in Meilisearch. The parent had `.ppt` and extracted content. The slide 115 passage had both `slideNumber = 115` and `sourceLocation.startSlide = 115`. MIME metadata was null. The copied installed build reproduced a visible search result with both actions absent in Keyword and Hybrid Search and returned HTTP 403 for preview.

The newer package displayed **Preview requires crawler access** on the same existing results. After granting crawler access only in the copied database, the newer package opened extracted-text previews in both modes and returned slide 115 through the preview endpoint. The actual installation, its access settings, its credentials, and its indexes were preserved. No index migration, recrawl, or credential reset was needed to preview the existing PowerPoint.

### Visibility and authorization

- `Search.razor` renders the action when `PreviewService.IsPreviewCandidate(item)` is true. In `DocumentPreviewService.IsPreviewCandidate`, both global feature switches must be enabled and the search item must have a `DocumentAccess` grant. It also needs a permitted preview path. Extracted text uses the parent or passage index and requires the web opt-in for web results. Native PDF and raster previews require an eligible extension and both native preview and inline delivery settings. Existing file paths supply the extension when an older row omits it.
- Both modes use `MeilisearchSearchService.BuildDocumentAccessInfo`. It requires the document access service and global access flag, checks the indexed `SourceId` against approved crawler IDs, and permits only safe display URLs for web items. Previously, `if (!canOpen) return null` discarded the crawler grant whenever both binary delivery options were disabled. Now the grant survives and file actions are derived separately from the delivery options. The similar-document mapper follows the same rule. The explicit Download action retains its inline-format gate. For non-inline formats, the existing Open route serves an attachment when downloads are enabled.
- Opening a preview authorizes the exact ID against SQLite using `DocumentAccessService.AuthorizeSourceAsync`. The file must exist within the approved root and pass reparse-point checks. The preview reads content by canonical ID and verifies crawler ownership. Administrator authentication protects crawler configuration. Search categories select results, while crawler approval and source authorization govern preview access.
- `DocumentFormatDetector` and `PptExtractor` already handle legacy PowerPoint. The file crawler passes the extracted text and slides into the normal parent and chunk indexing services. Both result mappers use the crawler GUID and canonical document ID. Hybrid Search adds its representative chunk ID. Available slide metadata survives to the existing extracted-text panel. Native browser delivery identifies PDF and raster MIME types by the extension of the authorized source file.

### Fixture and workflow comparison

The previous `DocumentPreviewBrowserTests.SeedAsync` invoked extractors for fixture text but manufactured the parent and chunk rows and submitted them directly to Meilisearch. `PreviewTestSite.AddFileAsync` created SQLite crawl-state rows and `SeedCrawlersAsync` approved the test crawler. The browser suite used real document access and Meilisearch services. Separate service tests used a fake content store. The prior browser fixtures used default binary delivery options and an explicit access grant, so they bypassed both causes of the missing action. The new regression uses an administrator to start production crawl jobs from Lantern and waits for the production index writes before opening results as a search user.

The format regression covers legacy PPT, PPTX, PDF, DOCX, ODT, TXT, PNG, and HLSL. PNG previously had no crawler extraction path. The crawler now indexes supported raster files by filename, validates their format signature, and creates a title-only Hybrid chunk so the same native image preview can be opened in either search mode. Newly supported images that were skipped by earlier builds appear after a normal crawl. Existing file records and indexes keep their schema.

### Before-and-after checks

- `CrawlerIndexedPowerPointCanBePreviewedWithoutFileDelivery` failed before the production code change. The crawler-indexed PPT was returned in Keyword Search and Playwright timed out waiting for its Preview button. The same test passed after the access grant was retained.
- `ProductionCrawlerFilesOpenPreviews` runs once in Keyword mode and once in Hybrid mode. It verifies the compiled search and preview views, the contents of eight crawler-indexed formats, the native PDF frame and image decode, a slide location in Hybrid Search, and feedback for a crawler without access.
- `ExistingIndexSupportsPreviewWithLegacyMetadata` loads an existing parent row with its canonical ID, crawler, path and content, omitting the MIME type and extension. The published app opens its native PDF preview using the stored path. The copied-installation run separately verifies historical PowerPoint content and location on the actual index.

| Change | Files |
| --- | --- |
| Search grants and native format fallback | `MeilisearchSearchService.cs`, `SimilarDocumentService.cs`, `DocumentPreviewService.cs` |
| Raster files through the crawler | `DocumentFormat.cs`, `DocumentFormatDetector.cs`, `RasterImageExtractor.cs`, `DocumentProcessingService.cs`, `ServiceCollectionExtensions.cs`, `FileSynchronizationService.cs` |
| Search and admin feedback | `Search.razor`, `CrawlerDetails.razor` |
| Shipped defaults, regression, and upgrade guidance | `appsettings.json`, `DocumentPreviewBrowserTests.cs`, `PreviewTestSite.cs`, `document-preview.md`, `document-preview.ja.md` |

All access and preview settings already appear in `config/appsettings.example.json`. The packaged `appsettings.json` now defaults Document Access to disabled, matching the example and the default of `DocumentAccessOptions`. A new installation requires explicit document access and crawler approval. In the installed app, the persisted `config/appsettings.json` overrides the packaged defaults, including its older web preview setting. This correction preserved the persisted configuration.

### Windows release and crawler evidence

The self-contained Windows x64 package was built from `5a07c10` plus the workspace correction. The release validator accepted its archive contents, manifest, and checksum. Browser tests ran the extracted package in Production after `setup --portable` against an isolated Meilisearch instance. Only the published app dispatched the production crawl jobs in the package scenario. The package includes the native embedding runtime and Granite model. The fixtures use a separate loopback Granite embedder so the test can control the isolated index.

All 67 selected browser, Preview, and Document Access checks passed, along with 419 core tests. The published crawler also ran a fresh Keyword crawl of a copy of `CEDEC2005_Kawase.ppt` and opened that result. The existing-index run separately verified the same original file in both search modes using its existing index entries.

- [Windows release archive](../../artifacts/ux5-production-final/Lantern-1.0.2-win-x64.zip) · [SHA-256](../../artifacts/ux5-production-final/Lantern-1.0.2-win-x64.zip.sha256)
- [Keyword legacy PowerPoint](ux5-evidence/production-crawler/crawler-keyword-ppt.png) · [Hybrid legacy PowerPoint](ux5-evidence/production-crawler/crawler-hybrid-ppt.png) · [Keyword preview with both file delivery modes disabled](ux5-evidence/production-crawler/crawler-keyword-ppt-without-file-delivery.png)
- [Hybrid PowerPoint slide location](ux5-evidence/production-crawler/crawler-hybrid-pptx.png) · [Keyword native PNG](ux5-evidence/production-crawler/crawler-keyword-png.png) · [Hybrid source code](ux5-evidence/production-crawler/crawler-hybrid-source.png)
- [Installed build before correction](../../artifacts/ux5-installed-evidence/before-hybrid.png) · [Crawler access feedback after correction](../../artifacts/ux5-installed-evidence/denied-hybrid.png) · [Authorized Hybrid preview on the existing index](../../artifacts/ux5-installed-evidence/authorized-hybrid.png) · [Reported PowerPoint from the new crawl](../../artifacts/ux5-installed-evidence/crawler-keyword-actual-ppt.png)

## Earlier UX-5 verification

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

The pagination check uses a separate category with 30 indexed documents. On page two in each search mode, it opens a result below the fold with Enter, verifies the displayed text, and closes Preview with Escape. It checks that the URL, query, category, search mode, and result order are preserved and that focus and the scroll position return to the opening button.

The follow-up regression run exposed a mismatch between the shipped web-preview setting and the documented opt-in policy. Shipped settings now default `DocumentPreview:AllowWebContentPreview` to `false`. The HTTP regression verifies a `403` for a registered web document before any indexed preview content is read. The package browser fixture checks the same default against the running application.

Both rebuilt 1.0.2 x64 archives and their checksums passed release validation. Clean Windows and Linux installations passed the updated Keyword and Hybrid Chromium scenarios, including the pagination and web-preview checks. The targeted component suite passed all 100 tests.

The Windows x64 release script built `Lantern-1.0.2-win-x64.zip`. The release validator accepted the package and its SHA-256 sidecar. The browser suite ran against the extracted application after `setup --portable` in an isolated directory. Both browser scenarios passed, alongside three Meilisearch content-store checks. The browser exercises the packaged CSS and JavaScript, the native file endpoint, and the interactive preview workflow.

The Linux x64 release script built `Lantern-1.0.2-linux-x64.tar.gz` on Debian under WSL. Its archive and SHA-256 sidecar passed the release validator. The extracted application completed `setup --portable` in a separate directory, and both browser scenarios passed. Playwright used its Ubuntu fallback Chromium build on Debian. The PDF viewer needed additional time to paint on this host. [Native PDF](ux5-evidence/linux/keyword-pdf.png) · [Native image](ux5-evidence/linux/hybrid-image.png) · [Extracted source](ux5-evidence/linux/hybrid-source.png)

Both verification builds omit the optional Granite model. The Hybrid fixtures load it from the local test resources and expose the real embedder to the package over loopback.

## Modified files

| Area | Files |
| --- | --- |
| Preview request, indexed text, and defaults | `IDocumentPreviewService.cs`, `DocumentPreviewModels.cs`, `DocumentPreviewService.cs`, `MeilisearchDocumentContentStore.cs`, `DocumentPreviewEndpoints.cs`, `src/Lantern.Web/appsettings.json` |
| Search presentation and crawler help | `DocumentPreviewPanel.razor`, `preview.js`, `CrawlerCreate.razor`, `CrawlerEdit.razor` |
| Tests and CI | `DocumentPreviewBrowserTests.cs`, `DocumentPreviewServiceTests.cs`, `DocumentPreviewUiTests.cs`, `PreviewTestSite.cs`, `.github/workflows/native-embedding.yml` |
| Guides and evidence | `README.md`, `docs/document-preview.md`, `docs/document-preview.ja.md`, `docs/work/ux_roadmap.md`, this report, and `ux5-evidence` |

## Remaining limits

Native PDF controls and page anchors depend on the browser. Raster preview works for images already represented in the index. The standard extractors do not perform OCR or generate searchable image records. Office and OpenDocument views show indexed text and available location metadata. The primary-index fallback does not have passage-level page, slide, or line mappings. User-facing application labels follow the existing English UI. The user guides are available in English and Japanese.

The Debian WSL test image lacked fonts for some Japanese glyphs. Their display in text previews depends on fonts available to the browser.
