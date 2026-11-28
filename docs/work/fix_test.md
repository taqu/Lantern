# Lantern — Refactor Environment-Dependent Tests for Reliable CI

## Objective

Audit and refactor Lantern's automated test suite so that the default CI pipeline runs reliably without requiring developers' local environment variables, credentials, model files, or manually started external services.

Some existing tests cannot pass in CI because they assume that the complete Lantern runtime environment has already been configured.

Correct these tests, separate integration tests from ordinary unit tests, and remove obsolete or redundant tests where justified.

**The goal is not to reduce test coverage artificially. The goal is to make the test suite deterministic, portable, and meaningful.**

## 1. Audit Existing Tests

Inspect all test projects and GitHub Actions workflows.

Identify tests that depend on:

- Meilisearch installation or availability.
- LlamaPure installation or availability.
- Embedding model files.
- `MEILI_HOST`.
- `MEILI_MASTER_KEY`.
- Other Meilisearch API keys.
- Embedding endpoint configuration.
- Application administrator credentials.
- SQLite database files.
- Windows DPAPI.
- Windows-specific paths.
- Local filesystem directories.
- Network connectivity.
- Existing Meilisearch indexes.
- Specific environment variables.
- External processes or services.
- Developer-specific configuration files.

Record which tests currently fail when running in a clean CI environment.

Do not assume that every failing test is environment-dependent.

Distinguish real regressions from missing prerequisites.

## 2. Classify Tests

Classify tests into the following categories.

### Unit

Tests of isolated application behavior.

Requirements:

- No external processes.
- No real network connections.
- No developer-specific environment variables.
- No external credentials.
- No real embedding model downloads.
- Deterministic inputs and outputs.

These tests must run in the default CI pipeline.

### Component

Tests involving several application components with controlled dependencies.

Use:

- Dependency injection.
- Fake HTTP handlers.
- Temporary directories.
- In-memory databases where appropriate.
- Test configuration objects.

These tests should normally run in the default CI pipeline.

### Integration

Tests that require real external components such as Meilisearch, SQLite persistence, or LlamaPure.

They must declare their prerequisites explicitly.

Run them in dedicated CI jobs where those prerequisites can be provisioned.

### End-to-End

Tests involving the complete Lantern application, crawling, indexing, embeddings, and search.

Run them only in an explicitly provisioned environment.

Do not mix them into ordinary unit-test projects.

## 3. Remove Unnecessary Environment Dependencies

Inspect tests that call:

```csharp
Environment.GetEnvironmentVariable(...)
```

or rely on application startup to load configuration from the host environment.

Determine whether they are genuinely testing environment-variable behavior.

If not, replace the dependency with explicit test configuration.

For example:

```csharp
var settings = new MeilisearchSettings
{
    Host = "http://localhost:7700",
    SearchApiKey = "test-search-key"
};
```

Use the repository's actual settings types and property names.

No real Meilisearch connection should occur in a unit test.

Use dependency injection and fakes to isolate the behavior under test.

Do not introduce hardcoded production credentials.

## 4. Improve Configuration Testability

Review configuration loading and validation.

Prefer dependency injection using the existing .NET configuration abstractions:

- `IConfiguration`
- `IOptions<T>`
- `IOptionsMonitor<T>`, where appropriate

Unit tests should be able to supply values without modifying process-wide environment variables.

Ensure configuration validation can be tested independently of process startup.

Test both:

- Valid configuration.
- Missing or invalid configuration.

Do not remove validation merely to make tests pass.

If environment-variable loading is itself the subject of a test, isolate it and restore any modified process state after execution.

Avoid parallel tests that mutate shared environment variables.

## 5. Refactor HTTP-Based Tests

Tests involving Meilisearch or LlamaPure HTTP requests should use mock HTTP handlers when verifying:

- Request URL construction.
- HTTP method.
- Request serialization.
- Response deserialization.
- Error handling.
- Cancellation.
- Timeout behavior.
- Authentication header generation.

