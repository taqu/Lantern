# Lantern UX-5 — Document Preview and Contextual Viewing

## 1. Objective

Improve the Lantern search experience by allowing users to inspect document content directly within the search results page.

UX-4 introduced direct document access through document title links, browser-based viewing, and file downloads.

UX-5 introduces an integrated document preview panel that allows users to evaluate search results without repeatedly leaving the search interface or downloading source documents.

The preview experience must prioritize relevant content, source attribution, responsiveness, security, and local operation.

Preserve Lantern's existing lightweight and on-premises architecture.

Do not introduce mandatory document conversion services or external AI dependencies.

If document preview functionality has already been partially implemented, inspect and reuse the existing implementation.

## 2. Design Principles

The implementation must follow these principles:

- Allow users to inspect documents without leaving search results.
- Display actual document content rather than generated summaries.
- Prefer the passage responsible for the search result.
- Reuse existing extracted and indexed content.
- Reuse the Document Access API implemented in UX-4.
- Preserve document-level authorization.
- Treat all document content as untrusted.
- Support English and Japanese technical documents.
- Preserve Lantern branding and themes.
- Avoid unnecessary file downloads.
- Avoid repeated document extraction.
- Maintain low search and preview latency.
- Support offline operation.
- Avoid mandatory index rebuilding or embedding regeneration.

A preview must not become an alternative path for bypassing existing document access restrictions.

## 3. Implementation Stages

Complete UX-5 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| UX-5.1 | Existing content and document access investigation |
| UX-5.2 | Preview models, API, and service architecture |
| UX-5.3 | Native PDF and image previews |
| UX-5.4 | Extracted text and source code previews |
| UX-5.5 | Search result preview panel |
| UX-5.6 | Contextual passage and source location integration |
| UX-5.7 | Security, accessibility, and performance verification |
| UX-5.8 | Documentation and Production release integration |

Avoid unrelated architectural refactoring.

# UX-5.1 — Existing Content and Document Access Investigation

## 4. Inspect the Existing Implementation

Before making changes, inspect:

- Canonical document models.
- Document repository.
- Indexed document models.
- Chunk models.
- Document extraction pipeline.
- Extracted content persistence.
- Filesystem crawler.
- Web crawler.
- PDF extraction.
- PowerPoint extraction.
- Word extraction.
- Spreadsheet extraction.
- OpenDocument extraction.
- Source code extraction.
- Source location metadata.
- SearchService.
- Representative chunk selection.
- Document-level deduplication.
- UX-1 query-aware snippets.
- UX-2 Hybrid Search configuration.
- UX-3 branding and design tokens.
- UX-4 Document Access API.
- Existing MCP integration, if implemented.
- Authentication and authorization.
- Crawler-level access policies.
- Existing unit, integration, and browser tests.

Determine:

1. Whether complete extracted document content is persisted.
2. Whether extracted content is available independently of Meilisearch.
3. Whether individual chunks can be retrieved by canonical document identifier.
4. Whether chunk ordering is preserved.
5. Whether page, slide, worksheet, and line metadata are available.
6. Whether existing document identifiers remain stable after recrawling.
7. Whether the Document Access API already supports inline PDF and image delivery.
8. Whether indexed content and original files have different access policies.
9. Whether the application can identify stale extracted content.
10. Whether existing document content APIs can be reused safely.

Document the existing architecture before implementing new services.

Do not introduce a parallel document identity or content storage system unnecessarily.

## 5. Preview Strategy

Support two primary preview mechanisms.

### Native Preview

Use browser-supported rendering for authorized source files.

Initial formats:

- PDF.
- PNG.
- JPEG.
- GIF.
- WebP.

Native previews must reuse the existing Document Access API and its authorization policy.

### Extracted Text Preview

Use existing extracted document content or indexed passages.

Initial formats:

- TXT.
- Markdown.
- Source code.
- Microsoft Word.
- Microsoft PowerPoint.
- Microsoft Excel.
- OpenDocument formats.
- Indexed web pages.
- Other formats with available extracted text.

Extracted text previews do not need to reproduce the original document layout.

Clearly identify extracted text as such.

Do not imply that extracted text provides a visually accurate representation of the source document.

Do not require LibreOffice, Microsoft Office, or external document conversion services for this phase.

# UX-5.2 — Preview Models, API, and Service Architecture

## 6. Preview Architecture

Introduce or extend an application service responsible for retrieving authorized document preview data.

Suggested service name:

`DocumentPreviewService`

Conceptual architecture:

```text
Search Result
    |
    | Canonical Document ID
    | Representative Chunk ID
    v
Document Preview Panel
    |
    v
Document Preview Endpoint
    |
    v
Document Preview Service
    |
    +-- Document identity resolution
    +-- Preview authorization
    +-- Source metadata retrieval
    +-- Representative passage retrieval
    +-- Preview type selection
    |
    +-- Native Preview
    |       |
    |       v
    |   Existing Document Access API
    |
    +-- Extracted Text Preview
            |
            v
        Existing Content Repository
        or Authorized Index Retrieval
```

Reuse existing repositories, services, and authorization infrastructure.

Do not put preview authorization or content retrieval business logic directly inside Razor components.

Do not expose internal Meilisearch credentials to the browser.

## 7. Canonical Document Identity

Use the existing canonical source document identifier for preview requests.

Preserve the relationship between:

- Canonical document ID.
- Representative chunk ID.
- Indexed content.
- Source location.
- Original source file.
- Source URL.

A preview request must never accept an arbitrary filesystem path.

A preview request must never accept an arbitrary external URL to be fetched by the server.

A chunk identifier must not grant access to unrelated documents.

When a chunk identifier is supplied, verify that it belongs to the requested canonical document.

Do not trust source location values supplied by the browser without appropriate validation.

## 8. Preview Data Model

Introduce or extend a structured preview result model.

The following model is illustrative:

```csharp
public enum DocumentPreviewKind
{
    Pdf,
    Image,
    ExtractedText,
    SourceCode,
    Unavailable
}

public sealed record DocumentPreviewInfo(
    string DocumentId,
    string Title,
    DocumentPreviewKind Kind,
    string? NativePreviewUrl,
    DocumentSourceLocation? SourceLocation,
    IReadOnlyList<PreviewSection> Sections,
    DocumentPreviewCapabilities Capabilities
);
```

A preview section may conceptually contain:

```csharp
public sealed record PreviewSection(
    string SectionId,
    string? Heading,
    DocumentSourceLocation? SourceLocation,
    IReadOnlyList<SnippetSegment> Content,
    bool IsRepresentativePassage
);
```

Reuse the structured text segment model introduced by UX-1 where appropriate.

Do not introduce redundant source location or highlighting models.

Preserve original document metadata separately from formatted display values.

## 9. Preview Capabilities

Determine preview capabilities independently for each result.

Potential capabilities include:

- CanPreview.
- CanViewExtractedText.
- CanViewOriginal.
- CanDownload.
- CanOpenSourceUrl.
- CanNavigateSourceLocations.

These capability flags are presentation hints.

They must not replace backend authorization.

Determine capabilities efficiently without reopening every source file during ordinary search result rendering.

Avoid additional database or Meilisearch requests for every result solely to determine preview availability.

## 10. Preview Endpoints

Introduce endpoints only where existing application services or APIs are insufficient.

Suggested conceptual routes:

```http
GET /documents/{documentId}/preview

GET /documents/{documentId}/preview/sections
```

A bounded representative passage request may conceptually use:

```http
GET /documents/{documentId}/preview?chunkId={chunkId}
```

Adapt routes to existing application conventions.

Requirements:

- Use canonical document identifiers.
- Validate requested chunk ownership.
- Apply authorization on every request.
- Return structured data.
- Bound response size.
- Support cancellation.
- Handle unavailable content.
- Preserve application PathBase and reverse proxy compatibility.

Do not expose unrestricted document enumeration through preview endpoints.

Do not create an arbitrary content retrieval API.

Native file bytes must continue to be delivered through the existing Document Access API.

## 11. Preview Configuration

Introduce a minimal configuration model if equivalent settings do not already exist.

Suggested configuration:

```json
{
  "DocumentPreview": {
    "Enabled": true,
    "AllowNativePreview": true,
    "AllowExtractedTextPreview": true,
    "InitialSectionCount": 3,
    "MaxSectionsPerRequest": 10,
    "MaxCharactersPerResponse": 50000
  }
}
```

The numeric values are initial implementation candidates.

Validate them against representative technical documents and actual response sizes.

Requirements:

- Follow existing options validation conventions.
- Preserve administrator overrides.
- Use consistent defaults in Development and Production.
- Document configuration precedence.
- Document whether changes require an application restart.
- Include applicable configuration in release packages.

Enabling DocumentPreview must not implicitly enable original file delivery.

If DocumentAccess is disabled, native file previews must remain unavailable.

Extracted text preview may be enabled independently only when the existing access policy explicitly permits that content to be disclosed.

If such permission cannot be established, deny the preview.

Do not assume that permission to view a short search snippet grants permission to retrieve the complete extracted document.

# UX-5.3 — Native PDF and Image Previews

## 12. PDF Preview

Implement PDF previews using browser-supported rendering.

Reuse the existing authorized document open endpoint.

For example:

```text
/documents/{documentId}/open
```

Where a reliable PDF page number is available, construct an appropriate viewer URL.

For example:

```text
/documents/{documentId}/open#page=9
```

Requirements:

- Open the representative matching page where browser support permits.
- Preserve original PDF content.
- Support authorized HTTP range requests.
- Avoid loading the complete PDF into application memory.
- Avoid generating temporary PDF copies.
- Preserve existing access restrictions.
- Handle large PDF files.
- Handle unavailable or deleted source files.
- Handle unsupported browser PDF viewers.

Browser support for PDF fragments and embedded PDF viewers varies.

Verify actual behavior in supported browsers.

Do not claim guaranteed page navigation where the browser ignores the requested page fragment.

Provide a fallback action to open the PDF in a separate tab when permitted.

Do not introduce server-side PDF rasterization as a mandatory feature.

## 13. PDF Viewer Selection

Prefer the browser's native PDF viewer for the initial implementation.

Evaluate:

- Embedded browser PDF rendering.
- Separate-tab PDF rendering.
- Range request behavior.
- Content Security Policy compatibility.
- Browser support.
- Source page navigation.
- Offline operation.

If a dedicated PDF viewer library is necessary, justify the dependency separately.

Any viewer library must:

- Be locally bundled.
- Have an appropriate license.
- Work without external network access.
- Preserve existing authorization.
- Avoid unnecessarily increasing release package size.

Do not use externally hosted PDF viewers.

Do not send private documents to online conversion or preview services.

## 14. Image Preview

Support browser-native image previews for authorized raster image formats.

Initial formats:

- PNG.
- JPEG.
- GIF.
- WebP.

Requirements:

- Preserve aspect ratio.
- Fit within the preview panel.
- Avoid layout overflow.
- Support large images without unnecessary application-side buffering.
- Display an appropriate unavailable state when image loading fails.
- Reuse existing document content type validation.
- Preserve original file authorization.

Do not render untrusted SVG as active content in the Lantern application origin.

Do not fetch remote image URLs solely because they appear in indexed document content.

# UX-5.4 — Extracted Text and Source Code Previews

## 15. Extracted Text Retrieval

Reuse previously extracted content whenever possible.

Preferred retrieval order:

1. Existing authorized extracted content repository.
2. Existing persisted document sections.
3. Authorized indexed chunks.
4. Existing on-demand extraction infrastructure, only when explicitly justified.

Do not reread and reparse the entire original document every time a user opens a preview.

Do not recrawl web pages when displaying previews.

Do not generate new embeddings for preview requests.

Do not perform semantic search again solely to retrieve a known representative chunk.

If only indexed chunks are available, retrieve them using trusted canonical document metadata and bounded requests.

Do not expose privileged Meilisearch document retrieval credentials to the browser.

## 16. Microsoft Word and OpenDocument Text Preview

Support extracted text previews for:

- DOC.
- DOCX.
- ODT.
- Other supported word-processing formats.

Display available information such as:

- Document title.
- Section headings.
- Paragraphs.
- Lists represented as text.
- Representative matching passage.

Preserve paragraph boundaries where available.

Clearly label the preview as extracted text.

Do not attempt to reproduce:

- Exact typography.
- Original pagination.
- Complex document layout.
- Embedded Office controls.
- Macros.
- Active document content.

Preserve the existing Open and Download actions where permitted.

## 17. PowerPoint and Presentation Preview

Support extracted text previews for:

- PPT.
- PPTX.
- ODP.

Use existing slide location metadata where reliable.

Example:

```text
Slide 9

間接光の概要

そもそも間接光って何？

光源から一度以上物体に反射して届く光
```

Requirements:

- Initially display the representative matching slide when possible.
- Display the actual slide number when available.
- Preserve available slide titles.
- Preserve meaningful extracted text ordering.
- Allow navigation to additional authorized slide sections.
- Preserve original document identity.
- Clearly identify the content as extracted slide text.

Do not display extracted text as a fabricated visual slide.

Do not generate slide thumbnails using AI.

Do not require LibreOffice conversion.

Do not infer slide numbers from chunk indexes.

If slide metadata is missing, display available extracted text without inventing a slide number.

## 18. Spreadsheet Preview

Support extracted text previews for:

- XLS.
- XLSX.
- ODS.

Use existing worksheet and row metadata where available.

Potential presentation:

```text
Worksheet: Rendering

R1: Parameter | Value
R2: Light intensity | 1.0
R3: Shadow resolution | 2048
```

When reliable structured cell data is already available, a compact read-only table may be used.

Requirements:

- Preserve worksheet names.
- Preserve available row references.
- Bound the displayed row count.
- Bound the displayed column count.
- Support horizontal overflow within the preview content area.
- Preserve Unicode content.
- Preserve original extracted values.

Do not reconstruct arbitrary spreadsheet layouts from unreliable text.

Do not execute spreadsheet formulas, macros, external references, or embedded objects.

Do not introduce a complete spreadsheet rendering engine.

## 19. Source Code Preview

Support source code previews for currently indexed programming languages.

Examples:

- C.
- C++.
- C#.
- HLSL.
- GLSL.
- Rust.
- Go.
- Python.
- Java.
- JavaScript.
- TypeScript.

Display source code using an appropriate monospace font.

Preserve:

- Indentation.
- Line breaks.
- Technical identifiers.
- Unicode text.
- Existing line number metadata.

When reliable original source line numbers are available, display the corresponding line range.

Example:

```hlsl
float3 EvaluateLighting(
    Material material,
    Light light)
{
    return EvaluateBRDF(material, light);
}
```

Basic syntax highlighting may be implemented if a compatible locally bundled solution already exists.

Syntax highlighting must not be required for completion of UX-5.

Do not introduce a complete code editor.

Do not execute source code.

Do not infer original source line numbers from cropped snippets or chunk positions.

## 20. Plain Text and Markdown Preview

Display plain text and Markdown as safe text by default.

Preserve:

- Paragraphs.
- Line breaks.
- Technical identifiers.
- Code blocks.
- Unicode content.

If rendered Markdown is already supported by a safe application component, reuse it only after verifying sanitization.

Disable raw embedded HTML and unsafe URI schemes.

Do not automatically load external resources referenced by Markdown.

Do not execute JavaScript or embedded HTML.

## 21. Web Document Preview

For indexed web pages, display previously extracted and indexed text.

Do not load arbitrary external pages inside an iframe.

Do not proxy arbitrary external websites.

Do not perform new crawler requests solely to display a preview.

Display:

- Original page title.
- Authorized source URL.
- Representative passage.
- Available surrounding context.
- Available section headings.
- Last crawled timestamp, where available.

Preserve the existing link to the original web page.

Clearly distinguish cached or indexed text from the current live web page.

If the original web page has changed since crawling, do not imply that the preview represents its current contents.

## 22. Unsupported Formats

For unsupported preview formats:

- Display a clear preview-unavailable message.
- Preserve authorized Open and Download actions.
- Preserve Copy Path and Copy Dir.
- Preserve available document metadata.
- Display an authorized representative snippet when available.

Do not attempt unsupported document conversion automatically.

A preview failure must not cause the search page itself to fail.

# UX-5.5 — Search Result Preview Panel

## 23. Search Result Preview Action

Add a compact Preview action to eligible search results.

Suggested action:

```text
Preview
```

Use the existing Lantern icon system.

A suitable icon is a document preview or panel-opening icon.

Preserve existing document actions:

- Document title link.
- Open.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.

Do not replace the existing document title navigation behavior.

Clicking Preview must open the integrated panel without navigating away from the search results page.

Only display an actionable Preview control when an appropriate preview capability is available.

Backend authorization must remain authoritative.

## 24. Desktop Preview Layout

Implement a right-side document preview panel for desktop layouts.

Conceptual layout:

```text
+------------------------------------------------------------+
| Lantern   Search query                       Search        |
| Keyword   Hybrid                                           |
+---------------------------+--------------------------------+
| Search Results            | Document Preview               |
|                           | Title                    Close |
| Document A                | Source location                |
| Relevant snippet          | Preview | Text | Info          |
| Preview  Copy Path        |                                |
|                           | Document content               |
| Document B                |                                |
| Relevant snippet          |                                |
| Preview  Copy Path        |                                |
|                           |                                |
| Document C                | Open  Download  Copy Path      |
+---------------------------+--------------------------------+
```

Requirements:

- Preserve the visible search results.
- Preserve the selected search query.
- Preserve search mode.
- Preserve filters.
- Preserve pagination.
- Preserve search result scroll position where practical.
- Clearly indicate the selected document.
- Allow the panel to be closed.
- Allow another result to replace the current preview.
- Avoid unnecessary navigation.
- Avoid layout overflow.

Use a responsive width appropriate for the current viewport.

A resizable divider may be implemented if it fits the existing UI architecture without introducing excessive complexity.

Do not require a resizable panel for the initial implementation.

