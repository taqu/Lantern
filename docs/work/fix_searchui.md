# Lantern UX-4 — Direct Document Access from Search Results

## 1. Objective

Enhance Lantern by allowing users to open or download source documents directly from search results.

Currently, filesystem search results only provide clipboard operations for copying file paths and directory paths. Users must manually paste these paths into their operating system to access the original documents.

Introduce a secure Document Access API and integrate it into the existing search result interface.

The intended user experience is similar to conventional web search engines: clicking a search result title should provide direct access to the corresponding document.

## 2. Functional Requirements

Implement the following functionality:

- Clickable document titles for accessible filesystem documents.
- Direct links to original URLs for web documents.
- Browser-based viewing of supported document formats.
- Downloading of unsupported inline-viewing formats.
- Configurable document access restrictions.
- Preservation of existing Copy Path, Copy Dir, and Copy URL operations.
- Consistent integration with the existing Lantern visual identity.

Do not require additional client-side software.

## 3. Inspect the Existing Implementation

Before implementing the feature, inspect:

- Document database and entity models.
- Canonical document identifiers.
- Document and chunk relationships.
- Filesystem and web crawler implementations.
- Crawler configuration models.
- SearchService.
- SearchPageItem and related result models.
- Search result Razor components.
- Existing clipboard functionality.
- Authentication and authorization.
- Application configuration.
- Existing theme and icon components.
- Release packaging and smoke tests.

Reuse existing models, services, and infrastructure wherever possible.

Do not introduce a second document identity system.

## 4. Document Access Configuration

Introduce the following configuration structure, unless equivalent configuration already exists:

```json
{
  "DocumentAccess": {
    "Enabled": false,
    "AllowInlinePreview": true,
    "AllowDownload": true
  }
}
```

Configuration semantics:

| Property | Default | Description |
|---|---|---|
| Enabled | false | Enables HTTP-based document access |
| AllowInlinePreview | true | Allows supported documents to be viewed inline |
| AllowDownload | true | Allows documents to be delivered as attachments |

Requirements:

- Document access must be disabled by default.
- Existing installations must remain functional without configuration changes.
- Development and Production must use consistent defaults.
- Configuration must be included in distributed release packages.
- Configuration changes must follow the existing options architecture.
- Document access must not depend on ASPNETCORE_ENVIRONMENT.

When document access is disabled, existing clipboard functionality must remain available.

## 5. Crawler-Level Access Policy

Introduce a crawler-level document delivery permission if an equivalent mechanism does not already exist.

For example:

```json
{
  "AllowDocumentAccess": false
}
```

Add the corresponding setting to the existing crawler administration interface.

Requirements:

- Existing crawlers must default to document access disabled.
- Administrators must explicitly approve sources for document delivery.
- Global document access configuration must take precedence.
- Source-level permissions must be enforced by the backend.
- Changing a crawler's access policy must not require regenerating embeddings.
- Changing a crawler's access policy should not require rebuilding the search index.

Do not assume that permission to search a document automatically grants permission to retrieve its original file.

If Lantern does not currently implement per-user document authorization, explicitly document that approved crawler roots are shared according to the configured application access policy.

Do not silently expose documents using the broader filesystem permissions of the Lantern service account.

## 6. Document Access API

Implement the following conceptual endpoints:

```http
GET /documents/{documentId}/open

GET /documents/{documentId}/download
```

Use existing routing conventions where appropriate.

### 6.1 Open Endpoint

The endpoint must:

1. Resolve the canonical document identifier.
2. Check global document access configuration.
3. Check applicable source and user permissions.
4. Resolve the registered source file.
5. Validate its filesystem location.
6. Determine the appropriate response type.
7. Stream the file to the browser.

Return an inline response for supported formats.

For unsupported inline formats, return an attachment only when downloading is permitted.

### 6.2 Download Endpoint

The endpoint must:

- Perform the same authorization and filesystem validation.
- Return the file as an attachment.
- Preserve the original filename.
- Support Unicode filenames.
- Stream the original file without unnecessary conversion.

