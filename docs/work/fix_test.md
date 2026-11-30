# Lantern — Fix Missing Extraction Test Fixtures in GitHub Actions

## Objective

Fix GitHub Actions test failures caused by missing Office document fixtures in `Lantern.IntegrationTests`.

The affected tests must run successfully on clean Windows and Linux CI environments without relying on developer-local files or environment variables.

Do not delete or skip valid extraction tests merely because their fixture files are missing.

## Reported Failures

```text
Failed:
Lantern.IntegrationTests.Extraction.ExtractionTests
    .Xlsx_ChunksPreserveSheetNames

Missing extraction fixture:
tests/Lantern.IntegrationTests/bin/Release/net10.0/
samples/sample.xlsx
```

```text
Failed:
Lantern.IntegrationTests.Extraction.ExtractionTests
    .Pptx_ChunksPreserveSlideNumbers

Missing extraction fixture:
tests/Lantern.IntegrationTests/bin/Release/net10.0/
samples/sample.pptx
```

The failures occur inside:

```text
ExtractionTests.GetSamplePath(String filename)
ExtractionTests.cs:line 20
```

The tests currently fail before exercising the actual extraction functionality.

## 1. Inspect the Existing Test Project

Inspect:

- `tests/Lantern.IntegrationTests/Extraction/ExtractionTests.cs`
- `tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj`
- Existing `samples` or `Samples` directories.
- Existing extraction fixtures.
- `.gitignore`
- `.gitattributes`
- GitHub Actions workflows.

Determine how the tests locate fixture files and which fixtures they require.

Do not assume only the two reported tests are affected.

Search for every use of `GetSamplePath()` and every referenced sample filename.

## 2. Verify Fixture Files Are Tracked by Git

Verify whether `sample.xlsx` and `sample.pptx` are actually committed.

Useful commands:

```bash
git ls-files tests/Lantern.IntegrationTests
git check-ignore -v tests/Lantern.IntegrationTests/samples/sample.xlsx
git check-ignore -v tests/Lantern.IntegrationTests/samples/sample.pptx
```

Distinguish between:

- Files present only on a developer's machine.
- Files ignored by Git.
- Files tracked under different filenames.
- Files located in a different directory.
- Git LFS pointers or unavailable LFS objects.
- Files genuinely absent from the repository.

Do not modify global ignore rules unnecessarily.

If a narrow exception is needed for test fixtures, add only the appropriate exception.

## 3. Restore Missing Fixtures

If the repository does not contain the required samples, add small, deterministic, non-sensitive Office documents.

Use valid OOXML files, not empty placeholder files.

### `sample.xlsx`

Create a valid XLSX workbook containing multiple worksheets with clearly identifiable names and sample cell content.

Ensure the data satisfies the existing test's intended assertions.

The test must verify that extraction and chunking preserve worksheet names.

### `sample.pptx`

Create a valid PPTX presentation with multiple slides and distinguishable slide content.

Ensure the test can verify the intended slide-number metadata.

Do not weaken existing assertions simply to match new fixtures.

### Security and repository hygiene

Fixtures must:

- Contain no private documents or personal information.
- Be reasonably small.
- Use deterministic content.
- Avoid external references and macros.
- Be committed to the repository.
- Work without Microsoft Office or LibreOffice installed.

Use existing fixtures where possible rather than generating duplicates.

## 4. Fix MSBuild Fixture Copying

Update `Lantern.IntegrationTests.csproj` so that required fixtures are copied to the test output directory.

For example, when appropriate for the existing project configuration:

```xml
<ItemGroup>
  <None Update="samples/**/*">
    <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
  </None>
</ItemGroup>
```

If the files are not already included as MSBuild items, use an appropriate explicit `Include` declaration instead.

Avoid duplicate item declarations and `NETSDK1022` errors.

Preserve relative fixture paths.

Verify both Debug and Release builds.

If the project uses a separate test publish or deployment process, add `CopyToPublishDirectory` only where needed.

## 5. Correct Fixture Path Resolution

