# File crawl reliability report

## Root cause and reproduction

A controlled run of revision `3b579b9` reproduced both reported count patterns against 19 distinct text files. The test used a single file worker and made hybrid readiness unavailable after five files in the first crawl, then after three additional files in the second. The parent writes could complete throughout the test.

When the embedder was unready, `FileSynchronizationService` recorded a parent-only checkpoint and returned `Deferred`. `FileCrawler` added that outcome to Skipped and could report a successful crawl. The next run retried the parent-only documents. The reproduction establishes that readiness transitions explain the count pattern. The original deployment logs are unavailable, so the reason for its readiness transitions is undetermined.

Two separate timeout problems were confirmed by code inspection and regression tests. The native embedding HTTP endpoint shared a 60-second deadline across admission, queue residence, and inference, with an additional five-second admission timeout. A sound request could run out of time before the native worker began inference. The previous file task observer used fixed 60-second polling windows and repeated those windows indefinitely. An index stuck in one state could hold a worker indefinitely. A 15-second HTTP timeout in the startup preflight could also stop the embedder setup loop and leave hybrid readiness false.

## Pipeline and accounting

File discovery filters the configured paths, file sizes, and extensions before admitting documents to the bounded channel. The default channel capacity is 32 and the default file concurrency is two. Discovery waits when the channel is full. A scan holds one additional producer item while waiting for capacity. The dispatcher prevents overlapping jobs for the same crawler in SQLite, and the crawler instance also prevents overlapping direct calls. Extraction has its existing independent concurrency gate.

A worker checks the existing fingerprint, extracts and chunks changed content, and submits the parent document. It checkpoints and confirms each required Meilisearch task before proceeding. In hybrid mode it waits for readiness if needed, confirms stale passage removals, and writes passages in batches bounded by the existing count and payload settings. It records the final fingerprint as indexed after all required writes succeed. The same task observer confirms file-related deletions. A canceled or unresolved write with a known UID can be observed again after a restart.

Completed counts logical file outcomes. It equals indexed or updated plus unchanged, skipped, failed, and canceled. Unconfirmed documents count toward Failed with a diagnostic reason, and their crawl shows Indexing unresolved. Deleted is independent of Completed. The job API retains its existing failed status for unresolved jobs and stores an `indexing_unresolved` reason. The progress screen adds queued and active counts plus already-tracked pending task UIDs. Skips have eligibility reason codes and remain visible in file state. Job cancellation and host shutdown retain different outcomes through the dispatcher.

Meilisearch orchestrates embedding. For the Lantern-hosted REST endpoint, a bounded channel feeds a single native worker. External REST embedding stays under the configured Meilisearch embedder. The crawler does not schedule individual inference requests.

## Timeout lifecycle

| Scope | Before and after | Start, exception, and outcome |
| --- | --- | --- |
| Discovery channel and extraction gate | Wait until capacity or cancellation. No local deadline. | Queue admission or extraction gate entry. Cancellation stops local work. Discovered but unfinished files count as canceled. |
| Extraction | Extractor limits include file size and extracted text size. Extraction has no general elapsed-time default. | Bounds apply to input and extraction. Eligibility limits produce a skip reason. Invalid data or unexpected extraction failures produce a failure reason. Crawl cancellation takes precedence over an extractor's canceled result. |
| Native inference admission | Previously five seconds and part of the request lifetime. Now producer backpressure through the bounded channel. | The HTTP caller can cancel waiting by disconnecting. The native inference response deadline excludes queue residence. |
| Native inference execution | `Embedding:RequestTimeoutSeconds`, 60 seconds. | Starts at native worker execution. A response timeout returns HTTP 503. The synchronous native call can continue until it returns. |
| Embedder HTTP preflight | Fixed 15-second HTTP deadline, with setup retries at 30-second intervals. | Starts when the startup probe sends its HTTP request. Transport timeouts feed the retry loop. Host cancellation stops the probe. |
| Hybrid readiness for file indexing | `FileCrawling:HybridReadinessTimeoutSeconds`, 90 seconds. | One wait per crawl starts when the first confirmed parent needs an unready embedder. Expiry keeps parent progress and reports unresolved indexing. |
| Meilisearch connect and request | `Meilisearch:ConnectTimeoutSeconds`, 10 seconds, and `Meilisearch:HttpRequestTimeoutSeconds`, 100 seconds. | Apply to connections and individual HTTP requests. Status read timeouts and temporary responses trigger observation retries. A write timeout before a UID arrives leaves the request outcome unconfirmed. |
| Index initialization and synchronous maintenance | `Meilisearch:TaskTimeoutSeconds`, 60 seconds. | Starts after the administrative operation is submitted and its completion is awaited. A timeout does not establish the remote task outcome. |
| File indexing observation | `Meilisearch:CrawlTaskNoProgressTimeoutSeconds`, 900 seconds. Polling uses `TaskPollIntervalMilliseconds`, 500 ms by default. | Starts with observation of an accepted task. A state change resets the window. Earlier task completions also reset it while the task is enqueued. Temporary read failures back off with jitter and respect Retry-After inside the window. On expiry, the crawl records an unresolved result and keeps the UID. |
| Background reconciliation | `Meilisearch:TaskReconciliationIntervalSeconds`, 30 seconds. | An immediate pass runs after credentials are ready. Later passes revisit pending UIDs outside active jobs and apply confirmed terminal statuses. |
| Explicit user cancellation and host shutdown | Separate dispatcher and host signals. | A user cancel stores the completed and canceled counts. Shutdown preserves active checkpoints for startup recovery. Cancellation of local observation leaves accepted remote tasks available for reconciliation. |

