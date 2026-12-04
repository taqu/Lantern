# Lantern UX-8 — Desktop Helper and Native Application Integration

## 1. Objective

Extend Lantern with an optional lightweight Desktop Helper that allows users to open original source documents directly in native desktop applications.

UX-4 introduced secure browser-based document access and downloading.

UX-5 introduced integrated document previews.

UX-6 introduced structured source location metadata.

UX-7 introduced multiple matching passages within individual documents.

UX-8 must connect these capabilities to native desktop applications without requiring users to manually copy filesystem paths, navigate through directories, or locate matching source code lines.

The Desktop Helper must support Windows and Linux.

Preserve Lantern's local, lightweight, offline-capable, and on-premises architecture.

The existing browser-based search experience must remain fully functional without installing the Desktop Helper.

## 2. Motivation

Downloading a document through an HTTP endpoint creates a local copy.

For many technical workflows, users need to access the original source file instead.

Typical use cases include:

- Opening an original PowerPoint presentation.
- Opening an original Word document.
- Opening a PDF in the user's preferred PDF viewer.
- Opening a spreadsheet from a shared network directory.
- Revealing a file in Windows Explorer.
- Opening a containing directory in a Linux file manager.
- Opening an HLSL source file in Visual Studio Code.
- Navigating directly to a matching source code line.
- Opening documents from an authorized UNC network share.
- Editing an original document using an existing desktop application.

The Desktop Helper must facilitate these workflows without introducing unrestricted remote command execution or arbitrary filesystem access.

## 3. Design Principles

The implementation must follow these principles:

- Desktop integration is optional.
- The browser remains the primary Lantern interface.
- Use on-demand process activation.
- Do not require a permanently running helper process.
- Do not require a local HTTP server.
- Do not require a browser extension.
- Do not require administrative privileges during ordinary operation.
- Open files under the current desktop user's operating system identity.
- Preserve operating system filesystem permissions.
- Preserve existing Lantern document access policies.
- Treat all custom URI input as untrusted.
- Never accept arbitrary executable commands from the server or browser.
- Never accept arbitrary filesystem paths directly from custom URI parameters.
- Require explicitly trusted Lantern servers.
- Use short-lived, operation-scoped launch tickets.
- Validate resolved paths on the client.
- Require meaningful user consent before native application activation.
- Preserve existing search and preview functionality.
- Avoid unnecessary runtime dependencies.
- Support offline local-network deployments.
- Avoid index rebuilding and embedding regeneration.

## 4. Implementation Stages

Complete UX-8 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| UX-8.1 | Existing architecture investigation |
| UX-8.2 | Desktop Helper application |
| UX-8.3 | Custom URI activation |
| UX-8.4 | Secure launch ticket protocol |
| UX-8.5 | Trusted server configuration |
| UX-8.6 | Local path resolution and mapping |
| UX-8.7 | Native application and editor integration |
| UX-8.8 | Lantern Web UI integration |
| UX-8.9 | Installation and distribution |
| UX-8.10 | Security, testing, and release verification |

Reuse existing functionality wherever appropriate.

Avoid unrelated architectural refactoring.

# UX-8.1 — Existing Architecture Investigation

## 5. Inspect the Existing Implementation

Before making changes, inspect:

- Existing .NET target frameworks.
- Application project structure.
- Windows and Linux publishing configuration.
- Canonical document identity.
- Filesystem crawler configuration.
- Network-share support.
- Original source path persistence.
- Document Access API.
- Document Preview Service.
- Source Location models.
- Matching Passage models.
- Authentication and authorization.
- Crawler-level access policies.
- Secret storage architecture.
- Existing administrator configuration.
- Existing installation scripts.
- Existing GitHub Actions workflows.
- Existing release smoke tests.
- UX-3 branding assets.
- English and Japanese localization.

Determine:

1. Whether source paths represent server-local or client-accessible paths.
2. Whether indexed sources include UNC paths.
3. Whether source documents have stable canonical identifiers.
4. Whether existing policies distinguish indexed content access from original file access.
5. Whether source revisions are available.
6. Whether reliable source code line numbers are available.
7. Whether existing configuration can support Desktop Helper permissions.
8. Whether shared protocol DTOs can be reused.
9. Whether the existing installer can distribute optional client components.

Document the current architecture before selecting implementation details.

## 6. Deployment Scenarios

Support the following deployment scenarios.

### Local Desktop Installation

```text
Browser
Lantern Server
Desktop Helper
Original Documents
```

All components run on the same machine.

### Shared Windows Network

```text
Lantern Server
    |
    +-- Shared Document Repository

Client Workstation
    |
    +-- Browser
    +-- Desktop Helper
    +-- Access to Shared Repository
```

The Desktop Helper opens documents using the client's network-share permissions.

### Cross-Platform Deployment

```text
Linux Lantern Server
    |
    +-- /srv/documents

Windows Client
    |
    +-- Z:\Documents
```

Explicit path mappings may translate server-side source paths into client-accessible paths.

Do not assume that a server-local path exists on every client.

Do not assume that network-share permissions are identical across users.

Do not automatically download a document when opening the original source fails.

# UX-8.2 — Desktop Helper Application

## 7. Technology Selection

Prefer C# and .NET for the Desktop Helper.

Use a supported .NET version compatible with the existing Lantern development and publishing environment.

Suggested project name:

```text
Lantern.DesktopHelper
```

Suggested executable names:

```text
Windows:
lantern-helper.exe

Linux:
lantern-helper
```

Prefer self-contained publishing so users do not need to install a separate .NET runtime.

Evaluate single-file publishing where compatible with the selected implementation.

Do not require a full desktop application framework when a smaller implementation is sufficient.

Windows and Linux platform-specific functionality should be isolated behind clearly defined interfaces.

## 8. Process Lifecycle

The Desktop Helper must start on demand.

Conceptual lifecycle:

```text
Custom URI Activation
        |
        v
Parse Activation Request
        |
        v
Validate Trusted Server
        |
        v
Redeem Launch Ticket
        |
        v
Validate Launch Descriptor
        |
        v
Resolve and Validate Local Path
        |
        v
Obtain User Confirmation
        |
        v
Launch Native Application
        |
        v
Exit
```

Requirements:

- No permanently running background process.
- No listening TCP ports.
- No local HTTP API.
- No mandatory shared IPC service.
- No automatic execution at operating system startup.
- No unnecessary elevated privileges.
- Bounded execution time.
- Predictable process exit behavior.
- Controlled concurrent activation handling.

The Helper must not remain running after a native application has been launched unless a specific interactive workflow requires it.

Do not wait indefinitely for the launched application to exit.

## 9. Platform Abstractions

Introduce or reuse narrow platform-specific interfaces.

Potential abstractions include:

```csharp
public interface INativeApplicationLauncher
{
    Task OpenFileAsync(
        string validatedPath,
        CancellationToken cancellationToken);

    Task RevealFileAsync(
        string validatedPath,
        CancellationToken cancellationToken);

    Task OpenDirectoryAsync(
        string validatedPath,
        CancellationToken cancellationToken);
}
```

An editor integration may conceptually use:

```csharp
public interface IEditorLauncher
{
    Task OpenSourceAsync(
        string validatedPath,
        int? line,
        int? column,
        CancellationToken cancellationToken);
}
```

These interfaces are illustrative.

Adapt the design to actual implementation requirements.

A path passed to a launcher must already have passed the appropriate security validation.

Keep raw activation parsing separate from native application launching.

## 10. Helper Configuration Interface

Provide a minimal configuration mechanism.

Potential configuration operations:

```text
lantern-helper configure
lantern-helper status
lantern-helper version
lantern-helper register
lantern-helper unregister
```

These commands are illustrative.

Support appropriate interactive configuration for:

- Trusted Lantern servers.
- Local document roots.
- Server-to-client path mappings.
- Preferred source code editor.
- Confirmation policy.
- Diagnostic logging.

Security-sensitive trust decisions must require explicit local user interaction.

A custom URI invocation must not be able to modify Helper configuration.

Do not allow a remote server to silently add itself as a trusted server.

# UX-8.3 — Custom URI Activation

## 11. Custom URI Scheme

Register a Lantern-specific URI scheme.

Suggested scheme:

```text
lantern://
```

Initial activation format:

