# MCP credential state verification

## Root cause

- The Restricted status check treated the verifier file as proof that a usable credential existed. Removing the underlying token left the verifier and issuance metadata behind. The administrator page could render **Active**, the old issuance timestamp, a mask, Reveal, Copy, Regenerate, and Revoke even though it had no token to reveal.
- The administrator page fetched status and token separately and derived the status label from MCP access mode. That combined the credential lifecycle with gateway policy and allowed the two reads to disagree.
- The Public page rendered a mask and both token actions as soon as anonymous disclosure was configured. It did not check whether a Public credential existed. The fresh administrator page already omitted the mask in the normal empty-store case, but revocation deleted metadata, leaving no distinction between fresh and revoked credentials.
- Initialization did not assign an issuance timestamp. The timestamp in the reproduced failure came from metadata left behind after a successful issuance whose secret was subsequently removed.

## Corrected behavior

The credential service reads a consistent snapshot for each token type. The Restricted check requires both the secret and a matching verifier. The Public check requires a readable secret. Newly issued credentials also bind issuance metadata to the stored secret. The service distinguishes a missing secret, a decryption error, a storage error, inconsistent verification data, and incomplete issuance.

| State | Administrator display and actions | Public page when disclosure is enabled |
| --- | --- | --- |
| Not generated | Issued and Token show **Not available**. Generate is available. | Explains that a Public token has not been generated. |
| Active | Shows the stored issuance time and a masked token. Reveal, Copy, Regenerate, and Revoke are available. | Shows the masked token and its Reveal and Copy actions. |
| Revoked | Preserves the known issuance time, records the revocation time, and offers Generate. | Explains that the Public token was revoked. |
| Credential unavailable | Shows the specific storage problem, retains any known issuance time, and offers Regenerate. | Shows a generic unavailable message. |

Disabled, Restricted, and Public remain gateway settings. Administrators can manage both token types in each mode. Anonymous retrieval continues to require Public mode and explicit disclosure.

Issuance first records a pending state, then persists the credential and any verifier. Only the final metadata write records a successful issuance timestamp and makes the credential available. A failed write returns an error and the incomplete credential cannot be revealed or used for authentication. A stale Generate form cannot replace an active credential. Revocation records its timestamp before removing secret material, so failed cleanup cannot restore access.

The Administrator Reveal and Copy handlers now load from the same application-level script as the Public handlers. Their behavior is preserved and they are available when Blazor opens the page through the sidebar. Issuance redirects carry the outcome without including the token in the URL.

## Screenshots

Captured in Chromium against an isolated Windows Lantern fixture. All credentials were synthetic and the generated screenshots show only masks.

| State | Administrator | Public |
| --- | --- | --- |
| Ungenerated before | [Screenshot](mcp-state-evidence/before/admin-ungenerated.png) | [Screenshot](mcp-state-evidence/before/public-ungenerated.png) |
| Ungenerated after | [Screenshot](mcp-state-evidence/after/admin-ungenerated.png) | [Screenshot](mcp-state-evidence/after/public-ungenerated.png) |
| Generated | [Screenshot](mcp-state-evidence/after/admin-generated.png) | [Screenshot](mcp-state-evidence/after/public-generated.png) |
| Revoked | [Screenshot](mcp-state-evidence/after/admin-revoked.png) | [Screenshot](mcp-state-evidence/after/public-revoked.png) |
| Restricted verifier and metadata present, secret missing | [Before](mcp-state-evidence/before/admin-missing-restricted-secret.png) · [After](mcp-state-evidence/after/admin-missing-restricted-secret.png) | Restricted credential details are administrative. |

## Regression coverage

All 67 selected tests passed locally.

- **55 service and HTTP cases** cover both credential types, fresh and legacy storage, issuance, failed secret and metadata writes, failed revocation cleanup, read and decryption errors, mismatched verification data, concurrent initial generation, state read by a new service instance, and gateway authorization.
- **Three lifecycle browser cases** exercise the real administrator forms in Public, Restricted, and Disabled mode. They check action visibility, exact persisted issuance timestamps, masked display, actual clipboard contents, revocation and loss of authentication, recovery after a missing secret, and the failed-generation banner. The Public-mode case also verifies administrator Reveal and Copy after opening MCP Integration through the sidebar.
- **Nine existing MCP UI browser cases** cover anonymous Reveal and Copy, clipboard contents before and after Reveal, the manual-copy fallback, enhanced navigation, the credential response contract, and both administrator token widgets. The existing Windows CI job also runs the new lifecycle browser tests.

## Modified files

- State and storage rules in [IMcpTokenService.cs](../../src/Lantern.Core/Mcp/IMcpTokenService.cs) and [McpTokenService.cs](../../src/Lantern.Infrastructure/Mcp/McpTokenService.cs).
- Form handling in [AdministrationEndpoints.cs](../../src/Lantern.Web/Administration/AdministrationEndpoints.cs) and presentation in [McpIntegration.razor](../../src/Lantern.Web/Components/Pages/Admin/McpIntegration.razor), [McpIntegration.razor.css](../../src/Lantern.Web/Components/Pages/Admin/McpIntegration.razor.css), [McpCredentialPanel.razor](../../src/Lantern.Web/Components/Pages/Admin/McpCredentialPanel.razor), [McpCredentialPanel.razor.css](../../src/Lantern.Web/Components/Pages/Admin/McpCredentialPanel.razor.css), [McpConnection.razor](../../src/Lantern.Web/Components/Pages/McpConnection.razor), and [mcp-token.js](../../src/Lantern.Web/wwwroot/js/mcp-token.js).
- Verification in [McpCredentialStateTests.cs](../../tests/Lantern.IntegrationTests/McpCredentialStateTests.cs), [McpCredentialBrowserTests.cs](../../tests/Lantern.IntegrationTests/McpCredentialBrowserTests.cs), and the [CI workflow](../../.github/workflows/ci.yml).

## Remaining limits

Lantern has no credential expiration policy. Older valid credentials with missing metadata remain available and show an unknown issuance time. Revocations performed by older builds that deleted all records have no recoverable history. An interrupted rotation remains unavailable until an administrator regenerates it. Page controls reflect the state when rendered, and any later authentication attempt uses the current persisted state. Browser results are from local Windows Chromium. The new hosted CI step awaits its first run.
