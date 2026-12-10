# Lantern Installation Guide

## Linux x64

Verify the checksum and extract the archive on Linux to preserve executable permissions.
Keep the application, bundled Meilisearch, and startup script in the extracted tree.

```bash
version=0.1.0
sha256sum --check "Lantern-${version}-linux-x64.tar.gz.sha256"
mkdir -p lantern
tar -xzf "Lantern-${version}-linux-x64.tar.gz" -C lantern
cd lantern
./start-lantern.sh
```

Set `version` to the release version. The startup script requires Bash, Python 3,
and curl. The glibc-based Linux package needs the distribution's .NET runtime
dependencies, including ICU and OpenSSL. Run it as an account with write access
to the extracted directory.
The first start copies `config/appsettings.example.json` to
`config/appsettings.json`, creates the local Meilisearch credentials, and
prompts for the initial administrator. Edit `config/appsettings.json` to change
local settings. Later launches and template updates preserve that file.
The package includes .NET 10 and Meilisearch. For hybrid search on either platform,
install the optional Granite GGUF model under `models/` in the installation
directory and set `Embedding:Enabled` and `HybridSearch:Enabled` to `true` in
`config/appsettings.json`. The Linux embedding runtime requires the system OpenMP
runtime (`libgomp1` on Debian and Ubuntu).

## Windows x64 System Requirements

| Requirement | Minimum |
|---|---|
| Windows | 10 x64 (build 1903) or Windows 11 x64 |
| RAM | 2 GB (4 GB recommended if using hybrid search) |
| Disk | 2 GB free (plus ~200 MB for the Granite model) |
| PowerShell | 5.1 (included with Windows) |

No additional software — .NET, Java, Node.js, or Docker — is required.

---

## Installation

### 1. Extract the release archive

Extract `Lantern-<version>-win-x64.zip` to a directory where you have write access.
The installation directory itself only needs to be readable by the user running Lantern.

```
C:\Lantern\                 ← installation directory (readable + writable)
  app\Lantern.Web.exe
  bin\meilisearch\meilisearch.exe
  config\appsettings.example.json
  start-lantern.ps1
  reset-admin.ps1
  docs\
```

Persistent data is stored **inside the installation directory** by default:

```
C:\Lantern\
  config\appsettings.json         ← generated on first run
  secrets\meili-master-key.txt    ← generated on first run
  secrets\data-protection\        ← ASP.NET Core Data Protection keys
  data\lantern\lantern.db         ← SQLite database
  data\meilisearch\               ← Meilisearch index data
```

The installation directory must be writable by the user running Lantern.
To use a separate data directory, pass `-DataRoot D:\YourDataPath` on each
Windows launch or `--data-dir /path/to/data` on each Linux launch. Use the
same data directory across launches to keep your database and credentials.

### 2. Open PowerShell in the extracted directory

```powershell
cd C:\Lantern
```

No elevation (Run as Administrator) is required unless you later install the Windows Service.

### 3. Run the startup script

```powershell
.\start-lantern.ps1
```

---

## First-Run Setup

On the first launch, `start-lantern.ps1` performs these steps.

1. Copies and validates the release template `config\appsettings.example.json`
   as `config\appsettings.json`.
2. Runs setup to create the persistent data directories.
3. Generates a cryptographically secure Meilisearch master key and stores it in
   `secrets\` using user-scoped Windows DPAPI.
4. **Prompts you to create the initial administrator account.**

### Administrator Setup

You are prompted for a username and password:

```
  Administrator Setup

    Username (1-80 characters): admin
    Password (5-128 characters): ****
    Confirm password: ****
```

**Username requirements:**
- 1–80 characters
- Must not contain control characters

**Password requirements:**
- 5–128 characters. Choose a strong, unique password.

Setup reads the credentials interactively and stores the password hash in SQLite.

The administrator account is created in SQLite at
`data\lantern\lantern.db` inside the installation directory.
The password is stored as a PBKDF2 hash (HMAC-SHA512, 210,000 iterations).

### After Setup

Lantern starts and waits until the application is ready, then displays the URL:

```
==> Starting Lantern...
    OK   Lantern started (PID 1234).
==> Waiting for Lantern to become ready...

  Lantern is running at: http://127.0.0.1:5000
  Log in with the administrator account you just created.
  Press Ctrl+C to stop.
