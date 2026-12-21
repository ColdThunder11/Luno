# 测试与持续集成

本文档介绍 Luno 在 Windows、macOS、Linux（X11 / WSL）上的本地测试方式与 GitHub Actions 持续集成工作流。

## 本地测试脚本

仓库使用自定义测试程序。测试脚本会先构建 Debug 版本，再运行当前平台适用的测试项目。

| 平台 | 命令 | 测试项目数 |
| --- | --- | ---: |
| Windows | `powershell -ExecutionPolicy Bypass -File tools/verify/test.ps1` | 11 |
| macOS | `sh tools/verify/test.sh` | 8 |
| Linux | `sh tools/verify/test.sh` | 9 |

### macOS（Apple Silicon）测试与冒烟验证

在已登录的图形桌面中运行。若同时安装了 Homebrew Formula 和微软官方 SDK，请先用 `dotnet --info` 确认实际使用的 SDK 路径（微软安装包通常位于 `/usr/local/share/dotnet`）：

```sh
# 优先使用微软官方 SDK
export DOTNET_ROOT=/usr/local/share/dotnet
export PATH="$DOTNET_ROOT:$PATH"
dotnet --info

sh tools/verify/test.sh
dotnet build Luno.slnx -c Release
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/Luno.Example

dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/osx-arm64/publish/Luno.Example
```

- 在 Apple M5、macOS 26.7.3、微软 .NET SDK 10.0.405 上，8 个测试项目共 210 项通过；Metal 离屏渐变及毛玻璃场景与 CPU 的最大通道差为 `1/255`；示例的 JIT 和 NativeAOT 版本均通过 Metal 与 CPU 两种模式的窗口检查。
- `macos-smoke.sh` 会检查 AppKit 窗口可见性、内容尺寸、实际渲染器、模拟中文输入提交、四个页面的光栅快照及自动退出。快照由 CPU 绘制，不能用来判断屏幕实际显示效果；系统输入法候选窗、拖放、文件对话框和通知仍需人工交互验证。

### Linux（X11）与 WSL 测试

```bash
# 在有显示服务的 Linux 会话中运行测试（含 Luno.Linux.Tests）
bash tools/verify/test.sh

# 在 WSL 里：从 Windows 侧把源码同步到 Linux 文件系统、构建并测试（WSLg 提供显示）
bash tools/verify/wsl.sh test
```

完整测试还需要 C 编译器、开发头文件和字体，安装清单见 [Linux 工作流](../.github/workflows/linux.yml)。真实输入测试会移动鼠标并发送按键，默认跳过；若要运行，请在专用桌面会话中执行：

```sh
LUNO_X11_INPUT=1 sh tools/verify/test.sh
```

常用调试与测试环境变量：

| 环境变量 | 作用 |
| --- | --- |
| `LUNO_X11_INPUT=1` | 启用会实际移动指针和发送按键的 XTest 真机输入测试 |
| `LUNO_GPU=1` | 允许在 CPU Vulkan 设备（如 lavapipe / llvmpipe）上运行 GPU 路径 |
| `LUNO_SCALE` | 覆盖 DPI 缩放比例 |
| `LUNO_X11_TRACE=1` | 打印 X11 事件轨迹 |
| `LUNO_TEXT_HEADERS` | 指向 `tools/verify/headers.sh` 取回的头文件目录，供结构体布局测试调用本机 C 编译器核对 |

## 持续集成（GitHub Actions）

默认仅 Windows 工作流在推送到 `master` / `main` 或提交 PR 时自动触发；Linux 和 macOS 工作流为按需手动触发（`workflow_dispatch`）：

- **[Windows build and test](../.github/workflows/windows.yml)**（Push / PR 自动触发 + 手动触发）：在 Windows Server 2022 x64 上运行测试、构建 Release 并发布 `win-x64` NativeAOT 示例。没有兼容 Vulkan 设备时跳过需要设备的测试。
- **[Linux build and test](../.github/workflows/linux.yml)**（手动触发）：在 Ubuntu 22.04 x64 上使用 Xvfb 运行测试，再发布 `linux-x64` NativeAOT 示例。默认跳过会接管鼠标和键盘的真实输入测试。
- **[macOS build and test](../.github/workflows/macos.yml)**（手动触发）：在 macOS 15 ARM64 上构建 Debug 和 Release，运行测试及 JIT、NativeAOT 窗口检查。没有 Metal 设备时会发出警告并跳过 GPU 检查，仍运行 CoreText 和 CPU 测试。

macOS 工作流还会检查 ARM64 架构和 `otool -L` 列出的直接依赖，发现非系统库时构建失败。成功后可在运行页下载 `Luno.Example-osx-arm64`（包含保留执行权限的 `tar.gz` 压缩包和 `dependencies.txt`，保留 14 天）。

- **[Pack and release NuGet packages](../.github/workflows/release.yml)**：推送 `v*` 标签或手动触发时，自动执行测试、打包全部 14 个 NuGet 包、执行消费端冒烟验证（含 `LUNO001` 分析器与 NativeAOT 发布），并通过 NuGet Trusted Publishing（`NUGET_USER` 变量 + `NuGet/login@v1`，或 `NUGET_API_KEY` 回退）推送到 nuget.org。
