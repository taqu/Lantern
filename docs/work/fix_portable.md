\# Lantern Deployment-1 — Portable Deployment and Storage Layout



\## 1. Objective



Redesign Lantern's deployment and persistent storage architecture to use the extracted installation directory as the default deployment root.



Lantern must no longer require `%ProgramData%\\Lantern` as its default storage location on Windows.



Many development workstations use a relatively small SSD for the operating system and development tools, while larger secondary SSDs are used for documents, source code, applications, and other substantial datasets.



Lantern may consume significant storage capacity because it maintains:



\- Meilisearch indexes.

\- Document chunks.

\- Embedding vectors.

\- Application databases.

\- Extracted document content.

\- Embedding models.

\- Application logs.

\- Temporary extraction files.

\- Backups.



Users must be able to control the default location of these files simply by choosing where to extract Lantern.



Windows and Linux must use a consistent portable deployment architecture wherever practical.



The intended product experience is:



\*\*Extract anywhere. Initialize once. Search locally.\*\*



Preserve Lantern's lightweight, local, offline-capable, and on-premises architecture.



\## 2. Background



Lantern currently uses platform-specific storage locations, including `%ProgramData%\\Lantern` on Windows.



This deployment approach has several disadvantages:



\- Large indexes may consume operating system drive capacity.

\- Users cannot easily control storage placement by selecting an installation directory.

\- Application files and persistent data may be distributed across several unrelated directories.

\- Backup and migration procedures become less intuitive.

\- Multiple independent Lantern installations may interfere with each other.

\- Development and Production path resolution may behave differently.

\- Windows and Linux deployment procedures may become unnecessarily inconsistent.



Deployment-1 must establish a unified and explicitly configurable deployment architecture.



Do not solve this problem by requiring users to configure additional environment variables or manually modify application source code.



\## 3. Design Principles



The implementation must follow these principles:



\- Portable deployment is the default.

\- The installation directory determines the default storage location.

\- Current working directory must not determine persistent storage paths.

\- Windows and Linux must follow consistent deployment conventions.

\- Environment variables must remain optional.

\- Individual storage directories may be configured independently.

\- Existing installations must remain compatible.

\- Existing indexed documents and embeddings must be preserved.

\- Persistent data must not be overwritten during upgrades.

\- Secret storage security must not be weakened.

\- Ordinary operation must not require administrator privileges.

\- Multiple independent Lantern installations must be supported.

\- Path resolution must be centralized.

\- All components must use the same effective deployment configuration.

\- Migration must be explicit, recoverable, and non-destructive.

\- No mandatory full-corpus recrawling or re-embedding is permitted.



Portable deployment does not imply that encrypted credentials are automatically transferable between operating systems, machines, or user accounts.



\## 4. Implementation Stages



Complete Deployment-1 through independently reviewable stages.



| Stage | Purpose |

|---|---|

| Deployment-1.1 | Existing architecture investigation |

| Deployment-1.2 | Unified path resolution |

| Deployment-1.3 | Portable storage layout |

| Deployment-1.4 | Configurable storage locations |

| Deployment-1.5 | Secret storage compatibility |

| Deployment-1.6 | Legacy installation migration |

| Deployment-1.7 | Lifecycle script integration |

| Deployment-1.8 | Safe upgrades and backups |

| Deployment-1.9 | Testing and Production release verification |

| Deployment-1.10 | Documentation |



Reuse existing components and deployment infrastructure wherever appropriate.



Avoid unrelated architectural refactoring.



\---



\# Deployment-1.1 — Existing Architecture Investigation



\## 5. Inspect the Existing Implementation



Before making changes, inspect:



\- Application startup and bootstrap logic.

\- ASP.NET Core configuration loading.

\- Existing path resolution utilities.

\- Existing platform-specific path handling.

\- Development configuration.

\- Production configuration.

\- Meilisearch configuration.

\- Meilisearch process startup.

\- Meilisearch database location.

\- Meilisearch snapshot and dump configuration.

\- LlamaPure embedding server startup.

\- Embedding model configuration.

\- Lantern application database configuration.

\- EF Core and database migration configuration.

\- Secret storage implementation.

\- Windows DPAPI integration.

\- Linux secret file permissions.

\- ASP.NET Core Data Protection key persistence.

\- Administrator credential initialization.

\- Authentication cookie configuration.

\- Logging configuration.

\- Temporary file creation.

\- Document extraction services.

\- Crawler scheduling.

\- Existing backup and recovery mechanisms.

\- Native MCP integration.

\- Desktop Helper configuration.

\- Initialization scripts.

\- Startup scripts.

\- Shutdown scripts.

\- Existing installation procedures.

\- GitHub Actions workflows.

\- Release packaging scripts.

\- Production smoke tests.

\- English and Japanese documentation.



Search for hardcoded references to:



```text

ProgramData

CommonApplicationData

LocalApplicationData

ApplicationData

HOME

XDG\_DATA\_HOME

XDG\_CONFIG\_HOME

/var/lib

/etc

/tmp

Path.GetTempPath()

Directory.GetCurrentDirectory()

Environment.CurrentDirectory

AppContext.BaseDirectory

```



Determine which references are associated with Lantern Server and which belong to legitimate operating system or client-side configuration.



Do not remove every platform-specific directory reference indiscriminately.



\## 6. Inventory Existing Storage Locations



Produce a storage inventory before implementation.



The inventory must include:



| Component | Current Path | Path Resolution Mechanism | Persistent | Migration Required |

|---|---|---|---|---|

| Lantern configuration | Actual path | Actual mechanism | Yes | Result |

| Secret storage | Actual path | Actual mechanism | Yes | Result |

| Meilisearch database | Actual path | Actual mechanism | Yes | Result |

| Lantern database | Actual path | Actual mechanism | Yes | Result |

| Data Protection keys | Actual path | Actual mechanism | Yes | Result |

| Embedding models | Actual path | Actual mechanism | Yes | Result |

| Logs | Actual path | Actual mechanism | Operational | Result |

| Temporary files | Actual path | Actual mechanism | No | Result |

| Backups | Actual path | Actual mechanism | Yes | Result |

| Runtime process state | Actual path | Actual mechanism | No | Result |



Identify all direct and indirect dependencies on platform-specific storage paths.



Do not assume that changing the main application's configuration automatically relocates child-process databases, model caches, logs, or temporary files.



\## 7. Identify Existing Installation Types



Distinguish between:



\- Fresh Windows installation.

\- Existing Windows ProgramData installation.

\- Fresh Linux installation.

\- Existing Linux installation.

\- Development environment.

\- Published Production package.

\- Manually configured storage layout.

\- Service-account deployment.

\- Multiple independent Lantern instances.



Document existing compatibility requirements.



Do not treat every existing ProgramData directory as belonging to the currently selected Lantern installation.



\---



\# Deployment-1.2 — Unified Path Resolution



\## 8. Define Deployment Root Terminology



Introduce explicit terminology for deployment paths.



\### Installation Root



The directory containing the extracted Lantern distribution.



Examples:



```text

D:\\Applications\\Lantern

```



```text

/home/user/lantern

```



The installation root contains application binaries, lifecycle scripts, documentation, and default configuration templates.



\### Storage Root



The base directory used for persistent data and operational files.



By default, the storage root must equal the installation root.



An administrator may explicitly select another storage root.



\### Bootstrap Configuration



A small deployment configuration used to resolve storage locations before loading the ordinary application configuration.



\### Effective Storage Paths



The fully resolved absolute paths used by Lantern and its child processes.



All components must consume the same effective storage paths.



\## 9. Deployment Modes



Support the following deployment modes.



| Mode | Description |

|---|---|

| Portable | Default; storage is located beneath the installation root |

| Custom | Storage root or individual storage paths are explicitly configured |

| Legacy | Existing platform-specific layout retained for compatibility |

| System-wide | Optional explicitly configured operating system-level installation |



Portable deployment must be the default for fresh installations.



Legacy mode must exist only where necessary for backward compatibility.



Do not require users to choose a deployment mode during ordinary fresh initialization when the default portable layout is sufficient.



Do not introduce separate code paths for each mode if they can be represented through the same effective path configuration.



\## 10. Installation Root Resolution



Resolve the installation root deterministically.



Do not use the current working directory as the default installation root.



For Windows PowerShell lifecycle scripts, use the actual script location where appropriate.



Example:



```powershell

$LanternRoot = $PSScriptRoot

```



For Linux lifecycle scripts, resolve the actual script installation location using an appropriate and tested mechanism.



Handle symbolic-link invocation according to a documented policy.



For the .NET application, evaluate:



```csharp

AppContext.BaseDirectory

```



However, the executable may reside in a `bin` subdirectory.



Do not assume that the executable directory and installation root are identical.



Use an explicit installation-root argument or a validated package-layout convention when necessary.



Direct executable startup must either resolve the correct deployment root or fail with actionable guidance.



It must not silently create data in the current working directory.



\## 11. Storage Root Resolution Precedence



Use a predictable configuration precedence.



Recommended precedence:



1\. Explicit command-line override.

2\. Optional deployment environment variable.

3\. Bootstrap deployment configuration.

4\. Installation root as the portable default.



Illustrative command-line options:



```text

\--installation-root D:\\Applications\\Lantern

\--storage-root E:\\LanternStorage

```



Illustrative optional environment variable:



```text

LANTERN\_STORAGE\_ROOT

```



The names are illustrative.



Reuse established Lantern naming conventions where appropriate.



Do not require environment variables for ordinary operation.



Do not require machine-wide environment variable modifications.



Never store secret values in deployment environment variables solely to communicate storage locations.



\## 12. Bootstrap Configuration



Use a deterministic bootstrap configuration location.



Suggested location:



```text

<InstallationRoot>/config/deployment.json

```



The bootstrap configuration must be discoverable before resolving the configurable application configuration directory.



Avoid circular resolution dependencies.



For example, the location of `deployment.json` must not depend on a path setting that can only be obtained by reading `deployment.json`.



