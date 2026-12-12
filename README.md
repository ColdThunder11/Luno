# Luno

**Luno** 是一个使用纯 C#（.NET 10，原生支持 **NativeAOT**）编写的桌面 UI 框架（Windows / macOS / Linux），参考 [MyGo](https://github.com/mygo) 的核心架构思想，**零第三方绑定库依赖**——所有 Win32、COM、DirectWrite、IMM32、X11、FreeType、Fontconfig、Vulkan 1.3、`comdlg32` 与 `shell32` 调用均为手写 `[LibraryImport]` / 函数指针绑定。

---

## 核心特性

- **双渲染后端与逐像素对齐**
  - **Vulkan 1.3 GPU 渲染器**（`Luno.Vulkan`）：全屏实例化渲染管线、Oklab 感知均匀渐变、连续曲率超椭圆圆角、外/内柔和阴影、毛玻璃背景模糊（`BackdropBlur` 三遍 GPU 降采样+高斯模糊）、ClearType 亚像素双源混合、以及基于 `Scene.Differ` 的脏矩形局部重绘。
  - **CPU 软光栅渲染器**（`Luno.Raster`）：独立 `ISurfaceRenderer` 后端（`RasterSurfaceRenderer`），多线程分带并行光栅化，与 Vulkan 输出误差 ≤ 1/255，支持无 GPU 环境下自动回退；图片解码统一使用系统原生解码器（Windows WIC / macOS ImageIO / Linux 自带 PNG 解码 + 桌面的 gdk-pixbuf），零第三方依赖。
- **细粒度响应式与保留式 UI 树**
  - **Luno.Reactive**：无毛刺（glitch-free）的 `Signal<T>`、`Memo<T>`、`Effect`、`Owner` 作用域、`Selector` 与 `Store`，视图函数仅执行一次，数据变化只更新绑定节点。
  - **Luno.Ui**：Flexbox 布局（含 `FlexWrap`、`Absolute` 定位、`ZIndex`）、保留式元素树、Tab 焦点遍历、以及丰富的内置控件：
    - 基础控件：`Button`、`PrimaryButton`、`Checkbox`、`Switch`、`Slider`、`ProgressBar`、`Tabs`、`Badge`、`Card`、`ScrollView`、`Show`、`ForEach`
    - 文本与富控件：`TextInput`（单行/密码）、`TextArea`（多行编辑）、`SelectableText`、`Image`、`Canvas`、`VirtualList<T>`（轻松承载 10,000+ 行，仅挂载可见窗口）
    - 浮层系统：`Dialog`（模态毛玻璃弹窗）、`Select`（下拉选择）、`ContextMenu`（右键菜单）、`Tooltip`（悬浮提示）、`Toast`（自动消失通知）
- **原生文本与动画系统**
  - **DirectWrite COM 引擎**（`Luno.Windows`）：完整支持中英文混排、字体回退、彩色 Emoji、ClearType 亚像素光栅化、以及 **IMM32 中文输入法**内联预编辑与候选窗跟随。
  - **FreeType 文本引擎**（`Luno.Linux`）：Fontconfig 字体族/字重/斜体匹配与逐字形字体回退、FreeType 度量与灰度抗锯齿光栅化（4 个水平子像素位置）；HarfBuzz 可用时整形（连字、字距、复杂文字），FriBidi 可用时解析双向文本，否则退回内建的 UAX#14 断行与 UAX#9 隐式规则。
  - **动画系统**：`Easing` 贝塞尔缓动、`Spring` 物理阻尼弹簧（支持中途打断并保留动量）、`FrameClock`（静止自动归零重绘）、`AnimatedFloat` / `AnimatedColor`（Oklab 色彩插值）、`StyleTransition`、`EnterStyle` / `ExitStyle`（离场幽灵动画）与 `ReduceMotion` 无障碍模式。
