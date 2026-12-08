# Integration-1 Verification and Corrective Implementation
## Native MCP Integration — API Key Availability and User Onboarding

### 1. Background

Manual verification of the previously implemented Integration-1 (Native MCP Integration) has revealed critical usability defects.

Observed behavior:

- In Public mode, anonymous users have no way to obtain the MCP API key.
- In Restrict mode, the MCP API key is not displayed anywhere accessible to authorized users.
- Users cannot independently obtain the information required to configure an MCP client.

Although the MCP endpoint may already be implemented, the integration is not operationally complete.

A user must be able to discover the MCP endpoint, obtain authorized credentials, configure an MCP client, and successfully connect without inspecting server-side configuration files.

Audit and correct the existing Integration-1 implementation.

### 2. Objectives

- Complete the MCP user onboarding workflow.
- Provide authorized access to MCP credentials.
- Correct Public and Restrict mode behavior.
- Implement explicit administrator control over anonymous credential disclosure.
- Provide usable MCP client configuration instructions.
- Verify API key lifecycle management.
- Preserve the existing security architecture.
- Add automated end-to-end regression tests.

### 3. Audit the Existing Implementation

Locate the original Integration-1 requirements.

Inspect:

- MCP endpoint implementation
- Meilisearch Native MCP integration
- Lantern MCP proxy
- Authentication and authorization policies
- Access mode configuration
- Anonymous API key disclosure settings
- API key generation
- API key storage
- API key retrieval
- API key rotation and revocation
- Administration UI
- Public search UI
- Initialization scripts
- Configuration files
- Existing tests
- English and Japanese documentation

Classify each original requirement as:

- Implemented and verified
- Implemented but ineffective
- Partially implemented
- Not implemented
- Not applicable

Identify whether the API key is generated but inaccessible, never generated, incorrectly protected, or missing from the presentation layer.

Do not assume that Integration-1 is complete merely because an MCP endpoint exists.

### 4. Preserve the Existing Architecture

Retain the existing architecture:

MCP Client → Lantern /mcp → Meilisearch Native MCP

Lantern must remain the externally accessible application endpoint.

Meilisearch must remain an internal service.

Maintain strict separation between:

- Lantern MCP bearer tokens
- Meilisearch Master Key
- Meilisearch Admin API Key
- Meilisearch Search API Key
- Application administrator credentials
- Data protection keys

Never disclose internal Meilisearch credentials to MCP clients.

Do not use an administrator credential as an MCP bearer token.

Do not introduce direct file-system access, unrestricted index access, administrative MCP operations, or unrelated custom MCP tools.

### 5. Define and Enforce Access Modes

Preserve the existing access mode names and serialized configuration values.

The intended behavior must be equivalent to the following.

#### Disabled

- MCP requests are rejected.
- Anonymous credential disclosure is disabled.
- Existing MCP tokens cannot access the service.
- Public MCP connection instructions are hidden or clearly marked unavailable.
- Administrators can inspect the configuration.

#### Restrict / Restricted

- Anonymous users cannot retrieve MCP API keys.
- Authorized users can access the MCP connection page.
- Authorized users can obtain the credentials assigned to their access scope.
- Administrators can manage MCP credentials.
- Valid, authorized MCP credentials are required for MCP requests.
- Authentication alone must not grant unauthorized index access.

Do not require users to possess administrator privileges merely to use MCP search if the existing authorization policy permits ordinary users.

#### Public

- Anonymous users can discover the MCP connection page.
- Anonymous users can obtain a dedicated public MCP token only when anonymous credential disclosure is explicitly enabled.
- Public MCP tokens must provide strictly limited search-related access.
- Public mode must not expose administrative credentials.

Public mode and anonymous credential disclosure must remain independently configurable.

Do not automatically enable anonymous key disclosure merely because Public mode is selected.

Preserve Disabled as the secure default unless an existing approved configuration explicitly specifies otherwise.

### 6. Implement the Public MCP Connection Page

Add a discoverable MCP connection entry to the public search interface.