```text
lantern://open?version=1&server=SERVER_ID&ticket=LAUNCH_TICKET
```

The server value must identify an existing locally trusted server configuration.

It must not be interpreted as an arbitrary network URL.

The ticket identifies a short-lived server-authorized launch operation.

The actual operation, document identity, source path, and source location must be obtained from the trusted server during ticket redemption.

Do not allow the URI itself to define an executable command.

## 12. URI Activation Validation

Treat every activation URI as untrusted input.

Validate:

- URI scheme.
- Expected authority or action name.
- Protocol version.
- Trusted server identifier.
- Launch ticket format.
- Parameter count.
- Parameter length.
- Overall URI length.
- Percent encoding.
- Duplicate parameters.
- Unexpected fragments.
- Unexpected user information.
- Unexpected port or path components.

Use a strict allowlist of supported activation formats.

Reject unknown operations and unsupported protocol versions.

Do not silently accept malformed or ambiguous activation requests.

Decode percent-encoded data exactly as required by the selected URI parser.

Do not repeatedly decode arbitrary input.

## 13. Prohibited URI Formats

The following designs are prohibited:

```text
lantern://open?path=C:\Windows\System32\example.exe
```

```text
lantern://execute?command=...
```

```text
lantern://open?server=https://untrusted.example&path=...
```

```text
lantern://editor?executable=...&arguments=...
```

The URI must not directly specify:

- Arbitrary filesystem paths.
- Arbitrary executable paths.
- Arbitrary command-line arguments.
- Shell commands.
- Arbitrary server destinations.
- Administrative operations.
- Trust configuration.
- File uploads.
- File modification operations.

## 14. Windows URI Registration

Implement Windows custom URI registration using an appropriate supported mechanism.

For an unpackaged desktop application, prefer per-user registration where practical.

A conventional registry layout is:

```text
HKEY_CURRENT_USER
    Software
        Classes
            lantern
                URL Protocol
                shell
                    open
                        command
```

The registered command must invoke only the installed Lantern Desktop Helper executable.

The activation URI must be passed as a properly quoted argument.

Verify Windows command-line parsing behavior using malicious and malformed activation inputs.

Requirements:

- Register only the intended URI scheme.
- Use an absolute trusted Helper executable path.
- Do not invoke cmd.exe.
- Do not invoke PowerShell as an activation intermediary.
- Do not use shell command concatenation.
- Do not require machine-wide registration for ordinary users.
- Handle existing conflicting scheme registrations.
- Preserve the user's ability to uninstall the handler.

Do not overwrite another application's existing URI handler silently.

Verify the installed registration rather than assuming that registry writes succeeded.

## 15. Linux URI Registration

Implement Linux desktop URI activation using the appropriate desktop entry and MIME association mechanisms.

An illustrative desktop entry is:

```ini
[Desktop Entry]
Type=Application
Name=Lantern Desktop Helper
Exec=/absolute/install/path/lantern-helper %u
Icon=lantern
Terminal=false
NoDisplay=true
MimeType=x-scheme-handler/lantern;
```

Use the actual installation directory and valid Desktop Entry escaping rules.

Register the scheme for the current desktop user where supported.

A conceptual registration command is:

```bash
xdg-mime default lantern-helper.desktop x-scheme-handler/lantern
```

Requirements:

- Use a trusted installed executable.
- Avoid shell intermediaries.
- Avoid requiring root privileges.
- Support appropriate XDG user directories.
- Verify the resulting MIME association.
- Handle unsupported desktop environments.
- Provide a controlled uninstall procedure.

Do not assume that every Linux distribution has an active graphical desktop environment.

Headless Lantern Server installations must not require Desktop Helper dependencies.

# UX-8.4 — Secure Launch Ticket Protocol

## 16. Launch Ticket Architecture

Introduce a server-managed launch ticket mechanism.

The intended interaction is:

```text
Lantern Web UI
        |
        | Authenticated or authorized request
        v
Launch Ticket Endpoint
        |
        | Short-lived opaque ticket
        v
Browser
        |
        | Custom URI
        v
Desktop Helper
        |
        | Ticket redemption
        v
Trusted Lantern Server
        |
        | Authorized launch descriptor
        v
Desktop Helper
```

Use the existing Lantern authentication and authorization architecture.

Do not copy browser session cookies into the Desktop Helper.

Do not reuse administrative API keys or MCP credentials for desktop activation.

## 17. Supported Launch Operations

Define an explicit operation allowlist.

Suggested operations:

```csharp
public enum DesktopLaunchOperation
{
    OpenOriginal,
    RevealFile,
    OpenDirectory,
    OpenInEditor
}
```

These values are illustrative.

Every launch ticket must authorize exactly one defined operation.

Do not support a generic Execute operation.

Do not allow a ticket issued for one document or operation to be reused for another.

## 18. Launch Ticket Issuance Endpoint

Introduce an endpoint using the existing application routing conventions.

Suggested route:

```http
POST /api/desktop/launch-tickets
```

Illustrative request:

```json
{
  "documentId": "document-001",
  "operation": "OpenInEditor",
  "chunkId": "document-001-chunk-003"
}
```

The server must:

1. Verify Desktop Helper integration availability.
2. Validate the requester and current access policy.
3. Resolve the canonical document identity.
4. Validate the requested operation.
5. Validate source access.
6. Verify chunk ownership when a chunk is supplied.
7. Resolve reliable source location metadata.
8. Create a short-lived launch ticket.
9. Return the minimum information necessary for activation.

Do not accept arbitrary source paths in ticket issuance requests.

Preserve antiforgery protection for browser-authenticated requests.

Anonymous ticket issuance must be disabled by default and allowed only through an explicit source-sharing policy.

## 19. Launch Ticket Properties

Generate opaque launch tickets using a cryptographically secure random number generator.

Use sufficient entropy, such as 256 random bits.

Each ticket must be associated with:

- Issuing Lantern server identity.
- Canonical document identity.
- Authorized operation.
- Applicable authorization scope.
- Validated representative chunk or passage identity.
- Source content revision, where available.
- Creation timestamp.
- Expiration timestamp.
- Redemption state.

Suggested initial lifetime:

```text
60 seconds
```

Validate the lifetime against realistic browser activation and Helper startup behavior.

Tickets must be:

- Short-lived.
- Single-use.
- Non-predictable.
- Revocable through applicable policy changes.
- Restricted to the original operation.
- Restricted to the original document.
- Invalid after successful redemption.

Store token verifiers rather than recoverable token values where practical.

Use atomic redemption to prevent concurrent replay.

Apply bounded storage and expiration cleanup.

Do not write full tickets to application logs.

## 20. Launch Ticket Redemption Endpoint

Suggested endpoint:

```http
POST /api/desktop/launch-tickets/redeem
```

Illustrative request:

```json
{
  "ticket": "OPAQUE_LAUNCH_TICKET",
  "protocolVersion": 1
}
```

The Helper must send the ticket only to the locally configured trusted server endpoint.

The server must:

- Validate the ticket.
- Validate expiration.
- Validate redemption state.
- Revalidate applicable authorization.
- Verify current document existence.
- Verify current source access policy.
- Verify the authorized operation.
- Resolve the current authorized source metadata.
- Atomically consume the ticket.
- Return a bounded launch descriptor.

Do not rely solely on authorization captured at ticket issuance.

If the original session or permission has been revoked, reject redemption where the existing authorization architecture supports such verification.

Use conservative expiration and fail-closed behavior where reliable authorization revalidation is unavailable.

Return controlled errors for expired, invalid, revoked, or already-used tickets.

Do not fall back to privileged access.

## 21. Bearer Ticket Security Model

Document that a launch ticket is a temporary bearer capability.

Possession of a valid ticket may allow redemption of its authorized operation.

A launch ticket does not establish the identity of the desktop user.

Requirements:

- Protect tickets in transit.
- Avoid exposing tickets in ordinary logs.
- Avoid placing redemption tickets in HTTP query parameters.
- Do not persist tickets in browser local storage.
- Do not expose tickets through analytics.
- Prevent shared caching of ticket responses.
- Do not embed long-lived credentials in activation URIs.
- Require local user confirmation before launching native applications.

Consider operating system and browser handling of custom URI history and command-line arguments.

Do not claim that custom URI activation provides a confidential communication channel.

If stronger client binding is required in the future, propose a separate authenticated device-pairing mechanism.

