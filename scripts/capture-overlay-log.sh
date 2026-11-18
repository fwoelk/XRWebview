#!/usr/bin/env bash
# Saves what a development build on the Quest logs: the Overlay line once a second and the trace lines (one per received
# Frame, shown Frame and Touch event). The first line holds the clock offset (Quest minus laptop, seconds), because the two
# clocks differ by seconds and the trace compares the Remote Browser's Frame capture times with the Quest's receive times.
# Usage: scripts/capture-overlay-log.sh [output-file]   (stop with Ctrl-C; default overlay.log in the project folder)
set -euo pipefail
cd "$(dirname "$0")/.."
ADB="/Applications/Unity/Hub/Editor/$(sed -n 's/^m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb"
OUT="${1:-overlay.log}"

# Median of 9 samples: Quest time minus the laptop time halfway through the adb call.
OFFSET="$(python3 - "$ADB" <<'PY'
import subprocess, sys, time, statistics
samples = []
for _ in range(9):
    t0 = time.time()
    device = float(subprocess.check_output([sys.argv[1], "shell", "date", "+%s.%N"]).decode().strip())
    t1 = time.time()
    samples.append(device - (t0 + t1) / 2)
print("%.3f" % statistics.median(samples))
PY
)"

"$ADB" logcat -c
echo "clock-offset quest-minus-laptop=$OFFSET" | tee "$OUT"
echo "Writing the Overlay and trace lines to $OUT (Ctrl-C to stop)"
"$ADB" logcat -v time -s Unity | grep --line-buffered "XRChromeWebview \(overlay\|trace\)" | tee -a "$OUT"
