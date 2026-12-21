# Luno 方案稿

Luno 是纯 C# 的桌面 UI 框架，思路对齐 MyGo：视图函数只跑一次，生成保留式元素树，
状态靠细粒度信号驱动，界面由框架自己画到 GPU。Windows 先行，平台层可替换，
Linux（X11）后端就接在这层抽象上（见 M9）。

## 约束

- .NET 10，兼容 NativeAOT。
- 桌面渲染后端只有 Vulkan 和 CPU 渲染器（专注原生桌面，不含 Web/WebAssembly 目标）。
- 不用任何第三方绑定库，Win32、COM、X11、Vulkan 的绑定全部手写。
- 文本走系统引擎（Windows 上是 DirectWrite，Linux 上是 FreeType + Fontconfig），绑定同样手写。
- 除图形后端和系统文本引擎外，其余全部自研。

## 边界假设

1. 窗口、消息循环、键盘、输入法、剪贴板这类系统服务必须经过 user32 和 imm32。
   它们和 Vulkan、DirectWrite 一样属于平台能力，绑定手写。
2. CPU 渲染器在 Windows 上用 GDI 的 `SetDIBitsToDevice` 上屏，只做像素搬运，
   不用 GDI 画任何图形或文字。MyGo 也是这样做的。
3. Linux 上这类系统服务经过 Xlib 及其扩展，同窗口管理器、剪贴板、拖放、托盘宿主之间
   按 ICCCM / EWMH / XDND / XEmbed 协议对话，同样属于平台能力，绑定手写。
4. CPU 渲染器在 Linux 上用 MIT-SHM 的 `XShmPutImage` 上屏（扩展不可用时退回 `XPutImage`），
   同样只做像素搬运。

## 项目结构

| 项目 | 职责 | 对应 MyGo 源码 |
|---|---|---|
| `Luno.Core` | 领域值类型：`Rect`、`IntRect`、`Color`；向量和矩阵用 `System.Numerics` | 分散在各处 |
| `Luno.Reactive` | 信号图 | `internal/reactive` |
| `Luno.Scene` | 保留式显示列表、字形图集、脏矩形 | `internal/scene` |
| `Luno.Gpu` | 实例与批次构建，后端无关 | `internal/gpu` 顶层 |
| `Luno.Raster` | CPU 渲染器 | `internal/raster` |
| `Luno.Vulkan` | 手写 Vulkan 绑定和渲染后端 | `internal/gpu/vulkan` |
| `Luno.Text` | 排版、光标、选择的平台无关部分 | `internal/text` 可移植部分 |
| `Luno.Platform` | 平台抽象接口 | `internal/platform` |
| `Luno.Windows` | Win32 窗口、输入、输入法，以及 DirectWrite 引擎 | `internal/windows`、`dwrite_windows.go` |
| `Luno.Linux` | X11 窗口、事件循环、上屏、输入与输入法，FreeType / Fontconfig 文本引擎，图片解码与桌面集成 | 未对照 |
| `Luno.Ui` | 元素树、样式、布局、控件 | `ui` |
| `Luno` | 应用入口 | 根包 |
| `tools/Luno.ShaderBuild` | 开发期调用 Vulkan SDK 的 `glslangValidator` 将 GLSL 4.50 编译成 SPIR-V（`fragmentDual` 用 Myers 词级差分压缩）；产物 `.spv`/`.delta` 提交入库并嵌入程序集，保证无 SDK 环境可正常构建与 NativeAOT 发布 | `vulkan/gen.go` |
| `tools/verify` | 核对工具：批量跑测试（`test.ps1`，Linux / macOS 上是 `test.sh`）；截取窗口画面（`shot.ps1`）；让 C 编译器打印结构体布局与常量、核对 C# 侧的声明（`vklayout.c`、`xlayout.c`、`textlayout.c`）；取回这些库的官方头文件（`headers.sh`）；在 WSL 里构建与测试（`wsl.sh`） | 无 |

依赖方向自上而下：`Luno.Ui` 只引用接口和算法库，不引用任何平台实现；
`Luno.Gpu` 只引用 `Luno.Core` 和 `Luno.Scene`，不反向引用 `Luno.Raster`；
`Luno.Vulkan` 和 `Luno.Windows` 互不引用；应用入口 `Luno` 按平台接入 `Luno.Windows` / `Luno.MacOS` / `Luno.Linux`
（构建常量 `LUNO_WINDOWS` / `LUNO_MACOS` / `LUNO_LINUX`），平台实现因此可替换。

移植时先用 .NET 标准库，没有替代的才自己写，细则见 [PORTING.md](PORTING.md)。

## 关键设计

### 绑定层

- DLL 导出用 `[LibraryImport]`，封送代码在编译期生成。
- Vulkan 照 MyGo 的 `vk.go` 移植：`vulkan-1.dll`（Linux 上是 `libvulkan.so.1`）只导出 `vkGetInstanceProcAddr`，
  其余函数按名字取成类型化函数指针；结构体按 64 位 C 布局声明，每个结构体的大小都有测试，
  期望值来自 `tools/verify/vklayout.c`（C 编译器对着 Vulkan 头文件算出来的 `sizeof` 和 `offsetof`；
  Windows 上是 MSVC，Linux 上是 gcc，入口 `vklayout.bat` / `vklayout.sh`）。
- X11（含 Xext、Xcursor、XRandr、XTest）与 FreeType、Fontconfig、HarfBuzz、FriBidi 的绑定同样手写，
  布局用同一办法核对（`xlayout.c`、`textlayout.c`，头文件由 `headers.sh` 取回）。
  Xlib 的变参函数（`XCreateIC`、`XSetICValues`）按调用点固定的参数个数声明。
- 系统 DLL 一律从 System32 加载，不经搜索路径；Linux 上按 soname（`libX11.so.6` 这类）交给动态链接器。
- COM 用手写 vtable 结构加函数指针。原生回调用 `[UnmanagedCallersOnly]` 静态方法，
  靠句柄查表找回对象。