Both endpoints must be read-only.

## 7. Document Access Service

Introduce a dedicated service responsible for document retrieval.

A suggested name is:

```csharp
DocumentAccessService
```

The service should be responsible for:

- Canonical document lookup.
- Source resolution.
- Access policy evaluation.
- Filesystem validation.
- Content type determination.
- File stream creation.
- Error classification.

Keep document access logic separate from Razor components.

Conceptual architecture:

```text
Search Result
    |
    v
Document Access Endpoint
    |
    v
Document Access Service
    |
    +-- Document Repository
    +-- Authorization Policy
    +-- Crawler Access Policy
    +-- Filesystem Validation
    |
    v
Read-Only File Stream
```

Adapt the implementation to the existing dependency injection and application service architecture.

## 8. Canonical Document Identity

Use the canonical source document identifier in all document access URLs.

Do not use individual chunk identifiers as source document identifiers.

Multiple matching chunks belonging to the same document must resolve to the same document access URL.

Never accept arbitrary filesystem paths from HTTP clients.

The following endpoint design is prohibited:

```http
GET /documents/open?path=D:\Documents\example.pdf
```

Document identifiers must not be treated as authorization tokens.

The backend must independently validate access on every request.

## 9. Filesystem Security

Implement strict filesystem containment validation.

Ensure that resolved files belong to explicitly authorized crawler roots.

Handle:

- Windows absolute paths.
- Linux absolute paths.
- UNC network paths.
- Relative paths.
- Parent directory traversal.
- Mixed path separators.
- Platform-specific case sensitivity.
- Symbolic links.
- Windows junctions.
- Reparse points.
- Windows device paths.
- Alternate data streams.
- Invalid filesystem objects.

Do not use a naive string-prefix comparison to validate directory containment.

For example, authorization for:

```text
D:\Documents
```

must not implicitly authorize:

```text
D:\DocumentsBackup
```

Validate the effective filesystem target, including relevant symbolic links and junctions.

Minimize time-of-check/time-of-use risks between validation and opening the file.

Reject ambiguous filesystem targets when safe validation cannot be guaranteed.

Never expose Lantern configuration files, secret storage, administrator credentials, application databases, private keys, or operating system resources.

Do not expose crawler directories through unrestricted static file middleware.

## 10. Authentication and Authorization

Apply document access authorization independently of search result visibility.

The implementation must distinguish between:

- Search permission.
- Metadata visibility.
- Original document retrieval permission.

Preserve existing application authentication and authorization behavior.

For network-share documents, do not assume that the Lantern service account represents the browser user's filesystem identity.

If per-user ACL enforcement is unavailable, restrict delivery to explicitly approved shared sources and clearly document this limitation.

Authorization must be enforced for:

- Open requests.
- Download requests.
- HTTP range requests.
- Conditional requests.

Do not rely on hiding UI links as a security mechanism.

Use fail-closed behavior whenever authorization cannot be established.

## 11. Supported File Formats

Use a conservative allowlist for inline viewing.

### 11.1 Inline Viewing

Support the following formats where safe:

| Extension | Content Type |
|---|---|
| .pdf | application/pdf |
| .png | image/png |
| .jpg, .jpeg | image/jpeg |
| .gif | image/gif |
| .webp | image/webp |
| .txt | text/plain |
| .md | text/plain |
| .c, .cpp, .h, .hpp | text/plain |
| .cs | text/plain |
| .hlsl, .glsl | text/plain |
| .py | text/plain |
| .rs | text/plain |
| .go | text/plain |
| .java | text/plain |
| .js, .ts | text/plain |

Only display text-based formats inline when their encoding and response handling are safe.

Do not render source code or Markdown as executable HTML.

### 11.2 Attachment Delivery

Deliver the following formats as attachments when downloading is permitted:

- DOC and DOCX.
- XLS and XLSX.
- PPT and PPTX.
- ODT, ODS, and ODP.
- ZIP and other archives.
- HTML.
- SVG.
- Unsupported document formats.

Unknown or potentially active formats must use a conservative response content type.

