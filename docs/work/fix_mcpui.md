# Integration-1 — Corrective Implementation 04
## Mandatory Root Cause Investigation: Public MCP Reveal and Copy

### 1. Current Situation

Multiple attempts to correct the Public MCP credential retrieval workflow have failed.

The current verified behavior is:

- Administrator Public Key Reveal: WORKING
- Administrator Public Key Copy: WORKING
- Administrator Restricted Key Reveal: WORKING
- Administrator Restricted Key Copy: WORKING
- Public User Reveal: NOT WORKING
- Public User Copy: NOT WORKING

The previous corrective implementations have not resolved the reported issue.

Do not repeat the previous implementation approach.

This is a root cause debugging task, not a feature implementation task.

### 2. Mandatory Rules

- Do not modify production code until the actual failure point has been identified.
- Do not introduce another credential retrieval architecture.
- Do not introduce another JavaScript implementation without identifying the existing failure.
- Do not regenerate API keys.
- Do not modify the working Administrator implementation unnecessarily.
- Do not assume existing automated tests reproduce the reported defect.
- Do not report success based on compilation or passing unit tests.
- Do not speculate about the root cause and implement speculative fixes.

Every corrective change must be justified by observed runtime evidence.

### 3. Reproduce the Actual Failure

Start the actual Lantern application.

Configure:

- MCP access mode: Public.
- Anonymous credential disclosure: Enabled, if separately configurable.
- A valid Public MCP credential.

Use a real browser with a completely unauthenticated browser context.

Do not reuse an Administrator browser session.

Navigate to the public MCP connection page.

Click Reveal and Copy.

Confirm that the reported failure is reproduced.

Record:

- Application URL.
- Browser name and version.
- Effective MCP access mode.
- Effective anonymous disclosure setting.
- Whether a Public credential exists.
- Whether the page is served over HTTP or HTTPS.
- Browser console errors.
- Network request behavior.

Never record actual credential values.

If the failure cannot be reproduced, investigate differences between the test environment and the actual deployment environment before making production changes.

### 4. Locate the Exact Implementation

Identify the actual files and functions responsible for:

- Public MCP page rendering.
- Public Reveal button markup.
- Public Copy button markup.
- Public page JavaScript initialization.
- Reveal event handling.
- Copy event handling.
- Credential retrieval.
- Public credential authorization.
- Public credential storage access.
- Clipboard operations.

Identify the equivalent files and functions used by the working Administrator page.

Provide the actual file paths, function names, and relevant line numbers.

Do not provide a hypothetical implementation diagram instead of inspecting the repository.

### 5. Investigate JavaScript Execution

Before investigating backend authorization, establish whether clicking the buttons executes JavaScript.

Verify:

1. The required JavaScript file is requested.
2. The JavaScript file is returned successfully.
3. The browser executes the JavaScript.
4. Initialization completes without exceptions.
5. The target DOM elements exist.
6. Element selectors match the actual rendered markup.
7. Event listeners are registered.
8. Clicking Reveal invokes the expected handler.
9. Clicking Copy invokes the expected handler.

Use browser debugger breakpoints or temporary diagnostic instrumentation.

Inspect:

- Public layout script references.
- Razor script sections.
- Script loading order.
- DOMContentLoaded handling.
- JavaScript modules.
- Duplicate element IDs.
- Incorrect selectors.
- CSP violations.
- Unexpected form submissions.
- JavaScript syntax and runtime errors.

Compare the rendered HTML and loaded scripts with the working Administrator page.

If the click handler is never invoked, identify and correct that failure before investigating subsequent processing.

### 6. Trace Credential Retrieval

After confirming that the click handler executes, trace the credential retrieval operation.

If the implementation uses an HTTP request, capture:

- Request URL.
- HTTP method.
- HTTP status code.
- Redirect behavior.
- Response content type.
- Sanitized response structure.
- Whether authentication cookies are required.
- Whether antiforgery validation is performed.

Determine whether the request reaches the intended server-side handler.

Investigate according to the actual result:

| Observed behavior | Investigation |
|---|---|
| No request | JavaScript control flow or event handling |
| HTTP 400 | Request validation or antiforgery |
| HTTP 401 | Authentication requirements |
| HTTP 403 | Authorization policy |
| HTTP 404 | Routing or incorrect endpoint |
| HTTP 405 | Incorrect HTTP method |
| HTTP 302 | Authentication redirection |
| HTTP 500 | Server-side exception |
| HTTP 200 with HTML | Incorrect endpoint or redirected login page |
| HTTP 200 with unexpected JSON | Response contract mismatch |
| HTTP 200 with valid credential | Client-side processing |

Do not assume that HTTP 200 indicates successful credential retrieval.

Inspect the actual response structure.

If the implementation does not use an HTTP request, trace its actual credential delivery mechanism instead.

### 7. Investigate Server-Side Authorization

Only investigate authorization after confirming that the request reaches the server.

Trace the request through:

- Authentication middleware.
- Authorization middleware.
- Endpoint metadata.
- Razor Page authorization conventions.
- Global authorization policies.
- Anonymous access declarations.
- Antiforgery validation.
- MCP access mode checks.
- Anonymous credential disclosure checks.

Identify the exact condition that accepts or rejects the request.

Verify the effective runtime configuration rather than only inspecting appsettings.json.

If the Public page calls an Administrator-only endpoint, identify the incorrect call site.

Do not remove authorization from the Administrator endpoint.

