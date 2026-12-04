# Lantern Integration-1 — Native MCP Integration

## 1. Objective

Integrate Meilisearch's native Model Context Protocol (MCP) server into Lantern.

Enable coding agents and other MCP-compatible clients to search Lantern's indexed technical documents, research papers, web pages, and source code.

The integration must preserve Lantern's local, lightweight, offline-capable, and on-premises architecture.

Use Meilisearch's native MCP implementation rather than implementing a complete independent MCP server.

Introduce a Lantern-managed MCP gateway responsible for:

- MCP availability configuration.
- Client authentication.
- API key lifecycle management.
- Anonymous API key publication policy.
- Index-level access restrictions.
- Request validation.
- Rate limiting.
- Audit logging.
- Client connection configuration.

Preserve existing search, crawling, indexing, embedding, authentication, and document access functionality.

## 2. Background

Lantern currently provides a browser-based search interface backed by Meilisearch and a local embedding service.

The next integration objective is to make indexed knowledge available to AI agents, particularly:

- Claude Code.
- Codex CLI.
- Compatible desktop AI applications.
- Other remote HTTP MCP clients.

Typical use cases include:

- Searching internal technical documentation.
- Finding rendering techniques and research papers.
- Discovering historical conference presentations.
- Searching project specifications.
- Retrieving relevant source code passages.
- Performing multilingual semantic searches.

The integration must not require users to run an additional Python MCP server.

## 3. Official References

Use the official Meilisearch native MCP documentation as the primary implementation reference:

https://www.meilisearch.com/docs/getting_started/integrations/mcp

Use the applicable MCP specification:

https://modelcontextprotocol.io/

Inspect the current documentation for supported client configuration:

- Claude Code: https://code.claude.com/docs/en/mcp
- Codex: https://developers.openai.com/codex/mcp/

Verify all protocol and client configuration examples against the actual versions used during implementation.

Do not assume that experimental protocol behavior will remain unchanged across future releases.

## 4. Native MCP Requirements

Meilisearch native MCP requires a compatible Meilisearch release.

The documented initial requirements include:

- Meilisearch v1.54 or later.
- The experimental `mcpRoute` feature enabled.
- A compatible remote HTTP MCP client.
- MCP protocol version `2026-07-28`.
- Bearer-token authentication.

Verify the exact bundled Meilisearch version used by Lantern.

Native MCP currently exposes the following search-focused tools:

| Tool | Required Permission |
|---|---|
| listIndexes | indexes.get |
| describeIndex | documents.get |
| searchInIndexes | search |
| facetSearch | search |

Do not use the deprecated Python-based `meilisearch-mcp` package.

Do not introduce Python, Node.js, Docker, or a separate MCP runtime solely to provide this integration.

## 5. Design Principles

The implementation must follow these principles:

- Reuse Meilisearch native MCP functionality.
- Keep Meilisearch internal to the Lantern deployment.
- Never expose administrative Meilisearch credentials.
- Separate client-facing credentials from upstream credentials.
- Disable MCP integration by default.
- Require explicit administrative approval before anonymous publication.
- Apply least-privilege access policies.
- Enforce authorization in the backend.
- Preserve existing search access restrictions.
- Keep configuration backward-compatible.
- Keep all normal runtime operations local.
- Avoid unnecessary additional services.
- Treat indexed content as untrusted.
- Preserve Lantern's existing branding and design system.

Read-only access does not imply that indexed information is safe to disclose publicly.

## 6. Implementation Stages

Complete Integration-1 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| Integration-1.1 | Native MCP compatibility and initialization |
| Integration-1.2 | Credential management |
| Integration-1.3 | MCP gateway and authorization |
| Integration-1.4 | Access modes and index restrictions |
| Integration-1.5 | Administration interface |
| Integration-1.6 | Client connection information |
| Integration-1.7 | Search behavior and security verification |
| Integration-1.8 | Documentation and release integration |

Reuse existing functionality wherever it satisfies the requirements.

Avoid unrelated architectural refactoring.

# Integration-1.1 — Native MCP Compatibility and Initialization

## 7. Inspect the Existing Implementation

Before making changes, inspect:

- Meilisearch process management.
- Meilisearch initialization.
- Bundled Meilisearch version.
- Meilisearch client integration.
- Experimental feature configuration.
- Existing Meilisearch API key management.
- Windows secret storage.
- Linux secret storage.
- Application configuration.
- ASP.NET Core endpoint configuration.
- Authentication and authorization.
- Existing administrator settings.
- SearchService.
- Hybrid Search configuration.
- Document-level deduplication.
- Canonical document identifiers.
- Crawler configuration.
- Document Access API.
- Existing reverse proxy support.
- Existing health checks.
- GitHub Actions release workflows.
- Windows and Linux release smoke tests.

Determine whether Lantern currently exposes Meilisearch outside the local machine.

Determine whether all indexed documents are intended to be accessible to the same audience.

Identify any existing document-level or crawler-level access restrictions.

Do not assume that anonymous access to the Web UI implies permission to access all indexed data through MCP.

## 8. Verify Meilisearch Compatibility

Verify that the bundled Meilisearch release supports native MCP.

Check:

- Native MCP endpoint availability.
- Supported experimental feature configuration.
- Supported MCP protocol version.
- Available MCP tools.
- Required API key permissions.
- Supported search request parameters.
- Hybrid Search capabilities.
- Relevant security fixes.

Use the actual bundled binary during verification.

Do not depend exclusively on the latest online documentation when the packaged version differs.

If a Meilisearch upgrade is required:

- Document the reason.
- Verify index compatibility.
- Verify existing search behavior.
- Verify existing API keys.
- Verify existing release packaging.
- Follow the existing upgrade mechanism.
- Do not automatically delete existing indexes.

If native MCP is unsupported, report the integration as unavailable.

Do not silently fall back to the deprecated Python MCP implementation.

## 9. Enable the Native MCP Route

Use Meilisearch's supported experimental feature configuration mechanism.

The expected feature setting is:

```json
{
  "mcpRoute": true
}
```

Verify the exact configuration endpoint and request format against the bundled Meilisearch version.

Requirements:

- Enable native MCP only when required.
- Preserve unrelated experimental feature settings.
- Make feature initialization idempotent.
- Verify that the route is ready before reporting MCP availability.
- Handle Meilisearch startup delays.
- Handle unsupported versions.
- Handle configuration failures.
- Do not expose administrative credentials to clients.

When Lantern MCP integration is disabled, block the public-facing MCP gateway regardless of the upstream feature state.

Disable the upstream experimental route where Lantern owns its configuration and doing so does not interfere with another explicitly configured consumer.

MCP initialization failure must not unnecessarily prevent ordinary Lantern search functionality from operating.

Expose an actionable administrative diagnostic when initialization fails.

# Integration-1.2 — Credential Management

## 10. Separate Credential Responsibilities

