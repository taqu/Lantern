# Meilisearch indexing task lifecycle verification

## Cause and runtime evidence

The prior UX-5 correction added calls to `MeilisearchIndexingService.WaitAsync` from `FileSynchronizationService.SyncAsync` before it saved the file's indexing checkpoint. The existing `Meilisearch:TaskTimeoutSeconds` value was 60. The recent change applied that fixed observation window to each parent and passage write in production file crawl jobs. When either `WaitAsync` timed out, the caller caught the exception as a file failure and cleared the task UID. The task could still succeed in Meilisearch. A later crawl had no UID to reconcile and could submit the operation again.

The development data for the reported run was unavailable when inspected. The portable installation's copied Tasks API returned the following **older, unrelated** tasks with the same numeric UIDs. They all succeeded and there were zero enqueued or processing tasks in the copy. In particular, the copied instance's UIDs 19, 21 and 23 were passage writes. The reported errors identified parent writes. The copied records cannot establish the status of the reported tasks.

| UID | Batch | Index | Enqueued UTC | Started UTC | Finished UTC | Processing | Received / indexed |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 18 | 8 | `lantern-documents` | 18:45:29.656 | 18:45:33.514 | 18:45:35.783 | 2.269 s | 1 / 1 |
| 19 | 9 | `lantern-chunks` | 18:45:29.765 | 18:45:35.790 | 18:45:39.075 | 3.286 s | 121 / 121 |
| 20 | 8 | `lantern-documents` | 18:45:30.008 | 18:45:33.514 | 18:45:35.783 | 2.269 s | 1 / 1 |
| 21 | 9 | `lantern-chunks` | 18:45:30.024 | 18:45:35.790 | 18:45:39.075 | 3.286 s | 89 / 89 |
| 22 | 8 | `lantern-documents` | 18:45:30.693 | 18:45:33.514 | 18:45:35.783 | 2.269 s | 1 / 1 |
| 23 | 9 | `lantern-chunks` | 18:45:30.701 | 18:45:35.790 | 18:45:39.075 | 3.286 s | 90 / 90 |

All six tasks were document additions or updates on December 6, 2026. Their Tasks API error fields were null. The preceding development investigation separately observed 19 files reported as indexed before their writes finished, with some parent and chunk tasks completing about six to seven minutes after the job reported completion. That demonstrates that the observed end-to-end wait can exceed a minute. It does not establish which operation delayed UIDs 18–23 in the unavailable run.

The deterministic baseline regression prevented task 1 from being observed on the first wait. The old crawler finished before a second observation and the regression failed. Under the new code it kept the same UID and reconciled to the actual terminal state.

## Corrected behavior

- [`FileSynchronizationService`](../../src/Lantern.Crawling/Files/FileSynchronizationService.cs) saves the accepted UID, job, stage, file fingerprint, and timestamp before polling. It continues observing the original task after a timeout or communication failure. It records confirmed failures and cancellations separately from a temporarily unknown outcome. A canceled or restarted observer never substitutes a new write for a known unresolved UID.
- [`MeilisearchIndexingService`](../../src/Lantern.Infrastructure/Search/MeilisearchIndexingService.cs) checks observed tasks against the expected index, distinguishes enqueued and processing from terminal states, and keeps its per-window deadline separate from HTTP request and connection timeouts. An unavailable task record stays unknown and is shown in job diagnostics.
- [`MeilisearchChunkIndexingService`](../../src/Lantern.Infrastructure/Search/MeilisearchChunkIndexingService.cs) provides each obsolete-passage removal task to the same checkpointing path. The existing source, parent and chunk identity functions are unchanged. A changed file waits for its previous accepted operation before submitting a newer version.
- [`JobDispatcherService`](../../src/Lantern.Crawling/Jobs/JobDispatcherService.cs) keeps an active crawl running while it confirms indexing and waits for its workers on shutdown. [`CrawlerJobRepository`](../../src/Lantern.Infrastructure/Persistence/CrawlerJobRepository.cs) requeues interrupted jobs with durable checkpoints. [`MeilisearchTaskReconciliationService`](../../src/Lantern.Infrastructure/Search/MeilisearchTaskReconciliationService.cs) checks outstanding operations from detached and older jobs. It updates the matching file checkpoint only. Canceling a Lantern job stops the crawl without assuming that Meilisearch canceled its accepted writes.
- [`JobDetails.razor`](../../src/Lantern.Web/Components/Pages/Admin/JobDetails.razor) shows pending count, task UID, index, stage, submission time, observed status, and unknown outcomes. The checkpoint migration adds nullable columns and a SQLite index. It leaves Meilisearch indexes and credentials in place.