### 渲染管线

场景 → 实例与批次 → Vulkan，与 MyGo 相同。每个绘制操作是一个实例化 quad，
片元着色器用有符号距离算覆盖率。

MyGo 的 Vulkan 后端只在 Linux 上走 DMA-BUF，Windows 需要新写一条交换链上屏路径。
Luno 的这条路径（`Luno.Vulkan/Swapchain/VulkanSwapchain.cs`）现在对着 Win32 窗口（`VK_KHR_win32_surface`）
和 X11 窗口（`VK_KHR_xlib_surface`）都能建 surface，交换链与后备图的做法两边相同。
交换链图像的内容不保证保留，所以维护**一张**持久离屏后备图像：
每帧脏矩形增量画进这张后备图像，再经同队列管线屏障拷贝到当前获取到的交换链图像。
相比「每张交换链图配一张后备图」，单张持久后备图无需按缓冲数倍增显存，也不必维护多帧历史脏区合并。

### 文本

MyGo 的引擎接口只有 12 个方法，在 DirectWrite 所在的位置换成手写绑定的 C# 实现。
Linux 上同一个接口由 FreeType + Fontconfig 实现（HarfBuzz 整形、FriBidi 双向是可选依赖）。
排版、光标、选择这些约 4,000 行平台无关逻辑直接移植。

### 平台抽象

照 MyGo 的做法：一个必需接口加若干可选能力接口，表面层很薄
（取原生句柄、请求帧、提交像素、输入法状态、剪贴板、文件对话框、系统托盘）。

架构约束：

1. 帧靠 `RequestFrame` 按需请求、靠事件回调交付，静止时 0 帧开销；`App.Run` 在事件循环结束时由阻塞式后端自行释放。
2. CPU 渲染器的线程池做成可替换（保留单线程和多线程分带执行器）。
3. 渲染后端通过工厂注册，`Luno.Ui` 里不写死 Vulkan。

## 里程碑

| 里程碑 | 内容 | 验收 | 状态 |
|---|---|---|---|
| M0 | 解决方案骨架、Win32 窗口、Vulkan 绑定 | NativeAOT 发布出的 exe 能开窗口并初始化 Vulkan | 完成 |
| M1 | Vulkan 交换链上屏、Resize 同步、单张持久后备图、`Luno.ShaderBuild` 工具链与正式 `shader.glsl` 着色器管线 | Vulkan 交换链持续动画流畅，调整大小无闪烁无错误，NativeAOT 可运行 | 完成 |
| M2 | 显示列表（`Luno.Scene`）、实例与批次构建（`Luno.Gpu`）、CPU 渲染器（`Luno.Raster`）与 Vulkan 正式渲染管线 | 统一 `Scene` 驱动圆角矩形/阴影/渐变/图片，CPU 出图可保存成 PNG，与 Vulkan 逐像素对比通过 | 完成 |
| M3 | 文本系统与 DirectWrite 引擎 | 中英文混排显示正确 | 完成 |
| M4 | 信号（`Luno.Reactive`）、元素树、布局、基础控件 | 计数器示例可交互 | 完成 |
| M5 | 输入法、键盘、剪贴板、DPI、文本框与核心动画系统 | 文本框支持中文输入法、剪贴板、光标闪烁与弹簧动画 | 完成 |
| M6 | 浮层体系、富控件、布局扩展与退场动画（`Dialog`/`Select`/`Menu`/`Tooltip`/`Toast`、`TextArea`、可选文本、`Image`/PNG 解码、`Canvas`、`FlexWrap`/`Absolute`/`ZIndex`、`VirtualList`、Exit 过渡） | 复杂桌面交互与万级虚拟列表无头单测与实机验证通过 | 完成 |
| M7 | 渲染与画质深化（`Scene.Differ` 脏矩形局部重绘、Vulkan ClearType 亚像素双源混合、`OpKind.Effect` 背景毛玻璃/后处理） | 局部重绘与整帧逐像素一致，毛玻璃 CPU vs Vulkan 对比通过 | 完成 |
| M8 | Windows 桌面集成（文件拖拽、原生文件对话框、无边框标题栏拖动与缩放、系统托盘）与全功能 `Luno.Example` | 全套测试与 NativeAOT 实机验证通过 | 完成 |
| M9 | Linux（X11）平台后端：`Luno.Linux`（窗口 / 事件循环 / MIT-SHM 上屏 / XKB 与 XIM 输入）、FreeType + Fontconfig 文本引擎、PNG 与 gdk-pixbuf 图片解码、剪贴板 / 拖放 / 托盘，Vulkan 交换链接到 X11 窗口 | Linux 上全套测试通过，`Luno.Example` 在 CPU 与 Vulkan 两条路径下运行，`linux-x64` NativeAOT 可运行 | 完成（CI 工作流待在 GitHub 上首跑） |

## 验证方式

每个里程碑都有测试加一个可运行的示例。测试统一可通过 `tools/verify/test.ps1` 批量运行
（Linux / macOS 上是 `tools/verify/test.sh`，在 WSL 里从 Windows 侧用 `tools/verify/wsl.sh`）。
AOT 兼容性靠发布出的 exe 实际运行来验证，且随里程碑推进在示例入口中覆盖新交付的模块：
带 `--exit-after <毫秒>` 运行时示例会自己关窗退出，并把结果写进日志。
GPU 和 CPU 两条路径用 MyGo 同一套容差做逐像素对比：两百个像素里最多一个相差 2/255 以上，
任何像素相差不超过 24/255。

## 进度记录

### M0

交付：