If a custom application configuration directory is supported, distinguish:



\- Fixed bootstrap configuration.

\- Configurable application configuration directory.



Document this distinction clearly.



Do not introduce multiple conflicting deployment configuration files.



\## 13. Relative Path Semantics



Define relative path resolution explicitly.



Recommended policy:



\- The configured storage root is resolved relative to the installation root.

\- Individual storage paths are resolved relative to the effective storage root.

\- Absolute paths remain absolute.

\- The fixed bootstrap configuration remains under the installation root unless an explicit bootstrap override is provided.

\- Application source document paths retain their existing semantics.



Do not resolve persistent storage paths relative to whichever directory happens to be the process working directory.



Do not automatically reinterpret indexed source file paths as deployment-relative paths.



For example, an existing crawler source such as:



```text

D:\\MyDocuments\\reference\\CEDEC

```



must remain associated with the original source directory when Lantern itself is relocated.



\## 14. Centralized Path Resolution Service



Introduce or extend a common deployment path resolver.



Suggested names:



```text

DeploymentPathResolver

DeploymentOptions

ResolvedDeploymentPaths

```



An illustrative model is:



```csharp

public sealed record ResolvedDeploymentPaths(

&#x20;   string InstallationRoot,

&#x20;   string StorageRoot,

&#x20;   string BootstrapConfigurationFile,

&#x20;   string ConfigurationDirectory,

&#x20;   string SecretsDirectory,

&#x20;   string DataProtectionDirectory,

&#x20;   string LanternDataDirectory,

&#x20;   string MeilisearchDataDirectory,

&#x20;   string ModelsDirectory,

&#x20;   string LogsDirectory,

&#x20;   string TemporaryDirectory,

&#x20;   string BackupsDirectory,

&#x20;   string RuntimeDirectory

);

```



Adapt this model to actual repository conventions.



Requirements:



\- Resolve paths once during startup.

\- Produce normalized absolute paths.

\- Validate required directories.

\- Preserve explicit administrator overrides.

\- Provide effective paths to application services.

\- Provide effective paths to child-process launchers.

\- Avoid scattered path construction logic.

\- Avoid duplicated platform-specific defaults.



Do not introduce a new dependency injection architecture solely for path resolution.



\## 15. Path Resolution Between Scripts and Application



Ensure lifecycle scripts and the application use identical path resolution rules.



Preferred approaches include:



\- A shared bootstrap configuration schema.

\- A reusable deployment utility.

\- An application command that reports effective deployment paths.

\- Another existing common configuration mechanism.



An illustrative diagnostic command is:



```text

Lantern --print-deployment-paths

```



Potential output:



```json

{

&#x20; "installationRoot": "D:/Applications/Lantern",

&#x20; "storageRoot": "D:/Applications/Lantern",

&#x20; "configurationDirectory": "D:/Applications/Lantern/config",

&#x20; "secretsDirectory": "D:/Applications/Lantern/secrets",

&#x20; "meilisearchDataDirectory": "D:/Applications/Lantern/data/meilisearch"

}

```



Do not include secret contents in diagnostic output.



If scripts must perform initial path resolution before the application becomes available, verify that their behavior remains consistent with the application resolver.



Add shared configuration fixtures covering both Windows and Linux.



\## 16. Path Validation



Validate all effective storage paths before starting services.



Handle:



\- Windows drive-letter paths.

\- Linux absolute paths.

\- Relative paths.

\- Spaces.

\- Japanese filenames and directory names.

\- Unicode paths.

\- Trailing separators.

\- Platform-specific case sensitivity.

\- Long paths where supported.

\- Symbolic links.

\- Windows junctions.

\- Windows reparse points.

\- Read-only directories.

\- Missing parent directories.

\- Invalid path components.

\- Unsupported filesystem types.



Reject dangerous or ambiguous layouts.



Examples include:



\- Persistent data overlapping directories replaced during upgrades.

\- Temporary directories containing persistent databases.

\- Backup destinations recursively containing their own backup sources.

\- Secret directories exposed through web static-file serving.

\- Storage directories shared unintentionally by multiple running instances.



Explicit absolute storage paths outside the installation root are permitted.



Do not incorrectly reject intentional external SSD configurations merely because they are outside the installation root.



\---



\# Deployment-1.3 — Portable Storage Layout



\## 17. Default Directory Structure



Use the following portable layout as the initial design.



```text

Lantern/

&#x20;   bin/

&#x20;       Lantern executable and dependencies

&#x20;       Meilisearch executable

&#x20;       LlamaPure executable



&#x20;   config/

&#x20;       deployment.json

&#x20;       Application configuration



&#x20;   secrets/

&#x20;       Protected credentials

&#x20;       API key storage

&#x20;       Data Protection keys



&#x20;   data/

&#x20;       lantern/

&#x20;           Lantern application database



&#x20;       meilisearch/

&#x20;           Meilisearch database



&#x20;   models/

&#x20;       Embedding models



&#x20;   logs/

&#x20;       Lantern logs

&#x20;       Meilisearch logs

&#x20;       Embedding server logs



&#x20;   temp/

&#x20;       Temporary extraction files

&#x20;       Temporary operational files



&#x20;   runtime/

&#x20;       Process state

&#x20;       Instance locks



&#x20;   backups/

&#x20;       Database snapshots

&#x20;       Application backups



&#x20;   docs/

&#x20;       Documentation



&#x20;   Initialize-Lantern.ps1

&#x20;   Start-Lantern.ps1

&#x20;   Stop-Lantern.ps1



&#x20;   README.md

```



The exact executable locations and directory names are illustrative.



Adapt the layout to the current release package structure.



Do not unnecessarily relocate existing immutable package assets if the current locations are suitable.



\## 18. Windows Portable Deployment



A fresh Windows installation extracted to:



```text

D:\\Applications\\Lantern

```



must use the following effective default paths:



```text

D:\\Applications\\Lantern\\config

D:\\Applications\\Lantern\\secrets

D:\\Applications\\Lantern\\data\\lantern

D:\\Applications\\Lantern\\data\\meilisearch

D:\\Applications\\Lantern\\models

D:\\Applications\\Lantern\\logs

D:\\Applications\\Lantern\\temp

D:\\Applications\\Lantern\\runtime

D:\\Applications\\Lantern\\backups

```



Requirements:



\- Do not create `%ProgramData%\\Lantern` during fresh portable initialization.

\- Do not store Lantern-managed databases on the operating system drive by default when the installation root is on another drive.

\- Do not require administrative privileges.

\- Do not require machine-wide installation.

\- Do not require system environment variable changes.

\- Do not require registry changes for ordinary server deployment.



Operating system-managed process caches, security infrastructure, or unavoidable runtime temporary files may still use operating system locations.



Identify and document such exceptions.



Do not claim that the application performs absolutely no writes to the operating system drive unless this has been verified.



\## 19. Linux Portable Deployment



A fresh Linux installation extracted to:



```text

/home/user/lantern

```



must use the same logical directory structure.



Requirements:



\- Do not require `/var/lib/lantern`.

\- Do not require `/etc/lantern`.

\- Do not require system-wide installation.

\- Do not require root privileges.

\- Do not require mandatory XDG application storage for Lantern Server data.

\- Preserve appropriate Unix filesystem permissions.

\- Preserve executable permissions.

\- Support existing local mounted storage.



System-wide deployments may explicitly configure conventional Linux storage locations.



Such locations must not become the portable defaults.



\## 20. Persistent and Replaceable Files



Classify deployment files explicitly.



| Directory | Classification | Upgrade Behavior |

|---|---|---|

| bin | Replaceable release assets | Replace safely |

| docs | Replaceable release assets | Replace safely |

| config | Persistent user configuration | Preserve |

| secrets | Persistent sensitive data | Preserve |

| data | Persistent application data | Preserve |

| models | Persistent model assets | Preserve by default |

| logs | Operational data | Preserve by default |

| temp | Temporary data | Clean only when safe |

| runtime | Runtime state | Reconcile during startup |

| backups | Persistent recovery data | Preserve |



Do not treat all files beneath the installation root as disposable release assets.



Do not recursively delete the installation root during an update or uninstall operation.



\## 21. Package Configuration Templates



Separate release-provided configuration templates from active user configuration.



Potential layout:



```text

config-templates/

&#x20;   deployment.example.json

&#x20;   appsettings.example.json

```



Alternatively, use another existing package convention that clearly distinguishes templates from mutable configuration.



Initialization may create active configuration files from templates when they do not exist.



Requirements:



\- Never overwrite existing active configuration without explicit approval.

\- Preserve administrator overrides.

\- Introduce new configuration defaults through compatible mechanisms.

\- Preserve existing secret references.

\- Do not ship live credentials in release archives.



\---



\# Deployment-1.4 — Configurable Storage Locations



\## 22. Deployment Configuration Schema



Introduce a minimal deployment configuration model.



Illustrative `config/deployment.json`:



```json

{

&#x20; "SchemaVersion": 1,

&#x20; "Deployment": {

&#x20;   "Mode": "Portable",

&#x20;   "StorageRoot": ".",

&#x20;   "Paths": {

&#x20;     "Configuration": "config",

&#x20;     "Secrets": "secrets",

&#x20;     "DataProtection": "secrets/data-protection",

&#x20;     "LanternDatabase": "data/lantern",

&#x20;     "Meilisearch": "data/meilisearch",

&#x20;     "Models": "models",

&#x20;     "Logs": "logs",

&#x20;     "Temp": "temp",

&#x20;     "Runtime": "runtime",

&#x20;     "Backups": "backups"

&#x20;   }

&#x20; }

}

```



The schema and property names are illustrative.



Reuse existing application configuration conventions where appropriate.



Requirements:



\- Validate configuration schema versions.

\- Validate all path values.

\- Preserve explicit overrides.

\- Support relative and absolute paths.

\- Reject malformed configuration.