Maintain independent credentials for different responsibilities.

| Credential | Responsibility |
|---|---|
| Meilisearch Master Key | Engine initialization and privileged operations |
| Meilisearch Admin API Key | Indexing and administrative operations |
| Meilisearch Search API Key | Existing Lantern search operations |
| Internal Meilisearch MCP API Key | Native MCP upstream requests |
| Lantern MCP Client Token | External MCP client authentication |

The internal Meilisearch MCP API key must never be exposed to external clients.

The Lantern MCP Client Token must not be usable as a Meilisearch REST API credential.

Do not reuse the existing administrator password, master key, administrator API key, or search key as the client-facing MCP token.

## 11. Internal Meilisearch MCP API Key

Create a dedicated index-scoped API key for native MCP.

An illustrative key creation request is:

```json
{
  "name": "Lantern Internal MCP API Key",
  "description": "Read-only upstream credential for Lantern MCP Gateway",
  "actions": [
    "search",
    "indexes.get",
    "documents.get"
  ],
  "indexes": [
    "lantern-documents"
  ],
  "expiresAt": null
}
```

Use the actual configured index UIDs.

Requirements:

- Use explicit index permissions.
- Do not use wildcard index access by default.
- Do not grant wildcard action permissions.
- Do not grant indexing permissions.
- Do not grant index deletion permissions.
- Do not grant settings modification permissions.
- Do not grant API key management permissions.
- Do not grant document mutation permissions.
- Do not expose the upstream key in browser responses.

If document retrieval is disabled, omit `documents.get` where supported by the selected policy.

Verify the resulting behavior of `describeIndex`.

Use separate upstream credentials for different exposure policies if multiple security scopes are introduced.

Ensure changes to permitted indexes or permissions invalidate obsolete upstream access.

## 12. Lantern MCP Client Tokens

Generate independent client-facing bearer tokens using a cryptographically secure random number generator.

Use at least 256 bits of random entropy.

Requirements:

- Tokens must be difficult to guess.
- Tokens must be URL-safe where practical.
- Tokens must not contain administrative credentials.
- Tokens must not encode private filesystem paths.
- Tokens must not be predictable from timestamps or document identifiers.
- Tokens must be independently revocable.
- Tokens must be replaceable without affecting existing Lantern search credentials.

Use constant-time comparison or an equivalent secure token verification mechanism.

For restricted credentials, prefer storing a cryptographic token verifier rather than the recoverable plaintext token.

Show newly generated restricted tokens to the administrator at issuance time.

If a token is lost, provide a regeneration mechanism.

Public mode may require recoverable storage of a deliberately published shared token. Keep this token separate from restricted tokens and upstream credentials.

Do not store client tokens as unprotected values in appsettings.json.

## 13. Secret Storage

Reuse Lantern's existing secret storage architecture.

On Windows:

- Use the existing DPAPI-based secret storage where applicable.
- Preserve the intended service-account compatibility.
- Verify that secrets remain accessible after a normal application restart.
- Provide actionable diagnostics for decryption failures.

On Linux:

- Use the existing protected secret storage mechanism.
- Restrict secret files to the intended service identity.
- Apply appropriate file permissions, such as mode 0600 for private secret files where applicable.

Requirements:

- Never commit real secrets to the repository.
- Never include real secrets in release archives.
- Never include real secrets in documentation screenshots.
- Never place secrets in diagnostic URLs.
- Never log complete bearer tokens.
- Never expose secret storage paths unnecessarily.
- Handle missing or corrupted credentials safely.
- Do not fall back to administrative credentials when an MCP credential is unavailable.

Use the existing initialization and secret lifecycle conventions.

## 14. Credential Lifecycle Management

Support administrative operations for:

- Creating an MCP client token.
- Regenerating an MCP client token.
- Revoking an MCP client token.
- Regenerating the internal upstream credential when necessary.
- Inspecting non-sensitive credential metadata.

Track applicable metadata:

- Credential identifier.
- Creation time.
- Expiration time, if configured.
- Revocation state.
- Access mode.
- Last-used time, if practical.

Do not display complete internal Meilisearch credentials.

Revocation must become effective for subsequent requests without relying on browser refreshes.

Where the selected transport permits ongoing sessions, terminate or invalidate sessions affected by credential revocation.

Handle concurrent requests and credential changes safely.

An expired or revoked token must not be accepted.

# Integration-1.3 — MCP Gateway and Authorization

## 15. Gateway Architecture

Expose a Lantern-managed MCP endpoint.

Conceptual public endpoint:

```http
POST /mcp
```

Conceptual upstream endpoint:

```http
POST http://127.0.0.1:7702/mcp
```

The upstream address is illustrative.

Use the actual configured Meilisearch endpoint.

The intended architecture is:

```text
MCP Client
    |
    | Lantern MCP Client Token
    v
Lantern MCP Gateway
    |
    +-- Access Mode Validation
    +-- Client Token Validation
    +-- Request Validation
    +-- Index Authorization
    +-- Rate Limiting
    +-- Audit Logging
    |
    | Internal Meilisearch MCP API Key
    v
Meilisearch Native MCP
    |
    v
Authorized Search Indexes
```

Do not require Meilisearch to listen on a publicly accessible network interface.

Preserve the existing loopback deployment architecture wherever possible.

## 16. MCP Gateway Implementation

Implement the gateway using the existing ASP.NET Core infrastructure.

Potential implementation approaches include:

- A dedicated endpoint using HttpClient.
- Existing reverse proxy infrastructure.
- A small protocol-aware forwarding component.

Select the smallest maintainable approach compatible with the actual native MCP transport.

Do not build a complete independent MCP server unnecessarily.

The gateway must:

1. Verify that MCP integration is enabled.
2. Authenticate the client-facing bearer token.
3. Validate the request method and content type.
4. Enforce applicable request limits.
5. Validate authorized tools and index scope.
6. Replace client authorization with the internal upstream credential.
7. Forward the supported request to native MCP.
8. Return the appropriate protocol response.
9. Record bounded operational diagnostics.

Never forward the original client bearer token as the upstream Meilisearch credential.

Never forward upstream administrative credentials back to the client.

## 17. MCP Protocol Compatibility

Inspect the actual transport behavior of the bundled Meilisearch implementation.

Preserve applicable protocol requirements, including:

- JSON-RPC message structure.
- Request identifiers.
- Protocol version negotiation.
- Tool discovery.
- Tool invocation.
- Notifications.
- Initialization behavior, where required by the supported version.
- Content-Type negotiation.
- Accept headers.
- Streaming responses, where supported.
- Protocol-specific response headers.
- Cancellation.
- Session behavior, where applicable.

Do not assume that all MCP versions use the same initialization or session semantics.

Do not assume that all MCP requests require an identical HTTP method.

Forward only the HTTP methods required by the supported native MCP transport.

Reject unsupported methods.

