# UX-5 — Corrective Implementation
## Document Preview

### 1. Background

Manual acceptance verification has revealed that UX-5 (Document Preview) is not available in the current Lantern application.

Treat UX-5 as an incomplete implementation rather than a completed feature requiring minor adjustments.

The existence of preview-related classes, endpoints, configuration properties, or tests does not demonstrate that the feature is implemented.

The user must be able to preview documents directly from the search results.

### 2. Objectives

- Complete the original UX-5 requirements.
- Provide an integrated document preview experience.
- Reuse the UX-4 Document Access API.
- Support native previews and extracted-text previews.
- Preserve the current search results and search state.
- Apply the existing UX-3 design system.
- Verify the complete workflow in a real browser.

### 3. Audit the Existing Implementation

Locate the original UX-5 implementation instructions and acceptance criteria in the repository, if available.

Inspect:

- Search result rendering.
- Search result view models.
- Document Access API introduced by UX-4.
- Existing preview-related endpoints.
- Document metadata.
- Indexed extracted text.
- Document extraction services.
- Preview-related Razor pages and partial views.
- JavaScript and CSS.
- Static asset packaging.
- Existing automated tests.

Classify each original requirement as:

- Implemented and verified.
- Implemented but inaccessible.
- Partially implemented.
- Not implemented.

Identify why the Document Preview feature is unavailable to the user.

If the original requirements differ from this corrective instruction, preserve the original requirements unless they conflict with an explicitly stated correction.

### 4. Verify the UX-4 Dependency

Before implementing UX-5, verify the existing Document Access API.

Confirm that it provides the functionality required for:

- Document identification.
- Document metadata retrieval.
- Authorized document access.
- Supported content delivery.
- Appropriate error responses.

Do not assume that UX-4 is complete merely because its service classes exist.

If UX-4 contains a defect that blocks Document Preview, implement the minimum necessary correction and document it separately.

Do not create a parallel document access architecture.

### 5. Search Result Integration

Add a discoverable Preview action to each eligible search result.

The Preview action must be available from:

- Keyword Search results.
- Hybrid Search results.
- Other existing document search result views, where applicable.

Preserve existing actions, including Copy Path and Copy Dir.

The Preview action must:

- Identify the selected document correctly.
- Open the preview panel.
- Retrieve the required document content.
- Display a loading state.
- Display the appropriate preview.
- Handle failures explicitly.

Do not implement Preview as an alias for Download or Open File.

### 6. Document Preview Panel

Implement a preview panel integrated into the search results interface.

Use a side panel on sufficiently wide desktop viewports.

Use an appropriate responsive presentation on narrower viewports.

The panel must display:

- Document title.
- Document format.
- Relevant document metadata.
- Source path, subject to existing access policies.
- Preview content.
- Loading state.
- Error state.
- Close action.

Reuse existing document-related actions where appropriate.

The preview panel must:

- Open without navigating away from the search results.
- Allow switching between documents.
- Update its contents when another document is selected.
- Close without losing the current search state.
- Preserve search query, search mode, filters, pagination, and scroll position.
- Avoid unintended horizontal overflow.
- Support keyboard interaction.
- Remain functional in Light, Dark, and System themes.

Apply the existing UX-3 shared design system.

Do not introduce a new frontend framework.

### 7. Preview Format Support

Implement format-appropriate preview rendering using the existing supported document formats.

#### PDF

Provide an inline PDF preview using the browser's supported PDF rendering capabilities or an existing compatible renderer.

Requirements:

- Display the actual PDF content inside the preview interface.
- Support scrolling and page navigation through the available viewer.
- Do not force a download when Preview is selected.
- Handle browsers without inline PDF support.
- Provide an appropriate fallback when native rendering is unavailable.

#### Images

Display supported indexed image formats directly in the preview panel.

Requirements:

- Preserve the image aspect ratio.
- Fit the image within the available preview area.
- Support appropriate scrolling for large images.
- Handle missing and invalid image files.

#### Microsoft Office Documents

