# Release Stabilization
## Full Test Suite, GitHub Actions CI, and Release Verification

### 1. Background

Lantern has undergone multiple UX improvements and corrective implementations.

Recent development has included changes to:

- Configuration completeness.
- Portable installation and startup.
- Hybrid Search relevance.
- UI consistency and theme management.
- Native MCP Integration.
- MCP credential management.
- Document Access.
- Document Preview.
- Document identity and duplicate elimination.
- Crawling and incremental indexing.
- Meilisearch indexing task lifecycle management.

Before continuing with additional UX features, stabilize the current implementation and produce a verified release.

This task is a release stabilization task, not a feature development task.

### 2. Objectives

- Build the entire solution successfully in Release configuration.
- Execute every applicable automated test suite.
- Investigate and correct all test failures.
- Verify the actual production workflows.
- Stabilize GitHub Actions CI.
- Stabilize the GitHub Actions release workflow.
- Generate valid distribution packages.
- Verify the packaged application.
- Ensure release assets are successfully uploaded.

### 3. Mandatory Rules

Do not:

- Delete failing tests.
- Disable failing tests.
- Add test exclusions merely to obtain a successful result.
- Weaken existing assertions to conceal implementation defects.
- Replace meaningful integration tests with mocks solely to make CI pass.
- Add `continue-on-error: true` to required test or packaging jobs.
- Ignore nonzero exit codes.
- Suppress actionable errors.
- Report unexecuted tests as passed.
- Introduce unrelated features.
- Delete or recreate existing user indexes.
- Modify user credentials or local configuration unnecessarily.

Fix the actual implementation when a test reveals a genuine product defect.

If a test itself is incorrect, explain why and provide evidence before correcting it.

### 4. Inventory the Test Suites

Inspect the entire repository.

Identify:

- Solution files.
- Application projects.
- Unit test projects.
- Integration test projects.
- Browser test projects.
- End-to-end test suites.
- PowerShell startup tests.
- Linux startup tests, where applicable.
- Packaging tests.
- Existing CI workflows.
- Existing release workflows.

Include tests implemented outside the .NET solution.

Produce an inventory containing:

- Test suite name.
- Project or directory.
- Execution command.
- Required dependencies.
- Required services.
- Supported platforms.
- Current test status.

Do not assume that running `dotnet test` alone executes every test in the repository.

### 5. Establish a Baseline

Before modifying production code:

1. Record the current Git commit.
2. Restore dependencies.
3. Build the solution in Release configuration.
4. Execute all existing test suites.
5. Collect build warnings and errors.
6. Collect actual test failures.
7. Identify environmental failures separately from implementation failures.

Record the exact commands and exit codes.

Preserve unrelated existing working-tree changes.

Produce a baseline report before beginning corrective changes.

### 6. Build Verification

Use the existing supported .NET SDK and dependency versions.

Verify:

- NuGet restore.
- Solution build.
- Release configuration.
- Application publish.
- Runtime identifier compatibility.
- Required native dependencies.
- Static asset generation.
- Razor page compilation.

Do not introduce unnecessary dependency upgrades.

Investigate newly introduced compiler warnings and errors.

Verify all platforms supported by the existing release workflow.

### 7. Execute All Unit Tests

Run every unit test project.

Investigate and correct failures involving:

- Configuration binding.
- Configuration defaults.
- Document identity.
- Path normalization.
- Document extraction.
- Chunk generation.
- Search request construction.
- Search result aggregation.
- Duplicate elimination.
- Hybrid Search relevance filtering.
- MCP credential lifecycle.
- Authorization.
- Document Preview availability.
- Meilisearch task state handling.
- Crawl job state transitions.

Preserve existing regression coverage.

Every required unit test must pass.

### 8. Execute All Integration Tests

Use actual service instances wherever required by the existing integration test design.

Verify Meilisearch integration using the version supported by Lantern.

Ensure that the integration test environment correctly handles:

- Meilisearch startup.
- Health checks.
- Readiness detection.
- Authentication.
- API key provisioning.
- Test-specific indexes.
- Primary key configuration.
- Index settings configuration.
- Asynchronous indexing task completion.
- Test cleanup.

Investigate the previously observed GitHub Actions connection failures, including incorrect endpoints, port mismatches, service startup failures, and premature test execution.

Do not rely exclusively on fixed startup delays.

Use bounded readiness checks that verify the service is actually available.

On failure, capture relevant service logs and task errors without exposing credentials.

### 9. Verify Crawling and Indexing

Use the actual production crawler with representative document fixtures.

Verify:

