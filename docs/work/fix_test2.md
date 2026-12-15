# Crawl Reliability Follow-up — Task Queue Progress Detection and Integration Test Isolation

## 1. Background

The previous hybrid indexing readiness correction introduced or exposed a task progress monitoring problem.

The Meilisearch integration test suite currently reports:

```text
Failed:   5
Passed:  57
Skipped:  0
Total:   62
Duration: 11m 26s
```

All five failures occur in `HybridFileCrawlTests`.

The primary regression test reports:

```text
index_task_no_progress:
Meilisearch Passage upsert awaiting vector verification,
task 231, last status Processing.
No observable progress for 10 seconds.
```

Sixteen subsequent document upsert tasks report:

```text
index_task_no_progress:
Meilisearch Document upsert,
last status Enqueued.
No observable progress for 10 seconds.
```

Subsequent tests also encounter cancellation errors, cleanup failures, and index creation timeouts.

The current implementation appears to have replaced the previous hybrid readiness timeout with another timeout that still penalizes normal queue waiting.

This hypothesis must be verified against the implementation and actual Meilisearch diagnostics.

## 2. Primary Objectives

- Correct false no-progress detection for healthy queued indexing tasks.
- Identify why an active passage indexing task remains in Processing.
- Correct embedding provider and indexing task lifecycle dependencies.
- Prevent failed tests from contaminating subsequent integration tests.
- Preserve all existing regression tests and their correctness requirements.

Do not resolve this issue solely by increasing timeout values.

## 3. Reproduce the First Failure Independently