## 25. Responsive Layout

For narrower browser windows, adapt the preview panel to:

- An overlay panel.
- A drawer.
- A full-width preview view.
- Another existing responsive presentation pattern.

Requirements:

- Preserve access to search results.
- Provide an accessible close action.
- Avoid horizontal page overflow.
- Preserve keyboard accessibility.
- Maintain readable Japanese and English text.
- Preserve document actions.
- Avoid obscuring important navigation controls.

Do not require a separate mobile application.

## 26. Preview Header

Display relevant document information in the preview header.

Potential fields:

- Document title.
- File type.
- Source location.
- Source category.
- Original source path or URL, where authorized.
- Close action.

Use the actual available metadata.

Do not fabricate file size, modification date, source location, or document type.

Long titles must wrap or truncate gracefully.

Use the existing Lantern typography and design tokens.

## 27. Preview Tabs

Support applicable preview tabs.

### Preview

Display native PDF or image content where authorized and supported.

For formats without native rendering, display an extracted text representation.

### Text

Display authorized extracted document text.

Prioritize the representative matching passage.

### Info

Display available document metadata.

Examples:

- Document title.
- File format.
- Source location.
- Source category.
- File size, where available.
- Last modified timestamp, where available.
- Last indexed timestamp, where available.
- Original source path or URL, where authorized.

Only display tabs that provide useful and available information.

Avoid duplicating identical content in both Preview and Text tabs.

For text-only documents, a single Content tab and an Info tab may be sufficient.

Use existing localization conventions.

## 28. Preview Footer and Actions

Provide applicable document actions.

Potential actions:

- Open in new tab.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.

Reuse UX-4 document access behavior.

Do not independently reconstruct unauthorized file delivery links.

Do not expose internal preview endpoint URLs through Copy Path.

Do not allow a preview action to bypass disabled original document access.

Maintain consistent iconography and clipboard feedback.

## 29. Preview State Management

Maintain the preview state independently of the search request state.

Track applicable state:

- Selected canonical document ID.
- Selected representative chunk ID.
- Active preview tab.
- Current source location.
- Loading state.
- Error state.

When a user selects another document:

- Cancel the previous preview request where possible.
- Load only the newly selected document.
- Prevent stale responses from replacing the latest selection.
- Preserve the search results page.

Handle rapid selection changes safely.

When the search query, search mode, filter, or result page changes, close or invalidate a preview that no longer corresponds to the current results.

Do not display stale document content as though it belongs to a newly selected result.

## 30. Loading and Error States

Implement appropriate preview states.

Support:

- Loading.
- Ready.
- Preview unavailable.
- Source file unavailable.
- Extracted content unavailable.
- Access denied.
- Unsupported format.
- Request cancelled.
- Service temporarily unavailable.

Use existing Lantern shared components where available.

Provide retry actions only when retrying is meaningful.

Do not expose internal exception details.

Do not replace the entire search page with an error when only the preview request fails.

# UX-5.6 — Contextual Passage and Source Location Integration

## 31. Representative Passage First

The default preview should focus on the passage responsible for the selected search result.

Use the representative chunk selected by the existing search pipeline.

Example:

```text
Query:
Light

Document:
CEDEC2012.pptx

Representative location:
Slide 9

Representative passage:
間接光の概要
光源から一度以上物体に反射して届く光
```

Opening the preview should display the corresponding passage or slide section when available.

Do not default to the beginning of the document when a reliable representative location exists.

Do not perform a second Hybrid Search to guess which passage caused the result.

Preserve the actual selected search hit.

## 32. Surrounding Context

Allow users to inspect nearby content when available.

For the initial request, retrieve a bounded amount of surrounding context.

Potential context includes:

- Previous paragraph.
- Following paragraph.
- Adjacent ordered chunk.
- Adjacent slide.
- Adjacent page text.
- Nearby source code lines.

Only retrieve surrounding content when the existing metadata establishes its relationship to the representative passage.

Do not assume that arbitrary neighboring chunk identifiers represent physically adjacent content.

Do not concatenate unrelated document sections.

Retrieve additional content lazily when requested.

Do not return the entire document by default.

## 33. Source Location Integration

Reuse reliable source location metadata already available in Lantern.

Examples:

| Document Type | Location |
|---|---|
| PDF | Page 9 |
| PowerPoint | Slide 79 |
| Spreadsheet | Sheet: Sheet1 |
| Source code | Lines 128–146 |
| Word | Section heading |
| Web page | Section heading |

Requirements:

- Preserve source location values.
- Keep location metadata associated with the correct content.
- Validate requested location navigation.
- Do not infer missing locations.
- Do not fabricate page or slide numbers.
- Clearly distinguish logical sections from original physical page numbers.

The dedicated UX-6 Source Location phase may extend indexing metadata in the future.

UX-5 must not require a complete source location schema redesign.

## 34. Section Navigation

When ordered source sections are available, provide simple navigation.

Potential actions:

- Previous section.
- Next section.
- Return to matching passage.
- Load more content.

Requirements:

- Navigate only within the selected authorized document.
- Preserve the representative passage reference.
- Keep response sizes bounded.
- Prevent arbitrary section enumeration outside the permitted document.
- Handle missing sections.
- Handle the first and last available section.
- Avoid loading all sections simultaneously.

Use actual source ordering rather than relying on lexical identifier ordering.

Do not introduce multiple matching passage discovery as part of this phase.

That functionality belongs to UX-7.

## 35. Keyword Highlighting

Reuse UX-1 structured highlighting.

For preview text:

- Highlight actual supported search-term matches.
- Preserve the original document wording.
- Preserve punctuation.
- Preserve Unicode text.
- Preserve technical identifiers.
- Avoid fabricated semantic highlights.

When the representative passage contains no lexical matches, display the actual related passage without artificial emphasis.

Do not claim that every highlighted term contributed independently to the final ranking.

When engine-provided highlight information is unavailable for surrounding content, use a documented conservative highlighting strategy or display the text without highlights.

Do not present application-generated literal matches as verified engine ranking evidence.

## 36. Search Mode Compatibility

