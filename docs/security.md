# Lantern Security Model

## Authentication

Lantern uses ASP.NET Core cookie authentication for the administration interface.

- Credentials are stored as PBKDF2 (HMAC-SHA512, 210,000 iterations) hashes in SQLite
  via ASP.NET Core `PasswordHasher<T>` V3 format. Plaintext passwords are never persisted.
- The initial administrator account is provisioned through a local setup command on first
  run; there is no public registration endpoint.
- The authentication cookie has `HttpOnly` and `SameSite=Strict`. HTTPS responses
  add `Secure`. Its name is `__Host-Lantern.Admin` when HTTPS is required and
  `Lantern.Admin` when both transports are allowed.
- Sessions expire after **30 minutes**; sliding expiration is **disabled**. A session stamp
  stored in SQLite is validated on every authenticated request; logout and password reset
  rotate the stamp, invalidating all active sessions immediately.
- ASP.NET Core Data Protection keys are persisted to the configured `Storage:DataProtectionKeysPath` directory so sessions survive controlled restarts.
- Login attempts are rate-limited to **10 per IP per minute** (ASP.NET Core rate limiting); repeated failures return HTTP 429.
- Five consecutive failed password attempts lock the account for 15 minutes (per-account lockout, stored in SQLite).
- Login errors use a generic message to prevent account enumeration.

## Authorization

All administration routes (`/admin/**`) are protected by the `Administrator` policy, which requires the user to hold the `Administrator` role claim. The policy is enforced globally in `src/Lantern.Web/Components/Pages/Admin/_Imports.razor`.

Privileged service operations (e.g., `AdministrationService.SaveSettingsAsync`) enforce authorization independently of the UI layer, so a direct service call from an unauthenticated context throws `UnauthorizedAccessException`.

The public search page (`/search`) is intentionally unauthenticated.

## CSRF Protection

ASP.NET Core antiforgery middleware is applied via `UseAntiforgery()`. All state-changing HTTP POST actions in the administration interface require a valid `__RequestVerificationToken`. Requests missing this token return HTTP 400.

Blazor Interactive Server components use the ASP.NET Core antiforgery infrastructure automatically for form submissions.

## Security Response Headers

All HTTP responses include the following headers:

| Header | Value |
|--------|-------|
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `strict-origin-when-cross-origin` |
| `X-Permitted-Cross-Domain-Policies` | `none` |

HSTS is enabled for HTTPS requests when `Security:RequireHttps=true`, with the
ASP.NET Core default loopback exclusions.

Exception: inline PDF responses from `/documents/{id}/open` use `X-Frame-Options: SAMEORIGIN`
and `Content-Security-Policy: frame-ancestors 'self'` so the document preview panel can
embed them. No other response may be framed.

## HTTPS deployment

Release packages use the `Production` environment by default. Local or isolated
trusted deployments can use the loopback HTTP configuration. Network-accessible
deployments should enable `Security:RequireHttps` and serve HTTPS.

For direct TLS, configure a Kestrel endpoint with a certificate trusted by the
clients. Keep the private key readable only by the service account. An example
of the endpoint and certificate path configuration follows.

```json
{
  "AllowedHosts": "search.example.org",
  "Security": { "RequireHttps": true, "TrustedProxies": "" },
  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://0.0.0.0:5001",
        "Certificate": { "Path": "/path/to/lantern.pfx" }
      }
    }
  }
}
```

For a password-protected certificate, supply the password through the process
environment as `Kestrel__Endpoints__Https__Certificate__Password`. Use service
manager logs to confirm the bound endpoint and then access it over HTTPS.
Lantern checks that Kestrel has bound an HTTPS listener when no proxy is
configured. Plaintext is rejected with HTTP 400 when HTTPS is required.

### TLS-terminating reverse proxy

Bind Lantern to a private backend listener. For a same-host proxy, use
`"Urls": "http://127.0.0.1:5000"` and
`"Security": { "RequireHttps": true, "TrustedProxies": "127.0.0.1" }`.
Firewall a remote backend so it only accepts traffic from the proxy. Configure
the public `AllowedHosts` value and preserve the validated public host in the
upstream request. Keep the framework's automatic forwarded-header settings
disabled.

In an nginx TLS virtual host, a matching location can use the following
directives. Define `$connection_upgrade` in the nginx `http` block using
`map $http_upgrade $connection_upgrade { default upgrade; '' close; }`.

```nginx
location / {
    proxy_pass http://127.0.0.1:5000;
    proxy_http_version 1.1;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_set_header X-Forwarded-Proto $scheme;
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection $connection_upgrade;
}
```

The proxy must overwrite client-supplied forwarding headers and handle any
public HTTP-to-HTTPS redirects. Set its timeout to allow persistent Blazor
connections. Verify sign-in using the public HTTPS URL. Only the configured
immediate peer can supply the forwarded scheme and client IP.

## Secret Handling