- `Luno.slnx`（.NET 10 的 SDK 默认生成的新格式）。
- `Luno.Platform`：平台抽象。后端、窗口、表面三个接口，事件类型，按键表。
- `Luno.Vulkan`：手写绑定（常量、结构体、加载器、函数表），以及进程共享的实例和逻辑设备。
- `Luno.Windows`：Win32 后端。窗口、子窗口表面、消息循环；表面在首帧之前由 DWM 遮蔽，
  用 GDI 的 `SetDIBitsToDevice` 上屏。
- `Luno`：应用入口 `App.Run`，后端由 `App.BackendFactory` 决定，默认取平台自己的。
- `examples/Luno.Spike`：开一个窗口，用 C# 循环画渐变并经 CPU 路径上屏，同时报告 Vulkan 能力。
- `tests/Luno.Vulkan.Tests`：结构体布局、选设备逻辑、真机上的加载器和设备。

验证结果（RTX 5070 Ti，加载器 1.4.357）：

- Vulkan 测试 14 项全过。
- 示例在 JIT 和 NativeAOT 两种方式下都实际运行过，窗口画面用 `tools/verify/shot.ps1` 截图核对。
- NativeAOT 发布出单个 1.5 MB 的 exe。

M0 里没做、排到后面里程碑的：

- 鼠标、键盘、输入法、剪贴板（M4 做鼠标，M5 做其余）。
- 无边框窗口、全屏、多显示器的 DIP 坐标空间（M5）。
- Vulkan 交换链上屏（M1）；现在只有 CPU 路径能上屏。

已知问题：

- 本机 SDK 10.0.302 自带的 `Microsoft.DotNet.ILCompiler` 10.0.10 有一条高危漏洞公告（NU1903），
  发布时会警告。编译器包必须和运行时版本一致，换不了包，要等 SDK 升级。

与里程碑并行推进的移植与基线收尾（都已按“先用 .NET 标准库”的规则改过）：

- 已建立 Git 仓库固定基线。
- `Luno.Reactive` 已完成，77 项测试全过。
- `Luno.Scene` 已完成，53 项测试全过；已清理 `Metal`/`HLSL` 等非目标后端残留。
- 补齐 `Luno.Windows.Tests`（4 项 DPI 单测通过），修复 `App.Run` 非阻塞生命周期释放、`Surface._bgBrush` GDI 句柄释放、`Luno.Gpu` 对 `Luno.Raster` 的反向依赖，以及 `Luno` 对 `Luno.Windows` 的条件引用。
- 桌面端 M0–M8 里程碑已全部完成（已移除 WebAssembly 计划目标），零第三方绑定库依赖，全套测试与 NativeAOT 验证通过。

### M1

交付：

- `tools/Luno.ShaderBuild`：调用本机 `glslangValidator` 将 `shader.glsl` / `effect.glsl` 编译为 7 个 SPIR-V 模块（含 `fragmentDual` Myers 差分，80 KB → 2 KB），嵌入 `Luno.Vulkan` 并写入 SHA-256 校验码。
- `Luno.Vulkan/Memory/DeviceAllocator.cs`：参照 MyGo 思路实现的 16 MiB 显存块 + first-fit 合并空闲链表分配器、`GpuImage` 布局屏障与帧环 `HostBuffer`。
- `Luno.Vulkan/Swapchain/Win32Swapchain.cs`：Windows `VK_KHR_win32_surface` + 交换链（按交换链图索引管理呈现信号量、处理 `OUT_OF_DATE`/`SUBOPTIMAL`/最小化 0×0），搭配**单张持久离屏后备图像**拷贝上屏。
  M9 起这个文件是 `VulkanSwapchain.cs`，X11 窗口（`VK_KHR_xlib_surface`）也从这里建 surface。
- `Luno.Vulkan/VulkanSurfaceRenderer.cs` & `GpuInstance.cs`：基于 Dynamic Rendering 与正式 `shader.glsl` 的 224 字节实例化渲染管线（支持连续圆角、Oklab 线性渐变、边框、外阴影）。
- `examples/Luno.Spike`：默认经 Vulkan 交换链渲染动画圆角卡片、阴影与边框（保留 `--cpu` 回退与 `--resize-test` 缩放测试）。
- `tests/Luno.Vulkan.Tests`：新增 `M1Tests`（`GpuInstance` 布局、嵌入式 SPIR-V 与 SHA-256、Myers 差分、`MemoryBlock` 空闲合并），共 18 项测试全过。

验证结果（RTX 5070 Ti，144 Hz）：

- 全量 4 套测试 152 项全过（`tools/verify/test.ps1`）。
- `Luno.Spike` 在 JIT 与 NativeAOT（`win-x64`）下均通过 `--resize-test` 缩放与连续动画验证（锁定 144 FPS），并通过 `tools/verify/shot.ps1` 截图目视核对。

### M2

交付：

- `Luno.Gpu`：`GpuInstance`（224 字节，严格对齐 `shader.glsl`）、`Scissor`/`Batch`/`BatchClass` 与 `SceneBuilder`（将 `Scene` 转为实例、Oklab 色标与合批绘制命令，与 `Luno.Raster` 完全解耦）。
- `Luno.Raster`：CPU 渲染器（`RasterRenderer`、`SdfMath`、`RasterImage`），支持连续圆角、边框与虚线、sRGB/Oklab 与多色标线性/径向/锥形渐变、条纹、外/内高斯阴影、图片、字形图集、嵌套裁剪、变换 4×4 边缘超采样与 Hole；提供可替换的 `IRasterExecutor`（`SingleThreadExecutor` + `ParallelBandExecutor`）及零依赖 NativeAOT 兼容的 `PngEncoder`。
- `Luno.Vulkan`：抽离 `VulkanScenePass` 统一 `Scene` 渲染（实例/色标上传、`MaskAtlas`/`ColorAtlas` 与图片纹理缓存、按批次 Scissor、`BlendOver`/`BlendHole` 管线），升级 `VulkanSurfaceRenderer.Render(Scene)` 并新增 `VulkanOffscreenRenderer` 离屏回读。
- `examples/Luno.Spike`：Vulkan 与 CPU（`--cpu`）共用同一份 `Scene`，并支持 `--save-png` 导出 CPU 渲染 PNG。
- 测试：新增 `Luno.Gpu.Tests`（7 项）、`Luno.Raster.Tests`（7 项）与 `Luno.Vulkan.Tests/PixelParityTests`（5 类场景 CPU vs Vulkan 逐像素对比）。

