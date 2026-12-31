# 打包与各平台发布指南

本文档介绍 Luno 的 NuGet 打包发布、跨平台 NativeAOT 发布与体积裁剪配置，以及 macOS、Linux 平台的运行时依赖和分发注意事项。

## NuGet 本地打包与发布

在仓库根目录运行以下命令，即可一次打包全部 14 个 NuGet 包及其 `.snupkg` 符号包（版本号定义在 [src/Directory.Build.props](../src/Directory.Build.props)，可通过 `-p:Version=...` 覆盖）：

```sh
dotnet pack Luno.slnx -c Release -o artifacts/nupkg
```

推送 `v*` 标签（如 `v0.1.0-preview.1`）或在 GitHub Actions 手动触发 [Pack and release NuGet packages](../.github/workflows/release.yml) 会自动完成测试、打包、消费端冒烟验证（含 `LUNO001` 分析器与 NativeAOT 发布），并通过 **NuGet Trusted Publishing（OIDC，`NuGet/login@v1`）** 换取一次性临时令牌推送到 nuget.org（需在 nuget.org 配置 Trusted Publisher 策略指向 `release.yml`，并在 GitHub 仓库变量中配置 `NUGET_USER`；同时保留 `NUGET_API_KEY` Secret 作为回退）。

## NativeAOT 发布

在目标系统上安装对应工具链，选择该平台的命令执行：

| 平台 | 工具链 | 发布命令 |
| --- | --- | --- |
| Windows x64 | Visual Studio 的 C++ 桌面开发工具 | `dotnet publish examples/Luno.Example -c Release -r win-x64 -p:PublishAot=true` |
| macOS ARM64 | Xcode 命令行工具 | `dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true` |
| Ubuntu x64 | `clang`、`zlib1g-dev` | `dotnet publish examples/Luno.Example -c Release -r linux-x64 -p:PublishAot=true` |

发布产物位于 `examples/Luno.Example/bin/Release/net10.0/<RID>/publish/`。NativeAOT 应用无需用户安装 .NET 运行时，但分发前仍需确认目标平台的原生动态库依赖。

### 裁剪与体积优化

**1. 仅使用 GPU 时裁剪 CPU 回退路径**

只使用 GPU 的应用可通过窗口配置 `.UseGpu()`、`.UseD3D11()`、`.UseVulkan()` 或 `.UseMetal()` 指定后端。若需关闭自动选择渲染器时的 CPU 回退并在裁剪时移除软光栅代码，可在应用项目中加入：

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="Luno.EnableCpuFallback" Value="false" Trim="true" />
</ItemGroup>
```

> 若应用还直接使用了 CPU 渲染功能（例如示例中的光栅快照），相关代码仍会保留。

**2. 体积优先裁剪开关**

Luno 的文本排版走各平台原生引擎，不依赖 .NET ICU 文化表。希望进一步压缩 NativeAOT 单文件体积时，可在应用项目中启用：

```xml
<PropertyGroup>
  <OptimizationPreference>Size</OptimizationPreference>
  <InvariantGlobalization>true</InvariantGlobalization>
  <StackTraceSupport>false</StackTraceSupport>
  <EventSourceSupport>false</EventSourceSupport>
  <DebuggerSupport>false</DebuggerSupport>
  <HttpActivityPropagationSupport>false</HttpActivityPropagationSupport>
  <MetadataUpdaterSupport>false</MetadataUpdaterSupport>
