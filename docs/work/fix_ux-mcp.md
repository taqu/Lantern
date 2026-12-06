# Integration-1 — Corrective Implementation 05
## MCP Credential State and UI Consistency

### 1. Reported Defect

The MCP credential management UI displays the following information even when the actual API key has not been generated:

- Status: Active
- Issued: A populated issuance timestamp
- Token: Masked characters
- Reveal button
- Copy button
- Regenerate token button
- Revoke token button

This is incorrect and misleading.

The UI must accurately represent the actual credential lifecycle and availability.

### 2. Objectives

- Correct credential state detection.
- Ensure that displayed metadata corresponds to the actual credential.
- Enable credential operations only when applicable.
- Preserve the recently corrected Public and Administrator Reveal and Copy functionality.
- Prevent inconsistent credential states through regression tests.

### 3. Investigate the Root Cause

Inspect the existing implementation responsible for:

- Credential generation.
- Credential metadata persistence.
- Secret storage.
- Credential availability detection.
- Credential status calculation.
- Issuance timestamp initialization.
- Administrator page rendering.
- Public MCP page rendering.
- Button availability.

Determine why the application reports an active credential when the actual credential does not exist.

In particular, investigate whether:

- Credential metadata is initialized before credential generation.
- An issuance timestamp is assigned during application initialization.
- Credential status defaults to Active.
- The UI assumes that a credential exists.
- Masked characters are rendered unconditionally.
- Credential metadata and secret storage are inconsistent.
- MCP access mode is incorrectly used to determine credential status.

Identify the actual root cause before modifying the implementation.

### 4. Separate Credential State from MCP Access Mode

MCP access mode and credential lifecycle must remain independent.

MCP access modes:

- Disabled
- Public
- Restricted

Credential lifecycle states:

- Not Generated
- Active
- Revoked
- Expired, if expiration is supported

Credential availability errors must be represented separately from normal lifecycle states.

Reuse the existing domain model where possible.

Do not introduce redundant state properties unnecessarily.

The selected MCP access mode must not imply that a credential exists.

An existing credential may remain administratively accessible even when it is not currently accepted by the MCP endpoint.

### 5. Correct UI Behavior

#### Not Generated

When a credential has never been generated:

- Status: Not generated.
- Issued: Not available.
- Token: Not available.
- Reveal: Disabled or hidden.
- Copy: Disabled or hidden.
- Generate token: Enabled.
- Regenerate token: Not displayed.
- Revoke token: Disabled or hidden.

Do not display masked characters for a nonexistent credential.

Do not display a fabricated issuance timestamp.

#### Active

When a valid, retrievable credential exists:

- Status: Active.
- Issued: Actual issuance timestamp.
- Token: Masked by default.
- Reveal: Enabled for authorized users.
- Copy: Enabled for authorized users.
- Regenerate token: Enabled for administrators.
- Revoke token: Enabled for administrators.

Preserve the existing working Reveal and Copy implementations.

Copy must continue to work independently of Reveal.

#### Revoked

When a credential has been revoked:

- Status: Revoked.
- Issued: Historical issuance timestamp, if retained.
- Revoked: Actual revocation timestamp, if supported.
- Token: Not available.
- Reveal: Disabled or hidden.
- Copy: Disabled or hidden.
- Generate token: Enabled for administrators.
- Revoke token: Disabled or hidden.

Revoked credentials must not remain usable for MCP authentication.

#### Expired

If credential expiration is supported:

- Status: Expired.
- Issued: Actual issuance timestamp.
- Expires: Actual expiration timestamp.
- Reveal and Copy: Disabled or hidden.
- Generate or regenerate token: Enabled for administrators.

Do not display an expired credential as Active.

#### Credential Unavailable

When metadata indicates that a credential exists but the underlying secret is missing or cannot be retrieved:

- Display an explicit credential availability error.
- Do not display Active as though the credential were usable.
- Do not display a fabricated masked token.
- Disable Reveal and Copy.
- Provide an appropriate administrator recovery or regeneration operation.
- Preserve useful diagnostic metadata.

