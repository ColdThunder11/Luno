# Luno

<p align="center">
  <img src="assets/luno-icon.png" alt="Luno" width="128" />
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>简体中文</strong>
</p>

Luno 是使用 C# 编写的纯 .NET 响应式桌面 UI 框架，支持 Windows、macOS 和 Linux（X11，实验性），完整支持 NativeAOT。

| 平台 | 窗口与输入 | 默认 GPU 后端 | 文本 | 图片 |
| --- | --- | --- | --- | --- |
| Windows | Win32、IMM32 | Direct3D 11（回退：Vulkan 1.3 → CPU） | DirectWrite | WIC |
| macOS | AppKit、NSTextInputClient | Metal | CoreText、CoreGraphics | ImageIO |
| Linux（实验性） | X11、XKB、XIM | Vulkan 1.3 | FreeType、Fontconfig | 内置 PNG 解码器、可选 gdk-pixbuf |

Luno 手写原生 API 绑定，无需第三方 C# 绑定库。各平台运行时仍需相应的系统库，在 GPU 不可用时也提供了纯 CPU 渲染的方式。

## 核心功能

- **渲染**　支持 Oklab 渐变、连续圆角、内外阴影、背景模糊和脏矩形重绘。
- **布局与控件**　支持 Flex、Grid、Stack、绝对定位和滚动。内置按钮、表单控件、文本编辑器、虚拟列表、弹窗和浮层。
- **动画**　支持缓动曲线、弹簧动画、样式过渡和进出场动画，可通过 `ReduceMotion` 减少动态效果。
- **桌面集成**　提供剪贴板、文件对话框、拖放、通知和托盘接口。macOS 支持菜单栏图标和 Dock 角标。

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
dotnet add package LunoUI --prerelease
```

> 主包 `LunoUI` 会自动引入全部 13 个模块化子包（`LunoUI.Core`、`LunoUI.Reactive`、`LunoUI.Controls` 与各平台/渲染后端），并在 `analyzers/dotnet/cs/` 内附带 `netstandard2.0` 编译期分析器 `Luno.Analyzers`（兼容 Visual Studio、Rider、VS Code 与 `dotnet build`）；C# 命名空间保持简短的 `Luno` / `Luno.Ui`。只需单独使用响应式图或软光栅等子模块时，也可单独安装对应子包。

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
- `Provide(state, () => new SettingsPage())` 在子树构建期间提供上下文。组件通过 `Use<AppState>()` 读取最近的同类型值，事件回调应捕获已读取的值。窗口自动提供 `LunoApp.UseWindow()`。无参组件可用 `LunoApp.Create().SystemTheme().Window<HomePage>("应用").Run()`，窗口会自动跟随系统浅色/深色主题变化。

### 列表更新

`ForEach` 使用稳定且唯一的键。重排保留原节点，同键数据按默认相等比较器判定有变化时重建对应行。带索引的回调收到从零开始的响应式索引。需要在同键数据替换后保留焦点和行内状态时，使用 `ForEachLive`，在绑定中读取最新对象。

```csharp
var users = State(new[] { new { Id = 1, Name = "小林" } });
var list = ForEachLive(users, key: user => user.Id,
    render: (user, index) => Label(() => $"{index.Value + 1}. {user.Value.Name}"),
    empty: () => EmptyState("暂无用户"));
```

### 桌面控件

运行示例后打开[桌面控件](examples/Luno.Example/Views/DesktopPage.cs)页，可以在表格和网格之间切换，尝试多选、框选、调整列宽和编辑名称。完整内置控件列表、表单与实时画面控件、以及外部自定义控件编写方法见 [控件使用指南](docs/controls.md)。

```csharp
var rows = State<IReadOnlyList<string>>(["文档", "下载", "音乐"]);
var selected = new SelectionModel<string>();
var columns = new DataGridState<string>(
    new DataColumn<string>("名称", 240, s => Label(s), string.CompareOrdinal));
