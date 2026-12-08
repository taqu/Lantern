# UX-5 — Corrective Implementation 03
## Critical Search and Indexing Regressions

### 1. Background

The previous corrective implementation of UX-5 has failed manual acceptance testing.

The application now displays `Preview disabled`, but Document Preview remains unavailable for existing real documents.

Additionally, two serious regressions have been observed:

- Newly crawled documents do not appear in search results.
- Duplicate search results have reappeared.

These regressions affect Lantern's core search and indexing functionality.

Do not consider UX-5 complete.

### 2. Observed Evidence

The following documents appear twice in the same search results:

| Document | Indexed location | Occurrences |
|---|---|---:|
| CEDEC2005_Kawase.ppt | Slide 115 | 2 |
| CEDEC2012.pdf | Page 63 | 2 |

The duplicated results have identical source paths, snippets, and indexed locations.

Both documents display `Preview disabled`.

Newly crawled documents are reportedly absent from search results.

The UI also renders indexed location and preview status without appropriate separation:

```text
Indexed location: Slide 115Preview disabled
```

### 3. Mandatory Priorities

Perform the investigation and correction in the following order:

1. P0 — Restore indexing and search visibility for newly crawled documents.
2. P0 — Eliminate duplicate search results.
3. P1 — Restore Document Preview availability.
4. P2 — Correct preview status messages and UI spacing.

Do not prioritize cosmetic changes over search correctness.

Do not introduce another preview implementation.

### 4. Mandatory Investigation Rules

- Reproduce the actual failures before modifying production code.
- Identify the exact root cause of each defect.
- Inspect the production crawling and indexing pipeline.
- Do not rely exclusively on manually seeded search documents.
- Do not rely exclusively on mocked services.
- Do not treat screenshots as sufficient verification.
- Do not delete or recreate the user's existing indexes.
- Do not introduce speculative fixes.
- Preserve existing application configuration and credentials.

Use isolated test indexes for destructive or experimental operations.

### 5. Investigate Recent Changes

Review the Git history of the UX-5 implementation and its corrective changes.

Identify modifications affecting:

- Document identity.
- Chunk identity.
- Primary key generation.
- File path normalization.
- Crawler behavior.
- Incremental indexing.
- Document updates.
- Chunk replacement.
- Search result aggregation.
- Duplicate elimination.
- Search result view models.
- Document access metadata.
- Index migration.
- Preview availability.

Compare the current implementation with the last known working implementation.

Determine whether UX-5 changes introduced or exposed the reported regressions.

Do not revert unrelated working functionality.

### 6. Investigate Newly Crawled Document Visibility

Create a real document containing a unique searchable token.

Register its directory through the normal Lantern crawler configuration.

Execute the actual production crawler.

Trace the document through:

```text
Source file
    -> Crawler
    -> Extractor
    -> Document identity
    -> Metadata generation
    -> Indexing service
    -> Meilisearch task
    -> Document index
    -> Chunk index, where applicable
    -> Search service
    -> Search result aggregation
    -> Search result UI
```

Record:

- Number of discovered files.
- Number of processed files.
- Number of successfully extracted files.
- Generated document ID.
- Generated chunk IDs.
- Actual target index names.
- Meilisearch task UID.
- Final Meilisearch task status.
- Document count before and after crawling.
- Chunk count before and after crawling.
- Raw Meilisearch search results.
- Application-level search results.
- Final rendered search results.

Determine the first stage at which the document disappears.

Do not consider an accepted indexing request proof that indexing has completed successfully.

Wait for the corresponding Meilisearch task to reach its final state.

Inspect actual task errors.

### 7. Verify Index Selection

Verify that the crawler, indexing service, search service, and preview service operate on the intended indexes.

Inspect:

- Configured document index.
- Configured chunk index.
- Effective runtime index names.
- Development-specific index names.
- Environment-specific overrides.
- Index migration behavior.
- Existing index primary keys.

Verify both Keyword Search and Hybrid Search.

Confirm that newly indexed documents are searchable through the appropriate indexes.

Do not silently switch to a different index or create an additional index as a workaround.

### 8. Investigate Duplicate Search Results

Reproduce the duplicate result problem using actual crawler-indexed documents.

Determine where duplication first appears.

Inspect each stage separately:

1. Stored documents in Meilisearch.
2. Stored chunks in Meilisearch.
3. Raw Keyword Search results.
4. Raw Semantic Search results.
5. Raw Hybrid Search results.
6. Application-side result combination.
7. Document-level aggregation.
8. Pagination.
9. Search result view models.
10. Final rendered HTML.

