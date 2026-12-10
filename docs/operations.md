# Lantern Operations Guide

## Service Startup Dependencies

Lantern requires the following services before it is fully functional:

| Service | Required for | Startup behavior if unavailable |
|---------|-------------|--------------------------------|
| **SQLite** | All persistent operations | Fatal — Lantern will not start |
| **Meilisearch** | Search and indexing | Managed Production startup exits with code 1 on configuration failure or exhausted startup retries. External mode requires usable credentials at startup. |
| **Embedding server** (LlamaPure) | Hybrid search | Degraded — keyword search continues; hybrid reports unavailable |

Lantern starts the bundled Meilisearch when `MeilisearchProcess:Managed` is `true`. For an external Meilisearch, start it before Lantern. Lantern also starts its embedding server when `Embedding:Enabled` is `true`.

Follow the [installation guide](INSTALL.md) for the startup commands. The
[configuration reference](configuration.md) covers data roots, precedence and
validation. Run direct executable commands from the package's `app/` directory.

On Windows, run setup and Lantern under the same Windows account. The Meilisearch master key and cached API keys use user-scoped DPAPI. To upgrade an installation that has plaintext key files, stop Lantern and run `Lantern.Web.exe setup --migrate-windows-secrets` under the Lantern account. Include `--portable` for a portable installation and reuse its `--data-dir` if configured. Migration preserves the key values. On Linux, secret files use mode `0600` inside the `0700` secrets directory created by setup.

Managed startup retries transient failures within `MeilisearchProcess:MaxRestartAttempts`, with a deadline of `StartupTimeoutSeconds` per attempt. During runtime, Lantern uses a separate restart budget. If a configuration error prevents recovery or the restart budget runs out, Lantern remains available with search degraded. Check the administrator system page for the failure reason and `/api/health` for component status. `FailOnStartupError: false` disables the process manager's startup exit policy. Credential initialization still applies.

### Recommended startup order

```
1. Meilisearch
2. Lantern (starts embedding server as a hosted service if enabled)
```

---

## Safe Restart Behavior

- Lantern persists all state to SQLite before acknowledging actions.
- Running crawler jobs that are interrupted by a controlled or uncontrolled shutdown are marked as interrupted on the next startup by `JobRecoveryService`.
- Pending jobs remain eligible and are resumed automatically.
- SQLite data persists correctly across restarts when `Storage:DataProtectionKeysPath` is configured.
- Authentication sessions survive restarts when Data Protection keys are persisted (see [security](security.md)).

### Refreshing existing search records after upgrade

The upgrade marks previously indexed crawler records for refresh. Existing
records remain searchable while each crawler waits for its next run. Use the
crawler's **Run Now** action to refresh a source sooner. Check the crawler job
and its Meilisearch tasks before verifying a result that was previously missing.

The refresh keeps the existing index names and document IDs. Older documents
need to be read again to recover text that was never stored on the document
record. Hybrid-enabled crawlers also regenerate their chunk embeddings during
the refresh.

---

## Health Checks

Use `/api/health` for the overall status and per-component results. For manual verification, use the following checks.

1. **Lantern**: Load `https://<host>/search` — the page must render.
2. **Meilisearch**: Load `http://127.0.0.1:7700/health` — should return `{"status":"available"}`.
3. **Embedding server**: Load `http://127.0.0.1:<port>/health` — should return HTTP 200 (when `Embedding:Enabled = true`).
4. **SQLite**: If the SQLite CLI is installed, pass the absolute database path from
   `Storage:DatabasePath` or the resolved deployment layout to
   `sqlite3 <database-path> "PRAGMA integrity_check;"`. Expect `ok`.
5. **Crawler jobs**: In the admin UI → Jobs, check for stuck `Running` jobs older than 24 hours.

---

## Resource limits and search

Use the [configuration reference](configuration.md) for extraction, job, crawler
and embedding resource settings. Set per-crawler limits in the administration UI.

Hybrid search groups the ranked chunks by `documentId` in Meilisearch. Lantern
shows how many documents are on the current page and uses one additional
distinct hit to decide whether to show Next. The bundled Meilisearch version
can include ungrouped chunks in its Hybrid totals and facet distributions.
Lantern does not use those fields for Hybrid counts or page navigation. The
index's `pagination.maxTotalHits` still bounds the results users can browse.

Existing Lantern chunk indexes already have `documentId` in their filterable
attributes. The search-time setting needs no index rebuild or data migration.
For a separately managed chunk index, ensure `documentId` is filterable and
contains one nonempty canonical document ID per chunk. Lantern excludes chunks
with absent, null, or empty IDs. Recrawl the affected source from the crawler
details page to restore those chunks and populate any missing file metadata.

---

## Common Failure Modes

### Meilisearch unavailable

**Symptom**: Search returns "Search is temporarily unavailable." The admin index status page shows "Could not reach".