## 22. Launch Descriptor

Return structured launch data rather than commands.

An illustrative descriptor is:

```json
{
  "protocolVersion": 1,
  "documentId": "document-001",
  "operation": "OpenInEditor",
  "source": {
    "kind": "Filesystem",
    "platform": "Windows",
    "rootId": "rendering-source",
    "relativePath": "Shaders/Lighting.hlsl",
    "revision": "indexed-revision"
  },
  "location": {
    "kind": "TextLineRange",
    "startLine": 128,
    "endLine": 146
  },
  "displayName": "Lighting.hlsl"
}
```

The descriptor must not contain:

- An executable command.
- An executable path supplied by the server.
- Arbitrary command-line arguments.
- Shell scripts.
- Environment variable assignments.
- Arbitrary remote download instructions.
- Untrusted configuration updates.

Prefer a stable source root identifier and relative path over exposing an absolute server filesystem path.

Where legacy source metadata requires an absolute path, apply explicit local mapping and containment validation.

The Helper must independently validate every descriptor field.

A trusted server is not automatically trusted to execute arbitrary client-side actions.

# UX-8.5 — Trusted Server Configuration

## 23. Explicit Server Trust

Maintain a local list of trusted Lantern server profiles.

Example configuration:

```json
{
  "TrustedServers": [
    {
      "Id": "local-lantern",
      "DisplayName": "Local Lantern",
      "BaseUrl": "http://127.0.0.1:7108",
      "AllowLoopbackHttp": true
    },
    {
      "Id": "office-lantern",
      "DisplayName": "Office Lantern",
      "BaseUrl": "https://lantern.example.local",
      "AllowLoopbackHttp": false
    }
  ]
}
```

These addresses are illustrative.

Requirements:

- Server profiles must be explicitly configured locally.
- A URI may select only a known profile identifier.
- Unknown server identifiers must be rejected.
- A server must not remotely add or alter its own trust profile.
- Trust decisions must display the actual server address.
- Removing a trust profile must immediately prevent future activation through that profile.

Do not trust a server solely because its display name is Lantern.

## 24. HTTPS and Network Security

Require HTTPS for non-loopback trusted server profiles by default.

Allow explicitly approved loopback HTTP configurations.

Requirements:

- Validate TLS certificates using the operating system trust store.
- Do not disable certificate validation.
- Do not automatically trust self-signed certificates.
- Do not allow arbitrary HTTP redirects.
- Do not forward tickets to another origin.
- Preserve the configured application PathBase.
- Use bounded connection and request timeouts.
- Reject unsupported URI schemes.
- Reject unexpected URL user information.
- Avoid leaking credentials through diagnostic output.

Enterprise certificate authorities may be supported through existing operating system certificate trust mechanisms.

Do not introduce a custom insecure TLS trust bypass for development convenience.

## 25. Server Identity and Configuration

Where practical, associate each trusted server profile with a stable Lantern instance identity.

The identity is supplementary to trusted HTTPS endpoint validation.

Do not treat a server-generated identifier as a replacement for TLS authentication.

Handle:

- Server address changes.
- Changed application PathBase.
- Removed server profiles.
- Server replacement.
- Unsupported activation protocol versions.

Require explicit user approval when trust must be re-established.

# UX-8.6 — Local Path Resolution and Mapping

## 26. Server and Client Path Differences

A source path stored by Lantern may not be directly usable on a desktop client.

For example:

```text
Server:
D:\MyDocuments\reference\CEDEC\CEDEC2012.pptx

Client:
\\fileserver\reference\CEDEC\CEDEC2012.pptx
```

Or:

```text
Server:
/srv/source/Rendering/Shaders/Lighting.hlsl

Client:
D:\Projects\Rendering\Shaders\Lighting.hlsl
```

The Helper must support explicit path mapping.

Do not assume that identical path strings refer to identical physical files on different machines.

## 27. Source Root Mapping

Prefer mappings based on trusted server profiles and stable source root identifiers.

Example:

```json
{
  "TrustedServers": [
    {
      "Id": "office-lantern",
      "BaseUrl": "https://lantern.example.local",
      "SourceRoots": [
        {
          "RootId": "technical-documents",
          "LocalRoot": "\\\\fileserver\\reference",
          "AllowNetworkPaths": true
        },
        {
          "RootId": "rendering-source",
          "LocalRoot": "D:\\Projects\\Rendering",
          "AllowNetworkPaths": false
        }
      ]
    }
  ]
}
```

Requirements:

- Scope mappings to a particular trusted server.
- Require explicit local root approval.
- Resolve relative source paths beneath the approved local root.
- Preserve platform-specific filename semantics.
- Reject ambiguous mappings.
- Reject unknown source root identifiers.
- Do not automatically create new mappings from server-provided values.
- Do not silently search the entire client filesystem for a matching filename.

Do not allow server responses to overwrite local path mappings.

## 28. Legacy Prefix Mapping

If stable root identifiers are not currently available, support explicit legacy prefix mappings.

Example:

```json
{
  "PathMappings": [
    {
      "ServerRoot": "/srv/documents",
      "ServerPlatform": "Linux",
      "ClientRoot": "D:\\Documents"
    }
  ]
}
```

Validate source containment using the source platform's path semantics.

Translate path components rather than performing an unrestricted string replacement.

A mapping for:

```text
/srv/documents
```

must not match:

```text
/srv/documents-backup
```

Reject ambiguous overlapping mappings unless deterministic precedence is explicitly defined and validated.

Prefer the most specific valid mapping where appropriate.

## 29. Path Normalization and Containment

Validate the effective local filesystem target.

Handle:

- Absolute paths.
- Relative paths.
- Windows drive letters.
- Windows UNC paths.
- Linux filesystem paths.
- Mixed separators where applicable.
- Parent directory traversal.
- Symbolic links.
- Windows junctions.
- Reparse points.
- Platform-specific case sensitivity.
- Reserved device paths.
- Alternate data streams.
- Invalid path components.
- Invalid Unicode.
- Unsafe filesystem object types.

Do not rely on naive string-prefix containment checks.

Reject source-relative paths containing traversal components that escape the configured root.

Validate the actual effective filesystem target, not only its textual path.

Reject ambiguous or unsupported path representations.

Minimize races between validation and application launching.

Document residual time-of-check/time-of-use limitations when passing a filesystem path to an external native application.

Do not claim stronger filesystem isolation than the implementation can provide.

## 30. Local Root Authorization

A valid server descriptor does not grant unrestricted local filesystem access.

The resolved target must belong to an explicitly approved local root.

Reject attempts to open:

- Files outside approved roots.
- Lantern secret storage.
- Private keys.
- Operating system device files.
- Unapproved network shares.
- Other sensitive local locations.

Apply root checks before native application activation.

Do not automatically approve a new local root merely because the source exists.

If no mapping or approved root is available, display a controlled configuration error.

## 31. Network Share Handling

Support explicitly approved UNC network shares on Windows.

Example:

```text
\\fileserver\reference\CEDEC\CEDEC2012.pptx
```

Requirements:

- Use the current desktop user's operating system credentials.
- Do not forward Lantern Server credentials.
- Do not request or store arbitrary network-share passwords.
- Do not automatically mount network shares.
- Do not automatically connect to unapproved UNC hosts.
- Validate the configured network-share root before accessing it.
- Handle unavailable shares.
- Handle permission failures.
- Use bounded operations where practical.

Avoid probing unapproved remote paths.

Accessing an untrusted UNC path can expose network authentication information or trigger unintended network connections.

Require explicit approval of network-share roots.

For Linux, use existing mounted filesystem paths or separately approved desktop mechanisms.

Do not introduce automatic SMB mounting.

## 32. Source File Validation

Before launching a native application, verify the target.

Determine whether:

- The file exists.
- The target is the expected filesystem object type.
- The target remains within an approved root.
- The file extension is permitted.
- The selected operation is supported.
- The current desktop user can access the target.
- Available source revision information remains compatible.

Do not create missing source files automatically.

Do not substitute another file based on a similar filename.

If the source file has changed since indexing, display an appropriate warning where the discrepancy is detectable.

Do not claim that a file modification timestamp alone establishes identical content.

# UX-8.7 — Native Application and Editor Integration

## 33. Open Original File

Implement the OpenOriginal operation.

