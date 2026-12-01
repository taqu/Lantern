# Fix Release Workflow Smoke Test Failure and Meilisearch Startup Lifecycle

## 1. Objective

Fix the GitHub Actions release workflow failure occurring during the Windows release package smoke test.

The failure occurs in:

- `.github/workflows/release.yml`
- `scripts/smoke_release.py`
- `src/Lantern.Web/MeilisearchProcessManager.cs`

Ensure that the published Lantern release package behaves correctly in Production and that startup failure handling is consistent with the smoke test expectations.

Do not bypass or disable release smoke tests.

## 2. Observed Failure

The release workflow successfully reaches the extracted release package smoke test:

```bash
python source/scripts/smoke_release.py artifacts/release-smoke
```

The failing environment includes:

- Platform: Windows x64
- Release version: 1.0.1
- Meilisearch version: 1.57.0
- Python version: 3.12.10

Meilisearch startup reports:

```text
Meilisearch startup failed after 1 ms
(attempt 1/3, exit code (null), health not checked).

The Meilisearch master key file must be readable
and contain at least 16 characters.
```

The same failure occurs three times, followed by:

```text
Automatic restarts exhausted (3/3).
```

The smoke test ultimately fails at `scripts/smoke_release.py:431`:

```python
assert process.wait(timeout=45) != 0
```

The resulting exception is:

```text
subprocess.TimeoutExpired:
Command '[WindowsPath(.../app/Lantern.Web.exe)]'
timed out after 45 seconds.
```

The logs also contain a cancellation exception originating from:

```text
MeilisearchProcessManager.WaitForHealthAsync()
MeilisearchProcessManager.StartAttemptAsync()
MeilisearchProcessManager.StartAsync()
```

Determine whether these messages originate from the same application instance or from separate smoke test scenarios.

## 3. Investigate the Smoke Test Scenario

Inspect the entire `smoke()` function in `scripts/smoke_release.py`, particularly the code surrounding line 431.

Determine:

- Which test scenario is being executed.
- Whether the invalid master key is intentionally injected.
- Which configuration files are modified.
- Which process instance is being awaited.
- Whether Meilisearch startup failure is expected.
- Why the test expects a non-zero process exit code.
- Whether the application is expected to terminate or remain available in a degraded state.
- Whether child processes from preceding test scenarios remain active.

Do not assume that the master key error represents an unexpected failure.

It may be part of an intentional negative test.

## 4. Verify Master Key Initialization and Storage

Inspect the existing master key generation, initialization, storage, and loading implementation.

Verify consistency between:

- Release package initialization.
- First-run setup.
- Smoke test initialization.
- MeilisearchProcessManager.
- Windows DPAPI secret storage.
- Linux secret storage.

Ensure that the normal smoke test uses the same supported initialization and secret storage mechanisms as the actual release package.

On Windows, verify that:

- Secrets are protected using the existing DPAPI implementation.
- The protection scope is consistent between generation and consumption.
- The generating and consuming processes have the required identity and permissions.
- Encrypted files are not incorrectly interpreted as plaintext.
- Plaintext fixtures are not incorrectly interpreted as DPAPI-protected data.

On Linux, preserve the existing secret storage format and restrictive file permissions.

Do not introduce a plaintext fallback on Windows merely to make CI pass.

Never expose master keys or API keys in logs.

Do not modify real installation secrets during smoke testing.

## 5. Classify Meilisearch Startup Failures

Introduce or improve the distinction between permanent configuration failures and transient startup failures.

### 5.1 Permanent Failures

Examples include:

- Missing required master key file.
- Invalid master key.
- Secret decryption failure.
- Invalid configuration.
- Missing executable.
- Unsupported startup arguments, when conclusively identified.

Permanent failures must not trigger repeated startup attempts without a configuration change.

Return an actionable diagnostic immediately.

### 5.2 Transient Failures

Examples include:

- Temporary startup delays.
- Temporary health endpoint communication failures.
- Recoverable process startup failures.
- Unexpected termination of a previously healthy process.

Transient failures may use the existing bounded retry policy.

Preserve cancellation support and avoid indefinite retry loops.

### 5.3 Cancellation

Cancellation caused by application shutdown must not be classified as a Meilisearch crash.

Do not schedule additional restart attempts after shutdown has begun.

## 6. Define the Application Startup Contract