| Configuration key under `Meilisearch` | Default | Function |
| --- | ---: | --- |
| `TaskTimeoutSeconds` | 60 s | Observation window for an accepted crawl task. Its expiry triggers further observation. Other index maintenance callers retain their bounded wait. |
| `TaskPollIntervalMilliseconds` | 500 ms | Spacing between nonterminal observations, with a 100 ms floor. |
| `TaskReconciliationIntervalSeconds` | 30 s | Cadence for detached and historical pending tasks. |
| `HttpRequestTimeoutSeconds` | 100 s | Deadline of an individual HTTP request. |
| `ConnectTimeoutSeconds` | 10 s | Deadline for establishing the connection. |

Unknown observations in active jobs back off from two to 30 seconds between windows. File workers limit how many writes the crawler can have outstanding. Parent and passage submission stays sequential per file. Index settings and embedder configuration reuse the existing initialization guards. Meilisearch can still batch compatible requests internally. No new batching or embedding changes were introduced.

If the Meilisearch instance was restored and the task is missing or its UID points to a different index, the Jobs page retains the unresolved receipt for diagnosis. A canceled job can finish reconciling already accepted tasks. If only the parent stage had been submitted, a subsequent crawl can resume passage indexing.

An interruption before Lantern receives and persists the submission response still leaves no usable UID. The old development task data was unavailable, and the original task outcomes cannot be reconstructed from the portable instance. No changes were made to either installation.

## Same-corpus measurements

The previous Windows package from the UX-5 correction and the lifecycle-corrected Windows build were initialized separately. The same browser regression started normal file crawler jobs. The fixtures included PPT, PPTX, PDF, XLS, ODS, ODT, DOCX, TXT, HLSL and PNG. Hybrid used the real Granite model. Initial crawls discovered 10 files. Repeated crawls kept the same counts. One TXT was changed and its obsolete chunks were removed. An incremental file and a separate crawler added two more files.

| Measurement | Keyword before | Keyword after | Hybrid before | Hybrid after |
| --- | ---: | ---: | ---: | ---: |
| Initial crawl job | 1.625 s | 3.411 s | 5.825 s | 7.984 s |
| Unchanged crawl job | 0.187 s | 0.186 s | 0.188 s | 0.174 s |
| Modified-file crawl job | 0.171 s | 0.565 s | 0.719 s | 1.615 s |
| Index tasks, including settings and setup | 15 | 15 | 32 | 32 |
| Settings updates | 1 | 1 | 3 | 3 |
| Peak enqueued or processing tasks | 2 | 2 | 2 | 2 |
| Maximum queue wait | 186 ms | 53 ms | 1,110 ms | 498 ms |
| Maximum processing duration | 275 ms | 242 ms | 1,179 ms | 1,149 ms |
| Confirmed failures / unresolved tasks | 0 / 0 | 0 / 0 | 0 / 0 | 0 / 0 |
| Final parent documents / passages | 12 / 0 | 12 / 0 | 12 / 30 | 12 / 30 |

