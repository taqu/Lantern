# Release Package Completeness and Configuration Documentation

## 1. Background

The current Lantern documentation describes operational scripts such as:

```powershell
.\scripts\Backup-Lantern.ps1
```

However, these scripts are not included in the distributed release package.

In addition, there is no comprehensive configuration reference for `appsettings.json`. Users cannot easily determine which configuration options are available, what their default values are, or how to configure Lantern for their environment.

These inconsistencies reduce the reliability and usability of Lantern as a self-hosted search system.

## 2. Objectives

- Ensure that all documented operational scripts are included in the appropriate release packages.
- Ensure that Lantern can be installed, configured, operated, backed up, and restored without cloning the source repository.
- Provide comprehensive configuration documentation for `appsettings.json`.
- Establish consistency between the implementation, documentation, and release artifacts.
- Prevent future packaging and documentation regressions through automated validation.

## 3. Audit the Existing Implementation

Before making changes, inspect:

- All operational scripts in the repository.
- All script references in Markdown documentation.
- All documented commands and file paths.
- All `appsettings*.json` files.
- Strongly typed configuration classes.
- Configuration binding and validation logic.
- Configuration providers and override mechanisms.
- GitHub Actions release workflows.
- Release packaging scripts.
- Existing Windows and Linux distribution layouts.
- English and Japanese documentation.

Classify each discovered inconsistency as one of the following:

1. The implementation exists but is missing from the release package.
2. The documentation references an unimplemented feature.
3. The documentation contains an obsolete command or path.
4. The implementation contains undocumented configuration options.
5. The documented default value differs from the actual runtime default.
6. Platform-specific behavior is not properly documented.

Do not assume that the examples in this instruction represent the complete list of affected files.

## 4. Operational Script Completeness

### 4.1 Required Audit

Identify every operational script referenced by the user-facing documentation.

This includes, where applicable:

- Installation and initialization.
- Starting and stopping Lantern.
- Restarting Lantern.
- Backup and restore.
- Health and status checks.
- Configuration validation.
- Upgrade and migration.
- Credential management.
- Uninstallation.

For every documented script, determine whether it exists, whether it works, and whether it is included in the release package.

If a documented script is missing from the implementation, either implement the required functionality or correct the documentation when the reference is obsolete.

Do not silently remove valid operational functionality from the documentation merely to make packaging validation pass.

### 4.2 Distribution Directory Resolution

Operational scripts must resolve the Lantern installation directory relative to their own location, rather than relying on the current working directory.

For PowerShell scripts, use `$PSScriptRoot` where appropriate.

For Linux shell scripts, use an equivalent script-relative directory resolution mechanism.

Requirements:

- Do not hardcode installation paths.
- Do not assume that Lantern is installed on the system drive.
- Support installation paths containing spaces and non-ASCII characters.
- Preserve the existing installation-root-based directory design.
- Respect explicitly configured external data directories.
- Do not require access to the source repository.
- Do not require administrator privileges for operations that do not inherently need them.

## 5. Backup and Restore

Audit the existing backup and restore functionality.

At a minimum, determine how the following data is protected and recovered:

- Lantern application configuration.
- Crawler configuration and schedules.
- Application database.
- Meilisearch indexes and persistent data.
- Authentication and authorization information.
- Secret-store data.
- Custom dictionaries and other user-managed resources, if applicable.

### 5.1 Backup Requirements

The backup mechanism must:

- Produce a clearly identifiable backup artifact.
- Include a backup manifest containing the Lantern version, backup format version, creation timestamp, and included components.
- Ensure consistency across databases and search-engine data.
- Use supported backup mechanisms for running services, or explicitly stop services when required.
- Avoid copying actively modified database files without a consistency mechanism.
- Report incomplete or failed backups clearly.
- Return a non-zero exit code on failure.
- Never print secrets or credentials to standard output or logs.

If stopping Lantern is required, preserve and restore its previous running state where practical.

### 5.2 Restore Requirements

The restore mechanism must:

- Validate the backup manifest before modifying existing data.
- Validate archive integrity.
- Reject unsafe archive paths.
- Detect incompatible backup versions.
- Avoid silently overwriting existing data.
- Provide actionable error messages.
- Document whether reindexing is necessary after restoration.
- Clearly describe the recovery procedure after a failed restore.

### 5.3 Secret Store Portability

Pay particular attention to platform-specific secret storage.

Windows DPAPI-protected secrets may not be portable between machines or user accounts.

Linux file-based secrets must preserve appropriate ownership and restrictive file permissions.

Distinguish between:

- Restoration on the same machine and under the same account.
- Migration to another machine.
- Migration to another operating system.

Do not claim that a backup is fully portable unless the secret recovery mechanism actually supports that scenario.

Document credential regeneration or reconfiguration procedures where required.

Never silently introduce plaintext secret exports.

