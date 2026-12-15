# CI and Release Stabilization — Isolate Embedding-Related Tests

## 1. Background

Lantern's CI and release workflows have repeatedly encountered failures related to embedding generation, hybrid indexing, asynchronous Meilisearch task monitoring, and embedding provider dependencies.

The latest Windows Unit and Component test execution reports:

| Test project | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Lantern.Core.Tests | 433 | 0 | 0 |
| Lantern.DesktopHelper.Tests | 234 | 0 | 0 |
| Lantern.Embedding.Tests | 31 | 0 | 0 |
| Lantern.IntegrationTests | 765 | 2 | 5 |

The two current failures are:

- `EmbedderConfigurationHttpTests.ConfigureEmbedder_WithDistribution_SendsDistributionInRequest`
- `EmbedderConfigurationHttpTests.ConfigureEmbedder_WithoutDistribution_OmitsDistributionFromRequest`

Both failures report a `NullReferenceException` in:

```text
Lantern.Infrastructure.Search.MeilisearchCrawlTaskMonitor.PollAsync
MeilisearchCrawlTaskMonitor.cs:188
```

Previous integration test executions also experienced hybrid indexing timeouts, embedding queue contention, cancellation failures, and subsequent Meilisearch test cleanup failures.

Embedding-related validation must be separated from the mandatory CI and release test gates.

## 2. Objectives

- Stabilize the standard CI workflow.
- Stabilize the release workflow.
- Exclude embedding-dependent and hybrid-indexing-dependent tests from mandatory validation.
- Preserve all existing embedding-related tests.
- Provide a dedicated, manually executable embedding validation workflow.
- Preserve production embedding and hybrid search functionality.
- Maintain release package completeness.
- Establish an explicit and maintainable test execution policy.

## 3. Scope Clarification

This task concerns test classification and workflow execution.

It must not remove embedding functionality from Lantern.

The following production components must remain available:

- Lantern.Embedding.
- Embedding provider integration.
- Embedder configuration.
- Hybrid search.
- Vector indexing.
- Document chunking.
- Embedding task monitoring.
- Hybrid crawl recovery.
- Existing embedding configuration options.
- Required runtime dependencies.

Continue compiling embedding-related production projects as part of the normal application build.

Do not remove runtime components from release artifacts merely because their dedicated tests are excluded from mandatory CI execution.

## 4. Audit Existing Tests and Workflows

Inspect:

- All GitHub Actions workflows.
- All test projects.
- Existing xUnit Trait attributes.
- Assembly-level and class-level test classifications.
- Existing test filters.
- Release validation scripts.
- Shared test execution scripts.
- Test coverage collection settings.
- Test result aggregation and reporting.
- Documentation describing CI and testing.

Identify every test that directly exercises or depends on:

- Embedding generation.
- Embedding model initialization.
- Embedding inference.
- Embedder configuration.
- Embedding HTTP request and response contracts.
- Embedding provider availability.
- Vector generation.
- Hybrid indexing readiness.
- Embedding-specific Meilisearch settings.
- Embedding-related task monitoring.
- Hybrid crawl completion.
- Embedding cancellation and recovery.
- Embedding-specific performance characteristics.

Do not assume that all embedding-related tests reside in `Lantern.Embedding.Tests`.

Several relevant tests are currently located in `Lantern.IntegrationTests`.

## 5. Introduce Explicit Test Categories

Add the following categories where applicable:

```text
Embedding
HybridIndexing
```

Preserve existing categories, including:

```text
Unit
Component
MeilisearchIntegration
```

The new categories are additive classifications.

A test may belong to more than one category.

Example:

```csharp
[Trait("Category", "Component")]
[Trait("Category", "Embedding")]
public class EmbedderConfigurationHttpTests
{
}
```

Example:

```csharp
[Trait("Category", "MeilisearchIntegration")]
[Trait("Category", "Embedding")]
[Trait("Category", "HybridIndexing")]
public class HybridFileCrawlTests
{
}
```

Apply classification at the assembly, class, or method level as appropriate.

For dedicated embedding test projects, consider assembly-level classification if supported by the existing test framework configuration.

For mixed-purpose test classes, classify individual methods rather than excluding unrelated tests.

## 6. Required Test Classification

At a minimum, review and classify:

### 6.1 Embedding Test Project

```text
tests/Lantern.Embedding.Tests/
```

Tests in this dedicated project must be excluded from the standard CI and release test execution.

### 6.2 Embedder Configuration Tests

```text
tests/Lantern.IntegrationTests/
    EmbedderConfigurationHttpTests.cs
```

These tests must be classified as Embedding-related.

### 6.3 Hybrid Crawl Tests

```text
tests/Lantern.IntegrationTests/
    Crawling/
        HybridFileCrawlTests.cs
```

These tests must be classified as Embedding and HybridIndexing.

This includes existing regression tests for:

- Nineteen-document crawl completion.
- Single-worker embedding queue drainage.
- Unchanged document detection.
- Partial index recovery.
- Missing chunk recovery.
- Missing vector recovery.
- Cancellation and restart recovery.
- Permanent embedding provider failure.
- Embedding readiness monitoring.

### 6.4 Additional Tests

Audit all remaining test projects for embedding dependencies.

Do not exclude ordinary keyword search, extraction, document chunking, authentication, storage, configuration, or crawler tests solely because they reference an embedding-related production assembly.

Generic Meilisearch task lifecycle tests that do not depend on embedding-specific behavior should remain eligible for mandatory CI.

## 7. Update Standard CI Workflow

Modify the Unit and Component test execution filter.

Current filter:

```text
Category=Unit|Category=Component
```

Required filter:

```text
(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing
```

Representative command:

```powershell
dotnet test Lantern.slnx `
    --configuration Release `
    --no-restore `
    --filter "(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing" `
    --logger "trx;LogFileName=default.trx" `
    --collect:"XPlat Code Coverage"
```

Adapt command syntax to the shell used by each workflow.

Ensure equivalent filtering on Windows and Linux.

Preserve:

- Test result artifacts.
- Coverage reporting.
- Existing non-embedding test execution.
- Failure propagation for mandatory tests.

If solution-level test execution produces empty-test warnings for dedicated embedding test assemblies, handle project selection appropriately.

Do not suppress unrelated test execution errors globally.

## 8. Update Meilisearch Integration Workflow

Modify the mandatory Meilisearch Integration Test filter to exclude Embedding and HybridIndexing.

Required filter:

```text
Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing
```

Preserve integration coverage for:

- Meilisearch startup.
- Index creation.
- Index configuration unrelated to embeddings.
- Keyword indexing.
- Keyword search.
- Document updates and deletion.
- Generic task monitoring.
- Error handling.
- Application database integration.
- Test resource cleanup.

Mandatory integration tests must not require a functioning embedding provider.

Do not remove Meilisearch integration testing entirely.

## 9. Update Release Workflow

Ensure that no mandatory release validation step executes tests classified as Embedding or HybridIndexing.

Inspect all direct and indirect test invocations, including:

- Release workflow jobs.
- Reusable workflows.
- Composite actions.
- Packaging scripts.
- Build scripts.
- Shared test scripts.

Preserve the existing release requirements for:

- Application compilation.
- Production dependency resolution.
- Supported platform builds.
- Runtime publishing.
- Stable test execution.
- Release package assembly.
- Release package completeness validation.
- Configuration file validation.
- Operational script validation.
- Artifact publication.

Release packages must continue to include all required production embedding components.

Do not disable embedding or hybrid search in release builds.

Do not remove the embedding model distribution or acquisition mechanism if it is required by the existing product architecture.

## 10. Dedicated Embedding Validation Workflow

Create or update a dedicated GitHub Actions workflow.

Suggested filename:

```text
.github/workflows/embedding-validation.yml
```

Use manual execution:

```yaml
on:
  workflow_dispatch:
```

Do not trigger this workflow automatically for every push, pull request, or release.

Do not make the workflow a required dependency of standard CI or release publication.

The workflow must support:

- Windows validation.
- Linux validation.
- Embedding Unit tests.
- Embedding Component tests.
- Embedder configuration HTTP tests.
- Hybrid indexing integration tests.
- Hybrid crawl regression tests.
- Embedding cancellation and recovery tests.
- Existing vector readiness tests.

Use existing supported test infrastructure where possible.

Allow platform selection through workflow inputs if appropriate.

Provide optional validation scopes such as:

- Unit and Component.
- Integration.
- All embedding-related tests.

A representative test filter is:

```text
Category=Embedding|Category=HybridIndexing
```

Where different test categories require different infrastructure, execute them as separate jobs or steps.

Do not start an actual embedding provider or Meilisearch instance for tests that do not require those services.

## 11. Test Environment Isolation

The dedicated embedding integration workflow must use isolated test infrastructure.

Requirements:

- Do not connect to a production Meilisearch instance.
- Use isolated indexes and test data.
- Avoid shared state between independent workflow runs.
- Ensure the test embedding provider remains available for outstanding operations.
- Use bounded workflow execution deadlines.
- Preserve diagnostic logs on failure.
- Clean up test-owned resources where possible.

A failed embedding integration test must not affect the standard CI or release workflow.

Do not use an unconditional `continue-on-error: true` to hide failures.

The dedicated workflow must report its actual test result accurately.

## 12. Preserve Existing Regression Tests

Do not delete, weaken, or permanently skip existing tests.

In particular, preserve:

```text
NineteenHealthyEmbeddingsDrainWithOneWorkerAndRepeatWithoutInference

CancellationPreservesTheSubmittedChunkTaskForRestart

RestartRecoversSeventeenParentOnlyFilesAndPreservesTheTwoValidVectors

CrawlRepairsMissingParentMissingChunkAndExplicitlyEmptyVector

