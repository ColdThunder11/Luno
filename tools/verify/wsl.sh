#!/usr/bin/env bash
# Builds and tests Luno inside WSL (or any Linux box) from the checkout this
# script lives in. When the checkout is on DrvFs (/mnt/...), the sources are
# mirrored to the Linux filesystem first: DrvFs is slow, and its bin/obj would
# be shared with the Windows build.
#
#   bash tools/verify/wsl.sh [command]     (from Git Bash, or inside WSL)
#
#   sync        mirror the sources only
#   build       build the solution
#   test        build, then run the test projects of this OS (tools/verify/test.sh)
#   linux-tests build, then run only Luno.Linux.Tests, on the display $DISPLAY names
#   linux-input-tests  the same, with the live input tests: they lead the
#                 pointer and type on the display, so they run when asked
#   example     run Luno.Example on the CPU renderer for a few seconds
#   shell       open a shell in the mirrored tree
#
# The mirror lives in $LUNO_WSL_DIR (default ~/luno). Artifacts meant for the
# Windows side (screenshots, logs) go to $LUNO_ARTIFACTS when a test takes them,
# which the commands below default to the checkout's .scratch/.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
src_root="$(cd "$here/../.." && pwd -P)"
[ -d "$HOME/.dotnet" ] && export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

# A WSL distro without a systemd user session names an XDG_RUNTIME_DIR that
# does not exist, which the dotnet CLI's first run needs for its named mutex.
if [ -n "${XDG_RUNTIME_DIR:-}" ] && [ ! -d "$XDG_RUNTIME_DIR" ]; then
    XDG_RUNTIME_DIR="$HOME/.cache/xdg-runtime"
    mkdir -p -m 700 "$XDG_RUNTIME_DIR"
    export XDG_RUNTIME_DIR
fi

mirror() {
    local dst="${LUNO_WSL_DIR:-$HOME/luno}"
    mkdir -p "$dst"
    rsync -a --delete --exclude bin/ --exclude obj/ --exclude .git/ --exclude .idea/ \
        --exclude .scratch/ --exclude .vs/ "$src_root/" "$dst/"
    echo "mirrored $src_root -> $dst"
}

case "$src_root" in
    /mnt/*) mirror; root="${LUNO_WSL_DIR:-$HOME/luno}"; artifacts="$src_root/.scratch" ;;
    *) root="$src_root"; artifacts="$root/.scratch" ;;
esac
cd "$root"

case "${1:-test}" in
    sync) ;;
    build) dotnet build Luno.slnx -c Debug -nologo -v q ;;
    test) exec tools/verify/test.sh ;;
    linux-tests)
        dotnet build tests/Luno.Linux.Tests/Luno.Linux.Tests.csproj -c Debug -nologo -v q
        export LUNO_ARTIFACTS="${LUNO_ARTIFACTS:-$artifacts/linux}"
        exec dotnet run --no-build --project tests/Luno.Linux.Tests/Luno.Linux.Tests.csproj ;;
    linux-input-tests)
        # The live tests that lead the pointer and type on the display.
        export LUNO_X11_INPUT=1
        exec bash "$here/wsl.sh" linux-tests ;;
    example)
        dotnet build examples/Luno.Example/Luno.Example.csproj -c Debug -nologo -v q
        exec dotnet run --no-build --project examples/Luno.Example/Luno.Example.csproj -- --cpu --exit-after 4000 --log "${LUNO_ARTIFACTS:-$artifacts}/example.log"
        ;;
    shell) exec "${SHELL:-/bin/bash}" ;;
    *) echo "usage: wsl.sh [sync|build|test|linux-tests|linux-input-tests|example|shell]" >&2; exit 2 ;;
esac