For each duplicated result, record:

- Document ID.
- Chunk ID.
- Source identity.
- Normalized source path.
- Indexed location.
- Source index.
- Search mode.
- Ranking score.

Determine whether duplicated UI results originate from duplicated stored records or from duplicated result processing.

Do not conceal duplicate index records by applying an arbitrary UI-only filter.

### 9. Verify Stable Document Identity

Review the existing document identity contract.

Verify that indexing the same source document repeatedly results in an update of the existing logical document rather than creation of additional logical documents.

Check:

- Stable document IDs.
- Stable or correctly replaceable chunk IDs.
- Source identity.
- File path normalization.
- Windows path separator handling.
- Windows path case handling.
- Linux case sensitivity.
- Incremental indexing.
- Reindexing.
- Overlapping crawler roots.
- Existing index compatibility.

Do not introduce a new document ID generation scheme without a migration and compatibility strategy.

Do not use filenames or document titles alone as document identifiers.

Different documents with identical filenames must remain independently searchable.

Preserve the application's existing source identity semantics.

### 10. Verify Crawl Idempotency

Create an isolated test corpus.

Execute the following sequence:

1. Crawl the initial corpus.
2. Wait for indexing tasks to complete.
3. Record logical document and chunk counts.
4. Crawl the unchanged corpus again.
5. Wait for indexing tasks to complete.
6. Compare counts and document identities.
7. Modify one document.
8. Crawl again.
9. Verify that the modified document replaces its previous indexed content.
10. Add a new document.
11. Crawl again.
12. Verify that the new document becomes searchable.

Repeated crawling of unchanged documents must not increase the number of logical documents or leave duplicated current chunks.

Modified documents must not retain obsolete searchable chunks unless explicitly required by the existing design.

New documents must become searchable after successful indexing.

### 11. Correct Search Result Aggregation

Preserve the existing document-level search result design.

Multiple matching chunks may contribute to a document's relevance, but they must not produce unintended duplicate document cards.

Verify that:

- Each logical document appears only once in a document-level result list.
- The most relevant accepted chunk is selected as the representative snippet.
- Indexed location corresponds to the representative chunk.
- Search ranking remains consistent.
- Keyword and semantic contributions are combined correctly.
- Duplicate elimination occurs before final result pagination.
- Result counts reflect logical documents.
- Distinct documents are not incorrectly merged.

If the existing application supports a separate chunk-level result view, preserve that view's intended behavior.

Do not change relevance ranking merely to remove duplicates.

Preserve the previously implemented UX-2 relevance filtering.

### 12. Investigate Preview Availability

After search and indexing correctness have been restored, investigate why the affected documents display `Preview disabled`.

Inspect the exact conditions controlling preview availability.

Record:

- Effective Preview configuration.
- Document Access configuration.
- Document identity.
- Source file availability.
- File format support.
- Content type.
- Required metadata.
- Applicable authorization policy.
- Preview capability evaluation result.
- Exact reason for rejection.

Verify existing and newly crawled documents independently.

Include both PDF and legacy PPT documents.

Determine whether the disabled state is caused by intentional configuration, authorization, missing metadata, unsupported content, or an implementation defect.

Do not assume that displaying `Preview disabled` satisfies UX-5.

### 13. Correct Preview Integration

Reuse the existing UX-5 preview panel.

Restore Preview availability for supported and authorized documents.

Verify that:

- Existing indexed PDF documents can be previewed when sufficient metadata exists.
- Newly crawled PDF documents can be previewed.
- Supported legacy PPT documents provide extracted-text previews.
- Preview works in Keyword Search.
- Preview works in Hybrid Search.
- Preview availability is not incorrectly coupled to Download availability.
- Existing document access restrictions remain enforced.

If preview functionality is intentionally disabled by configuration, preserve that administrator decision.

If existing index migration is genuinely required, explain the technical reason and provide a supported, non-destructive migration procedure.

Do not silently rebuild the user's indexes.

### 14. Correct Preview Status Presentation

Distinguish applicable preview availability conditions.

Suggested user-facing messages include:

- Preview disabled by configuration.
- Preview not supported.
- Source file unavailable.
- Preview access denied.
- Preview metadata unavailable.
- Preview failed.

Expose only information that the requesting user is authorized to receive.

Detailed internal failure reasons should be available through administrator diagnostics where appropriate.

