# Release package and configuration verification

## Findings and fixes

| Classification | Finding | Fix |
| --- | --- | --- |
| Implemented but omitted | Both launchers referred to legacy migration scripts, but neither archive carried its migration script. The Windows script also declared the explicit `-Confirm` switch while inheriting the same PowerShell parameter. The builders omitted both configuration references. | The builders now stage static content from one package manifest, with executable permissions for the Linux scripts. Windows migration uses the explicit confirmation switch, and the extracted-package test checks both preview and copy. |
| Unimplemented reference | The Windows guide pointed to a service installer and a backup script that did not exist. | Documented Windows Service Manager registration and added the promised backup and restore commands. |
| Obsolete command or path | Portable Windows administrator recovery checked only the old ProgramData database path. The old backup guide and diagnostics used obsolete database and index paths. | The Windows helper now routes portable resets through the built-in command. The operational guides use effective storage paths and the bundled index name. |
| Undocumented settings | The English reference omitted search task and other options. The Japanese reference covered a smaller subset. | Both references now cover the same 151 settings, plus deployment bootstrap, environment, framework configuration and command-line behavior. |
| Bound settings without runtime effect | Some crawler, embedding and MCP option properties are bound but unused, or displayed without enforcement. | The reference identifies reserved and display-only settings. It documents where the upstream MCP credential and external Meilisearch role bootstrap apply. |
| Incorrect defaults | The docs conflated code defaults with the release template and showed environment variables taking precedence over the installation file. | The references describe the packaged defaults, source behavior, provider order and generated paths. Automated tests compare both tables with the actual template and options classes. |
| Platform behavior | Recovery instructions did not explain DPAPI, file permissions or the separation between the installation and storage paths. | The guides describe account and platform requirements. The recovery command verifies protected Windows secrets and restores Linux files with owner-only access. |
| Distribution notices | Archives carried Lantern and Meilisearch licenses but omitted notices supplied by published .NET runtime packages and other dependencies. | The stager inventories the published dependency graph and collects the license and notice files supplied by the restored packages. |

The old package verifier checked a platform-specific subset of required files.
It now checks the shared content contract, script paths and casing in packaged documentation,
release metadata, component checksums, licenses, executable permissions and equality with the
qualified checkout. The release workflow runs Windows and Linux recovery and Production smoke
tests after extraction and before upload. The draft job still validates both archives and their
checksum sidecars.

## Configuration inventory