\- Do not silently fall back to ProgramData when configuration is invalid.

\- Do not store credentials in deployment configuration.



\## 23. External Storage Configuration



Support independent storage locations.



For example:



```json

{

&#x20; "SchemaVersion": 1,

&#x20; "Deployment": {

&#x20;   "Mode": "Custom",

&#x20;   "StorageRoot": ".",

&#x20;   "Paths": {

&#x20;     "Configuration": "config",

&#x20;     "Secrets": "secrets",

&#x20;     "DataProtection": "secrets/data-protection",

&#x20;     "LanternDatabase": "data/lantern",

&#x20;     "Meilisearch": "E:/LanternIndex",

&#x20;     "Models": "F:/AI/EmbeddingModels",

&#x20;     "Logs": "logs",

&#x20;     "Temp": "E:/LanternTemp",

&#x20;     "Runtime": "runtime",

&#x20;     "Backups": "G:/LanternBackups"

&#x20;   }

&#x20; }

}

```



In this example:



\- Lantern binaries remain in the extracted installation directory.

\- Meilisearch uses a dedicated SSD.

\- Embedding models are stored separately.

\- Temporary extraction data uses another explicitly configured directory.

\- Backups use a separate storage device.



Do not require all storage directories to reside on the same filesystem.



\## 24. Storage Root Override



Support relocating all ordinary storage directories together.



Example:



```json

{

&#x20; "Deployment": {

&#x20;   "Mode": "Custom",

&#x20;   "StorageRoot": "E:/LanternStorage"

&#x20; }

}

```



With default individual paths, this should resolve to locations such as:



```text

E:/LanternStorage/config

E:/LanternStorage/secrets

E:/LanternStorage/data/lantern

E:/LanternStorage/data/meilisearch

E:/LanternStorage/models

E:/LanternStorage/logs

```



The bootstrap configuration remains discoverable from the installation root.



Document whether particular immutable model assets or application configuration files have additional lookup rules.



Do not introduce undocumented fallback directories.



\## 25. Meilisearch Storage Configuration



Ensure Meilisearch explicitly uses the resolved database directory.



Inspect the actual bundled Meilisearch version and existing startup arguments.



Configure applicable paths for:



\- Database storage.

\- Snapshot storage.

\- Dump storage.

\- Temporary storage where supported.

\- Process logs.

\- Configuration files.



Do not rely on Meilisearch's default working-directory-relative database location.



Do not allow Meilisearch to create an unexpected default database directory because a configured path was omitted.



Preserve:



\- Existing index identities.

\- Existing primary keys.

\- Existing document identifiers.

\- Existing vectors.

\- Existing embedder configuration.

\- Existing search settings.

\- Existing API keys.



Do not create a new empty Meilisearch database when the expected migrated database is missing or inaccessible.



Report the failure instead.



\## 26. Lantern Application Database Configuration



Configure the Lantern application database using the resolved application data directory.



If the existing database uses SQLite or another embedded database:



\- Resolve the database filename explicitly.

\- Preserve existing connection-string options.

\- Preserve existing database migrations.

\- Preserve transaction and journaling behavior.

\- Preserve existing application state.

\- Ensure auxiliary database files remain in the expected location.



For SQLite, account for WAL and shared-memory files where applicable.



Do not copy an active database file independently of its consistency requirements.



Do not create an empty replacement database silently when an existing deployment database cannot be opened.



Distinguish fresh initialization from startup of an initialized deployment.



\## 27. Embedding Model Storage



Resolve embedding model paths through the deployment configuration.



Preserve the existing LlamaPure embedding server integration and configured model.



The expected current model may include:



```text

granite-embedding-97M-multilingual-r2.gguf

```



Verify the actual configured model rather than hardcoding this filename throughout the application.



Requirements:



\- Support models beneath the portable installation root.

\- Support explicitly configured external model directories.

\- Support read-only shared model directories where compatible.

\- Preserve existing model configuration.

\- Avoid unnecessary model copying.

\- Avoid unnecessary model downloads.

\- Do not automatically replace a configured model during migration.

\- Do not change embedding dimensions, pooling, or normalization settings.



If a configured model is unavailable, report its effective path clearly.



Do not download a replacement model without an explicit existing download policy.



\## 28. Temporary Storage



Use the resolved temporary directory for Lantern-managed temporary files where practical.



Inspect:



\- Document extraction.

\- PDF processing.

\- Office document extraction.

\- OpenDocument extraction.

\- Temporary archives.

\- Crawler downloads.

\- Migration staging.

\- Backup staging.

\- Child-process temporary files.



Where supported, configure child-process temporary directories without modifying machine-wide environment settings.



Process-local environment settings may be used when required by an existing dependency.



Do not globally redefine Windows TEMP or TMP variables.



Do not globally redefine Linux temporary directories.



Account for third-party libraries that cannot be redirected safely.



Document unavoidable exceptions.



\## 29. Logging Configuration



Store Lantern-managed logs beneath the resolved log directory.



Potential organization:



```text

logs/

&#x20;   lantern/

&#x20;   meilisearch/

&#x20;   embedding/

&#x20;   deployment/

```



Preserve existing:



\- Log levels.

\- Structured logging.

\- Rotation policy.

\- Retention policy.

\- Error reporting.



Avoid unbounded log growth.



Do not log secret values, authentication credentials, or sensitive document content during deployment diagnostics.



If the configured log directory is unavailable, use a controlled startup error or a documented safe diagnostic fallback.



Do not silently redirect persistent logs to ProgramData.



\## 30. Storage Health and Diagnostics



Extend existing System Status or administrative diagnostics where appropriate.



Display:



\- Installation root.

\- Effective storage root.

\- Deployment mode.

\- Meilisearch database directory.

\- Lantern database directory.

\- Embedding model directory.

\- Log directory.

\- Temporary directory.

\- Backup directory.

\- Available storage capacity.

\- Storage accessibility.



Calculate directory sizes only on demand or using an appropriately bounded mechanism.



Do not recursively scan a large Meilisearch database during every status page request.



Restrict sensitive deployment path information to authorized administrators.



Do not expose absolute server paths through anonymous public status endpoints.



\## 31. Disk Capacity Handling



Validate storage availability before expensive operations.



Relevant operations include:



\- Initial database creation.

\- Legacy migration.

\- Backup creation.

\- Snapshot creation.

\- Index settings migrations.

\- Release upgrades.



Where practical, estimate required storage capacity and report insufficient free space before proceeding.



Do not assume that the installation filesystem and the configured Meilisearch filesystem are the same device.



Do not use a fixed universal disk-space requirement without justification.



Database growth, indexing overhead, and migration staging requirements may vary significantly.



\---



\# Deployment-1.5 — Secret Storage Compatibility



\## 32. Preserve Existing Secret Security



Moving Lantern data beneath the installation root must not weaken existing security.



Preserve the established secret storage mechanisms.



Potential protected data includes:



\- Meilisearch master key.

\- Meilisearch administrative key.

\- Search API keys.

\- MCP-related credentials.

\- Administrator authentication secrets.

\- Crawler credentials.

\- Other application secrets.

\- ASP.NET Core Data Protection keys.



Do not introduce plaintext Windows secret storage as a portability workaround.



Do not place secret values in ordinary application settings.



Do not expose secret files through static-file middleware.



\## 33. Windows DPAPI Compatibility



Preserve existing Windows DPAPI protection.



Inspect the actual protection scope:



\- CurrentUser.

\- LocalMachine.

\- Other existing protection mechanisms.



Do not silently change DPAPI scope.



Moving protected files to another directory on the same machine may be supported when the original protection context remains valid.



However, moving files to another machine or changing the executing account may make protected data unavailable.



Verify actual behavior.



On decryption failure:



\- Report the affected secret type without exposing its value.

\- Preserve the encrypted source file.

\- Provide actionable recovery guidance.

\- Stop operations requiring the unavailable credential.



Do not automatically regenerate credentials merely because an existing protected secret cannot be decrypted.



\## 34. Linux Secret File Permissions



Preserve the existing Linux protected-file storage mechanism.



For sensitive files, use appropriate owner-only permissions.



Recommended baseline:



```text

Secrets directory: 0700

Secret files:      0600

```



Verify ownership and permissions after:



\- Initialization.

\- Migration.

\- Backup restoration.

\- Upgrade.

\- Explicit storage relocation.



Do not apply broad world-readable permissions to make deployment easier.



Do not require root privileges for ordinary user-owned installations.



If the selected filesystem cannot enforce the required permissions, reject sensitive storage on that filesystem or require an explicitly supported secure alternative.



\## 35. Windows Directory ACLs



Apply appropriate Windows access control to sensitive deployment directories.



Evaluate:



\- Current executing user.

\- Configured service account.

\- Required child-process identities.

\- Existing inherited permissions.

\- Administrator recovery access.



Preserve legitimate access required by Lantern.



Do not make sensitive files readable by all local users.



Do not recursively reset ACLs for unrelated directories.



Do not apply secret-directory ACLs to an entire external drive.



Report insecure inherited permissions where they cannot be corrected safely.



\## 36. ASP.NET Core Data Protection



Inspect and preserve ASP.NET Core Data Protection configuration.



If authentication or antiforgery state depends on persisted key material, store those keys in an explicitly resolved protected directory.



Preserve applicable:



\- Key-ring persistence.

\- Encryption-at-rest configuration.

\- Application discriminator.

\- Existing authentication compatibility.

\- Existing antiforgery behavior.



Do not accidentally invalidate existing protected application data during directory relocation.



If session invalidation is unavoidable, document it explicitly.



Do not disable HTTPS requirements, authentication, or antiforgery protection to work around deployment changes.



Verify Production behavior using the existing configured HTTP and HTTPS security policies.



\## 37. Credential Initialization



Fresh installation may initialize missing credentials according to the existing approved initialization workflow.



An initialized deployment with missing or inaccessible credentials must not be treated automatically as a fresh installation.



Distinguish:



\- Fresh initialization.

\- Existing valid deployment.

\- Incomplete initialization.

\- Missing secret file.

\- Corrupted secret file.

\- DPAPI decryption failure.

\- Incompatible execution identity.

\- Explicit credential recovery.



Never silently replace existing Meilisearch master keys or administrative credentials during ordinary startup.



Preserve existing API key relationships and authentication configuration.



\## 38. Cross-Machine Migration



Distinguish storage relocation from cross-machine migration.



| Scenario | Expected Handling |

|---|---|

| Same machine and same account | Preserve credentials where protection context permits |

| Same machine and different account | Verify protection compatibility |

| Windows to another Windows machine | Explicit credential migration or recovery |

| Windows to Linux | Explicit platform-compatible credential recovery |

| Linux to another Linux machine | Preserve ownership and permissions safely |



Do not claim that copying the complete portable directory guarantees a functional cross-machine migration.



If cross-machine secret export or re-encryption is not currently supported, document the limitation.



Do not introduce insecure plaintext secret exports as a shortcut.



\## 39. Desktop Helper Separation



The Lantern Desktop Helper introduced by UX-8 is a client-side component.



Its locally trusted server profiles, approved root mappings, and user-specific settings should continue to use appropriate per-user operating system configuration locations.



Do not automatically relocate Desktop Helper settings into the Lantern Server installation directory.



Preserve separation between:



\- Server deployment configuration.

\- Server persistent data.

\- Desktop Helper user configuration.

\- Desktop Helper trusted-server configuration.

\- Desktop Helper protocol registration.



Portable Server deployment must not weaken Desktop Helper security boundaries.



\---



\# Deployment-1.6 — Legacy Installation Migration



\## 40. Legacy Installation Detection



Detect existing supported legacy storage layouts.



On Windows, inspect the previous Lantern ProgramData location using existing deployment conventions.



On Linux, inspect only the actual previously supported storage locations.



Do not indiscriminately scan the user's filesystem for Lantern databases.



Legacy detection must not modify source data.



Identify available:



\- Configuration files.

\- Secret files.

\- Application databases.

\- Meilisearch databases.

\- Embedding models.

\- Data Protection keys.

\- Existing deployment identifiers.



Do not assume that finding a legacy directory proves that it belongs to the currently selected installation.



\## 41. Legacy Deployment Selection



If a fresh portable configuration does not exist but legacy data is detected, provide an explicit selection.



Potential options:



```text

Existing Lantern deployment detected.



1\. Continue using the existing storage layout.

2\. Migrate the existing deployment to this installation directory.

3\. Create a separate new Lantern deployment.

4\. Cancel.

```



Creating a separate new deployment must be explicit and must leave legacy data untouched.



Do not automatically migrate the first legacy directory discovered.



Do not automatically create a new empty index when a previous installation is detected.



Do not allow repeated initialization to trigger repeated migration prompts after a deployment has been explicitly configured.



\## 42. Migration Utility



Provide a dedicated controlled migration mechanism.



Suggested Windows script:



```text

Migrate-Lantern.ps1

```



Suggested Linux script:



```text

migrate-lantern.sh

```



Alternatively, provide an application-owned migration command reused by both scripts.



Potential command interface:



```text

Lantern migrate-storage

```



The actual interface must follow repository conventions.



Support:



\- Explicit source selection.

\- Explicit destination selection.

\- Dry-run mode.

\- Preflight validation.

\- Progress reporting.

\- Controlled cancellation where safe.

\- Verification.

\- Recovery guidance.



Do not perform large data migrations automatically during ordinary application startup.



\## 43. Migration Preflight



Before migration, verify:



\- Source deployment identity.

\- Source directory existence.

\- Destination directory suitability.

\- Available storage capacity.

\- Required filesystem capabilities.

\- Source read permissions.

\- Destination write permissions.

\- Secret protection compatibility where practical.

\- Database format compatibility.

\- Existing process state.

\- Conflicting destination files.

\- Source and destination overlap.



Resolve and display the migration plan.



The plan should distinguish:



\- Files copied.

\- Files retained in place.

\- Files regenerated safely.

\- Temporary files excluded.

\- Required configuration changes.

\- Required verification steps.



Do not expose secret contents in migration output.



\## 44. Stop Services Before Migration



Ensure all relevant Lantern processes are stopped before copying active database storage.



Potential processes include:



\- Lantern Web application.

\- Meilisearch.

\- LlamaPure embedding server.

\- Background crawler workers.

\- Scheduled indexing operations.



Use the existing controlled shutdown mechanism.



Verify that the processes have exited.



Do not assume that sending a termination signal guarantees database consistency.



Do not copy a live Meilisearch database directory unless an explicitly supported and verified consistent backup mechanism is being used.



Do not forcibly terminate unrelated processes merely because their executable names match.



\## 45. Migration Data Scope



Preserve all required persistent application state.



Potential migration items include:



\- Application configuration.

\- Secret storage.

\- Data Protection keys.

\- Lantern database.

\- Meilisearch database.

\- Existing embedding vectors.

\- Existing index settings.

\- Existing document metadata.

\- Existing crawler definitions.

\- Existing scheduling state.

\- Administrator accounts.

\- Existing search configuration.

\- Existing MCP configuration.

\- Existing document access policies.

\- Existing embedding model configuration.

\- Existing deployment-specific runtime settings.



Temporary files and obsolete runtime process records should not be copied unnecessarily.



Logs may be retained according to the selected migration policy.



Do not migrate stale process identifiers as though they represent active processes in the destination deployment.



\## 46. Copy-Verify-Activate Strategy



Use a non-destructive migration strategy.



Recommended workflow:



```text

Detect Legacy Deployment

&#x20;       |

&#x20;       v

Explicit User Approval

&#x20;       |

&#x20;       v

Preflight Validation

&#x20;       |

&#x20;       v

Stop Relevant Processes

&#x20;       |

&#x20;       v

Copy Persistent Data

&#x20;       |

&#x20;       v

Verify Destination

&#x20;       |

&#x20;       v

Validate Secrets

&#x20;       |

&#x20;       v

Activate New Deployment Configuration

&#x20;       |

&#x20;       v

Start and Verify Services

&#x20;       |

&#x20;       v

Retain Original Data

```



Requirements:



\- Preserve the source deployment during migration.

\- Use a staging destination where practical.

\- Avoid overwriting unrelated destination files.

\- Verify required files.

\- Verify database compatibility.

\- Verify protected credentials.

\- Activate the new configuration only after required validation succeeds.

\- Preserve rollback information.



Do not delete original data automatically after successful migration.



\## 47. Large Database Migration



Lantern indexes may contain substantial data.



Support migration of large database directories without loading complete files into application memory.



Requirements:



\- Stream file copies.

\- Preserve file contents.

\- Preserve required permissions.

\- Report progress.

\- Handle interrupted copies.

\- Avoid unbounded temporary allocations.

\- Detect insufficient disk space.

\- Avoid unnecessary repeated copying.

\- Verify completion.



For same-filesystem relocation, an optimized move may be evaluated separately.



Do not sacrifice recoverability merely to avoid temporary storage overhead.



If a move-based strategy is offered, require explicit approval and provide a recovery plan.



The initial migration strategy should prioritize copying and verification.



\## 48. Meilisearch Migration Compatibility



Verify database compatibility using the actual bundled Meilisearch binary.



A storage relocation must not implicitly upgrade Meilisearch to an incompatible database format.



Requirements:



\- Identify the source engine version where possible.

\- Preserve existing database files.

\- Preserve existing indexes.

\- Preserve existing primary keys.

\- Preserve existing documents.

\- Preserve existing stored vectors.

\- Preserve existing search settings.

\- Preserve existing embedder settings.

\- Preserve existing API key configuration.



If database format conversion is required, use the appropriate supported Meilisearch migration mechanism.



Evaluate dumps, snapshots, or other supported migration procedures against the actual engine versions involved.



Do not assume that all backup or migration formats preserve every stored vector and configuration field.



Verify preservation explicitly.



Do not automatically rebuild the database from crawled documents.



\## 49. Lantern Database Migration Compatibility



Preserve the existing Lantern application database.



When applicable, perform database consistency verification using the existing database technology.



Preserve:



\- Crawler records.

\- Crawler schedules.

\- Source registrations.

\- Document identifiers.

\- Application configuration.

\- Administrator state.

\- Existing migration history.



If an application schema migration is required, distinguish it from storage relocation.



Do not combine an unverified schema migration and a destructive storage move into one irreversible operation.



Preserve recovery data before applying database schema changes.



\## 50. Preserve Original Source Paths



Migrating Lantern must not modify indexed source paths or crawler roots merely because the application installation directory changes.



For example:



```text

Original Lantern installation:

C:\\Lantern



New Lantern installation:

D:\\Applications\\Lantern



Crawler source:

E:\\TechnicalDocuments

```



The crawler source must remain:



```text

E:\\TechnicalDocuments

```



Do not perform global string replacement across all configuration and database fields.



Distinguish:



\- Deployment-relative internal paths.

\- Absolute deployment storage paths.

\- Original document paths.

\- Network-share paths.

\- External web URLs.

\- Desktop Helper client mappings.



Only migrate paths whose semantics are explicitly understood.



\## 51. Migration Failure Recovery



Handle migration failures without destroying the previous deployment.



Examples:



\- Insufficient disk space.

\- Interrupted file copy.

\- Missing source file.

\- Permission failure.

\- Invalid destination.

\- Database format incompatibility.

\- Secret decryption failure.

\- Meilisearch startup failure.

\- Lantern startup failure.

\- Failed verification.



Requirements:



\- Preserve original source files.

\- Preserve original configuration.

\- Identify incomplete destination data.

\- Prevent accidental startup using an incomplete destination.

\- Provide a controlled retry or rollback operation.

\- Report actionable failure details.



Do not silently continue with empty databases or regenerated credentials.



\## 52. Migration Verification



After migration, verify:



1\. Lantern starts successfully.

2\. Meilisearch starts successfully.

3\. The expected existing index is available.

4\. Existing canonical document counts remain consistent.

5\. Existing indexed chunk counts remain consistent.

6\. Existing stored vectors remain available.

7\. Keyword Search works.

8\. Hybrid Search works.

9\. Similar Documents works where previously available.

10\. Existing crawler configurations remain available.

11\. Existing administrator authentication works.

12\. Existing API credentials remain compatible.

13\. Existing document access policies remain effective.

14\. Existing MCP behavior remains functional.

15\. Effective storage paths point to the new configured locations.

16\. No accidental replacement database has been created.



Use representative stored-vector checks and search regression fixtures.



Do not infer successful vector preservation solely from a successful Meilisearch health check.



Account for expected session invalidation separately if unavoidable.



\## 53. Legacy Data Retention



Retain original legacy storage after successful migration.



Provide explicit guidance explaining:



\- Where the original data remains.

\- How much storage it occupies.

\- How to verify the new deployment.

\- How to return to the previous deployment if required.

\- When the administrator may safely remove old data.



Do not automatically delete `%ProgramData%\\Lantern`.



Do not provide an unsafe recursive deletion command without validating the selected deployment identity and path.



\---



\# Deployment-1.7 — Lifecycle Script Integration



\## 54. Initialization Scripts



Update the existing initialization scripts.



Windows:



```text

Initialize-Lantern.ps1

```



Linux:



```text

initialize-lantern.sh

```



Use actual script names already present in the repository.



Initialization must:



1\. Resolve the installation root.

2\. Resolve bootstrap configuration.

3\. Detect explicitly configured or legacy storage.

4\. Resolve effective deployment paths.

5\. Validate required storage locations.

6\. Create missing directories.

7\. Apply required security permissions.

8\. Initialize missing active configuration safely.

9\. Initialize credentials only when appropriate.

10\. Validate required executables.

11\. Validate embedding model availability.

12\. Record successful initialization state.



Initialization must be idempotent.



Running initialization twice must not:



\- Delete existing indexes.

\- Replace application databases.

\- Regenerate existing secrets.

\- Overwrite user configuration.

\- Download models unnecessarily.

\- Change existing source registrations.



\## 55. Startup Scripts



Update existing startup scripts.



Windows:



```text

Start-Lantern.ps1

```



Linux:



```text

start-lantern.sh

```



Startup must:



\- Resolve the same deployment configuration used during initialization.

\- Validate initialization state.

\- Validate required directories.

\- Validate required executable paths.

\- Validate required protected credentials.

\- Validate configured database locations.

\- Start Meilisearch using its effective database path.

\- Start the embedding server using its effective model path.

\- Start Lantern using its effective application configuration.

\- Apply bounded health checks.

\- Report effective deployment paths.

\- Preserve Production environment behavior.



Do not rely on the caller's current working directory.



Do not regenerate credentials during ordinary startup.



Do not start a new empty database when the expected initialized database is missing.



\## 56. Startup Failure Classification



Classify failures appropriately.



Distinguish:



\- Permanent configuration failures.

\- Invalid or inaccessible storage paths.

\- Missing executables.

\- Missing models.

\- Invalid master keys.

\- Secret decryption failures.

\- Database compatibility failures.

\- Port conflicts.

\- Transient child-process startup delays.

\- Temporary service health failures.



Permanent failures must produce a controlled nonzero exit status.



Do not retry invalid configuration indefinitely.



Do not conceal failures by switching to Development mode.



Preserve existing startup timeout and error-reporting behavior where appropriate.



\## 57. Child-Process Configuration



Ensure all child processes receive explicit effective deployment paths.



Potential process configuration includes:



\- Executable path.

\- Working directory.

\- Database directory.

\- Model path.

\- Log destination.

\- Temporary directory where supported.

\- Configuration file path.

\- Effective network binding.

\- Required credentials using the existing secure mechanism.



Use structured process argument handling where supported.



Handle paths containing spaces and Unicode characters.



Do not construct unsafe shell command strings from configuration values.



Do not pass unnecessary secrets through process arguments.



Preserve existing child-process authentication and network security.



\## 58. Shutdown Scripts



Update existing shutdown scripts.



Windows:



```text

Stop-Lantern.ps1

```



Linux:



```text

stop-lantern.sh

```



Shutdown must:



\- Resolve the correct deployment identity.

\- Identify only processes owned by that deployment.

\- Stop relevant workers.

\- Stop the application.

\- Stop associated child processes.

\- Wait for controlled shutdown.

\- Report failures.

\- Remove obsolete runtime state when safe.



Do not stop every Meilisearch process on the machine.



Do not stop unrelated LlamaPure processes.



Do not rely only on executable names.



Account for stale process identifiers and PID reuse.



\## 59. Deployment Instance Identity



Introduce or preserve a stable deployment instance identifier where necessary.



Use the identifier to distinguish:



\- Process state.

\- Runtime locks.

\- Storage ownership.

\- Diagnostics.

\- Migration targets.

\- Backup manifests.



Store instance metadata in an appropriate persistent or runtime location.



Distinguish a relocated deployment from a newly created independent deployment.



Do not generate a new deployment identity on every startup.



Do not reuse the same identity automatically when explicitly creating an independent instance.



\## 60. Multiple Independent Installations



Support multiple Lantern installations on the same machine.



Example:



```text

D:\\Lantern-Production

D:\\Lantern-Development

E:\\Lantern-Test

```



Each installation must support independent:



\- Configuration.

\- Credentials.

\- Application database.

\- Meilisearch database.

\- Logs.

\- Runtime process state.

\- Backup configuration.



Models may be shared explicitly when read-only sharing is safe.



Separate running instances must not open the same writable database directories.



Use deployment or storage locks where appropriate.



Do not rely solely on different installation directory names to guarantee isolation.



\## 61. Port Conflict Handling



Multiple deployments may require different configured ports.



Preserve existing network configuration mechanisms.



Validate port conflicts before or during startup.



Report:



\- Conflicting service.

\- Configured endpoint.

\- Affected deployment.

\- Actionable resolution.



Do not silently terminate another deployment to obtain a requested port.



Do not silently select arbitrary replacement ports unless the existing configuration explicitly supports that behavior.



\## 62. Working Directory Independence



Verify lifecycle operations when invoked from unrelated directories.



Example:



```powershell

Set-Location C:\\Windows



\& "D:\\Applications\\Lantern\\Start-Lantern.ps1"

```



Expected behavior:



\- The correct Lantern installation is selected.

\- All effective paths remain associated with that deployment.

\- No Lantern database is created in the current working directory.

\- No configuration is loaded accidentally from the current working directory.



Verify equivalent Linux invocation behavior.



Include paths containing spaces and Japanese characters.



\## 63. Development Environment Compatibility



Preserve existing IDE debugging workflows.



Development must be able to use explicitly configured isolated storage.



Requirements:



\- Development databases must not accidentally use Production storage.

\- Test execution must not use an existing user installation.

\- IDE launch profiles may use appropriate explicit development overrides.

\- Local development must not require machine-wide environment changes.

\- Production packages must continue to use Production configuration.



Do not force:



```text

ASPNETCORE\_ENVIRONMENT=Development

```



as a deployment workaround.



\---



\# Deployment-1.8 — Safe Upgrades and Backups



\## 64. Upgrade Architecture



Provide a deployment-aware upgrade procedure that preserves persistent state.



Suggested scripts:



```text

Update-Lantern.ps1

update-lantern.sh

```



Reuse existing update infrastructure if available.



The upgrade mechanism must distinguish replaceable release files from persistent deployment data.



Do not implement upgrades by recursively deleting the existing installation directory.



Do not overwrite active user configuration with release defaults.



\## 65. Upgrade Manifest



Introduce a release asset manifest where appropriate.



The manifest may identify:



\- Replaceable application binaries.

\- Replaceable bundled dependencies.

\- Replaceable documentation.

\- Release configuration templates.

\- Package version.

\- Supported platform.

\- Required database compatibility information.



Use the manifest to avoid replacing unrelated user files.



Preserve all explicitly classified persistent paths.



Do not trust arbitrary archive paths.



Validate archive entries before extraction to prevent traversal outside the intended staging directory.



\## 66. Upgrade Procedure



Recommended workflow:



1\. Resolve the existing deployment.

2\. Validate the selected release package.

3\. Validate platform and architecture compatibility.

4\. Stage replacement assets.

5\. Determine database compatibility requirements.

6\. Stop relevant Lantern processes.

7\. Create the required recovery backup.

8\. Replace only approved release assets.

9\. Preserve existing active configuration.

10\. Perform required controlled schema migrations.

11\. Start the updated deployment.

12\. Verify application and search functionality.

13\. Retain recovery information.



Do not automatically download or execute arbitrary update packages.



If an existing manual package-based update mechanism is sufficient, prefer that approach over introducing an automatic updater.



\## 67. Database Version Compatibility During Upgrades



Storage relocation and binary upgrades must remain separate concerns.



When updating Meilisearch or the Lantern application:



\- Check database compatibility before replacing binaries.

\- Identify required database migrations.

\- Preserve existing vectors and settings where supported.

\- Create appropriate recovery data.

\- Report irreversible format changes.

\- Prevent incompatible binaries from opening unsupported database formats.



Do not assume that replacing an older executable after a failed database migration is sufficient for rollback.



If the database format has changed incompatibly, restore a compatible database backup.



\## 68. Persistent Data Protection



Updates must preserve:



\- Active deployment configuration.

\- Application settings.

\- Secret storage.

\- Data Protection keys.

\- Lantern database.

\- Meilisearch database.

\- Embedding models.

\- Existing crawler definitions.

\- Existing search configuration.

\- Existing access policies.

\- Existing MCP configuration.

\- Existing administrator accounts.

\- Backup history.



Do not treat the entire `config` directory as replaceable.



Do not replace externally configured directories.