验证结果（RTX 5070 Ti）：

- 全部 6 套测试 167 项全过（`tools/verify/test.ps1`）。
- 5 类全特性场景 CPU vs Vulkan 逐像素对比全部远优于容差：填充/边框/渐变/阴影/图片/字形最大差值 1–2/255（超 2/255 为 0 像素），旋转变换+嵌套裁剪+Hole 最大差值 13/255（仅 2/49152 像素超 2/255）。
- `Luno.Spike` 的 NativeAOT（`win-x64`）已覆盖 `Luno.Scene` + `Luno.Gpu` + `Luno.Raster` + `Luno.Vulkan`，实机运行 Vulkan 缩放与 CPU `--save-png` 均通过。

### M3

交付：

- `Luno.Text`（平台无关文本层）：`Types.cs`（`TextStyle`/`TextSpan`/`Font`/`ShapedRun`/`GlyphBitmap`）、`ITextEngine`（6 方法引擎接口）、`StubTextEngine`（可测单测桩）、`TextLayout`（`CaretAt`、`HitTest`、`SelectionRects`、簇与词级光标移动）以及 `TextSystem`（多段落换行、对齐、`MaxLines`+省略号、`MaskAtlas`/`ColorAtlas` 字形图集缓存与世代失效、`Paint` 写入 `Scene`）。
- `Luno.Windows/Text`（手写 DirectWrite COM 引擎，零第三方依赖）：`DirectWriteInterop.cs`（`dwrite.dll` System32 固定加载、COM vtable 辅助与 64 位结构体）与 `DirectWriteEngine.cs`（`IDWriteFactory`/`Factory2`/`Factory3`、系统字体集合与泛型字体族映射、`IDWriteTextLayout`、基于 `[UnmanagedCallersOnly(Stdcall)]` 的静态原生 `IDWriteTextRenderer` 回调、`IDWriteGlyphRunAnalysis` 灰度/ClearType 栅格化、COLR/CPAL 彩色 emoji 拆层以及 `IDWriteRenderingParams` → `Scene.TextParams`）。
- `Luno.Core/SystemDlls.cs`：`Pin(Assembly)` 改为按程序集幂等，允许同一程序集内多个原生互操作类安全共享系统 DLL 固定解析器。
- `examples/Luno.Spike`：卡片中新增中英文混排标题、多样式 Span、自动换行正文、等宽状态栏与居中胶囊标签，Vulkan 与 CPU（`--cpu`）共用同一套排版与绘制。
- 测试：新增 `tests/Luno.Text.Tests`（5 项）、扩展 `tests/Luno.Windows.Tests`（+5 项 DirectWrite 字体解析/中英文混排换行/光标命中选区/字形栅格化与彩色 emoji）并在 `tests/Luno.Vulkan.Tests/PixelParityTests` 新增 DirectWrite 中英文混排 CPU vs Vulkan 逐像素对比。

验证结果（RTX 5070 Ti）：

- 全部 7 套测试 177 项全过（`tools/verify/test.ps1`，0 警告 0 错误）。
- DirectWrite 中英文混排 CPU vs Vulkan 逐像素对比：`maxDiff = 1/255`，超 2/255 像素 `0/84000`。
- `Luno.Spike` 的 NativeAOT（`win-x64`，2.19 MB 单 exe，0 AOT/裁剪警告）在 Vulkan（`--resize-test`，144 Hz 缩放）与 CPU（`--cpu --save-png`）下均实机运行并通过截图目视核对。

### M4

交付：

- `Luno.Windows` 鼠标输入补齐（`Interop/Constants.cs`、`Interop/Win32Imports.cs`、`Surface.cs`）：处理 `WM_MOUSEMOVE`/`WM_MOUSELEAVE`（`TrackMouseEvent`）、左中右键按下/抬起与捕获（`SetCapture`/`ReleaseCapture`/`WM_CAPTURECHANGED`）、多击计数、滚轮与修饰键，统一换算为 DIP 坐标的 `SurfaceEvent`。
- `Luno.Ui` 保留式 UI 框架（完全不引用 `Luno.Windows`/`Luno.Vulkan`）：
  - `Style.cs` & `Theme.cs`：布局/视觉/排版样式包、状态叠加（Hover/Pressed/Disabled）与内置 `Theme.Dark`/`Theme.Light`。
  - `Element.cs`：保留式树节点、脏标记传播、流式配置 API 以及基于 `Luno.Reactive` 的细粒度绑定（`BindText`/`BindStyle`/`BindDisabled`/`BindVisible`）。
  - `LayoutEngine.cs`：两阶段 Flexbox（`Column`/`Row`）布局引擎，支持 `Padding`/`Margin`/`Gap`/`FlexGrow`/`FlexShrink`/`Align`/`Justify` 及 `Luno.Text` 缓存测量与换行。
  - `UiPainter.cs`、`UiTree.cs`、`UiWindowHost.cs`：`Scene` 绘制器、无头可测的前到后裁剪命中测试与悬停/按压/点击状态机、事件驱动按需重绘，以及可插拔 `ISurfaceRenderer`（内置 `CpuSurfaceRenderer` 并在应用侧注入 Vulkan）。
  - `Widgets.cs`（`Views`）：声明式控件工厂 `Column`/`Row`/`Box`/`Spacer`/`Divider`/`Card`/`Text`/`Label`/`Badge`/`Button`/`PrimaryButton`/`Checkbox` 以及按子 `Owner` 自动回收副作用的 `Show`。