Execute the following test independently against a clean Meilisearch instance:

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "FullyQualifiedName~NineteenHealthyEmbeddingsDrainWithOneWorkerAndRepeatWithoutInference" --logger "console;verbosity=detailed"
```

Capture:

- Meilisearch version.
- Effective embedder configuration.
- Embedding provider endpoint configuration.
- Test embedding provider concurrency.
- Embedding request and response timing.
- Active Meilisearch tasks.
- Active Meilisearch batches.
- Queue depth.
- Task monitoring decisions.
- Cancellation events.

Determine whether the failure occurs independently or only during the complete integration test suite.

Do not begin by modifying assertions or extending test deadlines.

## 4. Locate the Incorrect No-Progress Detection

Search the repository for:

```text
index_task_no_progress
No observable progress
awaiting vector verification
```

Inspect the implementation responsible for deciding that a Meilisearch task has stopped progressing.

Determine whether progress is currently defined as:

- A change in task status.
- A change in task details.
- A change in batch progress.
- Completion of another queued task.
- Embedding provider activity.
- An elapsed polling duration.

Identify the exact condition responsible for reporting healthy Enqueued tasks as unresolved or failed.

A task remaining Enqueued for ten seconds is not sufficient evidence of a stalled indexing pipeline.

Similarly, a task remaining Processing for ten seconds is not sufficient evidence of a failed embedding operation.

## 5. Separate Queue Waiting from Active Execution

Implement the following task monitoring semantics.

### 5.1 Enqueued Tasks

An Enqueued task has not completed its queue waiting phase.

Requirements:

- Do not apply an active execution timeout to an Enqueued task.
- Do not start an individual no-progress deadline solely because the task has been submitted.
- Observe whether the indexing engine is processing preceding work.
- Retain the original task UID.
- Avoid duplicate submissions.
- Respect explicit crawl cancellation.

Queue waiting must not cause an otherwise healthy document to fail.

A genuinely stalled global indexing queue must still be detectable.

### 5.2 Processing Tasks

A Processing task may perform substantial internal work without changing its externally visible task status.

Do not define lack of progress solely as the absence of a status transition.

Where supported by the bundled Meilisearch version, inspect:

- Batch UID.
- Batch progress steps.
- Completed work counters.
- Active indexing stages.
- Embedding provider request activity.
- Other relevant observable progress information.

Where detailed progress information is unavailable, explicitly distinguish an unobservable operation from a confirmed stalled operation.

Do not claim that unchanged task status proves a deadlock.

### 5.3 Terminal Tasks

Use the actual Meilisearch terminal outcome:

- Succeeded.
- Failed.
- Canceled.

Only confirmed successful indexing may satisfy indexing completion requirements.

Preserve unresolved task information when monitoring is interrupted.

## 6. Investigate the Active Passage Task

The earliest reported unresolved operation is:

```text
Passage upsert awaiting vector verification
Task UID: 231
Status: Processing
```

Determine why this task did not reach a terminal state within the observed monitoring window.

Investigate:

- Whether the embedding provider received the request.
- Whether the provider started processing the request.
- Whether the provider returned a valid response.
- Whether response serialization completed.
- Whether response dimensions match the configured embedder.
- Whether the provider is blocked by a semaphore or synchronization primitive.
- Whether the provider is waiting for an event controlled by the test.
- Whether the provider request was canceled prematurely.
- Whether Meilisearch is retrying the request.
- Whether vector verification is incorrectly coupled to unfinished indexing work.

Inspect the effective embedding provider request and response contracts.

Do not infer an embedding failure merely from the Meilisearch task status.

The report must identify whether the active task was:

1. Healthy but slow.
2. Waiting for an embedding provider response.
3. Blocked by a synchronization dependency.
4. Retrying a provider failure.
5. Genuinely stalled inside Meilisearch.
6. Affected by an incorrect monitoring implementation.

## 7. Correct Global Queue Progress Monitoring

Where supported by the existing architecture, monitor indexing progress at the appropriate queue or batch scope.

A waiting task must not receive an independent stall failure merely because preceding indexing work takes time.

Progress in a relevant active batch or completion of preceding tasks should be considered when evaluating whether the queue is advancing.

Requirements:

- Avoid redundant polling loops for every queued document.
- Bound monitoring request concurrency.
- Avoid excessive requests to the Meilisearch task API.
- Track outstanding task UIDs.
- Preserve per-document completion accounting.
- Detect infrastructure communication failures separately.
- Use monotonic elapsed-time measurement.
- Respect crawl cancellation.

Do not allow unrelated background activity to indefinitely conceal a genuinely stalled batch.

Do not reset every stall deadline merely because a polling request succeeded.

The monitoring implementation must distinguish observable progress, healthy waiting, unknown progress, and confirmed terminal failure.

## 8. Correct Timeout Semantics

Maintain separate mechanisms for:

| Timeout | Purpose |
|---|---|
| HTTP request timeout | Bound individual network requests |
| Embedding execution timeout | Bound actual embedding operations |
| Queue monitoring | Observe indexing queue health |
| Active batch stall detection | Detect meaningful absence of progress |
| Infrastructure outage timeout | Bound persistent communication failures |
| Crawl cancellation | Stop local processing on explicit cancellation |
| Test watchdog | Prevent an automated test from hanging indefinitely |

Do not use the test watchdog as a production document processing timeout.

Do not treat a client-side monitoring deadline as proof that a remote task failed.

Do not remove all timeout protection.

If an operation cannot be resolved, preserve its task identity and provide an actionable diagnostic outcome.

## 9. Inspect the Test Embedding Provider

Review the provider used by `HybridFileCrawlTests`.

Verify:

- Provider startup completes before Meilisearch submits requests.
- The endpoint is accessible from the actual Meilisearch process or container.
- The provider supports the configured request format.
- Worker concurrency limits are correctly implemented.
- Every accepted request completes, fails explicitly, or is canceled correctly.
- Test synchronization gates are released on all execution paths.
- Provider lifetime extends through required remote task completion.
- Cancellation does not leave permanently blocked HTTP requests.
- Provider failures are deterministic.

Pay particular attention to interactions between cancellation tests, test-controlled gates, and asynchronous Meilisearch indexing tasks.

Do not dispose the provider while Meilisearch still requires it to complete or cancel outstanding test operations.

## 10. Correct Integration Test Cleanup and Isolation

Inspect:

```text
tests/Lantern.IntegrationTests/MeilisearchTestSession.cs
tests/Lantern.IntegrationTests/Crawling/HybridFileCrawlTests.cs
```

The current logs show cleanup failures followed by index creation timeouts.

Unique index names alone do not guarantee isolation when tests share an indexing task scheduler.

Implement a reliable cleanup lifecycle:

1. Stop submitting new work.
2. Cancel or release test-controlled embedding operations as appropriate.
3. Reconcile outstanding test-owned Meilisearch tasks.
4. Request cancellation of unfinished test-owned tasks when necessary.
5. Confirm that those tasks have reached terminal states.
6. Delete test-owned indexes.
7. Confirm index deletion.
8. Dispose the test embedding provider and other resources in a safe order.

Adapt the ordering where necessary to avoid circular dependencies.

Cleanup must use a bounded, independent cancellation budget rather than an already-canceled crawl token.

Do not cancel or delete tasks belonging to unrelated tests or external users.

If a shared test instance becomes unrecoverable, fail explicitly and replace or restart the isolated test instance before continuing dependent tests.

Never restart or clear a user's production Meilisearch instance.

Preserve the original test exception when cleanup also fails.

## 11. Preserve Cancellation and Restart Recovery

Investigate the failure in:

```text
CancellationPreservesTheSubmittedChunkTaskForRestart
```

The current test reports `TaskCanceledException` at line 281.

Determine whether this is caused by:

- An expected crawl cancellation escaping unexpectedly.
- A test watchdog expiration.
- An embedding request that never starts.
- A synchronization gate that is never reached.
- A previous test leaving the indexing scheduler blocked.

Do not suppress TaskCanceledException without identifying its cancellation source.

Preserve the existing requirement that submitted indexing tasks remain recoverable after a crawl interruption.

Production restart recovery and test cleanup are separate concerns and must not share destructive behavior.

## 12. Required Regression Tests

### A. Healthy Queue Exceeding the Previous Timeout

Process 19 valid documents with one embedding worker.

Ensure that cumulative queue waiting exceeds ten seconds.

All embedding operations must eventually complete successfully.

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

Verify actual parent documents, chunks, and required embeddings.

### B. Healthy Processing Without Status Transitions

Simulate an active task that remains Processing longer than the previous ten-second no-progress threshold while legitimate work continues.

Verify that the task is not incorrectly reported as failed.

### C. Genuine Active Batch Stall

Simulate a genuinely stalled embedding or indexing operation.

Verify that the system eventually reports an actionable unresolved or failure outcome.

Verify that unrelated activity does not indefinitely conceal the stalled operation.

### D. Repeated Unchanged Crawl

Run the same 19-document crawl again.

Expected result:

```text
Discovered          19
Completed           19
Indexed / Updated    0
Unchanged           19
Skipped              0
Failed               0
```

Verify that unnecessary embedding inference is not performed.

### E. Partial Index Recovery

Preserve and pass:

```text
RestartRecoversSeventeenParentOnlyFilesAndPreservesTheTwoValidVectors
```

Verify recovery of all seventeen incomplete documents without regenerating the two existing valid embeddings unnecessarily.

### F. Cancellation Recovery

Preserve and pass:

```text
CancellationPreservesTheSubmittedChunkTaskForRestart
```

Verify that cancellation preserves the required task tracking state and does not introduce duplicate indexing work.

### G. Test Failure Isolation

Deliberately interrupt or fail one hybrid indexing test while remote work is outstanding.

Verify that cleanup resolves or isolates the affected work.

Run another test that creates a new index.

Verify that the new index can be created successfully and that preceding test operations do not block it.

### H. Existing Hybrid Regression Tests

Preserve and pass:

```text
CrawlRepairsMissingParentMissingChunkAndExplicitlyEmptyVector

