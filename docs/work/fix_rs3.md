# RS-1 — Remove Browser Tests from Mandatory CI and Release Gates

## 1. Objective

Browser Tests have repeatedly prevented successful Lantern releases because of browser installation failures, platform-specific rendering differences, test synchronization issues, and external runtime dependencies.

Change the test execution policy so that Browser Tests are optional and no longer block standard CI or release publication.

This is a test execution policy change, not a Browser Test repair task.

## 2. Required Test Policy

The following tests must remain mandatory:

- Release Build.
- Unit Tests.
- Non-browser Integration Tests.
- Component Tests.
- Existing package smoke tests that do not require a browser.
- Release package verification.

The following tests must be optional:

- Browser Tests.
- Visual Regression Tests.
- External Embedding Tests.
- Browser Tests requiring external embedding models.

Do not change the implementation or assertions of any existing test.

## 3. Modify release.yml

Remove Browser Test execution from the mandatory release workflow.

Remove browser-specific steps and jobs, including:

- Playwright browser installation.
- Chromium installation.
- Browser-specific operating system dependency installation.
- Browser Test execution.
- Browser-specific service initialization, if exclusively used by the removed job.
- Browser-specific artifact upload steps.

Remove references to removed Browser Test jobs from release job dependencies.

Preserve shared dependencies required by other tests.

Ensure that remaining dotnet test commands do not implicitly discover and execute Browser Tests.

Where compatible with the existing test categorization, use:

```text
Category!=Browser&Category!=ExternalEmbedding
```

Preserve all other existing test filter conditions.

Do not replace existing filters blindly.

## 4. Modify ci.yml Only Where Necessary

Apply the same optional Browser Test policy to the standard CI workflow.

Remove mandatory Browser Test execution and browser installation steps where applicable.

Do not modify previously successful build, unit test, integration test, or component test steps.

If ci.yml already excludes Browser Tests correctly, leave it unchanged.

## 5. Preserve Optional Browser Tests

Preserve all existing Browser Test source files, screenshot baselines, fixtures, and dependencies.

Provide a separate optional workflow:

```text
.github/workflows/browser-tests.yml
```

Reuse an existing dedicated Browser Test workflow if one already exists.

The optional workflow must:

- Support manual execution through workflow_dispatch.
- Preserve existing supported platform coverage.
- Execute existing Browser Tests.
- Exclude real-model ExternalEmbedding tests unless explicitly provisioned.
- Report actual test failures.
- Remain independent of standard CI and release publication.

Reuse the existing browser-specific workflow steps where practical.

Do not attempt to repair existing Browser Test failures as part of this task.

The optional workflow must not be referenced as a required dependency of the release workflow.

## 6. Strict Change Boundaries

Authorized modifications:

- .github/workflows/release.yml
- .github/workflows/ci.yml, only where necessary
- .github/workflows/browser-tests.yml, if required

All other files must remain unchanged.

Do not modify:

- Production application source code.
- Unit Tests.
- Integration Tests.
- Component Tests.
- Browser Test source code.
- Visual regression baselines.
- Embedding Tests.
- Startup scripts.
- Configuration files.
- NuGet dependencies.
- Playwright versions.
- .NET SDK versions.
- Meilisearch configuration.
- Existing release package contents.
- Existing archive generation logic.
- Release asset upload logic.

Do not perform refactoring, dependency upgrades, formatting cleanup, or unrelated improvements.

## 7. Preserve All Previously Successful Jobs

This requirement is mandatory.

All previously successful non-browser jobs and steps must remain unchanged.

Do not modify their:

- Commands.
- Environment variables.
- Runner versions.
- Service versions.
- Timeout settings.
- Test assertions.
- Test fixtures.
- Artifact paths.
- Packaging behavior.

Only changes necessary to remove Browser Test execution and its release dependencies are permitted.

## 8. Do Not Conceal Test Failures

Do not use:

```yaml
continue-on-error: true
```

Do not suppress test exit codes.

Do not change Browser Tests to report success when they fail.

Browser Tests remain real tests, but they are no longer mandatory release gates.

All remaining mandatory tests must continue to fail CI and release workflows when genuine failures occur.

## 9. Verify the Final Workflow

Verify that the standard release workflow:

- Does not install Chromium.
- Does not install Playwright browsers.
- Does not execute Browser Tests.
- Does not execute ExternalEmbedding tests.
- Executes all remaining mandatory tests.
- Preserves previously successful Component Tests.
- Preserves release package generation.
- Preserves package verification.
- Preserves release asset upload.
- Contains no dependencies on removed Browser Test jobs.

Verify that the optional Browser Test workflow remains independently executable.

Inspect the final Git diff and confirm that no unrelated files have changed.

## 10. Required Completion Report

Report:

1. Removed mandatory Browser Test jobs and steps.
2. Updated test execution filters.
3. Modified workflow files.
4. Remaining mandatory test inventory.
5. Optional Browser Test execution procedure.
6. Final Git diff summary.
7. Actual GitHub Actions results, if available.
8. Remaining limitations.

Explicitly confirm that no previously successful non-browser functionality, tests, or workflow steps were modified.

## 11. Acceptance Criteria

The task is complete when:

- Standard CI does not require Browser Tests.
- Standard Release does not require Browser Tests.
- Chromium installation is no longer performed by standard CI or Release.
- All mandatory non-browser tests remain enabled.
- Browser Test source files remain available.
- Browser Tests can be executed independently.
- Existing release packaging and upload behavior remain unchanged.
- No unrelated files are modified.
- The actual release workflow succeeds.

Do not claim that the release workflow passed unless it was actually executed successfully.

Do not attempt to fix Browser Tests in this task.

The sole objective is to remove Browser Tests from mandatory CI and release execution while preserving all previously successful functionality.