Suggested navigation labels:

- MCP Integration
- Connect to MCP

Use the existing navigation and shared UX-3 design system.

The connection page must display, subject to authorization:

- MCP service availability
- Current access mode
- MCP endpoint URL
- Supported transport
- Authentication requirements
- Authorized MCP API key or bearer token
- Key expiration information, when applicable
- Available search capabilities
- Client configuration instructions

Provide the following controls:

- Copy endpoint URL
- Reveal or hide API key
- Copy API key
- Copy client configuration

Mask credentials by default.

Do not embed credentials in the initial HTML response when the requester is not authorized to retrieve them.

Key visibility controls are presentation features, not authorization mechanisms.

Enforce authorization on the server for every credential retrieval request.

### 7. Implement Anonymous API Key Retrieval

When Public mode is active and anonymous key disclosure is explicitly enabled, anonymous users must be able to retrieve the dedicated public MCP token without administrator intervention.

Requirements:

- Provide an authorized credential retrieval mechanism.
- Use a token dedicated to public MCP access.
- Clearly explain that the token provides limited search access.
- Never expose internal Meilisearch credentials.
- Apply rate limits to credential retrieval and MCP requests.
- Audit credential retrieval events without recording token values.
- Prevent unintended HTTP caching of credential responses.
- Use appropriate HTTPS deployment guidance.

Treat any anonymously distributed token as public information.

Do not rely on the secrecy of a public token for access control.

When anonymous key disclosure is disabled, the anonymous retrieval endpoint must reject requests even if the MCP access mode is Public.

### 8. Implement Restricted API Key Retrieval

In Restrict mode, authorized users must have a usable credential retrieval workflow.

Verify the current authentication and authorization model.

Implement an appropriate authorized access mechanism using the existing identity infrastructure.

Requirements:

- Anonymous requests are rejected.
- Authenticated but unauthorized users are rejected.
- Authorized users can obtain usable MCP credentials.
- Administrative credentials are never disclosed.
- Credential scope is consistent with the user's permitted access.
- Administrators can inspect and manage the applicable credentials.

Do not introduce an unrelated identity provider or user management system solely to resolve this defect.

If the current identity model does not support ordinary authenticated users, provide a secure administrator-mediated credential provisioning workflow.

Document the limitation explicitly.

### 9. Correct the Administration MCP Integration Page

The existing administration MCP Integration page must provide complete operational controls.

Display:

- Service status
- Access mode
- Anonymous key disclosure setting
- MCP endpoint
- Credential status
- Credential expiration, when applicable
- Allowed indexes
- Allowed operations
- Rate limiting configuration

Provide appropriate operations:

- Generate API key
- Reveal or retrieve authorized API key
- Copy API key
- Rotate API key
- Revoke API key
- Test MCP connection

Reuse existing credential management services.

Do not implement a separate, inconsistent credential store for the administration UI.

If a credential is stored only as a non-recoverable hash, do not attempt to recover the original token.

Instead, implement secure issuance and one-time display, or an explicitly designed recoverable shared-token mechanism where required for Public mode.

Explain the applicable credential lifecycle in the UI.

### 10. Verify API Key Lifecycle

Verify the complete lifecycle:

1. Initial provisioning
2. Secure storage
3. Authorized retrieval or issuance
4. MCP authentication
5. Expiration
6. Rotation
7. Revocation
8. Access mode transition

Lantern-issued MCP tokens must remain independent from Meilisearch API keys.

Where Meilisearch API keys are required internally, continue using the existing Meilisearch Keys API provisioning mechanism.

Do not replace Meilisearch-managed keys with arbitrary locally generated values.

Use cryptographically secure generation for Lantern-issued bearer tokens.

Preserve existing Windows and Linux secret protection mechanisms.

Never write plaintext credentials to logs, exception messages, diagnostic output, or source-controlled configuration files.

Verify that credentials remain operational after an application restart.

### 11. Enforce Access Mode Transitions

Access mode changes must affect both credential disclosure and MCP authorization.