```

Open the URL in your browser and sign in with the credentials you entered.

---

## Subsequent Launches

After the first run, `.\start-lantern.ps1` starts Lantern without any prompts.
Administrator credentials are not required at startup.

The existing administrator account is preserved on every launch.
No credential regeneration occurs unless you explicitly reset the password.

---

## Windows Service Installation

To run Lantern as a Windows Service (starts automatically with Windows, runs in the
background without a logged-in user):

### Prerequisites

1. Choose a Windows account with permission to log on as a service. Complete
   first-run setup and create the Lantern administrator account **under that same
   Windows account**. The service uses that account to decrypt the DPAPI-protected
   secrets in `secrets\`.
2. Open an elevated (Run as Administrator) PowerShell prompt.

### Install the service

From the Lantern installation directory, in elevated PowerShell:

```powershell
$exe = (Resolve-Path '.\app\Lantern.Web.exe').Path
$serviceAccount = Get-Credential
New-Service -Name 'Lantern' -BinaryPathName ('"{0}" --portable' -f $exe) -DisplayName 'Lantern' -StartupType Automatic -Credential $serviceAccount
Start-Service -Name 'Lantern'
```

### Verify the service is running

```powershell
Get-Service -Name Lantern
```

### View service logs

Lantern writes structured logs to the Windows Event Log and to
`logs\` inside the installation directory when logging is configured.

### Uninstall the service

```powershell
Stop-Service -Name Lantern -Force
sc.exe delete Lantern
```

Application data in the installation directory is not removed by uninstalling the service.

---

## Configuration

The production configuration file is created at `config\appsettings.json` inside the
installation directory during first-run setup. Edit it to change the application URL,
Meilisearch settings, and other options.

The release includes `config\appsettings.example.json` as the first-run
template. Subsequent launches and upgrades preserve `config\appsettings.json`.
To adopt a setting from a newer template, add or update it in your local file.

Changes require a service restart:

```powershell
Restart-Service -Name Lantern
```

See the [configuration reference](configuration.md) and [administration guide](administration.md).

Release builds normally run in `Production`. `Security:RequireHttps` controls
transport independently of the environment. Leave it `false` for the default
loopback HTTP listener or an explicitly configured isolated trusted deployment.
Set it to `true` with a Kestrel HTTPS endpoint or a trusted TLS-terminating proxy
for network access. [HTTPS deployment instructions](security.md#https-deployment)

---

## Signing In

1. Open the URL shown by Lantern (default: `http://127.0.0.1:5000`).
2. Navigate to `/account/login`.
3. Enter the username and password you created during first-run setup.
4. The administration interface is at `/admin`.

The default loopback URL supports administration over HTTP with
`Security:RequireHttps=false`. Use HTTPS for network-accessible installations.
Keep the release environment in `Production` when troubleshooting sign-in.

---

## Administrator Password Recovery

If you lose access to the administrator account, stop Lantern and run the recovery command
under the Lantern account.

```powershell
# Run from the Lantern installation directory
.\reset-admin.ps1
```

On Linux, run `./Lantern.Web admin reset-password --portable` from the installation's
`app/` directory. The command prompts for a password and invalidates existing sessions.
Restart Lantern using the regular launcher or service after it succeeds.

**All other application data is preserved** — crawlers, search categories, job history,
schedules, and Meilisearch indexes are not affected.

For source development password resets, see `docs/development.md` in the repository.

---

## Upgrade

1. Create and verify a [backup](backup-recovery.md) with the old release while it is stopped.
2. Extract the new release to a temporary directory and verify its checksum. Leave it uninitialized.
3. With Lantern stopped, move the existing `app/` and `bin/` aside. Put the new ones in
   the same installation root. Copy the new launchers, scripts, documents, `VERSION`, manifest
   and `config/appsettings.example.json` into place. Preserve `config/appsettings.json`,
   `config/deployment.json`, models, and all persistent data paths. Review the Meilisearch
   version before replacing its binaries and follow its migration procedure if required.
4. Restart under the same account. EF Core applies database migrations at startup.
   Confirm login, check system status, and run a search. For rollback after a schema or
   search-storage update, restore the pre-upgrade backup with the previous release.

For a legacy installation, preview migration from the new installation root with
`Migrate-Lantern.ps1` on Windows or `migrate-lantern.sh` on Linux. See the migration
guidance in the [operations guide](operations.md#legacy-layout-migration).

---

## Backup

Use the [backup and recovery guide](backup-recovery.md) for Windows and Linux commands
and the procedure for restoring to a fresh release directory.

---

## Uninstallation

1. Stop Lantern. For a service, remove its registration with the service manager.
2. Preserve your backup and any external storage you need before removing the installation
   directory. Removing it deletes all data and configuration stored inside it.
