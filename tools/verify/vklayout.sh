#!/bin/bash
# Prints what the C compiler makes of Vulkan's structs on Linux, the Xlib
# surface's among them, to check Luno's against: the numbers wanted in
# tests/Luno.Vulkan.Tests/LayoutTests.cs come from here, and from vklayout.bat
# on Windows.
#
#   bash tools/verify/vklayout.sh        inside WSL or Linux
#
# Needs Vulkan's headers — tools/verify/headers.sh fetches them — and X11's.
set -u
dir="${LUNO_TEXT_HEADERS:-$HOME/.cache/luno-headers/src}"
# The probe includes <vulkan.h>, as from an SDK's Include\vulkan.
include=$(ls -d "$dir"/Vulkan-Headers-*/include/vulkan 2>/dev/null | head -1)
if [ -z "$include" ] && [ -n "${VULKAN_SDK:-}" ] && [ -d "$VULKAN_SDK/include/vulkan" ]; then
    include="$VULKAN_SDK/include/vulkan"
fi
if [ -z "$include" ]; then
    echo "no Vulkan headers: run tools/verify/headers.sh, or set VULKAN_SDK" >&2
    exit 1
fi
work=$(mktemp -d) || exit 1
# shellcheck disable=SC2064
trap "rm -rf '$work'" EXIT
gcc -Wall -DLUNO_XLIB -I"$include" "$(dirname "$0")/vklayout.c" -o "$work/vklayout" || exit 2
"$work/vklayout"
