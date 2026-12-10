# Lantern backup and recovery

The release backup command is for portable installations using the bundled, Lantern-managed Meilisearch.
It snapshots SQLite with its backup API and copies the stopped Meilisearch database. The ZIP
contains the application configuration, crawler profiles and schedules, job and crawl state,
administrator password hashes, Data Protection keys, the secret store and search indexes. It
includes a versioned manifest with a creation timestamp and SHA-256 for each file.
The archive contains sensitive data. Keep it on a private filesystem and encrypt it before
transferring it or storing it on shared media.

## Create a backup

1. Let running crawl jobs complete and wait for outstanding Meilisearch tasks to finish. Stop
   Lantern using Ctrl+C, `Stop-Service Lantern` from elevated PowerShell, or the service manager
   you used to start it. Confirm that the managed Meilisearch process has stopped. Keep both
   stopped until the command finishes. Take the backup under the Lantern account with the same
   storage configuration and environment as normal operation.
2. From the installation root, run the command for your platform. Replace the path with a new ZIP
   filename in a private directory. An absolute script path also works from another directory.

```powershell
.\scripts\Backup-Lantern.ps1 -Stopped -Archive 'D:\Private backups\lantern-2026-12-11.zip'
```

```bash
./app/Lantern.Web backup --portable --stopped '/srv/private-backups/lantern-2026-12-11.zip'
```

3. Check the exit status. Success prints a confirmation and creates the ZIP. Restart Lantern
   using the same launcher or service if it was running before the backup.

The command follows the effective database, secret, key ring and managed Meilisearch paths,
including external data directories. It does not export environment variables, TLS certificates,
explicit external API-key files, models, source documents, or resources managed directly by a
crawler or Meilisearch administrator. Preserve those separately, including any custom dictionaries
or settings managed on an external search instance. The bootstrap file, if present, is retained
as a reference. For an external Meilisearch, stop writers, use the search administrator's supported
snapshot or dump procedure, and capture the SQLite database through SQLite's backup API, the
configuration, and the secret/key files in the same maintenance window.

## Restore to a fresh release directory

1. Extract the **same Lantern version and platform** into a new directory. Leave it uninitialized
   and stop the original installation and search process. On Windows, use the original Windows
   machine and Lantern account so they can decrypt the archived master key and key ring.
2. From the new installation root, run the command for your platform. To store recovered data
   elsewhere, set `LANTERN_STORAGE_ROOT` to an absolute path in the current shell beforehand.
   Use an unused location with enough free space for staging and the recovered files.

```powershell
.\scripts\Restore-Lantern.ps1 -Stopped -Archive 'D:\Private backups\lantern-2026-12-11.zip'
```

```bash
./app/Lantern.Web restore --portable --stopped '/srv/private-backups/lantern-2026-12-11.zip'
```

3. Inspect `config/appsettings.json`. Restore rewrites the managed database, search storage,
   keys and secrets paths to point to `recovered/` under the chosen storage root. Reapply your
   service environment and review external paths, certificates, crawler roots and the optional
   model path before starting. On Linux run restore as the target service account. The recovered
   files are owned by that account with owner-only permissions.
4. Start the new installation with the regular launcher. Confirm administrator login, crawler
   profiles and schedules, keyword search and hybrid search if enabled. An intact cold backup
   requires no full reindex. If jobs were still running or search tasks were pending, rerun
   affected crawlers after checking the job history.

Restore checks the manifest version, platform, file hashes, ZIP paths, SQLite integrity and
the Windows master key before publishing recovered configuration. It refuses an existing
configuration or recovery directory. If restore fails, leave the original installation stopped
or restart it unchanged. Resolve the reported issue and retry in a fresh extraction and unused
storage location. An interruption during final publication can leave a `recovered/` directory.
Keep it for inspection, or move it aside before retrying. A ZIP checksum protects against
accidental corruption. Only restore archives from a source you trust.

## Moving to another machine or operating system

A Linux-to-Linux restore can be performed by the target Lantern account with the same Lantern
version. Reconfigure local paths and service settings. Windows user-scoped DPAPI protects
Meilisearch secrets and Data Protection keys. Use this restore workflow with the same account
on the same machine. For a new Windows machine or account, or for a cross-platform migration,
initialize a fresh installation with new secrets. Reconfigure external search credentials and
reissue MCP credentials in the admin interface. Recreate crawler profiles and categories and
crawl the original sources to build new indexes. Existing sessions must sign in again.
