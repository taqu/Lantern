# Fix Production Release Runtime Issues

## 1. Objective

Fix runtime issues observed when running the Lantern release package in the ASP.NET Core Production environment.

The release package must operate correctly without requiring:

```text
ASPNETCORE_ENVIRONMENT=Development
```

The primary issue is an antiforgery cookie configuration failure when accessing the administration UI over HTTP.

Additionally, investigate the Meilisearch process crashes and embedding runtime warnings observed in the same release package.

Do not assume that these issues share a common root cause.

## 2. Investigate the Existing Implementation

Inspect the following areas:

- `src/Lantern.Web/Program.cs`
- Authentication and authorization service registration
- Antiforgery service registration
- Global cookie policy configuration
- HTTPS redirection and HSTS middleware
- Kestrel endpoint configuration
- Production and Development configuration files
- Release packaging workflows
- MeilisearchProcessManager
- Embedding server initialization and inference implementation

Identify all security and transport settings that depend on `IsDevelopment()` or `IsProduction()`.

Pay particular attention to:

```csharp
CookieSecurePolicy.Always
```

and:

```csharp
CookieSecurePolicy.SameAsRequest
```

The reported stack trace references `Program.cs:271`. Inspect the middleware at this location, but do not assume that this middleware is the root cause.

## 3. Fix the Antiforgery Configuration

### 3.1 Root Cause

The following exception occurs during Blazor component rendering and component state persistence:

```text
System.InvalidOperationException:
The antiforgery system has the configuration value
AntiforgeryOptions.Cookie.SecurePolicy = Always,
but the current request is not an SSL request.
```

The application must not enforce HTTPS-only cookies merely because it runs in the Production environment.

### 3.2 Introduce Explicit HTTPS Configuration

Separate transport security configuration from the ASP.NET Core execution environment.

Introduce an explicit configuration setting, unless an equivalent setting already exists:

```json
{
  "Security": {
    "RequireHttps": false
  }
}
```

Support the following behavior:

- When `RequireHttps` is `false`, allow HTTP and HTTPS requests using `CookieSecurePolicy.SameAsRequest`.
- When `RequireHttps` is `true`, require HTTPS and use `CookieSecurePolicy.Always`.
- Do not allow the environment name alone to determine the transport security policy.

Reuse the existing configuration architecture rather than introducing redundant configuration classes or settings.

### 3.3 Apply a Consistent Cookie Policy

Apply the configured transport security policy consistently to:

- Antiforgery cookies
- Authentication cookies
- Session cookies, if applicable
- Global cookie policy middleware

Ensure that no later configuration overrides the selected secure policy.

Preserve existing cookie expiration, SameSite, HttpOnly, authentication, and authorization behavior.

Do not disable antiforgery validation.

Do not set `CookieSecurePolicy.None` globally as a workaround.

### 3.4 HTTPS Middleware

Ensure that the following middleware is consistent with the configured deployment mode:

- HTTPS redirection
- HSTS
- Forwarded headers

When HTTPS is required, validate that a usable HTTPS endpoint or trusted TLS-terminating reverse proxy is configured.

Do not redirect users to an unavailable HTTPS endpoint.

Do not trust forwarded headers from arbitrary clients.

## 4. Verify Administration UI Functionality

Verify the administration UI in the Production environment.

Test the following operations:

- Access the administrator login page.
- Log in using valid administrator credentials.
- Navigate to administration pages.
- Submit forms protected by antiforgery tokens.
- Modify and save administration settings.
- Log out and log in again.
- Refresh administration pages.
- Establish Blazor interactive server connections.
- Verify that administrator authorization remains enforced.

There must be no antiforgery exceptions during component rendering or component state persistence.

## 5. Investigate Meilisearch Process Crashes

The release package reports:

```text
Meilisearch process exited with code 1.
Meilisearch has crashed 3 time(s)
and will not be restarted automatically.
```

Investigate this independently from the administration UI failure.

### 5.1 Improve Process Diagnostics

Ensure that `MeilisearchProcessManager` captures and logs:

- Executable path
- Working directory
- Sanitized startup arguments
- Database directory
- Configured listening address and port
- Standard output
- Standard error
- Process exit code
- Startup duration
- Restart attempt count
- Last known health-check result

Never expose the Meilisearch Master Key, API keys, or other credentials in logs.

Ensure that redirected output streams are drained correctly and cannot block the child process.

### 5.2 Investigate Release-Specific Differences

Check:

- Executable packaging and architecture compatibility
- Working directory resolution
- Relative and absolute paths
- Database directory permissions
- Port conflicts
- Master Key loading
- Secret storage compatibility
- Meilisearch version compatibility
- Existing database compatibility
- Production configuration overrides
- Startup and health-check timing