Use the operating system's supported default application association mechanism.

On Windows, evaluate the existing .NET process and shell activation APIs.

On Linux, use a trusted installed desktop launcher such as xdg-open or an appropriate desktop API.

Requirements:

- Open only a validated local file.
- Use the current desktop user's identity.
- Do not elevate privileges.
- Do not launch arbitrary executables.
- Do not pass untrusted additional arguments.
- Preserve the original file path.
- Do not download a temporary copy.
- Do not modify the source file directly.

The native application may permit the user to edit the original file according to operating system permissions.

The Desktop Helper does not itself implement document editing.

## 34. Allowed File Types

Use a conservative allowlist for default-application activation.

Initial candidates include:

- PDF.
- DOC and DOCX.
- XLS and XLSX.
- PPT and PPTX.
- ODT, ODS, and ODP.
- TXT.
- Markdown.
- Supported raster image formats.

Evaluate macro-enabled Office documents separately.

Do not suppress Office Protected View or other application security features.

Reject executable, script, shortcut, installer, and other active-content formats from generic default-application launching.

Examples requiring rejection or separate explicitly safe handling include:

```text
.exe
.com
.bat
.cmd
.ps1
.msi
.scr
.lnk
.url
.desktop
.sh
.appimage
```

Do not rely exclusively on file extension checks when determining whether a target is safe.

Reject suspicious filesystem types and misleading executable content where detectable.

Source code files may be opened through an explicitly configured trusted editor without executing the source.

Opening a document in a native application is not equivalent to sandboxing that document.

Document the remaining risks of malicious document content.

## 35. Reveal File in Windows Explorer

Implement RevealFile on Windows.

Use a supported operating system mechanism to open the containing directory and select the target file where practical.

Requirements:

- Validate the target file.
- Validate the containing directory.
- Preserve the original file path.
- Handle filenames containing spaces and Unicode.
- Handle UNC paths where supported.
- Handle unavailable files gracefully.
- Avoid command interpreter invocation.

Prefer an appropriate shell API where available.

If Explorer command-line integration is used, validate its argument handling carefully.

Do not concatenate untrusted path strings into shell command expressions.

If file selection is unavailable, fall back to opening the containing approved directory with clear user feedback.

## 36. Linux File Manager Integration

Implement RevealFile and OpenDirectory on supported Linux desktop environments.

Evaluate the freedesktop.org FileManager1 D-Bus interface.

Use ShowItems where available to reveal a selected file.

Reference:

https://wiki.freedesktop.org/Specifications/file-manager-interface/

If file selection is unsupported, fall back to opening the containing directory.

Requirements:

- Validate local paths.
- Safely construct file URIs for desktop APIs.
- Preserve Unicode paths.
- Handle desktop environment differences.
- Handle unavailable D-Bus sessions.
- Handle headless environments.
- Avoid arbitrary shell commands.

Document the actual tested desktop environments.

Do not claim that every Linux file manager supports file selection.

## 37. Open Containing Directory

Implement OpenDirectory.

The directory must be derived from the validated authorized source target.

Do not accept an arbitrary directory parameter from the activation URI.

Requirements:

- Validate the derived parent directory.
- Preserve approved-root containment.
- Use the operating system's file manager.
- Do not elevate privileges.
- Do not automatically create missing directories.
- Do not expose unrelated filesystem roots through the launch descriptor.

Recognize that opening an approved directory may allow the desktop user to browse other files according to their existing operating system permissions.

Lantern cannot replace operating system filesystem authorization.

## 38. Visual Studio Code Integration

Implement source code navigation using Visual Studio Code as the initial supported editor.

Use its documented command-line interface:

```text
code --goto file:line:column
```

Reference:

https://code.visualstudio.com/docs/configure/command-line

Requirements:

- Resolve VS Code through a trusted locally configured executable or verified installation.
- Pass the validated source path.
- Pass a validated one-based source line number.
- Pass a column number only when reliable metadata exists.
- Preserve paths containing spaces.
- Preserve Japanese filenames.
- Preserve Windows drive-letter semantics.
- Handle editor absence.
- Handle unsupported path representations safely.

Do not accept an editor executable path from Lantern Server.

Do not automatically install Visual Studio Code.

Do not invoke a command interpreter using concatenated command strings.

Use structured process argument APIs where supported.

If a platform-specific VS Code launcher requires special handling, implement and test a safe platform-specific adapter.

## 39. Source Code Location Handling

Reuse UX-6 Source Location metadata.

For example:

```text
File:
Lighting.hlsl

Matching range:
Lines 128–146
```

The editor should open the source file at line 128 or a more precise verified lexical match location.

Requirements:

- Use original source line numbers.
- Validate positive line and column values.
- Handle missing line metadata.
- Do not infer a column from an unrelated snippet offset.
- Do not count browser line wrapping as source lines.
- Preserve the actual representative passage identity.
- Support locations selected through UX-7 Matching Passages.

When only a file-level location is available, open the file without claiming precise line navigation.

If the original source revision differs from the indexed revision, warn that the recorded line number may no longer correspond to the same content.

## 40. Additional Editor Adapters

Design the editor integration so additional trusted adapters can be implemented later.

Potential future adapters:

- Visual Studio.
- VSCodium.
- JetBrains IDEs.
- Other locally configured editors.

Do not implement arbitrary administrator-defined command templates during the initial phase.

Do not allow a remote document or server response to select an unrestricted executable.

Prefer a small allowlisted set of adapter implementations.

Any additional adapter must define and validate its exact supported argument format.

VS Code is the initial required editor target.

## 41. PDF Page Navigation

Opening a PDF in the default native application is required where supported.

Opening the PDF at a specific page is optional.

Evaluate page navigation only for explicitly supported PDF viewers with documented invocation mechanisms.

Do not assume that every PDF Viewer accepts a browser-style page fragment.

If specific page navigation is unsupported:

- Open the original PDF normally.
- Preserve the matching page information in Lantern.
- Provide appropriate user feedback.

Do not introduce undocumented application automation.

Do not claim successful page navigation without verification.

## 42. PowerPoint Slide Navigation

Opening the original presentation in its associated desktop application is required where supported.

Opening a specific slide is optional.

Evaluate documented native navigation mechanisms only if they can be implemented safely and reliably.

Do not require Microsoft Office automation or COM integration for the initial implementation.

Do not launch slide shows automatically.

Do not enable macros.

Do not pass arbitrary PowerPoint command-line switches from the server.

Preserve the matching slide number in Lantern when precise native navigation is unavailable.

## 43. Native Launch Confirmation

Require a meaningful local confirmation before performing a native launch.

The confirmation should display:

- Trusted Lantern server.
- Requested operation.
- Document display name.
- Resolved local path.
- Source location, where available.
- Target application or editor category.

Example:

```text
Open original document?

Server:
Office Lantern

File:
\\fileserver\reference\CEDEC\CEDEC2012.pptx

Application:
Default presentation application
```

Provide explicit Open and Cancel actions.

Do not treat the browser's custom protocol confirmation as the only security boundary.

The browser may not display sufficient information about the eventual filesystem target.

Do not allow an activation URI to disable confirmation.

A future persistent consent mechanism may be considered for explicitly trusted server, root, and operation combinations.

Do not implement a global Never Ask Again option without an independent security review.

## 44. Confirmation Interface Technology

Select a minimal Windows and Linux confirmation interface.

The implementation must:

- Work in the supported graphical desktop environments.
- Display the actual resolved target.
- Support cancellation.
- Avoid insecure shell-based argument construction.
- Remain local and offline-capable.
- Fail safely when interactive confirmation cannot be displayed.

Do not silently proceed when a required confirmation dialog is unavailable.

Do not require a full WPF, Avalonia, GTK, or other GUI stack unless justified by the implementation requirements.

If a GUI dependency is selected, document its licensing, deployment size, and platform compatibility.

# UX-8.8 — Lantern Web UI Integration

## 45. Search Result Actions

Preserve existing search result presentation.

Add applicable desktop actions:

```text
Open Original
Reveal in Folder
Open in Editor
```

Do not replace the existing title link behavior defined in UX-4.

Preserve:

- Browser preview.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.
- Document Preview.
- Matching passage expansion.

Desktop actions must be visually distinguishable from browser-based document access.

Avoid displaying an excessive number of full-size buttons for every search result.