Do not globally disable authentication, authorization, or antiforgery protection.

### 8. Compare Against the Working Administrator Workflow

Use the working Administrator workflow as the reference implementation.

Produce a comparison containing:

| Component | Administrator | Public |
|---|---|---|
| Rendered button markup | Actual implementation | Actual implementation |
| JavaScript file | Actual path | Actual path |
| Initialization function | Actual function | Actual function |
| Event handler | Actual function | Actual function |
| Credential endpoint | Actual endpoint | Actual endpoint |
| HTTP method | Actual method | Actual method |
| Authorization policy | Actual policy | Actual policy |
| HTTP response | Observed result | Observed result |
| Response parser | Actual function | Actual function |
| Credential display | Actual behavior | Actual behavior |
| Clipboard operation | Actual behavior | Actual behavior |

Identify the first meaningful difference that explains the failure.

Do not rewrite both implementations simply to make them identical.

Public and administrative authorization must remain independent.

### 9. Create a Failing Regression Test

Before correcting production code, create an automated regression test that reproduces the actual failure.

The test must:

- Start the real Lantern application.
- Use the real Public MCP page.
- Use the actual JavaScript.
- Use the actual credential retrieval mechanism.
- Use the actual authorization middleware.
- Use an unauthenticated browser context.
- Use a synthetic Public credential.
- Click the actual Reveal and Copy buttons.

The test must fail against the current implementation.

Record the failure and its assertion.

Do not mock the failing subsystem.

Do not bypass the authorization pipeline.

Do not replace the browser interaction with a direct service-level call.

If the existing browser tests pass while manual verification fails, determine why those tests do not reproduce the deployed application behavior.

A test that passes both before and after the correction is not sufficient evidence of a regression fix.

### 10. Implement the Minimum Corrective Change

After the root cause has been demonstrated, implement the smallest change necessary to correct it.

Examples of acceptable corrective changes, when supported by evidence:

- Correct a missing script reference.
- Correct an invalid DOM selector.
- Correct JavaScript initialization.
- Correct an endpoint URL.
- Correct an HTTP method.
- Correct a response parser.
- Correct the Public credential authorization policy.
- Correct the existing clipboard invocation.

These are investigation candidates, not instructions to apply all changes.

Do not introduce unrelated refactoring.

Do not change working Administrator behavior.

### 11. Verify Reveal

Using a completely unauthenticated browser session:

1. Open the public MCP connection page.
2. Verify that the Public credential is masked.
3. Click Reveal.
4. Verify that the displayed value exactly matches the synthetic Public credential.
5. Click Hide.
6. Verify that the masked representation is restored.
7. Repeat the operation.

Verify that no Administrator login is required.

Verify that no Restricted or internal Meilisearch credential is disclosed.

### 12. Verify Copy

Using the same unauthenticated browser session:

1. Keep the credential masked.
2. Click Copy.
3. Read the actual clipboard contents using the browser test environment.
4. Assert that the copied value exactly matches the synthetic Public credential.
5. Reveal the credential.
6. Repeat Copy.
7. Verify the clipboard contents again.

Copy must work independently of Reveal.

A success notification is not proof that the clipboard was updated.

Where direct clipboard access is unavailable, verify the explicit manual-copy fallback separately.

Do not claim automatic clipboard success when only the manual fallback works.

### 13. Verify the Actual Deployment Package

The development environment alone is insufficient.

Build the actual release package using the existing release procedure.

Extract the package into a clean directory.

Initialize and start Lantern from the extracted package.

Verify that:

- The required Public page JavaScript files are included.
- Static assets are served correctly.
- The deployed page references the correct scripts.
- The application does not depend on source-tree assets.
- Browser caching does not load obsolete JavaScript.
- Public Reveal works.
- Public Copy works.
- Administrator Reveal and Copy still work.

Test both the development build and the packaged build.

Where practical, also verify the application through an intranet hostname or private IP address.

Use HTTPS for credential-bearing production connections.

### 14. Security Regression Verification

Verify that:

- Anonymous Public credential retrieval succeeds only when explicitly permitted.
- Anonymous credential retrieval fails in Restricted mode.
- Anonymous credential retrieval fails in Disabled mode.
- Anonymous credential retrieval fails when disclosure is disabled.
- Restricted credentials are never disclosed to anonymous users.
- Administrator credential management remains independent of MCP access mode.
- Credential responses are not cached.
- Credentials are not exposed through logs, traces, or error messages.

### 15. Required Evidence

The completion report must include:

- Exact root cause.
- Source file and line number responsible for the defect.
- Observed browser behavior before correction.
- Observed HTTP behavior before correction, where applicable.
- Explanation of why previous corrective implementations failed to detect or resolve the defect.
- Regression test failure before correction.
- Minimal corrective code changes.
- Regression test success after correction.
- Actual clipboard verification using synthetic credentials.
- Development build verification.
- Release package verification.
- Administrator regression verification.
- Remaining limitations.

Use synthetic credentials in screenshots, network captures, and test artifacts.

### 16. Definition of Done

The task is complete only when the same regression test:

- Fails against the original implementation.
- Passes against the corrected implementation.

Additionally, Public Reveal and Copy must work in a genuinely unauthenticated browser session against the actual packaged application.

Administrator Reveal and Copy must remain functional.

Do not mark this task as complete if the failure has not been reproduced, the root cause remains unknown, or the actual browser workflow has not been verified.

If verification cannot be completed, report the task as incomplete and provide the collected diagnostic evidence.
