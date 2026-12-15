# Crawl Reliability Follow-up — Hybrid Indexing Readiness Timeout

## 1. Background

The previous crawl reliability correction improved progress accounting and stopped classifying processing failures as skipped documents.

However, the underlying indexing problem remains unresolved.

The current crawl result is:

```text
Discovered          19
Completed           19
Canceled             0
Indexed / Updated    2
Unchanged            0
Skipped              0
Failed              17
Deleted              0
```

The reported error is:

```text
indexing_unresolved:
    embedding_not_ready:
    Timed out waiting for hybrid indexing readiness.
    The parent document is indexed.
```

The previous implementation effectively changed the classification of the problem from Skipped to Failed without resolving the underlying processing issue.

This follow-up task must correct the hybrid indexing readiness lifecycle rather than modify error classification again.

## 2. Primary Objective

Ensure that every eligible document completes hybrid indexing regardless of normal embedding queue contention or the cumulative processing time of preceding documents.

A slow but healthy embedding pipeline must not cause document failures.

Do not resolve this issue merely by increasing timeout values or reclassifying unresolved documents as successful.

## 3. Locate the Exact Failure Path

Search the repository for the following literals:

```text
embedding_not_ready
indexing_unresolved
Timed out waiting for hybrid indexing readiness.
The parent document is indexed.
```

Identify the exact methods responsible for:

- Generating these errors.
- Waiting for hybrid indexing readiness.
- Determining whether embeddings are available.
- Starting the readiness timeout.
- Scheduling embedding operations.
- Updating document indexing metadata.
- Finalizing crawl progress.

Trace the complete execution path from document discovery to the final readiness result.

Before implementing a correction, establish why 17 of the 19 documents failed while two succeeded.

## 4. Verify the Readiness Predicate

Inspect the actual conditions used to determine whether a document is ready for hybrid search.

Determine whether readiness depends on:

- Parent document existence.
- Chunk document existence.
- Expected chunk count.
- Embedding availability.
- Embedding model identity.
- Embedding dimensions.
- Content fingerprint.
- Indexing task completion.
- Internal metadata.
- Search query results.

Verify that the readiness predicate matches the actual indexing architecture.

If Meilisearch-managed vectors are inspected, verify the vector retrieval API and response format against the bundled Meilisearch version.

Do not use semantic search ranking or the absence of a document from a limited search result as definitive evidence that its embeddings are missing.

Verify readiness for all required chunks, not merely the parent document.

Also verify that the predicate does not mistakenly require embeddings on parent documents when only chunk documents are intended to contain vectors.

## 5. Investigate Actual Embedding State

For every affected document, determine which of the following conditions applies:

1. Embedding generation has not started.
2. Embedding generation is queued.
3. Embedding generation is currently running.
4. Embedding generation completed successfully.
5. Embedding generation failed.
6. Embeddings exist, but the readiness predicate returns false.
7. Embeddings were generated but have not yet been committed to the index.

Collect evidence rather than inferring the actual state from the readiness timeout.

Determine whether the reported failed documents eventually become searchable through hybrid search after the crawl has ended.

## 6. Investigate Scheduling and Circular Dependencies

Inspect all concurrency controls used by the crawl and embedding pipelines.

Pay particular attention to:

- SemaphoreSlim.
- Channel-based queues.
- Worker concurrency limits.
- Parallel.ForEachAsync.
- Task.WhenAll.
- Shared cancellation tokens.
- CancellationTokenSource.CancelAfter.
- Per-document readiness polling.
- Indexing locks.

Check whether a document holds a semaphore or worker slot while waiting for embedding work that requires the same resource.

Check whether embedding workers require crawl processing to finish before they can execute queued work.

Check whether the readiness timeout begins before embedding work actually starts.

Check whether readiness polling consumes resources required by the embedding pipeline.

Eliminate any circular dependency, resource starvation, or inappropriate lock ownership.

Do not introduce additional polling or concurrency infrastructure until the existing scheduling behavior is understood.

## 7. Correct Hybrid Indexing Completion

Separate document preparation, embedding execution, indexing submission, and completion confirmation.