Do not overwrite shared model directories.



\## 69. Backup Utility



Provide or extend a deployment-aware backup mechanism.



Suggested scripts:



```text

Backup-Lantern.ps1

backup-lantern.sh

```



The backup mechanism must use effective deployment paths rather than fixed platform-specific locations.



A backup manifest should identify:



\- Lantern version.

\- Meilisearch version.

\- Deployment identity.

\- Backup creation time.

\- Backup method.

\- Included persistent components.

\- Database compatibility information.

\- Embedding configuration identity where available.



Do not include secret values in the manifest.



\## 70. Database Consistency



Backups must preserve database consistency.



Evaluate the appropriate supported mechanism for:



\- Lantern application database.

\- Meilisearch database.

\- Stored vectors.

\- Application configuration.

\- Secret storage.



A stopped-service filesystem backup may be appropriate.



An online backup may be supported only when the existing database technologies provide a reliable consistency mechanism.



Do not copy live database files and describe the result as a verified consistent backup without supporting evidence.



\## 71. Backup Storage Location



Use the configured backup directory.



Allow backups on a separate storage device.



Example:



```text

G:\\LanternBackups

```



Requirements:



\- Validate available capacity.

\- Prevent recursive backup inclusion.

\- Prevent accidental overwrite of existing backups.

\- Preserve protected secret storage.

\- Apply appropriate access permissions.

\- Bound retention according to explicit configuration.



Do not delete older backups automatically unless a documented retention policy permits it.



Explain that backups stored on the same physical device do not protect against failure of that device.



\## 72. Restore Procedure



Provide a documented restore procedure.



A dedicated restore command or script may be introduced when it can reuse the existing deployment utilities safely.



Requirements:



\- Validate backup manifest.

\- Validate database version compatibility.

\- Validate destination deployment.

\- Stop existing processes.

\- Preserve existing data before replacement.

\- Restore consistent database state.

\- Validate secret protection compatibility.

\- Restore applicable filesystem permissions.

\- Verify application startup.

\- Verify representative search functionality.



Do not overwrite an unrelated deployment.



Do not restore encrypted secrets into an incompatible protection context without explicit recovery handling.



Perform at least one end-to-end restore test using controlled fixture data.



\## 73. Uninstallation and Data Removal



Preserve clear separation between removing application binaries and removing user data.



For portable deployments, users may remove the installation directory manually after stopping Lantern.



However, an explicit uninstall or cleanup script must not automatically delete external configured storage locations.



If data removal is offered:



\- Identify the selected deployment.

\- Display the exact affected directories.

\- Distinguish release assets from persistent data.

\- Require explicit confirmation.

\- Preserve unrelated directories.

\- Reject unsafe root paths.



Do not recursively delete an entire drive or a general-purpose shared storage root.



Never delete indexed original source documents as part of Lantern uninstallation.



\---



\# Deployment-1.9 — Testing and Production Release Verification



\## 74. Unit Tests



Add unit tests using the existing test infrastructure.



Cover:



\### Root Resolution



\- Default portable installation root.

\- Executable under a bin directory.

\- Explicit installation root.

\- Explicit storage root.

\- Bootstrap configuration.

\- Optional environment override.

\- Command-line precedence.

\- Current working directory independence.



\### Storage Paths



\- Default relative paths.

\- Custom relative paths.

\- Custom absolute paths.

\- External storage devices.

\- Windows drive-letter paths.

\- Linux paths.

\- Paths containing spaces.

\- Unicode paths.

\- Japanese directory names.

\- Invalid path values.

\- Overlapping persistent and replaceable directories.



\### Configuration



\- Fresh portable configuration.

\- Existing custom configuration.

\- Legacy configuration.

\- Missing bootstrap configuration.

\- Invalid configuration.

\- Unsupported schema version.

\- Configuration precedence.



\### Instance Isolation



\- Separate deployment identities.

\- Shared writable database rejection.

\- Separate runtime directories.

\- Stale process state.

\- Explicitly shared read-only model directories.



\### Migration



\- Valid migration plan.

\- Missing legacy data.

\- Conflicting destination.

\- Insufficient storage.

\- Interrupted migration.

\- Secret compatibility failure.

\- Invalid database compatibility.

\- Recovery state.



\## 75. Windows Integration Tests



Verify the actual published Windows package.



Test representative installation paths:



```text

C:\\LanternTest

D:\\LanternTest

D:\\Applications\\Lantern Test

D:\\技術資料検索\\Lantern

```



Use available test drives or dedicated test volumes.



Do not fabricate secondary-drive verification when the test environment provides only one drive.



Verify:



\- Fresh portable initialization.

\- Non-administrator operation where supported.

\- No new ProgramData Lantern deployment.

\- Configuration placement.

\- Secret placement.

\- DPAPI compatibility.

\- Meilisearch database placement.

\- Lantern database placement.

\- Model path resolution.

\- Log placement.

\- Temporary file placement.

\- Startup from another working directory.

\- Shutdown.

\- Repeated initialization.

\- Existing legacy deployment detection.

\- Controlled legacy migration.

\- Safe upgrade.

\- Backup and restore.

\- Multiple deployment isolation.



If a different Windows volume cannot be tested in CI, document the limitation and perform the verification in an appropriate environment.



\## 76. Linux Integration Tests



Verify the actual published Linux package.



Test representative installation paths:



```text

/home/testuser/lantern

/home/testuser/lantern test

/home/testuser/技術資料検索/lantern

/mnt/test-storage/lantern

```



Use available controlled test directories.



Verify:



\- Fresh portable initialization.

\- Non-root operation.

\- No mandatory system-wide storage.

\- Relative path resolution.

\- Absolute path overrides.

\- Configuration placement.

\- Database placement.

\- Model placement.

\- Secret file ownership.

\- Secret file permissions.

\- Executable permissions.

\- Startup from another working directory.

\- Shutdown.

\- Repeated initialization.

\- Existing supported legacy migration.

\- Upgrade preservation.

\- Backup and restore.

\- Multiple deployment isolation.



Document the actual tested distributions and filesystem configurations.



\## 77. Meilisearch Persistence Tests



Use the actual bundled Meilisearch version.



Create a controlled fixture index containing:



\- Multiple documents.

\- Multiple chunks per canonical document.

\- Known primary keys.

\- Known document identifiers.

\- Known stored vectors.

\- Existing index settings.

\- Existing embedder settings.



Verify that relocation preserves:



\- Index identity.

\- Primary keys.

\- Document counts.

\- Chunk counts.

\- Stored vectors.

\- Searchable attributes.

\- Filterable attributes.

\- Existing distinct settings.

\- Existing ranking settings.

\- Existing similarity retrieval behavior.



Test Keyword Search, Hybrid Search, and Similar Documents before and after migration.



Use appropriate vector comparison or stable verification methods.



Do not rely exclusively on estimated search hit counts.



Do not use the Production database for automated tests.



\## 78. Application Database Persistence Tests



Prepare deterministic application database fixtures.



Include applicable:



\- Administrator account state.

\- Crawler registrations.

\- Crawler schedules.

\- Search configuration.

\- Source authorization policies.

\- Document metadata.

\- MCP configuration.

\- Existing migration history.



Verify that relocation, upgrade, backup, and restore preserve required state.



Do not fabricate successful database migrations.



\## 79. Secret Storage Regression Tests



Verify:



\- Fresh secret initialization.

\- Repeated initialization without credential replacement.

\- Existing DPAPI secret recovery in a compatible context.

\- Controlled handling of incompatible DPAPI context.

\- Missing secret handling.

\- Corrupted secret handling.

\- Linux file permissions.

\- Windows ACL handling.

\- Data Protection key preservation.

\- Secret backup handling.

\- Secret restore handling.

\- No credentials in ordinary logs.

\- No credentials in release archives.



Retain existing security-related release tests.



Do not disable failing secret tests merely to allow the release workflow to complete.



\## 80. Migration Failure Tests



Create controlled failure scenarios.



Examples:



\- Destination becomes unavailable during copying.

\- Migration is interrupted.

\- Destination lacks sufficient capacity.

\- Required source file is missing.

\- Database verification fails.

\- Secret decryption fails.

\- Meilisearch cannot start.

\- Application startup fails after migration.

\- Destination contains unrelated files.



Expected behavior:



\- Original deployment remains recoverable.

\- Original source data is not deleted.

\- Incomplete migration state is identifiable.

\- Startup does not silently use replacement databases.

\- Recovery guidance is available.



\## 81. Lifecycle Regression Tests



Verify:



\- Initialization from arbitrary working directories.

\- Startup from arbitrary working directories.

\- Shutdown from arbitrary working directories.

\- Multiple installations with separate ports.

\- Port conflicts.

\- Invalid storage configuration.

\- Missing database directories.

\- Read-only storage.

\- Missing executables.

\- Invalid credentials.

\- Child-process startup failures.

\- Bounded health-check timeouts.

\- Controlled process cleanup.



Use reliable process ownership validation.



Verify that stopping one deployment does not stop another deployment.



\## 82. Existing Feature Regression Tests



Preserve existing Lantern functionality.



Verify:



\- UX-1 Query-aware Snippet.

\- UX-2 Hybrid Relevance Tuning.

\- UX-3 Product Branding.

\- UX-4 Document Access API.

\- UX-5 Document Preview.

\- UX-6 Source Location.

\- UX-7 Multiple Matching Passages.

\- UX-8 Desktop Helper.

\- UX-9 Search Assistance.

\- UX-10 Similar Documents.

\- Integration-1 Native MCP Integration.

\- Keyword Search.

\- Hybrid Search.

\- Document-level deduplication.

\- Category filtering.

\- Pagination.

\- Existing clipboard functionality.

\- Existing crawler functionality.

\- Existing embedding generation.

\- Existing administrator authentication.

\- Existing English and Japanese localization.



Storage layout changes must not modify search relevance or document identity.



If a regression is discovered, identify its actual cause rather than weakening the affected feature.



