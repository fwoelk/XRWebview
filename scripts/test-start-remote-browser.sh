#!/bin/bash
# Behavior test for start-remote-browser.sh, using a fake adb that logs its calls and
# keeps its reverse rules in a file (delete the file to simulate adb dropping them).
set -u
set -m  # job control, so background jobs do not ignore SIGINT
DIR="$(cd "$(dirname "$0")" && pwd)"
WORK="$(mktemp -d)"; PORT=19222; fail=0
cat > "$WORK/adb" <<EOT
#!/bin/bash
echo "\$@" >> "$WORK/adb.log"
case "\$1 \$2" in
  "reverse --list") cat "$WORK/rules" 2>/dev/null ;;
  "reverse --remove") rm -f "$WORK/rules" ;;
  reverse*) echo "UsbFfs \$2 \$3" > "$WORK/rules" ;;
esac
EOT
chmod +x "$WORK/adb"
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fail=1; fi; }
chrome_left() { pgrep -f -- "remote-debugging-port=$PORT" >/dev/null; }
listen() { lsof -nP -iTCP:$PORT -sTCP:LISTEN; }

for mode in INT TERM; do
  : > "$WORK/adb.log"
  ADB="$WORK/adb" PORT=$PORT CHECK_SECONDS=0.3 "$DIR/start-remote-browser.sh" >"$WORK/out" 2>&1 &
  S=$!
  for _ in $(seq 1 60); do grep -q reverse "$WORK/adb.log" && break; sleep 0.2; done
  check "$mode: Chrome answers on localhost" "curl -s 127.0.0.1:$PORT/json/version | grep -q webSocketDebuggerUrl"
  check "$mode: adb reverse called" "grep -q 'reverse tcp:$PORT tcp:$PORT' $WORK/adb.log"
  check "$mode: bound to loopback only" "listen | grep -q 127.0.0.1 && ! listen | grep -q '\\*:$PORT'"
  check "$mode: throwaway profile in temp dir" "pgrep -fl -- 'remote-debugging-port=$PORT' | grep -q 'user-data-dir=.*remote-browser\\.'"
  rm -f "$WORK/rules"; sleep 1.5
  check "$mode: dropped adb reverse restored" "grep -q 'tcp:$PORT tcp:$PORT' $WORK/rules"
  kill -$mode $S; wait $S 2>/dev/null; sleep 1
  check "$mode: no Chrome remains" "! chrome_left"
  check "$mode: port closed" "! curl -s --max-time 1 127.0.0.1:$PORT/json/version >/dev/null"
  check "$mode: adb reverse removed" "grep -q 'reverse --remove tcp:$PORT' $WORK/adb.log"
done
rm -rf "$WORK"; exit $fail