The conceptual lifecycle should be:

```text
Discovered
    -> Prepared
    -> Queued
    -> Embedding / Indexing
    -> Awaiting Confirmation
    -> Ready
```

Adapt these states to the existing architecture.

Normal queue waiting must not consume the embedding execution timeout.

A temporary lack of embeddings must not be treated as a terminal failure while the required operations remain healthy and pending.

If Lantern generates embeddings directly:

- Track the actual embedding work item.
- Await its completion without blocking resources needed by the embedding worker.
- Confirm vector indexing after submission.

If Meilisearch generates embeddings:

- Track the corresponding Meilisearch task UID.
- Follow the actual task lifecycle.
- Verify the completion semantics of the bundled Meilisearch version.
- Perform additional readiness verification only where genuinely necessary.

If both parent and chunk indexes are involved, track all required indexing operations for the same logical document.

Do not consider parent indexing alone sufficient for hybrid indexing success.

## 8. Remove Redundant Readiness Polling

Determine whether the current per-document readiness polling duplicates information already provided by the indexing task lifecycle.

Where task completion guarantees the required indexing state, use the task result as the authoritative completion signal.

Where additional asynchronous processing exists, track its explicit completion signal.

Avoid independent document-level polling loops when a shared task tracker or batch-level completion mechanism can provide equivalent guarantees.

Do not remove readiness verification without establishing that the replacement provides equivalent correctness.

## 9. Timeout and Failure Semantics

Maintain separate policies for:

- Queue waiting.
- Individual HTTP requests.
- Actual embedding execution.
- Remote indexing task monitoring.
- No-progress detection.
- User cancellation.

The following conditions must not immediately produce a terminal document failure:

- Healthy queued embedding work.
- Healthy running embedding work.
- Meilisearch tasks in enqueued or processing states.
- Temporary inability to retrieve task status.

A genuine provider failure, terminal indexing failure, or confirmed invalid embedding must remain visible as a failure.

If progress stops for a sustained period, report the unresolved operation with actionable diagnostics.

Do not allow indefinite waiting when the pipeline is genuinely stalled.

Do not merely increase the readiness timeout.

## 10. Crawl Completion

The crawl must remain active while required embedding and indexing operations are progressing normally.

Before reporting successful completion:

- Drain all required processing queues.
- Confirm completion of all required embedding operations.
- Confirm completion of all required indexing tasks.
- Resolve every logical document outcome.

A readiness monitoring deadline must not convert healthy pending work into Failed.

If completion cannot be established because of an infrastructure outage or a genuinely stalled operation, report the crawl as interrupted or unresolved according to the existing API design.

Preserve sufficient state to reconcile unfinished operations during a subsequent crawl.

## 11. Recover Existing Partially Indexed Documents

The reported failed documents may already exist in the parent document index.

Ensure that subsequent crawls correctly recover these partially indexed documents.

Specifically:

- Parent existence must not imply hybrid indexing readiness.
- Partially indexed documents must not incorrectly become Unchanged.
- Existing successful indexing operations should not be repeated unnecessarily.
- Pending indexing tasks should be reconciled before duplicate submissions.
- Missing or invalid chunk embeddings must be repaired.
- Existing valid embeddings should be preserved where possible.
- Document identity must remain stable.
- Recovery must not create duplicate search results or stale chunks.

Do not require users to delete the entire index or manually clear application data.

## 12. Diagnostic Logging

Add targeted diagnostics for the readiness lifecycle.

For each affected logical document, record:

- Crawl execution ID.
- Parent document ID.
- Expected chunk count.
- Confirmed indexed chunk count.
- Expected embedding count.
- Confirmed embedding count.
- Embedder identity.
- Embedding queue submission time.
- Actual execution start time.
- Actual execution completion time.
- Readiness monitoring start time.
- Relevant Meilisearch task UIDs.
- Last observed task states.
- Last observed readiness predicate result.
- Exact reason the readiness predicate remains false.
- Timeout category.
- Final document outcome.

Do not report only the generic message "embedding_not_ready".

