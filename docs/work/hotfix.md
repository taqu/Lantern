# Hotfix — Restore Playwright Installation Fix in release.yml

## 1. Reported Regression

The GitHub Actions release workflow still executes the previously identified broken Playwright installation command.

```powershell
$options = if ($IsLinux) { @('--with-deps', 'chromium') } else { @('chromium') }

./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install @options
```

On Windows, this produces:

```text
Failed to install browsers
Invalid installation targets:
'c', 'h', 'r', 'o', 'm', 'i', 'u', 'm'.
```

This is the same failure that was previously reported and corrected.

## 2. Authorized Change Scope

The only authorized file modification is:

```text
.github/workflows/release.yml
```

Modify only the affected Playwright Chromium installation step.

All previously successful functionality, tests, and workflow steps must remain unchanged.

## 3. Required Correction

Replace the conditional argument construction and splatting with explicit platform-specific invocations:

```yaml
- name: Install Playwright Chromium
  shell: pwsh
  run: |
    $script = "./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1"

    if ($IsLinux) {
        & $script install --with-deps chromium
    }
    else {
        & $script install chromium
    }

    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
```

Preserve the existing step name and surrounding workflow configuration where appropriate.

Do not use `$options` or argument splatting for this installation command.

## 4. Investigate Why the Previous Fix Was Missing

Inspect the Git history and determine whether:

- The previous fix was applied only to ci.yml.
- The fix was never committed.
- The fix was reverted by a subsequent change.
- The release workflow executed an older commit or tag.

Compare the workflow executed by the failed GitHub Actions run with the current committed workflow.

Do not modify Git history or existing release tags.

If the current release.yml already contains the correct implementation, do not make unnecessary changes. Report the commit or release tag mismatch instead.

## 5. Strict Prohibitions

Do not modify:

- ci.yml.
- Other release workflow steps.
- Windows Component Tests.
- Linux Component Tests.
- Browser Test implementation.
- Browser Test filters.
- Visual regression baselines.
- Embedding Tests.
- Playwright package versions.
- .NET SDK versions.
- Runner versions.
- Startup scripts.
- Configuration files.
- Application source code.
- Release packaging.
- Artifact upload configuration.

Do not perform refactoring, formatting cleanup, dependency updates, or unrelated improvements.

Do not introduce continue-on-error.

## 6. Verify the Minimal Patch

Execute:

```powershell
git diff --check
git diff --stat
git diff -- .github/workflows/release.yml
```

Confirm that only the affected Playwright installation step has changed.

Verify that Windows receives:

```powershell
playwright.ps1 install chromium
```

Verify that Linux receives:

```powershell
playwright.ps1 install --with-deps chromium
```

Preserve all unrelated pre-existing working-tree changes.

## 7. Acceptance Criteria

- Chromium installation succeeds on Windows.
- Chromium installation remains functional on Linux.
- Existing Browser Test filters remain unchanged.
- All previously successful workflow steps remain unchanged.
- No application source files are modified.
- No test files are modified.
- No unrelated workflow changes are introduced.
- The release workflow executes the corrected committed version.

## 8. Completion Report

Report only:

1. Why the previous fix was missing.
2. The minimal Git diff.
3. The commit used by the failed workflow.
4. Verification results.
5. Whether the corrected release workflow has actually been executed.

Do not claim that GitHub Actions passed unless the corrected workflow was executed successfully.

Fix only this regression. Do not modify any previously successful component.
