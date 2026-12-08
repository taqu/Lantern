# RS-1 Amendment — Optional Embedding Test Separation

## 1. Background

The standard Lantern distribution package intentionally does not include the external embedding runtime or embedding model.

Tests that require these external components fail when executed in the standard release environment.

This is an expected dependency limitation, not necessarily a product defect.

The previous Release Stabilization requirements must be adjusted to distinguish mandatory release tests from optional external embedding tests.

## 2. Objectives

- Allow standard CI and release workflows to succeed without an external embedding runtime or model.
- Preserve all meaningful embedding-related test coverage.
- Separate external embedding tests from mandatory release tests.
- Verify that Lantern works correctly without embedding components.
- Preserve the ability to run the complete embedding test suite in a properly provisioned environment.

## 3. Audit Existing Embedding Tests

Inspect all existing embedding-related tests.

Classify each test into one of the following categories:

### Mandatory Tests

Tests that do not require an actual external embedding runtime or model:

- Configuration binding.
- Configuration validation.
- Embedding provider selection.
- HTTP request construction.
- HTTP response parsing.
- Vector validation.
- Error handling.
- Mock embedding service tests.
- Hybrid Search request construction.
- Ranking and aggregation logic.
- Behavior when embedding is disabled.
- Behavior when embedding is unavailable.

These tests must remain mandatory in standard CI and release workflows.

### External Embedding Tests

Tests that require actual external components:

- LlamaPure embedding runtime.
- A real embedding model.
- Actual vector generation.
- Real embedding server integration.
- Model-specific semantic similarity evaluation.
- End-to-end Hybrid Search using actual embeddings.

These tests must run in a separately provisioned embedding test environment.

Do not classify tests solely by their project names or namespaces.

Classify them according to their actual runtime dependencies.

## 4. Implement Test Categorization

Use the existing test categorization mechanism where available.

For xUnit, an acceptable approach is:

```csharp
[Trait("Category", "ExternalEmbedding")]
```

Apply this category only to tests that genuinely require an external embedding runtime, server, or model.

Do not apply it to failing tests merely to exclude them from CI.

Do not categorize ordinary embedding-related unit tests as external tests.

Preserve all existing test assertions.

## 5. Standard CI and Release Test Profiles

Update the standard CI and release workflows to execute every mandatory test.

For example:

```powershell
dotnet test -c Release --filter "Category!=ExternalEmbedding"
```

Adapt the command to the actual repository structure and existing test categorization conventions.

The standard release workflow must not require:

- Installation of LlamaPure.
- An external embedding server.
- Downloading embedding models.
- GPU availability.
- External model repositories.
- User-specific embedding configuration.

Do not use `continue-on-error` to conceal mandatory test failures.

Any mandatory test failure must still fail the corresponding CI or release job.

## 6. External Embedding Test Workflow

Provide a separate execution profile for external embedding tests.

Reuse an existing workflow if appropriate.

Otherwise, introduce a dedicated workflow such as:

```text
.github/workflows/embedding-tests.yml
```

Support explicit execution through `workflow_dispatch`.

The external test workflow must:

- Provision or locate the required embedding runtime.
- Provision or locate the configured embedding model.
- Start the required embedding service.
- Verify service readiness.
- Execute all external embedding tests.
- Report actual test results.
- Fail when an executed external embedding test fails.
- Clean up test processes and temporary resources.

Use the existing supported LlamaPure runtime and model configuration.

Do not introduce unnecessary runtime dependencies.

If required components cannot be provisioned, report the external test environment as unavailable.

Do not report unexecuted tests as passed.

The external embedding workflow must not be a mandatory dependency of the standard release workflow.

## 7. Verify Operation Without Embedding

The standard Lantern package must operate correctly when embedding components have not been installed.

Add or update mandatory tests verifying:

- Successful application startup.
- Successful Meilisearch startup.
- Successful initial crawling.
- Successful incremental crawling.
- Successful document indexing.
- Functional Keyword Search.
- Duplicate-free search results.
- Accurate embedding availability status.
- Appropriate Hybrid Search availability or unavailable-state behavior.
- Functional Document Preview where supported.
- Functional Native MCP search where supported.

Do not fabricate embedding vectors to make an unavailable embedding service appear operational.

Do not silently present Keyword Search as successfully executed Hybrid Search.

If an optional embedding feature is unavailable, communicate that state accurately.

Preserve existing documented fallback behavior where applicable.

## 8. Release Packaging Requirements

Preserve the existing distribution policy.

Do not include external embedding components merely to satisfy tests.

In particular, do not add:

- Embedding runtime binaries.
- GGUF model files.
- Model caches.
- GPU-specific runtime dependencies.
- Test-only embedding components.

The standard package must remain usable without these components.

Ensure `appsettings.example.json` contains accurate configuration for the supported optional embedding setup.

Do not remove existing embedding configuration options.

## 9. Package Smoke Tests

Build the actual standard release package.

Extract it into a clean installation directory without an installed embedding runtime or model.

Verify:

1. Start-Lantern.ps1 generates appsettings.json when necessary.
2. Lantern starts successfully.
3. Required managed services become available.
4. Embedding availability is reported accurately.
5. The production crawler indexes real document fixtures.
6. Keyword Search returns the expected documents.
7. Repeated crawling does not create duplicate results.
8. Supported document previews remain functional.
9. Lantern shuts down and restarts correctly.

The smoke test must not fail solely because optional embedding components are absent.

Any unexpected failure of mandatory functionality must fail the release verification.

## 10. Documentation

Update the relevant English and Japanese documentation.

Explain:

- Embedding is an optional external dependency.
- The standard release package does not include the embedding runtime or model.
- How to execute mandatory tests.
- How to provision the external embedding test environment.
- How to execute external embedding tests.
- How Lantern behaves when embedding is unavailable.
- How test execution profiles differ.

## 11. Scope Restrictions

- Do not modify the distribution policy to include embedding components.
- Do not delete embedding tests.
- Do not weaken embedding test assertions.
- Do not exclude unrelated failing tests.
- Do not disable mandatory integration tests.
- Do not modify search relevance algorithms unnecessarily.
- Do not modify document identity or indexing behavior unnecessarily.
- Do not introduce unrelated features.

## 12. Acceptance Criteria

This amendment is complete when:

- All mandatory tests pass without external embedding components.
- Standard GitHub Actions CI succeeds without external embedding components.
- The standard release workflow succeeds without external embedding components.
- External embedding tests remain available.
- External embedding tests execute in a properly provisioned environment.
- Missing external embedding dependencies do not cause unrelated mandatory functionality to fail.
- The release package does not contain the external embedding runtime or model.
- Package smoke tests pass in a clean environment without embedding components.
- Documentation clearly describes both test profiles.

## 13. Required Verification Report

Report:

- Mandatory test inventory.
- External embedding test inventory.
- Test categorization changes.
- Actual test execution commands.
- Mandatory test results.
- External embedding test results, if executed.
- Tests not executed and their reasons.
- Modified GitHub Actions workflows.
- Release package contents.
- Package smoke test results.
- Actual GitHub Actions run URLs, where available.
- Remaining limitations.

Distinguish between tests that passed, tests that failed, and tests that were intentionally not executed under the standard release profile.

Do not report that the complete embedding test suite passed unless it was actually executed successfully.

The standard release is considered verified when all mandatory tests and package smoke tests pass and all required release assets are successfully uploaded.