Do not expose sensitive filesystem or authorization information to unauthorized users.

Correct the layout so that indexed location and preview status are visually separated.

Reuse the existing UX-3 design system.

### 15. Mandatory Production-Pipeline Regression Tests

Create real document fixtures on disk.

Include representative formats:

- PDF.
- Legacy PPT.
- PPTX.
- TXT.
- ODT.
- Source code.

Use the production crawler to discover, extract, and index these documents.

Do not manually insert handcrafted documents into Meilisearch for the primary acceptance tests.

Test the following:

#### Test A — Initial crawl

- Crawl a real document.
- Wait for indexing completion.
- Search for a unique term.
- Verify that exactly one logical result is returned.

#### Test B — Repeated crawl

- Crawl the same unchanged document again.
- Verify that no duplicate logical document is created.
- Verify that the search result appears exactly once.

#### Test C — Modified document

- Modify an indexed document.
- Crawl again.
- Verify that the updated content is searchable.
- Verify that obsolete content is no longer returned.
- Verify that duplicate logical results are not created.

#### Test D — Newly added document

- Add a new file to an existing crawler root.
- Execute an incremental crawl.
- Verify that the new document becomes searchable.
- Verify that existing results remain searchable.

#### Test E — Multiple matching chunks

- Index a document containing multiple matching chunks.
- Verify that document-level results contain one logical document card.
- Verify representative snippet and indexed location selection.

#### Test F — Preview integration

- Search for a crawler-indexed supported document.
- Verify that Preview is available when authorized and enabled.
- Open Preview.
- Verify the actual displayed content.

Execute applicable tests with both Keyword Search and Hybrid Search.

### 16. Existing Index Compatibility

Create a representative pre-UX-5 index using the actual previous schema.

Verify:

- Existing documents remain searchable.
- Existing documents are not duplicated after upgrading.
- Newly crawled documents are searchable.
- Existing document identities remain consistent.
- Preview availability is correctly evaluated.
- Required migrations are explicitly detected.
- Search result aggregation remains correct.

Do not manually populate new metadata merely to make the compatibility test pass.

### 17. Release Package Verification

Build and extract the actual release package.

Initialize the application using the normal installation workflow.

Use the production crawler to index real document fixtures.

Verify:

- Initial crawling.
- Incremental crawling.
- Repeated crawling.
- Keyword Search.
- Hybrid Search.
- Duplicate elimination.
- Preview availability.
- Actual preview content.

Do not use screenshots from a separate test host as evidence of successful release verification.

### 18. Regression Protection

Preserve all currently working functionality, particularly:

- Keyword Search.
- UX-2 Hybrid Search relevance tuning.
- UX-3 theme and layout behavior.
- UX-4 document access authorization.
- Integration-1 Public and Administrator Reveal and Copy.
- MCP credential lifecycle management.
- Existing Copy Path and Copy Dir operations.

Run the applicable existing regression tests.

Do not remove failing tests or weaken existing assertions to obtain a successful test run.

### 19. Required Verification Report

Provide separate root cause analyses for:

1. Newly crawled documents missing from search results.
2. Duplicate search results.
3. Preview being disabled for real indexed documents.

For each defect, provide:

- Exact source file and function.
- Relevant line numbers.
- Observed failure before correction.
- Failing regression test.
- Minimal corrective change.
- Passing regression test after correction.

Additionally, provide:

- Before-and-after document counts.
- Before-and-after chunk counts.
- Meilisearch indexing task results.
- Document identity verification.
- Repeated crawl verification.
- Raw and aggregated search result counts.
- Existing-index compatibility results.
- Actual release package verification.
- Remaining limitations.

Do not include private document content or credentials in committed test artifacts.

### 20. Definition of Done

This task is complete only when:

- Newly crawled documents become searchable.
- Repeated crawling does not create duplicate logical documents.
- Existing document-level search results are not duplicated.
- Modified documents are updated correctly.
- Existing indexes remain compatible or have a documented migration procedure.
- Keyword Search remains functional.
- Hybrid Search remains functional.
- Preview works for supported and authorized real crawler-indexed documents.
- Disabled preview states accurately explain the applicable condition.
- Existing functionality does not regress.
- The actual release package passes production-pipeline acceptance tests.

If any of these conditions cannot be verified, report the task as incomplete.

Do not claim completion based solely on compilation, manually seeded fixtures, screenshots, or the presence of a Preview disabled label.
