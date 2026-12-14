#!/usr/bin/env bash
# Run as a regular user inside a disposable desktop VM after installing the package.
set -euo pipefail
test "$(id -u)" -ne 0
app=/opt/purge-linux/Purge.Linux
test -x "$app"
grep -Fx "Exec=$app" /usr/share/applications/purge-linux.desktop
test -s /usr/share/pixmaps/purge-linux.png
sandbox=$(mktemp -d)
export HOME="$sandbox"
mkdir -p "$sandbox/tmp"
export TMPDIR="$sandbox/tmp"
export PURGE_TEST_TRASH=1
export XDG_DATA_HOME="$sandbox/.local/share"
export XDG_CONFIG_HOME="$sandbox/.config"
export XDG_CACHE_HOME="$sandbox/.cache"
cd "$sandbox"
"$app" --self-test
printf 'Purge smoke test\n' > test.txt
gio trash -- "$sandbox/test.txt"
test ! -e test.txt
grep -Fx 'Purge smoke test' "$XDG_DATA_HOME/Trash/files/test.txt"
if [[ -z "${DISPLAY:-}" ]]; then
    if command -v xvfb-run >/dev/null; then
        timeout 360 xvfb-run -a "$app" --capture "$sandbox/shots"
    else
        Xvfb -displayfd 3 -screen 0 1440x900x24 -nolisten tcp 3>display.txt &
        server=$!
        trap 'kill "$server" 2>/dev/null || true' EXIT
        for i in {1..60}; do
            if [[ -s display.txt ]]; then break; fi
            sleep 1
        done
        test -s display.txt
        DISPLAY=":$(cat display.txt)" timeout 360 "$app" --capture "$sandbox/shots"
    fi
else
    timeout 240 "$app" --capture "$sandbox/shots"
fi
for screen in Home HomeLight Cache CacheDetail Dev Large Duplicates Apps AppsList Startup Maintenance Map Recap Settings About; do
    test -s "$sandbox/shots/$screen.png"
done
printf 'PASS — %s\n' "$sandbox/shots"