Support both Keyword and Hybrid Search.

For Keyword Search:

- Prioritize the actual matching passage.
- Preserve existing query-aware highlights.

For Hybrid Search:

- Prioritize the representative retrieved chunk.
- Preserve useful cross-language semantic passages.
- Do not require a literal keyword match.
- Do not fabricate semantic explanations.

Do not modify:

- Semantic ratio.
- Ranking score threshold.
- Embedder distribution.
- Embedding model.
- Ranking rules.
- Document-level search ordering.

UX-5 is a presentation and document inspection feature, not a search relevance tuning phase.

# UX-5.7 — Security, Accessibility, and Performance

## 37. Preview Authorization

Apply authorization independently to every preview operation.

Distinguish:

- Search result visibility.
- Search snippet visibility.
- Extended extracted text access.
- Original document inline access.
- Original document download access.

These permissions are not necessarily equivalent.

Reuse existing authorization and crawler policies.

If Lantern does not currently implement fine-grained per-user document access, use explicitly approved source-sharing policies.

Do not silently inherit the broader filesystem permissions of the Lantern service account.

Apply fail-closed behavior when authorization cannot be established.

## 38. Prevent Access Policy Bypass

Verify that users cannot retrieve restricted content through:

- Direct preview endpoint requests.
- Modified document identifiers.
- Modified chunk identifiers.
- Modified section identifiers.
- Modified source location parameters.
- Preview tab requests.
- Adjacent section navigation.
- Native PDF range requests.
- Conditional HTTP requests.
- Stale preview URLs.
- Cached responses.

Changing or revoking source permissions must affect subsequent preview requests.

Do not rely on hiding the Preview action as a security boundary.

Do not use an existing privileged indexing client to retrieve arbitrary indexed content on behalf of an unauthorized user.

## 39. Safe Content Rendering

Treat all document content as untrusted.

Never render arbitrary extracted content using raw Blazor MarkupString.

Reuse structured text segments and normal Razor HTML encoding.

Prevent:

- Script injection.
- HTML injection.
- SVG injection.
- Malicious Markdown.
- Unsafe hyperlinks.
- Event-handler injection.
- CSS injection.
- Unexpected external resource loading.
- Content type confusion.

Do not execute:

- Office macros.
- Spreadsheet formulas.
- Embedded scripts.
- Source code.
- Active HTML documents.

Use appropriate Content Security Policy and browser isolation controls for native previews.

Do not broadly weaken the application's existing Content Security Policy to enable embedded viewing.

If a format cannot be rendered safely, fall back to authorized extracted text or an unavailable state.

## 40. Filesystem Security

Native previews must reuse the filesystem security controls implemented in UX-4.

Preserve protections against:

- Arbitrary filesystem path access.
- Path traversal.
- Symbolic link escapes.
- Windows junction escapes.
- Reparse point escapes.
- Unauthorized network share access.
- Restricted application files.
- Secret storage files.
- Unsafe filesystem object types.

Do not create a separate less-restricted native preview file endpoint.

Do not expose complete crawler directories through static file middleware.

## 41. Cache Policy

Use conservative caching for preview responses containing private document content.

Requirements:

- Prevent inappropriate shared-cache storage.
- Preserve existing document access cache policy.
- Apply authorization before serving cached or conditional responses.
- Avoid persisting private preview content in browser local storage by default.
- Avoid leaking preview data through serialized Blazor state.
- Invalidate application-side cached authorization decisions when policies change.

An optional bounded in-memory content cache may be considered.

Any cache must account for:

- Canonical document identity.
- Content revision.
- Authorization scope.
- Source updates.
- Document deletion.

Do not reuse cached content across incompatible security scopes.

Do not introduce an unbounded document preview cache.

## 42. Stale Content Handling

Document content may change after indexing.

Distinguish:

- Current original file content.
- Extracted content from the last indexing operation.
- Previously retrieved search snippets.

Where reliable metadata exists, indicate when extracted preview content may be stale.

If the original file has been deleted or moved, handle native preview failure gracefully.

Do not claim that indexed text represents the current original file.

Continue enforcing deletion and access revocation policies.

Do not expose deleted or restricted content solely because an old index entry remains available.

Do not automatically recrawl a source when a user requests a preview.

## 43. Preview Configuration Security

The preview configuration must not weaken existing document access policies.

Verify the following combinations:

| Configuration | Required Behavior |
|---|---|
| Preview disabled | All preview endpoints reject requests |
| Native preview disabled | No native file preview |
| Document Access disabled | No native file delivery |
| Extracted preview disabled | No extended extracted text |
| Source not approved | No unauthorized extended content |
| Download disabled | No attachment fallback |
| Public search enabled | No implicit full-document access |
| MCP enabled | No implicit preview authorization |

Existing authorized short search snippets may remain visible according to their established search policy.

Document the distinction between these capabilities.

## 44. Performance Requirements

Preview loading must be lazy.

Opening ordinary search results must not trigger preview content retrieval for every displayed document.

Avoid:

- One preview request per search result during page rendering.
- Eager loading of PDF documents.
- Eager loading of images.
- Repeated Office document parsing.
- Entire document retrieval for a short passage preview.
- Repeated embedding generation.
- Additional semantic searches for known chunks.
- Unbounded Meilisearch document retrieval.
- Unbounded memory buffering.
- Large temporary files.
- External document conversion services.

Support cancellation.

Use asynchronous APIs where appropriate.

Use bounded pagination for additional extracted sections.

Measure representative preview latency and memory usage.

## 45. Performance Evaluation

Record before-and-after measurements for:

- Ordinary search latency.
- Initial search result rendering time.
- Preview metadata retrieval time.
- First extracted text preview latency.
- Native PDF initialization latency, where measurable.
- Subsequent section navigation latency.
- Number of database requests.
- Number of Meilisearch requests.
- Preview response size.
- Memory consumption.

Measure representative cases:

- Small text file.
- Large PDF.
- Large presentation.
- Long source code file.
- Multi-sheet spreadsheet.
- Network-share document.
- Rapid switching between several results.

Report measured results.

Do not fabricate performance improvements.

