# RS-1 — Fix Playwright Chromium Installation on Windows

## 1. Reported Error

The Windows GitHub Actions Browser Test job fails during Playwright Chromium installation.

```text
Failed to install browsers
Invalid installation targets:
'c', 'h', 'r', 'o', 'm', 'i', 'u', 'm'.
```

The current workflow uses conditional PowerShell argument construction:

```powershell
$options = if ($IsLinux) {
    @('--with-deps', 'chromium')
} else {
    @('chromium')
}

./tests/Lantern.IntegrationTests/bin/Release/net10.0/playwright.ps1 install @options
```

The Windows branch can produce a scalar string instead of an array, resulting in incorrect argument handling.

## 2. Required Correction

Replace the dynamic argument construction and splatting with explicit platform-specific Playwright invocations.

Use the following implementation:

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

Adapt the script path only if required by the existing build output structure.

## 3. Audit Related Workflows

Inspect all GitHub Actions workflows and test scripts for the same argument construction pattern.

Correct equivalent Playwright installation commands in applicable CI and release workflows.

Preserve the existing operating system matrix.

## 4. Verification

Verify that:

- Windows receives `chromium` as one complete argument.
- Linux receives `--with-deps` and `chromium` as separate arguments.
- Chromium installation succeeds on Windows.
- Chromium installation succeeds on Linux.
- Installation failures correctly fail the workflow step.
- Browser Tests execute after successful installation.
- ExternalEmbedding test filtering remains effective.
- The standard release workflow does not require external embedding models.

## 5. Scope Restrictions

- Do not modify production application code.
- Do not disable Windows Browser Tests.
- Do not remove Linux dependency installation.
- Do not upgrade Playwright unnecessarily.
- Do not install unrelated browsers.
- Do not modify browser test assertions.
- Do not introduce continue-on-error.
- Do not modify crawling, indexing, search, MCP, or Document Preview functionality.

## 6. Acceptance Criteria

The correction is complete when Chromium installation and mandatory Browser Tests succeed on both Windows and Linux GitHub Actions runners.

Report the modified workflow files, actual execution results, GitHub Actions run URLs, and any remaining failures.