Use a compact action menu where appropriate.

## 46. Desktop Action Availability

Determine available desktop operations using existing document metadata and access policies.

Potential capability flags:

- CanOpenOriginal.
- CanRevealOriginal.
- CanOpenContainingDirectory.
- CanOpenInEditor.
- HasSourceLocation.
- RequiresDesktopHelper.

These flags are presentation hints only.

They must not replace server-side or client-side validation.

Do not attempt to determine whether every source file is accessible from the client during ordinary search result rendering.

Do not perform additional filesystem operations for every displayed result.

## 47. Desktop Activation Workflow

When a user selects a desktop action:

1. Request an authorized launch ticket.
2. Construct the supported Lantern activation URI.
3. Trigger activation through an explicit user-initiated interaction.
4. Provide appropriate installation or troubleshooting guidance.

Some browsers restrict external protocol activation after asynchronous requests.

Verify the actual behavior in supported browsers.

If the browser requires a second explicit user gesture, provide a clear Continue or Open action after ticket issuance.

Do not bypass browser security policies.

Do not repeatedly invoke custom URI handlers automatically.

## 48. Helper Availability Detection

Standard web applications cannot reliably determine whether a custom URI handler is installed.

Do not introduce misleading installation status indicators.

Avoid:

- Hidden iframe probing.
- Timer-based claims that a Helper was successfully launched.
- Automatic repeated activation.
- Browser fingerprinting.
- Local port scanning.

Provide a predictable fallback:

```text
Lantern Desktop Helper is required for this operation.

Install the Helper or use Copy Path.
```

An optional browser-local preference may indicate that the user has installed the Helper.

Such a preference is not proof of successful installation or activation.

Do not claim that a native application opened unless the result is actually observable.

## 49. Document Preview Integration

Add applicable desktop actions to the UX-5 Document Preview panel.

Examples:

- Open Original.
- Reveal in Folder.
- Open in Editor.

Preserve the current search state.

Do not close the preview panel unnecessarily when a native application is launched.

Use the source location associated with the currently selected preview content.

Do not substitute a different document or stale representative chunk.

## 50. Source Location Integration

Reuse UX-6 structured location metadata.

Desktop activation may include:

- PDF page.
- Presentation slide.
- Source code line range.
- Worksheet or cell range.

Only apply location navigation when the selected native adapter supports it.

Do not construct native navigation commands by parsing localized source location labels.

Use structured validated location data.

## 51. Matching Passage Integration

Reuse UX-7 matching passage identities.

For example:

```text
Lighting.hlsl

Lines 128–146
    Open in Editor

Lines 420–452
    Open in Editor
```

Selecting a specific passage must authorize activation using that passage's validated source location.

Do not always open the ordinary representative passage when the user selected another matching passage.

Verify passage ownership and document identity during ticket issuance.

## 52. Administration Configuration

Add Desktop Helper integration settings using the existing administration interface where appropriate.

Suggested configuration:

```json
{
  "DesktopIntegration": {
    "Enabled": false,
    "AllowAnonymousLaunchTickets": false,
    "AllowOpenOriginal": true,
    "AllowRevealFile": true,
    "AllowOpenDirectory": true,
    "AllowOpenInEditor": true,
    "LaunchTicketLifetimeSeconds": 60,
    "MaxOutstandingTickets": 1024,
    "RateLimiting": {
      "Enabled": true,
      "RequestsPerMinute": 30
    }
  }
}
```

These values are initial implementation candidates.

Requirements:

- Desktop integration disabled by default.
- Anonymous ticket issuance disabled by default.
- Explicit administrator approval for exposed source roots.
- Existing configuration precedence preserved.
- Configuration values validated.
- Security-sensitive changes applied safely.
- No secrets stored in appsettings.json.

Do not automatically enable native desktop access when Document Preview is enabled.

## 53. Source-Level Desktop Access Policy

Introduce or reuse an explicit source-level permission for native desktop activation.

Conceptual property:

```json
{
  "AllowDesktopAccess": false
}
```

Existing sources must default to disabled unless a compatible explicit policy already exists.

Desktop access permission must remain separate from:

- Search result visibility.
- Additional matching passage visibility.
- Extracted document preview.
- HTTP original document delivery.
- HTTP downloading.
- MCP access.

Global settings must take precedence over source-level permissions.

An administrator must not inadvertently expose original client-accessible document paths merely by enabling another Lantern feature.

Document the distinction between HTTP document delivery and native desktop access.

# UX-8.9 — Installation and Distribution

## 54. Optional Client Component

Distribute the Desktop Helper as an optional client component.

Do not make the Lantern Server depend on the Helper executable.

A remote workstation must be able to install the Helper without installing:

- Meilisearch.
- Embedding models.
- Embedding Server.
- Lantern Web Server.
- Crawler services.
- Server-side document extraction dependencies.

Keep the Helper package independently usable.

## 55. Windows Distribution

Provide a Windows release artifact.

Suggested name:

```text
lantern-desktop-helper-win-x64.zip
```

Include:

- Helper executable.
- Installation script.
- Uninstallation script.
- Sample configuration.
- Required license notices.
- Usage documentation.
- Lantern application icon where appropriate.

Use the existing repository's PowerShell conventions.

Installation must:

- Use a stable installation directory.
- Support per-user installation.
- Register the Lantern URI scheme.
- Initialize safe local configuration.
- Preserve existing trusted server profiles during upgrades.
- Verify successful registration.

Do not store the registered executable in a temporary extraction directory.

Do not require execution policy changes that globally weaken the user's system.

## 56. Linux Distribution

Provide Linux release artifacts for supported architectures.

Suggested name:

```text
lantern-desktop-helper-linux-x64.tar.gz
```

Include:

- Helper executable.
- Installation script.
- Uninstallation script.
- Desktop entry.
- Required icon assets.
- Sample configuration.
- Required license notices.
- Usage documentation.

Use appropriate XDG user directories.

Installation must:

- Install the executable into a stable location.
- Register the desktop entry.
- Register the custom URI association.
- Preserve existing local configuration.
- Verify executable permissions.
- Verify registration where supported.

Do not require root privileges for ordinary per-user installation.

Document desktop environment prerequisites.

## 57. Helper Updates

Support a controlled manual or existing release-based update process.

Requirements:

- Preserve trusted server profiles.
- Preserve local root mappings.
- Preserve editor preferences.
- Preserve explicit user consent settings.
- Preserve URI registration.
- Support rollback where practical.

Do not implement automatic unsigned executable downloads.

Do not introduce a self-updating background service.

Where code signing is available, document and verify signatures.

Publish package checksums using the existing release conventions.

Do not claim code-signing support if the required signing infrastructure is unavailable.

## 58. Uninstallation

Provide predictable uninstallation.

Requirements:

- Remove the installed Helper executable.
- Remove owned URI registration.
- Remove owned desktop entries.
- Remove owned icon assets where appropriate.
- Avoid removing another application's registration.
- Preserve user configuration unless explicitly requested otherwise.
- Never modify original indexed documents.

Verify that reinstalling the Helper restores supported activation behavior.

## 59. Version Compatibility

Define a versioned Desktop Helper protocol.

Example:

```text
Desktop activation protocol: 1
Launch descriptor protocol: 1
```

The Helper and Lantern Server may be updated independently.

Requirements:

- Detect unsupported protocol versions.
- Reject incompatible descriptors.
- Preserve backward compatibility where practical.
- Display actionable upgrade guidance.
- Avoid silently interpreting unknown fields as executable operations.

Do not allow server version negotiation to disable local security validation.

# UX-8.10 — Security, Testing, and Release Verification

## 60. Threat Model

Document the Desktop Helper threat model.

Consider:

- Malicious websites invoking the custom URI.
- Malicious local applications invoking the Helper.
- Untrusted Lantern servers.
- Compromised trusted Lantern servers.
- Stolen launch tickets.
- Replayed launch tickets.
- Modified launch descriptors.
- Unauthorized document access.
- Path traversal.
- Symlink and junction escapes.
- Malicious UNC paths.
- Native application argument injection.
- Executable file activation.
- Unsafe file associations.
- Stale source locations.
- Revoked permissions.
- Browser history exposure.
- Local configuration tampering.

Explicitly identify which threats are prevented and which depend on operating system security or user decisions.