The full inventory is in [English](../configuration.md#settings) and
[Japanese](../configuration.ja.md#設定項目). Each table includes keys, types, defaults,
purpose, valid values, units and examples. Shared platform, restart and sensitivity rules
are above the tables. Both references cover eight complete configuration fragments.
The inventory check reflects writable properties of registered option types and binds the
packaged template and examples. Direct keys and framework sections receive explicit treatment.
A static JSON Schema would miss deployment-dependent values and precedence, and could reject
framework settings outside Lantern's options classes.

The existing working-tree change to `Mcp:AllowedIndexes` was retained. A fresh package
contains `["lantern-documents"]` in its template. The option's fallback remains an empty list.

## Final archive layouts

These trees summarize the application and dependency leaves. All paths are relative to
the archive root. The local builds and checksum sidecars are in
`artifacts/docs-release-delivery/`. The Windows ZIP has 678 entries and the Linux
tarball has 722. The corresponding `.contents.txt` files list every archive path.

| Archive | SHA-256 |
| --- | --- |
| `Lantern-1.0.5-win-x64.zip` | `cc90e787e30ce9596823f483e40d866dd7f9d5c2002a28309618afdd55c0cfec` |
| `Lantern-1.0.5-linux-x64.tar.gz` | `4fafe6817bed2e1815d7f8767a3e2d1e9c65d4b9530a9f7ade78f3c309f3ad52` |

```text
Common to both archives
├── app/
│   ├── Lantern.Web.dll, Lantern.Web.deps.json, Lantern.Web.runtimeconfig.json
│   ├── self-contained .NET, managed dependencies and native libraries
│   └── wwwroot/
├── bin/meilisearch/LICENSE
├── config/appsettings.example.json
├── docs/
│   ├── README.md, INSTALL.md, deployment.ja.md
│   ├── configuration.md, configuration.ja.md
│   ├── administration.md, operations.md
│   ├── backup-recovery.md, backup-recovery.ja.md
│   ├── dependencies.md, security.md
│   └── document preview, matching passages and source location references
├── licenses/
│   ├── THIRD-PARTY.md
│   └── upstream package license and notice directories
├── LICENSE
├── VERSION
└── manifest.json

Windows x64 ZIP additions
├── app/Lantern.Web.exe and Windows native DLLs
├── bin/meilisearch/meilisearch.exe
├── start-lantern.ps1
├── reset-admin.ps1
├── Migrate-Lantern.ps1
└── scripts/
    ├── Backup-Lantern.ps1
    └── Restore-Lantern.ps1

Linux x64 tar.gz additions
├── app/Lantern.Web and Linux native libraries, including SONAME files
├── bin/meilisearch/meilisearch
├── start-lantern.sh
└── migrate-lantern.sh
```

Linux stores executable bits in the tar archive. Backup, restore and administrator recovery
on Linux use the packaged executable directly. Windows includes PowerShell wrappers. Both
verified packages use bundled Meilisearch 1.57.0 and omit the optional embedding model.
Live configuration, data, secret files and development state are generated outside the
release archives.

## Verification

| Check | Result |
| --- | --- |
| Generated 1.0.5 archives | Windows x64 ZIP and Linux x64 tarball built, passed archive validation and matched the working-tree configuration and documentation. |
| Recovery and migration smoke | Both packages passed after clean extraction. Legacy migration dry-runs left their destinations untouched, and confirmed copies preserved their original databases. |
| Production smoke | Both packages passed launch, restart, login, crawling, keyword search and managed search failure checks. Linux also passed direct TLS and TLS proxy tests. |
| Windows unit and component suite | 1,453 passed, five platform-specific tests skipped. The normal Windows user context was needed for DPAPI and localhost tests. |
| Configuration tests | 29 passed, including inventory coverage, defaults, examples and invalid values. |
| Python tests | 34 passed, including missing release scripts, casing, path, platform, license and archive checks. |
| Formatting and whitespace | Changed C# files passed `dotnet format --verify-no-changes`. `git diff --check` passed. |

Recovery tests exercised archive creation on a stopped source instance with a real SQLite
database and bundled Meilisearch. They used installation and external storage paths with
spaces and Japanese characters, invoked commands from outside the installation and used
a non-system drive on Windows. The recovered server accepted the existing administrator
password and found a document crawled before backup. Negative checks cover an active server,
invalid ZIP, unsafe paths, a damaged payload, an incompatible format and a destination
with existing configuration. Windows exercises an unreadable DPAPI key. Linux checks
owner-only permissions on the archive, restored key and secret directory.

## Compatibility and limits

- The launchers and existing installation layout are retained. Updates keep existing
  `config/appsettings.json`, `config/deployment.json` and configured data paths.
- Portable Windows administrator recovery honors the actual portable configuration.
  The legacy script path remains available for existing installations.
- Backup requires a cold, managed search instance. Coordinate a snapshot or dump with
  the administrator for external Meilisearch. Archive restore targets a fresh installation
  of the same version and operating system, with the bundled search engine.
- Windows recovery requires the original account and machine for DPAPI. Linux can restore
  under the destination service identity. Cross-platform recovery requires setting up fresh
  credentials and rebuilding from the original sources.
- The archive omits TLS certificates, models, environment overrides, externally managed
  secrets and crawler source files. Preserve those separately and review the recovered
  configuration before starting. Release smoke uses the keyword-only distribution.
- Local verification builds use the working tree and were not published. The GitHub release
  workflow will run on a release tag.

## Files

- Added `docs/README.md`, `docs/backup-recovery.ja.md`, and this report.
- Added `scripts/Backup-Lantern.ps1`, `scripts/Restore-Lantern.ps1`,
  `scripts/release-package.json`, `scripts/stage_release.py`, `scripts/smoke_backup.py`,
  `src/Lantern.Web/Setup/OfflineBackup.cs` and the configuration reference tests.
- Modified `README.md`, both configuration and source-location model references, `docs/INSTALL.md`,
  `docs/administration.md`, `docs/deployment.ja.md`, `docs/operations.md`,
  `docs/backup-recovery.md`, `docs/dependencies.md`, `docs/development.md` and both release guides.
- Modified both release builders, `scripts/validate_release.py`, its tests,
  `.github/workflows/release.yml`, both legacy migration scripts, `reset-admin.ps1`,
  `Program.cs`, `AdministrationSetup.cs`, `AppSettingsExampleTests.cs` and the
  integration test project.
- Removed no repository files.
