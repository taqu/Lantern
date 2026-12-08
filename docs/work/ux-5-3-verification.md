# UX-5 production correction 03 verification

## 1. New files reported as indexed before they were searchable

The development crawl job recorded 19 discovered, processed, and indexed files with zero failures. It finished at 16:53:08. Meilisearch still had writes outstanding. Parent tasks including 77–78 succeeded at 16:59:30 and passage tasks including 79–80 succeeded at 17:00:14. Both indexes eventually contained the current crawl. The reported missing filenames were unspecified, so this investigation reproduced the interval in which the job had reported completion while the index was still processing writes.

Before the change, [`FileSynchronizationService.SyncAsync`](../../src/Lantern.Crawling/Files/FileSynchronizationService.cs#L24) returned an indexed outcome after recording a task UID and setting `IndexingPending`. [`JobDispatcherService`](../../src/Lantern.Crawling/Jobs/JobDispatcherService.cs#L164) used that outcome to complete the job. `CrawlCompletionAndRegisteredSourceAgreeWithSearch(replaceCrawler: false)` failed against real Meilisearch because SQLite still reported `IndexingPending` immediately after the production job completed.

Production file crawl jobs now wait for the parent task and, where applicable, the passage task before counting a file as indexed. The parent remains available to Keyword Search if Hybrid indexing fails or is deferred. The job records Meilisearch failures in its diagnostics. [`MeilisearchChunkIndexingService.ReplaceDocumentChunksAsync`](../../src/Lantern.Infrastructure/Search/MeilisearchChunkIndexingService.cs#L302) also checks stale-passage deletion tasks independently. [`CrawlStateRepository.TryResolvePendingIndexingAsync`](../../src/Lantern.Infrastructure/Persistence/CrawlStateRepository.cs#L36) updates older pending crawl records only when their task UID still matches. The same completion regression passed after the correction.

## 2. Duplicate documents

The development indexes were `lantern-dev-documents` and `lantern-dev-chunks`. They contained 38 parent documents and 4,530 chunks. The current SQLite database had 19 indexed files under one crawler. The separate portable installation uses `lantern-documents` and `lantern-chunks`. Both development indexes use `id` as the primary key.

The reported duplicates already existed in Meilisearch. The older documents and chunks had a different crawler GUID that was absent from SQLite. The paths matched within each pair. The following identifiers are shortened. The representative and score shown here came from the reproducible title queries. The original screenshot's query terms were unspecified.

| Source | Registered state | Document ID | Chunk ID from title query | Keyword parent / Hybrid score |
| --- | --- | --- | --- | --- |
| Legacy PPT | Retired crawler `2c94818d` | `759ef128` | `0bf1b8c9` | 1.000 / 1.000 |
| Legacy PPT | Registered crawler `6b1fe5c6` | `6630405e` | `8b73e23d` | 1.000 / 1.000 |
| PDF | Retired crawler `2c94818d` | `a5557e77` | `a0c6eb8f` | 0.914 / 0.914 |
| PDF | Registered crawler `6b1fe5c6` | `9d5381c8` | `7fc6ec00` | 0.914 / 0.914 |

For each title query, the raw parent and chunk Keyword queries returned 28 results and the raw Hybrid query returned 12. Both IDs for the reported file survived Meilisearch's `distinct: documentId`. The stand-alone semantic probe needed the development embedder, which was offline when the live index was inspected. The copied-index run starts the embedder on the stored endpoint and verifies genuine Hybrid Search.

[`CrawlerManagementService.DeleteAsync`](../../src/Lantern.Web/Administration/CrawlerManagementService.cs#L145) removes crawler registration and crawl state while retaining Meilisearch rows. Restoring the collection under a new crawler GUID generates new canonical IDs. The source-scoped identity is intentional. Git history shows the previous UX-5 change edited file MIME metadata, preview grants and the access default. It left document identity, chunk identity, indexing task handling and Meilisearch's distinct key in place.

`CrawlCompletionAndRegisteredSourceAgreeWithSearch(replaceCrawler: true)` reproduced the behavior through two crawls of the same real file under different crawler IDs and the normal crawler deletion service. The isolated index held two rows and document search returned two cards before the correction. It still holds both rows after the correction, and document search returns exactly one result and a total of one.

[`MeilisearchSearchService.BuildDocumentListFilterAsync`](../../src/Lantern.Infrastructure/Search/MeilisearchSearchService.cs#L428) applies the SQLite crawler registry to owned file and web records before ranking, engine-level distinct, counts and pagination. Paused crawlers remain registered. Legacy records without ownership remain compatible. Records belonging to retired crawler IDs stay on disk and are excluded from document search. Two registered crawler sources remain separate identities, including an intentional overlap. Distinct filenames and paths continue to use the existing source-scoped identity. Chunk selection still uses the engine's ranking and the UX-2 score threshold. Existing indexes require no schema change or rebuild.

## 3. Preview appeared disabled for both reported files

The affected development application inherited `DocumentAccess:Enabled=false` from the tracked default. `DocumentPreview:Enabled`, native preview and extracted text were enabled. The registered crawler also had `AllowDocumentAccess=false`. These are two independent gates. The PPT and PDF files exist, each has a canonical ID and indexed content, and their stored content type is optional. The PPT has slide 115 and the PDF has page 63. For native PDF preview, the authorized source extension determines the MIME type.

[`DocumentPreviewService.GetAvailability`](../../src/Lantern.Infrastructure/DocumentPreview/DocumentPreviewService.cs#L52) distinguishes configuration, crawler approval, missing metadata and unsupported format before showing the action. The existing authorized preview request still checks the canonical source and file access, and reports source absence or request failure inside the panel. [`Search.razor`](../../src/Lantern.Web/Components/Pages/Search.razor#L352) now renders the availability message separately from the indexed location. The existing panel serves native PDF and extracted legacy PPT text. Downloads can remain disabled.

The previous release reproduced two cards for each reported file and displayed **Preview disabled**. The corrected release showed one card for each file in both modes. With the copied configuration disabled, the page displayed **Preview disabled by configuration**. With global access enabled and crawler approval off, it displayed **Preview requires crawler access**. Enabling both only in the copy opened the PDF and legacy PPT previews. The preview endpoint confirmed the indexed page 63 and slide 115. Both Meilisearch indexes retained their original records. The live crawler and deployment settings were preserved.

## Release and incremental regression coverage

The isolated browser workflow uses the production crawler from the extracted package after `setup --portable`. The corpus includes PDF, legacy PPT, PPTX, DOCX, TXT, ODT, HLSL and PNG. It verifies initial discovery, unchanged recrawl, stable identity, modification with obsolete passage removal, incremental addition, a single card for a deck with multiple matching chunks, and displayed preview content in Keyword and Hybrid Search. The previous-schema PDF fixture also opens with its original canonical ID and without extension or MIME metadata. The actual development snapshot retains its original parent and passage index names and contents.

| Published crawler run | Keyword parent rows | Hybrid parent rows | Hybrid passage rows |
| --- | ---: | ---: | ---: |
| Before initial crawl | 0 | 0 | 0 |
| Initial crawl, 8 discovered and indexed | 8 | 8 | 28 |
| Unchanged crawl, 8 skipped as unchanged | 8 | 8 | 28 |
| Existing TXT updated | 8 | 8 | 24 |
| New TXT added | 9 | 9 | 25 |
| Separately scoped crawler without preview approval | 10 | 10 | 26 |

All tasks in the main corpus ended in `Succeeded`. The Keyword run recorded task UIDs 27–39, and the Hybrid run recorded 41–68. The modified TXT retained its document ID and the surviving chunk kept its ordinal ID. Four stale chunks disappeared. Three raw matching deck chunks produced one document card whose representative had slide 2. The separate failed-task regression recorded `vector_embedding_error` for task 97. The crawl counted the failure, and the successfully indexed parent was searchable by Keyword.

The Windows x64 archive was validated for layout, manifest and SHA-256. The selected regression run passed 220 checks, including the packaged crawl workflow, Preview, access controls, Hybrid relevance and pagination, and MCP credential lifecycle and Reveal/Copy. One UX-3 theme test observed an aborted navigation during the combined run. The isolated UX-3 rerun passed all five theme and layout checks, including that test and the unchanged visual baselines. All 419 core tests passed.

File jobs continue to use the configured Meilisearch task timeout. If the embedder is unavailable, Keyword remains usable after the parent write succeeds. A later crawl can retry the deferred passages. The final package was exercised on Windows x64. Evidence from the user's reports stays in local artifacts.

- [Windows archive](../../artifacts/ux53-final/Lantern-1.0.2-win-x64.zip) and [SHA-256 sidecar](../../artifacts/ux53-final/Lantern-1.0.2-win-x64.zip.sha256)
- [Baseline failure log](../../artifacts/ux53-red-production-jobs.log) and [final acceptance log](../../artifacts/ux53-final-tests.log)
- [Theme and layout rerun](../../artifacts/ux53-theme-rerun.log)
- [Before, duplicate PPT](../../artifacts/ux53-existing-evidence/before-ppt-hybrid.png) and [after, authorized PPT](../../artifacts/ux53-existing-evidence/authorized-ppt-hybrid.png)
- [Before, duplicate PDF](../../artifacts/ux53-existing-evidence/before-pdf-hybrid.png) and [after, authorized PDF](../../artifacts/ux53-existing-evidence/authorized-pdf-hybrid.png)
