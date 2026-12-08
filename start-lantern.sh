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
CONFIG_FILE="$PORTABLE_CONFIG_FILE"
START_ARGS=(--portable)
if [[ ! -e "$PORTABLE_CONFIG_FILE" && -f "$LEGACY_CONFIG_FILE" ]]; then
    CONFIG_FILE="$LEGACY_CONFIG_FILE"
    START_ARGS=()
    echo "    WARN Legacy installation detected at /etc/lantern." >&2
    echo "    WARN Run migrate-lantern.sh to move data into this installation directory." >&2
elif [[ -n "$DATA_ROOT" ]]; then
    LANTERN_STORAGE_ROOT=$(realpath -m -- "$DATA_ROOT")
    export LANTERN_STORAGE_ROOT
fi

# ── Initialize and validate the configuration ────────────────────────────────
if ! command -v python3 >/dev/null; then
    echo "ERROR: Install Python 3 to validate Lantern's configuration." >&2
    exit 1
fi

SETUP_PENDING="$(dirname -- "$CONFIG_FILE")/.setup-pending"
CONFIG_STATUS=$(python3 - "$CONFIG_FILE" "$SETUP_PENDING" <<'PY'
import json
import os
from pathlib import Path
import re
import sys
import tempfile


def fail(message):
    sys.exit(f"ERROR: {message}")


def reject_constant(value):
    raise ValueError(f"Invalid JSON constant: {value}")


def parse(data):
    # Match the application's support for comments and trailing commas.
    text = data.decode("utf-8-sig")
    string = r'"(?:[^"\\]|\\.)*"'
    text = re.sub(string + r"|//[^\r\n]*|/\*[\s\S]*?\*/",
                  lambda match: " " if match[0].startswith("/") else match[0], text)
    text = re.sub(string + r"|,(?=\s*[}\]])",
                  lambda match: "" if match[0] == "," else match[0], text)
    config = json.loads(text, parse_constant=reject_constant)
    if not isinstance(config, dict):
        raise ValueError("Expected a UTF-8 JSON object.")
    return config


config_file, setup_pending = map(Path, sys.argv[1:])
if not os.path.lexists(config_file):
    template = config_file.with_name("appsettings.example.json")
    try:
        contents = template.read_bytes()
        parse(contents)
    except (OSError, ValueError):
        fail(f"Cannot use configuration template '{template}'. Restore a readable, valid UTF-8 JSON template from the release archive.")
    try:
        with tempfile.NamedTemporaryFile(dir=config_file.parent) as staged:
            staged.write(contents)
            staged.flush()
            setup_pending.open("ab").close()
            os.link(staged.name, config_file)
        print(f"    OK   Created initial configuration: {config_file}", file=sys.stderr)
    except OSError:
        fail(f"Cannot create '{config_file}'. Check that the configuration directory is writable and the destination is available.")

try:
    config = parse(config_file.read_bytes())
except (OSError, ValueError):
    fail(f"Cannot read configuration '{config_file}'. Check permissions and correct the UTF-8 JSON before retrying.")


def setting(values, name):
    if isinstance(values, dict):
        return next((value for key, value in values.items() if key.lower() == name.lower()), None)
    return None


urls = setting(config, "Urls")
url = urls.split(";")[0].strip().rstrip("/") if isinstance(urls, str) else ""
https = setting(setting(config, "Security"), "RequireHttps")
print("true" if str(https).lower() == "true" else "false")
print(url or "http://127.0.0.1:5000")
PY
)
REQUIRE_HTTPS=${CONFIG_STATUS%%$'\n'*}
LANTERN_URL=${CONFIG_STATUS#*$'\n'}

if [[ "$CONFIG_FILE" == "$PORTABLE_CONFIG_FILE" && -f "$SETUP_PENDING" ]]; then
    echo "==> First-run setup..."
    if ! (cd "$SCRIPT_DIR/app" && "$APP_EXE" setup --portable); then
        echo "ERROR: Lantern setup failed. Resolve the setup error and rerun this script." >&2
        exit 1
    fi
    rm -- "$SETUP_PENDING"
    echo
fi

# ── Launch Lantern ────────────────────────────────────────────────────────────
echo "==> Starting Lantern..."

(cd "$SCRIPT_DIR/app" && exec "$APP_EXE" "${START_ARGS[@]}") &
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