## 6. Configuration Reference

### 6.1 Documentation Files

Create a comprehensive configuration reference in both English and Japanese.

Use the existing documentation directory structure.

Suggested filenames:

```text
docs/en/configuration.md
docs/ja/configuration.md
```

If equivalent pages already exist, extend them instead of creating duplicate documentation.

Add the configuration reference to the existing navigation structure and link it from the installation and administration guides.

### 6.2 Configuration Inventory

Document every supported user-configurable setting.

Inspect actual configuration binding code rather than relying exclusively on the contents of the default `appsettings.json`.

Include configuration options related to the following areas where they exist:

- Application hosting.
- HTTP and HTTPS endpoints.
- Authentication and authorization.
- Session and cookie behavior.
- Database configuration.
- Storage and directory paths.
- Meilisearch connection settings.
- Meilisearch process management.
- Index configuration.
- Keyword search.
- Hybrid search.
- Embedding services.
- Document extraction.
- Document chunking.
- Crawler behavior.
- Crawler scheduling.
- Background workers.
- Logging.
- Timeouts and retry policies.
- Resource limits.
- Secret management.
- MCP integration.

These categories are audit targets, not instructions to introduce new configuration options.

Do not invent configuration keys that are not supported by the implementation.

### 6.3 Required Information per Setting

Each configuration entry must document:

| Field | Description |
|---|---|
| Configuration key | Full hierarchical configuration key |
| Type | Boolean, integer, string, array, object, etc. |
| Default | Actual effective runtime default |
| Required | Whether an explicit value is required |
| Description | Purpose and behavior |
| Valid values | Supported values, ranges, and formats |
| Unit | Seconds, milliseconds, bytes, etc. |
| Platform | Windows, Linux, or all platforms |
| Restart required | Whether changes require restarting Lantern |
| Sensitive | Whether the value contains sensitive information |
| Example | A valid configuration example |

Clearly distinguish between static defaults, dynamically generated values, and environment-dependent defaults.

### 6.4 Configuration Loading and Precedence

Document the actual configuration provider order used by Lantern.

Explain, where supported:

- `appsettings.json`.
- Environment-specific configuration files.
- Environment variables.
- Command-line arguments.
- Installation-specific configuration files.
- Secret-store values.
- Runtime-generated defaults.

Do not assume that Lantern follows the standard ASP.NET Core configuration precedence without verifying its actual initialization code.

Document:

- Configuration file locations.
- Relative path resolution rules.
- Environment variable naming conventions.
- Override behavior.
- Configuration reload behavior.
- Restart requirements.
- The behavior when a setting is missing.
- The behavior when a setting is invalid.

Provide examples of overriding individual configuration values without requiring users to replace the entire configuration file.

## 7. Configuration Examples

Provide practical, validated configuration examples for supported deployment scenarios:

- Default standalone installation.
- Installation on a non-system drive.
- Custom application data directory.
- Keyword-only search.
- Hybrid search with embedding enabled.
- Large document collections.
- External Meilisearch instance, if supported.
- Restricted local-network deployment, if supported.
- Troubleshooting and diagnostic logging.

All examples must use actual supported configuration keys.

Examples must not contain real credentials, API keys, or other secrets.

Clearly identify example values that users must replace.

Do not introduce new runtime features solely to make an example possible.

## 8. Configuration Validation and Schema

Investigate whether the existing strongly typed configuration classes can be used to generate a machine-readable configuration inventory or JSON Schema.

Where practical, provide:

```text
appsettings.schema.json
```

The schema should describe:

- Supported application-specific properties.
- Property types.
- Default values where accurately representable.
- Enumerated values.
- Numeric constraints.
- Required properties.
- Descriptions.

Ensure that the schema does not incorrectly reject valid ASP.NET Core or third-party configuration sections.

If reliable schema generation is not feasible within the existing architecture, document the limitation and implement a configuration inventory validation mechanism instead.

Avoid introducing another manually maintained source of truth that can drift from the implementation.

## 9. Release Package Layout

Review and correct the release package assembly process.

A conceptual distribution layout is shown below:

```text
Lantern/
├── application binaries
├── appsettings.json
├── appsettings.schema.json
├── scripts/
│   ├── initialization scripts
│   ├── service management scripts
│   ├── backup scripts
│   └── restore scripts
├── docs/
├── README.md
├── LICENSE
└── release-manifest.json
```

This layout is illustrative.

Preserve the existing distribution structure unless a change is necessary to correct an identified issue.

Requirements:

- Include all operational scripts documented for the target platform.
- Include the required runtime configuration files.
- Include configuration documentation or an accessible offline documentation entry point.
- Include required third-party notices and licenses.
- Preserve executable permissions for Linux scripts.
- Exclude development-only files, test data, and development credentials.
- Exclude generated secrets and machine-specific configuration.
- Do not overwrite user-managed configuration during upgrades without an explicit migration mechanism.

