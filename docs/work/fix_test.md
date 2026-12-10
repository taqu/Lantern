# Hotfix — Environment-Independent Meilisearch Startup Timeout Test

## 1. Objective

Correct the platform-dependent failure in the Meilisearch process manager integration test.

Preserve all previously successful application functionality, tests, GitHub Actions jobs, and release publication behavior.

This is a narrowly scoped corrective task.

Do not perform general CI stabilization or architectural refactoring.

## 2. Reported Failure

Failing test:

`Lantern.IntegrationTests.MeilisearchProcessManagerTests.HealthRequestTimeoutsRetryWithinEachBoundedStartupAttempt`

File:

`tests/Lantern.IntegrationTests/MeilisearchProcessManagerTests.cs`

Reported line: 73.

Observed error:

```text
Assert.Contains() Failure: Sub-string not found

Actual:
"The operation has timed out."

Expected substring:
"health timed out after 5 seconds"
```

The test fails after approximately 20 seconds on the Windows GitHub Actions runner.

The Unix-specific SecretStore permission test is correctly skipped on Windows.

All 234 DesktopHelper tests pass.

Do not modify these successful or intentionally skipped tests.

## 3. Authorized Change Scope

Initially restrict investigation and modifications to:

- The failing test in MeilisearchProcessManagerTests.cs.
- The production MeilisearchProcessManager timeout handling directly responsible for the failure.

Locate the actual production source file before editing.

Prefer a test-only correction if runtime evidence demonstrates that production timeout handling is already correct.

Modify production code only when a genuine production defect has been demonstrated.

Do not modify other files without establishing their necessity.

## 4. Identify the Actual Root Cause

Inspect the complete failing test and corresponding production implementation.

Determine the actual source of the following message:

```text
The operation has timed out.
```

Capture:

- Exception type.
- Exception stack trace.
- Inner exceptions.
- Cancellation token state.
- HTTP request timeout.
- Health request timeout.
- Startup attempt deadline.
- Overall startup deadline.
- Number of health requests.
- Number of retries.
- Number of startup attempts.

Determine whether the failure originates from:

- HttpClient.Timeout.
- Task.WaitAsync.
- TimeoutException.
- TaskCanceledException.
- OperationCanceledException.
- A linked CancellationTokenSource.
- The startup attempt deadline.
- The overall startup deadline.
- Timing assumptions in the test.

Do not assume that all timeout exceptions represent the same operation.

## 5. Investigate Competing Deadlines

Inspect whether multiple timeout mechanisms can expire at approximately the same time.

Determine whether Windows and Linux can observe different exception paths depending on scheduling order.

Distinguish:

- Individual health request timeout.
- Startup attempt timeout.
- Overall startup timeout.
- Explicit caller cancellation.
- Application shutdown.

Preserve their existing intended semantics.

If the health request timeout occurs, preserve the intended retry behavior and diagnostic information.

Do not incorrectly classify explicit caller cancellation as a retryable health request timeout.

## 6. Preserve Production Behavior

The process manager must continue to provide:

- Bounded startup attempts.
- Bounded individual health requests.
- Appropriate retries.
- Correct cancellation handling.
- Accurate error reporting.
- Reliable process cleanup.

Do not increase production timeout values merely to make the test pass.

Do not remove retry limits.

Do not swallow exceptions indiscriminately.

Do not change Meilisearch startup behavior unrelated to the demonstrated defect.

## 7. Make the Failing Test Deterministic

Determine whether the existing test depends on real elapsed time and competing timeout deadlines.

If so, replace those dependencies with a controlled test mechanism where practical.

Prefer existing test infrastructure.

Acceptable approaches include:

- A controllable HTTP message handler.
- Explicitly generated timeout exceptions.
- A controlled time provider.
- Deterministic cancellation signals.
- Explicit synchronization between the test and simulated health requests.

Do not introduce a new application-wide timing abstraction solely for this test unless it is demonstrably necessary.

Do not introduce new NuGet dependencies unnecessarily.

The test must continue to verify that:

1. Health request timeouts are handled correctly.
2. Health requests are retried within each startup attempt.
3. Startup attempt limits are respected.
4. The operation terminates within its intended bounds.
5. The final error accurately describes the actual failure.

Avoid relying on an exact operating-system scheduling order.

## 8. Preserve Meaningful Assertions

Do not resolve the failure by simply:

- Removing Assert.Contains.
- Accepting any timeout message.
- Catching every exception.
- Increasing test timeouts arbitrarily.
- Adding unconditional test retries.
- Skipping the test on Windows.
- Skipping the test on Linux.

If the expected message is part of Lantern's intended diagnostic contract, preserve that assertion and correct the responsible exception handling.

If the existing assertion incorrectly depends on framework-specific exception text, replace it with an equivalent behavioral assertion supported by the actual contract.

Explain why any assertion change preserves the original test objective.

## 9. Targeted Verification

Run the failing test independently:

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj `
    --configuration Release `
    --filter "FullyQualifiedName~HealthRequestTimeoutsRetryWithinEachBoundedStartupAttempt"
```

Run the complete Meilisearch process manager test class:

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj `
    --configuration Release `
    --filter "FullyQualifiedName~MeilisearchProcessManagerTests"
```

Verify that all existing tests in the class pass.

Execute the previously failing test repeatedly to confirm that the result does not depend on timing or scheduling luck.

Report every failed repetition.

Do not use retries to conceal failures.

Verify Windows and Linux where the environments are available.

## 10. Strictly Prohibited Changes

Do not modify:

- release.yml.
- ci.yml.
- Browser Test workflows.
- Browser Tests.
- Visual baselines.
- External Embedding Tests.
- Component Tests.
- DesktopHelper Tests.
- SecretStore Tests.
- Startup scripts.
- Package generation.
- Release asset publication.
- Release asset verification.
- Meilisearch versions.
- .NET SDK versions.
- Runner versions.
- Existing test filters.
- Unrelated search or indexing code.
- MCP functionality.
- Document Preview functionality.

Do not perform unrelated refactoring or formatting cleanup.

Do not restore Browser Tests as mandatory release gates.

Do not change previously successful jobs or steps.

## 11. Final Diff Verification

Execute:

```powershell
git diff --check
git diff --stat
git diff
```

Confirm that all modifications are directly related to the reported timeout test failure.

Preserve unrelated existing working-tree changes.

Reject any unnecessary modification outside the authorized scope.

## 12. Required Completion Report

Provide:

1. Exact exception type responsible for the failure.
2. Actual root cause.
3. Explanation of the environment-dependent behavior.
4. Whether the defect was in production code or test design.
5. Modified files.
6. Minimal patch.
7. Targeted test results.
8. Complete process manager test results.
9. Repeated test execution results.
10. Windows and Linux verification results.
11. Final Git diff summary.
12. Remaining limitations.

Explicitly confirm that no previously successful CI, release, packaging, or unrelated test configuration was modified.

## 13. Definition of Done

The correction is complete when:

- The reported timeout test passes reliably.
- Existing Meilisearch process manager tests remain successful.
- Retry and timeout behavior remain correctly verified.
- The test no longer depends on uncontrolled platform-specific timing.
- No tests are skipped or weakened to conceal the failure.
- Previously successful functionality remains unchanged.
- Existing GitHub Actions and release configurations remain unchanged.

Do not claim cross-platform verification unless both platforms were actually tested.

Fix only the reported failure. Do not make unrelated improvements.