Across the two modes, HTTP logs recorded 39 document upsert requests in each run and 177 versus 102 individual task-status requests. A slower polling cadence trades some short-job latency for fewer requests. These are single-run observations and do not establish a throughput improvement. There was no evidence of a new per-file configuration update or a need to change batching. The corrected benchmark used 5.66 Meilisearch CPU seconds, reached a 123.6 MiB peak working set, and left about 0.6 MiB of allocated test database files after index cleanup. Job duration includes discovery, extraction, preparation and polling. Meilisearch processing includes embedding work. The comparison does not isolate those phase durations or attribute the unavailable original run's delay to a particular phase.

- [Before benchmark](../../artifacts/indexing-benchmark-before.log)
- [After benchmark](../../artifacts/indexing-benchmark-after.log)
- [Failing baseline regression](../../artifacts/indexing-red.log)
- [Passing lifecycle component tests](../../artifacts/indexing-green.log)

## Release verification and files

The controlled package check used an isolated real Meilisearch instance and held its REST embedder response beyond a one-second observation window. The Jobs page showed an unknown outcome, Meilisearch still showed task 105 as `Processing`, and the job had zero failures. Releasing the embedder let task 105 succeed. The passage index received one upsert, and the result was searchable in Keyword and Hybrid. The delayed path uses a deterministic REST response for this check. The separate corpus comparison uses the Granite model.

The release regression run passed 141 checks, including the confirmed failure path (`vector_embedding_error` from Meilisearch), Preview, Document Access, MCP, indexing, and crawl recovery. The latest component rerun passed all 31 selected checks. It includes successful and failed delayed outcomes, a temporary polling failure, an unchanged crawl, user cancellation and dispatcher restart. The same job resumed from SQLite and accepted no second submission for the original task.

The delivered archive passed four focused checks after its final build. Both ten-file corpus modes passed, the intentional error reported `vector_embedding_error` from task 56, and the delayed task 65 remained `Processing` past the observation window before succeeding with one passage submission. The Jobs page displayed the oldest pending task age. Confirmed crawl diagnostics include the Meilisearch error code and task UID, while the original error body stays in Meilisearch.

| Area | Files |
| --- | --- |
| File checkpoints and jobs | `FileState.cs`, `FileIndexingStage.cs`, `CrawlSyncStatus.cs`, `FileCrawlerConfiguration.cs`, `FileSynchronizationService.cs`, `FileCrawler.cs`, `JobDispatcherService.cs` |
| SQLite and recovery | `ICrawlStateRepository.cs`, `CrawledFileState.cs`, `CrawlStateRepository.cs`, `CrawlerJobRepository.cs`, `LanternDbContext.cs`, `20261208000000_TrackCrawlIndexingTasks.cs`, `LanternDbContextModelSnapshot.cs`, `MeilisearchTaskReconciliationService.cs` |
| Task observation and settings | `IDocumentIndexingService.cs`, `IChunkIndexingService.cs`, `IndexingTaskExceptions.cs`, `MeilisearchIndexingService.cs`, `MeilisearchChunkIndexingService.cs`, `MeilisearchClientFactory.cs`, `MeilisearchOptions.cs`, `ServiceCollectionExtensions.cs`, `config/appsettings.example.json` |
| Diagnostics and verification | `JobDetails.razor`, `FileCrawlerIntegrationTests.cs`, `DocumentPreviewBrowserTests.cs`, this report |

- [Verified Windows x64 archive](../../artifacts/indexing-delivery/Lantern-1.0.2-win-x64.zip) and [SHA-256 sidecar](../../artifacts/indexing-delivery/Lantern-1.0.2-win-x64.zip.sha256)
- [Release regression log](../../artifacts/indexing-final-acceptance.log) and [latest lifecycle component log](../../artifacts/indexing-final-components.log)
- [Delivered archive acceptance log](../../artifacts/indexing-delivery-acceptance.log)
- [Jobs page while the task outcome was unknown](../../artifacts/indexing-delivery/indexing-pending.png)