## Verification

| Controlled result | Discovered | Indexed or updated | Unchanged | Skipped | Failed | Canceled |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Baseline, first crawl | 19 | 5 | 0 | 14 | 0 | 0 |
| Baseline, second crawl | 19 | 3 | 5 | 11 | 0 | 0 |
| Updated, first slow crawl | 19 | 19 | 0 | 0 | 0 | 0 |
| Updated, unchanged rerun | 19 | 0 | 19 | 0 | 0 | 0 |
| Updated, three files edited | 19 | 3 | 16 | 0 | 0 | 0 |

The slow fixture verified all 19 deterministic IDs and their actual indexed contents. It filled all eight configured queue slots plus the waiting producer, with at most two active workers. Each artificial operation took 6.2 seconds and the first crawl exceeded 60 seconds. The complete three-run test took 76.6 seconds on Windows, including 22 delayed writes, setup, and assertions. This is a reliability workload with artificial delays.

The Windows Meilisearch 1.57.0 run passed 116 tests, including keyword and native hybrid browser workflows. Both indexed 19 parent rows and retained all 19 on the unchanged run. Hybrid verified 41 passage rows and checked that replacing content removed obsolete passages while preserving the surviving passage ID. The full browser workflows took 27.2 seconds in keyword mode and 41.8 seconds in hybrid mode. These are end-to-end test durations, including discovery, multiple crawls, search, and preview.

The Debian WSL run passed 118 tests against Meilisearch 1.57.0, including the slow 19-file regression and both browser workflows. The final Linux follow-up passed 29 crawler and passage-indexing tests. Windows follow-up runs passed 82 crawler, configuration, and job tests, both browser workflows, and nine passage-indexing and unresolved-job tests. The passage test confirmed a split write and removal of a passage whose replacement became too short to index.

The task tests covered a temporary HTTP failure, rate limiting, healthy queue progress beyond the previous simulated deadline, a stalled task, terminal failure, explicit cancellation, and process restart. They verify retained task UIDs and a single submission during observation retries. The embedding suite passed 31 tests on Windows and Linux, including queue backpressure, client disconnect, a deadline that excludes queue wait, and stalled inference.

## Files and limits

Added `20261215000000_AddFileCrawlProgress.cs` and `fix_crawl_report.md`. Files removed **0**.

| Area | Modified files |
| --- | --- |
| Core crawl and job models | `CrawlStatus.cs`, `CrawlSyncStatus.cs`, `FileCrawlResult.cs`, `FileCrawlerConfiguration.cs`, `FileIndexingStage.cs`, `IFileCrawler.cs`, `CrawlerJob.cs`, `JobProgress.cs` |
| Core search interfaces and readiness | `HybridSearchReadiness.cs`, `IChunkIndexingService.cs`, `IDocumentIndexingService.cs` |
| Crawl services | `FileCrawler.cs`, `FileCrawlingOptions.cs`, `DeletionReconciler.cs`, `FileSyncOutcome.cs`, `FileSynchronizationService.cs`, `JobDispatcherService.cs`, `Lantern.Crawling/ServiceCollectionExtensions.cs` |
| Embedding and extraction | `EmbeddingServer.cs`, `InferenceQueue.cs`, `InferenceWorker.cs`, `DocumentProcessingService.cs`, `EmbedderSetupService.cs` |
| Persistence and Meilisearch | `CrawlStateRepository.cs`, `CrawlerJobRecord.cs`, `CrawlerJobRepository.cs`, `LanternDbContextModelSnapshot.cs`, `MeilisearchChunkIndexingService.cs`, `MeilisearchClientFactory.cs`, `MeilisearchIndexingService.cs`, `MeilisearchOptions.cs`, `MeilisearchTaskReconciliationService.cs` |
| Admin pages | `CrawlerDetails.razor`, `CrawlerList.razor`, `JobDetails.razor`, `Jobs.razor` |
| Configuration and operations | `appsettings.json`, `appsettings.example.json`, `configuration.md`, `configuration.ja.md`, `indexing.md` |
| Tests | `EmbeddingServerTests.cs`, `InferenceTests.cs`, `AppSettingsExampleTests.cs`, `FileCrawlerIntegrationTests.cs`, `ChunkIndexingIntegrationTests.cs`, `DocumentPreviewBrowserTests.cs`, `MultilingualSearchIntegrationTests.cs` |

Lantern can reconcile writes whose task UID it received. A lost submission response or a process interruption before its UID is saved can require examining Meilisearch task history. Stable document and passage IDs make a later reprocessing write idempotent at the index level. A terminal provider error is reported for a later crawl instead of resubmitting an ambiguous error in a loop. External provider HTTP deadlines and inference implementation are controlled by that provider and Meilisearch.

Parent requests remain per document. Passage writes group chunks from one logical document. The per-crawl summary records throughput and peak queue and worker usage. Task submissions, batch sizes, and observation retries are structured events that can be aggregated by the logging system. The web crawler uses its existing URL pipeline.
