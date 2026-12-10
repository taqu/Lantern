# Release Hotfix — Missing GitHub Release Assets

## 1. Objective

The expected Lantern distribution packages are not attached to the GitHub Release.

Investigate and correct only the release asset publication failure.

All previously successful build, test, and packaging operations must remain unchanged.

This is not a general CI stabilization or release workflow redesign task.

## 2. Authorized Change Scope

The only initially authorized file is:

`.github/workflows/release.yml`

Within this file, modifications are limited to:

- Release job dependencies.
- Release publication conditions.
- Package artifact transfer.
- Release asset upload.
- Release asset verification.
- Release publication permissions, if required.

Do not rewrite the entire workflow.

If another file must be modified, provide evidence of the necessity before expanding the change scope.

## 3. Investigate the Actual Release Run

Inspect the latest relevant GitHub Actions release run.

Determine:

- The workflow commit SHA.
- The target release tag.
- Whether mandatory tests succeeded.
- Whether package generation succeeded.
- Whether package artifacts were uploaded.
- Whether package artifacts were downloaded by the release job.
- Whether the release publication job was executed or skipped.
- Whether the asset upload step was executed or skipped.
- Whether the correct GitHub Release was targeted.
- Whether the expected release assets exist.

Inspect the actual job conclusions and logs.

Do not assume that a successful overall workflow status proves that release assets were published.

## 4. Inspect Browser Test Dependency Removal

Browser Tests were recently removed from mandatory CI and release execution.

Inspect whether obsolete Browser Test dependencies remain in:

- Job-level needs.
- Job-level if conditions.
- Step-level if conditions.
- Job output expressions.
- Release publication conditions.

Remove only obsolete dependencies that prevent the release publication job from executing.

Preserve dependencies on all remaining mandatory tests and packaging jobs.

Do not bypass mandatory test gates.

Do not restore Browser Tests as mandatory release dependencies.

## 5. Verify Existing Package Artifacts

Determine the actual expected package filenames from the existing packaging configuration.

Verify that all supported platform packages and their required checksum files are generated.

Record:

- Package filename.
- Package location.
- Package size.
- SHA-256 checksum.
- Target platform.
- Artifact name.

Do not change archive formats, filenames, package contents, or supported platforms.

If packaging already succeeds, leave the packaging implementation unchanged.

## 6. Verify Artifact Transfer

If package generation and release publication occur in separate jobs, verify that the generated packages are transferred correctly.

Inspect:

- actions/upload-artifact configuration.
- Artifact names.
- Matrix-specific artifact names.
- actions/download-artifact configuration.
- Download destinations.
- Archive file paths.
- Upload glob patterns.

Ensure that all required platform packages are available in the release publication job.

Do not confuse GitHub Actions workflow artifacts with GitHub Release assets.

A successful actions/upload-artifact step is not sufficient.

## 7. Correct Release Publication

Reuse the existing release publication mechanism wherever possible.

Verify that it:

- Targets the intended repository.
- Targets the intended release tag.
- Uses the correct package paths.
- Includes all required archives.
- Includes all required checksum files.
- Has sufficient repository permissions.
- Propagates upload failures.

Use contents: write for the release publication job if required.

Do not unnecessarily grant write permissions to build or test jobs.

Do not create duplicate releases.

Do not move or overwrite existing Git tags.

Do not overwrite existing release assets without authorization.

## 8. Mandatory Asset Validation

Before uploading release assets, verify that every expected package and checksum file exists.

Fail the release publication job if:

- An expected package is missing.
- An expected checksum file is missing.
- An archive is empty or invalid.
- A checksum does not match its corresponding archive.
- The target release cannot be determined.
- No files match the release upload paths.

Do not silently succeed when no packages are uploaded.

Preserve the existing package verification mechanism if it already satisfies these requirements.

## 9. Verify Remote Release Assets

After uploading the packages, query the actual GitHub Release.

For example:

```powershell
gh release view $tag --json tagName,url,assets
```

Compare the remote asset list against the expected release manifest.

Verify:

- Correct release tag.
- Expected Windows packages.
- Expected Linux packages, where supported.
- Expected checksum files.
- Asset filenames.
- Asset sizes.
- Successful upload state.

Where practical, download the published assets and verify their SHA-256 checksums.

Do not treat automatically generated source code archives as Lantern distribution packages.

Fail the release publication job if any required distribution asset is missing.

## 10. Strictly Prohibited Changes

Do not modify:

- ci.yml.
- Browser Test workflows.
- Browser Test source code.
- Visual regression baselines.
- Unit Tests.
- Integration Tests.
- Component Tests.
- External Embedding Tests.
- Test filters, unless directly required to remove a proven obsolete release dependency.
- Application source code.
- Startup scripts.
- Configuration files.
- NuGet dependencies.
- .NET SDK versions.
- Runner versions.
- Package contents.
- Existing archive generation logic.
- Previously successful build and test steps.

Do not introduce continue-on-error.

Do not use unconditional publication conditions that allow releases after mandatory test failures.

Do not perform unrelated refactoring or formatting changes.

## 11. Verify the Final Git Diff

Execute:

```powershell
git diff --check
git diff --stat
git diff -- .github/workflows/release.yml
```

Verify that changes are limited to the demonstrated release publication defect.

Preserve all unrelated existing working-tree changes.

Verify that the corrected workflow is included in the intended release commit.

Do not validate an old workflow revision and report it as the corrected release.

## 12. Required Completion Report

Provide:

1. Exact root cause of the missing release assets.
2. Failed workflow run URL.
3. Workflow commit SHA.
4. Target release tag.
5. Release job execution status.
6. Expected package filenames.
7. Actual generated package filenames.
8. Actual uploaded asset filenames.
9. Minimal Git diff.
10. Remote release asset verification results.
11. GitHub Release URL.
12. Remaining limitations.

Explicitly confirm that previously successful build, test, and packaging operations were not modified.

## 13. Definition of Done

The task is complete only when:

- All existing mandatory tests remain enabled.
- Previously successful operations remain unchanged.
- All expected distribution packages are generated.
- The release publication job executes successfully.
- All expected distribution packages are attached to the correct GitHub Release.
- All required checksum files are attached.
- Remote release asset verification succeeds.
- No unrelated files or functionality are modified.

A successful workflow without the expected release assets is a failed release.

Do not report completion based solely on a green GitHub Actions status.

Fix only the missing release asset publication.