- `examples/Luno.Counter`：完整可交互的响应式中文计数器应用（深浅色主题切换、`−`/`+`/`重置`、禁用态、`步长 ×2` 复选框、`Views.Show` 里程碑横幅、Vulkan 默认 + `--cpu` 回退 + `--demo-clicks` 自动点击验收）。
- `tests/Luno.Ui.Tests`：6 项无头单测（视图仅运行一次验证、Flex 布局几何、命中/悬停/捕获/禁用交互、`Checkbox` 切换、`Views.Show` 挂载卸载与副作用销毁、暗/亮主题渲染验证）。

验证结果（RTX 5070 Ti）：

- 全部 8 套测试 183 项全过（`tools/verify/test.ps1`，0 警告 0 错误）。
- `Luno.Counter` NativeAOT（`win-x64`，单文件 **2.29 MB**，0 AOT/裁剪警告）在 Vulkan 下实机运行 `--demo-clicks`（按需仅绘制 4 帧，最终 `count=7, clicks=5, milestoneMounted=True`），经 `tools/verify/shot.ps1` 与 CPU PNG 双截图目视核对通过。

### M5（含 MyGo 核心功能查缺补漏与 `Luno.Example`）

交付：

- **平台与 Win32 补齐**（零第三方依赖）：
  - `Luno.Platform`：新增 `IClipboard`（含 `MemoryClipboard` 测试实现）、`TextInputState`、`ISurface.SetTextInput`/`SetCursor` 与 `IBackend.Clipboard`（`App.Clipboard`）。
  - `Luno.Windows`：手写 `imm32.dll` 中文输入法绑定（`WM_IME_SETCONTEXT` 隐藏系统浮动组合窗、`WM_IME_STARTCOMPOSITION`/`WM_IME_COMPOSITION`/`WM_IME_ENDCOMPOSITION`/`WM_IME_CHAR`/`WM_IME_NOTIFY`/`WM_IME_REQUEST`、`ImmSetCompositionWindow`/`ImmSetCandidateWindow` 跟随光标定位候选窗）、`KeyMap`（Win32 VK + 扫描码映射 + `WM_CHAR` UTF-16 代理对）、`Win32Clipboard`（`CF_UNICODETEXT` 读写）、`WM_SETCURSOR` 指针光标切换，以及 `WM_DPICHANGED` 同步触发 `Surface` 缩放重绘。
- **`Luno.Ui` 功能补齐（对齐 MyGo 核心交互能力，不含非目标平台）**：
  - 焦点管理（`UiTree.Focused`、`Tab`/`Shift+Tab` 焦点遍历、`FocusedStyle` 焦点态、`Space`/`Enter` 键盘触发）、滚轮滚动与滚动条（`Overflow.Scroll` + `ScrollView`）、拖拽指针捕获（`PointerMoveHandler`）、动态光标与 IME 状态同步。
  - `TextInput.cs`：单行文本与密码输入框，支持中文输入法行内组合下划线与候选窗定位、光标、鼠标单击/双击选词/三击全选/拖拽选区、方向键/`Home`/`End`/`Ctrl` 词跳转、`Ctrl+A/C/X/V` 剪贴板、占位符与超长自动水平滚动。
  - 核心控件补齐：`ScrollView`、`Switch`、`Slider`（拖拽 + 方向键）、`ProgressBar`、`Tabs` 与带键复用/自动销毁移除项副作用的 `Views.ForEach`。
- **`examples/Luno.Example`**：完整多标签页桌面示例（任务清单 + 中文输入法文本框 + `ScrollView`/`ForEach`、控件与系统剪贴板页、Oklab 渐变/阴影/排版与深浅色主题切换页，默认 Vulkan，支持 `--cpu` 与 `--demo`）。
- **测试扩展**：`Luno.Ui.Tests` 扩至 15 项（覆盖中文 IME 组合提交、选区与剪贴板、Tab 焦点、滚动命中、Slider/Tabs、`ForEach` 键复用与销毁、弹簧动画超调/打断/静止归零、Oklab 颜色插值、`StyleTransition`/`EnterStyle`/`ReduceMotion` 与 530ms 光标闪烁）；`Luno.Windows.Tests` 扩至 10 项（新增 Win32 Unicode 剪贴板往返实测）。
- **动画模块（`Luno.Ui/Animation`）**：
  - `AnimationCurve.cs`：`Easing`（`Linear`/`EaseIn`/`EaseOut`/`EaseInOut`/三次贝塞尔）、`Spring`（`Snappy`/`Smooth`/`Bouncy`/`Gentle` 阻尼弹簧，打断保留速度）、`AnimationSpec` 与 Oklab 颜色插值（`ColorLerp.Oklab`）。
  - `FrameClock.cs`：按需帧时钟与定时重绘调度器（动画运行期满帧驱动，光标闪烁走 530ms 单次唤醒，静止回 0 重绘；支持无头单测手动 `AdvanceTime`）。
  - `AnimatedValue.cs`：响应式 `AnimatedFloat` / `AnimatedColor`（`Views.AnimateFloat` / `Views.AnimateColor`）。
  - `Transition.cs`：声明式 `StyleTransition` 与 `EnterStyle`（背景/边框/文字色、透明度、圆角、`Translate`/`Scale` 过渡，尊重 `ReduceMotion`），已接入 `Button`/`PrimaryButton`（按压缩放）、`Checkbox`、`Switch`（弹簧滑块）、`ProgressBar`（弹簧进度）、`Tabs`、`TextInput`（530ms 光标闪烁）以及 `Luno.Example` 弹簧演示页。

验证结果（RTX 5070 Ti）：

