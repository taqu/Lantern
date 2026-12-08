# Critical Regression — Meilisearch Indexing Task Lifecycle

## 1. Background

Recent corrective implementations of UX-5 have introduced or exposed a critical indexing regression.

Crawl jobs now report multiple indexing timeouts.

Observed errors:

```text
Meilisearch index document, task 23 did not finish
within 60 seconds. Its outcome is unknown.

Meilisearch index document, task 22 timed out.
Its outcome is unknown.

Meilisearch index document, task 21 did not finish
within 60 seconds. Its outcome is unknown.

Meilisearch index document, task 19 did not finish
within 60 seconds. Its outcome is unknown.

Meilisearch index document, task 18 did not finish
within 60 seconds. Its outcome is unknown.
```

Affected document formats include PPT, PPTX, PDF, XLS, and ODS.

Previous manual verification also identified missing newly crawled documents and duplicated search results.

The relationship between these defects has not yet been established.

Treat this as a P0 regression in Lantern's core indexing infrastructure.

Suspend unrelated UX-5 development until indexing correctness has been restored.

## 2. Mandatory Investigation Rules

- Do not increase the timeout as the sole corrective action.
- Do not disable indexing completion verification.
- Do not treat a polling timeout as a confirmed indexing failure.
- Do not treat an accepted indexing request as successful indexing.
- Do not blindly retry tasks whose outcomes are unknown.
- Do not delete or recreate existing user indexes.
- Do not change document identity generation without a compatibility strategy.
- Do not introduce speculative architectural changes.
- Identify the actual root cause using runtime evidence.

## 3. Inspect Recent Git Changes

Review the recent UX-5 corrective implementations.

Compare the current indexing implementation with the last known working implementation.

Identify changes affecting:

- Meilisearch task completion polling.
- Timeout handling.
- HTTP client timeouts.
- Cancellation tokens.
- Document indexing.
- Chunk indexing.
- Index settings updates.
- Embedding generation.
- Batch submission.
- Retry behavior.
- Crawl job completion.
- Document identity.
- Incremental indexing.

Determine whether a new fixed 60-second completion timeout has been introduced.

Identify the actual source files, methods, and configuration values responsible for the observed error.

## 4. Inspect Meilisearch Task State

Query the actual Meilisearch Tasks API.

Inspect the affected task UIDs:

- 18
- 19
- 20
- 21
- 22
- 23

Where these tasks are still available, record:

- Task UID.
- Batch UID, if supported.
- Index UID.
- Task type.
- Current status.
- Enqueued timestamp.
- Started timestamp.
- Finished timestamp.
- Processing duration.
- Received document count.
- Indexed document count.
- Error details.

Inspect all currently enqueued and processing tasks.

Determine whether an earlier task is delaying subsequent indexing operations.

Inspect pending settings updates, embedder configuration updates, and index creation tasks.

Do not report a task as failed unless its actual final state confirms failure.

If the original tasks are no longer available, explicitly report that limitation and reproduce the failure using isolated test indexes.

## 5. Investigate Indexing Performance

Measure the time spent in:

- File discovery.
- Document extraction.
- Document preparation.
- Chunk generation.
- Embedding generation.
- Indexing request submission.
- Meilisearch queue waiting.
- Meilisearch processing.
- Task status polling.

Collect relevant CPU, memory, and disk usage information.

Inspect the local embedding service and LlamaPure logs where applicable.

Determine whether slow indexing is caused by:

- Excessive task submission.
- Large embedding workloads.
- Repeated index settings updates.
- Full index rebuilding.
- REST embedder failures or retries.
- Resource contention.
- Incorrect HTTP timeout configuration.
- Incorrect polling behavior.
- Cancellation token misuse.

Do not disable embedding functionality merely to make indexing faster.

Compare keyword-only and embedding-enabled indexing in a controlled environment.

## 6. Correct Task Lifecycle Handling

Meilisearch indexing operations are asynchronous.

The application must distinguish the following states:

- Enqueued.
- Processing.
- Succeeded.
- Failed.
- Canceled.
- Outcome unknown due to a temporary polling or communication failure.

The first five states correspond to Meilisearch task statuses.

An unknown outcome is a Lantern-side observation, not a Meilisearch terminal task status.

An HTTP response accepting a task is not evidence of successful indexing.

A polling timeout must not automatically transition the indexing operation to a confirmed failure.

Persist or otherwise reliably retain the task UID and its association with the corresponding indexing operation.