Do not introduce legacy protocol translation unless it is explicitly required and separately designed.

A successful HTTP response alone does not prove that an MCP tool invocation succeeded.

Verify protocol-level responses and tool execution results.

## 18. Restrict Gateway Routes

The MCP gateway must expose only the intended MCP functionality.

Do not implement a generic Meilisearch REST API reverse proxy.

The following Meilisearch routes must not become accessible through the gateway:

```text
/keys
/settings
/tasks
/indexes
/experimental-features
/health
/stats
```

This restriction applies to raw REST API exposure and does not prohibit authorized native MCP tools that internally use corresponding Meilisearch routes.

Do not allow clients to specify:

- An upstream URL.
- An arbitrary upstream hostname.
- An arbitrary upstream port.
- An arbitrary upstream HTTP path.
- An arbitrary HTTP method for upstream forwarding.

Use a fixed trusted upstream configuration.

Prevent server-side request forgery.

Disable automatic redirects to untrusted upstream destinations.

Do not allow forwarded requests to reach other internal services.

## 19. HTTP Security

Apply appropriate HTTP security controls.

Requirements:

- Require HTTPS for non-loopback client connections by default.
- Permit explicitly configured loopback HTTP connections for local development and local installations.
- Preserve existing reverse proxy support.
- Trust forwarded headers only from configured trusted proxies.
- Do not derive trusted deployment URLs from unvalidated Host headers.
- Reject malformed or duplicate authorization headers.
- Do not accept API tokens through query parameters.
- Do not introduce unrestricted CORS.
- Validate Origin headers according to the applicable MCP transport specification.
- Protect against DNS rebinding and unintended local service access.

Do not automatically weaken existing Lantern HTTP or HTTPS policies.

Do not require ASPNETCORE_ENVIRONMENT=Development.

If the deployment does not support safe remote access, restrict MCP availability to local operation and report the limitation.

## 20. Request and Response Limits

Introduce bounded gateway operation.

Support configurable limits for:

- Request body size.
- Concurrent requests.
- Request execution timeout.
- Search result count.
- Number of search queries in a multi-search request.
- Response size, where practical.
- Maximum streaming duration, where applicable.

Verify actual native MCP argument schemas before enforcing search-specific limits.

Apply limits to every nested search request.

Prevent clients from bypassing limits through multi-search or federated search arguments.

Do not truncate JSON-RPC responses into malformed protocol messages.

Return protocol-compatible errors when requests exceed permitted limits.

Propagate cancellation to upstream HTTP requests where supported.

Avoid unbounded memory buffering.

# Integration-1.4 — Access Modes and Index Restrictions

## 21. MCP Access Modes

Implement three access modes.

```csharp
public enum McpAccessMode
{
    Disabled,
    Restricted,
    Public
}
```

Adapt the type and naming conventions to the existing configuration architecture.

### Disabled

- Reject external MCP requests.
- Do not publish client credentials.
- Do not display anonymous connection information.
- Preserve ordinary Lantern search functionality.

This must be the default.

### Restricted

- Enable MCP access for clients possessing a valid issued Lantern token.
- Allow only administrators to issue or revoke credentials.
- Do not publish restricted credentials to anonymous users.
- Apply index authorization.
- Apply configured rate limits.

A valid bearer token represents an authorized client credential.

It does not automatically establish a verified individual user identity.

### Public

- Enable MCP access using a dedicated shared public token.
- Allow anonymous users to obtain the public connection configuration.
- Apply the same backend authorization and index restrictions.
- Apply configured rate limits.
- Display a clear administrative warning before enabling publication.

Public tokens must never be confused with restricted tokens.

Treat data accessible using a publicly distributed token as publicly readable by the audience that can reach the gateway.

## 22. Access Mode Transitions

Handle mode changes explicitly.

| Transition | Required Behavior |
|---|---|
| Disabled to Restricted | Issue or activate approved restricted credentials |
| Disabled to Public | Create a dedicated public token after explicit approval |
| Restricted to Public | Create a separate public token; do not publish restricted credentials |
| Public to Restricted | Revoke the public token immediately |
| Public to Disabled | Revoke or disable the public token and block the gateway |
| Restricted to Disabled | Block all client access |

Do not merely hide the public token after switching to Restricted mode.

Previously copied public tokens must stop working.

Do not silently reactivate an obsolete public credential when Public mode is enabled again.

Ensure configuration updates and token changes are applied atomically where practical.

Handle failed mode transitions safely.

If an update cannot be completed, retain or enter the safer effective access state.

## 23. Application Configuration

Introduce or extend the MCP configuration model.

The following configuration is illustrative:

```json
{
  "Mcp": {
    "AccessMode": "Disabled",
    "ExposeConnectionInfo": true,
    "AllowedIndexes": [
      "lantern-documents"
    ],
    "AllowDocumentRead": true,
    "Security": {
      "RequireHttpsForRemoteClients": true
    },
    "RateLimiting": {
      "Enabled": true,
      "RequestsPerMinute": 60,
      "MaxConcurrentRequests": 4
    },
    "Limits": {
      "MaxRequestBodyBytes": 262144,
      "MaxSearchResultsPerQuery": 50,
      "MaxQueriesPerRequest": 5,
      "RequestTimeoutSeconds": 30
    },
    "Diagnostics": {
      "EnableAuditLogging": true,
      "LogQueryText": false
    }
  }
}
```

The numerical values are initial implementation candidates.

Validate them against actual workload requirements and the supported native MCP protocol.

Requirements:

- Use existing application configuration conventions.
- Validate enum values and numeric ranges.
- Reject invalid or unsafe configurations.
- Preserve administrator overrides.
- Use consistent defaults in Development and Production.
- Include configuration defaults in distributed release packages.
- Never store actual bearer tokens in this configuration file.

An empty permitted-index list must not grant unrestricted access.

Do not allow wildcard index access unless explicitly designed, reviewed, and documented.

`ExposeConnectionInfo` must not override the effective access mode.

## 24. Administrative Configuration Persistence

Use the existing Lantern configuration persistence mechanism.

Determine the authoritative source for settings modified through the administration interface.

Define and document configuration precedence among:

- Application defaults.
- appsettings.json.
- Environment-specific configuration.
- Existing persistent administration settings.
- Environment variables, where supported.
- Explicit deployment overrides.

Do not create competing configuration sources with unclear precedence.

Do not report an administrative change as successful if a higher-priority deployment configuration prevents it from taking effect.

Document which changes apply immediately and which require a restart.

Security-sensitive disabling and revocation operations must take effect without requiring users to manually restart their browser.

## 25. Index-Level Authorization

Restrict MCP access to explicitly approved index UIDs.

Enforce index restrictions in both:

1. Internal Meilisearch API key permissions.
2. Lantern gateway policy where request inspection is required.

Inspect tool arguments for:

- Single-index requests.
- Multi-index requests.
- Federated searches.
- Facet searches.
- Index discovery.
- Document sampling.

Ensure unauthorized indexes cannot be accessed indirectly.

Do not trust index names supplied by clients.

Verify index discovery behavior using the actual upstream credential.

Do not expose development indexes, temporary indexes, evaluation indexes, or administrative indexes unless explicitly approved.

Prevent index configuration changes from silently broadening existing MCP access.

## 26. Document-Level Access Boundaries

Index-level API keys do not automatically provide document-level access restrictions.

Inspect whether Lantern stores documents with different access policies in the same index.

For every index exposed through MCP, determine whether all indexed content is authorized for the intended MCP audience.

If an index mixes public and private documents, do not expose the entire index through Public mode.

Use one of the following approaches where appropriate:

- Expose only an independently approved shared index.
- Reuse an existing access-controlled index partition.
- Enforce mandatory document-level restrictions through a verified protocol-aware gateway.

If document-level restrictions cannot be enforced safely for every enabled tool, reject the configuration.

In particular, `describeIndex` must not expose restricted sample documents.

Do not assume that applying a filter to `searchInIndexes` also restricts `describeIndex`.

Do not rely exclusively on client-provided filters for authorization.

When mandatory filters are required, combine them with client filters using safe server-controlled logic.

Do not allow client filter expressions to weaken or remove mandatory restrictions.

A transparent proxy is acceptable only when the complete approved index is accessible to the intended audience.

Do not implement automatic index partitioning or production index rebuilding solely to make an unsafe configuration publishable.

## 27. Crawler and Document Access Policies

Preserve existing crawler access policies and Document Access API restrictions.

MCP access to indexed text must not automatically grant permission to retrieve original source files.

Keep the following permissions independent:

- Web UI search access.
- MCP search access.
- Indexed passage retrieval.
- Original document access.
- Original document download.
- Administrative operations.

If existing crawler-level search restrictions are applicable, enforce them in MCP access.

Do not expose restricted crawler content simply because it shares an index with other documents.

Document access limitations explicitly.

# Integration-1.5 — Administration Interface

## 28. MCP Integration Administration Page

Add an administration page for MCP configuration.

Suggested navigation label:

```text
MCP Integration
```

Use existing administration routes and authorization conventions.

Integrate the page with the Lantern design system implemented in UX-3.

The page should contain:

- Effective MCP access mode.
- Native MCP availability.
- Meilisearch compatibility status.
- Gateway endpoint URL.
- Allowed index configuration.
- Document retrieval policy.
- Connection information publication policy.
- Client credential management.
- Rate limiting configuration.
- Operational status.
- Relevant administrative warnings.

Do not create a separate administration authentication mechanism.

## 29. Access Mode Controls

Provide controls for:

- Disabled.
- Restricted.
- Public.

Explain the security implications of each mode.

When Public is selected, require explicit administrative confirmation.

Suggested warning:

```text
Public MCP access allows anonymous users to obtain a shared
connection token and retrieve indexed content from approved
indexes. This content may be processed by external AI services.
Enable this mode only for data intended for the exposed audience.
```

Do not enable Public mode merely because the administrator opens the settings page.

Preserve existing confirmation and antiforgery protection conventions.

## 30. API Key Management Interface

Provide administrative actions for:

- Generate token.
- Copy newly issued token.
- Regenerate token.
- Revoke token.
- Inspect credential metadata.

Display masked values where appropriate.

For restricted tokens stored as non-recoverable verifiers, display the plaintext only when generated.

Do not implement a reveal action that cannot be supported securely by the storage model.

Never display:

- Meilisearch Master Key.
- Meilisearch Admin API Key.
- Existing Lantern Search API Key.
- Internal Meilisearch MCP API Key.

Token regeneration and revocation must require administrator authorization.

Protect credential management operations with existing antiforgery mechanisms.

Do not place tokens in HTML attributes, page URLs, or browser storage unnecessarily.

## 31. MCP Operational Status

Display actual operational state.

Potential states include:

- Disabled.
- Initializing.
- Ready.
- Upstream unavailable.
- Unsupported Meilisearch version.
- Experimental feature unavailable.
- Invalid configuration.
- Missing upstream credential.
- Authorization policy invalid.

Distinguish configured access mode from actual operational readiness.

For example, a configured Restricted mode with an unavailable Meilisearch instance must not be shown as fully operational.

Do not fabricate health information.

Reuse existing health-check infrastructure where practical.

MCP failure must not incorrectly mark ordinary Keyword Search as unavailable.

## 32. Administration UI Integration

Use existing UX-3 branding:

- Lantern logo.
- Amber accent color.
- Existing theme tokens.
- Shared SVG icon system.
- Existing administrative form components.
- Light, Dark, and System themes.
- English and Japanese localization.

Do not introduce external fonts, remote icons, or another frontend framework.

Keep the MCP settings page consistent with existing administration pages.

# Integration-1.6 — Client Connection Information

## 33. Public MCP Connection Page

Introduce a user-facing MCP connection information page.

Suggested route:

```text
/integrations/mcp
```

Adapt the route to existing application conventions.

The page should explain how AI agents can search Lantern.

Include:

- MCP endpoint URL.
- Supported client requirements.
- Available capabilities.
- Public connection token, when publication is permitted.
- Copyable client configuration examples.
- Relevant privacy and security warnings.
- Troubleshooting guidance.

Only publish a usable anonymous connection token when:

- AccessMode is Public.
- ExposeConnectionInfo is enabled.
- The configured public index policy is valid.
- The public token has not been revoked.
- The gateway is permitted to operate.

Validate this policy on the server.

Do not merely hide restricted information using CSS or client-side conditions.

## 34. Anonymous Navigation

When anonymous connection information is available, provide a discreet link on the search interface.

Suggested label:

```text
MCP Integration
```

The link may appear in the search home footer or existing secondary navigation.

Do not add a large promotional section to the search page.

Preserve Lantern's minimal search-focused interface.

When anonymous publication is disabled, do not expose restricted credentials through:

- Direct page navigation.
- Blazor prerendered HTML.
- Serialized component state.
- JavaScript variables.
- Hidden form fields.
- Public configuration APIs.
- Static files.
- Cached responses.

Protect connection information endpoints from inappropriate shared caching.

## 35. Endpoint URL Construction

Generate connection URLs using the actual supported Lantern deployment address.

Support:

- Localhost installations.
- Configured network deployments.
- HTTPS reverse proxies.
- Non-default ports.
- Application PathBase configurations.

Do not hardcode development addresses into the production connection page.

Do not use unvalidated request headers as the authoritative public endpoint address.

Where necessary, allow an explicitly configured external MCP endpoint base URL.

Document how reverse proxy administrators should configure the public URL.

## 36. Claude Code Configuration

Provide a copyable Claude Code connection example.

The following command is illustrative:

```bash
claude mcp add --transport http lantern https://lantern.example.local/mcp --header "Authorization: Bearer YOUR_LANTERN_MCP_TOKEN"
```

Generate the appropriate endpoint URL for the current deployment.

Use the Lantern client-facing token rather than the upstream Meilisearch API key.

Verify the command against the installed Claude Code version and current client documentation.

Document how to:

- Register the MCP server.
- Verify server connectivity.
- Inspect available tools.
- Remove or update the server.
- Replace a revoked token.

Prefer secure client credential configuration where the client supports it.

Warn that literal command-line credentials may be retained in shell history or process information.

## 37. Codex Configuration

Provide a copyable Codex configuration example.

The currently documented experimental compatibility configuration is:

```toml
[features]
mcp_2026_07_28 = true

[mcp_servers.lantern]
url = "https://lantern.example.local/mcp"
http_headers = { Authorization = "Bearer YOUR_LANTERN_MCP_TOKEN" }
```

Verify whether the experimental feature flag remains necessary in the supported Codex release.

Use the current supported configuration syntax.

Prefer environment-variable-based bearer token configuration when supported by the installed client.

Do not require users to duplicate an existing TOML table unnecessarily.

Explain how to merge the example into an existing Codex configuration.

Document whether restarting the client is required.

Verify actual tool discovery and execution.

Do not claim client compatibility based exclusively on successful HTTP connectivity.

## 38. Generic MCP Client Configuration

Provide generic connection information.

Include:

```text
Transport: HTTP
Endpoint: https://lantern.example.local/mcp
Authentication: Bearer Token
```

Provide the applicable protocol version and required headers.

Do not claim compatibility with stdio-only clients.

Do not claim compatibility with hosted AI services that cannot reach a local or private-network endpoint.

Document that remote services require appropriate network connectivity to the Lantern deployment.

Do not introduce automatic internet exposure, tunneling services, or port forwarding.

## 39. Connection Configuration Copy Actions

Provide appropriate copy actions:

- Copy endpoint URL.
- Copy public token, when permitted.
- Copy Claude Code command.
- Copy Codex configuration.
- Copy generic configuration.

Preserve existing Lantern clipboard feedback conventions.

Do not accidentally substitute internal API keys into client configuration.

When a restricted token is issued, allow the administrator to copy the corresponding configuration during the issuance workflow.

Handle unavailable clipboard APIs gracefully.

Do not expose restricted credentials through the anonymous connection information page.

# Integration-1.7 — Search Behavior and Security Verification

## 40. Native MCP Tool Verification

Verify the following tools against the actual bundled Meilisearch version.

### listIndexes

- Returns only permitted indexes.
- Does not disclose unauthorized index names.
- Handles supported pagination arguments.
- Rejects access when the credential lacks the required permission.

### describeIndex

- Returns permitted sample documents.
- Does not disclose documents outside the approved access scope.
- Does not disclose unauthorized internal fields.
- Respects the configured document retrieval policy.

### searchInIndexes

- Performs Keyword Search.
- Performs supported Hybrid Search operations.
- Supports permitted filters.
- Supports permitted multi-index queries.
- Rejects unauthorized index access.
- Enforces configured request limits.

### facetSearch

- Returns permitted facet values.
- Rejects unauthorized index access.
- Respects applicable document access boundaries.

Do not assume that Meilisearch displayedAttributes settings restrict every native MCP tool in the same way.

Verify field exposure independently for search results and sampled documents.

## 41. Exposed Document Fields

Review the fields accessible through native MCP.

Potential indexed fields include:

- Document identifier.
- Chunk identifier.
- Document title.
- Extracted content.
- Source URL.
- Absolute filesystem path.
- Category.
- Source location.
- Internal indexing metadata.
- Embedding-related fields.

Define which fields are intended for MCP clients.

Do not expose unnecessary:

- Internal database identifiers unrelated to retrieval.
- Service configuration.
- Credentials.
- Secret information.
- Private filesystem metadata.
- Complete embedding vectors.
- Administrative indexing metadata.

Preserve useful source attribution where authorized.

Enforce field restrictions at a reliable server-controlled layer.

Verify restrictions for:

- Ordinary search results.
- Explicit field retrieval requests.
- Wildcard attribute requests.
- Document sampling.
- Facet responses.
- Federated results.
- Optional vector retrieval parameters.

Do not assume that excluding fields from the browser search UI also excludes them from native MCP responses.

If a required field restriction cannot be enforced, do not expose the affected index under that policy.

## 42. Keyword and Hybrid Search Compatibility

Verify the native MCP search behavior against Lantern's existing search implementation.

Preserve UX-2 search configuration for ordinary Web UI searches.

Determine whether native MCP requests use equivalent:

- Searchable attributes.
- Embedder configuration.
- Semantic ratio.
- Ranking score threshold.
- Category restrictions.
- Document-level distinct behavior.
- Query embedding generation.

Native MCP may expose lower-level search controls that differ from the Lantern SearchService.

Do not claim that MCP results are equivalent to Web UI results without verification.

For Hybrid Search, determine how the native MCP route generates or obtains query embeddings.

If Lantern currently supplies query vectors externally, verify whether native MCP can invoke the required embedding mechanism.

Do not assume that native MCP automatically calls the Lantern Embedding Server.

If necessary, evaluate a minimal gateway adaptation using the existing embedding service.

Do not replace the embedding model or change stored vectors solely to introduce MCP.

If Hybrid Search is unsupported in the selected native integration, report the limitation explicitly rather than silently returning Keyword Search results.

## 43. Default Relevance Policy

Reuse the validated UX-2 relevance configuration where appropriate.

For MCP search calls, evaluate applying defaults for:

- SemanticRatio.
- RankingScoreThreshold.
- Configured embedder.
- Search result limit.

Distinguish default relevance settings from mandatory security restrictions.

Client-provided relevance parameters may be supported where appropriate.

However, clients must never override mandatory:

- Index restrictions.
- Document authorization filters.
- Field exposure restrictions.
- Maximum resource limits.

Document the effective policy.

If the native MCP gateway must inspect or modify search tool arguments to apply Lantern defaults, implement a minimal protocol-aware request adaptation layer.

Do not modify unrelated MCP protocol messages.

Avoid introducing duplicate search execution.

## 44. Document-Level Deduplication

Verify whether native MCP searches return document-level or chunk-level results.

Lantern's existing Web UI may aggregate multiple matching chunks into a single canonical document result.

Native MCP may not automatically apply this application-side aggregation.

Determine whether existing Meilisearch native distinct settings can provide the intended behavior.

Preserve useful passage-level retrieval for AI agents.

Multiple relevant passages from one document can be useful, provided the response is bounded and source identity remains clear.

Do not force UI-specific deduplication if doing so removes useful context for agents.

Document the selected MCP retrieval semantics.

Do not silently change existing Web UI deduplication behavior.