- **桌面集成**
  - **Windows**：系统剪贴板（Unicode）、原生文件打开/保存对话框（`comdlg32.dll`）、文件拖拽（`WM_DROPFILES`）、系统托盘图标与气泡通知（`shell32.dll`）、以及无边框自定义标题栏（`WM_NCHITTEST` 边缘缩放与拖拽移动）。
  - **Linux（X11）**：剪贴板走 X11 selection（`UTF8_STRING` / `STRING`，含 INCR 分块传输）、文件拖放走 XDND、系统托盘走 XEmbed、文件对话框（`zenity` / `kdialog`）与通知（`notify-send`）调用桌面自带程序，窗口图标与“请求注意”走 EWMH。

---

## 模块结构

| 模块 | 职责 |
| --- | --- |
| `src/Luno.Core` | 基础几何与色彩类型（`Color`、`Rect`、`IntRect`、`Oklab`、System32 DLL 固定） |
| `src/Luno.Reactive` | 细粒度响应式信号图（`Signal` / `Memo` / `Effect` / `Owner` / `Store`） |
| `src/Luno.Scene` | 渲染无关的显示列表（`Scene`、`Op`、`Atlas`、`Differ` 增量脏矩形、阴影与模糊参数） |
| `src/Luno.Text` | 平台无关文本排版、换行、光标、命中测试与选区引擎 |
| `src/Luno.Raster` | 独立 CPU 软光栅渲染后端（`RasterSurfaceRenderer` + 多线程分带光栅化） |
| `src/Luno.Gpu` | GPU 场景合批（`SceneBuilder`）与 224 字节 `GpuInstance` 布局 |
| `src/Luno.Vulkan` | 手写 Vulkan 1.3 渲染器（含内嵌 SPIR-V 着色器、毛玻璃与双源混合） |
| `src/Luno.Metal` | 手写原生 Metal 渲染器（含内嵌 MSL 着色器、毛玻璃、脏矩形与双源混合） |
| `src/Luno.Platform` | 跨平台窗口、表面、输入、剪贴板、文件对话框与托盘抽象接口 |
| `src/Luno.Windows` | Win32 窗口、DirectWrite COM、IMM32 输入法、文件对话框与系统托盘实现 |
| `src/Luno.MacOS` | Cocoa/AppKit 窗口、`NSTextInputClient` 输入法、CoreText 文本与桌面集成 |
| `src/Luno.Linux` | X11 窗口与事件循环（MIT-SHM 上屏、XKB/XIM 输入）、FreeType/Fontconfig/HarfBuzz/FriBidi 文本引擎、自带 PNG 解码器与桌面集成实现 |
| `src/Luno.Ui` | 保留式 UI 框架、Flex 布局、动画引擎、浮层与全套桌面控件 |
| `src/Luno` | 应用入口与静态门面（`App.Run`、`App.NewWindow`、`App.FileDialogs` 等） |

---

## 快速开始

### 环境要求