return DataGrid(rows.Get, s => s, selected, columns).Grow();
```

- **数据与导航**：内置 `DataGrid`、`VirtualGrid`、`VirtualList`、`VirtualizingPanel`、`CollectionView<T>`、`TreeView`、`SplitView`、`TabView`、`Breadcrumb`、`Expander` 和 `EditableLabel`。
- **表单与实时视图**：内置 `TextInput`、`TextArea`（支持只读与粘性贴底）、`NumberInput`、`Select`、`MultiSelect`、`Switch`、`Checkbox`、`Slider`、`LiveImage`（单纹理复用实时画面）和 `Canvas`。
- **交互与扩展**：提供 `Command`/`BindCommand`、`Draggable`/`DropTarget`（含浮动幽灵预览）、浮层 `Dialog`/`Tooltip`/`Toast`/`ContextMenu`，并公开 `OnCustomPaint`、`Element.Tree`、`UiTree.TextSystem`、`OnScrollWheel`、`WithCustomVerticalScroll` 等自定义控件扩展点。
- **生命周期**：默认最后窗口关闭即退出（支持 `Ctrl+C`/`SIGTERM`），需要托盘后台常驻时可显式调用 `LunoApp.Create().BackgroundResident(...)`。

### 查询平台能力

从 `OnReady` 开始，在主线程读取 `App.Capabilities`，即可获得当前的 [PlatformCapabilities](src/Luno.Platform/PlatformCapabilities.cs) 快照。例如，打开文件前可以检查 `App.Capabilities.FileDialogs`，缺少文件选择器时提示用户输入路径。

| 属性 | 含义 |
| --- | --- |
| `Clipboard`、`FileDialogs`、`TrayIcon`、`Notifications` | 桌面服务是否可用。Linux 的托盘管理器可能随会话变化，使用前可重新查询 |
| `FileClipboard`、`FileDragSource` | 是否支持文件路径剪贴板、向其他应用拖出文件。目前仅 macOS 后端实现这两项 |
| `D3D11`、`Metal`、`Vulkan` | 首次查询时能否获得相应的默认设备，结果会缓存。窗口实际使用的渲染器仍取决于配置和表面创建结果 |
| `NativeImageDecoding` | 是否有系统图片解码器。Linux 缺少 gdk-pixbuf 时仍能解码 PNG |
| `HarfBuzz`、`FriBidi`、`XShm` | Linux 可选的文本整形、双向排版和 X11 共享内存扩展 |

能力检测不会申请通知权限。调用方仍需处理用户取消、系统拒绝或操作失败的情况。

### 编译期检查

通过 NuGet 安装主包 `LunoUI` 时，分析器 `Luno.Analyzers`（`netstandard2.0` 目标，兼容 Visual Studio、Rider、VS Code 与 `dotnet build`）会随 `analyzers/dotnet/cs/` 自动生效。仓库内源码开发时，示例项目通过 [分析器项目引用](examples/Luno.Example/Luno.Example.csproj) 启用检查；分析器仅在编译期与 IDE 中运行，不参与应用运行。其他源码项目可按相对路径添加同样的 `ProjectReference`，设置 `OutputItemType="Analyzer"` 和 `ReferenceOutputAssembly="false"`。

| 编号 | 检查范围 |
| --- | --- |
| LUNO001 | 常用静态视图参数直接读取响应式值，可用代码修复转换为 Lambda |
| LUNO002 | 返回 Element 的视图函数在 if 条件中直接读取响应式值 |
| LUNO003 | 在 NewEffect 的 Lambda 内构造视图 |
| LUNO004 | 列表使用 Guid.NewGuid() 或 Random.Next 系列方法生成键 |

## 测试、持续集成与发布

- **测试与持续集成**：Windows / macOS / Linux（含 WSL）本地测试脚本、调试环境变量与 GitHub Actions 工作流说明见 [测试与持续集成](docs/testing-ci.md)。
- **打包与各平台发布**：NuGet 打包发布、Windows / macOS / Linux NativeAOT 发布与体积裁剪配置，以及 macOS 分发校验与 Linux（X11）依赖和限制见 [打包与各平台发布指南](docs/publishing.md)。

## 模块结构

| 模块 | 职责 |
| --- | --- |
| `src/Luno.Core` | 基础几何与色彩类型（`Color`、`Rect`、`IntRect`、`Oklab`、System32 DLL 固定） |
| `src/Luno.Reactive` | 细粒度响应式信号图（`Signal` / `Memo` / `Effect` / `Owner` / `Store`） |
| `src/Luno.Scene` | 渲染无关的显示列表（`Scene`、`Op`、`Atlas`、`Differ` 增量脏矩形、阴影与模糊参数） |
| `src/Luno.Text` | 平台无关文本排版、换行、光标、命中测试与选区引擎 |
| `src/Luno.Raster` | 独立 CPU 软光栅渲染后端（`RasterSurfaceRenderer` + 多线程分带光栅化） |
| `src/Luno.Gpu` | GPU 场景合批（`SceneBuilder`）与 224 字节 `GpuInstance` 布局 |
| `src/Luno.D3D11` | 手写 Windows Direct3D 11 渲染器（含内嵌 DXBC SM5.0 着色器、毛玻璃、脏矩形与 ClearType 双源混合） |
| `src/Luno.Vulkan` | 手写 Vulkan 1.3 渲染器（含内嵌 SPIR-V 着色器、毛玻璃与双源混合） |
| `src/Luno.Metal` | 手写原生 Metal 渲染器（含内嵌 MSL 着色器、毛玻璃、脏矩形与双源混合） |
| `src/Luno.Platform` | 跨平台窗口、表面、输入、剪贴板、文件对话框与托盘抽象接口 |
| `src/Luno.Windows` | Win32 窗口、DirectWrite COM、IMM32 输入法、文件对话框与系统托盘实现 |
| `src/Luno.MacOS` | Cocoa/AppKit 窗口、`NSTextInputClient` 输入法、CoreText 文本与桌面集成 |
| `src/Luno.Linux` | X11 窗口与事件循环（MIT-SHM 上屏、XKB/XIM 输入）、FreeType/Fontconfig/HarfBuzz/FriBidi 文本引擎、自带 PNG 解码器与桌面集成实现 |
| `src/Luno.Analyzers` | 可选的 Roslyn 响应式用法检查及代码修复，仅在开发时使用 |
| `src/Luno.Ui` | 保留式 UI 框架、Flex / Grid / Stack 布局、动画引擎、浮层与全套桌面控件 |
| `src/Luno` | 应用入口与静态门面（`App.Run`、`App.NewWindow`、`App.FileDialogs` 等） |

## 文档与许可

- [控件使用指南](docs/controls.md)
- [测试与持续集成](docs/testing-ci.md)
- [打包与各平台发布指南](docs/publishing.md)
- [开发与设计规则](docs/rule.md)

Luno 的响应式系统、显示列表和渲染器借鉴并移植了 [MyGo](https://github.com/egoist/mygo)（MIT）的部分算法，详见 [第三方许可声明](THIRD-PARTY-NOTICES.md)。项目采用 [MIT 许可证](LICENSE)。
