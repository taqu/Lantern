# UX-5 — Corrective Implementation 02
## Production Search Integration and Existing Index Compatibility

### 1. Reported Defect

The previous UX-5 implementation was reported as complete, with screenshots demonstrating Document Preview functionality.

However, manual acceptance testing against the actual user's document collection reveals that Preview actions are entirely absent from real search results.

The previous verification screenshot contains synthetic documents named `previewcase`.

The actual search result contains:

```text
CEDEC2005_Kawase
D:\MyDocuments\reference\CEDEC\SilliconStudio\CEDEC2005_Kawase.ppt
PPT
Slide 115
Copy Path
Copy Dir
```

Neither Preview nor Download is displayed.

UX-5 remains incomplete.

### 2. Scope

Do not reimplement Document Preview from scratch.

Do not redesign the existing preview panel.

Do not introduce another document access subsystem.

Identify why the existing preview functionality is unavailable for real indexed documents.

Preserve the implementation that already works with synthetic fixtures.

### 3. Investigate the Actual Difference

Compare the working synthetic search results with the failing real search results.

Inspect the following:

- Effective runtime configuration.
- Application version and build.
- Static assets and Razor templates.
- Search mode.
- Target Meilisearch index.
- Document metadata.
- Document identifiers.
- Search result view models.
- Document access permissions.
- Preview availability conditions.
- File format detection.
- MIME type detection.
- Existing index schema compatibility.

Identify every condition that controls whether the Preview button is rendered.

Provide the actual source file, function, property, and condition responsible for the missing button.

Do not assume that the preview renderer itself is defective.

### 4. Investigate Test Fixture Differences

Inspect the test code used to produce the previous verification screenshots.

Determine whether test documents are:

- Registered directly in Meilisearch.
- Populated with manually constructed metadata.
- Assigned preview capability flags explicitly.
- Registered through a test-only repository.
- Served through mocked document access services.
- Processed through the actual production crawler.

Determine whether test-specific configuration enables functionality that is disabled in the actual deployment.

Do not assume that a synthetic fixture represents a document produced by the production indexing pipeline.

### 5. Verify the Production Indexing Pipeline

Trace a real document through the complete production workflow:

```text
Source file
    -> Crawler
    -> Document Extractor
    -> Document Metadata
    -> Indexing Service
    -> Meilisearch
    -> Search Service
    -> Search Result View Model
    -> Preview Availability
    -> Search Result UI
```

Verify that all metadata required for Document Preview survives every stage.

Inspect both Keyword Search and Hybrid Search.

Do not populate missing metadata manually during the primary regression test.

Do not bypass the production crawler.

### 6. Verify Existing Index Compatibility

UX-5 must support documents indexed before UX-5 was introduced whenever the existing metadata is sufficient.

Investigate newly introduced metadata fields, including any preview capability, content type, document identifier, or access-related fields.

Determine how missing fields are handled when existing Meilisearch documents are deserialized.

Do not silently interpret missing metadata as proof that a document cannot be previewed.

Where possible, derive preview availability from authoritative existing document metadata and access policies.

If an index migration or reindex is genuinely required:

- Explain the technical reason.
- Implement a supported migration or reindex workflow.
- Detect incompatible existing index data.
- Provide an actionable administrator notification.
- Document the upgrade requirements.
- Preserve existing application configuration and credentials.

Do not silently leave the preview feature unavailable.

Do not delete or rebuild the user's existing indexes without authorization.

### 7. Verify Legacy PowerPoint Support

The reported failing document uses the legacy `.ppt` format.

Verify that `.ppt` is handled consistently with the existing extraction capabilities.

If the existing document extractor supports `.ppt`, provide an extracted-text preview using the available indexed or extracted content.

Preserve available slide location metadata.

A native PowerPoint renderer is not required.

Do not exclude `.ppt` merely because native browser rendering is unavailable.

Distinguish extracted-text previews from native slide rendering.

### 8. Verify Runtime Configuration

Compare the configuration used by the synthetic browser tests with the normal application configuration.

Investigate whether Preview availability depends on:

- Document Access settings.
- Preview feature flags.
- Download permissions.
- Authentication policies.
- Category permissions.
- Environment-specific settings.
- Development-only configuration.

Ensure that authorized Preview availability is not incorrectly dependent on Download permission.

Do not weaken document access restrictions.

When Preview is intentionally unavailable due to configuration or authorization, provide appropriate feedback instead of misleading the user.

Ensure supported configuration options are represented in appsettings.example.json.

### 9. Verify Actual Deployment

Confirm that the user's running application contains the UX-5 implementation.

Verify:

- Running executable location.
- Application build identity.
- Published Razor views.
- Static asset versions.
- Effective configuration.
- Release package contents.

Test the actual published application, not only a source-tree development instance.

Do not report success based solely on screenshots generated by a separate test host.

### 10. Create a Production-Pipeline Regression Test

Create representative document files on disk.

Include:

- Legacy PPT.
- PPTX.
- PDF.
- DOCX.
- ODT.
- TXT.
- PNG.
- Source code.

Use the actual production crawler and indexing services to discover, extract, and index these files.

Do not insert handcrafted search documents directly into Meilisearch for this test.

Start Lantern with its normal application configuration.

Search for known terms contained in the documents.

Verify that:

- Search results are returned.
- Preview actions are available for authorized supported documents.
- Clicking Preview opens the existing preview panel.
- The expected document content is displayed.

Execute the workflow using both Keyword Search and Hybrid Search.

### 11. Create an Upgrade Compatibility Regression Test

Create an index representing the schema used before UX-5.

Populate it with representative legacy indexed documents.

Start the current Lantern implementation against this existing index.

Verify that:

- Existing search results remain available.
- Preview works when the existing metadata is sufficient.
- Missing metadata is handled correctly.
- Any required migration is detected and communicated.
- Existing documents do not silently lose access to supported preview functionality.

Do not populate newly introduced metadata merely to make the test pass.

### 12. Required Before-and-After Evidence

Before changing production code, reproduce the missing Preview action using the production indexing pipeline or the existing-index compatibility scenario.

Create a failing regression test.

Identify the actual root cause.

Implement the minimum corrective change.

Run the same regression test again and demonstrate that it passes.

The verification report must include:

- Exact root cause.
- Why the previous synthetic verification succeeded.
- Actual Preview button visibility conditions.
- Relevant metadata differences.
- Effective configuration differences, if any.
- Modified files.
- Failing regression test before correction.
- Passing regression test after correction.
- Existing-index compatibility results.
- Release package verification results.

Provide screenshots generated from documents processed by the actual production crawler.

Do not use the previous synthetic fixture screenshots as proof of successful production integration.

### 13. Acceptance Criteria

UX-5 is complete only when:

- Actual crawler-indexed documents expose authorized Preview actions.
- Supported existing documents can be previewed, or required migration is explicitly detected and supported.
- Legacy PPT extracted-text previews work when extraction is supported.
- Keyword Search and Hybrid Search both support Preview.
- Preview availability is correctly determined.
- Existing authorization policies remain enforced.
- Existing search result actions remain functional.
- The published application passes the production-pipeline regression test.
- The existing-index compatibility regression test passes.

Do not report completion based solely on manually seeded documents, mocked services, successful compilation, or synthetic fixture screenshots.

The production user workflow is the acceptance criterion.