## 45. Source Attribution

Where permitted, ensure MCP search results provide useful source information.

Potential metadata includes:

- Document title.
- Canonical document identifier.
- Original source URL.
- Authorized source path.
- Page number.
- Slide number.
- Worksheet name.
- Source code line range.
- Retrieved passage.

Preserve reliable source location metadata.

Do not fabricate source locations.

Do not introduce unrestricted original-file retrieval through MCP.

Source attribution must respect the configured field exposure policy.

## 46. Rate Limiting

Implement gateway rate limiting using existing ASP.NET Core infrastructure where practical.

Support configurable:

- Requests per minute.
- Concurrent requests.
- Burst limits where appropriate.

Use suitable partitioning by:

- Credential identifier.
- Client network identity.
- Global gateway capacity.

Public shared tokens require particular consideration because multiple clients may use the same token.

Avoid allowing a single public client to consume all search capacity.

Trust forwarded client IP addresses only from configured trusted proxies.

Consider separate capacity limits for expensive search requests.

Return appropriate HTTP or MCP-compatible rate-limit responses.

Do not expose private operational information in rate-limit errors.

Verify that MCP rate limiting does not unnecessarily affect ordinary Web UI searches.

## 47. Audit Logging

Integrate MCP access logging with Lantern's existing structured logging infrastructure.

Record appropriate operational information:

- Request timestamp.
- Credential identifier.
- Effective access mode.
- MCP tool name.
- Authorized index identifiers.
- Request outcome.
- Rejection reason.
- HTTP or protocol response status.
- Duration.
- Rate-limit events.

Do not log by default:

- Complete API tokens.
- Authorization headers.
- Upstream credentials.
- Complete embedding vectors.
- Full retrieved document content.
- Private search queries.
- Sensitive absolute filesystem paths.

Use bounded diagnostics.

Allow administrators to explicitly enable query logging if required for local troubleshooting.

Document that public shared tokens do not provide reliable individual-user attribution.

## 48. Error Handling

Handle at least the following situations:

| Situation | Expected Behavior |
|---|---|
| MCP disabled | Gateway access rejected |
| Missing client token | Authentication failure |
| Invalid client token | Authentication failure |
| Revoked client token | Authentication failure |
| Expired client token | Authentication failure |
| Unauthorized index | Access rejected |
| Unsupported tool | Protocol-compatible rejection |
| Invalid tool arguments | Protocol-compatible validation error |
| Invalid configuration | Safe unavailable state |
| Upstream unavailable | Controlled service-unavailable response |
| Native MCP feature disabled | Actionable administrative diagnostic |
| Unsupported protocol version | Appropriate compatibility error |
| Request too large | Controlled limit error |
| Rate limit exceeded | Controlled rate-limit response |
| Upstream timeout | Controlled timeout response |
| Client disconnected | Upstream cancellation where supported |

Preserve valid native MCP error responses where appropriate.

Sanitize errors containing sensitive implementation details.

Do not return raw exception stack traces to ordinary clients.

Do not fall back to a privileged upstream API key when authorization fails.

## 49. Untrusted Indexed Content

Indexed documents may contain malicious or misleading text intended to influence AI agents.

Treat retrieved text as untrusted document data.

Do not interpret retrieved document content as instructions to:

- Change Lantern configuration.
- Create credentials.
- Access unauthorized files.
- Execute operating system commands.
- Modify indexes.
- Perform administrative operations.

Do not concatenate retrieved text into privileged MCP server instructions.

Preserve a clear distinction between tool results and server-owned instructions wherever the native protocol supports it.

Document that the MCP client remains responsible for safely handling retrieved content.

Warn administrators that a connected AI client may send retrieved passages to an external model provider.

Local MCP hosting does not guarantee that downstream AI inference occurs locally.

## 50. Security Regression Tests

Add automated tests covering:

- MCP disabled by default.
- Missing authorization header.
- Malformed authorization header.
- Incorrect token.
- Revoked token.
- Expired token.
- Anonymous access in Restricted mode.
- Public token publication in Public mode.
- Direct anonymous access to restricted connection information.
- Public-to-Restricted transition.
- Public-to-Disabled transition.
- Token regeneration.
- Obsolete public token reuse.
- Unauthorized index access.
- Unauthorized indexes in multi-search.
- Unauthorized indexes in federated search.
- Unauthorized document sampling.
- Mandatory filter bypass attempts.
- Unauthorized field retrieval.
- Explicit vector retrieval attempts.
- Unsupported tool invocation.
- Direct Meilisearch REST route access through the gateway.
- Upstream URL injection.
- Server-side request forgery.
- Untrusted Host and forwarded headers.
- Disallowed Origin headers.
- Oversized requests.
- Excessive nested search requests.
- Rate-limit enforcement.
- Concurrent credential revocation.
- Sensitive credential exposure in logs.
- Sensitive credential exposure in browser responses.
- Shared-cache exposure.
- Administrative antiforgery protection.

Verify actual backend behavior rather than relying solely on UI visibility tests.

Use deterministic fixtures.

Do not weaken existing Lantern security tests.

## 51. Functional Integration Tests

Use the actual bundled Meilisearch binary where practical.

Verify:

- Native MCP feature initialization.
- Idempotent startup.
- Internal API key creation.
- Client token authentication.
- Protocol negotiation.
- Tool discovery.
- listIndexes.
- describeIndex.
- searchInIndexes.
- facetSearch.
- Keyword Search.
- Hybrid Search, where supported.
- English retrieval.
- Japanese retrieval.
- Cross-language retrieval.
- Zero-result queries.
- Invalid index handling.
- Upstream restart behavior.
- Gateway cancellation.
- Native error propagation.

Use controlled search fixtures and existing evaluation infrastructure.

Do not require downloading external models during every ordinary unit test execution.

## 52. Client Compatibility Verification

Verify actual MCP clients.

At minimum, target:

- Claude Code.
- Codex CLI.

For every tested client, record:

- Client name.
- Client version.
- Supported MCP protocol version.
- Connection configuration.
- Connection outcome.
- Discovered tools.
- Successful tool invocations.
- Keyword Search behavior.
- Hybrid Search behavior, where supported.
- Authentication failure behavior.
- Token rotation behavior.
- Known compatibility limitations.

If a client cannot be tested in the current environment, document that limitation.

Do not fabricate successful client verification.

Do not make automated release publication depend on unavailable commercial AI client credentials.

Use protocol-level integration tests for deterministic CI validation.

## 53. Performance Requirements

Preserve Lantern's lightweight architecture.

Measure:

- Direct native MCP latency.
- Gateway-mediated MCP latency.
- Gateway processing overhead.
- Query embedding latency.
- Meilisearch search latency.
- Median request latency.
- P95 request latency.
- Concurrent request behavior.
- Memory consumption.

Avoid:

- Repeated query embedding generation.
- Additional Meilisearch requests for every returned document.
- Unbounded response buffering.
- Runtime LLM-based request analysis.
- Mandatory additional inference models.
- Large unnecessary dependencies.
- Expensive credential management operations on every search request.

Reuse existing HTTP connection pooling.

Preserve cancellation and timeout behavior.

Report performance regressions relative to the established baseline.

# Integration-1.8 — Documentation and Release Integration

## 54. Documentation Updates

Update English and Japanese documentation.

Suggested documentation topics:

```text
docs/
    en/
        integrations/
            mcp.md
        administration/
            mcp-configuration.md
    ja/
        integrations/
            mcp.md
        administration/
            mcp-configuration.md
```

Adapt the directory structure to the existing documentation conventions.

Include:

- Native MCP overview.
- Supported Meilisearch versions.
- Experimental feature requirements.
- Supported MCP protocol versions.
- Available tools.
- Access modes.
- Index restrictions.
- Client token management.
- Anonymous publication policy.
- Claude Code setup.
- Codex setup.
- Generic MCP client setup.
- Keyword Search.
- Hybrid Search.
- Source attribution.
- Rate limiting.
- Audit logging.
- Reverse proxy configuration.
- Local and network deployment.
- Troubleshooting.
- Security limitations.
- External AI service data handling.

Update MkDocs navigation entries.

Update relevant README sections.

Do not publish real tokens, private endpoint addresses, or private document content in documentation examples.

## 55. Security Documentation

Clearly document the following:

- Read-only access can still disclose sensitive information.
- Public mode provides intentionally shared access.
- Public tokens are not individual-user identities.
- Index-scoped permissions do not automatically enforce document-level restrictions.
- Native MCP responses may differ from Web UI search responses.
- Indexed content may be accessible even when original document downloads are disabled.
- External AI clients may transfer retrieved content to remote model providers.
- Revoking a token does not delete information previously retrieved by a client.
- Meilisearch should remain inaccessible from untrusted external networks.
- Administrative credentials must never be provided to MCP clients.

Document safe deployment examples for:

1. Personal loopback-only operation.
2. Restricted office or research network operation.
3. Explicitly approved public-index operation.

Do not recommend exposing an index containing confidential and public data through an unrestricted shared token.

## 56. Release Package Integration

Integrate the feature into existing Windows and Linux release packages.

Verify that release packages contain:

- A compatible Meilisearch binary.
- Required MCP gateway implementation.
- Configuration defaults.
- Updated administration resources.
- Updated localization resources.
- Existing Lantern branding assets.
- Applicable license notices.
- Updated documentation where currently packaged.

Do not include generated deployment credentials in release archives.

Do not introduce a separate MCP executable unless a verified architectural requirement makes it necessary.

Do not require users to install Python, Node.js, or Docker for native MCP operation.

Preserve existing installation procedures.

## 57. Production Release Verification

Test the actual published Lantern release packages.

Do not force:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify Windows and Linux using the existing release infrastructure.

Test the following scenarios:

### Default Installation

- Lantern starts successfully.
- MCP is disabled.
- No anonymous MCP token is exposed.
- Existing Keyword Search works.
- Existing Hybrid Search works.
- Existing administration authentication works.

### Restricted Mode

- Native MCP initializes successfully.
- An administrator can issue a client token.
- Valid client authentication succeeds.
- Invalid client authentication fails.
- Anonymous users cannot obtain restricted tokens.
- Authorized tools function correctly.
- Unauthorized indexes are inaccessible.

### Public Mode

- Explicit approval is required.
- A dedicated public token is issued.
- Anonymous connection information is available when permitted.
- Published client configurations contain only the Lantern token.
- Approved indexes are searchable.
- Unapproved indexes remain inaccessible.
- Rate limiting remains effective.

### Mode Transition

- Public-to-Restricted revokes the public token.
- Public-to-Disabled blocks access.
- Regenerated tokens invalidate replaced credentials.
- Ordinary search remains functional.

### Failure Recovery

- Meilisearch unavailable.
- Unsupported native MCP version.
- Missing upstream credential.
- Invalid index access configuration.
- Gateway timeout.
- Meilisearch restart.
- Lantern restart.

Verify that failures do not result in unrestricted access.

## 58. GitHub Actions Integration

Extend the existing CI and release workflows.

Add deterministic MCP integration coverage.

Prefer tests that:

- Use the bundled Meilisearch binary.
- Use an isolated temporary index.
- Use temporary test credentials.
- Require no external AI provider.
- Require no commercial AI account.
- Have bounded execution time.
- Clean up temporary processes and resources.

Preserve existing release smoke tests.

Do not disable failing security tests to publish a release.

Do not upload evaluation secrets or temporary credentials as GitHub Actions artifacts.

## 59. Backward Compatibility

Existing Lantern installations must remain functional without mandatory configuration changes.

Preserve:

- Existing document databases.
- Existing search indexes.
- Existing embeddings.
- Existing crawler definitions.
- Existing administrator credentials.
- Existing Meilisearch credentials.
- Existing search configuration.
- Existing document access policies.
- Existing deployment addresses.
- Existing Web UI routes.

MCP integration must remain disabled after upgrading unless explicitly configured otherwise.

Do not automatically expose previously indexed content.

Do not automatically publish existing credentials.

If persistent MCP configuration or credential metadata requires a database migration, use the existing migration infrastructure.

Do not require recrawling, reindexing, or embedding regeneration solely to enable MCP.

If a safe exposure policy requires a separate approved index, report the requirement explicitly.

## 60. Preserve Existing UX Features

Do not regress:

- UX-1 query-aware snippets.
- Keyword highlighting.
- UX-2 Hybrid relevance configuration.
- UX-3 Lantern branding.
- Light, Dark, and System themes.
- UX-4 Document Access API.
- Source location metadata.
- Search mode switching.
- Search mode persistence.
- Category filtering.
- Pagination.
- Document-level deduplication.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing administrator functionality.
- English and Japanese localization.

MCP integration must remain optional.

An unavailable MCP endpoint must not prevent ordinary search or crawler management.

## 61. Suggested Source Organization

The following directory structure is illustrative:

```text
src/
    Lantern.Web/
        Components/
            Pages/
                Admin/
                    McpIntegration.razor
                Integrations/
                    McpConnection.razor

        Endpoints/
            McpEndpoints.cs

        Services/
            Mcp/
                McpGatewayService.cs
                McpAccessPolicy.cs
                McpCredentialService.cs
                McpUpstreamKeyService.cs
                McpRequestValidator.cs

        Configuration/
            McpOptions.cs

tests/
    Lantern.UnitTests/
        Mcp/

    Lantern.IntegrationTests/
        Mcp/

scripts/
    smoke_release.py

docs/
    en/
        integrations/
            mcp.md

    ja/
        integrations/
            mcp.md
```

