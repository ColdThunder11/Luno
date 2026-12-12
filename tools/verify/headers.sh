#!/bin/bash
# Fetches the released headers of the text libraries (FreeType, HarfBuzz,
# Fontconfig, FriBidi) and of Vulkan into a directory of their own: a
# distribution has the runtime libraries and usually not the headers, and the
# layout tests lay the libraries' structures out with a C compiler.
#
#   bash tools/verify/headers.sh        inside WSL or Linux
#
# They land in $LUNO_TEXT_HEADERS (default ~/.cache/luno-headers/src); the
# tests find them there. Only the headers are unpacked: nothing of the sources
# is built or run.
set -u
dir="${LUNO_TEXT_HEADERS:-$HOME/.cache/luno-headers/src}"
mkdir -p "$dir" || exit 1
cd "$dir" || exit 1
fetch() { # file, urls...
    local file="$1"; shift
    [ -f "$file.ok" ] && return 0
    local url
    for url in "$@"; do
        if curl -fsSL --max-time 180 -o "$file.part" "$url"; then
            mv "$file.part" "$file" && touch "$file.ok" && return 0
        fi
    done
    rm -f "$file.part"
    echo "cannot fetch $file" >&2
    return 1
}
fetch freetype.tar.xz \
    https://download.savannah.gnu.org/releases/freetype/freetype-2.13.2.tar.xz \
    https://github.com/freetype/freetype/releases/download/VER-2-13-2/freetype-2.13.2.tar.xz || exit 1
fetch harfbuzz.tar.xz \
    https://github.com/harfbuzz/harfbuzz/releases/download/2.7.4/harfbuzz-2.7.4.tar.xz || exit 1
fetch fontconfig.tar.gz \
    https://www.freedesktop.org/software/fontconfig/release/fontconfig-2.13.94.tar.gz \
    https://www.freedesktop.org/software/fontconfig/release/fontconfig-2.14.2.tar.gz || exit 1
fetch fribidi.tar.bz2 \
    https://github.com/fribidi/fribidi/releases/download/v1.0.8/fribidi-1.0.8.tar.bz2 || exit 1
# The headers of the SDK the Windows layouts were taken from.
fetch vulkan.tar.gz \
    https://github.com/KhronosGroup/Vulkan-Headers/archive/refs/tags/v1.3.211.tar.gz || exit 1
for archive in freetype harfbuzz fontconfig fribidi vulkan; do
    dir_name=$(tar -tf "$archive".tar.{xz,gz,bz2} 2>/dev/null | head -1 | cut -d/ -f1)
    [ -d "$dir_name" ] && continue
    case "$archive" in
        freetype) tar -xf "$archive".tar.xz --wildcards '*/include/*' ;;
        harfbuzz) tar -xf "$archive".tar.xz --wildcards '*/src/*.h' ;;
        fontconfig) tar -xzf "$archive".tar.gz --wildcards '*/fontconfig/*.h' ;;
        fribidi) tar -xjf "$archive".tar.bz2 --wildcards "*/lib/*.h" ;;
        vulkan) tar -xzf vulkan.tar.gz --wildcards '*/include/*' ;;
    esac
done
echo "headers in $dir:"
ls -d */ | sed 's/^/  /'