Do not add server-side Office document conversion.

### 11.3 Active Content Protection

Prevent untrusted documents from executing active content within the Lantern application origin.

In particular:

- Do not serve arbitrary HTML as inline HTML.
- Do not serve untrusted SVG as inline SVG.
- Do not execute JavaScript documents.
- Do not rely solely on filename extensions to establish safe content.

Evaluate whether inline PDF delivery is appropriate for the deployment security model. Use attachment delivery or an isolated serving origin when safe inline handling cannot be established.

## 12. HTTP Response Handling

Use ASP.NET Core's existing file response infrastructure.

Support appropriate response headers:

```http
Content-Type
Content-Disposition
Content-Length
X-Content-Type-Options: nosniff
Cache-Control
```

Use framework-provided Content-Disposition construction to prevent filename-based header injection.

Requirements:

- Preserve Japanese and other Unicode filenames.
- Do not expose absolute server paths in HTTP headers.
- Avoid public caching of internal documents.
- Apply authorization before processing conditional requests.
- Do not permit shared caches to retain protected documents by default.

If downloading is disabled, the open endpoint must not silently return an attachment.

Document that users may still save content already delivered through inline viewing.

## 13. Streaming and Range Requests

Stream files directly from their registered source locations.

Do not load complete documents into memory.

Support HTTP range requests where appropriate, particularly for PDF documents.

Use framework-provided range handling rather than implementing a custom range parser.

Ensure:

- Efficient handling of large files.
- Correct partial responses.
- Correct handling of invalid ranges.
- Cancellation when clients disconnect.
- Proper stream disposal.
- Bounded memory usage.
- Correct concurrent access behavior.

Do not create temporary copies of files unless strictly necessary.

## 14. Search Result Model

Extend the existing search result model with document access information.

The following model is illustrative:

```csharp
public sealed record DocumentAccessInfo(
    bool CanOpen,
    bool CanDownload,
    string? OpenUrl,
    string? DownloadUrl
);
```

Preserve all existing search result properties.

Generate application-relative URLs using the existing routing infrastructure.

Support reverse proxies and configured application path bases.

Do not hardcode localhost, development ports, or server hostnames.

Avoid additional filesystem checks or database queries for every displayed search result.

UI capability flags are presentation hints only and must not replace endpoint authorization.

## 15. Search Result UI

Integrate document access into the existing Lantern search result component.

### 15.1 Document Titles

When document access is available, render the document title as a hyperlink.

Clicking the title should:

- Open supported documents in a new browser tab.
- Download attachment-only documents when permitted.
- Preserve the current search results page.

When document access is disabled or unauthorized, display the title as ordinary text.

Do not display intentionally broken links.

### 15.2 Source Paths

Continue displaying the original source path below the title.

For example:

```text
D:\Documents\Rendering\LightProbe.pdf
```

Do not replace the visible source path with an internal API URL.

Long paths must wrap or truncate gracefully without breaking the page layout.

### 15.3 Document Actions

Use compact actions consistent with the existing Lantern design system.

Available actions may include:

- Download.
- Copy Path.
- Copy Dir.

Avoid a redundant Open File action when the title already provides the same operation.

Avoid a redundant Download action when clicking an attachment-only document title already initiates the same download, unless there is a clear usability benefit.

### 15.4 Icons

Reuse the existing Lantern icon system.

Use appropriate icons to distinguish:

- Inline document viewing.
- File download.
- External web links.
- Clipboard operations.

Provide accessible labels and tooltips for icon-only actions.

### 15.5 Themes

Preserve the existing Lantern themes:

- Light.
- Dark.
- System.

Use existing CSS design tokens.

Do not reintroduce default Blazor branding.

## 16. Web Search Results

For web documents, use the original source URL as the result title hyperlink.

Requirements:

- Preserve Copy URL.
- Support HTTP and HTTPS URLs.
- Reject unsafe URL schemes.
- Use appropriate isolation attributes when opening new tabs.
- Preserve the original destination URL.

Do not proxy arbitrary external URLs through Lantern.