PermanentProviderFailureIsReportedFromTheChunkTask
```

Do not weaken their assertions.

### I. Complete Integration Suite

Run the original CI command:

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration" --logger "trx;LogFileName=integration-results.trx" --results-directory artifacts/test-results/integration --collect:"XPlat Code Coverage"
```

Run the complete suite repeatedly to detect order-dependent failures.

Verify applicable Windows and Linux environments.

## 13. Improve Failure Diagnostics

When indexing monitoring reports an unresolved task, include:

- Task UID.
- Batch UID, when available.
- Task status.
- Queue waiting duration.
- Active execution duration.
- Last meaningful progress timestamp.
- Last observed batch progress.
- Number of preceding pending tasks, when observable.
- Embedding provider request state, when observable.
- Timeout category.
- Cancellation source.
- Reason for concluding that progress has stopped.

Clearly distinguish directly observed values from unavailable or inferred information.

Do not log API keys, document contents, or raw embedding vectors.

## 14. Non-Goals

Do not:

- Increase the ten-second threshold as the sole fix.
- Increase the sixty-second index creation timeout as the sole fix.
- Disable hybrid indexing.
- Remove or skip the five failing tests.
- Remove the single-worker regression scenario.
- Reduce the nineteen-document test workload to avoid queue contention.
- Weaken assertions.
- Treat Enqueued tasks as failed merely because they are waiting.
- Treat unchanged Processing status as definitive evidence of a stall.
- Mark unresolved indexing operations as successful.
- Introduce unrelated architectural changes.
- Require users to rebuild their indexes.

## 15. Acceptance Criteria

This task is complete only when:

- The exact root cause of the first hybrid indexing failure is identified.
- Healthy queued operations are not rejected by individual no-progress deadlines.
- Healthy long-running Processing tasks are not incorrectly classified as stalled.
- Genuine indexing stalls remain detectable.
- All nineteen valid documents are successfully indexed.
- Repeated crawls recognize all nineteen unchanged documents.
- Cancellation and restart recovery tests pass.
- Partial index recovery tests pass.
- Failed tests do not contaminate subsequent tests.
- Index cleanup completes reliably.
- The complete integration suite passes without removing tests.

The existing suite contains 62 tests. All existing tests must pass. If additional regression tests are introduced, the expected total must increase accordingly.

## 16. Completion Report

Provide:

1. Exact root cause with source file and method names.
2. Original and corrected no-progress detection logic.
3. Actual evidence explaining the first Processing task delay.
4. Embedding provider lifecycle findings.
5. Explanation of the subsequent test failures.
6. Corrected task monitoring semantics.
7. Corrected test cleanup lifecycle.
8. Independent regression test results.
9. Repeated full integration suite results.
10. Before-and-after execution durations.
11. Remaining limitations.

Do not report completion solely because a longer timeout makes the tests pass.

The correction must address both production crawl reliability and integration test isolation.