Distinguish missing secrets from decryption failures, storage failures, and credentials that have never been generated.

Do not silently regenerate credentials to conceal storage inconsistencies.

### 6. Correct Credential Metadata

Ensure that credential metadata accurately reflects successful credential operations.

- Set the issuance timestamp only after successful credential generation and persistence.
- Do not assign issuance timestamps merely because a credential record is initialized.
- Do not mark a credential Active before it has been successfully stored.
- Do not report successful generation if secret persistence fails.
- Ensure that regeneration updates the relevant metadata.
- Ensure that revocation updates the credential state.
- Preserve consistency across application restarts.

If existing persisted metadata is inconsistent with secret storage, report the inconsistency explicitly.

Use the existing secret management architecture.

### 7. Administrator Page Requirements

Apply the corrected behavior independently to both:

- Public API Key
- Restricted API Key

Administrator credential management must remain independent of the selected MCP access mode.

The current working Administrator Reveal and Copy behavior must not regress.

Existing, valid credentials must remain retrievable by authorized administrators regardless of the current MCP access mode.

### 8. Public Page Requirements

When anonymous credential disclosure is permitted:

- Display Reveal and Copy only as available operations when a valid Public credential exists.
- Display a meaningful unavailable state when no Public credential exists.
- Do not present a nonexistent credential as masked.
- Do not expose administrative credential generation controls to anonymous users.
- Preserve the working anonymous Reveal and Copy behavior.

Do not weaken existing authorization policies.

### 9. Automated Regression Tests

Add deterministic tests for:

| Credential condition | Expected state |
|---|---|
| Fresh installation without a credential | Not generated |
| Successfully generated credential | Active |
| Revoked credential | Revoked |
| Expired credential, if supported | Expired |
| Active metadata with missing secret | Credential unavailable |
| Active metadata with decryption failure | Credential unavailable |
| Secret persistence failure during generation | Generation failed |
| Existing valid credential after restart | Active |

Verify the displayed issuance timestamp, masked token presentation, and availability of every credential action.

Test Public and Restricted credentials independently.

Test each supported MCP access mode.

Add browser regression tests verifying that:

- A nonexistent credential does not display masked characters.
- A nonexistent credential does not display a fabricated issuance timestamp.
- Generate token is available before initial generation.
- Reveal and Copy work after successful generation.
- Reveal and Copy become unavailable after revocation.
- Administrator operations remain independent of MCP access mode.
- Authorized anonymous Public Reveal and Copy remain functional.

Use synthetic credentials in tests.

### 10. Scope Restrictions

- Do not redesign the MCP integration.
- Do not rewrite the recently corrected Reveal and Copy implementation unnecessarily.
- Do not change the existing authorization architecture.
- Do not automatically regenerate existing credentials.
- Do not introduce unrelated UI changes.
- Do not expose internal Meilisearch credentials.
- Do not conceal credential storage errors through misleading UI states.

### 11. Acceptance Criteria

The task is complete only when:

- A nonexistent API key is never displayed as Active.
- Masked token characters are displayed only for an available credential.
- Issuance timestamps represent actual successful credential issuance.
- Generate and Regenerate operations are correctly distinguished.
- Credential operations reflect the actual credential state.
- Metadata and secret storage inconsistencies are explicitly reported.
- Public and Restricted credentials are handled independently.
- Existing Administrator Reveal and Copy functionality remains operational.
- Existing anonymous Public Reveal and Copy functionality remains operational.
- Automated regression tests pass.

### 12. Verification Report

Provide:

1. The actual root cause.
2. Corrected credential state determination.
3. Modified files.
4. Before-and-after screenshots of the ungenerated credential state.
5. Screenshots of generated and revoked credential states.
6. Regression test results.
7. Existing Reveal and Copy functionality verification.
8. Any remaining limitations.

Do not report completion based solely on compilation or changes to the displayed status label.

The displayed credential state must correspond to the actual credential availability and lifecycle.
