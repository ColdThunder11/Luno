# Luno

Luno 是用 C# 和 .NET 10 编写的桌面 UI 框架，支持 Windows、macOS 和 Linux，可通过 NativeAOT 发布原生可执行文件。界面用 C# 声明，组件挂载时构建元素树，之后通过 `Signal<T>` 和 `Memo<T>` 更新绑定的节点。

| 平台 | 窗口与输入 | 默认 GPU 后端 | 文本 | 图片 |
| --- | --- | --- | --- | --- |
| Windows | Win32、IMM32 | Vulkan 1.3 | DirectWrite | WIC |
| macOS | AppKit、NSTextInputClient | Metal | CoreText、CoreGraphics | ImageIO |
| Linux | X11、XKB、XIM | Vulkan 1.3 | FreeType、Fontconfig | 内置 PNG 解码器、可选 gdk-pixbuf |

框架的响应式架构和渲染设计参考了 [MyGo](https://github.com/egoist/mygo)。三个平台共用 `Luno.Raster` CPU 光栅后端。默认配置下，GPU 后端不可用时自动回退到 CPU。Luno 手写原生 API 绑定，无需第三方 C# 绑定库。各平台仍需相应的系统库和图形环境。

## 核心功能

- **渲染**　支持 Oklab 渐变、连续圆角、内外阴影、背景模糊和脏矩形重绘。
- **布局与控件**　支持 Flex、Grid、Stack、绝对定位和滚动。内置按钮、表单控件、文本编辑器、虚拟列表、弹窗和浮层。
- **动画**　支持缓动曲线、弹簧动画、样式过渡和进出场动画，可通过 `ReduceMotion` 减少动态效果。
- **桌面集成**　提供剪贴板、文件对话框、拖放、通知和托盘接口。macOS 支持菜单栏图标和 Dock 角标，Linux 的可用功能取决于桌面环境。

## 快速开始

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在仓库根目录运行以下命令。项目的 SDK 版本选择规则见 [global.json](global.json)。

```sh
dotnet build Luno.slnx -c Release
dotnet run --project examples/Luno.Example -c Release --no-build

# 强制使用 CPU 渲染
dotnet run --project examples/Luno.Example -c Release --no-build -- --cpu
```

[完整示例](examples/Luno.Example) 包含任务清单、文本编辑、桌面集成、万行虚拟列表、弹窗和动画。

## 编写界面

在 .NET 10 可执行项目中通过 NuGet 安装主包（或直接引用 [Luno.csproj](src/Luno/Luno.csproj)），将以下代码放入 `Program.cs`。

```sh
dotnet add package Luno --prerelease
```

> 主包 `Luno` 会自动引入全部 13 个模块化子包（`Luno.Core`、`Luno.Reactive`、`Luno.Ui` 与各平台/渲染后端），并在 `analyzers/dotnet/cs/` 内附带 `netstandard2.0` 编译期分析器 `Luno.Analyzers`（兼容 Visual Studio、Rider、VS Code 与 `dotnet build`）。只需单独使用响应式图或软光栅等子模块时，也可单独安装对应子包。

```csharp
using Luno;
using Luno.Ui;
using static Luno.Ui.Views;

LunoApp.Run("Luno Hello", () =>
{
    var count = State(0);
    return Center(
        Column(
            Label(() => $"当前计数：{count.Value}").Title(),
            PrimaryButton("+1", () => count.Value++),
            Button("重置", () => count.Value = 0).Disabled(() => count.Value == 0)
        ).Gap(12)
    );
});
```

### 组件、布局和绑定

- `Build()` 在组件挂载时执行。常用属性可传常量、读取器或表达式，如 `.Width(160)`、`.Width(widthSignal)`（`Signal<float>`）或 `.Width(() => expanded.Value ? 320 : 160)`。在构建函数中把 `.Value` 直接传给静态参数只会读取一次。需要显式读取快照时可用 `.Peek()`。
- `Modifier.Create().Padding(8, 12).Radius(10).Surface()` 可通过 `.Apply(modifier)` 在多个元素上复用。继续调用 `.Padding(16)` 只修改当前元素。可参考 [TodoPage](examples/Luno.Example/Views/TodoPage.cs)。
- `Grid(3, a, b, c).Gap(8)` 按行排列等宽单元格，行高取最高子元素。`Stack(Image(cover).Cover(), Label("标题").Left(16).Bottom(16))` 按声明顺序叠放子元素。已指定尺寸的子元素保留自身尺寸。
- `Provide(state, () => new SettingsPage())` 在子树构建期间提供上下文。组件通过 `Use<AppState>()` 读取最近的同类型值，事件回调应捕获已读取的值。窗口自动提供 `LunoApp.UseWindow()`。无参组件可用 `LunoApp.Create().SystemTheme().Window<HomePage>("应用").Run()`，系统主题在窗口创建时读取。

### 列表更新

`ForEach` 使用稳定且唯一的键。重排保留原节点，同键数据按默认相等比较器判定有变化时重建对应行。带索引的回调收到从零开始的响应式索引。需要在同键数据替换后保留焦点和行内状态时，使用 `ForEachLive`，在绑定中读取最新对象。

```csharp
var users = State(new[] { new { Id = 1, Name = "小林" } });
var list = ForEachLive(users, key: user => user.Id,
    render: (user, index) => Label(() => $"{index.Value + 1}. {user.Value.Name}"),
    empty: () => EmptyState("暂无用户"));
```

### 桌面控件

运行示例后打开[桌面控件](examples/Luno.Example/Views/DesktopPage.cs)页，可以在表格和网格之间切换，尝试多选、框选、调整列宽和编辑名称。示例使用一万条内存记录，拖放只更新状态提示。

```csharp
var rows = State<IReadOnlyList<string>>(["文档", "下载", "音乐"]);
var selected = new SelectionModel<string>();
var columns = new DataGridState<string>(
    new DataColumn<string>("名称", 240, s => Label(s), string.CompareOrdinal));
return DataGrid(rows.Get, s => s, selected, columns).Grow();
```

- `DataGrid` 支持拖动列边界调整宽度、拖动表头重排、Shift 点击追加排序。用 `DataColumn.Visible` 控制列的显隐。可与 `VirtualGrid` 共用 `SelectionModel<TKey>`。实际应用应选用重命名后仍保持唯一的键。
- `VirtualizingPanel` 只挂载可见行和缓冲行，要求固定行高及受限的视口高度。`ScrollController.ScrollIntoView(index)` 可在布局后定位。用 `CollectionView<T>` 对响应式数据快照过滤、排序或分组。
- `TreeView` 按展开状态读取子节点。异步场景可为每个分支持有一个 `AsyncChildren<T>`，将 `expansionChanged` 接到 `SetExpanded`，通过 UI 线程调度器回传结果，并在分支移除时释放。折叠后迟到的结果会被丢弃。
- `SplitView`、`TabView`、`Breadcrumb` 和 `Expander`（可折叠内容面板）可组合导航与参数配置布局。`EditableLabel` 支持双击或 F2 编辑、Enter 提交、Escape 取消，设置 `selectStem: true` 可只选中扩展名前的文本。
- 表单与实时查看控件：
  - `NumberInput` 支持 `Signal<int>` 与 `Signal<double>` 的 `−`/`+` 步进、键盘上下键微调、`[min, max]` 夹紧和单位后缀。
  - `MultiSelect` 提供弹出式多选勾选下拉框；`Select`、`MultiSelect` 及其下拉项均内置单行省略号截断与完整文本悬停提示。
  - `TextArea` 支持 `readOnly` 只读选区查看、`autoFollowBottom` 粘性贴底跟随（适合实时日志，手动上滚自动解除，滚回底部自动恢复）以及视口行裁剪。
  - `LiveImage(image, frameVersion)` 面向高频实时画面/预览流，配合 `Scene.Image.Changed()` 原地复用单张 GPU 纹理，避免反复分配纹理导致泄漏。
- `Command` 可复用于按钮、菜单项和快捷键。`BindCommand` 优先匹配焦点所在的局部范围。`UiTree.FocusManager.Save()` 返回恢复焦点的操作。为让 `Handled` 在事件传递中生效，`KeyEvent` 和 `PointerEvent` 已改为引用类型，依赖值复制的调用方需调整。
- 使用 `Draggable` 和 `DropTarget` 传递应用数据或文件路径，拖动时自动在浮层绘制跟随指针的预览幽灵。文件操作、图像内容与缓存由应用负责，框架只分发拖放事件。
- 交互与生命周期辅助：`.PassThroughPointer()` 可让装饰性覆层穿透指针与拖放命中测试；`.WordWrap()` 控制文本自动换行；应用默认在最后一个窗口关闭时直接退出（且支持 `Ctrl+C`/`SIGTERM` 优雅退出），如需托盘后台常驻请显式调用 `LunoApp.Create().BackgroundResident(...)`。

### 编写自定义控件

应用专属控件（如代码编辑器、ROI 标注画布、波形图等）无需修改 `Luno.Ui`，可直接组合 `new Element(ElementKind.Box)` 与框架公开的自定义控件扩展点实现：

- **自绘与文本排版**：通过 `.OnCustomPaint((scene, el, scale, opacity) => ...)` 直接向 `Luno.Scene.Scene` 写入图元；借助 `el.Tree?.TextSystem` 调用平台原生文本引擎完成排版、`TextSpan` 多色分段着色（`ResolveSpanColor` 二分查找）与按视口范围 `clipTopDip`/`clipBottomDip` 裁剪绘制。
- **按需脏标记**：状态变化后调用 `el.MarkPaintDirty()` 触发单节点重绘，或调用 `el.MarkLayoutDirty()` 触发重新布局。
- **自定义滚动条与滚轮**：使用 `.OnScrollWheel((dx, dy) => ...)` 拦截滚轮增量，并用 `.WithCustomVerticalScroll(metricsProvider, scrollToY)` 接入框架统一的竖向滚动条绘制与拖拽定位。
- **文本输入与 IME**：设置 `el.AcceptsTextInput = true` 并绑定 `.OnKeyDown(...)`、`.OnTextInput(...)`、`.OnTextComposition(...)`、`.OnFocusChanged(...)` 和 `.WithCaretRect(...)`，即可完整支持中文输入法候选窗跟随与剪贴板（`el.Tree.Clipboard`）、定时器（`el.Tree.Clock`）。

```csharp
var canvas = new Element(ElementKind.Box)
    .Focusable(true)
    .Overflow(Overflow.Hidden)
    .OnScrollWheel((dx, dy) => { scrollY = Math.Clamp(scrollY + dy, 0f, maxScroll); el.MarkPaintDirty(); return true; })
    .WithCustomVerticalScroll(() => (contentH, viewH, scrollY), y => { scrollY = y; el.MarkPaintDirty(); })
    .OnCustomPaint((scene, el, scale, opacity) =>
    {
        var ts = el.Tree?.TextSystem;
        // 结合 ts.Layout(..., spans) / ts.Paint(...) 与 scene.Ops 绘制自定义内容
    });
```

### 查询平台能力

从 `OnReady` 开始，在主线程读取 `App.Capabilities`，即可获得当前的 [PlatformCapabilities](src/Luno.Platform/PlatformCapabilities.cs) 快照。例如，打开文件前可以检查 `App.Capabilities.FileDialogs`，缺少文件选择器时提示用户输入路径。

| 属性 | 含义 |
| --- | --- |
| `Clipboard`、`FileDialogs`、`TrayIcon`、`Notifications` | 桌面服务是否可用。Linux 的托盘管理器可能随会话变化，使用前可重新查询 |
| `FileClipboard`、`FileDragSource` | 是否支持文件路径剪贴板、向其他应用拖出文件。目前仅 macOS 后端实现这两项 |
| `Metal`、`Vulkan` | 首次查询时能否获得相应的默认设备，结果会缓存。窗口实际使用的渲染器仍取决于配置和表面创建结果 |
| `NativeImageDecoding` | 是否有系统图片解码器。Linux 缺少 gdk-pixbuf 时仍能解码 PNG |
| `HarfBuzz`、`FriBidi`、`XShm` | Linux 可选的文本整形、双向排版和 X11 共享内存扩展 |

能力检测不会申请通知权限。调用方仍需处理用户取消、系统拒绝或操作失败的情况。

### 编译期检查

通过 NuGet 安装主包 `Luno` 时，分析器 `Luno.Analyzers`（`netstandard2.0` 目标，兼容 Visual Studio、Rider、VS Code 与 `dotnet build`）会随 `analyzers/dotnet/cs/` 自动生效。仓库内源码开发时，示例项目通过 [分析器项目引用](examples/Luno.Example/Luno.Example.csproj) 启用检查；分析器仅在编译期与 IDE 中运行，不参与应用运行。其他源码项目可按相对路径添加同样的 `ProjectReference`，设置 `OutputItemType="Analyzer"` 和 `ReferenceOutputAssembly="false"`。

| 编号 | 检查范围 |
| --- | --- |
| LUNO001 | 常用静态视图参数直接读取响应式值，可用代码修复转换为 Lambda |
| LUNO002 | 返回 Element 的视图函数在 if 条件中直接读取响应式值 |
| LUNO003 | 在 NewEffect 的 Lambda 内构造视图 |
| LUNO004 | 列表使用 Guid.NewGuid() 或 Random.Next 系列方法生成键 |

## 测试与持续集成

仓库使用自定义测试程序。脚本会先构建 Debug 版本，再运行当前平台适用的测试项目。

| 平台 | 命令 | 测试项目数 |
| --- | --- | ---: |
| Windows | `powershell -ExecutionPolicy Bypass -File tools/verify/test.ps1` | 11 |
| macOS | `sh tools/verify/test.sh` | 8 |
| Linux | `sh tools/verify/test.sh` | 9 |

三个工作流都在推送到 `master` 或 `main`、向这两个分支提交 PR 时运行，也可在 GitHub Actions 页面手动触发。

- [Windows build and test](.github/workflows/windows.yml) 在 Windows Server 2022 x64 上运行测试、构建 Release 并发布 `win-x64` NativeAOT 示例。没有兼容 Vulkan 设备时跳过需要设备的测试。
- [Linux build and test](.github/workflows/linux.yml) 在 Ubuntu 22.04 x64 上使用 Xvfb 运行测试，再发布 `linux-x64` NativeAOT 示例。默认跳过会接管鼠标和键盘的真实输入测试。
- [macOS build and test](.github/workflows/macos.yml) 在 macOS 15 ARM64 上构建 Debug 和 Release，运行测试及 JIT、NativeAOT 窗口检查。没有 Metal 设备时会发出警告并跳过 GPU 检查，仍运行 CoreText 和 CPU 测试。

macOS 工作流还会检查 ARM64 架构和 `otool -L` 列出的直接依赖。发现非系统库时构建失败。成功后可在运行页下载 `Luno.Example-osx-arm64`，其中包含保留执行权限的 tar.gz 压缩包和 `dependencies.txt`，保留 14 天。

### 本地打包与 NuGet 发布

仓库根目录运行以下命令即可一次打包全部 14 个 NuGet 包及其 `.snupkg` 符号包（版本号定义在 [src/Directory.Build.props](src/Directory.Build.props)，可通过 `-p:Version=...` 覆盖）：

```sh
dotnet pack Luno.slnx -c Release -o artifacts/nupkg
```

推送 `v*` 标签（如 `v0.1.0-preview.1`）或在 GitHub Actions 手动触发 [Pack and release NuGet packages](.github/workflows/release.yml) 会自动执行测试、打包、消费端冒烟验证（含 `LUNO001` 分析器与 NativeAOT 发布），并在配置 `NUGET_API_KEY` 密钥后推送到 nuget.org。

## NativeAOT 发布

在目标系统上安装对应工具链，选择该平台的命令执行。

| 平台 | 工具链 | 发布命令 |
| --- | --- | --- |
| Windows x64 | Visual Studio 的 C++ 桌面开发工具 | `dotnet publish examples/Luno.Example -c Release -r win-x64 -p:PublishAot=true` |
| macOS ARM64 | Xcode 命令行工具 | `dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true` |
| Ubuntu x64 | clang、zlib1g-dev | `dotnet publish examples/Luno.Example -c Release -r linux-x64 -p:PublishAot=true` |

发布目录为 `examples/Luno.Example/bin/Release/net10.0/<RID>/publish/`。NativeAOT 应用无需用户安装 .NET 运行时，分发时仍需检查原生动态库依赖。

只使用 GPU 的应用可通过窗口配置 `.UseGpu()`、`.UseVulkan()` 或 `.UseMetal()` 指定后端。要关闭自动选择渲染器时的 CPU 回退，可在应用项目中加入以下配置。若应用还直接使用 CPU 渲染功能（如示例的光栅快照），相关代码仍会保留。

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="Luno.EnableCpuFallback" Value="false" Trim="true" />
</ItemGroup>
```

若希望进一步压缩 NativeAOT 可执行文件体积（Luno 文本排版不依赖 .NET ICU 文化表），可在应用项目中添加官方体积优先开关：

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

> 如需通过 `ImageLoader.FromUrlAsync` 或 `Views.Image("https://...")` 加载远程网络图片，请在应用启动时注册 `ImageLoader.UrlFetcher = (url, ct) => httpClient.GetByteArrayAsync(url, ct)`；默认不内置 `HttpClient`，离线应用发布 NativeAOT 时不会引入 `System.Net.Http` / TLS / 加密库。

## macOS（Apple Silicon）

在已登录的图形桌面中运行。若同时安装了 Homebrew Formula 和微软官方 SDK，请用 `dotnet --info` 确认实际使用的 SDK 路径。微软安装包通常位于 `/usr/local/share/dotnet`。

```sh
# 使用微软安装包的默认路径时，可在当前终端优先使用该 SDK
export DOTNET_ROOT=/usr/local/share/dotnet
export PATH="$DOTNET_ROOT:$PATH"
dotnet --info

sh tools/verify/test.sh
dotnet build Luno.slnx -c Release
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/Luno.Example

dotnet publish examples/Luno.Example -c Release -r osx-arm64 -p:PublishAot=true
sh tools/verify/macos-smoke.sh examples/Luno.Example/bin/Release/net10.0/osx-arm64/publish/Luno.Example
```

在 Apple M5、macOS 26.7.3、微软 .NET SDK 10.0.405 上，8 个测试项目共 210 项通过。Metal 离屏渐变及毛玻璃场景与 CPU 的最大通道差为 1/255。示例的 JIT 和 NativeAOT 版本均通过 Metal 与 CPU 两种模式的窗口检查。

脚本检查 AppKit 窗口可见性、内容尺寸、实际渲染器、模拟中文输入提交、四个页面的光栅快照及自动退出。快照由 CPU 绘制，不能用来判断屏幕实际显示效果。系统输入法候选窗、拖放、文件对话框和通知仍需交互验证。

推荐用微软官方 SDK 分发 macOS 版本。实测 Homebrew Formula `dotnet@10` 10.0.404 的发布产物依赖 Homebrew OpenSSL 和 Brotli。设置 `LIBRARY_PATH` 可以帮助链接器找到库，但不会消除运行时依赖。可用以下命令检查发布文件。

```sh
app=examples/Luno.Example/bin/Release/net10.0/osx-arm64/publish/Luno.Example
lipo "$app" -verify_arch arm64
otool -L "$app"
```

## Linux（X11）

桌面会话需要 X11，Wayland 用户可通过 XWayland 运行。以下库和工具的可用性取决于发行版及已安装的软件包。

| 能力 | 实现 |
| --- | --- |
| 窗口 / 事件循环 / 上屏 | `libX11` + `libXext`（MIT-SHM 共享内存上屏，不可用时回退 `XPutImage`）；ICCCM / EWMH 窗口管理器协议 |
| 键盘 / 输入法 | XKB 键盘布局、`XIM` 输入法（支持死键与候选窗定位） |
| 文本 | FreeType + Fontconfig；HarfBuzz 整形与逐字形字体回退、FriBidi 双向解析均为软依赖，缺失时退回内建实现 |
| GPU | Vulkan 1.3（`VK_KHR_xlib_surface` 交换链）；无硬件 GPU 时自动回退 CPU 光栅 |
| 图片 | PNG 始终由 Luno 自带解码器解码；JPEG / WebP / GIF / BMP / ICO / TIFF 经 gdk-pixbuf（软依赖） |
| 桌面集成 | X11 selection 剪贴板（含 INCR 分块）、XDND 文件拖放、XEmbed 系统托盘、`zenity` / `kdialog` 文件对话框、`notify-send` 通知 |

```bash
# Debian / Ubuntu 的运行依赖（包含可选的文本整形、图片解码和 Vulkan 支持）
sudo apt-get install -y libx11-6 libxext6 libxcursor1 libxrandr2 libxtst6 \
    libfreetype6 libfontconfig1 libharfbuzz0b libfribidi0 libgdk-pixbuf-2.0-0 libvulkan1

dotnet run --project examples/Luno.Example/Luno.Example.csproj            # Vulkan，无 GPU 时回退 CPU
dotnet run --project examples/Luno.Example/Luno.Example.csproj -- --cpu   # 强制 CPU 光栅

# 在有显示服务的 Linux 会话中运行测试，包括 Luno.Linux.Tests
bash tools/verify/test.sh

# 在 WSL 里：从 Windows 侧把源码同步到 Linux 文件系统、构建并测试（WSLg 提供显示）
bash tools/verify/wsl.sh test
```

完整测试还需要 C 编译器、开发头文件和字体，安装清单见 [Linux 工作流](.github/workflows/linux.yml)。真实输入测试会移动鼠标并发送按键，默认跳过。若要运行，请在专用桌面会话执行 `LUNO_X11_INPUT=1 sh tools/verify/test.sh`。

`LUNO_GPU=1` 允许使用 CPU 设备上的 Vulkan（如 lavapipe）。

`LUNO_SCALE` 覆盖缩放比例；`LUNO_X11_TRACE=1` 打印 X 事件轨迹。

`LUNO_TEXT_HEADERS` 指向 `tools/verify/headers.sh` 取回的头文件目录（布局测试用本机 C 编译器对照系统头文件核对结构体布局）。

**已知限制**

- 仅支持 X11；原生 Wayland 不在本轮范围，Wayland 会话请通过 XWayland 运行。
- 文本只做灰度抗锯齿（无 ClearType / LCD 子像素渲染）；桌面设置的“完整 hinting”按轻度 hinting 处理；输入法的预编辑由输入法服务自己绘制，不是行内预编辑。
- 系统托盘走 XEmbed 协议（不支持 StatusNotifierItem / D-Bus），图标画在主题背景色上（无 alpha 通道），没有原生弹出菜单与角标。
- 文件对话框和通知依赖桌面已安装 `zenity` / `kdialog` / `notify-send`；没有则分别返回 `null` 与 `IsSupported = false`。
- 触摸板平滑滚动、触摸与笔输入不在支持范围。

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
| `src/Luno.Analyzers` | 可选的 Roslyn 响应式用法检查及代码修复，仅在开发时使用 |
| `src/Luno.Ui` | 保留式 UI 框架、Flex / Grid / Stack 布局、动画引擎、浮层与全套桌面控件 |
| `src/Luno` | 应用入口与静态门面（`App.Run`、`App.NewWindow`、`App.FileDialogs` 等） |

## 设计与许可

- [架构与实现记录](docs/PLAN.md)
- [MyGo 算法移植说明](docs/PORTING.md)

Luno 的响应式系统、显示列表和渲染器借鉴并移植了 [MyGo](https://github.com/egoist/mygo)（MIT）的部分算法。项目采用 [MIT 许可证](LICENSE)。