Do not log document contents, raw embedding vectors, or credentials.

Provide sufficient aggregate information to determine whether the pipeline is slow, stalled, or incorrectly evaluated.

## 13. Required Regression Tests

### Test A: Slow but Healthy Embedding Pipeline

Create 19 distinct valid documents.

Use a controlled embedding provider with limited concurrency and predictable execution delays.

Ensure that the cumulative processing time exceeds the previous readiness timeout.

Every individual embedding operation must remain healthy.

Expected result:

```text
Discovered          19
Completed           19
Canceled             0
Indexed / Updated   19
Unchanged            0
Skipped              0
Failed               0
Deleted              0
```

Verify actual hybrid indexing readiness for every document.

### Test B: Repeated Crawl

Run the same crawl again without modifying the source.

Expected result:

```text
Discovered          19
Completed           19
Canceled             0
Indexed / Updated    0
Unchanged           19
Skipped              0
Failed               0
Deleted              0
```

Verify that unnecessary embedding generation does not occur.

### Test C: Partially Indexed State Recovery

Reproduce the current reported state:

- 19 discovered documents.
- Two fully indexed documents.
- Seventeen parent-indexed documents without confirmed hybrid readiness.

Run a new crawl.

Verify that all 19 documents become fully hybrid-searchable.

Verify that no valid document is incorrectly classified as Unchanged before its required indexing state has been confirmed.

### Test D: Readiness Predicate Correctness

Test readiness detection for:

- Missing parent document.
- Existing parent with missing chunks.
- Existing chunks with missing embeddings.
- Fully indexed documents.
- Incorrect embedding dimensions.
- Incorrect embedder identity.
- Previously indexed content with a changed fingerprint.
- Valid parent documents that intentionally contain no embeddings.

Verify that readiness is determined by the actual expected indexing state.

### Test E: Genuine Embedding Failure

Simulate a permanent embedding provider failure.

Verify that the affected document is correctly reported as Failed with an actionable error.

The implementation must not hide genuine failures behind an indefinite pending state.

### Test F: Resource Starvation

Run with minimal worker concurrency and more documents than available processing slots.

Verify that readiness monitoring cannot prevent embedding workers from making progress.

Verify that all healthy queued operations eventually complete.

### Test G: Cancellation and Restart

Cancel a crawl with outstanding embedding or indexing work.

Restart Lantern and execute the crawl again.

Verify that partially indexed documents are correctly recovered without duplicate indexing or stale chunks.

## 14. Non-Goals

Do not:

- Change Failed back to Skipped.
- Mark parent-only indexing as complete hybrid indexing.
- Disable embedding generation.
- Silently fall back to keyword-only indexing.
- Increase timeout values as the sole correction.
- Introduce unbounded concurrency.
- Introduce unnecessary new configuration options.
- Change search ranking behavior.
- Redesign unrelated UI components.
- Require users to rebuild the entire index as a workaround.
- Remove or weaken regression tests.

## 15. Acceptance Criteria

The task is complete only when:

- The exact root cause of the readiness timeout has been identified.
- All 19 valid documents complete hybrid indexing during a healthy crawl.
- Queue contention no longer produces readiness failures.
- Actual embedding availability matches reported readiness.
- Previously partially indexed documents are recoverable.
- Subsequent unchanged crawls produce deterministic results.
- Genuine failures remain accurately reported.
- No duplicate documents or stale chunks are introduced.
- Automated regression tests pass.
- Existing keyword and hybrid search functionality remains intact.

A change in progress counters alone is not an acceptable resolution.

## 16. Completion Report

Provide:

1. Exact root cause, including source file and method names.
2. Original readiness predicate and its failure conditions.
3. Original timeout scope and starting point.
4. Confirmed embedding state of the affected documents.
5. Original and corrected execution sequence.
6. Explanation of any scheduling or resource dependency corrections.
7. Before-and-after crawl results.
8. Actual hybrid indexing verification results.
9. Partial indexing recovery results.
10. Regression test results.
11. Remaining limitations.

Do not report completion until the original 19-document failure scenario has been reproduced and corrected.