Verify the following transitions:

- Disabled → Public
- Disabled → Restrict
- Public → Restrict
- Public → Disabled
- Restrict → Public
- Restrict → Disabled

When switching from Public to Restrict, previously distributed public tokens must no longer authorize MCP requests.

When switching to Disabled, all MCP requests must be rejected regardless of previously issued credentials.

Disabling anonymous key disclosure must immediately prevent further anonymous retrieval.

Clearly define whether previously issued public credentials remain usable when only anonymous disclosure is disabled.

Provide an explicit revocation operation.

Do not merely hide the API key in the UI while leaving unauthorized access operational.

Mode changes and credential revocations must take effect consistently across the running application.

### 12. Provide MCP Client Configuration

Provide connection instructions for:

- Claude Code
- Codex
- Generic MCP clients

Include:

- MCP endpoint URL
- Transport type
- Authentication method
- Required authorization header
- Client configuration examples
- Secure credential storage guidance
- Connection verification procedure
- Troubleshooting instructions

Verify the configuration syntax against the supported client versions and the actual MCP transport implementation.

Prefer environment variable references or supported credential storage mechanisms where appropriate.

Do not unnecessarily embed real API keys in generated configuration snippets.

Generate endpoint URLs from trusted application configuration.

Support reverse proxy deployments and application path prefixes.

Do not construct security-sensitive connection URLs from untrusted request headers.

Do not hardcode localhost as the client-facing MCP endpoint.

### 13. Verify MCP Permissions

Ensure that MCP access is restricted to explicitly approved search capabilities.

Verify that MCP clients cannot:

- Modify indexes
- Delete documents
- Change Meilisearch settings
- Create administrative API keys
- Access unauthorized indexes
- Read arbitrary local files
- Execute administrative operations
- Bypass Lantern authorization

Apply restrictions to the actual MCP request execution path.

Filtering the advertised tool list alone is insufficient.

Verify that a client cannot invoke prohibited operations by manually constructing MCP requests.

Apply the existing index and tool allowlists consistently.

### 14. Configuration Completeness

Ensure that all supported Native MCP Integration configuration options are represented in appsettings.example.json.

Include applicable configuration for:

- Access mode
- Anonymous credential disclosure
- Public endpoint URL
- Token expiration
- Index restrictions
- Allowed operations
- Rate limiting
- Audit logging

These categories are an audit checklist, not instructions to introduce unsupported configuration keys.

Do not include actual API keys or credentials in the example configuration.

Coordinate this work with the configuration completeness verification task.

Verify configuration binding and runtime behavior.

### 15. Automated Authorization Tests

Implement deterministic tests covering the following scenarios.

| Scenario | Expected result |
|---|---|
| Disabled mode with valid token | MCP access denied |
| Public mode with anonymous disclosure enabled | Anonymous token retrieval allowed |
| Public mode with anonymous disclosure disabled | Anonymous token retrieval denied |
| Restrict mode with anonymous requester | Credential retrieval denied |
| Restrict mode with unauthorized user | Credential retrieval denied |
| Restrict mode with authorized user | Credential retrieval or provisioning succeeds |
| Valid authorized MCP token | Permitted search succeeds |
| Missing MCP token | Access denied where authentication is required |
| Invalid MCP token | Access denied |
| Expired MCP token | Access denied |
| Revoked MCP token | Access denied |
| Rotated old token | Access denied |
| Public token after transition to Restrict | Access denied |
| MCP request targeting unauthorized index | Access denied |
| MCP administrative operation | Access denied |
| Rate limit exceeded | Request throttled |

Verify both UI behavior and direct HTTP requests.

Authorization tests must not rely solely on hidden navigation items or disabled buttons.

### 16. End-to-End Browser Tests

Use the existing browser testing framework.

Verify the complete anonymous onboarding workflow:

