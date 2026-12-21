# 开发与设计规则

本文档记录 Luno 框架长期遵循的架构边界、性能约束与编码规范。

## 1. 核心原则与依赖约束

- **.NET 10 与 NativeAOT**：所有运行时模块必须严格兼容 NativeAOT；禁止使用反射、`dynamic`、`System.Linq.Expressions` 和运行时代码生成。所有项目均开启 AOT / Trim 分析器，发布与构建须保持 0 警告。
- **零第三方 C# 绑定库**：Win32、COM、DirectWrite、AppKit、CoreText、Metal、X11、FreeType、Fontconfig、Vulkan 的绑定全部手写，不引入第三方封装库。
- **优先使用 .NET 标准库**：集合、字符串、数学、原子操作、向量等直接使用 BCL（`List<T>`、`Span<T>`、`Vector2`/`Vector4`、`Interlocked`、`Rune` 等）；仅在标准库无合适替代时自研领域类型（`Color`、`Rect`、`IntRect`、`Affine`、`Scene` 等）。
- **框架与业务解耦**：`Luno.Ui` 只沉淀通用 UI 控件与能力；业务专用或高度定制的控件（如代码编辑器、专用标注画布）通过公开扩展点（`OnCustomPaint`、`Element.Tree`、`UiTree.TextSystem`、`OnScrollWheel`、`WithCustomVerticalScroll`）在应用侧实现。

## 2. 模块依赖方向

依赖严格自上而下，严禁循环或反向引用：

- 基础层：`Luno.Core` 不引用其他 Luno 项目；`Luno.Reactive`、`Luno.Scene`、`Luno.Platform` 仅依赖基础类型。
- 合批层：`Luno.Gpu` 只引用 `Luno.Core` 和 `Luno.Scene`，不得反向引用 `Luno.Raster` 或任何渲染/平台后端。
- UI 层：`Luno.Ui` 只引用平台无关接口和算法库（`Luno.Core`、`Luno.Reactive`、`Luno.Scene`、`Luno.Text`、`Luno.Platform`），不写死具体窗口或 GPU 后端。
- 后端隔离：渲染后端（`Luno.Vulkan`、`Luno.Metal`、`Luno.Raster`）与平台后端（`Luno.Windows`、`Luno.MacOS`、`Luno.Linux`）互不引用，统一在入口包 `Luno` 中通过构建常量（`LUNO_WINDOWS`、`LUNO_MACOS`、`LUNO_LINUX`）和工厂注册接入。
- 分析器隔离：`Luno.Analyzers` 目标框架固定为 `netstandard2.0`，仅用于编译期与 IDE 诊断，不得引入运行时依赖。

## 3. 原生绑定与平台层规范

- **现代互操作**：DLL 导出统一使用编译期源生成的 `[LibraryImport]`；原生回调使用 `[UnmanagedCallersOnly]` 静态方法并通过句柄表找回托管对象。
- **安全加载**：Windows 系统 DLL 统一通过 `SystemDlls.Pin` 从 `System32` 加载，不经搜索路径；Linux 按 soname 交由动态链接器；macOS 分发产物仅链接系统框架，不得依赖 Homebrew 等非系统动态库。
- **ABI 布局核对**：Vulkan、X11 与原生文本引擎结构体按目标平台 C 布局手写，并通过 `tools/verify/` 下的 C 校验程序（`vklayout.c`、`xlayout.c`、`textlayout.c`）与系统头文件逐字段核对 `sizeof`/`offsetof`。
- **CPU 上屏边界**：CPU 渲染器（`Luno.Raster`）在各平台只借用系统像素搬运接口（Win32 `SetDIBitsToDevice`、X11 `XShmPutImage`/`XPutImage`、macOS CoreGraphics）上屏，不调用系统 2D API 绘制控件或文字；多线程分带执行器 `IRasterExecutor` 保持可替换。

## 4. 响应式 UI 与热路径性能

- **细粒度响应式 + 保留式树**：视图构建函数仅在挂载时执行一次，生成保留式 `Element` 树；运行期通过 `Signal<T>` / `Memo<T>` / `Effect` 精确更新受影响节点，并依托 `Owner` 作用域自动释放订阅和资源。
- **按需驱动**：帧通过 `RequestFrame` 按需请求，动画与光标闪烁走 `FrameClock` 定时唤醒，界面静止时保持 0 帧绘制开销。
- **脏标记纪律**：任何影响布局或外观的状态变更必须调用 `MarkLayoutDirty()` 或 `MarkPaintDirty()`，以保证布局缓存与 `UiPainter` 子树 `Scene.Kept` 缓存准确失效；依赖外部非信号状态的即席绘制必须通过 `Views.Canvas`（`VolatileCustomPaint`）显式声明。
- **热路径零分配意识**：每帧执行的渲染、布局、差分、信号传播与文本绘制路径中，避免 LINQ、装箱、临时闭包与每帧大数组分配；优先使用 `Span<T>`、`stackalloc`、`CollectionsMarshal.AsSpan` 与可复用缓冲。

## 5. 渲染管线与增量刷新不变量

- **单张持久后备图**：GPU 表面渲染器（Vulkan / Metal）维护单张持久离屏后备图像，脏矩形先增量画入后备图，再拷贝到当前交换链/Drawable 图像上屏。
- **零脏区早退**：`VulkanSurfaceRenderer`、`MetalSurfaceRenderer`、`RasterSurfaceRenderer` 均在申请交换链图像或提交像素前先运行 `Scene.Differ`；零脏区帧直接返回，做到 0 绘制、0 拷贝、0 Present。
- **多矩形互不相交**：多脏区须经 `DamageRects.NormalizeDisjoint` 裁切并合并重叠区域，保证传给渲染器的脏矩形两两互不相交，防止半透明图元重复混合。
- **65% 整帧回退边界**：面积超过 65% 回退整帧绘制的策略仅在 `*SurfaceRenderer` 层决策；底层 `ScenePass`、`RasterRenderer` 与 `SceneBuilder` 严格遵守调用方传入的脏区，不静默扩区。
- **毛玻璃局部脏区**：存在 `BackdropBlur` 时通过 `Differ.AddBackdrops` 仅膨胀与毛玻璃采样区相交的脏矩形；远离毛玻璃的局部变化保持小脏区刷新且跳过模糊 pass。
- **保守裁剪**：`SceneBuilder.Build(..., damageRects)` 裁剪脏区外图元时，必须保守保留外阴影模糊光晕（`3σ + 3`）和透视变换，不得裁掉边缘溢出像素。
- **离线可构建着色器**：编译好的 SPIR-V（含 `fragment_dual.delta` Myers 差分）与校验和随源码提交并嵌入程序集，确保无 Vulkan SDK 环境也可直接构建与 NativeAOT 发布。

## 6. 验证与质量门槛

- 任何代码改动交付前，解决方案 Release 构建须保持 **0 警告、0 错误**，并通过本机测试套件（详见 [测试与持续集成](testing-ci.md)）。
- 渲染改动须通过 CPU vs GPU 逐像素对比测试：常规全特性场景容差为每 200 像素至多 1 像素差值超过 `2/255` 且最大差值不超过 `24/255`；增量脏区 / 多矩形 / 毛玻璃局部重绘须与整帧渲染保持 **`0/255` 逐像素一致**。
- 修改互操作、序列化或反射敏感路径后，须确认 NativeAOT 发布无新增裁剪或 AOT 警告。
