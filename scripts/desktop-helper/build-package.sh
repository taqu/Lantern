#!/usr/bin/env bash
# Builds the Lantern Desktop Helper Linux x64 package:
#   <output>/lantern-desktop-helper-<version>-linux-x64.tar.gz (+ .sha256)
# Usage: build-package.sh [version] [source-root] [output-dir]
# HELPER_PUBLISH_DIR=<dir> packages an already published linux-x64 lantern-helper instead.
# The package is independent of the Lantern Server package. It is not code-signed.
set -euo pipefail

tool_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)"
source_root="$(cd -- "${2:-$tool_root}" && pwd)"
version="${1:-$(tr -d '\r\n' < "$source_root/VERSION")}"
output_dir="${3:-$source_root/artifacts/release}"
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Invalid version '$version'" >&2; exit 1; }
commit="$(git -C "$source_root" rev-parse HEAD)"

work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
stage="$work/lantern-desktop-helper"
mkdir -p "$stage" "$output_dir"

publish="${HELPER_PUBLISH_DIR:-}"
if [[ -z "$publish" ]]; then
  echo "==> Publishing lantern-helper (linux-x64, self-contained single file)"
  publish="$work/publish"
  dotnet publish "$source_root/src/Lantern.DesktopHelper/Lantern.DesktopHelper.csproj" \
    --configuration Release --runtime linux-x64 --output "$publish" \
    "-p:Version=$version" "-p:SourceRevisionId=$commit" -p:DebugType=none -nologo
else
  echo "==> Using prebuilt lantern-helper from $publish"
fi

install -m 0755 "$publish/lantern-helper" "$stage/lantern-helper"
install -m 0755 "$source_root/scripts/desktop-helper/install.sh" "$stage/install.sh"
install -m 0755 "$source_root/scripts/desktop-helper/uninstall.sh" "$stage/uninstall.sh"
install -m 0644 "$source_root/scripts/desktop-helper/README.md" "$stage/README.md"
install -m 0644 "$source_root/scripts/desktop-helper/config.example.json" "$stage/config.example.json"
install -m 0644 "$source_root/LICENSE" "$stage/LICENSE"
install -m 0644 "$source_root/src/Lantern.Web/wwwroot/branding/lantern-symbol.svg" "$stage/lantern.svg"
# Reference copy of the desktop entry; install.sh lets the Helper write the real one with its own path.
cat > "$stage/lantern-desktop-helper.desktop.example" <<'EOF'
[Desktop Entry]
Type=Application
Name=Lantern Desktop Helper
Comment=Opens authorized Lantern documents with local applications
Exec="/home/USER/.local/opt/lantern-desktop-helper/lantern-helper" activate %u
Icon=/home/USER/.local/opt/lantern-desktop-helper/lantern.svg
Terminal=false
NoDisplay=true
StartupNotify=false
MimeType=x-scheme-handler/lantern;
X-Lantern-Desktop-Helper=true
EOF
printf '%s' "$version" > "$stage/VERSION"
cat > "$stage/manifest.json" <<EOF
{
  "product": "Lantern Desktop Helper",
  "version": "$version",
  "runtime": "linux-x64",
  "deployment": "self-contained-single-file",
  "commit": "$commit",
  "protocolVersion": 1,
  "signed": false
}
EOF

name="lantern-desktop-helper-$version-linux-x64.tar.gz"
tar --owner=0 --group=0 --numeric-owner -czf "$work/$name" -C "$work" lantern-desktop-helper
(cd "$work" && sha256sum "$name" > "$name.sha256")
mv -f -- "$work/$name" "$work/$name.sha256" "$output_dir/"
printf 'lantern-helper %s bytes, package %s bytes\n' "$(stat -c %s "$stage/lantern-helper")" "$(stat -c %s "$output_dir/$name")"
printf 'Archive: %s/%s\nChecksum: %s/%s.sha256\n' "$output_dir" "$name" "$output_dir" "$name"