- The Meilisearch master key and API key are read from configuration (`appsettings.json` or environment variables) and never logged or returned to the browser.
- The administration settings page explicitly strips the API key from any displayed values.
- Job configuration snapshots never include credentials.
- Data Protection keys are stored in `Storage:DataProtectionKeysPath` (default: `./keys`). This directory should be readable only by the Lantern process account.

## Network Isolation

**Meilisearch** must be bound to loopback (`127.0.0.1`) by default. It is not exposed through any public HTTP route. The Lantern ASP.NET Core process is the only intended client.

**Embedding REST server** (LlamaPure) binds to loopback and is not reachable from intranet clients. Its endpoint is not proxied or exposed through Lantern's public routes.

Note: loopback binding does not prevent other processes on the same machine from reaching these services. Process-level OS isolation or firewall rules are required for stricter enforcement.

## Web Crawler SSRF Protection

The web crawler validates every URL (start URLs, discovered links, redirect targets) through `CrawlBoundaryValidator`:

- Only `http` and `https` schemes are allowed.
- Embedded URL credentials (`user:pass@host`) are rejected.
- Hostnames are resolved via `SocketsHttpHandler.ConnectCallback` at connection time to prevent DNS TOCTOU rebinding: the address is checked when the TCP connection is established, not just at crawl-start validation.
- Private, loopback, and link-local addresses are blocked unless explicitly approved in `AllowedNetworkRanges` configuration.
- Cloud metadata endpoints (`169.254.169.254`, `[fd00:ec2::254]`, etc.) are always blocked.
- Redirect destinations are validated independently before following.
- Automatic redirects are disabled on the crawler `HttpClient`; redirects are handled manually.

Intranet targets can be approved via the `AllowedHosts` / `AllowedNetworkRanges` configuration on each web crawler definition.

## Filesystem Crawler Boundaries

The file crawler enforces the following:

- The root path must be an absolute path approved by an administrator.
- Every discovered subdirectory is validated as a descendant of the canonical root path (resolving drive letter casing and trailing separator differences).
- Reparse points (symbolic links, NTFS junctions) are detected via `FileAttributes.ReparsePoint` and **skipped** for both files and directories. This prevents a symlink inside an approved root from exposing files outside it.
- UNC paths (`\\server\share`) are supported as roots; access failures are treated as crawl errors rather than triggering deletion.

## Search Input and Output Safety

- Query strings are validated by `SearchQueryValidator` (max 500 characters, basic sanity checks).
- Meilisearch filter expressions are constructed from server-controlled field names only. User-supplied values (category keys, source types) are escaped via `EscapeFilterValue` before embedding in filter strings.
- Search result titles, paths, and snippets are rendered as plain text in Blazor components — HTML encoding is applied automatically by Razor; no raw `@Html.Raw` is used.
- External source URLs are validated by `UrlValidator.IsSafeDisplayUrl` before rendering as hyperlinks.

## Document Access and Preview

Matching passages (expanding a search result into its other relevant passages) are indexed text
beyond the snippet and follow the extracted-text preview policy on every expansion. They use
server-held search context only; document identifiers are authorized before use and the
`documentId` filter is built on the server. See [matching-passages.md](matching-passages.md).

Source locations shown in search results (pages, slides, worksheet ranges, lines, sections) are
metadata of the result and grant no access. The preview API accepts no location parameters:
locations are derived from the authorized passage, stored values are validated before use, web
section links are built only from anchors that exist in the indexed page and only for HTTP(S)
URLs, and all location text is rendered with normal Razor encoding. See
[source-locations.md](source-locations.md).

Original files (`/documents/{id}/open`, `/download`) and extended document text
(`/documents/{id}/preview` and the search page preview panel) are only served when
`DocumentAccess:Enabled` is `true` and the indexing file crawler has *Allow document
access* enabled. Every request is re-authorized against the database: the file must still
exist inside the crawler root, and paths that pass through a reparse point (symbolic link,
junction, mount point) are rejected. Preview never accepts paths or URLs, verifies that a
requested passage belongs to the requested document, and returns
`Cache-Control: no-store, private`. Extracted content is always rendered as encoded text.
Web page text requires the separate `DocumentPreview:AllowWebContentPreview` opt-in.

Indexed passages are read with the **Lantern Document Preview** Meilisearch key, which holds
only `documents.get`; it is never exposed to browsers. See
[document-preview.md](document-preview.md).

## Search Access Model (v1.0 Limitation)

Lantern v1.0 does not enforce per-document Windows ACL permissions on search results. Any authenticated user who can reach the search page can find any indexed document regardless of the original filesystem permissions.

This is a known v1.0 limitation. Search categories are organizational filters, not access-control boundaries.

## Logging

- Structured logging via `Microsoft.Extensions.Logging`.
- Passwords and API keys are not logged.
- Extracted document content is not logged at default levels.
- Embedding vectors are not logged.
- Detailed error information (stack traces) is suppressed in production HTTP responses; it appears only in server logs.