</PropertyGroup>
```

**3. 远程网络图片按需注入**

如需通过 `ImageLoader.FromUrlAsync` 或 `Views.Image("https://...")` 加载远程网络图片，请在应用启动时注册：

```csharp
ImageLoader.UrlFetcher = (url, ct) => httpClient.GetByteArrayAsync(url, ct);
```

框架默认不内置 `HttpClient`，离线应用发布 NativeAOT 时不会引入 `System.Net.Http` / TLS / 加密库。

---

## Windows（x64）

- 需要安装 Visual Studio「使用 C++ 的桌面开发」工作负载（MSVC 链接器与 Windows SDK）。
- 运行时直接加载 System32 下的原生系统库（Win32、IMM32、DirectWrite、WIC、Direct3D 11 / DXGI，回退时使用 Vulkan 1.3 Loader），无需额外打包第三方 DLL。
- 默认优先使用 `Luno.D3D11`；Direct3D 11 不可用时自动回退至 `Luno.Vulkan`，无可用硬件 GPU 时最终回退至 `Luno.Raster` CPU 渲染器（通过 GDI `SetDIBitsToDevice` 上屏）。

---

## macOS（Apple Silicon）

- 推荐用**微软官方 .NET SDK**（默认位于 `/usr/local/share/dotnet`）分发 macOS 版本。
- 实测 Homebrew Formula `dotnet@10` 10.0.404 的发布产物会动态链接 Homebrew 的 OpenSSL 和 Brotli；设置 `LIBRARY_PATH` 可让链接器找到库，但不会消除运行时对非系统库的依赖。
- 若本机同时装有 Homebrew 和官方 SDK，请先切换 `DOTNET_ROOT` 与 `PATH` 并用 `dotnet --info` 确认：

```sh
export DOTNET_ROOT=/usr/local/share/dotnet
export PATH="$DOTNET_ROOT:$PATH"
dotnet --info

dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true
```

发布后建议用以下命令核对产物架构与动态库依赖，确保不引入非系统库：

```sh
app=examples/Luno.Example/bin/Release/net10.0/osx-arm64/publish/Luno.Example
lipo "$app" -verify_arch arm64
otool -L "$app"
```

---

## Linux（X11，实验性）

桌面会话需要 X11，Wayland 用户可通过 XWayland 运行。以下能力依赖发行版及已安装的系统库：

| 能力 | 实现 |
| --- | --- |
| 窗口 / 事件循环 / 上屏 | `libX11` + `libXext`（MIT-SHM 共享内存上屏，不可用时回退 `XPutImage`）；ICCCM / EWMH 窗口管理器协议 |
| 键盘 / 输入法 | XKB 键盘布局、`XIM` 输入法（支持死键与候选窗定位） |
| 文本 | FreeType + Fontconfig；HarfBuzz 整形与逐字形字体回退、FriBidi 双向解析均为软依赖，缺失时退回内建实现 |
| GPU | Vulkan 1.3（`VK_KHR_xlib_surface` 交换链）；无硬件 GPU 时自动回退 CPU 光栅 |
| 图片 | PNG 始终由 Luno 自带解码器解码；JPEG / WebP / GIF / BMP / ICO / TIFF 经 `gdk-pixbuf`（软依赖） |
| 桌面集成 | X11 selection 剪贴板（含 INCR 分块）、XDND 文件拖放、XEmbed 系统托盘、`zenity` / `kdialog` 文件对话框、`notify-send` 通知 |

Debian / Ubuntu 运行依赖与启动命令：

```bash
# 运行依赖（包含可选的文本整形、图片解码和 Vulkan 支持）
sudo apt-get install -y libx11-6 libxext6 libxcursor1 libxrandr2 libxtst6 \
    libfreetype6 libfontconfig1 libharfbuzz0b libfribidi0 libgdk-pixbuf-2.0-0 libvulkan1

# NativeAOT 发布（需 clang 与 zlib1g-dev）
dotnet publish examples/Luno.Example -c Release -r linux-x64 -p:PublishAot=true

# 运行示例
dotnet run --project examples/Luno.Example/Luno.Example.csproj            # Vulkan，无 GPU 时回退 CPU
dotnet run --project examples/Luno.Example/Luno.Example.csproj -- --cpu   # 强制 CPU 光栅
```

### 已知限制

- 仅支持 X11；原生 Wayland 不在当前范围，Wayland 会话请通过 XWayland 运行。
- 文本仅做灰度抗锯齿（无 ClearType / LCD 子像素渲染）；桌面设置的「完整 hinting」按轻度 hinting 处理；输入法的预编辑由输入法服务自行绘制，不是行内预编辑。
- 系统托盘走 XEmbed 协议（不支持 StatusNotifierItem / D-Bus），图标绘制在主题背景色上（无 alpha 通道），没有原生弹出菜单与角标。
- 文件对话框和通知依赖桌面已安装 `zenity` / `kdialog` / `notify-send`；缺失时分别返回 `null` 与 `IsSupported = false`。
- 触摸板平滑滚动、触摸与笔输入不在支持范围。