- Initial crawl.
- Incremental crawl.
- Repeated crawl.
- Newly added documents.
- Modified documents.
- Deleted source documents according to the existing deletion policy.
- Stable document identities.
- Correct chunk replacement.
- Successful Meilisearch indexing tasks.
- Correct handling of delayed indexing tasks.
- Reconciliation of unknown task outcomes.
- Accurate crawl job status.
- Duplicate-free document-level search results.

Test both keyword-only and embedding-enabled indexing configurations where supported.

Do not use manually seeded Meilisearch documents as a substitute for production crawler acceptance tests.

Do not increase task completion timeouts as the sole solution to indexing failures.

### 10. Verify Keyword and Hybrid Search

Verify that:

- Newly indexed documents become searchable.
- Existing documents remain searchable.
- Repeated crawling does not create duplicate logical documents.
- Keyword Search returns appropriate lexical matches.
- Hybrid Search retains meaningful semantic matches.
- Previously corrected irrelevant result handling does not regress.
- Document-level search result aggregation remains correct.
- Representative snippets and indexed locations correspond to the selected document.
- Pagination does not reintroduce duplicates.

Execute the existing UX-2 regression tests.

Where real embedding model evaluations require additional dependencies, report the executed and unexecuted evaluations separately.

Do not silently classify unexecuted model evaluations as successful.

### 11. Verify Native MCP Integration

Execute all applicable Integration-1 regression tests.

Verify:

- Disabled mode.
- Public mode.
- Restricted mode.
- Anonymous credential disclosure.
- Administrator authorization.
- Public and Restricted credential separation.
- Credential generation.
- Credential regeneration.
- Credential revocation.
- Credential state presentation.
- Anonymous Public Reveal and Copy.
- Administrator Reveal and Copy for both credential types.
- Clipboard contents.
- MCP authentication.
- Authorized search execution.
- Rejection of unauthorized operations.

Use separate authenticated and unauthenticated browser contexts.

Verify that nonexistent credentials are never displayed as Active.

Preserve the previously corrected credential management behavior.

Use synthetic credentials in all test artifacts.

### 12. Verify UI and Document Preview

Execute the existing browser and end-to-end tests.

Verify:

- Light, Dark, and System theme behavior.
- Theme selector layout stability.
- Navigation and typography consistency.
- Keyword Search result actions.
- Hybrid Search result actions.
- Copy Path and Copy Dir.
- Document Preview availability.
- Native PDF and image previews where supported.
- Extracted-text previews.
- Preview authorization.
- Preview error states.
- Search state preservation.
- Existing document metadata compatibility.

Use documents processed through the actual production crawler for the primary preview acceptance tests.

Do not treat screenshots of manually seeded fixtures as sufficient proof of production functionality.

If a supported feature remains unavailable, report the failure and correct its root cause.

### 13. Verify Startup Configuration

Verify the recently requested `Start-Lantern.ps1` behavior.

Requirements:

- Generate `appsettings.json` from `appsettings.example.json` when the effective configuration file does not exist.
- Preserve existing user configuration.
- Do not overwrite existing settings during subsequent startup operations.
- Resolve paths independently of the current working directory.
- Preserve the portable installation design.
- Report invalid or missing configuration files clearly.
- Preserve existing secret initialization and protection mechanisms.

Verify equivalent Linux behavior where applicable.

Ensure that configuration completeness tests pass.

### 14. Verify Existing Installation Compatibility

Test an upgrade from a representative previous Lantern release or known compatible schema.

Verify:

- Existing configuration remains intact.
- Existing credentials remain intact.
- Existing indexes remain accessible.
- Existing document identities remain consistent.
- Newly crawled documents become searchable.
- Search results do not become duplicated.
- Supported preview functionality remains available.
- Required migrations are detected and documented.

Do not silently delete indexes or regenerate credentials.

Use isolated test installations for upgrade verification.

### 15. Stabilize GitHub Actions CI

Inspect all existing GitHub Actions workflows.

Correct issues involving:

- SDK installation.
- Dependency restoration.
- Service startup.
- Service readiness.
- Port configuration.
- Environment variables.
- Test discovery.
- Browser installation.
- Native dependencies.
- Test execution.
- Job dependencies.
- Platform-specific paths.
- Shell compatibility.
- Artifact upload.

Ensure all required CI jobs fail when their associated tests fail.

Upload relevant diagnostic artifacts when tests fail, where appropriate.

Diagnostic artifacts must not contain real credentials or private documents.

Do not introduce unnecessary workflow duplication.

Reuse the existing workflow structure where practical.

### 16. Stabilize the Release Workflow

Inspect the existing release workflow and release triggers.

Verify:

- Version extraction.
- Tag handling.
- Release configuration build.
- Runtime-specific publish.
- Required test gates.
- Windows package generation.
- Linux package generation, where supported.
- Native runtime dependency inclusion.
- Static asset inclusion.
- Startup and shutdown script inclusion.
- Documentation inclusion.
- Configuration template inclusion.
- Archive generation.
- Release creation.
- Release asset upload.

Investigate the previously reported issue in which release packages were not uploaded.

Determine whether the cause is related to:

- Incorrect output paths.
- Missing archives.
- Incorrect archive names.
- Artifact transfer between jobs.
- Incorrect glob patterns.
- Missing job dependencies.
- Insufficient workflow permissions.
- Incorrect release triggers.
- Release creation failures.

Verify the existence of each expected archive before attempting upload.

Fail the release job if any required release asset is missing.

Do not report release success when expected distribution packages are absent.

### 17. Verify Package Contents

Inspect every generated distribution archive.

Verify inclusion of all applicable runtime components:

- Lantern executable and assemblies.
- Required runtime dependencies.
- Meilisearch components, where managed by Lantern.
- Embedding components required by the distribution design.
- Static web assets.
- Startup scripts.
- Shutdown scripts.
- `appsettings.example.json`.
- Required documentation.
- License notices.

Exclude:

- User-specific `appsettings.json`.
- Development-only configuration.
- Real credentials.
- Local secret files.
- Local databases.
- Existing search indexes.
- Private document fixtures.
- Unnecessary build intermediates.

Preserve the existing supported distribution architecture.

Do not introduce new runtime prerequisites unnecessarily.

### 18. Package Smoke Tests

Extract each release package into a clean temporary directory.

Use the actual packaged startup scripts.

Do not execute the application directly from the source tree.

Verify:

1. First-run configuration generation.
2. Secret initialization.
3. Application startup.
4. Managed service startup.
5. Health checks.
6. Administration page availability.
7. Public search page availability.
8. Initial crawling of a small test corpus.
9. Successful indexing completion.
10. Keyword Search.
11. Hybrid Search, when configured.
12. Duplicate-free results.
13. Supported Document Preview.
14. Application shutdown.
15. Subsequent restart.
16. Existing configuration preservation.

Verify supported Windows and Linux release packages in their respective environments.

Report platform-specific limitations explicitly.

### 19. Release Safety

Required tests and package smoke tests must complete successfully before release publication.

Preserve the repository's existing release and versioning policies.

Do not:

- Force-push changes.
- Rewrite repository history.
- Create or overwrite release tags without authorization.
- Delete existing releases.
- Publish an unverified release.

If release publication requires additional repository permissions or user authorization, stop at the verified release candidate and report the exact remaining action.

A locally validated release workflow is not equivalent to a successfully executed GitHub Actions release.

### 20. Required Verification Report

Provide a release stabilization report containing:

#### Build

- SDK version.
- Build configuration.
- Build commands.
- Build results.

#### Tests

For every test suite:

- Suite name.
- Execution command.
- Total discovered tests.
- Passed tests.
- Failed tests.
- Skipped tests.
- Execution duration.
- Failure details, if applicable.

#### Corrective Changes

- Identified root causes.
- Modified files.
- Explanation of each correction.
- Regression tests added or updated.

#### CI

- Workflow names.
- Job results.
- Service readiness verification.
- Relevant diagnostic artifacts.
- Actual GitHub Actions run URL, if executed.

#### Release

- Release version.
- Target platforms.
- Generated archive filenames.
- Archive sizes.
- SHA-256 checksums.
- Package content verification.
- Package smoke test results.
- Release asset upload results.
- GitHub Release URL, if published.

#### Remaining Limitations

List all unexecuted tests, unavailable environments, unresolved issues, and actions requiring user authorization.

### 21. Definition of Done

Release stabilization is complete only when:

- The entire solution builds successfully.
- All required unit tests pass.
- All required integration tests pass.
- All required browser and end-to-end tests pass.
- Startup configuration tests pass.
- Crawling and indexing regression tests pass.
- Search result duplication does not recur.
- MCP regression tests pass.
- Document Preview regression tests pass.
- Existing installation compatibility is verified.
- GitHub Actions CI succeeds.
- All expected release packages are generated.
- All required package smoke tests pass.
- The GitHub Actions release workflow succeeds.
- All expected release assets are successfully uploaded.

Any pre-existing legitimate platform-specific test exclusions must be explicitly documented and justified.

If a required test cannot be executed or a release cannot be published, report the task as incomplete or release-candidate-only, as appropriate.

Do not report success based solely on a successful local build, passing unit tests, workflow syntax validation, or archive generation.

The final acceptance criterion is a verified, usable Lantern release with all required automated tests passing.