\## 83. GitHub Actions Integration



Update existing CI and release workflows.



Inspect:



```text

.github/workflows/

```



including the current release workflow and package generation scripts.



Requirements:



\- Build Windows release packages.

\- Build Linux release packages.

\- Include required lifecycle scripts.

\- Include configuration templates.

\- Include required deployment utilities.

\- Include required binaries.

\- Include required documentation.

\- Preserve executable permissions where applicable.

\- Validate package structure.

\- Verify fresh portable initialization.

\- Verify Production startup.

\- Verify controlled shutdown.

\- Verify package archive generation.

\- Verify release artifact publication.



Do not remove existing required tests to make the release workflow pass.



Do not allow package publication failures to remain hidden behind successful compilation.



\## 84. Release Package Validation



Inspect the actual generated archives.



Verify that release packages do not contain:



\- Development databases.

\- Existing user indexes.

\- Private documents.

\- Production secrets.

\- Administrator credentials.

\- Data Protection keys from build environments.

\- Temporary migration files.

\- Local developer configuration.

\- Stale runtime state.

\- Developer-specific absolute paths.



Active persistent directories may be created during initialization.



Do not populate them with unrelated build-machine data.



Verify that package templates cannot overwrite existing active configuration during a supported upgrade.



\## 85. Production Smoke Tests



Update existing smoke tests to validate portable deployment.



The smoke tests must use actual published release packages.



Do not rely exclusively on development builds.



Verify:



1\. Extract the package to an isolated temporary installation directory.

2\. Initialize Lantern.

3\. Resolve the expected portable deployment paths.

4\. Verify configuration creation.

5\. Verify protected secret creation.

6\. Verify application database creation.

7\. Verify Meilisearch database placement.

8\. Verify configured model path resolution.

9\. Start Lantern in Production.

10\. Verify Meilisearch health.

11\. Verify Lantern health.

12\. Verify administrator authentication.

13\. Index controlled fixture documents.

14\. Verify Keyword Search.

15\. Verify Hybrid Search where the embedding test environment permits.

16\. Stop Lantern.

17\. Restart Lantern.

18\. Verify persistence of existing data.

19\. Verify that credentials remain unchanged.

20\. Verify controlled shutdown.

21\. Verify process cleanup.



Do not force Development mode.



Use bounded timeouts.



Ensure failure paths clean up owned processes and temporary test data.



\## 86. Operating System Drive Write Verification



Verify the primary requirement of Deployment-1.



For a fresh Windows portable deployment extracted to a non-system drive:



\- Lantern configuration must be created in the selected deployment.

\- Lantern application data must be created in the selected deployment.

\- Meilisearch database data must be created in the selected deployment.

\- Lantern-managed logs must be created in the selected deployment.

\- Lantern-managed temporary data must use the configured location.

\- `%ProgramData%\\Lantern` must not be created as a side effect of fresh portable initialization.



Perform equivalent Linux checks for previously used mandatory system-wide storage directories.



Distinguish application-managed writes from unavoidable operating system-managed activity.



Report any remaining writes outside the configured layout and explain their purpose.



\## 87. Performance Verification



Measure representative deployment operations.



Potential metrics:



\- Initialization time.

\- Startup time.

\- Shutdown time.

\- Database migration throughput.

\- Backup throughput.

\- Restore throughput.

\- Peak migration memory usage.

\- Temporary migration storage overhead.

\- Published package size.

\- Ordinary search latency before and after relocation.



Do not claim that portable storage improves search performance unless measured.



Storage performance depends on the selected device and filesystem.



The primary objective is storage placement flexibility and operational reliability.



\---



\# Deployment-1.10 — Documentation



\## 88. Update Quick Start Documentation



Update Windows and Linux Quick Start instructions.



The ordinary installation workflow must remain simple.



\### Windows Example



```powershell

Expand-Archive lantern-win-x64.zip D:\\Applications\\Lantern



Set-Location D:\\Applications\\Lantern



.\\Initialize-Lantern.ps1

.\\Start-Lantern.ps1

```



\### Linux Example



```bash

mkdir -p \~/lantern



tar -xzf lantern-linux-x64.tar.gz -C \~/lantern



cd \~/lantern



./initialize-lantern.sh

./start-lantern.sh

```



Adapt archive names and commands to the actual release layout.



Clearly explain that selecting another extraction directory changes the default storage location.



Do not require ProgramData configuration for ordinary fresh installations.



\## 89. Document the Storage Layout



Explain:



\- Installation root.

\- Storage root.

\- Bootstrap configuration.

\- Relative path semantics.

\- Effective storage paths.

\- Persistent directories.

\- Replaceable release files.

\- Secret storage.

\- Database locations.

\- Embedding model locations.

\- Logs.

\- Temporary files.

\- Backups.

\- Runtime process state.



Provide Windows and Linux examples.



Include an example that places Meilisearch on a separate SSD.



\## 90. Document Legacy Migration



Provide explicit migration instructions.



Cover:



\- Detection of existing installations.

\- Continuing with legacy storage.

\- Selecting a destination.

\- Dry-run verification.

\- Stopping services.

\- Migration execution.

\- Verification.

\- Recovery.

\- Original data retention.

\- Manual cleanup after successful verification.



Clearly explain that a fresh initialization is not the same operation as migrating an existing deployment.



Do not recommend deleting the legacy directory before the migrated deployment has been verified.



\## 91. Document Secret Portability Limitations



Explain:



\- Windows DPAPI protection.

\- User and machine protection contexts.

\- Linux ownership and permission requirements.

\- Same-machine directory relocation.

\- Cross-machine migration limitations.

\- Service-account changes.

\- Authentication recovery.

\- Backup restoration limitations.



Do not describe portable deployment as unrestricted credential portability.



\## 92. Document Safe Upgrades



Explain:



\- Which files are replaceable.

\- Which directories must be preserved.

\- How to select an update package.

\- How to stop services.

\- How to create a recovery backup.

\- How to apply an upgrade.

\- How to verify the upgraded deployment.

\- How to recover from a failed upgrade.

\- Database compatibility limitations.



Do not recommend overwriting an entire initialized installation with an unverified archive.



\## 93. Update Development Documentation



Update IDE and development setup instructions.



Document:



\- Isolated development storage.

\- Effective configuration resolution.

\- Explicit installation root overrides.

\- Explicit storage root overrides.

\- Test database isolation.

\- Production configuration differences.

\- Path diagnostics.



Preserve existing developer workflows.



Ensure development and test instances cannot accidentally modify Production storage.



\## 94. English and Japanese Documentation



Update both English and Japanese documentation.



Suggested structure:



```text

docs/

&#x20;   en/

&#x20;       getting-started/

&#x20;           quick-start.md



&#x20;       administration/

&#x20;           deployment.md

&#x20;           storage-layout.md

&#x20;           storage-migration.md

&#x20;           backup-and-restore.md

&#x20;           upgrading.md



&#x20;       development/

&#x20;           deployment-path-resolution.md



&#x20;   ja/

&#x20;       getting-started/

&#x20;           quick-start.md



&#x20;       administration/

&#x20;           deployment.md

&#x20;           storage-layout.md

&#x20;           storage-migration.md

&#x20;           backup-and-restore.md

&#x20;           upgrading.md



&#x20;       development/

&#x20;           deployment-path-resolution.md

```



Adapt paths to actual repository conventions.



Update:



\- README files.

\- MkDocs navigation.

\- Configuration reference.

\- Release instructions.

\- Troubleshooting documentation.



Remove obsolete instructions that present ProgramData as mandatory.



Preserve ProgramData documentation only where needed for supported legacy deployment or explicit system-wide configuration.



\---



\# Final Implementation Requirements



\## 95. Suggested Source Organization



The following structure is illustrative.



```text

src/

&#x20;   Lantern.Core/

&#x20;       Deployment/

&#x20;           DeploymentOptions.cs

&#x20;           DeploymentMode.cs

&#x20;           ResolvedDeploymentPaths.cs

&#x20;           DeploymentInstanceInfo.cs



&#x20;   Lantern.Infrastructure/

&#x20;       Deployment/

&#x20;           DeploymentPathResolver.cs

&#x20;           DeploymentPathValidator.cs

&#x20;           DeploymentInstanceLock.cs

&#x20;           DeploymentMigrationService.cs

&#x20;           DeploymentBackupService.cs



&#x20;   Lantern.Web/

&#x20;       Configuration/

&#x20;           DeploymentConfigurationExtensions.cs



&#x20;       Services/

&#x20;           Deployment/

&#x20;               DeploymentStatusService.cs



&#x20;       Components/

&#x20;           Admin/

&#x20;               DeploymentStatus.razor



tests/

&#x20;   Lantern.UnitTests/

&#x20;       Deployment/



&#x20;   Lantern.IntegrationTests/

&#x20;       Deployment/



scripts/

&#x20;   deployment/

&#x20;       Initialize-Lantern.ps1

&#x20;       Start-Lantern.ps1

&#x20;       Stop-Lantern.ps1

&#x20;       Migrate-Lantern.ps1

&#x20;       Update-Lantern.ps1

&#x20;       Backup-Lantern.ps1



&#x20;       initialize-lantern.sh

&#x20;       start-lantern.sh

&#x20;       stop-lantern.sh

&#x20;       migrate-lantern.sh

&#x20;       update-lantern.sh

&#x20;       backup-lantern.sh



config-templates/

&#x20;   deployment.example.json



docs/

&#x20;   en/

&#x20;       administration/



&#x20;   ja/

&#x20;       administration/

```



Adapt names and responsibilities to the actual repository.



Do not create duplicate scripts when equivalent lifecycle scripts already exist.



Do not introduce unnecessary architectural layers.



Prefer a small shared deployment implementation used consistently across all components.



\## 96. Non-Goals



The following items are outside the scope of Deployment-1:



\- Replacing Meilisearch.

\- Replacing LlamaPure.

