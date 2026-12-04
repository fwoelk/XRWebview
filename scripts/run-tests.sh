#!/usr/bin/env bash
# Headless Unity tests (no Editor window; the Editor must not have this project open).
# Usage: scripts/run-tests.sh EditMode|PlayMode [test filter, e.g. BrowserPanelApiTests;PanelGeometryTests]
# Failed tests are rerun once: a test that passes on the rerun is reported as flaky, one that fails again as failing.
# Prints only the non-passing tests; full results and logs are in the temp folder it names.
# Exits 1 when a test still fails after the rerun. Overrides: UNITY.
set -u

MODE="${1:?usage: run-tests.sh EditMode|PlayMode [filter]}"
FILTER="${2:-}"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/6000.6.11f1/Unity.app/Contents/MacOS/Unity}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$(mktemp -d)"

run() { # run <label> <filter>
  "$UNITY" -batchmode -nographics -projectPath "$ROOT" -runTests -testPlatform "$MODE" \
    ${2:+-testFilter "$2"} -testResults "$OUT/$1.xml" -logFile "$OUT/$1.log" >/dev/null 2>&1
}

failures() { # failures <xml>: "fullname<TAB>message" per failed test
  python3 -I - "$1" <<'PY'
import sys, xml.etree.ElementTree as ET
for case in ET.parse(sys.argv[1]).iter("test-case"):
    if case.get("result") == "Failed":
        msg = case.findtext("failure/message") or ""
        print(case.get("fullname") + "\t" + " ".join(msg.split())[:200])
PY
}

passes() { # passes <xml>: fullname of each passed test, one per line
  python3 -I - "$1" <<'PY'
import sys, xml.etree.ElementTree as ET
for case in ET.parse(sys.argv[1]).iter("test-case"):
    if case.get("result") == "Passed":
        print(case.get("fullname"))
PY
}

restore() { git -C "$ROOT" restore ProjectSettings/ProjectSettings.asset Assets/Settings/UniversalRenderPipelineGlobalSettings.asset 2>/dev/null; }

run first "$FILTER"
[ -f "$OUT/first.xml" ] || { echo "no test results; see $OUT/first.log" >&2; restore; exit 2; }
failed="$(failures "$OUT/first.xml")"
status=0

if [ -n "$failed" ]; then
  names="$(printf '%s\n' "$failed" | cut -f1 | paste -sd';' -)"
  run rerun "$names"
  still="$( [ -f "$OUT/rerun.xml" ] && failures "$OUT/rerun.xml" )"
  passed="$( [ -f "$OUT/rerun.xml" ] && passes "$OUT/rerun.xml" )"
  # FLAKY only if the rerun really ran the test and it passed; a test the rerun filter did not match (e.g. parameterised names) stays FAILING.
  while IFS=$'\t' read -r name msg; do
    if printf '%s\n' "$passed" | grep -qxF -- "$name"; then
      echo "FLAKY    $name (first run: $msg)"
    elif printf '%s\n' "$still" | cut -f1 | grep -qxF -- "$name"; then
      echo "FAILING  $name: $(printf '%s\n' "$still" | grep -F -- "$name" | cut -f2)"; status=1
    else
      echo "FAILING  $name: not run again, first run: $msg"; status=1
    fi
  done <<< "$failed"
fi

total="$(grep -o '<test-run [^>]*' "$OUT/first.xml" | grep -o 'total="[0-9]*" passed="[0-9]*" failed="[0-9]*"')"
echo "$MODE: $total (first run). Results: $OUT"
restore
exit $status
