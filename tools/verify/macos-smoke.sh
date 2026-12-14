#!/bin/sh
# Run from a logged-in macOS session. Pass a built JIT or NativeAOT executable.
set -eu
app=${1:?Pass the path to Luno.Example}
out=$(mktemp -d "${TMPDIR:-/tmp}/luno-smoke.XXXXXX")
echo "Logs and raster snapshots: $out"
for mode in Metal CPU; do
    if [ "$mode" = Metal ] && [ "${LUNO_SKIP_METAL:-0}" = 1 ]; then continue; fi
    set --
    if [ "$mode" = CPU ]; then set -- --cpu; fi
    log="$out/$mode.log"
    # Bound the run even if NSApplication fails to leave its event loop.
    perl -e 'alarm 30; exec @ARGV or die $!' "$app" "$@" --demo "$out/$mode" --log "$log" --exit-after 2500
    cat "$log"
    grep -q '^backend: macos' "$log"
    grep -q '^capabilities: .*Clipboard = True.*FileDialogs = True.*TrayIcon = True' "$log"
    if [ "$mode" = Metal ]; then grep -q 'Metal = True' "$log"; fi
    grep -Eq '^window: visible=True, content=[1-9][0-9]*x[1-9][0-9]*' "$log"
    grep -q '^demo completed: todos=4, done=2' "$log"
    grep -Eq "^closed cleanly: [1-9][0-9]* frames, renderer=$mode " "$log"
    for page in tab0-todo tab1-dialog tab2-vlist tab3-light tab4-table tab4-grid; do
        test -s "$out/$mode/example-$page.png"
    done
done
