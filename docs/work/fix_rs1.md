# RS-1 — Final UX-3 Browser Test Stabilization

## 1. Reported Failure

The Windows GitHub Actions Browser Test job now successfully installs Chromium and executes the UX-3 test suite.

Current results:

- Total: 5
- Passed: 3
- Failed: 2
- Skipped: 0
- Maximum geometry drift across 30 theme switches: 0.00 CSS pixels

The remaining failures are:

1. ThemeBrowserTests.VisualBaselines
2. ThemeBrowserTests.ThemeSwitchesPreserveGeometryFocusAndPreference

Do not modify the working theme layout merely to resolve these test failures.

## 2. Correct Visual Regression Test Architecture

The current failure is:

```text
settings-light.png differs by 0.89%.
```

A previous Linux execution also failed with a screenshot difference.

Inspect whether Windows and Linux share the same screenshot baselines.

Do not assume that different operating systems produce identical pixel output.

Investigate:

- Font availability and rendering.
- Scrollbar dimensions.
- Chromium version.
- Device scale factor.
- Operating system image.
- Screenshot capture timing.
- Dynamic page content.
- Actual baseline and candidate image differences.

Generate and inspect baseline, candidate, and difference images.

### Required Test Policy

Use a controlled Linux environment as the mandatory visual regression reference environment.

Continue to run functional Browser Tests on both Windows and Linux.

Separate pixel-based visual regression tests from functional UX-3 browser tests using an explicit test category or trait.

Alternatively, if cross-platform visual regression coverage is required, maintain separate approved Windows and Linux baselines.

Do not compare Windows screenshots against Linux baselines.

Do not increase the allowed screenshot difference threshold merely to make CI pass.

Do not automatically approve every generated candidate image.

Preserve visual regression coverage as a required release check in the designated reference environment.

## 3. Investigate Blazor Connection Failure

The geometry stability test reports zero layout drift but fails because the collected browser errors are not empty.

The reported errors include truncated messages associated with:

```text
/_blazor/negotiate
```

The actual failure cannot be diagnosed from the truncated messages.

Before modifying production code, improve diagnostic output.

Capture and report complete:

- Browser console errors.
- Page errors.
- Failed request URLs.
- Request methods.
- Request failure messages.
- HTTP response status codes.
- Navigation events.
- Blazor initialization errors.
- Relevant server-side logs.

Enable SignalR and ASP.NET Core HTTP Connections diagnostic logging in the test environment.

Do not expose credentials or sensitive request contents.

## 4. Reproduce the Actual Connection Failure

Run the failing test independently.

Determine whether the errors occur:

- During initial page loading.
- During Blazor initialization.
- During theme switching.
- During page navigation.
- During page reload.
- During browser context disposal.
- During application shutdown.

Identify the exact first failing operation.

Investigate whether the browser test performs navigation before the required Blazor connection has completed.

If the tested page does not require interactive server rendering, investigate whether Blazor initialization is being invoked unnecessarily.

Do not remove required Blazor functionality.

## 5. Correct Browser Test Synchronization

If the root cause is test synchronization, wait for an explicit application readiness condition before performing subsequent operations.

Use observable application state rather than arbitrary fixed delays.

For example, verify that required interactive components are operational before navigating away from the page.

Ensure that the application host remains alive until browser operations and relevant cleanup have completed.

Do not use blanket network-idle waits as a substitute for application readiness.

Do not introduce unconditional retry loops.

## 6. Preserve Error Detection

Do not globally ignore:

- Failed requests.
- net::ERR_ABORTED.
- SignalR errors.
- Blazor negotiation errors.
- JavaScript exceptions.
- Browser console errors.

Expected cancellation during intentional navigation may be classified separately only when runtime evidence demonstrates that the cancellation is harmless.

Actual connection initialization failures must continue to fail the test.

Preserve all existing assertions for:

- Component geometry.
- Keyboard focus.
- Theme preference.
- Theme persistence.
- Repeated theme switching.

## 7. GitHub Actions Verification

Execute the corrected test profiles on the supported Windows and Linux runners.

Requirements:

- All mandatory functional UX-3 Browser Tests pass on Windows.
- All mandatory functional UX-3 Browser Tests pass on Linux.
- Visual regression tests pass in the designated reference environment.
- No external embedding runtime or model is required.
- No mandatory test is silently skipped.
- Release publication remains gated by required test results.

Repeat the previously failing functional test at least ten times in each available CI environment to investigate intermittent connection failures.

Report every failed repetition.

## 8. Scope Restrictions

- Do not redesign the application UI.
- Do not modify working theme geometry.
- Do not weaken functional test assertions.
- Do not delete Browser Tests.
- Do not disable Windows Browser Tests.
- Do not suppress genuine application errors.
- Do not introduce unrelated production changes.
- Do not modify crawling, indexing, search, MCP, or Document Preview functionality.

## 9. Required Evidence

Provide:

1. Full untruncated Blazor error messages.
2. Actual root cause of the Blazor connection failure.
3. Screenshot difference analysis.
4. Corrected visual regression environment policy.
5. Modified files.
6. Windows test results.
7. Linux test results.
8. Repeated execution results.
9. GitHub Actions run URLs.
10. Remaining limitations.

Do not report completion based solely on a successful local test execution.

## 10. Definition of Done

The task is complete when both supported CI platforms pass their required functional browser tests, visual regression checks pass in the designated reference environment, and the GitHub Actions release workflow completes successfully.

No test failures may be concealed through weakened assertions, arbitrary retries, or global error suppression.
