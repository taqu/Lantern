# Startup Configuration Initialization

## 1. Objective

Modify `Start-Lantern.ps1` to automatically generate `appsettings.json` from `appsettings.example.json` when starting Lantern for the first time.

The example configuration file must be the single authoritative distribution template for user-configurable default settings.

## 2. Required Startup Behavior

Before starting any managed application processes:

1. Resolve the Lantern installation directory independently of the current working directory.
2. Locate `appsettings.json` and `appsettings.example.json` in the appropriate configuration directory.
3. If `appsettings.json` does not exist:
   - Verify that `appsettings.example.json` exists.
   - Validate the template.
   - Copy the template to `appsettings.json`.
   - Report that the initial configuration has been created.
4. If `appsettings.json` already exists:
   - Preserve the file without modification.
   - Do not copy or merge the example configuration into it.
5. Validate the effective configuration file.
6. Continue the existing Lantern startup procedure.

If configuration initialization or validation fails, stop the startup procedure and display an actionable error message.

## 3. Path Resolution

Use the existing installation-root resolution mechanism or `$PSScriptRoot`, as appropriate.

Do not depend on:

- The current working directory.
- Hardcoded absolute paths.
- `%ProgramData%` as a mandatory configuration location.

Preserve the existing portable installation design.

The generated configuration must be located where the Lantern application actually loads its configuration.

## 4. Configuration Template

Use `appsettings.example.json` directly as the source of the initial configuration.

Requirements:

- Do not duplicate configuration defaults in PowerShell.
- Do not construct a separate configuration schema inside the startup script.
- Preserve all template properties and values.
- Preserve UTF-8 encoding.
- Do not overwrite existing user configuration.
- Do not automatically merge newly introduced settings into existing configuration files.
- Do not generate real credentials inside the JSON file.

Continue to use the existing secret initialization and protection mechanisms.

## 5. Release Packaging

Update the release packaging process where necessary.

The distribution package must include:

- `Start-Lantern.ps1`
- `appsettings.example.json`
- Other existing required runtime files

A clean distribution package must not contain a user-specific `appsettings.json`.

Ensure that the publish process does not accidentally include a development configuration file that prevents first-run configuration generation.

Preserve existing configurations during upgrades.

## 6. Linux Consistency

If an equivalent Linux startup script exists, apply the same configuration initialization behavior to that script.

Do not introduce a new startup architecture as part of this task.

## 7. Regression Tests

Add tests covering:

- First startup without `appsettings.json`.
- Successful generation from the example configuration.
- Byte-for-byte preservation of the template during copying.
- Repeated startup without modifying existing configuration.
- Preservation of user-modified configuration values.
- Missing configuration template.
- Invalid template JSON.
- Invalid existing configuration JSON.
- Configuration directory write failures.
- Startup from a different working directory.
- Installation paths containing spaces and non-ASCII characters.

Verify the actual release package in a clean installation directory.

## 8. Documentation

Update the English and Japanese Quick Start documentation.

Explain that:

- `appsettings.json` is automatically generated during first startup.
- `appsettings.example.json` is the distribution template.
- Users should modify `appsettings.json` for their local configuration.
- Subsequent startup operations preserve existing settings.
- Updating the example configuration does not automatically overwrite existing settings.

## 9. Scope Restrictions

- Do not modify crawling or indexing behavior.
- Do not modify Meilisearch task lifecycle management.
- Do not modify document identity generation.
- Do not modify search ranking or aggregation.
- Do not modify MCP credential management.
- Do not modify Document Preview behavior.
- Do not introduce unrelated configuration architecture changes.

## 10. Acceptance Criteria

The task is complete when:

- A clean release package generates `appsettings.json` on first startup.
- The generated configuration matches `appsettings.example.json`.
- Subsequent startups preserve existing configuration.
- Configuration failures produce meaningful errors.
- The startup script works independently of the current working directory.
- Existing startup and secret management functionality remains operational.
- Automated regression tests pass.

Provide the modified file list, test results, and any remaining limitations.
