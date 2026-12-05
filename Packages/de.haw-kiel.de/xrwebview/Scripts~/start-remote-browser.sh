#!/bin/bash
# Starts the Remote Browser (headless Chrome on this laptop) with a localhost-only
# debugging port and a throwaway profile, and bridges that port to a USB-connected
# Quest with `adb reverse`. While Chrome runs, the bridge is checked every few seconds
# and set up again when it is gone (adb drops it when its server restarts or USB
# reconnects). Stops Chrome and removes the bridge on exit (incl. Ctrl-C).
#
# Overrides: CHROME, ADB, PORT, CHECK_SECONDS.
set -u

PORT="${PORT:-9222}"
CHROME="${CHROME:-/Applications/Google Chrome.app/Contents/MacOS/Google Chrome}"
CHECK_SECONDS="${CHECK_SECONDS:-3}"
# Same adb as the Editor that builds the app: an adb of another version restarts the
# adb server, which drops the bridge.
ADB="${ADB:-/Applications/Unity/Hub/Editor/6000.6.11f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb}"

[ -x "$CHROME" ] || { echo "Chrome not found: $CHROME" >&2; exit 1; }
[ -x "$ADB" ] || { echo "adb not found: $ADB" >&2; exit 1; }
if curl -s --max-time 1 "http://127.0.0.1:$PORT/json/version" >/dev/null; then
  echo "Port $PORT is already in use by another Remote Browser." >&2; exit 1
fi

PROFILE="$(mktemp -d "${TMPDIR:-/tmp}/remote-browser.XXXXXX")"
CHROME_PID=""

cleanup() {
  trap '' INT TERM EXIT
  [ -n "$CHROME_PID" ] && kill "$CHROME_PID" 2>/dev/null
  # Chrome's helper processes carry the profile path in their arguments.
  pkill -f -- "--user-data-dir=$PROFILE" 2>/dev/null
  "$ADB" reverse --remove "tcp:$PORT" >/dev/null 2>&1
  rm -rf "$PROFILE"
}
trap 'exit 130' INT
trap 'exit 143' TERM
trap cleanup EXIT

"$CHROME" --headless=new --remote-debugging-address=127.0.0.1 \
  --remote-debugging-port="$PORT" --user-data-dir="$PROFILE" \
  --no-first-run --no-default-browser-check about:blank >/dev/null 2>&1 &
CHROME_PID=$!

for _ in $(seq 1 50); do
  curl -s --max-time 1 "http://127.0.0.1:$PORT/json/version" >/dev/null && break
  kill -0 "$CHROME_PID" 2>/dev/null || { echo "Chrome exited early." >&2; exit 1; }
  sleep 0.2
done
curl -s --max-time 1 "http://127.0.0.1:$PORT/json/version" >/dev/null \
  || { echo "Chrome did not answer on port $PORT." >&2; exit 1; }

if "$ADB" reverse "tcp:$PORT" "tcp:$PORT" >/dev/null 2>&1; then
  echo "adb reverse active for tcp:$PORT."
else
  echo "Warning: adb reverse failed (no Quest connected over USB?). Editor use still works." >&2
fi
echo "Remote Browser on http://127.0.0.1:$PORT (Ctrl-C to stop)."

while kill -0 "$CHROME_PID" 2>/dev/null; do
  # Background sleep plus wait, so Ctrl-C is handled at once.
  sleep "$CHECK_SECONDS" & wait $!
  if ! "$ADB" reverse --list 2>/dev/null | grep -q "tcp:$PORT tcp:$PORT"; then
    "$ADB" reverse "tcp:$PORT" "tcp:$PORT" >/dev/null 2>&1 \
      && echo "adb reverse restored for tcp:$PORT; restart the app on the Quest if it lost the connection."
  fi
done
echo "Chrome exited." >&2