Ordinary searches must not become significantly slower merely because the preview feature is available.

## 46. Branding and Theme Integration

Use the UX-3 Lantern design system.

Preserve:

- Lantern brand colors.
- Design tokens.
- Shared SVG icon system.
- Typography.
- Light theme.
- Dark theme.
- System theme.
- Existing loading components.
- Existing error components.

Native browser PDF viewer appearance may be controlled by the browser.

Do not apply unsafe or unsupported modifications to force a third-party native viewer to match Lantern's theme.

Do not invert document images or PDF page colors automatically.

Preserve the original document appearance.

## 47. Accessibility

Verify:

- Accessible Preview actions.
- Accessible panel headings.
- Accessible tab controls.
- Visible keyboard focus.
- Keyboard navigation.
- Accessible close action.
- Escape-key behavior where appropriate.
- Focus restoration when the panel closes.
- Readable extracted text.
- Appropriate text contrast.
- Screen reader compatibility.
- Browser zoom compatibility.
- Responsive behavior.

For a modal mobile preview, apply appropriate dialog focus management.

For a non-modal desktop side panel, do not unnecessarily trap keyboard focus.

Decorative icons must not create unnecessary screen reader output.

Do not rely exclusively on color to indicate the selected document.

## 48. Localization

Preserve existing English and Japanese localization.

Suggested labels:

| English | Japanese |
|---|---|
| Preview | プレビュー |
| Extracted text | 抽出テキスト |
| Document information | 文書情報 |
| Related passage | 関連する文章 |
| Previous section | 前のセクション |
| Next section | 次のセクション |
| Return to matching passage | 一致箇所に戻る |
| Open in new tab | 新しいタブで開く |
| Preview unavailable | プレビューを利用できません |
| Indexed content | インデックス済みコンテンツ |

Use existing localization resources and conventions.

Do not translate original document content automatically.

# UX-5.8 — Testing, Documentation, and Release Integration

## 49. Functional Regression Tests

Add tests using the existing test infrastructure.

Cover:

### Preview Availability

- Preview enabled.
- Preview disabled.
- Native preview available.
- Native preview unavailable.
- Extracted text available.
- Extracted text unavailable.
- Unsupported document format.
- Missing source file.

### Document Identity

- Valid canonical document identifier.
- Unknown document identifier.
- Valid representative chunk identifier.
- Chunk belonging to another document.
- Multiple chunks belonging to the same document.
- Correct representative passage selection.

### PDF Preview

- Authorized PDF preview.
- Valid page metadata.
- Missing page metadata.
- HTTP range requests.
- Deleted source PDF.
- Disabled original document access.
- Unsupported browser viewer fallback.

### Extracted Content

- DOC and DOCX.
- PPT and PPTX.
- XLS and XLSX.
- ODT, ODP, and ODS.
- Plain text.
- Markdown.
- Source code.
- Indexed web content.
- Japanese filenames.
- Mixed-language content.
- Long document sections.

### Source Location

- Correct PDF page.
- Correct presentation slide.
- Correct worksheet.
- Correct source code line range.
- Missing source location metadata.
- Ordered section navigation.
- Return to representative passage.

Use deterministic fixtures wherever practical.

## 50. Security Regression Tests

Add direct backend tests for:

- Unauthorized preview requests.
- Anonymous access without explicit permission.
- Disabled preview endpoints.
- Cross-document chunk access.
- Cross-document section access.
- Arbitrary path injection.
- Arbitrary external URL injection.
- Path traversal.
- Unauthorized source roots.
- Restricted source content.
- Deleted or revoked documents.
- Unauthorized native preview requests.
- Unauthorized range requests.
- HTML injection.
- Script injection.
- Malicious SVG.
- Malicious Markdown.
- Unsafe URI schemes.
- External resource loading.
- MIME confusion.
- Oversized preview requests.
- Excessive section retrieval.
- Stale authorization cache behavior.
- Shared-cache exposure.

Verify that original document access policies cannot be bypassed through preview functionality.

Do not rely exclusively on UI tests.

## 51. UI Regression Tests

Verify:

- Preview action visibility.
- Opening the preview panel.
- Closing the preview panel.
- Switching between documents.
- Switching preview tabs.
- Representative passage display.
- Source location display.
- Loading indicators.
- Error handling.
- Previous and next section navigation.
- Search result scroll preservation.
- Search query preservation.
- Keyword and Hybrid mode preservation.
- Filter preservation.
- Pagination behavior.
- Existing document title links.
- Existing download actions.
- Existing clipboard operations.
- Light theme.
- Dark theme.
- System theme.
- Responsive layouts.
- Keyboard accessibility.

Test rapid document switching.

Verify that late responses from previous preview requests cannot overwrite the current selection.

## 52. Representative Test Fixtures

Prepare deterministic fixtures.

### Fixture A — PDF

A multi-page PDF containing a relevant passage on page 9.

Expected:

- Search returns the correct representative passage.
- Preview opens page 9 where browser support permits.
- Extracted text corresponds to page 9.
- Original file permissions remain enforced.

### Fixture B — PowerPoint

A presentation containing relevant content on slide 79.

Expected:

- Preview initially displays extracted slide 79 content.
- The slide number is preserved.
- Adjacent slide navigation works when metadata permits.
- No Office conversion is required.

### Fixture C — Japanese Technical Document

A document containing:

```text
間接光の概要

背景以外のオブジェクトには Light Probe を用いる。

光源から一度以上物体に反射して届く光。
```

Expected:

- Japanese content is rendered correctly.
- Actual lexical matches are highlighted safely.
- Hybrid representative passages are preserved.

### Fixture D — Source Code

A long HLSL file containing a relevant lighting function.

Expected:

- Indentation is preserved.
- Source code is displayed safely.
- Known original line numbers are preserved.
- No source code is executed.

### Fixture E — Spreadsheet

A workbook containing multiple worksheets.

Expected:

- Worksheet names are preserved.
- Preview content remains bounded.
- Formulas and macros are not executed.

### Fixture F — Restricted Document

A document that is searchable under the existing snippet policy but does not permit extended extracted text or original file access.