Do not claim that the Helper provides a complete client-side sandbox.

## 61. Command Execution Security

Do not implement a generic remote execution facility.

All launch operations must map to fixed application-owned implementations.

Requirements:

- No shell command concatenation.
- No arbitrary executable selection from server responses.
- No arbitrary process arguments from server responses.
- No arbitrary environment variable changes.
- No arbitrary working directory selection.
- No script execution.
- No elevated process creation.
- No file modification by the Helper.
- No automatic application installation.

Use structured process invocation and operating system APIs.

Where a platform requires special command-line encoding, centralize and test the encoding rules.

Reject inputs that cannot be represented safely.

## 62. Local Configuration Security

Store Helper configuration using appropriate per-user application directories.

Potential locations:

```text
Windows:
%LOCALAPPDATA%\Lantern\DesktopHelper

Linux:
$XDG_CONFIG_HOME/lantern-desktop-helper
```

Adapt paths to existing platform conventions.

Requirements:

- Appropriate file ownership.
- Appropriate directory permissions.
- Atomic configuration updates.
- Validation before use.
- Safe handling of malformed configuration.
- No long-lived tokens in ordinary configuration.
- No trusted root changes from activation requests.
- No automatic acceptance of unknown configuration values.

If credentials are introduced later, reuse appropriate operating system secret storage.

Do not introduce persistent credentials unnecessarily for the launch ticket protocol.

## 63. Authorization Requirements

Enforce authorization at multiple layers.

### Lantern Server

Validate:

- Current requester permissions.
- Desktop integration availability.
- Source-level desktop permission.
- Canonical document identity.
- Requested operation.
- Chunk or passage ownership.
- Ticket issuance.
- Ticket redemption.

### Desktop Helper

Validate:

- Trusted server identity.
- Supported protocol version.
- Launch descriptor.
- Approved local root.
- Effective filesystem path.
- Permitted file type.
- Supported native operation.
- Required user confirmation.

### Operating System

Preserve:

- Current user identity.
- Filesystem access permissions.
- Network-share permissions.
- Native application security settings.

Do not substitute the Lantern Server's service account identity for the desktop user's identity.

## 64. Rate Limiting and Resource Limits

Protect launch ticket endpoints against abuse.

Apply appropriate limits for:

- Ticket issuance frequency.
- Ticket redemption frequency.
- Outstanding ticket count.
- Ticket lifetime.
- Request body size.
- Descriptor response size.
- Concurrent redemption attempts.

Use existing ASP.NET Core rate limiting infrastructure where appropriate.

Do not allocate unbounded memory for pending tickets.

Ensure expired tickets are removed safely.

Do not allow repeated ticket requests to create an unbounded number of Helper processes.

## 65. Audit Logging

Use existing structured logging infrastructure on the server.

Record appropriate information:

- Timestamp.
- Document identifier.
- Requested operation.
- Authorization outcome.
- Ticket issuance outcome.
- Ticket redemption outcome.
- Rejection reason.
- Request duration.

Do not log:

- Complete launch tickets.
- Authorization headers.
- Session cookies.
- Administrative credentials.
- Sensitive absolute filesystem paths by default.

The Helper may maintain bounded local diagnostic logs.

Do not record document content unnecessarily.

Distinguish between ticket redemption, application launch requests, and verified application startup.

Do not report successful file opening based solely on ticket redemption.

## 66. Error Handling

Handle at least:

| Situation | Expected Behavior |
|---|---|
| Desktop integration disabled | Ticket issuance rejected |
| Source not approved | Access rejected |
| Invalid ticket | Redemption rejected |
| Expired ticket | Request a new activation |
| Replayed ticket | Redemption rejected |
| Unknown server | Activation rejected |
| Invalid TLS certificate | Connection rejected |
| Missing local mapping | Configuration guidance |
| Path outside approved root | Activation rejected |
| Unavailable network share | Controlled error |
| File missing | Controlled error |
| File type prohibited | Activation rejected |
| Editor unavailable | Installation or configuration guidance |
| Unsupported location navigation | Safe file-open fallback where approved |
| User cancels | No application launch |
| Confirmation unavailable | No application launch |
| Unsupported protocol version | Upgrade guidance |

Do not expose raw exceptions or sensitive configuration information.

Do not automatically download files when desktop activation fails.

Preserve browser-based fallback actions.

## 67. Unit Tests

Add unit tests covering:

### URI Parsing

- Valid activation URI.
- Invalid scheme.
- Unknown action.
- Unsupported protocol version.
- Duplicate parameters.
- Unexpected parameters.
- Invalid percent encoding.
- Excessively long URI.
- Malicious command-like input.

### Launch Descriptors

- Valid operation.
- Unsupported operation.
- Missing document identity.
- Invalid root identity.
- Invalid relative path.
- Invalid source location.
- Unexpected executable or command fields.

### Ticket Lifecycle

- Ticket creation.
- Valid redemption.
- Expiration.
- Replay prevention.
- Concurrent redemption.
- Revocation.
- Authorization revalidation.
- Outstanding ticket limits.

### Path Mapping

- Windows-to-Windows mapping.
- Linux-to-Linux mapping.
- Linux-to-Windows mapping.
- Windows-to-Linux mapping.
- UNC root mapping.
- Unicode filenames.
- Spaces in filenames.
- Ambiguous mappings.
- Missing mappings.
- Sibling-directory containment.

### Native Launch Policy

- Permitted document format.
- Prohibited executable format.
- Prohibited script format.
- Safe editor activation.
- Invalid source code line number.
- Unsupported native navigation.
- User cancellation.

## 68. Security Regression Tests

Add direct tests covering:

- Unauthorized ticket issuance.
- Anonymous issuance without explicit approval.
- Cross-document chunk activation.
- Cross-document passage activation.
- Arbitrary path injection.
- Arbitrary server URL injection.
- Arbitrary executable injection.
- Arbitrary command-line argument injection.
- Shell metacharacters in filenames.
- Encoded traversal.
- Symbolic link escape.
- Windows junction escape.
- Windows device paths.
- Alternate data streams.
- Malicious UNC targets.
- Unapproved local roots.
- Unsafe file associations and prohibited file types.
- Invalid server certificates.
- Redirects to untrusted origins.
- Expired ticket redemption.
- Replayed ticket redemption.
- Concurrent ticket redemption.
- Revoked source permissions.
- Credential exposure in logs.
- Ticket exposure in cached responses.
- Attempts to bypass user confirmation.
- Attempts to modify trusted server configuration through activation.

Use fake native application launchers for automated security tests.

Do not execute arbitrary external applications during ordinary unit testing.

## 69. Windows Integration Tests

Verify Windows behavior using the actual published Helper package.

Cover:

- Per-user installation.
- URI scheme registration.
- Activation from supported browsers.
- Trusted server configuration.
- Local document roots.
- UNC mappings where infrastructure permits.
- Opening an authorized PDF.
- Opening an authorized Office document where an associated application is available.
- Revealing a file in Explorer.
- Opening a containing directory.
- VS Code source navigation.
- Unicode paths.
- Paths containing spaces.
- User confirmation.
- Cancellation.
- Uninstallation.
- Reinstallation.
- Upgrade compatibility.

Do not require Microsoft Office for ordinary CI.

Use deterministic launcher test doubles where appropriate.

Record actual native application testing separately.

## 70. Linux Integration Tests

Verify Linux behavior using the actual published Helper package.

Cover:

- Per-user installation.
- Desktop entry registration.
- URI MIME association.
- Activation from supported browsers.
- Trusted server configuration.
- Approved local roots.
- Local path mapping.
- Mounted network-share paths where available.
- Default application launch.
- File manager integration.
- File selection through FileManager1 where supported.
- Containing-directory fallback.
- VS Code source navigation.
- Unicode paths.
- User confirmation.
- Cancellation.
- Headless environment behavior.
- Uninstallation.
- Upgrade compatibility.

Identify the actual tested Linux distributions and desktop environments.

Do not claim universal Linux desktop compatibility.

## 71. Browser Compatibility Tests

Verify custom protocol activation using representative supported browsers.

Target:

- Microsoft Edge.
- Google Chrome.
- Mozilla Firefox.

Test:

- Explicit user activation.
- Browser external protocol confirmation.
- Helper installed.
- Helper not installed.
- Asynchronous ticket issuance.
- Additional user gesture when required.
- Expired ticket handling.
- Repeated activation.
- Search state preservation.
- Browser fallback actions.