## 10. GitHub Actions Release Validation

Add an automated release package validation stage.

Validation must operate on the actual generated release archive, not merely on the repository directory or intermediate build output.

For every supported release platform:

1. Build the release package.
2. Extract the archive into a clean temporary directory.
3. Validate required files and directories.
4. Validate documented operational script references.
5. Validate configuration files.
6. Validate the release manifest.
7. Execute safe, non-destructive smoke tests.
8. Publish the release artifact only after validation succeeds.

### 10.1 Package Manifest

Introduce or extend a machine-readable package manifest that identifies required distribution components.

The manifest should distinguish:

- Common files.
- Windows-specific files.
- Linux-specific files.
- Optional components.
- Platform-specific executable requirements.

Avoid maintaining unrelated file lists across multiple workflow definitions.

### 10.2 Documentation Reference Validation

Implement automated checks for operational script references in user-facing documentation.

The validation must detect:

- References to nonexistent scripts.
- References to scripts missing from the applicable release package.
- Incorrect filename casing.
- Incorrect relative paths.
- References to unsupported platform-specific commands.

Distinguish source-development commands from release-package commands.

A valid source-development example must not be incorrectly treated as a required release artifact.

### 10.3 Configuration Documentation Validation

Implement a mechanism that compares the supported application-specific configuration inventory with the configuration reference.

Detect:

- Undocumented configuration keys.
- Obsolete documented keys.
- Incorrect documented defaults where automatically verifiable.
- Invalid example configuration values.
- Missing entries in either English or Japanese documentation.

Handle dynamic defaults and extensible third-party configuration sections appropriately.

## 11. Testing

Add or update automated tests covering:

- Release package completeness.
- Operational script path resolution.
- Installation paths containing spaces.
- Installation paths containing non-ASCII characters.
- Execution from a working directory outside the installation directory.
- Installation on a non-system drive where supported.
- Configuration loading and overrides.
- Missing and invalid configuration values.
- Backup creation.
- Backup integrity validation.
- Backup and restore round-trip behavior.
- Restore failure handling.
- Secret-store portability limitations.
- Documentation reference validation.

Tests must not modify or destroy the developer's actual Lantern installation.

Use isolated temporary directories and dedicated test instances.

Do not weaken existing assertions or disable failing tests merely to obtain a successful release build.

## 12. Documentation Updates

Update the English and Japanese versions of all affected documentation, including:

- Quick Start.
- Installation guide.
- Configuration reference.
- Administration guide.
- Backup and restore guide.
- Upgrade guide.
- Troubleshooting guide.
- Release installation instructions.
- Documentation navigation.

Every operational command must specify the expected working directory or be independent of it.

Clearly distinguish instructions for:

- Release package users.
- Source repository developers.
- Windows administrators.
- Linux administrators.

Ensure that the documented procedures can be followed without consulting implementation source code.

## 13. Non-Goals

This task must not:

- Redesign the entire configuration architecture without demonstrated necessity.
- Introduce unrelated search features.
- Change search ranking behavior.
- Introduce mandatory container dependencies.
- Introduce a requirement to clone the source repository.
- Change existing configuration keys without backward compatibility or a documented migration path.
- Introduce insecure secret management.
- Reintroduce a mandatory system-drive installation layout.

## 14. Acceptance Criteria

This task is complete when:

- Every release-oriented operational script referenced by the documentation exists in the applicable release package.
- `Backup-Lantern.ps1` is included and functional if it remains part of the documented Windows backup procedure.
- Backup and restore procedures have been tested using isolated Lantern instances.
- The complete application-specific configuration reference is available in English and Japanese.
- Documented configuration keys and defaults match the implementation.
- Configuration examples have been validated.
- Windows and Linux release packages pass completeness validation.
- Release validation runs against the final generated archives.
- GitHub Actions prevents publication of incomplete release packages.
- Existing functionality and automated tests continue to pass.
- Users can install, configure, operate, back up, and restore Lantern without access to the source repository.

## 15. Deliverables

Provide:

1. Updated operational scripts.
2. Updated release packaging implementation.
3. Updated GitHub Actions workflows.
4. English and Japanese configuration references.
5. Updated administration and operational documentation.
6. Configuration inventory or schema validation tooling.
7. Release package validation tooling.
8. Automated tests.
9. A completion report.

The completion report must include:

- Discovered inconsistencies.
- Root causes.
- Implemented fixes.
- Files added, modified, and removed.
- Complete supported configuration inventory.
- Platform-specific packaging differences.
- Final archive directory trees.
- Test results.
- Backup and restore verification results.
- Remaining limitations.
- Backward compatibility considerations.

Do not report this task as complete solely because the application builds successfully. Completion requires verification of the actual distributable release artifacts.
