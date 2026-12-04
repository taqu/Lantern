# Lantern Desktop Helper

[日本語](desktop-helper.ja.md)

The Lantern Desktop Helper is a small, optional per-user program. With it, a Lantern search result can:

| Action | What happens on your computer |
|--------|-------------------------------|
| **Open Original** | Opens the original file with its default application (for example a PDF viewer or Word). |
| **Reveal in Folder** | Opens Explorer or the file manager with the file selected. |
| **Open Folder** | Opens the folder that contains the file. |
| **Open in Editor** | Opens a text or source file in Visual Studio Code at the matching line. |

Opening the original is **not** a download. Lantern never sends the file to your browser. The Helper
opens the file from its location on your network or disk, using your own Windows or Linux account.
If you can't open that file yourself in Explorer or your file manager, the Helper can't open it either.

The browser-only actions (Preview, Download, Copy Path) keep working without the Helper.

## How it works

1. You click an action in Lantern. The browser asks the Lantern server for a one-time **launch ticket**.
   The server checks that you're allowed to use the action for that document.
2. The browser opens a `lantern://open?...` link. It carries only the server name and the ticket, never
   a file path.
3. The operating system starts the Helper. The Helper checks that it trusts the server, then exchanges
   the ticket for the document description. A ticket works once and expires after about a minute.
4. The Helper maps the document to a folder **you** approved and checks the file. Then it shows a
   confirmation dialog with the server, action, file name and local path.
5. The Helper opens the file only if you choose **Open**. **Cancel** is the default.

The Helper runs only for that one request and then exits. It installs no service, starts nothing at
sign-in, opens no network port and doesn't poll the server.

## Requirements

- Windows 10/11 x64, or Linux x64 with a graphical desktop session (X11 or Wayland).
- On Linux, either `zenity` or `kdialog` for the confirmation dialog. Opening files uses `gio`
  or `xdg-open`, and revealing files uses the freedesktop `FileManager1` D-Bus interface (`gdbus`).
  Most desktops (GNOME, KDE, Xfce, Cinnamon) provide these. Without a dialog tool the Helper
  refuses to act rather than act without confirmation.
- The Lantern administrator must enable desktop integration (see [desktop-integration.md](desktop-integration.md)).
- Visual Studio Code, if you want **Open in Editor**.

The Helper is a self-contained single file and doesn't need the .NET runtime.

## Install

Download `lantern-desktop-helper-<version>-win-x64.zip` or `...-linux-x64.tar.gz` from the release
page, check it against its `.sha256` file and extract it to a temporary folder. The installer copies
the Helper to a permanent per-user location. Don't register the Helper from the extraction folder.

### Windows

```powershell
Get-FileHash .\lantern-desktop-helper-1.0.0-win-x64.zip -Algorithm SHA256   # compare with the .sha256 file
Expand-Archive .\lantern-desktop-helper-1.0.0-win-x64.zip $env:TEMP\lantern-helper
cd $env:TEMP\lantern-helper\lantern-desktop-helper
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 `
    -ServerId lantern -ServerUrl https://lantern.example.com -ServerName "Office Lantern"
```

`-ExecutionPolicy Bypass` applies to this one PowerShell process only. It doesn't change your
system policy. No administrator rights are needed.

The installer:

- copies `lantern-helper.exe` to `%LOCALAPPDATA%\Programs\Lantern Desktop Helper`;
- registers the `lantern:` scheme for the current user under `HKEY_CURRENT_USER\Software\Classes\lantern`;
- optionally trusts the server, approves a folder (`-RootId`, `-LocalRoot`) and sets the editor (`-EditorPath`);
- prints `lantern-helper status`.

### Linux

```bash
sha256sum -c lantern-desktop-helper-1.0.0-linux-x64.tar.gz.sha256
tar -xzf lantern-desktop-helper-1.0.0-linux-x64.tar.gz
cd lantern-desktop-helper
./install.sh --server-id lantern --server-url https://lantern.example.com --server-name "Office Lantern"
```

Run it as your normal desktop user, not as root. The installer:

- copies the Helper to `~/.local/opt/lantern-desktop-helper` and links `~/.local/bin/lantern-helper`;
- writes `~/.local/share/applications/lantern-desktop-helper.desktop` (hidden from menus);
- makes it the `x-scheme-handler/lantern` default with `xdg-mime`, or by editing
  `~/.config/mimeapps.list` when xdg-utils isn't installed;
- optionally trusts the server, approves a folder (`--root-id`, `--local-root`) and sets the editor (`--editor-path`).

## Configure

The configuration is a JSON file only you can write:

| Platform | Location |
|----------|----------|
| Windows | `%LOCALAPPDATA%\Lantern\DesktopHelper\config.json` |
| Linux | `$XDG_CONFIG_HOME/lantern-desktop-helper/config.json` (default `~/.config/...`, mode 600) |

Manage it with commands rather than by editing it. `config.example.json` in the package shows the format.

### Trust a server

```text
lantern-helper trust add --id lantern --url https://lantern.example.com --name "Office Lantern"
```

- `--id` must equal the server's **Server ID**, which your administrator can tell you. It's shown on
  every crawler's details page.
- The address must use `https://`. Plain `http://` is accepted only for `localhost`/loopback, and
  only with `--allow-loopback-http`.
