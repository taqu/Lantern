#!/usr/bin/env bash
# Lantern startup script for Linux.
# On first run, calls 'Lantern.Web setup' to create directories, generate secrets,
# and provision the initial administrator. Subsequent runs start the server directly.
# Press Ctrl+C to stop.
#
# Usage: ./start-lantern.sh [--data-dir /path/to/data]

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_EXE="$SCRIPT_DIR/app/Lantern.Web"

if [[ ! -x "$APP_EXE" ]]; then
    echo "ERROR: Lantern executable not found or not executable: $APP_EXE" >&2
    exit 1
fi

# Determine data root (can be overridden via --data-dir flag or environment variable).
DATA_ROOT="${LANTERN_DATA_ROOT:-}"
while (( $# > 0 )); do
    case "$1" in
        --data-dir)
            if [[ -z ${2:-} || $2 == --* ]]; then
                echo "ERROR: --data-dir requires a path." >&2
                exit 2
            fi
            DATA_ROOT="$2"
            shift 2
            ;;
        --data-dir=*)
            DATA_ROOT="${1#*=}"
            shift
            ;;
        *)
            echo "ERROR: Unknown option: $1" >&2
            exit 2
            ;;
    esac
done

# ── Deployment mode detection ─────────────────────────────────────────────────
# Portable (default): config and data are beneath this script's directory.
# Legacy:             config is at /etc/lantern (existing installation).
PORTABLE_CONFIG_FILE="$SCRIPT_DIR/config/appsettings.json"
LEGACY_CONFIG_FILE="/etc/lantern/appsettings.json"
LEGACY_MASTER_KEY="/etc/lantern/secrets/meili-master-key.txt"

if [[ -f "$PORTABLE_CONFIG_FILE" ]]; then
    CONFIG_FILE="$PORTABLE_CONFIG_FILE"
    if [[ -z "$DATA_ROOT" ]]; then DATA_ROOT="$SCRIPT_DIR"; fi
elif [[ -f "$LEGACY_CONFIG_FILE" ]]; then
    CONFIG_FILE="$LEGACY_CONFIG_FILE"
    if [[ -z "$DATA_ROOT" ]]; then DATA_ROOT="/var/lib/lantern"; fi
    echo "    WARN Legacy installation detected at /etc/lantern." >&2
    echo "    WARN Run migrate-lantern.sh to move data into this installation directory." >&2
else
    # Fresh install: use portable defaults
    CONFIG_FILE="$PORTABLE_CONFIG_FILE"
    if [[ -z "$DATA_ROOT" ]]; then DATA_ROOT="$SCRIPT_DIR"; fi
fi

# ── First-run detection ───────────────────────────────────────────────────────
if [[ ! -f "$CONFIG_FILE" ]]; then
    echo "==> First-run setup..."
    SETUP_ARGS=(setup --data-dir "$DATA_ROOT")
    (cd "$SCRIPT_DIR/app" && "$APP_EXE" "${SETUP_ARGS[@]}")
    echo
fi

# ── Read application URL from config ─────────────────────────────────────────
LANTERN_URL="http://127.0.0.1:5000"
REQUIRE_HTTPS=false
if [[ -f "$CONFIG_FILE" ]]; then
    URL_VALUE=$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); print(d.get("Urls","").split(";")[0].strip().rstrip("/"))' "$CONFIG_FILE" 2>/dev/null || true)
    if [[ -n "$URL_VALUE" ]]; then
        LANTERN_URL="$URL_VALUE"
    fi
    HTTPS_VALUE=$(python3 -c 'import json,sys; value=json.load(open(sys.argv[1])).get("Security",{}).get("RequireHttps",""); print(str(value).lower())' "$CONFIG_FILE" 2>/dev/null || true)
    if [[ "$HTTPS_VALUE" =~ ^(true|false)$ ]]; then
        REQUIRE_HTTPS="$HTTPS_VALUE"
    fi
fi

# ── Launch Lantern ────────────────────────────────────────────────────────────
echo "==> Starting Lantern..."
START_ARGS=()

(cd "$SCRIPT_DIR/app" && exec "$APP_EXE" "${START_ARGS[@]+"${START_ARGS[@]}"}") &
LANTERN_PID=$!

# ── Graceful shutdown on SIGTERM/SIGINT ──────────────────────────────────────
cleanup() {
    echo
    echo "==> Stopping Lantern (PID $LANTERN_PID)..."
    kill -TERM "$LANTERN_PID" 2>/dev/null || true
    wait "$LANTERN_PID" 2>/dev/null || true
    echo "    Lantern stopped."
}
trap cleanup SIGTERM SIGINT

# ── Wait for readiness ────────────────────────────────────────────────────────
HEALTH_URL="$LANTERN_URL/api/health"
DEADLINE=$(( $(date +%s) + 120 ))
READY=false

while ! $REQUIRE_HTTPS && [[ $(date +%s) -lt $DEADLINE ]]; do
    if ! kill -0 "$LANTERN_PID" 2>/dev/null; then
        echo "ERROR: Lantern process exited unexpectedly." >&2
        exit 1
    fi
    HTTP_STATUS=$(curl -s -o /dev/null -w "%{http_code}" --max-time 3 "$HEALTH_URL" 2>/dev/null || echo "000")
    if [[ "$HTTP_STATUS" =~ ^[2-3] ]]; then
        READY=true
        break
    fi
    sleep 1
done

if $REQUIRE_HTTPS; then
    echo "    When Lantern is ready, open the configured HTTPS endpoint or proxy URL."
else
    echo "    OK   Lantern running at: $LANTERN_URL"
    if ! $READY; then
        echo "    WARN Did not confirm health endpoint within 120 s. Lantern may still be starting."
    fi
fi
echo "    Press Ctrl+C to stop."
echo

# ── Wait for the process to exit ─────────────────────────────────────────────
wait "$LANTERN_PID"
EXIT_CODE=$?
if [[ $EXIT_CODE -ne 0 && $EXIT_CODE -ne 143 ]]; then
    echo "WARN: Lantern exited with code $EXIT_CODE." >&2
fi