\- Replacing the embedding model.

\- Replacing the existing application database technology.

\- Redesigning search ranking.

\- Redesigning crawler architecture.

\- Introducing mandatory containers.

\- Introducing Kubernetes.

\- Introducing mandatory Windows services.

\- Introducing mandatory systemd services.

\- Introducing mandatory administrative installation.

\- Creating a cloud deployment platform.

\- Implementing unrestricted cross-machine secret exports.

\- Automatically synchronizing databases between machines.

\- Automatically downloading software updates.

\- Redesigning Desktop Helper trust management.

\- Introducing new MCP capabilities.

\- Automatically rebuilding all indexes.

\- Mandatory full-corpus embedding regeneration.



\## 97. Prohibited Workarounds



Do not:



\- Continue using ProgramData as a hidden portable default.

\- Require users to configure mandatory environment variables.

\- Resolve persistent storage relative to the current working directory.

\- Scatter hardcoded storage paths throughout the application.

\- Use conflicting path resolution logic in scripts and application services.

\- Silently ignore configured storage paths.

\- Silently create empty replacement databases.

\- Silently regenerate existing credentials.

\- Disable DPAPI protection.

\- Weaken Linux secret file permissions.

\- Expose secret storage through web endpoints.

\- Modify unrelated filesystem permissions.

\- Automatically migrate unrelated legacy installations.

\- Copy active databases without consistency guarantees.

\- Delete legacy data after migration automatically.

\- Perform global path replacement across indexed source documents.

\- Delete persistent data during upgrades.

\- Overwrite active user configuration with release templates.

\- Stop unrelated Meilisearch or embedding server processes.

\- Allow multiple instances to open the same writable database.

\- Automatically rebuild Production indexes.

\- Regenerate existing embeddings unnecessarily.

\- Change search ranking settings as part of deployment changes.

\- Disable HTTPS, authentication, or antiforgery protections.

\- Force Development mode.

\- Disable existing regression tests.

\- Fabricate migration, compatibility, or performance results.



\## 98. Acceptance Criteria



Deployment-1 is complete when the following requirements are satisfied.



\### Portable Deployment



\- \[ ] Portable deployment is the default on Windows.

\- \[ ] Portable deployment is the default on Linux.

\- \[ ] The extracted installation directory determines the default storage root.

\- \[ ] Fresh Windows initialization does not create a mandatory ProgramData Lantern deployment.

\- \[ ] Fresh Linux initialization does not require mandatory system-wide storage.

\- \[ ] Ordinary operation does not require administrator or root privileges.

\- \[ ] Environment variables are optional.

\- \[ ] Initialization and startup are independent of the current working directory.



\### Unified Path Resolution



\- \[ ] Installation root and storage root semantics are documented.

\- \[ ] Bootstrap configuration is deterministic.

\- \[ ] Configuration precedence is deterministic.

\- \[ ] Relative storage paths are resolved consistently.

\- \[ ] Absolute storage paths are supported.

\- \[ ] Application and lifecycle scripts use the same effective paths.

\- \[ ] Invalid configurations fail predictably.

\- \[ ] Effective paths are available through authorized diagnostics.



\### Storage Placement



\- \[ ] Lantern database placement is configurable.

\- \[ ] Meilisearch database placement is configurable.

\- \[ ] Embedding model placement is configurable.

\- \[ ] Log placement is configurable.

\- \[ ] Temporary storage placement is configurable where supported.

\- \[ ] Backup placement is configurable.

\- \[ ] External SSD configurations are supported.

\- \[ ] Persistent storage remains separate from replaceable release assets.



\### Security



\- \[ ] Existing Windows DPAPI protection is preserved.

\- \[ ] Existing Linux secret file protection is preserved.

\- \[ ] Sensitive Windows directories have appropriate access controls.

\- \[ ] Existing Data Protection behavior is preserved.

\- \[ ] Secret decryption failures are handled safely.

\- \[ ] Existing credentials are not regenerated silently.

\- \[ ] No secrets are included in release packages.

\- \[ ] Existing authentication and authorization remain functional.



\### Migration



\- \[ ] Existing supported legacy deployments are detected safely.

\- \[ ] Migration requires explicit approval.

\- \[ ] Migration supports a dry-run or equivalent preflight plan.

\- \[ ] Active databases are migrated consistently.

\- \[ ] Existing Lantern application data is preserved.

\- \[ ] Existing Meilisearch indexes are preserved.

\- \[ ] Existing stored embeddings are preserved.

\- \[ ] Existing crawler registrations are preserved.

\- \[ ] Original source document paths remain unchanged.

\- \[ ] Migration failures have predictable recovery behavior.

\- \[ ] Original legacy data is retained.



\### Lifecycle Management



\- \[ ] Initialization is idempotent.

\- \[ ] Startup uses resolved deployment paths.

\- \[ ] Shutdown affects only the selected deployment.

\- \[ ] Permanent startup failures terminate predictably.

\- \[ ] Multiple independent installations are supported.

\- \[ ] Shared writable database conflicts are prevented.

\- \[ ] Existing IDE development workflows remain functional.



\### Upgrades and Backups



\- \[ ] Release assets can be updated without deleting persistent data.

\- \[ ] Existing configuration survives upgrades.

\- \[ ] Existing credentials survive compatible upgrades.

\- \[ ] Existing databases survive compatible upgrades.

\- \[ ] Database version compatibility is verified.

\- \[ ] Consistent backups can be created.

\- \[ ] A controlled restore procedure is verified.

\- \[ ] External storage directories are not deleted automatically.



\### Release Verification



\- \[ ] Windows release packages are generated successfully.

\- \[ ] Linux release packages are generated successfully.

\- \[ ] Required lifecycle scripts are included.

\- \[ ] Configuration templates are included.

\- \[ ] Production smoke tests pass.

\- \[ ] Existing search regression tests pass.

\- \[ ] Existing security regression tests pass.

\- \[ ] GitHub Actions publishes expected release artifacts.

\- \[ ] English documentation is updated.

\- \[ ] Japanese documentation is updated.

\- \[ ] MkDocs navigation is updated.



Do not report Deployment-1 as complete if a fresh portable deployment still silently stores large application-managed datasets in ProgramData, if migration can destroy existing user data, or if upgrades can overwrite persistent deployment state.



\## 99. Implementation Report



Provide a final implementation report containing the following sections.



\### Executive Summary



\- Implemented deployment capabilities.

\- New default storage behavior.

\- Supported deployment modes.

\- Main compatibility decisions.

\- Remaining limitations.



\### Existing Architecture Analysis



\- Previous Windows storage layout.

\- Previous Linux storage layout.

\- Previous path resolution mechanisms.

\- Identified hardcoded paths.

\- Identified persistence and security dependencies.



\### Deployment Architecture



\- Installation root resolution.

\- Storage root resolution.

\- Bootstrap configuration.

\- Configuration precedence.

\- Effective path resolution.

\- Platform-specific handling.

\- Multiple instance isolation.



\### Storage Layout



Provide a before-and-after table.



| Component | Previous Path | New Default Path | Configurable |

|---|---|---|---|

| Configuration | Actual path | Actual path | Result |

| Secrets | Actual path | Actual path | Result |

| Data Protection | Actual path | Actual path | Result |

| Lantern database | Actual path | Actual path | Result |

| Meilisearch database | Actual path | Actual path | Result |

| Models | Actual path | Actual path | Result |

| Logs | Actual path | Actual path | Result |

| Temporary files | Actual path | Actual path | Result |

| Backups | Actual path | Actual path | Result |



\### Secret Storage



\- Windows DPAPI behavior.

\- Windows ACL handling.

\- Linux ownership and permissions.

\- Data Protection preservation.

\- Credential migration limitations.

\- Secret regression test results.



\### Migration



\- Legacy detection strategy.

\- Migration utility.

\- Preflight validation.

\- Database consistency strategy.

\- File verification strategy.

\- Vector preservation verification.

\- Credential compatibility verification.

\- Recovery behavior.

\- Legacy data retention.



Provide representative migration output with sensitive information removed.



\### Lifecycle Management



\- Initialization changes.

\- Startup changes.

\- Shutdown changes.

\- Child-process configuration.

\- Deployment instance identity.

\- Process ownership.

\- Working-directory independence.



\### Upgrades and Backups



\- Upgrade strategy.

\- Persistent data protection.

\- Package manifest behavior.

\- Database version compatibility.

\- Backup consistency.

\- Restore verification.

\- Rollback limitations.



\### Operating System Drive Verification



Report:



\- Actual tested Windows installation path.

\- Actual tested Linux installation path.

\- Application-managed write locations.

\- Remaining ProgramData writes, if any.

\- Remaining system-wide writes, if any.

\- Remaining unavoidable operating system temporary files.

\- Justification for every identified exception.



\### Performance



Report measured:



\- Initialization latency.

\- Startup latency.

\- Shutdown latency.

\- Migration throughput.

\- Backup throughput.

\- Restore throughput.

\- Peak migration memory consumption.

\- Temporary storage overhead.

\- Ordinary search performance.



\### Release Integration



\- Modified files.

\- New configuration settings.

\- New or updated scripts.

\- Package layout.

\- Windows build results.

\- Linux build results.

\- Unit test results.

\- Integration test results.

\- Migration test results.

\- Backup and restore test results.

\- Production smoke test results.

\- GitHub Actions results.

\- Release artifact publication results.

\- Documentation changes.



\### Follow-Up Recommendations



Identify remaining deployment limitations and future improvements.



Potential topics include:



\- Optional system-wide service installation.

\- Improved large-database migration.

\- Additional backup scheduling.

\- Enterprise deployment packages.

\- Cross-machine credential recovery.

\- Deployment health monitoring.

\- Automatic storage capacity alerts.



Clearly distinguish verified implementation results, design decisions, assumptions, unsupported scenarios, and untested environments.



Never fabricate migration results, database preservation results, security guarantees, release publication results, or performance measurements.



