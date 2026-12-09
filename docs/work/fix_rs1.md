# RS-1 — Release Build Failure Correction

## 1. Background

The GitHub Actions release workflow currently fails during the Release build.

The build reports:

- 20 warnings.
- 7 compilation errors.
- Exit code 1.

The failure occurs before test execution.

This is not an external embedding dependency failure.

Do not modify test exclusions or embedding test configuration to resolve compilation errors.

## 2. Reported Compilation Errors

### ServiceCollectionExtensions.cs

File:

`src/Lantern.Infrastructure/ServiceCollectionExtensions.cs`

Affected lines:

- Line 108: CS0246 — SearchAssistanceOptions
- Line 109: CS0103 — SearchAssistanceOptions
- Line 112: CS0246 — ISearchSuggestionService
- Line 115: CS0246 — SearchSuggestionService
- Line 115: CS0246 — SearchSuggestionService
- Line 116: CS0246 — SearchSuggestionService

### SimilarDocumentService.cs

File:

`src/Lantern.Infrastructure/Search/SimilarDocumentService.cs`

Affected line:

- Line 197: CS0266 — Cannot implicitly convert type 'double' to 'decimal?'.

## 3. Investigate Repository Completeness

Before modifying production code, inspect:

- Git working-tree status.
- Untracked source files.
- Ignored source files.
- Committed source files.
- Recent commits.
- Release tag commit.
- GitHub Actions checkout commit.
- Project references.
- Namespace declarations.
- Using directives.
- MSBuild compilation conditions.
- Debug and Release configuration differences.

Determine whether the following types exist and are included in the committed source tree:

- SearchAssistanceOptions
- ISearchSuggestionService
- SearchSuggestionService

Use Git and repository search commands to establish whether required source files are missing from the release commit.

Do not assume that files available in the local working tree are present in GitHub Actions.

## 4. Correct Missing Type References

Identify the actual cause of each unresolved type.

Possible causes include:

- Missing source files.
- Untracked source files.
- Incorrect .gitignore rules.
- Missing namespace imports.
- Incorrect namespace declarations.
- Missing project references.
- Conditional compilation.
- Incomplete Search Assistance implementation.
- Incorrect release commit selection.

Implement the minimum necessary correction.

Preserve the existing Search Assistance functionality.

Do not:

- Remove dependency injection registrations merely to make compilation succeed.
- Introduce empty placeholder classes.
- Introduce dummy service implementations.
- Disable Search Assistance.
- Remove existing features or tests.
- Introduce circular project dependencies.

Verify that dependency injection registrations use the intended service interfaces, implementations, configuration sections, and service lifetimes.

## 5. Correct Numeric Type Incompatibility

Inspect the assignment at line 197 of SimilarDocumentService.cs.

Determine the intended numeric type by inspecting:

- Search result DTOs.
- Similar document result models.
- Meilisearch SDK response types.
- Ranking score types.
- Existing search score conversion conventions.

Apply a type-safe conversion consistent with the existing domain model.

Do not globally change public DTO property types merely to resolve one compilation error.

Handle nullable values and non-finite floating-point values appropriately where applicable.

Preserve score precision and ranking behavior.

Add or update a regression test for the corrected score conversion.

## 6. Verify Release Build Locally

Run a clean Release build using the repository's supported .NET SDK.

Use the actual solution file and existing build configuration.

At minimum, execute:

```powershell
dotnet restore
dotnet clean -c Release
dotnet build -c Release --no-restore
```

Resolve all compilation errors.

Do not report success based on an incremental Debug build.

Verify every project included in the solution.

## 7. Verify a Clean Git Checkout

Verify the build using only committed repository contents.

Create a clean temporary checkout or worktree of the candidate release commit.

Do not copy untracked source files from the development directory into the verification environment.

Run:

```powershell
dotnet restore
dotnet build -c Release --no-restore
```

Verify that:

- All required source files are tracked.
- All required projects are present.
- All project references resolve.
- No local-only source files are required.
- No development-machine-specific paths are required.
- The Release build succeeds.

Ensure that the GitHub Actions release workflow checks out the intended commit.

Do not move or overwrite existing release tags without authorization.

## 8. Investigate Dependency Security Warnings

The build log also reports NU1902 and NU1903 warnings for SixLabors.ImageSharp version 2.1.11.

Reported advisories:

- GHSA-gwg2-r3hj-4w44
- GHSA-j3p4-wp97-rph4
- GHSA-j9gm-c75j-xc9q
- GHSA-jjfr-hcj7-qf5w
- GHSA-wmxv-xphr-5c9g

Determine whether ImageSharp is a direct or transitive dependency.

Inspect the current vulnerability advisories and identify a compatible patched version.

Consider:

- API compatibility.
- Target framework compatibility.
- Dependency compatibility.
- Licensing implications for Lantern distribution.
- Existing image extraction and preview behavior.

Address security vulnerabilities in a separate, reviewable change where practical.

Do not suppress vulnerability warnings to conceal the issue.

Run the dependency vulnerability audit again after any dependency update.

## 9. Execute Mandatory Tests

After the entire Release build succeeds, execute all mandatory test suites defined by RS-1.

Preserve the previously established external embedding test separation.

Tests requiring an actual external embedding runtime or model are not mandatory for the standard release.

However:

- Embedding unit tests remain mandatory.
- Mock embedding tests remain mandatory.
- Embedding configuration tests remain mandatory.
- Search and indexing tests remain mandatory.
- All other applicable integration tests remain mandatory.

Do not exclude tests unrelated to external embedding dependencies.

Do not disable projects from the solution to bypass compilation failures.

## 10. Verify GitHub Actions Release

Inspect the existing release workflow.

Verify that:

- The correct Git commit is checked out.
- The supported .NET SDK is installed.
- Restore succeeds.
- Release build succeeds.
- All mandatory tests pass.
- The external embedding test exclusion is correctly applied.
- Publish succeeds.
- Distribution archives are generated.
- Required archives exist before upload.
- Package smoke tests pass.
- Release assets are successfully uploaded.

Do not add continue-on-error to required jobs.

Do not bypass compilation or mandatory test gates.

Preserve the standard release policy that excludes external embedding runtime binaries and model files.

## 11. Scope Restrictions

Do not modify unrelated functionality, including:

- Crawling architecture.
- Meilisearch task lifecycle.
- Document identity.
- Search aggregation.
- Hybrid Search ranking.
- MCP credential management.
- Document Preview architecture.
- Startup configuration architecture.

Limit production changes to demonstrated build failures and necessary dependency security corrections.

## 12. Acceptance Criteria

The task is complete when:

- All six unresolved Search Assistance type-reference errors are corrected.
- The numeric conversion error in SimilarDocumentService.cs is corrected.
- The entire solution builds successfully in Release configuration.
- A clean Git checkout builds successfully without untracked files.
- All mandatory tests pass.
- External embedding dependencies remain optional.
- GitHub Actions CI succeeds.
- The GitHub Actions release workflow succeeds.
- All expected release assets are uploaded.

If actual GitHub Actions execution or release publication is unavailable, report that limitation explicitly.

## 13. Required Verification Report

Provide:

1. Root cause of the missing Search Assistance types.
2. Root cause of the numeric conversion error.
3. Missing or untracked source files discovered.
4. Modified source files.
5. Modified project files, if applicable.
6. Clean Release build results.
7. Clean-checkout Release build results.
8. Mandatory test results.
9. External embedding test exclusion details.
10. Dependency vulnerability audit results.
11. GitHub Actions run URL and results.
12. Generated release archive names.
13. Release asset upload results.
14. Remaining limitations.

Do not report completion solely because the local development environment builds successfully.

The release candidate must be reproducible from committed repository contents.