- 全部 8 套测试 **193 项全过**（`tools/verify/test.ps1`，0 警告 0 错误）。
- `Luno.Example` NativeAOT（`win-x64`，单文件 **2.46 MB**，0 AOT/裁剪警告）在 Vulkan 下实机运行 `--demo`（含中文 IME 组合提交、三标签页与弹簧动画演示、深浅色主题切换），经 `tools/verify/shot.ps1` 实时 Vulkan 窗口截图与三页 PNG 目视核对通过。

### M6–M8（浮层与富控件、画质深化、Windows 桌面集成与开源文档）

交付：

- **M6（`Luno.Ui` + `Luno.Raster`）**：
  - 布局与动画扩展：`FlexWrap` 多行自动换行、`PositionMode.Absolute`（`Left`/`Top`/`Right`/`Bottom`）、`ZIndex` 稳定排序绘制与逆序命中测试，以及 `ExitStyle` 退场幽灵保留机制（`Views.Show` / `Dialog` / `Toast` 退场播完后自动移除并释放 `Owner`）。
  - 浮层体系（`Overlays.cs` + `UiTree.OverlayRoot`）：`Dialog`（模态毛玻璃弹窗，支持 Esc/遮罩关闭与进离场动画）、`Select` 下拉选择、`ContextMenu` 右键菜单、`WithTooltip` 悬停延迟提示与 `ShowToast` 自动消失通知。
  - 富控件与零依赖解码：`TextArea` 多行编辑器（自动换行、上下行保持 X、中文 IME、选区、剪贴板、滚轮滚动）、`SelectableText`、`Views.Image` + 零依赖 `PngDecoder`（支持灰阶/RGB/调色板+tRNS/RGBA 全 5 种滤波器）、`Views.Canvas` 以及万行 `VirtualList<T>`（恒定 O(可见行数) 挂载与自动回收）。
- **M7（`Luno.Gpu` + `Luno.Vulkan` + `Luno.Raster`）**：
  - `Scene.Differ` 增量脏矩形局部重绘接入 `VulkanSurfaceRenderer`（`LoadOp.Load` + `CmdClearAttachments` + 裁剪 Scissor）与 `CpuSurfaceRenderer`，静止场景零绘制。
  - `VulkanScenePass` 启用嵌入式 `fragment_dual.delta` 双源混合管线，实现 DirectWrite ClearType 亚像素文字渲染。
  - `Effect.BackdropBlur` 实时毛玻璃后处理：GPU 3-pass（`DOWN → BLUR H → BLUR V`）与 CPU `RasterRenderer.DrawBackdropBlur` 逐像素对齐。
- **M8（`Luno.Platform` + `Luno.Windows` + `Luno` + `Luno.Example`）**：
  - `IFileDialogs`（`comdlg32.dll` `GetOpenFileNameW`/`GetSaveFileNameW`）、`ITrayIcon`（`shell32.dll` `Shell_NotifyIconW` 托盘与气泡通知）、文件拖拽（`WM_DROPFILES` / `DragAcceptFiles` / `DragQueryFileW`）以及无边框自定义标题栏（`WM_NCHITTEST` 6 DIP 缩放边缘 + `BeginDragMove`/`Minimize`/`ToggleMaximize`）。
  - 升级 `examples/Luno.Example` 为 4 标签页完整桌面示例（新增毛玻璃弹窗、多行编辑、10,000 行虚拟列表、PNG 解码图片、Canvas、原生文件对话框与文件拖拽），并新增根目录 `README.md` 与 MIT `LICENSE`。

验证结果（RTX 5070 Ti）：

- 全部 8 套测试 **205 项全过**（`tools/verify/test.ps1`，0 警告 0 错误）：`Luno.Gpu.Tests` 7、`Luno.Raster.Tests` 10、`Luno.Reactive.Tests` 77、`Luno.Scene.Tests` 53、`Luno.Text.Tests` 5、`Luno.Ui.Tests` 23、`Luno.Vulkan.Tests` 19、`Luno.Windows.Tests` 11。
- 逐像素对比（RTX 5070 Ti）：毛玻璃 `BackdropBlur` `maxDiff=1/255, over2=0/53760`；增量脏矩形 `gpuMaxDiff=0/255, cpuMaxDiff=0/255`；ClearType 亚像素双源混合 `maxDiff=1/255, over2=0/84000`。
- `Luno.Example` NativeAOT（`win-x64`，单文件 **2.63 MB**，0 AOT/裁剪警告）在 Vulkan 下实机运行 `--demo`（148 帧正常退出），并目视核对毛玻璃弹窗、10,000 行虚拟列表与浅色图形/PNG 页全部截图。

### M9（Linux / X11 后端）

交付：

