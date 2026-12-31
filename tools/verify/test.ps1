# Builds the solution and runs every test project under tests/.
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Push-Location $root
try {
    Write-Host "=== Building Luno.slnx ==="
    dotnet build Luno.slnx -c Debug -nologo -v q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $projects = @(
        "tests/Luno.Analyzers.Tests/Luno.Analyzers.Tests.csproj",
        "tests/Luno.D3D11.Tests/Luno.D3D11.Tests.csproj",
        "tests/Luno.E2E.Tests/Luno.E2E.Tests.csproj",
        "tests/Luno.Gpu.Tests/Luno.Gpu.Tests.csproj",
        "tests/Luno.MacOS.Tests/Luno.MacOS.Tests.csproj",
        # Its live tests need a Linux display, and say they skip themselves here.
        "tests/Luno.Linux.Tests/Luno.Linux.Tests.csproj",
        "tests/Luno.Raster.Tests/Luno.Raster.Tests.csproj",
        "tests/Luno.Reactive.Tests/Luno.Reactive.Tests.csproj",
        "tests/Luno.Scene.Tests/Luno.Scene.Tests.csproj",
        "tests/Luno.Text.Tests/Luno.Text.Tests.csproj",
        "tests/Luno.Ui.Tests/Luno.Ui.Tests.csproj",
        "tests/Luno.Vulkan.Tests/Luno.Vulkan.Tests.csproj",
        "tests/Luno.Windows.Tests/Luno.Windows.Tests.csproj"
    )

    $failed = @()
    foreach ($proj in $projects) {
        Write-Host ""
        Write-Host "=== Running $proj ==="
        dotnet run --no-build --project $proj
        if ($LASTEXITCODE -ne 0) {
            $failed += $proj
        }
    }

    Write-Host ""
    if ($failed.Count -gt 0) {
        Write-Host "FAILED: $($failed -join ', ')"
        exit 1
    }
    Write-Host "ALL TEST SUITES PASSED ($($projects.Count) projects)."
}
finally {
    Pop-Location
}