- Windows 10 / 11 (x64)、macOS（已验证 Apple Silicon）或 Linux（X11）
- [.NET 10 SDK](https://dotnet.microsoft.com/)（Windows 上发布 NativeAOT 需安装 Visual Studio C++ 桌面开发工具链）

### 运行完整示例

```powershell
# macOS 默认使用 Metal，Windows / Linux 使用 Vulkan（无 GPU 时自动回退到 CPU 光栅）
dotnet run --project examples/Luno.Example/Luno.Example.csproj

# 强制使用 CPU 光栅渲染器
dotnet run --project examples/Luno.Example/Luno.Example.csproj -- --cpu
```

### 运行全量单元测试（10 个测试项目）

```powershell
powershell -ExecutionPolicy Bypass -File tools/verify/test.ps1
```

### NativeAOT 原生发布

```powershell
dotnet publish examples/Luno.Example/Luno.Example.csproj -c Release -r win-x64 -p:PublishAot=true
```

纯 GPU 应用若希望在 NativeAOT 发布时完全裁剪掉 `Luno.Raster` CPU 软渲染后端，可在应用 `.csproj` 中关闭自动 CPU 回退开关（或直接在窗口配置中调用 `.UseGpu()` / `.UseVulkan()` / `.UseMetal()`）：

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="Luno.EnableCpuFallback" Value="false" Trim="true" />
</ItemGroup>
```

---

## macOS（Apple Silicon）

在已登录的图形桌面中运行，需 .NET 10 SDK，发布 NativeAOT 还需 Xcode 命令行工具。

```sh
sh tools/verify/test.sh
dotnet build Luno.slnx -c Release
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/Luno.Example

dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/osx-arm64/publish/Luno.Example
```

在 Apple M5、macOS 26.7.3、.NET SDK 10.0.404 上，7 个测试项目共 188 项通过。Metal 离屏渐变及毛玻璃场景与 CPU 的最大通道差为 1/255。JIT 和 NativeAOT 均通过 Metal 与 CPU 两种模式的窗口检查。

脚本检查 AppKit 窗口可见性、内容尺寸、实际渲染器、模拟中文输入提交、四个页面的光栅快照及自动退出。快照由 CPU 绘制，不能用来判断屏幕实际显示效果。系统输入法候选窗、拖放、文件对话框和通知仍需交互验证。

[macOS CI](.github/workflows/macos.yml) 在推送到 `master` / `main`、向这两个分支提交 PR 或手动触发时运行。工作流使用微软官方 .NET 10 SDK，在 macOS 15 ARM64 上执行上述检查。如果系统没有 Metal 设备，工作流会发出警告并跳过 GPU 对比和 Metal 窗口测试，仍运行 CoreText 和 CPU 窗口测试。

CI 会检查 NativeAOT 可执行文件的 ARM64 架构及 `otool -L` 列出的直接依赖，发现非系统库时构建失败。通过后可在 Actions 运行页下载 `Luno.Example-osx-arm64`，其中包含保留可执行权限的 tar.gz 压缩包和 `dependencies.txt`。产物保留 14 天。

使用 Homebrew 版 .NET SDK 时，若链接器找不到 `ssl` 或 `brotli`，确认已安装对应库，在发布命令前加 `LIBRARY_PATH="$(brew --prefix)/lib${LIBRARY_PATH:+:$LIBRARY_PATH}"`。此环境的产物动态依赖 Homebrew OpenSSL 和 Brotli，分发前请用 `otool -L` 核对依赖及目标 macOS 版本。

---

## Linux（X11）

Linux 后端走 **X11**（Wayland 会话经 XWayland 运行），与其它平台一样只依赖系统自带的库、手写绑定：

| 能力 | 实现 |
| --- | --- |
| 窗口 / 事件循环 / 上屏 | `libX11` + `libXext`（MIT-SHM 共享内存上屏，不可用时回退 `XPutImage`）；ICCCM / EWMH 窗口管理器协议 |
| 键盘 / 输入法 | XKB 键盘布局、`XIM` 输入法（支持死键与候选窗定位） |
| 文本 | FreeType + Fontconfig；HarfBuzz 整形与逐字形字体回退、FriBidi 双向解析均为软依赖，缺失时退回内建实现 |
| GPU | Vulkan 1.3（`VK_KHR_xlib_surface` 交换链）；无硬件 GPU 时自动回退 CPU 光栅 |
| 图片 | PNG 始终由 Luno 自带解码器解码；JPEG / WebP / GIF / BMP / ICO / TIFF 经桌面自带的 gdk-pixbuf（软依赖） |
| 桌面集成 | X11 selection 剪贴板（含 INCR 分块）、XDND 文件拖放、XEmbed 系统托盘、`zenity` / `kdialog` 文件对话框、`notify-send` 通知 |

```bash
# Debian / Ubuntu 的运行依赖（开发机上再装对应的 -dev 包和 clang 即可做 NativeAOT 发布）
sudo apt-get install -y libx11-6 libxext6 libxcursor1 libxrandr2 libxtst6 \
    libfreetype6 libfontconfig1 libharfbuzz0b libfribidi0 libgdk-pixbuf-2.0-0 libvulkan1

dotnet run --project examples/Luno.Example/Luno.Example.csproj            # Vulkan，无 GPU 时回退 CPU
dotnet run --project examples/Luno.Example/Luno.Example.csproj -- --cpu   # 强制 CPU 光栅

# 全量测试：Linux 上会多跑 Luno.Linux.Tests 的真机 X11 / 文本 / 图片 / 剪贴板 / 拖放 / 托盘测试
bash tools/verify/test.sh

# 在 WSL 里：从 Windows 侧把源码同步到 Linux 文件系统、构建并测试（WSLg 提供显示）
bash tools/verify/wsl.sh test
```

Linux 上的环境变量：`LUNO_GPU=1` 允许使用 CPU 设备上的 Vulkan（如 lavapipe）；`LUNO_SCALE` 覆盖缩放比例；`LUNO_X11_TRACE=1` 打印 X 事件轨迹；`LUNO_TEXT_HEADERS` 指向 `tools/verify/headers.sh` 取回的头文件目录（布局测试用本机 C 编译器对照系统头文件核对结构体布局）。

**已知限制**

- 仅支持 X11；原生 Wayland 不在本轮范围，Wayland 会话请通过 XWayland 运行。
- 文本只做灰度抗锯齿（无 ClearType / LCD 子像素渲染）；桌面设置的“完整 hinting”按轻度 hinting 处理；输入法的预编辑由输入法服务自己绘制，不是行内预编辑。
- 系统托盘走 XEmbed 协议（不支持 StatusNotifierItem / D-Bus），图标画在主题背景色上（无 alpha 通道），没有原生弹出菜单与角标。
- 文件对话框和通知依赖桌面已安装 `zenity` / `kdialog` / `notify-send`；没有则分别返回 `null` 与 `IsSupported = false`。
- 触摸板平滑滚动、触摸与笔输入不在支持范围。

---

## 最小代码片段

```csharp
using Luno;
using Luno.Ui;
using static Luno.Ui.Views;

var count = State(0);
var openDialog = State(false);
var title = Computed(() => $"当前计数：{count.Value}");

LunoApp.Run("Luno Hello", 640, 420, win => Column(
    Label(title).FontSize(26).Bold(),
    Label("自动选择 DirectWrite / CoreText / FreeType 与 Vulkan / Metal（无 GPU 自动降级 CPU）").Muted(),
    Row(
        PrimaryButton("+1", () => count.Value++),
        Button("打开毛玻璃弹窗", () => openDialog.Value = true),
        Button("切换主题", win.ToggleTheme)
    ).Gap(10),
    Dialog(openDialog, "Luno 弹窗", () => Label("支持 BackdropBlur 毛玻璃与 Esc 关闭。"))
).Padding(24).Gap(16));
```

---

## 路线与文档

- 架构设计与迁移笔记：[docs/PLAN.md](docs/PLAN.md)、[docs/PORTING.md](docs/PORTING.md)
- 当前桌面端已完成 **Windows（Vulkan 1.3 + DirectWrite + Win32，已真机与 NativeAOT 验证）**；同时已实现原生 **macOS（Metal + CoreText + Cocoa/AppKit）** 后端与 [macOS CI](.github/workflows/macos.yml)（已在 Apple M5 上通过 JIT 与 `osx-arm64` NativeAOT 示例验证）。
- **Linux（X11 + FreeType/Fontconfig + Vulkan）** 后端已在 WSLg 下完成真机验证（窗口、输入、文本、图片、Vulkan 交换链、剪贴板、拖放、托盘）；[Linux CI](.github/workflows/linux.yml) 在 Xvfb 下跑全部测试并做 `linux-x64` NativeAOT 发布。

---

## 致谢与许可证

Luno 的响应式架构、显示列表与渲染器设计深受 [MyGo](https://github.com/mygo)（MIT License）启发，并以符合 C# 惯用风格的方式重新实现。

本项目采用 **[MIT License](LICENSE)** 开源。
