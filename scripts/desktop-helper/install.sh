#!/usr/bin/env bash
# Installs the Lantern Desktop Helper for the current Linux user.
#
# Copies lantern-helper to ~/.local/opt/lantern-desktop-helper, links ~/.local/bin/lantern-helper,
# writes ~/.local/share/applications/lantern-desktop-helper.desktop and makes it the
# x-scheme-handler/lantern default with xdg-mime. No root, service, autostart entry or listening
# port is created. Re-running upgrades in place; ~/.config/lantern-desktop-helper is kept.
#
# Options (all optional):
#   --server-id ID --server-url URL [--server-name NAME] [--allow-loopback-http]
#   --root-id CRAWLER_ID --local-root DIR
#   --editor-path /usr/bin/code
#   --prefix DIR            (default: ~/.local/opt/lantern-desktop-helper)
set -euo pipefail

here="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
prefix="${HOME}/.local/opt/lantern-desktop-helper"
bindir="${HOME}/.local/bin"
server_id="" server_url="" server_name="" loopback=0 root_id="" local_root="" editor=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --server-id) server_id="$2"; shift 2 ;;
    --server-url) server_url="$2"; shift 2 ;;
    --server-name) server_name="$2"; shift 2 ;;
    --allow-loopback-http) loopback=1; shift ;;
    --root-id) root_id="$2"; shift 2 ;;
    --local-root) local_root="$2"; shift 2 ;;
    --editor-path) editor="$2"; shift 2 ;;
    --prefix) prefix="$2"; shift 2 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

if [[ "$(id -u)" -eq 0 ]]; then
  echo "warning: run as your desktop user; root is not required and registers the handler for root only." >&2
fi
[[ -f "$here/lantern-helper" ]] || { echo "lantern-helper was not found next to install.sh" >&2; exit 1; }

mkdir -p "$prefix" "$bindir"
tmp="$(mktemp "$prefix/lantern-helper.XXXXXX")"
cp -- "$here/lantern-helper" "$tmp"
chmod 0755 "$tmp"
mv -f -- "$tmp" "$prefix/lantern-helper"
for f in uninstall.sh lantern.svg README.md LICENSE VERSION config.example.json; do
  if [[ -f "$here/$f" ]]; then cp -- "$here/$f" "$prefix/$f"; fi
done
chmod 0755 "$prefix/uninstall.sh" 2>/dev/null || true
ln -sfn -- "$prefix/lantern-helper" "$bindir/lantern-helper"
echo "Installed $prefix/lantern-helper"

helper="$prefix/lantern-helper"
"$helper" register

if [[ -n "$server_id" && -n "$server_url" ]]; then
  args=(trust add --id "$server_id" --url "$server_url")
  if [[ -n "$server_name" ]]; then args+=(--name "$server_name"); fi
  if [[ "$loopback" -eq 1 ]]; then args+=(--allow-loopback-http); fi
  "$helper" "${args[@]}" || echo "warning: server '$server_id' was not added (it may already be trusted)" >&2
fi
if [[ -n "$server_id" && -n "$root_id" && -n "$local_root" ]]; then
  "$helper" root add --server "$server_id" --root-id "$root_id" --path "$local_root" || echo "warning: the local root was not added" >&2
fi
if [[ -n "$editor" ]]; then
  "$helper" editor set --path "$editor" || echo "warning: the editor was not configured" >&2
fi

"$helper" status || true
case ":${PATH}:" in *":${bindir}:"*) ;; *) echo "note: add ${bindir} to PATH to run lantern-helper by name." ;; esac
echo "Lantern Desktop Helper is ready. Configure servers and folders with lantern-helper (see README.md)."