Compare the behavior of the published release package against the development build.

Do not delete or reset an existing database automatically.

### 5.3 Restart Behavior

Preserve bounded restart behavior.

Do not increase the restart limit merely to hide repeated crashes.

When the restart limit is reached, expose an actionable failure reason through application logs and the administration status page.

## 6. Investigate Embedding Runtime Warnings

Investigate the following warnings:

```text
decode: cannot decode batches with this context
(calling encode() instead)

init: embeddings required but some input tokens
were not marked as outputs -> overriding
```

Inspect the LlamaPure integration and the embedding model execution path.

Verify:

- Model architecture detection
- Encoder and decoder capabilities
- Correct selection of `llama_encode()` and `llama_decode()`
- Embedding context initialization
- Batch construction
- Output-token flags
- Pooling configuration
- Embedding dimensions
- Embedding normalization

Do not change the model execution path solely to suppress warnings.

Compare generated embeddings against the reference embedding implementation.

Verify that document indexing and hybrid search continue to work correctly.

Treat these warnings as an independent investigation unless evidence establishes a relationship with another failure.

## 7. Release Package Verification

Test the actual published release package, not only `dotnet run` or IDE debugging.

Test on both Windows and Linux.

The following deployment configurations must be covered:

| Environment | Transport | RequireHttps | Expected |
|---|---|---|---|
| Development | HTTP | false | Success |
| Development | HTTPS | false | Success |
| Production | HTTP | false | Success |
| Production | HTTPS | true | Success |
| Production | Reverse proxy HTTPS | true | Success |
| Production | HTTP | true | Rejected or redirected |

For Production HTTP tests:

- Remove `ASPNETCORE_ENVIRONMENT` and `DOTNET_ENVIRONMENT` overrides.
- Confirm that the application actually runs in Production.
- Use the configuration distributed with the release package.
- Verify administrator login and authenticated form submissions.
- Verify Meilisearch startup and indexing.
- Verify keyword and hybrid search.

Use isolated test data directories.

## 8. Automated Regression Tests

Add automated regression tests covering:

- Production HTTP antiforgery token generation.
- Production HTTP administrator login.
- Successful authenticated form submission with a valid antiforgery token.
- Rejection of invalid or missing antiforgery tokens.
- Secure cookie attributes when using HTTPS.
- HTTP rejection or redirection when HTTPS is required.
- Untrusted forwarded-header rejection.
- Meilisearch startup failure diagnostics.
- Release package startup without development environment overrides.

Add a release-package smoke test to GitHub Actions where practical.

A successful compilation alone is not sufficient.

## 9. Documentation Updates

Update the English and Japanese documentation, including:

- Quick Start
- Installation guide
- Administrator guide
- Configuration reference
- HTTPS deployment guide
- Reverse proxy configuration
- Troubleshooting guide

Document that:

- Production is the normal release execution environment.
- Setting Development is not a supported production workaround.
- HTTP operation is intended for explicitly configured local or isolated trusted deployments.
- HTTPS is strongly recommended for network-accessible deployments.
- HTTPS requirements are controlled independently of the execution environment.

Update the distributed example configuration files.

## 10. Prohibited Workarounds

Do not:

- Force `ASPNETCORE_ENVIRONMENT=Development`.
- Modify release startup scripts to force Development mode.
- Disable antiforgery protection.
- Disable authentication or authorization.
- Globally remove secure cookie attributes.
- Trust arbitrary reverse proxy headers.
- Suppress Meilisearch process errors.
- Introduce unlimited process restart loops.
- Delete existing databases without explicit authorization.
- Suppress embedding warnings without investigating their cause.

## 11. Acceptance Criteria

The task is complete when:

1. The release package starts successfully in Production.
2. The Admin UI works over HTTP when explicitly permitted.
3. HTTPS deployments retain secure cookie attributes.
4. Antiforgery protection remains functional.
5. Administrator authentication and authorization remain functional.
6. Meilisearch startup failures provide actionable diagnostic information.
7. The Meilisearch crash root cause is identified and fixed, or any remaining blocker is explicitly documented.
8. Embedding warnings are investigated and their impact is verified.
9. Keyword and hybrid search remain functional.
10. Regression tests pass.
11. Windows and Linux release packages are verified.
12. Documentation accurately describes the supported deployment modes.

## 12. Implementation Report

Provide a final report containing:

- Root cause of each reported issue.
- Modified files.
- Configuration changes.
- Security implications.
- Regression tests added.
- Windows and Linux verification results.
- Release package verification results.
- Remaining limitations or unresolved issues.

Clearly distinguish verified fixes from suspected causes.
