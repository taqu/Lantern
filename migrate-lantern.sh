#!/usr/bin/env bash
# Migrates an existing Lantern installation from the legacy /etc/lantern + /var/lib/lantern
# layout to the portable installation-directory layout.
#
# Original legacy data is preserved. No files are deleted automatically.
#
# Usage:
#   ./migrate-lantern.sh                   # dry-run plan
#   ./migrate-lantern.sh --confirm         # perform the migration
#   ./migrate-lantern.sh --legacy-root /path/to/legacy --confirm

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

LEGACY_ETC="/etc/lantern"
LEGACY_VAR="/var/lib/lantern"
DEST_ROOT="$SCRIPT_DIR"
CONFIRM=false

while (( $# > 0 )); do
    case "$1" in
        --legacy-root)
            if [[ -z ${2:-} || $2 == --* ]]; then
                echo "ERROR: --legacy-root requires a path." >&2; exit 2
            fi
            LEGACY_ETC="$2"; LEGACY_VAR="$2"; shift 2 ;;
        --legacy-root=*)
            val="${1#*=}"; LEGACY_ETC="$val"; LEGACY_VAR="$val"; shift ;;
        --dest-root)
            if [[ -z ${2:-} || $2 == --* ]]; then
                echo "ERROR: --dest-root requires a path." >&2; exit 2
            fi
            DEST_ROOT="$2"; shift 2 ;;
        --dest-root=*)
            DEST_ROOT="${1#*=}"; shift ;;
        --confirm) CONFIRM=true; shift ;;
        *) echo "ERROR: Unknown option: $1" >&2; exit 2 ;;
    esac
done

LEGACY_CONFIG="$LEGACY_ETC/appsettings.json"
LEGACY_SECRETS="$LEGACY_ETC/secrets"
LEGACY_DB="$LEGACY_VAR/database/lantern.db"
LEGACY_MEILI="$LEGACY_VAR/meilisearch"
LEGACY_KEYS="$LEGACY_VAR/keys"
LEGACY_LOGS="$LEGACY_VAR/logs"
LEGACY_BACKUPS="$LEGACY_VAR/backups"

DEST_CONFIG="$DEST_ROOT/config/appsettings.json"
DEST_SECRETS="$DEST_ROOT/secrets"
DEST_DB="$DEST_ROOT/data/lantern/lantern.db"
DEST_MEILI="$DEST_ROOT/data/meilisearch"
DEST_KEYS="$DEST_ROOT/secrets/data-protection"
DEST_LOGS="$DEST_ROOT/logs"
DEST_BACKUPS="$DEST_ROOT/backups"

# ── Helpers ───────────────────────────────────────────────────────────────────

step()  { echo "==> $*"; }
ok()    { echo "    OK   $*"; }
warn()  { echo "    WARN $*" >&2; }
plan()  { echo "    PLAN $*"; }
fail()  { echo; echo "ERROR: $*" >&2; exit 1; }

copy_file() {
    local src="$1" dst="$2"
    [[ -f "$src" ]] || { warn "Source not found, skipping: $src"; return; }
    [[ -f "$dst" ]] && { warn "Destination exists, skipping: $dst"; return; }
    mkdir -p "$(dirname "$dst")"
    cp --preserve=timestamps "$src" "$dst"
    ok "Copied: $(basename "$src")"
}

copy_dir() {
    local src="$1" dst="$2"
    [[ -d "$src" ]] || { warn "Source directory not found, skipping: $src"; return; }
    [[ -d "$dst" ]] && { warn "Destination directory exists, skipping: $dst"; return; }
    mkdir -p "$(dirname "$dst")"
    cp -a "$src" "$dst"
    ok "Copied directory: $(basename "$src")"
}

fix_permissions() {
    local dir="$1"
    [[ -d "$dir" ]] || return
    chmod 700 "$dir"
    find "$dir" -maxdepth 1 -type f -exec chmod 600 {} \;
}

# ── Preflight ─────────────────────────────────────────────────────────────────

step "Migration preflight check..."

[[ -f "$LEGACY_CONFIG" ]] || fail "Legacy configuration not found at: $LEGACY_CONFIG
Specify --legacy-root if the legacy installation is in a different location."

[[ -f "$DEST_CONFIG" ]] && fail "Destination already has a configuration file: $DEST_CONFIG
If this is an initialized portable installation, migration is not needed."

ok "Legacy source (config) : $LEGACY_ETC"
ok "Legacy source (data)   : $LEGACY_VAR"
ok "Destination            : $DEST_ROOT"

# ── Migration plan ────────────────────────────────────────────────────────────

step "Migration plan:"
plan "Configuration  : $LEGACY_CONFIG -> $DEST_CONFIG"
plan "Secrets        : $LEGACY_SECRETS -> $DEST_SECRETS"
plan "Data Protection: $LEGACY_KEYS -> $DEST_KEYS"
plan "Lantern DB     : $LEGACY_DB -> $DEST_DB"
plan "Meilisearch    : $LEGACY_MEILI -> $DEST_MEILI"
plan "Logs           : $LEGACY_LOGS -> $DEST_LOGS  (optional)"
plan "Backups        : $LEGACY_BACKUPS -> $DEST_BACKUPS  (optional)"

if ! $CONFIRM; then
    echo
    echo "Dry-run complete. Add --confirm to perform the migration."
    echo "Ensure Lantern is stopped before running with --confirm."
    exit 0
fi

# ── Perform migration ─────────────────────────────────────────────────────────

[[ ! -e "$LEGACY_DB-wal" ]] || fail "The legacy SQLite WAL is present. Start and cleanly stop the legacy installation before retrying."
for path in "$DEST_SECRETS" "$DEST_DB" "$DEST_MEILI" "$DEST_KEYS"; do
    [[ ! -e "$path" ]] || fail "The migration destination already contains data. Use a fresh extraction."
done
step "Migrating..."

copy_dir  "$LEGACY_SECRETS" "$DEST_SECRETS"
copy_dir  "$LEGACY_KEYS" "$DEST_KEYS"
copy_file "$LEGACY_DB" "$DEST_DB"
copy_dir  "$LEGACY_MEILI" "$DEST_MEILI"
[[ -d "$LEGACY_LOGS" ]]    && copy_dir "$LEGACY_LOGS" "$DEST_LOGS"
[[ -d "$LEGACY_BACKUPS" ]] && copy_dir "$LEGACY_BACKUPS" "$DEST_BACKUPS"

# Restore restrictive permissions on secrets
fix_permissions "$DEST_SECRETS"
fix_permissions "$DEST_KEYS"
copy_file "$LEGACY_CONFIG" "$DEST_CONFIG"

# ── Post-migration guidance ───────────────────────────────────────────────────

echo
step "Migration complete."
ok "Data copied to: $DEST_ROOT"
echo
echo "Next steps:"
echo "  1. Review the paths in the copied configuration before starting Lantern from the destination."
echo "  2. Verify that existing search results, crawlers, and admin login work."
echo
warn "The original legacy data has been preserved at $LEGACY_ETC and $LEGACY_VAR."
warn "Do not delete it until the new installation has been verified."