Inspect existing architectural decisions and documentation before changing application lifecycle behavior.

Distinguish between:

- First-run initialization.
- Startup of an initialized installation.
- Runtime failure after successful startup.
- Normal application shutdown.

Unless the existing documented contract requires otherwise, use the following behavior:

| Scenario | Expected behavior |
|---|---|
| Uninitialized installation | Supported first-run setup |
| Valid initialized installation | Normal startup |
| Invalid required startup configuration | Non-zero process exit |
| Initial transient startup failure | Bounded retries |
| Initial startup retries exhausted | Non-zero process exit |
| Runtime Meilisearch crash | Bounded restart attempts |
| Runtime restart attempts exhausted | Degraded state with actionable status |
| Normal application shutdown | Clean termination |

If the existing design intentionally permits the application to remain available when Meilisearch fails during startup, preserve that behavior and update the negative smoke test to verify the documented degraded state instead.

Do not silently introduce a different application lifecycle solely to satisfy a test assertion.

## 7. Fix MeilisearchProcessManager Lifecycle Handling

Inspect:

- `StartAsync()`
- `StartAttemptAsync()`
- `WaitForHealthAsync()`
- `StopAsync()`
- Process exit handlers.
- Restart scheduling.
- Cancellation token ownership.
- Process disposal.

Verify that startup attempts have explicit, bounded deadlines.

Ensure that:

- Configuration validation occurs before spawning the child process.
- Permanent configuration errors do not consume restart attempts.
- Failed startup attempts release process resources.
- Health checks cannot block indefinitely.
- Restart tasks terminate during application shutdown.
- Process exit events cannot schedule restarts during shutdown.
- Child processes are cleaned up correctly.
- Concurrent startup and restart operations cannot create multiple Meilisearch instances.

Use the existing hosting and lifecycle architecture.

Avoid unrelated refactoring.

## 8. Correct Health Check Cancellation Handling

The logs contain an unhandled `TaskCanceledException` originating from `WaitForHealthAsync()`.

Determine whether cancellation originates from:

- The application shutdown token.
- An individual HTTP request timeout.
- The overall startup deadline.
- The smoke test cleanup procedure.

Handle these cases separately.

An individual health request timeout may be retried within the overall startup deadline.

Application shutdown cancellation must immediately stop startup and restart operations.

Do not swallow startup failures.

Do not use a catch-all exception handler that hides the original cause.

Preserve actionable diagnostic information.

## 9. Fix smoke_release.py

Review all application startup and shutdown helpers.

Separate positive smoke tests from intentional failure scenarios.

### 9.1 Positive Startup Tests

Verify that:

- Valid configuration and secrets are generated.
- Lantern runs in Production.
- Meilisearch starts successfully.
- Meilisearch becomes healthy.
- The application becomes ready.
- Administrator functionality works.
- Keyword Search works.
- Hybrid Search works when configured.

### 9.2 Negative Startup Tests

Test invalid configuration independently using an isolated temporary directory.

For fatal startup failures:

- Verify a non-zero process exit code.
- Verify the expected diagnostic message.
- Verify termination within a bounded deadline.
- Verify that no child process remains running.

For supported degraded-state scenarios:

- Verify that the application remains accessible.
- Verify the expected service failure status.
- Verify that search operations fail gracefully.
- Shut down the application explicitly.
- Verify clean process termination.

Do not treat degraded-state behavior and fatal startup behavior as equivalent.

### 9.3 Explicit Test Assertions

Replace critical Python `assert` statements with explicit test failures where appropriate.

For example:

```python
try:
    exit_code = process.wait(timeout=45)
except subprocess.TimeoutExpired as exc:
    raise RuntimeError(
        "Lantern did not terminate within the expected "
        "fatal startup failure deadline."
    ) from exc

if exit_code == 0:
    raise RuntimeError(
        "Lantern unexpectedly exited successfully."
    )
```

This example is illustrative.

Integrate it with the existing process cleanup and diagnostic collection infrastructure.

Do not simply replace the assertion without addressing the underlying lifecycle mismatch.

### 9.4 Process Cleanup

Ensure that cleanup executes even when a smoke test fails.

Use `try/finally` or the existing process management abstraction.

Verify cleanup of:

- Lantern.Web processes.
- Meilisearch child processes.
- Embedding server processes, if applicable.
- Temporary database directories.
- Temporary configuration and secret files.
- Redirected output streams.