Use `HttpMessageHandler` test doubles or the repository's existing HTTP mocking framework.

Do not require a real server for these behaviors.

Keep separate integration tests for actual protocol compatibility.

## 6. Refactor Filesystem Tests

Remove dependencies on hardcoded local paths such as:

```text
D:\Projects\...
D:\MyDocuments\...
C:\ProgramData\Lantern\...
```

Use temporary test directories and controlled fixtures.

Tests must clean up their own files.

Use cross-platform path APIs.

Ensure Windows and Linux test behavior is equivalent where appropriate.

For tests specifically validating Windows paths, use synthetic path strings without requiring those paths to exist.

Do not rely on files outside the repository unless the test explicitly declares them as optional integration fixtures.

## 7. Refactor Database Tests

Distinguish:

- Pure repository logic tests.
- SQLite integration tests.
- Tests requiring a preexisting Lantern database.

Use isolated temporary SQLite databases for integration tests.

Apply required migrations or schema creation within the test setup.

Do not depend on an existing developer database.

Do not delete or modify production or development databases during testing.

Use unique temporary database paths for concurrent tests.

## 8. Separate Meilisearch Integration Tests

Move tests requiring a real Meilisearch instance into a clearly identified integration category.

Requirements:

- Provision an isolated Meilisearch instance.
- Use dedicated test API keys.
- Use unique test index UIDs.
- Do not assume indexes already exist.
- Create required indexes during setup.
- Wait for asynchronous tasks to complete.
- Verify terminal task outcomes.
- Clean up only resources owned by the tests.

Prefer an automatically provisioned Meilisearch instance in a dedicated CI job.

Do not depend on a developer's local Meilisearch process.

Do not use production indexes.

Tests that can run against mock HTTP responses should remain in the default CI suite.

## 9. Separate LlamaPure and Embedding Integration Tests

The actual embedding model is not required to test most application logic.

Unit tests should cover:

- Embedding configuration.
- Endpoint construction.
- JSON serialization.
- Response validation.
- Error handling.
- Readiness state transitions.
- Retry state management.
- Indexing task reconciliation.

Use deterministic fake embedding vectors where appropriate.

Real inference tests should be separated into a dedicated integration category.

These tests may require:

- A LlamaPure executable or server.
- The configured GGUF model.
- Sufficient CPU or GPU resources.
- An embedding endpoint.
- A real Meilisearch instance.

Do not download large models during every ordinary CI execution.

Use a dedicated runner or explicitly configured integration job when feasible.

Keep the actual embedding integration tests available because they are needed to catch Meilisearch-to-LlamaPure compatibility failures.

## 10. Establish Explicit Test Categories

Use the existing test framework's filtering capabilities.

A recommended logical classification is:

```text
Unit
Component
Integration
EmbeddingIntegration
EndToEnd
```

Use xUnit traits, NUnit categories, or MSTest categories according to the repository's actual framework.

Do not mix multiple incompatible categorization mechanisms unnecessarily.

The default test command must exclude tests that require unavailable external services.

The classification must be visible and documented.

## 11. Correct Test Skipping Behavior

Implement clear rules.

### Unit or Component Tests

Missing environment configuration is not a valid reason to skip.

These tests must provide their own controlled dependencies.

They should pass or fail based on application behavior.

### Integration Tests

If required infrastructure is absent:

- Exclude them from the default test run using explicit categories.
- Run them in dedicated jobs with the required infrastructure.
- If conditional skipping is used, provide a clear reason.
- Do not silently report missing integration verification as success.

### Mandatory Integration CI Jobs

If a job is designated as a required integration test job, missing prerequisites must be treated as a CI configuration failure.

Do not skip all integration tests and report a green result.

## 12. Review Tests for Removal

Remove a test only if it is:

- Obsolete.
- Duplicated without meaningful additional coverage.
- Testing removed application behavior.
- Testing implementation details that are no longer part of the supported contract.
- Permanently coupled to an unsupported environment.
- Impossible to make meaningful without disproportionate maintenance cost.