1. Configure Public mode.
2. Enable anonymous credential disclosure.
3. Open a new unauthenticated browser session.
4. Navigate to the public search page.
5. Discover the MCP connection page.
6. Retrieve the public MCP token.
7. Copy the endpoint.
8. Copy the token or client configuration.
9. Establish an MCP connection.
10. Execute an authorized search.

Verify the restricted onboarding workflow:

1. Configure Restrict mode.
2. Open an unauthenticated browser session.
3. Confirm that credential retrieval is denied.
4. Authenticate or use the supported provisioning workflow.
5. Obtain authorized MCP credentials.
6. Establish an MCP connection.
7. Execute an authorized search.

Also verify:

- API key masking
- Reveal and hide behavior
- Clipboard operations
- Key rotation
- Key revocation
- Access mode transitions
- Application restart behavior
- Light and Dark theme consistency
- Absence of sensitive credentials in unauthorized responses

Use deterministic test credentials.

Do not commit real credentials to browser test fixtures or screenshots.

### 17. Integration Verification

Test the actual Native MCP request path using a compatible MCP client or protocol test client.

Verify:

- MCP initialization
- Transport negotiation
- Tool discovery
- Authorized search execution
- Unauthorized operation rejection
- Credential expiration
- Credential revocation
- Access mode transitions

Where practical, perform smoke tests using Claude Code and Codex.

Distinguish automated protocol-level verification from manually verified client compatibility.

Do not claim compatibility with a client that has not been tested.

### 18. Documentation

Update both English and Japanese documentation.

Document:

- How to enable Native MCP Integration
- Public and Restrict mode behavior
- Anonymous API key disclosure
- How users obtain MCP credentials
- How administrators generate, rotate, and revoke credentials
- How to connect Claude Code
- How to connect Codex
- Generic MCP client configuration
- Index and operation restrictions
- Reverse proxy configuration
- HTTPS requirements
- Security implications of public tokens
- Troubleshooting

Include the complete onboarding workflow in the relevant Quick Start documentation.

Users must not need to inspect source code or server-side secret files to configure an MCP client.

### 19. Scope Restrictions

- Preserve Meilisearch Native MCP integration.
- Preserve Lantern as the externally accessible MCP gateway.
- Do not expose Meilisearch directly.
- Do not expose administrative or internal service credentials.
- Do not introduce RAG or unrelated MCP functionality.
- Do not introduce an unnecessary authentication framework.
- Do not weaken existing access control to simplify onboarding.
- Do not implement browser-only access control.
- Do not introduce unrelated UI redesigns.
- Do not report completion based solely on compilation or endpoint availability.

### 20. Acceptance Criteria

Integration-1 must not be considered complete until:

- Anonymous users can discover MCP connection information in Public mode.
- Anonymous users can obtain the dedicated public MCP token when anonymous disclosure is enabled.
- Anonymous credential retrieval is denied when disclosure is disabled.
- Restrict mode provides a usable authorized credential retrieval or provisioning workflow.
- Administrators can manage MCP credentials.
- MCP credentials are masked by default.
- Endpoint and configuration copying work correctly.
- Credential rotation and revocation work correctly.
- Previously distributed public tokens cannot bypass Restrict mode.
- Disabled mode rejects MCP requests.
- Internal Meilisearch credentials are never exposed.
- MCP permissions remain restricted to approved capabilities.
- Authorized MCP clients can successfully execute searches.
- Configuration and documentation are complete.
- Automated authorization and end-to-end tests pass.

### 21. Required Verification Report

Provide:

1. Original Integration-1 requirement compliance matrix.
2. Root cause analysis of the missing API key access workflow.
3. Implemented access mode behavior.
4. Credential lifecycle description.
5. Public and restricted onboarding screenshots.
6. Administration MCP Integration screenshots.
7. Authorization test results.
8. MCP protocol integration test results.
9. Client compatibility verification results.
10. Configuration changes.
11. Modified files.
12. Security considerations.
13. Remaining limitations.

Completion requires evidence that an authorized user can independently obtain usable MCP connection credentials and successfully execute a search.

The existence of an MCP endpoint alone is not sufficient.
