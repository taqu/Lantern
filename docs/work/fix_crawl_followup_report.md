# Hybrid indexing readiness follow-up

## Root cause and original sequence

`DirectoryEnumerator.EnumerateAsync` discovers files and `FileCrawler.RunAsync` feeds a bounded channel. Its workers call `FileSynchronizationService.SyncAsync`, which extracts the document, prepares passages, submits the parent upsert and confirms it through `TrackAndObserveAsync` and `ObserveAsync`. Meilisearch receives passage upserts in `MeilisearchChunkIndexingService.SubmitChunkUpsertAsync`. Its REST embedder calls Lantern's `EmbeddingServer.HandleEmbedAsync`, which queues inference for `InferenceWorker.RunInferenceLoop`. `FileCrawler.RunAsync` drains the workers, reconciles outstanding tasks and publishes the final counters. `JobDispatcherService` applies `CrawlerJob.UnresolvedIndexingPrefix` when the final crawl status is `IndexingUnresolved`.

Originally `SyncAsync` waited for `HybridSearchReadiness.IsReady` before submitting any passages. `EmbedderSetupService.ExecuteAsync` set that global flag from a periodic semantic query. The predicate covered query connectivity at the time of the last probe. It had no inputs for a file's identity, parent, passage count, vectors, dimensions, fingerprint or indexing task status.

`FileCrawler.RunAsync` cached one readiness task for the entire scan. The first document reaching the gate with a confirmed parent started the 90-second `FileCrawling:HybridReadinessTimeoutSeconds` window. After expiry later files immediately inherited the same faulted task, even if they had just reached the gate. `SyncAsync` emitted `embedding_not_ready` and persisted the parent checkpoint. Meilisearch received no passage submission on that path.

The controlled baseline allowed two files through the gate, then made the query probe unavailable. It reproduced 19 parent upserts and the exact two indexed and 17 failed crawl result. In that reproduction the 17 had confirmed parents and had never reached passage submission, so their embedding work was absent and no background embedding work remained for them after the crawl. The original machine's task history, index and logs were unavailable. The reason the probe failed in that deployment and the later state of those specific documents remain unverified.

## Corrected sequence

1. Prepare the files and confirm their parent upserts. Recover known task UIDs from persisted checkpoints before resubmitting.
2. Wait for hosted model initialization, HTTP listener startup and Meilisearch embedder settings confirmation. A semantic query updates search health independently. Model setup failures identify the failed phase or settings task.
3. Reconcile current passage IDs, prune obsolete passages and repair invalid vectors. Track pruning, partial upserts and final upserts by Meilisearch task UID. Valid vectors survive in-place updates under the same rendered template.
4. Confirm the submitted Meilisearch tasks and read the stored passage documents once to verify the committed result. Match the expected eligible IDs and passage content and require a finite 384-dimensional vector under the configured embedder for each eligible passage. The parent check covers document content and source metadata. Parents can intentionally have no vector.
5. Record the final document outcome and drain crawl workers before completing the scan. Cancellation or a sustained loss of remote progress leaves accepted UIDs available for the next crawl.

File workers wait asynchronously on an independent Meilisearch scheduler and inference worker. The original gate consumed a shared crawl deadline before passage submission. The corrected setup wait observes setup milestones, and submitted settings and indexing tasks use the existing remote progress window. A status transition, advancing batch steps or completed work ahead of an enqueued task extends that window. A steady status with no observable progress eventually reports the unresolved operation. HTTP request timeouts and the inference execution timeout remain separate. Lantern's inference timeout begins after the worker signals execution start.

The Meilisearch v1.59.0 verification uses the documents endpoint with `retrieveVectors=true`. The response stores vectors under `_vectors[embedder].embeddings`. The tests also execute keyword and hybrid queries. Search ranking plays no role in readiness. [Meilisearch documents API](https://www.meilisearch.com/docs/reference/api/documents/list-documents-with-get) · [Meilisearch v1.59.0 batch API](https://github.com/meilisearch/meilisearch/blob/v1.59.0/crates/meilisearch/src/routes/batches.rs)

## Crawl results

| Scenario | Discovered | Completed | Indexed or updated | Unchanged | Skipped | Failed | Canceled | Deleted |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Original code with a controlled probe outage | 19 | 19 | 2 | 0 | 0 | 17 | 0 | 0 |
| Corrected code with slow, healthy inference | 19 | 19 | 19 | 0 | 0 | 0 | 0 | 0 |
| Identical second crawl | 19 | 19 | 0 | 19 | 0 | 0 | 0 | 0 |
| Restart from two complete and 17 parent-only files | 19 | 19 | 17 | 2 | 0 | 0 | 0 | 0 |

The live test verifies all 19 stored vectors by stable passage ID and confirms all 19 documents in a hybrid query. The repeat crawl makes zero additional indexing inference calls. Recovery preserves the two valid vectors and verifies the 17 repaired vectors. Additional checks cover missing parents, missing passages, empty vectors, wrong embedder identity, invalid dimensions, a content change with the same file size and timestamp, obsolete passages, permanent provider failure and restart with a pending passage task.

## Test runs

- All 44 focused crawl, indexing and embedder configuration tests passed against Meilisearch v1.59.0.
- The 19-file Meilisearch v1.59.0 test uses one file worker and one controlled inference slot. Each inference takes five seconds and total crawl time exceeds 90 seconds. The slow fixture runs separately from other test collections because their tasks share the Meilisearch scheduler and use shorter deadlines.
- Four passage retrieval integration tests passed with the real Granite model and Meilisearch v1.59.0. The Core suite passed 433 tests and the Embedding suite passed 31 tests.
- The broader integration run passed 590 tests and skipped one. It reported 27 failures, including Windows DPAPI user-profile errors in credential and token tests in the sandbox. All four Meilisearch credential tests passed when rerun with access to the Windows user profile.

## Operational limits

- An unchanged hybrid crawl re-extracts the source and reads stored parent and passage documents to verify their current contents. This incurs extraction and read I/O.
- For Meilisearch-managed REST calls, Lantern can correlate the document with Meilisearch task timing and independently log the inference request's queue, start and finish times by HTTP trace ID. The REST request payload carries text and no Meilisearch task or document ID, so individual HTTP trace IDs cannot be joined reliably to document IDs.
- Restart reconciles persisted task UIDs. If a submission response is lost before Lantern receives the UID, a later scan can resubmit the operation. Stable document and passage IDs prevent duplicate search results.
- This follow-up covers the file crawler. Its tests use a controlled 384-dimensional provider and an isolated Meilisearch index. The original deployment was unavailable for direct verification.