Do not introduce a generic server-side URL-fetching endpoint.

## 17. Preserve Clipboard Functionality

Preserve all existing clipboard operations.

Copy Path must return the original filesystem path:

```text
D:\Documents\Rendering\LightProbe.pdf
```

It must not return:

```text
/documents/123/open
```

Copy Dir must return the original parent directory.

Copy URL must return the original web document URL.

Preserve existing clipboard success and failure feedback.

Clipboard functionality must remain available when HTTP document access is disabled.

## 18. Browser Restrictions

Do not use file:// URLs as the primary document access mechanism.

Standard browsers restrict local filesystem navigation from HTTP and HTTPS pages.

Do not attempt to bypass these browser security restrictions.

The following functionality is deferred:

- Custom lantern:// URI handlers.
- Desktop helper applications.
- Browser extensions.
- Direct operating system application launching.
- Opening Windows Explorer remotely.
- Enterprise browser policy automation.

The Document Access API must work without any additional client-side installation.

## 19. Error Handling

Implement predictable error responses.

| Scenario | Expected behavior |
|---|---|
| Document access disabled | Access rejected |
| Unknown document ID | Not found |
| Unauthorized document | Access rejected |
| Crawler access disabled | Access rejected |
| Source file deleted | Not found or unavailable |
| Network share unavailable | Controlled unavailable response |
| Invalid filesystem target | Access rejected |
| Unsupported preview format | Attachment when permitted |
| Invalid range request | Appropriate range error |
| Unexpected I/O failure | Controlled server error |

Use appropriate HTTP status codes.

Avoid disclosing protected document existence when necessary.

Do not expose internal exceptions, filesystem details, or credentials to ordinary users.

Preserve Production error handling.

## 20. Logging

Use the existing structured logging infrastructure.

Record appropriate diagnostic information:

- Document identifier.
- Requested operation.
- Authorization outcome.
- Filesystem validation outcome.
- Response status.
- Request duration.

Avoid logging:

- File contents.
- Credentials.
- Secret values.
- Sensitive absolute paths by default.

Avoid excessive logging for clients issuing multiple range requests.

## 21. Backward Compatibility

The enhancement must not require existing users to reconfigure Lantern.

Preserve:

- Existing crawler definitions.
- Existing document identifiers.
- Existing search indexes.
- Existing embeddings.
- Existing administrator credentials.
- Existing search settings.
- Existing clipboard operations.

If a database migration is necessary, use the existing migration infrastructure.

New document access permissions must default to disabled for existing crawler records.

Do not automatically expose previously indexed documents.

Do not automatically rebuild or delete existing indexes.

## 22. Preserve Search Functionality

Do not modify the existing search algorithms.

Preserve:

- Keyword Search.
- Hybrid Search.
- Configured relevance thresholds.
- Search mode selection.
- Search mode persistence.
- Query-aware snippets.
- Keyword highlighting.
- Document-level deduplication.
- Category filtering.
- Pagination.
- Existing result counts.
- English and Japanese localization.

Document access must be independent of embedding availability.

Do not generate additional embeddings to create document links.

## 23. Automated Tests

Add tests using the existing test infrastructure.

### Functional Tests

- Document access disabled by default.
- Authorized PDF inline delivery.
- Authorized text file delivery.
- Authorized Office document download.
- Unicode filename preservation.
- Filenames containing spaces.
- Deleted source file.
- Unknown document identifier.
- Windows filesystem paths.
- Linux filesystem paths.
- Authorized UNC paths where test infrastructure supports them.
- Multiple matching chunks resolving to one canonical document.
- Web result title linking to the original URL.
- Existing clipboard operations.

### Security Tests

- Unauthorized endpoint access.
- Anonymous access without explicit permission.
- Modified document identifiers.
- Arbitrary path injection.
- Directory traversal.
- Encoded traversal.
- Sibling directory containment.
- Symbolic links escaping allowed roots.
- Windows junctions escaping allowed roots.
- Restricted application files.
- Secret storage files.
- Unsafe filesystem object types.
- Malicious HTML and SVG.
- MIME confusion.
- Unsafe URL schemes.
- Filename-based HTTP header injection.
- Unauthorized range requests.