Do not bypass browser external protocol protections.

Document browser-specific limitations.

## 72. Representative Test Fixtures

### Fixture A — Local PDF

```text
D:\Documents\Rendering\LightProbe.pdf
```

Expected:

- Authorized Open Original action works.
- The original file is opened.
- No temporary copy is downloaded.

### Fixture B — Network Presentation

```text
\\fileserver\reference\CEDEC\CEDEC2012.pptx
```

Expected:

- The share must be explicitly approved.
- The current desktop user's permissions are used.
- The original presentation is opened where supported.

### Fixture C — Source Code Navigation

```text
D:\Projects\Rendering\Shaders\Lighting.hlsl
Lines 128–146
```

Expected:

- VS Code opens the validated source file.
- The supported navigation position corresponds to the selected matching passage.

### Fixture D — Cross-Platform Mapping

```text
Server:
/srv/source/Rendering/Shaders/Lighting.hlsl

Client:
D:\Projects\Rendering\Shaders\Lighting.hlsl
```

Expected:

- The explicit mapping resolves the correct local target.
- The resulting path remains within the approved root.

### Fixture E — Malicious Activation URI

```text
lantern://open?path=C:\Windows\System32\example.exe
```

Expected:

- The activation is rejected.
- No executable is launched.

### Fixture F — Revoked Source

A previously authorized document is revoked after ticket issuance.

Expected:

- Ticket redemption is rejected according to the current access policy.
- No native application is launched.

### Fixture G — Symbolic Link Escape

An apparently approved path resolves outside the authorized local root.

Expected:

- The target is rejected.
- No native application is launched.

## 73. Performance Requirements

Keep the Desktop Helper lightweight.

Measure:

- Cold Helper startup time.
- Warm operating system activation time where applicable.
- Ticket issuance latency.
- Ticket redemption latency.
- Path mapping and validation time.
- Time to display local confirmation.
- Native application invocation overhead.
- Helper peak memory usage.
- Published Helper package size.

Separate user confirmation time from processing latency.

Avoid:

- Permanently loaded runtimes.
- Background polling.
- Large unnecessary GUI frameworks.
- Repeated network requests.
- Repeated query embedding generation.
- Repeated document extraction.
- Large local caches.

Ordinary Lantern searches must not incur additional Desktop Helper network requests.

Report actual measured results.

## 74. Branding and Accessibility

Reuse UX-3 Lantern branding.

Include:

- Lantern application icon.
- Consistent product name.
- Appropriate confirmation dialog styling.
- Clear operation descriptions.
- Readable paths and source locations.
- English and Japanese localization where practical.

Ensure the local confirmation interface supports:

- Keyboard navigation.
- Visible focus.
- Explicit confirmation.
- Explicit cancellation.
- Readable Unicode paths.
- Appropriate operating system accessibility conventions.

Do not automatically select destructive or unsafe actions.

## 75. Documentation Updates

Update English and Japanese documentation.

Suggested structure:

```text
docs/
    en/
        integrations/
            desktop-helper.md
        administration/
            desktop-integration.md

    ja/
        integrations/
            desktop-helper.md
        administration/
            desktop-integration.md
```

Document:

- Desktop Helper overview.
- Windows installation.
- Linux installation.
- Trusted server configuration.
- Local root approval.
- Source root mappings.
- Legacy path mappings.
- UNC network shares.
- Open Original.
- Reveal in Folder.
- Open in Editor.
- VS Code integration.
- Source location navigation.
- Launch ticket security.
- Local confirmation behavior.
- Supported file formats.
- Supported operating systems.
- Browser compatibility.
- TLS requirements.
- Troubleshooting.
- Upgrade procedures.
- Uninstallation.

Clearly explain that native original-file access uses the desktop user's operating system permissions.

Explain that opening an original document differs from downloading a copy.

Explain that Lantern cannot guarantee native page or slide navigation for every application.

Update README and MkDocs navigation.

Do not publish real private network addresses or live launch tickets in examples.

## 76. GitHub Actions Integration

Extend the existing CI and release workflows.

Build appropriate Desktop Helper artifacts independently from Lantern Server packages.

Requirements:

- Windows build.
- Linux build.
- Supported architecture packaging.
- Automated unit tests.
- Protocol integration tests.
- Installation script validation.
- Package content verification.
- Checksum generation where appropriate.
- Release artifact publication.

Preserve existing Lantern Server release generation.

Do not require GUI desktop environments for ordinary headless CI tests.

Use launcher test doubles for deterministic tests.

Run actual GUI activation tests in explicitly supported environments.

Clearly report untested desktop environments.

Do not weaken existing release smoke tests.

## 77. Production Release Verification

Verify actual published Lantern Server and Desktop Helper packages.

Do not force ASPNETCORE_ENVIRONMENT=Development.

Verify:

1. Lantern starts with Desktop Integration disabled by default.
2. Ordinary Keyword Search remains functional.
3. Ordinary Hybrid Search remains functional.
4. Existing Document Preview remains functional.
5. Existing Matching Passages remain functional.
6. Desktop activation controls follow effective permissions.
7. Explicitly enabled integration can issue valid tickets.
8. Tickets expire correctly.
9. Tickets cannot be replayed.
10. Unauthorized documents cannot be activated.
11. Trusted server validation works.
12. Local root restrictions work.
13. Invalid and malicious paths are rejected.
14. Native application confirmation works.
15. Authorized original files can be opened.
16. Explorer or file manager integration works where supported.
17. VS Code line navigation works.
18. Existing browser fallback actions remain functional.
19. No permanent Helper process is required.
20. No local listening service is introduced.
21. Windows package installation succeeds.
22. Linux package installation succeeds in supported environments.
23. Uninstallation removes owned registrations.
24. Existing Lantern Server installations remain compatible.

Preserve release package publication and existing mandatory verification.

## 78. Suggested Source Organization

The following structure is illustrative:

```text
src/
    Lantern.DesktopHelper/
        Program.cs

        Activation/
            ActivationRequest.cs
            ActivationUriParser.cs
            ActivationHandler.cs

        Protocol/
            LaunchDescriptor.cs
            LaunchTicketClient.cs

        Configuration/
            TrustedServerProfile.cs
            SourceRootMapping.cs
            HelperConfigurationStore.cs

        Security/
            LocalPathValidator.cs
            LaunchPolicy.cs

        Launching/
            INativeApplicationLauncher.cs
            WindowsApplicationLauncher.cs
            LinuxApplicationLauncher.cs

        Editors/
            IEditorLauncher.cs
            VisualStudioCodeLauncher.cs

        Confirmation/
            IUserConfirmation.cs

        Installation/
            WindowsProtocolRegistration.cs
            LinuxProtocolRegistration.cs

    Lantern.Web/
        Endpoints/
            DesktopLaunchEndpoints.cs

        Services/
            Desktop/
                LaunchTicketService.cs
                DesktopAccessPolicy.cs
                LaunchDescriptorFactory.cs

        Components/
            Search/
                DesktopDocumentActions.razor

tests/
    Lantern.DesktopHelper.Tests/

    Lantern.IntegrationTests/
        Desktop/

scripts/
    desktop-helper/
        install.ps1
        uninstall.ps1
        install.sh
        uninstall.sh

docs/
    en/
        integrations/
            desktop-helper.md

    ja/
        integrations/
            desktop-helper.md
```

Adapt names and structure to actual repository conventions.

Share narrow protocol models where practical.

Do not make the Helper depend on the entire Lantern Server application or database infrastructure.

Do not create every suggested abstraction unless it has a clear responsibility.

## 79. Backward Compatibility

Existing Lantern installations must remain functional without installing the Desktop Helper.

Preserve:

- Existing document databases.
- Existing document identifiers.
- Existing search indexes.
- Existing embeddings.
- Existing crawler definitions.
- Existing administrator credentials.
- Existing document access policies.
- Existing search configuration.
- Existing preview configuration.
- Existing MCP configuration.
- Existing browser routes.

Do not require recrawling.

Do not require reindexing.

Do not regenerate embeddings.

If stable source root identities require metadata enrichment, use a controlled non-destructive update.

If current metadata is insufficient, provide a safe unsupported-state fallback.

