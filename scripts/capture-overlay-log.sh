#!/usr/bin/env bash
# Saves the Overlay line (decode, fps, latencies) that a development build on the Quest logs once a second.
# Usage: scripts/capture-overlay-log.sh [output-file]   (stop with Ctrl-C; default overlay.log in the project folder)
set -euo pipefail
cd "$(dirname "$0")/.."
ADB="/Applications/Unity/Hub/Editor/$(sed -n 's/^m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb"
OUT="${1:-overlay.log}"
"$ADB" logcat -c
echo "Writing the Overlay line to $OUT (Ctrl-C to stop)"
"$ADB" logcat -v time -s Unity | grep --line-buffered "XRChromeWebview overlay" | tee "$OUT"