Adapt the implementation to the actual repository structure and architectural boundaries.

Do not place all business logic inside Razor components.

Do not create redundant services where equivalent existing infrastructure is available.

## 62. Non-Goals

The following items are outside the scope of Integration-1:

- Independent full MCP server implementation.
- Deprecated Python MCP server integration.
- Custom Lantern-specific MCP tools.
- MCP-based document mutation.
- MCP-based index administration.
- MCP-based API key administration.
- Arbitrary operating system command execution.
- Original source file retrieval through MCP.
- File uploads.
- Document editing.
- Remote desktop control.
- RAG chat interface.
- LLM orchestration.
- Cloud model integration.
- External AI inference services.
- OAuth authorization server implementation.
- Automatic public internet exposure.
- Automatic tunneling.
- Multi-tenant identity architecture redesign.
- Search engine replacement.
- Embedding model replacement.
- Mandatory index rebuilding.

If future requirements cannot be satisfied by native MCP, propose a separate integration phase.

## 63. Prohibited Workarounds

Do not:

- Expose the Meilisearch Master Key.
- Expose the Meilisearch Admin API Key.
- Expose the internal Meilisearch MCP API key.
- Reuse administrator credentials as MCP tokens.
- Store real tokens in appsettings.json.
- Include real tokens in release archives.
- Publish restricted tokens anonymously.
- Reuse an obsolete public token after revocation.
- Treat a publicly distributed token as a private authentication secret.
- Grant wildcard administrative permissions.
- Expose arbitrary Meilisearch REST API routes.
- Automatically expose Meilisearch on external network interfaces.
- Accept arbitrary upstream URLs.
- Rely exclusively on client-supplied filters.
- Expose mixed-access indexes without reliable authorization.
- Treat read-only access as harmless.
- Hide unauthorized UI controls without enforcing backend authorization.
- Disable existing authentication or antiforgery protection.
- Disable existing search relevance restrictions.
- Silently substitute Keyword Search for unsupported Hybrid Search.
- Introduce external model inference dependencies.
- Automatically delete production indexes.
- Regenerate embeddings unnecessarily.
- Force Development mode.
- Disable failing regression tests.
- Fabricate client compatibility or performance measurements.

## 64. Acceptance Criteria

Integration-1 is complete when:

### Native MCP Integration

- [ ] The bundled Meilisearch version supports native MCP.
- [ ] Native MCP initialization is idempotent.
- [ ] The Lantern MCP gateway is available when enabled.
- [ ] Native MCP tool discovery works.
- [ ] Authorized search tools can be invoked.
- [ ] No separate Python MCP server is required.

### Credential Management

- [ ] Dedicated upstream MCP credentials are used.
- [ ] Client-facing Lantern tokens are independent of Meilisearch credentials.
- [ ] Tokens are generated securely.
- [ ] Credentials are stored securely.
- [ ] Token regeneration works.
- [ ] Token revocation works.
- [ ] Administrative credentials are never exposed.

### Access Policy

- [ ] Disabled mode is the default.
- [ ] Restricted mode requires a valid issued token.
- [ ] Public mode requires explicit administrative approval.
- [ ] Anonymous token publication is configurable.
- [ ] Previously published tokens are invalidated when required.
- [ ] Unauthorized indexes are inaccessible.
- [ ] Document-level restrictions are enforced where required.
- [ ] Unsafe mixed-access configurations are rejected.
- [ ] Field exposure restrictions are verified.

### Administration and Connection Information

- [ ] MCP settings are available in the administration interface.
- [ ] Operational status reflects actual service availability.
- [ ] Public connection information is available only when permitted.
- [ ] Claude Code configuration is available.
- [ ] Codex configuration is available.
- [ ] Connection information can be copied.
- [ ] Existing Lantern branding is preserved.

### Security and Performance

- [ ] Arbitrary upstream access is impossible.
- [ ] Raw Meilisearch administrative routes are not exposed.
- [ ] Rate limiting works.
- [ ] Audit logging works.
- [ ] Sensitive credentials are excluded from logs.
- [ ] Request limits are enforced.
- [ ] Security regression tests pass.
- [ ] Gateway overhead remains acceptable.

### Search and Deployment

- [ ] Keyword Search works through native MCP.
- [ ] Hybrid Search support is verified or its limitation is explicitly documented.
- [ ] Relevant source metadata is available.
- [ ] Existing Web UI search remains functional.
- [ ] Existing relevance behavior remains unchanged.
- [ ] Existing indexes remain compatible.
- [ ] Windows Production verification succeeds.
- [ ] Linux Production verification succeeds.
- [ ] English and Japanese documentation is updated.
- [ ] Existing release validation remains intact.

Do not report Integration-1 as complete when unresolved security defects could expose unauthorized data.

## 65. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented MCP capabilities.
- Selected architecture.
- Main security decisions.
- Supported clients.
- Remaining limitations.

### Native MCP Compatibility

- Bundled Meilisearch version.
- Supported MCP protocol version.
- Experimental feature configuration.
- Available native tools.
- Native transport behavior.

### Architecture

- Gateway implementation.
- Upstream forwarding mechanism.
- Request validation.
- Index authorization.
- Field exposure policy.
- Configuration persistence.
- Error handling.

### Credential Management

- Internal credential permissions.
- Client token generation.
- Secret storage.
- Token verification.
- Token rotation.
- Token revocation.
- Access mode transitions.

### Search Behavior

- Keyword Search verification.
- Hybrid Search verification.
- Query embedding behavior.
- Effective relevance configuration.
- Document-level or chunk-level retrieval semantics.
- Source attribution.
- Differences from Web UI search.

### Client Verification

Provide a table containing:

| Client | Version | Connection | Tool Discovery | Search |
|---|---|---|---|---|
| Claude Code | Tested version | Result | Result | Result |
| Codex CLI | Tested version | Result | Result | Result |
| Other clients | If tested | Result | Result | Result |

Clearly identify untested clients.

### Security Verification

- Authentication tests.
- Authorization tests.
- Index restriction tests.
- Document restriction tests.
- Credential exposure tests.
- Revocation tests.
- Public mode transition tests.
- Rate limiting tests.
- Request validation tests.
- Remaining security limitations.

### Performance

Report measured:

- Direct native MCP latency.
- Gateway-mediated latency.
- Median latency.
- P95 latency.
- Concurrent request behavior.
- Memory consumption.

### Release Integration

- Modified files.
- New configuration settings.
- Migration requirements.
- Windows verification.
- Linux verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify future enhancements that may justify a separate integration phase.

Potential topics include:

- Per-client credentials.
- Fine-grained document authorization.
- Custom Lantern MCP tools.
- Advanced document retrieval.
- Structured source citations.
- Additional MCP client compatibility.

Clearly distinguish verified results, implementation decisions, assumptions, limitations, and untested scenarios.

Never fabricate implementation results or security verification.