Before deleting a test:

1. Identify the behavior it protects.
2. Determine whether another test covers that behavior.
3. Decide whether it should be rewritten as a unit or integration test.
4. Document the reason for removal.

Do not remove tests solely because they expose real bugs.

## 13. Update GitHub Actions

Audit the existing GitHub Actions workflows.

Separate the execution paths.

### Default CI

Run on pull requests and normal pushes.

Include:

- Restore.
- Build.
- Unit tests.
- Component tests.
- Cross-platform tests that require no external infrastructure.

This pipeline must not require private environment variables or manually configured services.

### Integration CI

Run when the required services are available.

Provision Meilisearch automatically where practical.

Use isolated test settings and indexes.

Verify service readiness before running the tests.

### Embedding Integration

Run only when the actual LlamaPure server and model are provisioned.

Use an explicitly configured workflow, runner, or documented local command.

Avoid running expensive inference tests on every pull request unless the infrastructure is intentionally available.

Do not weaken default CI to accommodate an optional integration environment.

## 14. Windows and Linux

Verify the default test suite on both Windows and Linux.

Ensure tests do not assume:

- Windows drive letters.
- Windows-only environment variable semantics.
- Case-insensitive filesystems.
- Specific temporary directory locations.
- Localized OS messages.
- Machine-specific file permissions.

Keep OS-specific tests separate where necessary.

Do not claim cross-platform verification from compilation alone.

## 15. Add a CI Baseline

Run the default test suite in a clean environment.

Verify that it succeeds with:

- No Meilisearch server running.
- No LlamaPure server running.
- No embedding model installed.
- No Lantern administrator configured.
- No Meilisearch credentials supplied.
- No developer-specific environment variables configured.

Do not require the absence of all environment variables, since standard .NET and CI runtime variables may be present.

The important requirement is that Lantern-specific external-service configuration is not necessary.

## 16. Documentation

Update relevant English and Japanese developer documentation.

Document:

- Test project structure.
- Test categories.
- Default test command.
- Integration test prerequisites.
- Embedding integration test prerequisites.
- Optional environment variables.
- CI workflow responsibilities.
- How to run integration tests locally.
- Why some tests are excluded from normal CI.

Include copyable commands using the repository's actual test framework.

## Acceptance Criteria

The task is complete when:

1. All existing tests have been reviewed.
2. Environment-dependent tests are identified.
3. Unit tests no longer require real credentials or external services.
4. Component tests use controlled test dependencies.
5. Integration tests are explicitly classified.
6. Default CI excludes optional external-service tests.
7. No meaningful test is deleted solely to make CI green.
8. Real Meilisearch integration coverage is preserved.
9. Real LlamaPure integration coverage is preserved.
10. GitHub Actions workflows reflect the new classification.
11. Default CI passes on a clean Windows environment.
12. Default CI passes on a clean Linux environment.
13. Test execution and prerequisites are documented.
14. Skipped and unexecuted integration tests are reported accurately.

## Required Completion Report

Provide:

- Test projects audited.
- Tests requiring environment variables.
- Tests refactored.
- Tests moved to integration categories.
- Tests removed and the reasons.
- Test infrastructure introduced.
- GitHub Actions changes.
- Default test execution results.
- Integration test execution results.
- Windows and Linux results.
- Remaining environment prerequisites.

Distinguish passed, failed, skipped, and unexecuted tests.

## Final Instructions

Refactor Lantern's automated tests so that the default CI pipeline is independent of local developer configuration.

Prefer test doubles, dependency injection, temporary resources, and explicit test settings over environment-variable dependencies.

Separate real Meilisearch and LlamaPure tests into appropriately provisioned integration suites.

Delete only obsolete or genuinely redundant tests.

Do not hide production defects by weakening assertions or silently skipping critical tests.

**Success means that ordinary CI reliably verifies Lantern without external prerequisites, while optional integration suites remain capable of validating the real Meilisearch and Embedding systems.**
