# Critical Release Workflow Correction — Repeated Playwright Installation Failure

## Problem

The same Windows Playwright installation failure has been reported repeatedly, despite previous corrective tasks.

Latest failed GitHub Actions run:

- Run ID: 48421710932
- Previous failed run ID: 48417107658

The latest workflow still executes:

```powershell
$options = if ($IsLinux) { @('--with-deps', 'chromium') } else { @('chromium') }
./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install @options
```

The resulting error is:

```text
Invalid installation targets:
'c', 'h', 'r', 'o', 'm', 'i', 'u', 'm'.
```

The previously requested correction is evidently not present in the workflow command executed by the latest release run.

Do not perform another general CI stabilization task.

## 1. Mandatory Investigation Before Editing

Execute:

```powershell
gh run view 48421710932 --json headSha,headBranch,event,workflowName,url

$sha = gh run view 48421710932 --json headSha --jq '.headSha'

git fetch origin --tags

git show "${sha}:.github/workflows/release.yml"

git diff $sha -- .github/workflows/release.yml

git log -p -- .github/workflows/release.yml
```

Inspect the following independently:

- Local working-tree workflow.
- Local committed workflow.
- Remote branch workflow.
- Workflow associated with the failed run.
- Release tag and its target commit.
- Reusable workflows, if applicable.

Identify exactly why the previous correction was not reflected in the latest release execution.

Do not assume that modifying a local file corrects a remote workflow.

## 2. Only Authorized Modification

The only authorized file is:

`.github/workflows/release.yml`

The only authorized change is the affected Playwright Chromium installation command.

Replace:

```powershell
$options = if ($IsLinux) { @('--with-deps', 'chromium') } else { @('chromium') }
./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install @options
```

With:

```powershell
if ($IsLinux) {
    ./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install --with-deps chromium
} else {
    ./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install chromium
}
```

Preserve all surrounding workflow configuration and existing error propagation behavior.

If the current workflow already contains this correction, do not edit it again. Investigate the release commit mismatch instead.

## 3. Strictly Prohibited Changes

Do not modify:

- ci.yml.
- Other release workflow steps.
- Component Tests.
- Browser Tests.
- Test filters.
- Visual baselines.
- Embedding Tests.
- Startup scripts.
- Application source code.
- Dependencies.
- Runner configuration.
- Packaging.
- Artifact upload.
- Previously successful functionality.

Do not refactor anything.

Do not revert existing user changes.

Do not move or overwrite release tags without authorization.

## 4. Verify the Correction

Execute:

```powershell
git diff --check

git diff --stat

git diff -- .github/workflows/release.yml

git grep -n -F 'install @options' -- .github/workflows/release.yml
```

Confirm that no affected Playwright installation command in release.yml still uses the broken argument construction.

Verify that the intended release commit contains the corrected command.

A local modification alone is not sufficient.

A successful execution of ci.yml is not sufficient.

Re-running an old workflow against an unchanged commit is not sufficient.

## 5. Required Evidence

Provide:

- Failed workflow commit SHA.
- Current local commit SHA.
- Remote branch commit SHA.
- Intended release commit SHA.
- Exact explanation of why previous corrections were ineffective.
- Minimal Git diff.
- Corrected workflow content from the intended release commit.
- Actual new release run URL, if executed.
- Windows Chromium installation result.

## 6. Definition of Done

The task is complete only when a new GitHub Actions release run executes the corrected command and successfully installs Chromium on Windows.

If repository permissions or release authorization prevent verification, report the exact blocker.

Do not report completion based solely on editing release.yml.

Do not modify any previously successful component.