Review `ExtractionTests.GetSamplePath()`.

Prefer:

```csharp
Path.Combine(
    AppContext.BaseDirectory,
    "samples",
    filename);
```

if the test project's output-copy contract places fixtures there.

Do not rely on:

- The current working directory.
- Repository checkout location.
- Absolute developer paths.
- Windows drive letters.
- Visual Studio-specific working directories.
- Environment variables pointing to test samples.

Use one well-defined fixture-location convention across the test project.

Ensure directory names and filenames match exactly on Linux.

Do not introduce a chain of filesystem fallbacks that hides missing fixture packaging.

## 6. Verify Fixture Integrity

Check that the committed files are valid Office documents.

XLSX and PPTX are ZIP-based OOXML formats.

Verify their package structure and that the existing extraction implementation can open them.

For example, confirm that the files contain the expected OOXML entries rather than plain text renamed with an Office extension.

The tests must evaluate actual extraction functionality, not merely file existence.

## 7. Add Fixture Packaging Validation

Add a small deterministic check to ensure all required fixtures are present in the test output directory.

Validate the files using the existing fixture loading utilities.

Preserve clear failure messages showing the expected path.

Avoid making every extraction test depend on a separate external setup command.

Do not create fixtures dynamically inside individual tests unless dynamic generation is required by their specific behavior.

## 8. Verify on a Clean Checkout

Reproduce GitHub Actions conditions using a clean repository checkout or equivalent isolated worktree.

Run:

```bash
dotnet restore
dotnet build tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj \
  --configuration Release

dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj \
  --configuration Release \
  --no-build
```

Confirm:

- Fixtures exist under `bin/Release/net10.0/samples/`.
- The XLSX test passes.
- The PPTX test passes.
- Other extraction tests still pass.
- No local environment variables are needed.
- No external Meilisearch or LlamaPure service is required for these extraction tests.

Run the same verification on Windows and Linux where available.

## 9. Review GitHub Actions

Check the test workflow for:

- Correct checkout behavior.
- Git LFS configuration, if needed.
- Working directory.
- Release build configuration.
- Test filters.
- Build/test output paths.
- Artifact cleanup operations that might remove fixtures.

Do not add manual copying steps to GitHub Actions if MSBuild can manage fixture deployment correctly.

Prefer a solution that also works with local `dotnet test`.

## 10. Regression Coverage

Ensure the following tests pass with real fixtures:

- `Xlsx_ChunksPreserveSheetNames`
- `Pptx_ChunksPreserveSlideNumbers`
- Other tests using `GetSamplePath()`

Verify that the assertions still meaningfully check extracted worksheet names, slide numbers, and chunk metadata.

Do not replace these tests with fixture-existence-only assertions.

## Acceptance Criteria

The fix is complete when:

1. All required extraction fixtures are tracked by Git.
2. Fixtures contain valid test documents.
3. MSBuild copies them into the expected output directory.
4. `GetSamplePath()` resolves them reliably.
5. Linux filename casing is correct.
6. The two reported tests pass in Release mode.
7. Other extraction tests are not regressed.
8. A clean checkout passes without developer-local configuration.
9. The tests do not require Meilisearch, LlamaPure, or embedding model files.
10. GitHub Actions passes the affected tests without skipping them.

## Required Completion Report

Report:

- Root cause of missing fixtures.
- Files added or updated.
- Changes to `.csproj`.
- Changes to fixture path resolution.
- Changes to GitHub Actions, if any.
- Test commands executed.
- Windows test results.
- Linux test results.
- Any remaining missing fixtures.

Distinguish actual passing results from tests that were not executed.

## Final Instructions

Repair fixture ownership and deployment rather than removing the extraction tests.

The repository must contain every fixture required by the default CI test suite.

Use MSBuild to copy fixtures consistently.

Do not rely on the developer's filesystem, manually configured environment variables, or a specific working directory.

Preserve meaningful XLSX and PPTX extraction coverage.

**Success requires the reported tests to pass from a clean GitHub Actions checkout on Linux, while remaining compatible with local Windows development.**