Do not fabricate source mappings.

## 80. Preserve Existing Features

Do not regress:

- UX-1 query-aware snippets.
- UX-2 Hybrid Search relevance.
- UX-3 Lantern branding.
- UX-4 Document Access API.
- UX-5 Document Preview.
- UX-6 Source Location.
- UX-7 Multiple Matching Passages.
- Integration-1 Native MCP integration.
- Keyword Search.
- Hybrid Search.
- Document-level deduplication.
- Category filtering.
- Pagination.
- Existing document title links.
- Browser preview.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing authentication.
- Existing crawler scheduling.
- English and Japanese localization.

MCP integration must not automatically gain the ability to issue desktop launch tickets.

## 81. Non-Goals

The following items are outside the scope of UX-8:

- Permanent background agent.
- Local HTTP server.
- Shared IPC daemon.
- Browser extension.
- Full desktop search application.
- Remote command execution.
- Remote desktop control.
- Remote process administration.
- Arbitrary executable launching.
- Arbitrary script execution.
- Automatic application installation.
- Automatic network-share mounting.
- Server-to-client file synchronization.
- Automatic file downloading.
- Document editing inside the Helper.
- Office macro automation.
- Mandatory Microsoft Office integration.
- Mandatory LibreOffice integration.
- Full PDF Viewer implementation.
- Full source code editor.
- Automatic native application configuration.
- macOS support.
- Custom MCP desktop execution tools.
- Search engine replacement.
- Embedding model replacement.
- Mandatory index rebuilding.
- Embedding regeneration.

## 82. Prohibited Workarounds

Do not:

- Accept arbitrary filesystem paths from activation URIs.
- Accept arbitrary network destinations from activation URIs.
- Accept arbitrary executable commands from Lantern Server.
- Execute shell command strings.
- Invoke arbitrary scripts.
- Register an unrestricted command execution protocol.
- Automatically trust unknown Lantern servers.
- Disable TLS certificate validation.
- Forward tickets to redirected untrusted endpoints.
- Reuse administrative API keys for Helper authentication.
- Store long-lived credentials in activation URIs.
- Allow unrestricted or reusable launch tickets.
- Allow launch tickets to authorize multiple unrelated operations.
- Bypass document access policies.
- Bypass local root restrictions.
- Automatically approve network shares.
- Automatically access untrusted UNC paths.
- Launch executable or shortcut files through generic file associations.
- Disable operating system security mechanisms.
- Elevate Helper privileges during ordinary operation.
- Silently bypass local user confirmation.
- Automatically download documents instead of opening originals.
- Introduce an always-running service solely for activation.
- Claim successful native opening without observable evidence.
- Force Development mode.
- Disable existing security or release tests.
- Fabricate compatibility or performance results.

## 83. Acceptance Criteria

UX-8 is complete when:

### Desktop Helper

- [ ] An independently distributable Desktop Helper is available.
- [ ] Windows activation works.
- [ ] Linux activation works in documented supported environments.
- [ ] No permanently running Helper process is required.
- [ ] No local listening HTTP service is required.
- [ ] Ordinary use does not require administrator privileges.

### Activation Protocol

- [ ] The Lantern custom URI scheme is registered.
- [ ] Activation URIs are strictly validated.
- [ ] Only explicitly trusted servers can be contacted.
- [ ] Arbitrary paths cannot be supplied through activation URIs.
- [ ] Arbitrary commands cannot be supplied through activation URIs.
- [ ] Unsupported protocol versions are rejected safely.

### Launch Tickets

- [ ] Authorized ticket issuance works.
- [ ] Ticket redemption works.
- [ ] Tickets are short-lived.
- [ ] Tickets are single-use.
- [ ] Concurrent replay is prevented.
- [ ] Revoked permissions are handled safely.
- [ ] Ticket contents are not exposed in ordinary logs.

### Local Filesystem Security

- [ ] Explicit local root approval works.
- [ ] Source root mapping works.
- [ ] Cross-platform path mapping works.
- [ ] Approved UNC paths are supported.
- [ ] Path traversal is prevented.
- [ ] Symlink and junction escapes are rejected.
- [ ] Unapproved executable activation is rejected.
- [ ] The desktop user's operating system permissions remain authoritative.

### Native Application Integration

- [ ] Authorized original documents can be opened.
- [ ] Windows Explorer integration works.
- [ ] Linux file manager integration works where supported.
- [ ] Containing-directory navigation works.
- [ ] VS Code source line navigation works.
- [ ] Unsupported native location navigation has predictable fallback behavior.
- [ ] Local confirmation is enforced.
- [ ] User cancellation prevents application launching.

### Lantern Integration

- [ ] Search results expose appropriate desktop actions.
- [ ] Document Preview exposes appropriate desktop actions.
- [ ] Matching Passages can activate their own source locations.
- [ ] Existing browser document actions remain functional.
- [ ] Existing search behavior remains unchanged.
- [ ] Desktop integration remains disabled by default.
- [ ] Anonymous ticket issuance requires explicit approval.

### Distribution and Verification

- [ ] Windows installation works.
- [ ] Linux installation works in supported environments.
- [ ] Uninstallation removes owned registrations.
- [ ] Existing configuration survives supported upgrades.
- [ ] Security regression tests pass.
- [ ] Performance measurements are recorded.
- [ ] Existing Lantern Server release verification succeeds.
- [ ] English and Japanese documentation is updated.

Do not report UX-8 as complete if the Helper can be used to execute arbitrary commands, access unapproved local paths, contact untrusted servers, or bypass existing authorization.

## 84. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented Desktop Helper capabilities.
- Supported platforms.
- Selected implementation technology.
- Main usability improvements.
- Main security decisions.
- Remaining limitations.

### Desktop Helper Architecture

- Project structure.
- Process lifecycle.
- Platform abstraction strategy.
- Native application launching.
- Editor integration.
- Confirmation interface.

### Activation Protocol

- Custom URI format.
- Windows registration.
- Linux registration.
- Protocol versioning.
- Browser compatibility.
- Malformed URI handling.

### Launch Ticket Security

- Ticket generation.
- Ticket lifetime.
- Ticket storage.
- Ticket redemption.
- Atomic replay prevention.
- Authorization revalidation.
- Rate limiting.
- Audit logging.

### Trusted Server and Filesystem Security

- Trusted server configuration.
- TLS validation.
- Source root mapping.
- Cross-platform mapping.
- UNC policy.
- Local root containment.
- Symlink and junction handling.
- Native application argument handling.
- Residual security limitations.

### Lantern Integration

- Search result actions.
- Document Preview integration.
- Source Location integration.
- Matching Passages integration.
- Administration configuration.
- Browser fallback behavior.

### Native Application Compatibility

Provide a verification table:

| Platform | Application | Operation | Verified | Limitations |
|---|---|---|---|---|
| Windows | Default PDF Viewer | Open Original | Result | Details |
| Windows | Explorer | Reveal File | Result | Details |
| Windows | VS Code | Open at Line | Result | Details |
| Windows | Office application | Open Original | Result | Details |
| Linux | Default document viewer | Open Original | Result | Details |
| Linux | File manager | Reveal File | Result | Details |
| Linux | VS Code | Open at Line | Result | Details |

Clearly identify unavailable or untested applications.

### Security Verification

- Activation input validation.
- Ticket security tests.
- Authorization tests.
- Path containment tests.
- Network-share security tests.
- Command injection prevention tests.
- Confirmation policy tests.
- Credential exposure tests.

### Performance

Report measured:

- Helper startup time.
- Ticket issuance latency.
- Ticket redemption latency.
- Path validation time.
- Confirmation initialization time.
- Native application invocation overhead.
- Peak memory usage.
- Published package size.

### Release Integration

- Modified files.
- New configuration settings.
- Windows package contents.
- Linux package contents.
- Installation verification.
- Uninstallation verification.
- Upgrade verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify remaining limitations and possible future enhancements.

Potential follow-up topics:

- Additional editor adapters.
- Optional PDF page navigation adapters.
- Optional presentation slide navigation.
- Authenticated desktop device pairing.
- macOS support.
- Additional enterprise installation mechanisms.

Clearly distinguish verified implementation results, design decisions, assumptions, unsupported scenarios, and untested environments.

Never fabricate implementation results, native application compatibility, security guarantees, or performance measurements.
