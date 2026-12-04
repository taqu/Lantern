# Lantern Desktop Helper

The Lantern Desktop Helper lets an authorized Lantern search result open the original file with a
local application, show it in Explorer or the Linux file manager, open its folder, or open a source
file in Visual Studio Code at the matching line.

It runs only when the browser hands it a `lantern://` link, performs one confirmed action and exits.
It installs no service, starts nothing at login and opens no network port.

## Install

Windows (per user, no administrator rights):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 `
  -ServerId lantern -ServerUrl https://lantern.example.com -ServerName "Office Lantern"
```

`-ExecutionPolicy Bypass` applies to this one process only and does not change the system policy.

Linux (per user, no root):

```bash
./install.sh --server-id lantern --server-url https://lantern.example.com --server-name "Office Lantern"
```

## Approve a local folder

Each Lantern file crawler has a Root ID, shown by the administrator on the crawler details page
together with the exact command. Approve the folder where that root is reachable on this computer:

```text
lantern-helper root add --server lantern --root-id <crawler root id> --path "D:\Shared\Projects"
```

Only files under approved folders can be opened. Network folders (`\\server\share`) also need
`--allow-network`.

## Other commands

```text
lantern-helper status            # registration and configuration
lantern-helper config show       # print the configuration
lantern-helper editor set --path "C:\Program Files\Microsoft VS Code\Code.exe"
lantern-helper log enable        # bounded local diagnostic log
lantern-helper unregister
```

## Uninstall

Run `uninstall.ps1` or `uninstall.sh` from the installation folder. Your configuration is kept
unless you pass `-RemoveConfiguration` / `--remove-configuration`.

`config.example.json` shows the configuration format; the Helper creates its own file and you do
not need to copy the example. See `docs/desktop-helper.md` in the Lantern repository for the full
guide, security model and troubleshooting.