Use the existing crawl job persistence infrastructure where practical.

## 7. Reconcile Pending Tasks

Implement reliable reconciliation for submitted indexing tasks.

When polling reaches its configured deadline:

- Preserve the task UID.
- Preserve the associated document identities.
- Record that the outcome remains unknown.
- Avoid submitting the same operation again blindly.
- Continue or resume status verification through the existing background processing infrastructure.

When the task eventually reaches a terminal state:

- Record success if it succeeded.
- Record the actual error if it failed.
- Record cancellation if it was canceled.
- Update the associated crawl job appropriately.

Support application restart recovery for pending tasks where the existing architecture permits it.

Handle missing task records and temporary communication failures explicitly.

Do not leave indexing operations indefinitely unresolved without administrator-visible diagnostics.

## 8. Correct Timeout Configuration

Inspect and distinguish:

- HTTP request timeout.
- Connection timeout.
- Task polling interval.
- Individual polling request timeout.
- Task completion observation deadline.
- Crawl job cancellation.
- Application shutdown cancellation.

These are separate concerns.

Do not reuse a short HTTP timeout as the maximum duration of a potentially long-running indexing task.

Make operational timeout values configurable where appropriate.

Use documented defaults consistent with the existing configuration system.

Use bounded polling intervals and backoff where necessary.

Avoid tight polling loops.

Document the behavior of each applicable timeout.

Ensure supported settings are included in appsettings.example.json.

## 9. Review Indexing Submission Strategy

Inspect whether Lantern submits and waits for a separate Meilisearch task for every document or chunk.

Where justified by measured evidence, improve submission efficiency using bounded batches.

Batching must:

- Preserve deterministic document identities.
- Respect payload size limits.
- Preserve document-to-task associations.
- Preserve error attribution.
- Avoid unbounded memory usage.
- Avoid unbounded pending task accumulation.
- Preserve cancellation behavior.

Apply backpressure when the indexing queue grows excessively.

Do not replace the entire indexing architecture unless a demonstrated defect requires it.

## 10. Prevent Repeated Index Configuration

Verify that index configuration and settings updates are not executed unnecessarily for each document.

Inspect:

- EnsureIndexAsync or equivalent.
- ConfigureAsync or equivalent.
- Searchable attributes.
- Filterable attributes.
- Primary key configuration.
- Embedder configuration.
- Index schema checks.

Apply index settings changes only when required.

Ensure concurrent indexing operations do not repeatedly trigger identical configuration updates.

Preserve existing primary keys and index compatibility.

Do not trigger full reindexing unnecessarily.

## 11. Preserve Indexing Idempotency

Ensure that temporary communication failures and task polling timeouts cannot create duplicate logical documents.

Verify:

- Stable document IDs.
- Stable or correctly replaceable chunk IDs.
- Consistent normalized source identities.
- Correct update semantics.
- Correct chunk replacement.
- Retry safety.
- Concurrent crawl behavior.
- Incremental indexing.

Before retrying an operation whose outcome is unknown, attempt to reconcile its original task status.

Account for newer document updates so that delayed retries cannot overwrite newer indexed content.

Do not generate a new logical document ID for every indexing attempt.

Do not conceal duplicate stored records through UI-only filtering.

## 12. Correct Crawl Job Status

The crawl job must not report a confirmed successful indexing result before the required indexing tasks have succeeded.

Similarly, it must not report a confirmed indexing failure solely because task polling timed out.

Use the existing job state model where possible.

Distinguish:

- Extracting documents.
- Submitting indexing operations.
- Waiting for indexing completion.
- Completed.
- Completed with confirmed errors.
- Pending task reconciliation.
- Canceled.

If additional job states are necessary, implement them consistently across persistence, API responses, and the administration UI.

Display meaningful progress information.

Report successful, failed, and pending document counts separately where appropriate.

Do not display fabricated progress percentages.

## 13. Administration Diagnostics

Provide sufficient diagnostics through the existing Jobs or System Status interface.

Include applicable information:

- Pending Meilisearch tasks.
- Processing tasks.
- Oldest pending task age.
- Target index.
- Task UID.
- Actual task status.
- Last observed status.
- Confirmed indexing errors.
- Pending reconciliation count.

Reuse the existing administration UI and UX-3 design system.

Do not expose API keys, credentials, or private document contents through diagnostics.

Avoid introducing an unrelated monitoring subsystem.

## 14. Deterministic Regression Tests