On Windows, ensure that termination handles the owned process tree rather than only the parent process.

Do not terminate unrelated processes by executable name.

Ensure that redirected stdout and stderr streams are drained continuously.

Investigate whether undrained output pipes contribute to the observed process timeout.

## 10. Improve Smoke Test Diagnostics

Add clearly labeled scenario boundaries to the smoke test output.

For example:

```text
[SMOKE] Production HTTP startup
[SMOKE] Administrator login
[SMOKE] Keyword search
[SMOKE] Hybrid search
[SMOKE] Invalid master key startup
[SMOKE] Meilisearch startup timeout
[SMOKE] Process cleanup
```

Include:

- Scenario name.
- Application PID.
- Startup duration.
- Expected outcome.
- Actual outcome.
- Process exit code.
- Health check status.
- Relevant sanitized application logs.
- Cleanup result.

Identify which process instance generated each log.

Preserve diagnostic logs when the smoke test fails.

Never include credentials in diagnostic artifacts.

## 11. Update release.yml

Inspect the release workflow's smoke test step and artifact publication dependencies.

Preserve the current package extraction and Production verification process.

Ensure that:

- Smoke tests run against the actual release archive.
- Windows and Linux use the correct platform-specific initialization.
- Every scenario runs with isolated test data.
- Environment overrides do not force Development mode.
- Failed smoke tests prevent publication of invalid release packages.
- Sanitized diagnostic logs are uploaded even when smoke tests fail.
- Diagnostic artifact names include the platform and release version.

Do not use `continue-on-error: true` to bypass smoke test failures.

Do not allow release publication after a failed required smoke test.

Do not skip Windows smoke tests.

Do not increase the timeout merely to hide lifecycle problems.

## 12. Automated Regression Tests

Add tests covering the following scenarios:

| Scenario | Expected behavior |
|---|---|
| Valid master key | Meilisearch starts |
| Missing master key | Actionable configuration failure |
| Invalid master key | Actionable configuration failure |
| DPAPI decryption failure | Actionable configuration failure |
| Permanent configuration failure | No redundant retries |
| Transient startup failure | Bounded retries |
| Health request timeout | Bounded retry or startup failure |
| Startup deadline exceeded | Predictable failure |
| Shutdown during health check | Clean cancellation |
| Shutdown during retry delay | No further retries |
| Runtime process crash | Bounded restart attempts |
| Restart limit exhausted | Correct documented failure state |
| Repeated smoke test execution | No leaked child processes |
| Valid Production release package | Successful smoke test |

Use existing unit, integration, and release smoke test infrastructure.

## 13. Acceptance Criteria

The task is complete when:

1. The exact failing smoke test scenario is identified.
2. The master key initialization and storage behavior is verified.
3. Permanent configuration failures do not trigger unnecessary retries.
4. Application startup behavior matches the documented lifecycle contract.
5. Health check timeouts and shutdown cancellations are handled correctly.
6. The negative smoke test no longer fails with an unexpected `TimeoutExpired`.
7. No orphaned Lantern or Meilisearch processes remain after testing.
8. Windows and Linux release smoke tests pass.
9. Valid release packages run in Production without Development overrides.
10. Failed smoke tests continue to block release publication.
11. Sanitized diagnostic artifacts are available when CI fails.
12. GitHub Actions successfully publishes validated release packages.

## 14. Prohibited Workarounds

Do not:

- Disable release smoke tests.
- Skip negative test scenarios.
- Force Development mode.
- Disable DPAPI protection.
- Introduce insecure plaintext secret fallbacks.
- Hardcode master keys in release packages.
- Increase timeouts without establishing the cause.
- Suppress cancellation exceptions indiscriminately.
- Ignore failed process exit expectations.
- Introduce unlimited restart loops.
- Publish release packages after failed mandatory validation.

## 15. Implementation Report

Provide a final report containing:

- The exact failing smoke test scenario.
- Confirmed root cause.
- Whether the invalid master key was intentionally injected.
- Whether Windows DPAPI contributed to the failure.
- The selected application startup failure contract.
- Process lifecycle corrections.
- Health check cancellation corrections.
- Smoke test changes.
- Release workflow changes.
- Modified files.
- Regression test results.
- Windows and Linux verification results.
- Remaining limitations.

Clearly distinguish confirmed findings from suspected causes.
