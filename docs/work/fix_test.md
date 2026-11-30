# Lantern — Fix GitHub Actions Meilisearch Integration Test Failures

## Objective

Fix integration tests failing on GitHub Actions because no Meilisearch server is listening at `127.0.0.1:17700`.

Preserve meaningful Meilisearch integration coverage while ensuring that ordinary CI tests do not require external services.

## Confirmed Evidence

Affected tests include:

- `IndexingIntegrationTests.EnsureIndexAsync_ExistingIndexWithIncompatiblePrimaryKey_ThrowsIncompatibilityError`
- `MeilisearchIntegrationTest.Meilisearch_IsHealthy`
- `SearchServiceIntegrationTest.SearchPageAsync_ValidQuery_ReturnsResults`

The connection error is:

```text
HttpRequestException:
No connection could be made because the target machine
actively refused it. (127.0.0.1:17700)
```

A secondary exception occurs during cleanup:

```text
SearchServiceIntegrationTest.DisposeAsync()
  -> MeilisearchTestSettings.DeleteTestIndexAsync()
  -> MeilisearchClient.GetIndexAsync()
  -> CommunicationError
```

The primary failure is an unavailable Meilisearch endpoint.

The individual incompatible-primary-key test must be re-evaluated after connectivity is restored.

## Phase 1 — Audit Test Prerequisites

Inspect:

- `Lantern.IntegrationTests.csproj`
- `MeilisearchTestSettings.cs`
- `MeilisearchIntegrationTest.cs`
- `IndexingIntegrationTests.cs`
- `SearchServiceIntegrationTest.cs`
- Existing test traits and fixtures
- GitHub Actions workflows

Determine why the tests use port `17700`.

Identify whether the test suite assumes:

- An existing local Meilisearch instance.
- A CI-managed process.
- An environment-variable-provided endpoint.
- An automatically provisioned fixture.

Do not assume a developer's local Meilisearch server exists in GitHub Actions.

## Phase 2 — Separate Default and External-Service Tests

Classify all tests requiring real Meilisearch as `MeilisearchIntegration`, or use a consistent equivalent supported by the existing test framework.

Exclude them from ordinary unit/component test jobs.

Run them in a dedicated, required integration job that provisions Meilisearch.

Do not silently skip the tests inside that dedicated job.

Keep extraction tests that do not require external infrastructure in the normal CI suite.

## Phase 3 — Provision Meilisearch in CI

Prefer a Linux integration job using a GitHub Actions Meilisearch Service Container.

Use a pinned, compatible Meilisearch image version.

Expose the required container port to the job.

Ensure that the port provided to tests matches the actual mapped host port.

Use isolated test credentials.

Do not use production secrets.

Add a bounded readiness check before executing integration tests.

A failed readiness check must fail the job with useful diagnostics.

Do not run tests against an arbitrary Meilisearch instance already listening on the same port.

## Phase 4 — Make Test Configuration Explicit

Refactor `MeilisearchTestSettings` so integration tests can receive:

- Meilisearch base URL.
- Test API key.
- Optional test index prefix.
- Timeout settings.

Read these from dedicated test configuration supplied by the integration job.

Keep configuration names consistent between tests and CI.

Do not require all Lantern application environment variables.

Tests must not require administrator credentials for Lantern itself.

Avoid hardcoding `127.0.0.1:17700` throughout individual test classes.

## Phase 5 — Fix Cleanup Exceptions

Review:

```text
MeilisearchTestSettings.DeleteTestIndexAsync()
SearchServiceIntegrationTest.DisposeAsync()
```

Current cleanup can throw another connection exception after setup has already failed.

Track resources actually created and owned by the test.

Cleanup must:

- Avoid deleting indexes that were not created by the test.
- Avoid deleting shared or existing indexes.
- Handle a known missing index as already cleaned up.
- Preserve unexpected cleanup errors.
- Avoid masking the original test failure.
- Respect cancellation and bounded timeouts.

If setup failed before creating an index, do not attempt unnecessary remote cleanup.

If cleanup fails after a successful test setup, report that failure instead of silently swallowing it.

## Phase 6 — Isolate Test Indexes

Use unique test index UIDs for independent tests.

Requirements:

- No collisions between concurrent tests.
- No collisions between CI jobs.
- No production or development index names.
- Correct primary keys.
- Explicit asynchronous task completion checks.
- Safe cleanup.

If existing test behavior assumes shared indexes, use a serialized collection or another appropriate isolation mechanism.

Do not use global test-order dependencies.

## Phase 7 — Verify Async Meilisearch Operations

Ensure integration tests handle the asynchronous task model correctly.

For index creation, document upserts, settings changes, and deletion:

1. Submit the operation.
2. Capture the task UID.
3. Wait for a terminal status within a bounded deadline.
4. Check whether the task succeeded.
5. Report actual task failure details.

Do not assume HTTP 202 means index creation or document ingestion has completed.

Avoid arbitrary sleep-based synchronization.

## Phase 8 — Verify Windows and Linux Support

Default unit/component/extraction tests must run on Windows and Linux without external services.

For real Meilisearch integration tests, use the dedicated Linux CI job.

If Windows-specific Meilisearch integration coverage is required, add a separate job that downloads and starts a pinned Windows-compatible Meilisearch executable, or use an appropriately provisioned Windows runner.

Do not attempt to use Docker service containers directly in a Windows-hosted GitHub Actions job.

## Phase 9 — Regression Verification

Run and report:

- `Meilisearch_IsHealthy`
- `EnsureIndexAsync_ExistingIndexWithIncompatiblePrimaryKey_ThrowsIncompatibilityError`
- `SearchPageAsync_ValidQuery_ReturnsResults`
- All other tests classified as Meilisearch integration tests

Also verify:

- Clean CI startup.
- Consistent endpoint configuration.
- Service readiness failure diagnostics.
- Failed test setup.
- Safe teardown.
- Parallel test isolation.
- Repeated test execution.
- No dependency on local developer services.

## Acceptance Criteria

- Meilisearch is provisioned before integration tests start.
- `127.0.0.1:17700` is reachable when configured.
- Default CI does not require Meilisearch.
- Integration tests run in a dedicated CI job.
- No tests are removed merely to hide connectivity failures.
- Cleanup does not mask setup errors.
- Indexes are isolated.
- Test results are deterministic and reproducible.
- Windows and Linux default tests pass.
- Real Meilisearch integration tests pass on the provisioned CI runner.

## Required Completion Report

Report:

1. Root cause of the missing Meilisearch service.
2. Actual test endpoint configuration.
3. GitHub Actions changes.
4. Test classification changes.
5. Test setup and cleanup corrections.
6. Meilisearch version used.
7. Test execution commands.
8. Actual pass/fail/skip results.
9. Remaining platform limitations.

## Final Instructions

Fix the CI environment and test harness rather than deleting the integration tests.

Ensure the required Meilisearch process is running and healthy before executing integration tests.

Correct test isolation, task waiting, and cleanup behavior.

Preserve the behavioral assertions of the existing tests.

**Success means reliable integration testing against a real Meilisearch instance in CI, without requiring external services for ordinary unit and component tests.**