Add controlled tests for the following scenarios.

### A. Immediate Success

Submit an indexing task that succeeds normally.

Verify that the document is marked as successfully indexed.

### B. Delayed Success

Simulate a task that remains enqueued or processing beyond the initial observation deadline and subsequently succeeds.

Verify that:

- The task is not incorrectly marked as failed.
- Its UID is retained.
- The operation is reconciled successfully.
- The document is not submitted again unnecessarily.

Use a controlled clock or shortened test deadlines rather than requiring long-running unit tests.

### C. Delayed Failure

Simulate a task that fails after the initial observation deadline.

Verify that the actual Meilisearch error is eventually reported.

### D. Temporary Communication Failure

Simulate a temporary failure while retrieving task status.

Verify that:

- The indexing outcome remains unknown.
- The original task identity is retained.
- Polling or reconciliation resumes correctly.
- Duplicate indexing requests are not generated.

### E. Repeated Crawl

Crawl the same unchanged documents repeatedly.

Verify that logical document counts remain stable.

### F. Application Restart

Restart Lantern while an indexing operation remains pending.

Verify that the operation can be reconciled according to the supported recovery design.

### G. Settings Configuration

Verify that unchanged index settings are not repeatedly submitted for every document.

### H. Cancellation

Cancel a crawl while indexing operations are pending.

Verify that submitted tasks are handled consistently and their actual outcomes are not misrepresented.

## 15. Real Meilisearch Integration Tests

Use a real Meilisearch instance and isolated test indexes.

Exercise the actual production crawler and indexing pipeline.

Include representative:

- PPT.
- PPTX.
- PDF.
- XLS.
- ODS.
- Text documents.

Run both keyword-only and embedding-enabled configurations where supported.

Verify:

- Initial crawl.
- Repeated crawl.
- Incremental crawl.
- Newly added documents.
- Modified documents.
- Document count stability.
- Chunk count stability.
- Final Meilisearch task states.
- Keyword Search visibility.
- Hybrid Search visibility.
- Duplicate-free document-level search results.

Do not manually seed the primary production-pipeline test documents into Meilisearch.

## 16. Performance Verification

Record before-and-after measurements using the same test corpus and configuration.

Include:

- Total crawl duration.
- Document extraction duration.
- Embedding duration.
- Number of indexing requests.
- Number of indexing tasks.
- Number of index settings update tasks.
- Maximum pending task count.
- Maximum queue waiting time.
- Indexing processing duration.
- Number of confirmed failures.
- Number of unresolved tasks.
- Final document and chunk counts.

Do not claim a performance improvement without measured evidence.

## 17. Release Package Verification

Build the actual release package.

Initialize Lantern in a clean test directory.

Run the production crawler against representative document fixtures.

Verify that:

- Indexing tasks complete correctly.
- Newly indexed documents become searchable.
- Repeated crawling does not create duplicate logical documents.
- Slow indexing tasks are handled correctly.
- The administration UI reports meaningful task status.
- Existing user configuration remains compatible.

Preserve the recently corrected MCP and Preview implementations.

## 18. Acceptance Criteria

The task is complete only when:

- The actual cause of the indexing timeouts has been identified.
- Meilisearch task submission and completion are handled correctly.
- A polling timeout is not misclassified as a confirmed indexing failure.
- Unknown task outcomes are reconciled.
- Existing indexes remain intact.
- Newly crawled documents become searchable.
- Repeated crawling does not create duplicate logical documents.
- Unnecessary index configuration updates are eliminated if identified.
- Crawl job status accurately reflects indexing progress.
- Confirmed Meilisearch failures include actionable error information.
- Keyword Search and Hybrid Search remain functional.
- Automated regression tests pass.
- The actual release package passes production-pipeline verification.

## 19. Required Verification Report

Provide:

1. Exact root cause.
2. Relevant Git changes.
3. Actual Meilisearch task states.
4. Indexing queue and processing measurements.
5. Explanation of the previous 60-second timeout behavior.
6. Corrected task lifecycle design.
7. Retry and idempotency behavior.
8. Before-and-after performance measurements.
9. Modified files.
10. Regression test failure before correction.
11. Regression test success after correction.
12. Real Meilisearch integration test results.
13. Release package verification results.
14. Remaining limitations.

Do not report completion solely because the timeout has been increased or the error message no longer appears.

The primary acceptance criterion is correct, reliable, and duplicate-free indexing under the actual production workload.