Test the actual endpoints, not only UI visibility.

### Streaming Tests

- Large file streaming.
- Valid HTTP ranges.
- Invalid HTTP ranges.
- Interrupted downloads.
- Concurrent requests.
- Proper stream disposal.
- Bounded memory consumption.

### UI Regression Tests

- Clickable titles when access is permitted.
- Plain text titles when access is disabled.
- Correct document action visibility.
- Existing clipboard functionality.
- Search state preservation.
- Keyword and Hybrid mode switching.
- Highlighted snippets.
- Light and dark theme compatibility.
- Long path handling.

## 24. Production Release Verification

Verify the feature using the actual published release package.

Test both Windows and Linux.

Do not force:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify:

1. Existing search functionality works with document access disabled.
2. Existing clipboard operations remain functional.
3. Document access can be explicitly enabled.
4. Approved crawler documents can be accessed.
5. Unapproved crawler documents cannot be accessed.
6. PDFs can be viewed when permitted.
7. Office documents can be downloaded.
8. Japanese filenames are preserved.
9. Files outside approved roots cannot be retrieved.
10. Search state is preserved when documents are opened.
11. Existing indexes remain usable.
12. No external presentation resources are required.

Extend the existing release smoke test with deterministic document access coverage.

Preserve all existing mandatory release validation steps.

Do not weaken release tests to accommodate the new feature.

## 25. Documentation

Update English and Japanese documentation.

Include:

- Document access overview.
- Configuration reference.
- Crawler-level access settings.
- Inline viewing behavior.
- Download behavior.
- Supported file formats.
- Browser restrictions.
- Network-share behavior.
- Authorization limitations.
- Service account security implications.
- Troubleshooting.
- Reverse proxy considerations.

Clearly explain that downloading a document creates a local copy and does not open the original file for editing.

Document whether configuration changes require an application restart.

Update relevant search result screenshots.

## 26. Non-Goals

The following items are outside the scope of this phase:

- Desktop helper application.
- Custom URI protocol.
- Browser extensions.
- File uploads.
- Document editing.
- File deletion or modification.
- Server-side Office conversion.
- LibreOffice integration.
- Full document preview panels.
- PDF page-level navigation.
- Source code line-level navigation.
- Search ranking changes.
- Embedding model changes.
- Index schema redesign.
- Authentication architecture replacement.
- Frontend framework replacement.

Keep the implementation focused on secure document access.

## 27. Acceptance Criteria

The task is complete when:

1. Accessible filesystem document titles are clickable.
2. Web document titles link to their original URLs.
3. Supported documents can be viewed inline.
4. Other permitted documents can be downloaded.
5. Original filenames are preserved.
6. Large documents are streamed efficiently.
7. Document access uses canonical document identifiers.
8. Arbitrary filesystem paths cannot be requested.
9. Unauthorized files cannot be retrieved.
10. Document access is disabled by default.
11. Existing crawlers are not automatically exposed.
12. Existing clipboard operations remain available.
13. Existing search behavior remains unchanged.
14. Existing Lantern branding is preserved.
15. Light and dark themes remain functional.
16. Existing installations remain compatible.
17. Functional and security regression tests pass.
18. Windows and Linux Production release packages are verified.
19. English and Japanese documentation is updated.

## 28. Implementation Report

Provide a final implementation report containing:

- Implementation summary.
- Selected endpoint architecture.
- Configuration changes.
- Crawler access policy.
- Document identity resolution.
- Authorization strategy.
- Filesystem containment strategy.
- Symbolic link and reparse point handling.
- Content type and response policy.
- Streaming implementation.
- Search result UI changes.
- Before-and-after screenshots.
- Modified files.
- Database migration requirements.
- Index migration requirements.
- Functional test results.
- Security test results.
- Performance measurements.
- Windows and Linux release verification results.
- Remaining limitations.
- Recommended future enhancements.

Clearly distinguish verified implementation results from assumptions and untested scenarios.