- **`Luno.Linux`（新程序集，绑定全部手写，零第三方依赖）**：
  - `Interop/`：`Xlib.cs`（192 字节的 `XEvent` union、`XSetWindowAttributes` 等）、`XProperties.cs`、`Xext.cs` 与 `XExtLibraries.cs`（MIT-SHM、Xcursor、XRandr、XTest）、`LibC.cs`（`poll` / `pipe2`）、`FreeType.cs`、`FontConfig.cs`、`HarfBuzz.cs`、`FriBidi.cs`。
  - `LinuxBackend.cs`：`poll` 监听 X 连接和自管道；`Post` 队列与合并的 `Signal`；按刷新率做的帧节拍和定时器；handler 抛异常则结束循环、由 `Run` 重抛；X 错误处理器；`WaitUntil`（在 handler 里等服务端应答，其间只处理这件事的事件，其余的留给下一轮）。
  - `LinuxWindow.cs` / `LinuxSurface.cs` / `X11Cursors.cs`：ICCCM / EWMH 的窗口协议（`WM_PROTOCOLS`、`_NET_WM_*`、`_MOTIF_WM_HINTS`、`_NET_WM_MOVERESIZE`），首帧之后才 map 窗口，MIT-SHM 上屏（扩展不可用时退回 `XPutImage`），XKB 键盘、XIM 文本输入（含候选窗定位）、指针捕获与双击判定。
  - `XKeyMap.cs`：keysym ↔ `Key` 与修饰键。
  - `Text/`：`FreeTypeEngine`（`ITextEngine`）——Fontconfig 匹配族 / 字重 / 斜体，FreeType 取度量，HarfBuzz 整形并用 `FcFontSort` 做逐字形字体回退，FriBidi 解析双向文本；这些库缺一时退回 cmap + 字距和内建的 UAX#14 / UAX#9 规则（`LineBreak.cs`、`Bidi.cs`）。灰度抗锯齿，4 个水平子像素位置。
  - `PngDecoder.cs`、`LinuxImageDecoder.cs`、`GdkPixbuf.cs`：内建的零依赖 PNG 解码（1/2/4/16 位与 Adam7），其余格式经软加载的 gdk-pixbuf，一律输出预乘 RGBA。
  - 桌面集成：`X11Clipboard.cs`（ICCCM selection：`UTF8_STRING` / `STRING` / `TARGETS`，INCR 分块双向，同时到来的请求各有各的传输，CLIPBOARD 为空时粘 PRIMARY，应答有超时）、`XdndTarget.cs`（XDND v5 → `text/uri-list` → `FilesDropped`）、`LinuxTrayIcon.cs`（XEmbed / System Tray Protocol）、`LinuxAppIcon.cs`、`LinuxFileDialogs.cs`（`zenity` / `kdialog`）、`LinuxNotificationCenter.cs`（`notify-send`）、`LinuxTheme.cs`。
- **`Luno.Vulkan`**：加载器库名按平台（`vulkan-1.dll` / `libvulkan.so.1`）；`VK_KHR_xlib_surface`（`VkXlibSurfaceCreateInfoKHR`、`vkCreateXlibSurfaceKHR`）；`Swapchain/Win32Swapchain.cs` 改为 `VulkanSwapchain.cs`，按 `SurfaceNative` 的 `Hwnd` 或 `XlibWindow` 建 surface，交换链与单张持久后备图的做法两边相同。`Luno.Platform` 的 `SurfaceNative` 多了 `XlibDisplay`、`XlibWindow`。
- **`Luno`**：构建常量 `LUNO_LINUX`；`App` 的默认后端、`LunoApp.CreateDefaultTextEngine`（FreeType）与 `TryCreateDefaultGpuRenderer`（Vulkan）接上 Linux；`examples/Luno.Counter` 改用默认文本引擎，三个平台都能跑。
- **`tests/Luno.Linux.Tests`**：Linux 上 46 项，另有 1 项要 `LUNO_X11_INPUT=1` 才跑的真机输入测试；其中 24 项是不依赖显示的纯测试，在 Windows 上也跑。
  - 布局：`xlayout.c`、`textlayout.c` 由本机 C 编译器对着头文件算出大小、偏移和常量，与 C# 侧逐个核对；Vulkan 的两个 surface 结构同样核对（Windows 上是 MSVC，Linux 上是 gcc）。
  - 真机：窗口生命周期与像素读回、FreeType 排版与光栅化、CJK 回退、gdk-pixbuf 各格式、Vulkan 呈现与缩放、剪贴板、拖放、托盘、XTest 指针与按键；另一条 X 连接上的 `XClient` 扮演桌面的另一边。
- **工具与文档**：`tools/verify/test.sh`、`wsl.sh`、`headers.sh`、`xlayout.c`、`textlayout.c`、`vklayout.sh`；`.github/workflows/linux.yml`；README 的 Linux 章节。

验证结果（Windows：RTX 5070 Ti；Linux：WSL Ubuntu 22.04，WSLg 的 XWayland，Vulkan 只有 lavapipe）：

- Windows：解决方案 0 警告 0 错误；`test.ps1` 10 套 **242 项全过**：`Luno.Gpu.Tests` 7、`Luno.Raster.Tests` 10、`Luno.Reactive.Tests` 77、`Luno.Scene.Tests` 53、`Luno.Text.Tests` 7、`Luno.Ui.Tests` 29、`Luno.Vulkan.Tests` 19、`Luno.Windows.Tests` 13、`Luno.MacOS.Tests` 3、`Luno.Linux.Tests` 24。`Luno.Example`（CPU 与 Vulkan）和 `Luno.Counter` 照常运行。
- Linux：`test.sh` 8 套 **232 项全过**（`Luno.Linux.Tests` 46，其余同上）。`Luno.Linux.Tests` 在 WSLg 和一台私有的 Xvfb 上各连跑 4 次，都是 46/46；带上真机输入测试是 47/47。
- CI 的条件在本地对过：私有 Xvfb（没有窗口管理器，也没有剪贴板管理器），Ubuntu 24.04 的 `-dev` 头文件，工作流里装的那几个字体包——`test.sh` 8 套全过，布局测试 158 + 164 + 8 个值与 C 编译器的一致。
- 端到端：`Luno.Example` 在 CPU 与 Vulkan（`Vulkan (llvmpipe …)`）下日志记 `backend: linux`、干净退出；XTest 领着指针点 `Luno.Counter`（勾上 ×2 后点三次“+”），两条渲染路径都是 `final count=6, clicks=3`，窗口截图目视核对。
- NativeAOT：WSL 里没有 clang，.NET 10 的 ILCompiler 拿 gcc 当链接驱动，`linux-x64` 发布出 5.5 MB 的 `Luno.Example`，0 警告，在 Xvfb 和 WSLg 上 CPU 与 Vulkan 都运行。
- 没有在本地验证的：`.github/workflows/linux.yml` 本身，也就是 GitHub 上用 clang 链接、经 `xvfb-run` 的那一遍——推送后的首跑会验。

过程中修掉的问题：