PermanentProviderFailureIsReportedFromTheChunkTask
```

Also preserve the two currently failing EmbedderConfigurationHttpTests.

These tests must remain executable through the dedicated workflow or local development commands.

The current failures must remain documented until resolved.

Excluding a test from mandatory CI must not be described as fixing the underlying implementation defect.

## 13. Current NullReferenceException

Investigate and record the current failure in:

```text
src/Lantern.Infrastructure/Search/
    MeilisearchCrawlTaskMonitor.cs
```

Specifically:

```text
PollAsync(Int32[] uids)
Line 188
```

Determine whether the exception originates from:

- An outdated mocked HTTP response.
- A missing response field.
- An unsupported or unexpected task API response.
- A null task collection.
- Incorrect task monitor initialization.
- A genuine production implementation defect.

If the cause is an outdated test fixture, update the fixture to match the actual supported API contract.

If the production code contains a genuine null-handling defect, correct it and preserve regression coverage.

Do not introduce broad task monitoring changes as part of this workflow stabilization task.

If a reliable correction requires a larger implementation change, document it as a separate follow-up task.

## 14. Local Test Execution Commands

Document commands for the following validation scopes.

### Standard Unit and Component Tests

```powershell
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing"
```

### Standard Meilisearch Integration Tests

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing"
```

### Embedding Unit and Component Tests

```powershell
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&(Category=Embedding|Category=HybridIndexing)"
```

### Embedding Integration Tests

```powershell
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&(Category=Embedding|Category=HybridIndexing)"
```

### All Embedding-Related Tests

```powershell
dotnet test Lantern.slnx --configuration Release --filter "Category=Embedding|Category=HybridIndexing"
```

Document infrastructure prerequisites for each command.

Verify the commands against the actual test classification.

## 15. Coverage and Test Reporting

Standard CI coverage reports must accurately represent the tests executed by standard CI.

Embedding validation coverage must be reported separately where applicable.

Do not:

- Fabricate coverage results.
- Hide excluded tests through coverage manipulation.
- Report unexecuted tests as passed.
- Modify coverage exclusions solely to conceal missing embedding validation.
- Lower global coverage thresholds without documenting the reason.

Clearly distinguish:

- Passed tests.
- Failed tests.
- Platform-dependent skipped tests.
- Tests excluded by the selected execution policy.
- Tests executed only by dedicated workflows.

## 16. Documentation

Update English and Japanese developer documentation.

Document:

- Test category definitions.
- Mandatory CI test scope.
- Release validation scope.
- Dedicated embedding validation workflow.
- Local test execution commands.
- Embedding test infrastructure requirements.
- Known embedding-related test failures.
- The distinction between production functionality and test execution policies.

Explicitly state that standard CI and release validation do not certify embedding or hybrid indexing correctness.

Do not claim that hybrid indexing is fully validated when the dedicated embedding workflow has not passed.

## 17. Non-Goals

Do not:

- Remove Lantern.Embedding from the solution.
- Remove embedding functionality from release packages.
- Disable hybrid search.
- Change the default search mode.
- Replace the embedding provider.
- Redesign the crawl pipeline.
- Remove existing regression tests.
- Add permanent Skip attributes to embedding tests.
- Suppress genuine test failures.
- Disable all Meilisearch integration tests.
- Weaken release package completeness validation.
- Introduce unrelated application changes.

## 18. Acceptance Criteria

This task is complete when:

- Standard Windows and Linux CI workflows exclude Embedding and HybridIndexing tests.
- Standard CI continues executing all applicable non-embedding tests.
- Release workflows exclude embedding-related test execution.
- Release packages retain complete production embedding functionality.
- All existing embedding-related tests remain in the repository.
- A dedicated manually executable embedding validation workflow exists.
- Dedicated embedding test failures do not block standard CI or release publication.
- The dedicated workflow accurately reports its own failures.
- Test filters have been verified against actual test discovery and execution.
- Test results and coverage reporting remain accurate.
- English and Japanese developer documentation is updated.

The existing standard CI failures caused by EmbedderConfigurationHttpTests must no longer affect mandatory CI.

This is a workflow isolation task, not a declaration that the underlying embedding implementation is defect-free.

## 19. Completion Report

Provide:

1. Existing workflow audit results.
2. Updated test category definitions.
3. Complete list of newly classified embedding-related test classes or methods.
4. Before-and-after test filters.
5. Updated workflow files.
6. Standard Windows CI execution results.
7. Standard Linux CI execution results.
8. Release workflow validation results.
9. Release package component verification.
10. Dedicated embedding workflow execution results, if executed.
11. Known unresolved embedding defects.
12. Findings regarding the current NullReferenceException.
13. Updated test execution documentation.
14. Files added, modified, and removed.

Do not report excluded embedding tests as successfully passed.

Do not report embedding-related defects as resolved unless the corresponding regression tests have actually passed.