- The Helper uses the operating system's certificate validation. Self-signed certificates are
  never trusted automatically. Install your organization's CA certificate in the OS trust store.
- A `lantern://` link that names a server you haven't trusted is refused.

### Approve a folder

The Lantern server never tells the Helper which local path to open. It only says "file `docs/a.pdf`
under root *R*". You decide where root *R* lives on your computer:

```text
lantern-helper root add --server lantern --root-id 3f2a1c4e-... --path "D:\Shared\Projects"
```

The administrator's crawler details page shows the **Root ID** and the exact command.
Lantern can open only files under approved folders. Network paths (`\\server\share\...`) also need
`--allow-network`. The Helper refuses symbolic links, junctions, alternate data streams, device paths,
reserved Windows names and any `..` traversal. If the file's size or modification time differs from
what Lantern indexed, the confirmation dialog warns you that it changed since indexing.

### Set the editor

```text
lantern-helper editor set --path "C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe"
lantern-helper editor set --path /usr/bin/code
```

Only Visual Studio Code is supported. On Windows, point to `Code.exe`, not the `code.cmd` script.

### Other commands

```text
lantern-helper status        # registration, configuration path, trusted servers
lantern-helper config show   # print the configuration
lantern-helper config path
lantern-helper trust remove --id lantern
lantern-helper root remove --server lantern --root-id 3f2a1c4e-...
lantern-helper editor clear
lantern-helper log enable    # diagnostic log, at most 256 KB, next to config.json
lantern-helper log disable
lantern-helper version
```

Exit codes: 0 success, 1 failed or refused, 2 usage error, 3 cancelled by you, 4 another activation in progress.

## What the Helper refuses

The Helper doesn't run anything you didn't confirm. It also refuses to:

- open executables, scripts, shortcuts and installers (`.exe`, `.bat`, `.ps1`, `.sh`, `.lnk`, `.url`,
  `.desktop`, `.msi`, `.jar`, ...) with their default application. You can still use **Reveal in Folder**
  and **Open Folder** for them;
- open macro-enabled Office files (`.docm`, `.xlsm`, `.pptm`, ...) and slide shows (`.ppsx`) with their default application;
- open files whose content starts like a program (`MZ`, ELF or `#!`), whatever their extension;
- handle a second activation while one is open, so repeated clicks can't stack dialogs;
- follow redirects, send cookies or accept responses larger than 16 KB from the server.

## Browsers

Browsers typically ask before handing a `lantern://` link to the Helper:

- **Edge and Chrome** show "Open Lantern Desktop Helper?". They can remember the choice for the
  Lantern site, but only tick that for your own Lantern server.
- **Firefox** shows an application chooser the first time. Choose the Lantern Desktop Helper.

Lantern requests the ticket and then opens the link. If a browser blocks the second step, the message
under the button offers **Launch again** until the ticket expires. If nothing happens at all, the Helper
probably isn't installed or registered: run `lantern-helper status`.

## Upgrade

Run the new package's installer. It replaces the program and re-registers it, and keeps
`config.json`, so trusted servers, approved folders, the editor and logging settings carry over.
To roll back, run an older package's installer the same way. The configuration format is versioned,
and the Helper refuses a file it doesn't understand rather than guess.

The Helper never downloads or updates itself.

## Uninstall

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Programs\Lantern Desktop Helper\uninstall.ps1"   # keeps config.json
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Programs\Lantern Desktop Helper\uninstall.ps1" -RemoveConfiguration
```

```bash
~/.local/opt/lantern-desktop-helper/uninstall.sh                         # keeps the configuration
~/.local/opt/lantern-desktop-helper/uninstall.sh --remove-configuration
```

Uninstalling removes only registrations the Helper owns. It leaves alone a `lantern:` handler
registered by something else, and any `mimeapps.list` entry that names another program.

## Troubleshooting

| Symptom | Check |
|---------|-------|
| No desktop actions in Lantern | The administrator hasn't enabled desktop integration, the crawler doesn't allow Desktop Helper access, or you aren't signed in. |
| Clicking does nothing | `lantern-helper status`. On Linux also run `xdg-mime query default x-scheme-handler/lantern`. |
| "The server 'x' is not trusted" | `lantern-helper trust add --id x ...` with the server ID from the administrator. |
| "not approved on this computer" | `lantern-helper root add ...` with the Root ID shown by the administrator. |
| "The launch link has expired" / "already been used" | Click the action again. Tickets last about a minute and work once. |
| Warning that the file changed | The file was edited after the last crawl. Line numbers may be off until the next crawl. |
| "could not be reached" | Check the URL in `config show` and the server certificate. Proxies configured in the OS are used. |
| Nothing confirms on Linux | Install `zenity` or `kdialog`. The Helper needs a graphical session. |

`lantern-helper log enable` writes one line per activation with timings and the result, but never the
ticket. Include it when reporting a problem.

## Security summary

- Lantern authorizes each action on the server, and the ticket is useless after one use or a minute.
- The Helper trusts only servers you added, opens only files under folders you approved, and asks you every time.
- Your operating system permissions still apply. The Helper runs with your rights, never elevated.
- Packages are not code-signed. Verify the SHA-256 checksum published with each release.

See also [desktop-integration.md](desktop-integration.md) for administrators and the protocol, and
[security.md](security.md).
