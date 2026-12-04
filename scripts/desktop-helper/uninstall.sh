#!/usr/bin/env bash
# Removes the Lantern Desktop Helper for the current Linux user: the Lantern-owned desktop entry
# and x-scheme-handler/lantern association, the installed files and the ~/.local/bin link.
# The configuration is kept unless --remove-configuration is given.
set -euo pipefail

prefix="${HOME}/.local/opt/lantern-desktop-helper"
remove_config=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --remove-configuration) remove_config=1; shift ;;
    --prefix) prefix="$2"; shift 2 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

helper="$prefix/lantern-helper"
config_path=""
if [[ -x "$helper" ]]; then
  config_path="$("$helper" config path 2>/dev/null || true)"
  "$helper" unregister || true
else
  desktop="${XDG_DATA_HOME:-$HOME/.local/share}/applications/lantern-desktop-helper.desktop"
  if [[ -f "$desktop" ]] && grep -q '^X-Lantern-Desktop-Helper=true$' "$desktop"; then
    rm -f -- "$desktop"
    echo "Removed $desktop"
  fi
fi

link="${HOME}/.local/bin/lantern-helper"
if [[ -L "$link" && "$(readlink -- "$link")" == "$helper" ]]; then rm -f -- "$link"; fi
for f in lantern-helper uninstall.sh lantern.svg README.md LICENSE VERSION config.example.json; do rm -f -- "$prefix/$f"; done
rmdir -- "$prefix" 2>/dev/null || true
echo "Removed $prefix"

if [[ -z "$config_path" ]]; then config_path="${XDG_CONFIG_HOME:-$HOME/.config}/lantern-desktop-helper/config.json"; fi
if [[ "$remove_config" -eq 1 ]]; then
  rm -rf -- "$(dirname -- "$config_path")"
  echo "Removed configuration $(dirname -- "$config_path")"
else
  echo "Configuration kept: $config_path (use --remove-configuration to delete it)"
fi