Expected:

- Existing authorized search information remains visible.
- Unauthorized preview requests are rejected.
- Original file access remains prohibited.

### Fixture G — Malicious Document

A document containing HTML, JavaScript, SVG, and malicious Markdown fragments.

Expected:

- Content is displayed only through safe rendering paths.
- No arbitrary scripts execute.
- No unapproved remote resources are loaded.
- The application origin remains protected.

## 53. Production Release Verification

Verify the actual published Lantern release packages.

Test Windows and Linux using the existing release infrastructure.

Do not force:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify:

1. Lantern starts successfully in Production.
2. Existing installations remain compatible.
3. Search results load without eager preview requests.
4. Eligible documents display Preview actions.
5. The preview panel opens and closes correctly.
6. Authorized PDF previews work.
7. Authorized image previews work.
8. Office documents provide extracted text previews.
9. Japanese content is rendered correctly.
10. Representative source locations remain correct.
11. Existing search ranking remains unchanged.
12. Existing document access restrictions remain enforced.
13. Unauthorized extended document content cannot be retrieved.
14. Existing clipboard operations remain functional.
15. Existing administrator authentication remains functional.
16. Light and Dark themes remain functional.
17. Preview operation does not require external network resources.
18. No additional document conversion runtime is required.

Use the actual published application rather than relying exclusively on development builds.

Preserve existing release smoke tests.

## 54. GitHub Actions Integration

Extend existing CI and release validation where practical.

Add bounded, deterministic tests covering:

- Preview endpoint availability.
- Preview authorization.
- Representative chunk ownership validation.
- Extracted text responses.
- Native preview authorization.
- Existing document access compatibility.
- Published static assets.
- Preview configuration defaults.

Do not require Microsoft Office or LibreOffice in CI solely for UX-5.

Do not introduce unstable external web resources into tests.

Use controlled fixtures.

Preserve existing GitHub Actions release packaging and artifact publication.

Do not weaken mandatory release validation.

## 55. Documentation

Update English and Japanese documentation.

Suggested documentation locations:

```text
docs/
    en/
        usage/
            document-preview.md
    ja/
        usage/
            document-preview.md
```

Adapt the paths to existing repository conventions.

Document:

- Opening document previews.
- Native PDF preview behavior.
- Extracted text preview behavior.
- Presentation preview behavior.
- Spreadsheet preview behavior.
- Source code preview behavior.
- Source location navigation.
- Representative passage display.
- Preview configuration.
- Original document access requirements.
- Extended extracted content authorization.
- Unsupported formats.
- Browser-specific limitations.
- Stale indexed content.
- Troubleshooting.

Update MkDocs navigation.

Update relevant README sections and screenshots.

Clearly distinguish extracted text previews from original document layout rendering.

## 56. Backward Compatibility

Existing Lantern installations must remain functional without mandatory configuration changes.

Preserve:

- Existing document databases.
- Existing document identifiers.
- Existing crawler definitions.
- Existing search indexes.
- Existing embeddings.
- Existing document access policies.
- Existing administrator credentials.
- Existing configuration overrides.
- Existing search routes.
- Existing document access URLs.

Do not require recrawling solely to enable preview functionality.

Do not automatically rebuild indexes.

Do not regenerate embeddings.

If necessary extracted content or source location metadata is missing, gracefully limit preview capabilities.

Document any optional migration required to improve preview completeness.

Do not silently modify existing source access policies.

## 57. Preserve Existing UX and Integration Features

Do not regress:

- UX-1 query-aware snippets.
- Keyword highlighting.
- UX-2 Hybrid Search relevance settings.
- UX-3 Lantern branding.
- UX-4 Document Access API.
- Integration-1 Native MCP integration.
- Keyword Search.
- Hybrid Search.
- Search mode switching.
- Search mode persistence.
- Document-level deduplication.
- Category filtering.
- Pagination.
- Existing result count semantics.
- Existing document title links.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing administrator functionality.
- Existing English and Japanese localization.

Do not expose preview content through MCP unless a separate authorized MCP feature explicitly supports it.

## 58. Suggested Source Organization

The following directory structure is illustrative:

```text
src/
    Lantern.Web/
        Components/
            Search/
                DocumentPreviewPanel.razor
                DocumentPreviewHeader.razor
                DocumentPreviewActions.razor
                NativeDocumentPreview.razor
                ExtractedTextPreview.razor
                SourceCodePreview.razor
                DocumentMetadataPreview.razor

        Endpoints/
            DocumentPreviewEndpoints.cs

        Services/
            Documents/
                DocumentPreviewService.cs
                DocumentPreviewPolicy.cs

        Configuration/
            DocumentPreviewOptions.cs

        wwwroot/
            css/
                preview.css

tests/
    Lantern.UnitTests/
        Documents/

    Lantern.IntegrationTests/
        Documents/

docs/
    en/
        usage/
            document-preview.md

    ja/
        usage/
            document-preview.md
```

Adapt the implementation to the actual repository structure.

Do not create every suggested component or service unless it has a clear responsibility.

Reuse existing shared document services and UI components.

## 59. Non-Goals

The following items are outside the scope of UX-5:

- Complete Microsoft Office layout rendering.
- Mandatory LibreOffice integration.
- Mandatory PDF rasterization.
- Server-side document conversion services.
- AI-generated slide images.
- AI-generated document summaries.
- LLM-generated relevance explanations.
- Document editing.
- Document uploads.
- Spreadsheet formula execution.
- Office macro execution.
- Source code execution.
- Full source code editor.
- Complete source location indexing redesign.
- Multiple matching passage discovery.
- Desktop Helper integration.
- Custom URI handlers.
- Search ranking redesign.
- Embedding model replacement.
- Mandatory index rebuilding.
- External preview services.
- Cloud document processing.
- MCP tool expansion.

Keep UX-5 focused on convenient and secure document inspection.

## 60. Prohibited Workarounds

Do not:

- Accept arbitrary filesystem paths from preview clients.
- Accept arbitrary external preview URLs.
- Bypass the Document Access API.
- Expose unrestricted crawler directories.
- Treat search result visibility as unrestricted document access.
- Treat opaque document identifiers as authorization tokens.
- Allow a chunk identifier to retrieve another document.
- Expose privileged Meilisearch credentials.
- Retrieve unrestricted indexed content using administrative permissions.
- Render untrusted document content as executable HTML.
- Execute Office macros or spreadsheet formulas.
- Load arbitrary external web pages in a preview iframe.
- Send private documents to external conversion services.
- Fabricate original page numbers or slide numbers.
- Fabricate document content.
- Replace actual representative passages with unrelated text.
- Load every document preview eagerly.
- Parse entire Office documents unnecessarily.
- Regenerate embeddings for previews.
- Modify Hybrid Search relevance settings.
- Disable existing authentication or authorization.
- Broadly weaken Content Security Policy.
- Force Development mode.
- Disable failing regression tests.
- Fabricate performance or compatibility measurements.

## 61. Acceptance Criteria

UX-5 is complete when:

### Preview Experience

- [ ] Eligible search results provide a Preview action.
- [ ] A document preview panel is available without leaving search results.
- [ ] Users can switch between documents.
- [ ] Users can close the preview panel.
- [ ] Search query, mode, filters, and pagination remain preserved.
- [ ] Relevant representative passages are displayed first where available.
- [ ] Preview loading and error states are handled correctly.

### Document Formats

- [ ] Authorized PDF previews work.
- [ ] Authorized image previews work.
- [ ] Word documents provide extracted text previews.
- [ ] PowerPoint documents provide extracted slide text.
- [ ] Spreadsheet documents provide bounded extracted content.
- [ ] OpenDocument formats are supported through available extracted content.
- [ ] Source code preserves meaningful formatting.
- [ ] Indexed web pages provide safe extracted text previews.
- [ ] Unsupported formats have predictable fallback behavior.

### Context and Source Locations

- [ ] Representative chunks correspond to actual search hits.
- [ ] Available PDF page metadata is preserved.
- [ ] Available slide metadata is preserved.
- [ ] Available worksheet metadata is preserved.
- [ ] Available source code line metadata is preserved.
- [ ] Surrounding content retrieval is bounded.
- [ ] Ordered section navigation works where supported.
- [ ] Source locations are not fabricated.
- [ ] Existing UX-1 highlighting remains functional.

### Security

- [ ] Preview endpoints enforce authorization.
- [ ] Original document access policies remain enforced.
- [ ] Extended extracted text access is independently authorized.
- [ ] Cross-document chunk retrieval is prevented.
- [ ] Unauthorized source content cannot be retrieved.
- [ ] Untrusted document content cannot execute in the browser.
- [ ] Preview configuration cannot bypass existing access restrictions.
- [ ] Security regression tests pass.

### Performance and Compatibility

- [ ] Preview loading is lazy.
- [ ] Ordinary search does not retrieve unnecessary preview data.
- [ ] Large documents are handled without unbounded buffering.
- [ ] Preview responses remain bounded.
- [ ] Rapid document switching is handled safely.
- [ ] No mandatory external conversion runtime is required.
- [ ] Existing indexes remain compatible.
- [ ] Unnecessary recrawling and re-embedding are avoided.

### Presentation and Deployment

- [ ] Lantern branding remains consistent.
- [ ] Light, Dark, and System themes remain functional.
- [ ] English and Japanese content remains readable.
- [ ] Keyboard accessibility is verified.
- [ ] Responsive layouts are verified.
- [ ] Existing document and clipboard actions remain functional.
- [ ] Windows Production release verification succeeds.
- [ ] Linux Production release verification succeeds.
- [ ] English and Japanese documentation is updated.
- [ ] Existing release validation remains intact.

Do not report UX-5 as complete if preview functionality introduces unresolved document access vulnerabilities.

## 62. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented preview capabilities.
- Supported document formats.
- Selected architecture.
- Main usability improvements.
- Remaining limitations.

### Existing Architecture Analysis

- Existing extracted content storage.
- Existing chunk retrieval mechanisms.
- Existing Document Access API capabilities.
- Existing source location metadata.
- Identified limitations.

### Preview Architecture

- Preview service implementation.
- Preview endpoint implementation.
- Preview data models.
- Native rendering strategy.
- Extracted content retrieval strategy.
- Representative passage handling.
- Section navigation.
- Preview state management.

### User Interface

- Search result Preview actions.
- Desktop preview panel.
- Responsive preview layout.
- Preview tabs.
- Loading states.
- Error states.
- Theme integration.
- Accessibility improvements.

Provide representative screenshots.

### Supported Formats

Provide a verification table:

| Format | Preview Method | Verified | Limitations |
|---|---|---|---|
| PDF | Native viewer | Result | Details |
| PNG/JPEG | Native image | Result | Details |
| DOC/DOCX | Extracted text | Result | Details |
| PPT/PPTX | Extracted slide text | Result | Details |
| XLS/XLSX | Extracted worksheet content | Result | Details |
| OpenDocument | Extracted text | Result | Details |
| Source code | Structured text | Result | Details |
| Web page | Indexed content | Result | Details |

### Security Verification

- Preview authorization strategy.
- Original file access enforcement.
- Extracted content access enforcement.
- Chunk ownership validation.
- Source policy handling.
- XSS protection.
- Cache policy.
- Stale content handling.
- Security test results.

### Performance

Report measured:

- Ordinary search latency.
- First preview latency.
- Preview response sizes.
- Section navigation latency.
- Database request counts.
- Meilisearch request counts.
- Memory consumption.
- Large-document behavior.

### Release Integration

- Modified files.
- Configuration changes.
- Migration requirements.
- Index compatibility.
- Windows verification.
- Linux verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify remaining limitations and potential future enhancements.

Possible follow-up topics:

- UX-6 source location improvements.
- UX-7 multiple matching passages.
- Optional document conversion.
- Optional presentation thumbnail rendering.
- Advanced source code navigation.
- Additional preview formats.

Clearly distinguish verified results, implementation decisions, assumptions, limitations, and untested scenarios.

Never fabricate implementation results.