Provide extracted-text previews for supported Office formats, including applicable legacy formats.

Examples:

- DOC / DOCX
- PPT / PPTX
- XLS / XLSX

Reuse the existing document extraction and indexing infrastructure.

Where available, preserve structural information such as:

- Page references.
- Slide numbers.
- Worksheet names.
- Cell ranges.
- Section headings.

Do not require Microsoft Office to be installed on the Lantern server.

Do not introduce Office-to-PDF conversion as a mandatory dependency.

#### OpenDocument Formats

Provide extracted-text previews for supported OpenDocument formats.

Examples:

- ODT
- ODP
- ODS

Reuse the existing document extraction infrastructure.

Preserve available document structure and indexed location information.

#### Plain Text and Source Code

Provide text previews for supported plain-text and source-code formats.

Requirements:

- Preserve line breaks.
- Preserve indentation.
- Use an appropriate monospace font for source code.
- Handle UTF-8 and the existing supported encoding normalization.
- Handle long lines without breaking the overall interface.

Syntax highlighting may be reused if an appropriate implementation already exists.

Do not introduce an unnecessary external dependency solely for syntax highlighting.

#### Unsupported Formats

Display an explicit preview-unavailable state.

Preserve other authorized document access actions.

Do not display an empty preview panel without explanation.

### 8. Extracted-Text Preview

Use the existing extracted document content where available.

The extracted-text preview must contain meaningful document content beyond the short search result snippet.

Do not implement the preview by simply repeating the snippet already displayed in the search results.

Preserve available structural information.

For long documents:

- Retrieve or render content incrementally where necessary.
- Avoid unbounded memory consumption.
- Indicate when displayed content is truncated.
- Provide a usable scrolling or paging mechanism.

Clearly distinguish extracted-text previews from native document rendering.

For example, an extracted-text PowerPoint preview must not be described as a rendered slide preview.

### 9. Search State Preservation

Opening and closing a preview must not reset:

- Search query.
- Keyword or Hybrid Search mode.
- Selected categories.
- Existing filters.
- Current result page.
- Search result ordering.
- Search result scroll position.

Opening a preview must not trigger an unnecessary full search request.

Verify that selecting another search result updates the preview without resetting the search interface.

Handle concurrent preview requests correctly.

If the user selects document B while document A is still loading, a late response for document A must not overwrite document B's preview.

Cancel obsolete requests or ignore stale responses.

### 10. Document Access and Security

All preview requests must use the existing authorized Document Access API.

Do not expose an arbitrary filesystem path retrieval endpoint.

Use validated document identifiers and the existing document access policies.

Verify:

- Authorized access to indexed documents.
- Rejection of unauthorized document requests.
- Rejection of path traversal attempts.
- Handling of deleted or moved files.
- Appropriate MIME types.
- Safe rendering of extracted text.
- Appropriate response size limits.
- Existing access restrictions.

Treat extracted document content as untrusted input.

Do not interpret extracted text as executable HTML.

Do not execute JavaScript, macros, embedded scripts, or other active document content.

Do not weaken existing authentication or authorization requirements.

Do not expose internal filesystem or exception details beyond the existing authorized metadata.

### 11. Error Handling

Provide meaningful preview states for:

- Document not found.
- Source file missing.
- Access denied.
- Unsupported format.
- Preview generation failure.
- Invalid document content.
- Request timeout.
- Preview content unavailable.

A preview failure must not break the search results interface.

Allow users to close the panel or select another document after a failure.

Use the existing localization and notification infrastructure.

Provide English and Japanese messages where applicable.

### 12. UX-6 Compatibility

Inspect the original UX-6 requirements that depend on Document Preview.

Ensure that the UX-5 implementation provides the necessary document identity and available location metadata for subsequent preview navigation.

Do not discard chunk identifiers or source-location metadata needed by downstream features.

Do not implement unrelated UX-6 functionality as part of this task.

Report any identified UX-6 dependency failures separately.

### 13. Automated Tests

Add deterministic tests covering:

- Preview availability for supported document formats.
- Correct document identification.
- Document metadata retrieval.
- Native preview content delivery.
- Extracted-text preview retrieval.
- Authorization enforcement.
- Missing source files.
- Unsupported document formats.
- Invalid document content.
- Safe text rendering.
- Preview content limits.

Use synthetic document fixtures.

Do not depend on the user's private document collection.

### 14. Real Browser Acceptance Tests

Use the existing browser testing framework.

Start the real Lantern application with a deterministic indexed document collection.

Execute the following workflow:

1. Open the public search interface.
2. Perform a Keyword Search.
3. Verify that Preview actions are visible.
4. Open a document preview.
5. Verify the actual displayed content.
6. Select a different document.
7. Verify that the preview content changes.
8. Close the preview.
9. Verify that the original search state is preserved.
10. Repeat the workflow using Hybrid Search.

Test representative PDF, image, Office, OpenDocument, plain-text, and source-code fixtures where supported.

Verify:

- Native PDF preview.
- Native image preview.
- Extracted-text preview.
- Loading and error states.
- Rapid document switching.
- Preview panel closing.
- Theme switching.
- Responsive layout.
- Existing search result actions.

Do not consider an HTTP 200 response alone proof that the preview works.

Verify that the actual preview content is rendered or presented through the intended browser viewer.

Do not mock the primary end-to-end preview workflow.

### 15. Release Package Verification

Build the release package using the existing packaging process.

Extract and initialize it in a clean installation directory.

Verify that:

- Preview-related static assets are included.
- JavaScript and CSS are loaded correctly.
- Preview endpoints are operational.
- The preview interface does not depend on source-tree files.
- Preview functionality works from the packaged application.

Verify Windows and Linux where supported by the available test environments.

Document any platform or browser limitations.

### 16. Documentation

Update the relevant English and Japanese documentation.

Document:

- How to open a document preview.
- Supported preview formats.
- Native versus extracted-text previews.
- Preview limitations.
- Document access requirements.
- Troubleshooting.

Update the roadmap only after the implementation has been verified.

### 17. Scope Restrictions

- Do not replace the existing frontend architecture.
- Do not create a separate document access subsystem.
- Do not introduce mandatory Office installation requirements.
- Do not introduce an external document conversion service.
- Do not change unrelated search ranking or embedding behavior.
- Do not modify working MCP credential functionality.
- Do not replace the existing UX-3 design system.
- Do not implement unrelated roadmap items.
- Do not report completion based solely on compilation or unit test results.

### 18. Acceptance Criteria

UX-5 is complete only when:

- Preview actions are discoverable in actual search results.
- Keyword Search results support Document Preview.
- Hybrid Search results support Document Preview.
- Selecting Preview opens an integrated preview interface.
- Supported PDF and image documents can be previewed natively.
- Supported Office and OpenDocument files provide meaningful extracted-text previews.
- Supported text and source-code files provide readable previews.
- Unsupported formats and missing documents produce explicit error states.
- Switching between documents works correctly.
- Closing the preview preserves the search state.
- Existing document access policies remain enforced.
- Light and Dark themes remain functional.
- Existing search result actions do not regress.
- Automated regression tests pass.
- Real browser acceptance tests pass.
- Preview functionality works in the actual release package.

### 19. Required Verification Report

Provide:

1. Original UX-5 requirement compliance matrix.
2. Explanation of why the feature was unavailable.
3. UX-4 dependency verification results.
4. Implemented preview architecture.
5. Supported format matrix.
6. Modified files.
7. Screenshots of actual search results with Preview actions.
8. Screenshots of native PDF and image previews.
9. Screenshots of extracted-text previews.
10. Automated test results.
11. Real browser acceptance test results.
12. Release package verification results.
13. Remaining limitations.

Screenshots must come from the actual running Lantern application using synthetic document fixtures.

Do not provide conceptual mockups as implementation evidence.

Do not mark UX-5 as complete unless the Document Preview feature is demonstrably accessible and functional from the actual search results interface.
