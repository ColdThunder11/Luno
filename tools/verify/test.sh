#!/bin/sh
# Builds the solution and runs the test projects that run on this OS (Linux,
# and macOS). The Windows-only suites (Luno.Vulkan.Tests, Luno.Windows.Tests)
# run from test.ps1.
set -u
root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root" || exit 1
[ -d "$HOME/.dotnet" ] && PATH="$HOME/.dotnet:$PATH"

echo "=== Building Luno.slnx ==="
dotnet build Luno.slnx -c Debug -nologo -v q || exit $?

projects="Luno.Analyzers.Tests Luno.E2E.Tests Luno.Gpu.Tests Luno.Raster.Tests Luno.Reactive.Tests Luno.Scene.Tests Luno.Text.Tests Luno.Ui.Tests Luno.MacOS.Tests"
if [ "$(uname -s)" = "Linux" ] && [ "${LUNO_SKIP_X11:-0}" != "1" ] && [ -d tests/Luno.Linux.Tests ]; then
    projects="$projects Luno.Linux.Tests"
fi

failed=""
for p in $projects; do
    echo
    echo "=== Running $p ==="
    dotnet run --no-build --project "tests/$p/$p.csproj" || failed="$failed $p"
done

echo
if [ -n "$failed" ]; then
    echo "FAILED:$failed"
    exit 1
fi
echo "ALL TEST SUITES PASSED ($(echo $projects | wc -w) projects)."