- `XCreateWindow` 取的是 `XSetWindowAttributes*`，不是变参：照变参传属性值在真机上段错误。
- `XdndAware`、`_NET_WM_USER_TIME` 用 8 位格式写进了属性：小整数常量的集合表达式落到了字节重载上（`SetBytes` / `Set` 因此分开）。
- 定时器的回调增删定时器后，`RunTimers` 的下标会越界。
- 测试夹具的竞态：后端等另一个客户端应答时一次 `poll` 到超时，测试里那个客户端就一直轮不到应答。`WaitUntil` 在 `WhileWaiting` 有事时分片等待。

已知限制：

- 只支持 X11，Wayland 会话经 XWayland 运行。
- 文本是灰度抗锯齿，没有 LCD 子像素；输入法的预编辑由输入法服务自己画，不是行内预编辑。
- 托盘走 XEmbed，不支持 StatusNotifierItem / D-Bus，没有原生弹出菜单与角标。
- 文件对话框和通知靠桌面已装的 `zenity` / `kdialog` / `notify-send`。
- 触摸板平滑滚动、触摸与笔不在支持范围。

### M10（通用表单/流式图像控件、自定义控件扩展点与稳定性增强）

交付：

- **通用控件与交互增强（`Luno.Ui`）**：
  - `Controls/FormControls.cs`：新增通用表单与布局控件 `NumberInput`（`int`/`double` 步进与范围夹紧）、`Expander`（可折叠面板 + 尾部附加槽）与 `MultiSelect`（弹出式多选勾选下拉框）。
  - `Widgets.cs` / `ImageLoader.cs`：新增 `Views.LiveImage(image, frameVersion)`，通过 `Scene.Image.Changed()` 原地复用单张 GPU 纹理支持高频实时画面流；修复 Vulkan 下 `ImageLoader` 图像 ID 复用冲突。
  - `TextArea.cs`：新增 `readOnly` 只读选区查看模式与 `autoFollowBottom` 粘性贴底跟随（适合实时日志流），加宽滚动条命中热区并接入视口行裁剪。
  - `Overlays.cs` / `FormControls.cs`：为 `Select`、`MultiSelect` 及其下拉项补充省略号截断与完整文本悬停 Tooltip。
  - `Input/DragDrop.cs` / `Element.cs` / `UiTree.cs`：新增拖拽浮动幽灵预览、`Element.PassThroughPointer()` 指针穿透与 `Element.WordWrap()`。
- **自定义控件公开扩展点（`Luno.Ui` + `Luno.Text`）**：
  - 在 `Element` 与 `UiTree` 公开通用自定义控件钩子：`Element.Tree`、`Element.MarkPaintDirty()`、`Element.MarkLayoutDirty()`、`Element.OnScrollWheel(...)`、`Element.WithCustomVerticalScroll(...)` 与 `UiTree.TextSystem`，使外部应用无需修改框架即可编写代码编辑器、标注画布等复杂自绘可滚动/可输入控件。
  - `Luno.Text/TextSystem.cs`：`Paint` 新增 `clipTopDip`/`clipBottomDip` 视口行裁剪；`ResolveSpanColor` 升级为 O(log N) 二分查找并支持彩色 `TextSpan` 透明度乘算。
- **增量刷新管线深化（`Luno.Scene` + `Luno.Gpu` + `Luno.Vulkan` + `Luno.Metal` + `Luno.Raster`）**：
  - **零脏区跳过上屏**：`VulkanSurfaceRenderer` 在 `vkWaitForFences` / `TryAcquireNextImage` 之前先执行 `Scene.Differ`，无变化帧零 GPU 提交、零拷贝、零 Present；`RasterSurfaceRenderer` 无变化帧跳过 `PresentPixels`。
  - **真正多矩形互不相交脏区重绘**：新增 `DamageRects.NormalizeDisjoint` 与 65% 面积整帧回退阈值，Vulkan（单次多矩形 `vkCmdClearAttachments` + 分矩形 `CmdSetScissor`）、Metal 与 CPU 渲染器不再把对角分离脏区合并成整屏包围盒，且互不相交规范化避免半透明图元重复混合。
  - **`SceneBuilder` 脏区图元裁剪**：`SceneBuilder.Build(..., ReadOnlySpan<IntRect> damageRects)` 跳过完全落在脏区外的裁剪组、填充、字形、图像、阴影与 `BackdropBlur`，并保守保留外阴影模糊光晕（`3σ + 3`）及透视变换。
  - **`UiPainter` 子树 `Scene.Kept` 复用**：`Scene.CopyOps` + `Scene.SwapStorage` + `UiWindowHost` 双缓冲 `Scene`，对干净子树跳过样式/文本遍历直接复用上帧 Op 并写入 `KeptRun`，经 `Scene.KeepSame` 驱动 `Differ.KeptMode`；支持主题/尺寸/字形图集世代变更与 `Views.Canvas` 自动失效。
  - **`BackdropBlur` 局部脏区刷新**：取消 `scene.Effects.Count == 0` 一刀切禁用局部重绘，接入 `Differ.AddBackdrops` 仅对命中毛玻璃采样半径的脏区膨胀重算，远离毛玻璃的脏区零模糊开销直接局部刷新。
- **排版、布局与平台健壮性修复**：
  - `LayoutEngine.cs` & `Element.cs`：在 `UiBuildScope` 内执行 `BindStyle`/`BindText` 修复浅色主题初始取值；修复两阶段 `FlexGrow` 文本自动换行、`ScrollView` 竖向滚动条槽位预留与最终宽度重测夹紧；修复紧凑 `TextInput` 垂直裁剪。
  - `Luno.Windows/Text/DirectWriteEngine.cs`：通过 `GetUserDefaultLocaleName` 自动解析系统默认区域语言，改善 CJK 字体匹配。
  - `Luno/App.cs` & `LunoApp.cs` & `Luno.Windows/Backend.cs`：Windows `Quit` 改为线程安全，支持 `Ctrl+C`/`SIGTERM` 优雅退出，托盘后台常驻改为显式 `AppBuilder.BackgroundResident(...)`。
