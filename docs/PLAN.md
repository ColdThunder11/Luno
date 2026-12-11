# Luno 方案稿

Luno 是纯 C# 的桌面 UI 框架，思路对齐 MyGo：视图函数只跑一次，生成保留式元素树，
状态靠细粒度信号驱动，界面由框架自己画到 GPU。Windows 先行，平台层可替换。

## 约束

- .NET 10，兼容 NativeAOT。
- 渲染后端只有 Vulkan 和 CPU 渲染器。
- 不用任何第三方绑定库，Win32、COM、Vulkan 的绑定全部手写。
- 文本走系统引擎（Windows 上是 DirectWrite），绑定同样手写。
- 除图形后端和系统文本引擎外，其余全部自研。

## 边界假设

1. 窗口、消息循环、键盘、输入法、剪贴板这类系统服务必须经过 user32 和 imm32。
   它们和 Vulkan、DirectWrite 一样属于平台能力，绑定手写。
2. CPU 渲染器在 Windows 上用 GDI 的 `SetDIBitsToDevice` 上屏，只做像素搬运，
   不用 GDI 画任何图形或文字。MyGo 也是这样做的。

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
| `Luno.Ui` | 元素树、样式、布局、控件 | `ui` |
| `Luno` | 应用入口 | 根包 |
| `tools/Luno.ShaderBuild` | GLSL 编译成 SPIR-V | `vulkan/gen.go` |
| `tools/verify` | 核对工具：截取窗口画面；让 C 编译器打印 Vulkan 结构体布局 | 无 |

依赖方向自上而下：`Luno.Ui` 只引用接口和算法库，不引用任何平台实现；
`Luno.Vulkan` 和 `Luno.Windows` 互不引用；应用入口 `Luno` 负责把它们接起来。

移植时先用 .NET 标准库，没有替代的才自己写，细则见 [PORTING.md](PORTING.md)。

## 关键设计

### 绑定层

- DLL 导出用 `[LibraryImport]`，封送代码在编译期生成。
- Vulkan 照 MyGo 的 `vk.go` 移植：`vulkan-1.dll` 只导出 `vkGetInstanceProcAddr`，
  其余函数按名字取成类型化函数指针；结构体按 64 位 C 布局声明，每个结构体的大小都有测试，
  期望值来自 `tools/verify/vklayout.c`（C 编译器对着 Vulkan 头文件算出来的 `sizeof` 和 `offsetof`）。
- 系统 DLL 一律从 System32 加载，不经搜索路径。
- COM 用手写 vtable 结构加函数指针。原生回调用 `[UnmanagedCallersOnly]` 静态方法，
  靠句柄查表找回对象。

### 渲染管线

场景 → 实例与批次 → Vulkan，与 MyGo 相同。每个绘制操作是一个实例化 quad，
片元着色器用有符号距离算覆盖率。

MyGo 的 Vulkan 后端只在 Linux 上走 DMA-BUF，Windows 需要新写一条交换链上屏路径。
交换链图像的内容不保证保留，所以每张配一张自有后备图像，
脏矩形先画进后备图像再拷贝过去。

### 文本

MyGo 的引擎接口只有 12 个方法，在 DirectWrite 所在的位置换成手写绑定的 C# 实现。
排版、光标、选择这些约 4,000 行平台无关逻辑直接移植。

### 平台抽象

照 MyGo 的做法：一个必需接口加若干可选能力接口，表面层很薄
（取原生句柄、请求帧、提交像素、输入法状态）。

为了以后能接上浏览器（WebAssembly），从现在起守住三条约束：

1. 平台接口不假设阻塞式消息循环。帧靠 `RequestFrame` 请求、靠事件回调交付，
   不提供「嵌套等待」这类需要阻塞的调用。
2. CPU 渲染器的线程池做成可替换，留一个单线程实现。
3. 渲染后端通过工厂注册，`Luno.Ui` 里不写死 Vulkan。

## 里程碑

| 里程碑 | 内容 | 验收 | 状态 |
|---|---|---|---|
| M0 | 解决方案骨架、Win32 窗口、Vulkan 绑定 | NativeAOT 发布出的 exe 能开窗口并初始化 Vulkan | 完成 |
| M1 | 交换链、着色器、绘制圆角矩形 | 动画流畅，调整大小正常 | 未开始 |
| M2 | 显示列表、实例与批次构建、CPU 渲染器 | CPU 出图能保存成 PNG，与 Vulkan 逐像素对比通过 | 未开始 |
| M3 | 文本系统与 DirectWrite 引擎 | 中英文混排显示正确 | 未开始 |
| M4 | 信号、元素树、布局、基础控件 | 计数器示例可交互 | 未开始 |
| M5 | 输入法、键盘、剪贴板、DPI | 文本框能用中文输入法输入 | 未开始 |
| M6 | WebAssembly：浏览器平台层、WebGL2 后端、Canvas 2D 文本引擎 | 同一个示例应用能在浏览器里跑 | 未开始 |

CSS grid、列表、菜单、动画放在 M5 之后。

## WebAssembly 平台的要点

浏览器里没有 Vulkan，GPU 路径要另写 WebGL2 后端：实例数据改走顶点属性，
着色器照 MyGo 的 `internal/gpu/gl/shader.glsl` 移植。文本用 Canvas 2D，
按字素簇测量，画到离屏 canvas 再读回像素放进图集；断行和双向算法要自己带。
浏览器上的 .NET 走 Mono 的 WebAssembly 运行时，和桌面的 NativeAOT 不是同一条工具链，
但编码规则一致。

## 验证方式

每个里程碑都有测试加一个可运行的示例。AOT 兼容性靠发布出的 exe 实际运行来验证：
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

与里程碑并行推进的移植：

- `Luno.Reactive` 已完成，77 项测试全过。
- `Luno.Scene` 移植中。
