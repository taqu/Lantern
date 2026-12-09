# RS-1 — Windows Component Test Fix Only

## 1. Objective

Fix the Windows Component Test failures without modifying any functionality, tests, or GitHub Actions jobs that are already working.

The remaining reported release blocker is the Windows Component Test suite.

This is a strictly scoped corrective task.

Do not perform general release stabilization, refactoring, dependency updates, or unrelated improvements.

## 2. Current Test Results

The Windows GitHub Actions runner executes:

```powershell
python -B -m unittest discover -s scripts -p 'test_*.py'
```

Results:

- Total: 30
- Passed: 21
- Failed: 9
- Duration: 5.846 seconds

The reported startup test failures share the following PowerShell parser error:

```text
start-lantern.ps1:94 char:34

if (-not (Test-Path $ModelFile)) {
                                 ~

Missing closing '}' in statement block or type definition.

FullyQualifiedErrorId : MissingEndCurlyBrace
```

The startup script fails before its configuration initialization and application startup logic can execute.

## 3. Strict Change Boundary

The only initially authorized production file modification is:

- `start-lantern.ps1`

Locate its actual repository path before making changes.

All other files are outside the authorized modification scope.

In particular, do not modify:

- GitHub Actions workflows.
- Release packaging scripts.
- Browser Tests.
- Visual regression baselines.
- Embedding Tests.
- Existing successful Component Tests.
- `scripts/test_start_lantern.py`.
- `appsettings.example.json`.
- Linux startup scripts.
- Shutdown scripts.
- C# application source code.
- Project files.
- NuGet dependencies.
- Meilisearch integration.
- Crawling and indexing.
- Search functionality.
- MCP functionality.
- Document Preview.

If investigation proves that another file must be modified, report the evidence and stop before modifying that file.

## 4. Investigate the Parser Error

Inspect the complete `start-lantern.ps1` script, particularly the block beginning near line 94:

```powershell
if (-not (Test-Path $ModelFile)) {
```

Identify the actual parser error.

Investigate:

- Missing closing braces.
- Unbalanced parentheses.
- Unterminated strings.
- Invalid here-string termination.
- PowerShell version compatibility.
- Script file encoding.
- Differences between the repository script and the temporary script executed by the tests.

Do not blindly insert a closing brace at the reported line.

The reported parser location may not be the actual location of the underlying syntax error.

## 5. Verify PowerShell Compatibility

Inspect `scripts/test_start_lantern.py` without modifying it.

Identify the PowerShell executable used by the test launcher.

Determine whether the tests invoke:

- Windows PowerShell 5.1 (`powershell.exe`).
- PowerShell 7 (`pwsh.exe`).

Validate the startup script using the same PowerShell executable used by the failing tests.

Also verify compatibility with other PowerShell versions officially supported by Lantern.

If the failure is caused by script encoding, apply the minimum necessary encoding correction.

Do not change the test launcher to bypass a supported PowerShell environment.

## 6. Validate Script Syntax Before Running Tests

Use the PowerShell AST parser to inspect the entire script.

For example:

```powershell
$tokens = $null
$parseErrors = $null
$path = (Resolve-Path "./start-lantern.ps1").Path

[System.Management.Automation.Language.Parser]::ParseFile(
    $path,
    [ref]$tokens,
    [ref]$parseErrors
) | Out-Null

if ($parseErrors.Count -gt 0) {
    $parseErrors | Format-List *
    exit 1
}

Write-Host "PowerShell syntax validation passed."
```

Adapt the script path to the existing repository layout.

Run this validation using the PowerShell version used by the failing Component Tests.

All parser errors must be eliminated.

## 7. Implement the Minimum Correction

Correct only the demonstrated startup script defect.

Preserve all existing startup behavior, including:

- Installation-root resolution.
- Portable installation.
- Configuration template initialization.
- Existing configuration preservation.
- Application-compatible JSON syntax.
- Secret initialization.
- Setup failure handling.
- Setup retry behavior.
- Optional embedding model detection.
- Operation without an external embedding model.
- Existing application startup behavior.
- Existing error messages.
- Existing exit codes.

Do not rewrite the startup script.

Do not redesign embedding initialization.

Do not introduce new configuration options.

Do not perform formatting-only changes or unrelated cleanup.

## 8. Preserve Existing Component Test Assertions

The existing Component Tests are the acceptance contract.

Do not:

- Delete tests.
- Skip tests.
- Modify expected error messages.
- Weaken assertions.
- Change test fixtures to conceal the parser error.
- Change PowerShell executables merely to avoid the failure.
- Introduce conditional test exclusions.
- Ignore process exit codes.

Correct the startup script so that the existing tests pass without modification.

## 9. Execute Targeted Tests

First, execute only the startup script tests:

```powershell
python -B -m unittest discover -s scripts -p 'test_start_lantern.py' -v
```

Verify that all startup tests pass.

If any test continues to fail, investigate that specific failure without expanding the authorized change scope.

## 10. Execute the Complete Component Test Suite

After the targeted tests pass, execute the exact command used by GitHub Actions:

```powershell
python -B -m unittest discover -s scripts -p 'test_*.py'
```

Expected result:

```text
Ran 30 tests

OK
```

Required results:

- Passed: 30
- Failed: 0
- Skipped: 0

All previously passing tests must remain passing.

Do not change the discovered test count.

## 11. Verify the Final Git Diff

Before reporting completion, inspect:

```powershell
git status --short
git diff --stat
git diff --check
git diff
```

Verify that the task's changes are limited to the authorized startup script.

Preserve any unrelated pre-existing working-tree changes.

Do not revert or overwrite user changes.

The final patch must contain only the minimum necessary correction.

## 12. GitHub Actions Verification

Verify the correction using the existing Windows Component Test job.

Do not modify the workflow.

Do not add continue-on-error.

Do not alter test filters, runner versions, dependencies, or release gates.

Once the correction is included in an authorized release candidate commit, verify the existing GitHub Actions release workflow.

Do not move existing release tags or publish a new release without authorization.

Previously successful jobs must remain unchanged and successful.

## 13. Required Completion Report

Provide:

1. Exact root cause of the PowerShell parser error.
2. PowerShell executable and version used by the tests.
3. Modified file and line numbers.
4. Minimal patch.
5. PowerShell syntax validation result.
6. Targeted startup test results.
7. Complete Component Test results.
8. Final Git diff summary.
9. Windows GitHub Actions results, if executed.
10. Remaining limitations.

Explicitly confirm whether any previously successful functionality or test configuration was modified.

## 14. Definition of Done

The task is complete only when:

- The PowerShell parser error is resolved.
- All existing startup tests pass.
- All 30 Component Tests pass.
- No existing tests are modified, skipped, or removed.
- Previously successful functionality remains unchanged.
- Previously successful GitHub Actions configurations remain unchanged.
- The patch is limited to the demonstrated defect in `start-lantern.ps1`.

If GitHub Actions execution is unavailable, report local verification separately and do not claim that the remote release workflow has passed.

Fix only the remaining Windows Component Test failure. Do not make unrelated improvements.