For a managed instance, check **System Status** and the startup records for the
child's stdout and stderr, exit code, last health result, and restart attempt.
Verify that the pinned binary matches the platform, the configured port is
available, the service account can access the executable, database and master
key file, and `Meilisearch:Url` matches the address and port. The bundled process
uses the executable's directory as its working directory and resolves relative
process paths from Lantern's binary directory.

If the child reports an incompatible database version, preserve the database
and follow the version-specific Meilisearch migration or backup recovery
procedure. After correcting the error, restart Lantern if the bounded attempts
are exhausted. Retry failed crawler jobs from the Jobs administration page.

### Administration sign-in fails over HTTP

Confirm the release runs in `Production` and check the effective
`Security:RequireHttps` setting. Plain HTTP with `true` returns HTTP 400. Use
the public HTTPS URL and, for a reverse proxy, verify both forwarded headers are
overwritten and the immediate peer IP is in `Security:TrustedProxies`. Local
isolated installations can enable HTTP with `false`. Check that cookies are
enabled and reload the sign-in form after changing the transport policy.

### Embedding server unavailable

**Symptom**: Hybrid search mode reports "Search is temporarily unavailable." Keyword mode continues to work.

**Cause**: The embedding server failed to start (model file missing, insufficient memory) or the model is not loaded.

**Recovery**:
1. Check Lantern application logs for embedding server startup errors.
2. Verify the model file path in `Embedding:ModelPath`.
3. Restart Lantern if the embedding worker is in a faulted state.

### Crawler jobs stuck as Running

**Symptom**: Jobs show `Running` in the admin UI but no crawl is in progress.

**Cause**: Lantern was terminated while a job was running and the recovery service did not run (e.g., the database was not accessible at startup).

**Recovery**:
1. Restart Lantern normally — `JobRecoveryService` marks interrupted jobs on startup.
2. If jobs remain stuck after restart, use the "Cancel" button in the admin UI and then retry.

### SQLite lock errors

**Symptom**: Operations fail with `database is locked` errors.

**Cause**: A long-running transaction, multiple concurrent writers, or a crashed process holding a lock.

**Recovery**:
1. Stop Lantern.
2. Check for any `lantern.db-wal` or `lantern.db-shm` files — these indicate an open WAL transaction.
3. Start Lantern again — EF Core will recover the WAL on reconnect.
4. If the database is corrupted, run `PRAGMA integrity_check;` and restore from backup if necessary.

### Login sessions invalidated after restart

**Symptom**: Administrators are logged out after Lantern restarts.

**Cause**: `Storage:DataProtectionKeysPath` is not configured or the keys directory is empty/deleted.

**Recovery**:
1. Ensure `Storage:DataProtectionKeysPath` points to a persistent, writable directory.
2. After configuring, restart Lantern — new keys are generated and future sessions will survive restarts.

---

## Troubleshooting

### Enable verbose logging

Add to `appsettings.json`:

```json
{
  "Logging": {
    "LogLevel": {
      "Lantern": "Debug",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

### Check migration state

```powershell
sqlite3 'D:\Lantern data\data\lantern\lantern.db' "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId;"
```

Replace the database path with its effective absolute path. The output lists the
migrations applied to that database.

### Verify Meilisearch index attributes

```powershell
Invoke-RestMethod -Uri "http://127.0.0.1:7700/indexes/lantern-documents/settings/filterable-attributes" `
    -Headers @{ "Authorization" = "Bearer $env:MEILI_MASTER_KEY" }
```

### Check search index document count

```powershell
Invoke-RestMethod -Uri "http://127.0.0.1:7700/indexes/lantern-documents/stats" `
    -Headers @{ "Authorization" = "Bearer $env:MEILI_MASTER_KEY" }
```

---

## Least-Privilege Process Identity

For production deployments:

- Run Lantern as a dedicated Windows service account (not SYSTEM or Administrator).
- Grant **read** access to all approved crawler source directories.
- Grant **read/write** access to the Lantern data directory (`./data/`), keys directory (`./keys/`), and log directory.
- Grant **read/write** access to the Meilisearch data directory if Meilisearch runs under the same account.
- The account does **not** require write access to crawler source directories — read-only is sufficient for indexing.

Use the [Windows service installation steps](INSTALL.md#windows-service-installation)
for service setup and the [backup guide](backup-recovery.md) before upgrades.

## Legacy layout migration

Stop both Lantern and Meilisearch and back up the legacy data before copying it.
Work under the Lantern service identity to preserve access to secrets. From a new
release installation directory, preview the copy plan before adding the confirmation flag.

```powershell
.\Migrate-Lantern.ps1
# After checking the plan
.\Migrate-Lantern.ps1 -Confirm
```

```bash
./migrate-lantern.sh
# After checking the plan
./migrate-lantern.sh --confirm
```

These scripts copy from the historical layout and preserve the original. For a
custom legacy layout, check the scripts' source/destination arguments and compare
the plan with your stored configuration. Before starting the new installation,
edit all stored absolute paths that still point at the old installation, including
the database, key ring, model, secrets and Meilisearch paths. Confirm login, crawler
profiles and search on the new installation before retiring the old one.
