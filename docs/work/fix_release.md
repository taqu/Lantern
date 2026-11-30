# Lantern — Fix Missing GitHub Actions Release Packages

## Objective

Investigate and fix Lantern's GitHub Actions release workflow so that all expected release packages are generated, validated, uploaded as workflow artifacts, and attached to the intended GitHub Release.

Do not assume the packaging step failed without checking the actual workflow logs.

Preserve the existing supported Windows and Linux targets and release naming conventions.

## 1. Audit the Existing Release Workflow

Inspect:

- `.github/workflows/release.yml`
- Other workflows used by the release pipeline
- `.csproj` publish settings
- Packaging scripts
- Release scripts
- Artifact naming conventions
- GitHub Release publishing steps
- Workflow triggers, job dependencies, and conditions

Identify exactly where the pipeline stops.

Determine whether:

1. Packaging was never executed.
2. Packaging failed.
3. Package files were created under unexpected paths.
4. The workflow artifact upload was skipped.
5. The upload matched no files.
6. The release job could not retrieve artifacts.
7. GitHub Release creation failed.
8. GitHub Release was created without attachments.

Report the actual cause with relevant workflow evidence.

## 2. Verify Release Trigger Conditions

Inspect:

```yaml
on:
  push:
    tags:
      - 'v*'
  workflow_dispatch:
```

Adapt this example to the project's existing release policy.

Check all job-level and step-level `if` conditions.

Ensure manual releases do not unexpectedly depend on tag-only conditions.

Do not publish release assets from arbitrary pull requests.

Ensure failed prerequisites prevent publication rather than silently publishing incomplete packages.

If tests are required before release, preserve the quality gate.

## 3. Verify Package Generation

Inspect each `dotnet publish` operation and packaging command.

Verify:

- Correct project.
- Correct runtime identifier.
- Correct build configuration.
- Correct output directory.
- Correct packaging directory.
- Correct archive filename.
- Required application dependencies.
- Required configuration templates and documentation.

Do not assume `dotnet publish` automatically creates a ZIP.

Verify package contents against Lantern's actual deployment requirements.

Do not embed real API keys, local configuration secrets, or developer-specific files in release packages.

## 4. Standardize Package Output Paths

Use a predictable repository-relative staging directory.

For example:

```text
release/
  lantern-win-x64.zip
  lantern-linux-x64.tar.gz
```

These names are illustrative; preserve the project's intended naming scheme.

Use consistent paths in:

- Packaging commands.
- Validation steps.
- `actions/upload-artifact`.
- `actions/download-artifact`.
- GitHub Release publishing.

Consider writing a small package manifest containing the expected filenames.

## 5. Fail When Expected Files Are Missing

Add explicit package validation before upload.

Validate:

- Every required package exists.
- Each package is nonempty.
- Each archive can be opened.
- Required application files are present.
- Package names match expected targets.

The pipeline must fail clearly if required packages are missing.

Do not rely on permissive wildcard matching.

For `actions/upload-artifact`, use:

```yaml
- name: Upload release package
  uses: actions/upload-artifact@v4
  with:
    name: lantern-win-x64
    path: release/lantern-win-x64.zip
    if-no-files-found: error
```

Adapt the path and artifact name to actual output files.

## 6. Handle Multiple Jobs Correctly

GitHub-hosted jobs do not automatically share their working directories.

If build and release publishing run in separate jobs:

1. Build each package.
2. Upload it using `actions/upload-artifact`.
3. Make the release job depend on all required build jobs.
4. Download the uploaded artifacts.
5. Validate the downloaded files.
6. Publish them to GitHub Release.

Do not assume packages created by another job are available through the workspace.

Use distinct artifact names for matrix builds.

Avoid unsupported concurrent writes to the same artifact name.

## 7. Fix GitHub Release Publishing

Inspect the existing release action or GitHub CLI commands.

Confirm that the publishing job has:

```yaml
permissions:
  contents: write
```

Use the built-in `GITHUB_TOKEN` where appropriate.

If using `softprops/action-gh-release`, enable:

```yaml
with:
  files: release/*
  fail_on_unmatched_files: true
```

Use the actual release directory containing the downloaded packages.

Verify the tag name and Release destination.

Do not recreate or overwrite unrelated releases.

Do not report publication success until the expected assets are attached.

## 8. Handle Windows and Linux Packaging

Verify that path handling works on the corresponding runner.

Avoid assuming:

- PowerShell and Bash have identical syntax.
- A Windows filesystem layout exists on Linux.
- Archive utilities are interchangeable.
- Linux executable permissions are preserved by every archive format.

Validate archive contents for each target platform.

Preserve the existing supported target matrix unless a change is explicitly justified.

## 9. Verify Upload Permissions and Errors

Inspect for:

- `Resource not accessible by integration`
- HTTP 403
- HTTP 404
- Missing Release tag
- Missing upload files
- Invalid asset names
- Duplicate asset handling
- Artifact download failures
- Insufficient token permissions

Do not solve permission errors by granting broader token permissions than required.

## 10. Add Release Verification

After publishing, query the GitHub Release assets using the GitHub CLI or API.

Compare the published filenames against the expected package manifest.

Fail the job if a required package is missing.

Verify that each uploaded asset has a nonzero size.

Do not equate successful Release creation with successful asset upload.

## 11. Add Automated Tests

Create a lightweight packaging validation script that can run locally and in GitHub Actions.

Test:

- Valid package output.
- Missing package.
- Empty package.
- Incorrect archive name.
- Missing required contents.
- Multiple target outputs.
- Unexpected output directory.

Keep package validation independent of live Meilisearch, LlamaPure, and private runtime configuration.

## 12. Documentation

Update English and Japanese release instructions.

Document:

- Release triggers.
- Supported platforms.
- Build and packaging commands.
- Package naming.
- Workflow artifacts versus GitHub Release assets.
- Required token permissions.
- How to reproduce packaging locally.
- How to diagnose a missing uploaded package.

## Acceptance Criteria

The fix is complete when:

1. The actual missing-upload cause is identified.
2. All expected packages are generated.
3. Every package passes validation.
4. Every build job uploads its workflow artifact.
5. The release job downloads the correct artifacts.
6. GitHub Release publishing has the necessary permissions.
7. All expected packages appear as Release assets.
8. Missing files cause explicit CI failures.
9. The workflow does not report success for incomplete releases.
10. Windows and Linux release packaging remains functional.

## Required Completion Report

Provide:

- Root cause.
- Workflow files changed.
- Package scripts changed.
- Expected filenames.
- Actual generated filenames.
- Build and upload step outcomes.
- GitHub Release publishing result.
- Actual published asset list.
- Tests executed.
- Remaining limitations.

## Final Instructions

Fix the existing Lantern release workflow rather than replacing its release process unnecessarily.

Trace every package from `dotnet publish` through archive creation, workflow artifact upload, artifact download, and GitHub Release publication.

Use explicit path validation and fail-fast behavior.

Preserve supported platforms, release conventions, credentials, and quality gates.

**Success requires actual downloadable release packages, not merely a green GitHub Actions workflow.**
