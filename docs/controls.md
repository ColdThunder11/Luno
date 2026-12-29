# Luno 控件使用指南

本文档汇总 `Luno.Ui` 内置的通用控件工厂（均定义在 `static Luno.Ui.Views` 下），以及面向外部应用的自定义控件扩展点。

```csharp
using Luno.Reactive;
using Luno.Ui;
using static Luno.Ui.Views;
```

---

## 1. 布局与容器

| 控件 | 说明 |
| --- | --- |
| `Column(children...)` / `Row(children...)` | 纵向 / 横向 Flex 容器。注意 `Row` 默认 `AlignItems(Align.Center)`，左右分栏需撑满高度时显式加 `.AlignItems(Align.Stretch)`。 |
| `Box(children...)` | 通用容器，常用于定位、裁剪、背景卡片或占位。 |
| `Center(children...)` / `Wrap(children...)` | 居中容器 / 自动换行行容器。 |
| `Stack(children...)` | 按声明顺序叠放子元素（配合 `.Left()` / `.Top()` / `.Right()` / `.Bottom()` 绝对定位）。 |
| `Grid(columns, children...)` | 按固定列数排布等宽单元格，行高取当前行最高子元素。 |
| `ScrollView(children...)` | 竖向滚动容器，自动预留滚动条槽位并支持滚轮与滑块拖拽；嵌套在 Flex 布局内需配 `.FlexGrow(1f).MinHeight(0f)`。 |
| `Card(children...)` | 带主题卡片背景、边框和圆角的纵向容器。 |
| `Spacer(flexGrow)` / `Divider()` | 弹性空白占位 / 1px 主题分割线。 |
| `Expander(title, expanded, content, headerTrailing?)` | 可折叠/展开面板。传入外部 `Signal<bool>` 可在切换页面时保持展开状态；也提供仅传 `bool defaultExpanded` 的重载。 |
| `SplitView(first, second, state)` | 可拖动调整比例的双栏分屏容器，支持最小尺寸夹紧与双击重置。 |

```csharp
var open = State(true);
return Column(
    Expander("高级参数", open, () => Column(
        Label("仅在展开时挂载，折叠自动回收副作用")
    ).Gap(6)),
    ScrollView(content).FlexGrow(1f).MinHeight(0f)
).Gap(10);
```

---

## 2. 文本与展示

| 控件 | 说明 |
| --- | --- |
| `Label(text)` / `Text(text)` | 静态或响应式文本（`string`、`Func<string>`、`IReader<T>`）。默认在 `FlexGrow` 容器中自动换行，可用 `.WordWrap(false)` / `.NoWrap()` 或 `.MaxLines(1, ellipsis: true)` 截断。 |
| `SelectableText(text)` | 只读可选中文本，支持单击拖拽选区、双击选词、三击全选与 `Ctrl+C` 复制。 |
| `RichText(spans...)` | 富文本行内片段（颜色、字重、斜体、可点击 `LinkSpan`）。 |
| `EditableLabel(value, validate?, ...)` | 双击或 `F2` 进入行内编辑，`Enter` 提交、`Esc` 取消；`selectStem: true` 可在重命名文件时只选中扩展名前的部分。 |
| `Badge(text)` / `EmptyState(msg)` | 胶囊状态标签 / 居中空态提示。 |
| `ProgressBar(value, max, height)` | 带弹簧动画的响应式进度条。 |

---

## 3. 按钮与表单输入

### 按钮
- `Button(label, onClick)` / `PrimaryButton(label, onClick)` / `IconButton(glyph, onClick)`
- 支持静态字符串、`Func<string>` 或 `IReader<T>` 动态文案，链式 `.Disabled(...)` 控制禁用态。

### 文本编辑
- **`TextInput(Signal<string> value, placeholder, isPassword, onSubmit)`**：单行输入框，支持中文 IME 行内预编辑与候选窗定位、选区、撤销/重做（`Ctrl+Z/Y`）与剪贴板。
- **`TextArea(Signal<string> value, placeholder, readOnly, autoFollowBottom)`**：多行文本编辑器，支持自动换行、上下行保持光标 X、视口行裁剪与滚轮滚动。
  - `readOnly: true`：用于只读长文本/日志展示，仍可自由选区与 `Ctrl+C` 复制。
  - `autoFollowBottom: true`：粘性贴底跟随，新内容追加时自动滚到底部，用户手动上滚时自动暂停跟随，滚回底部重新恢复。

```csharp
var logText = State("");
var viewer = TextArea(logText, placeholder: "暂无日志...", readOnly: true, autoFollowBottom: true)
    .FlexGrow(1f).MinHeight(0f);
```

### 数值与选择控件
- **`NumberInput(Signal<int> / Signal<double>, min, max, step, decimals?, suffix?)`**：带 `−`/`+` 步进按钮、上下方向键微调、`[min, max]` 夹紧与后缀单位的数字输入框。
- **`Checkbox(Signal<bool>, label)`** / **`Switch(Signal<bool>, label?)`** / **`Slider(Signal<float>, min, max)`**。
- **`Select(Signal<int> selectedIndex, string[] options, placeholder)`**：单选下拉框；触发器与下拉项自动省略号截断，悬停自动显示完整文本 Tooltip。
- **`MultiSelect(Signal<IReadOnlyList<int>> selectedIndices, string[] options, placeholder)`**：多选下拉勾选框，支持同时勾选多项并以摘要展示，悬停提示完整已选项。

```csharp
var count = State(10);
var ratio = State(0.85);
var modeIdx = State(0);
var tags = State<IReadOnlyList<int>>([0, 2]);

return Column(
    NumberInput(count, min: 0, max: 100, step: 5, suffix: "次"),
    NumberInput(ratio, min: 0.1, max: 1.0, step: 0.05, decimals: 2),
    Select(modeIdx, ["选项 A", "选项 B", "选项 C"]),
    MultiSelect(tags, ["标签一", "标签二", "标签三"], placeholder: "选择标签...")
).Gap(8);
```

---

## 4. 图像与实时画面

| 控件 | 说明 |
| --- | --- |
| `Image(Scene.Image / IReader / Func, fit, placeholder?, pixelated, grayscale)` | 渲染内存 `Scene.Image`，支持 `ImageFit.Contain`/`Cover`/`Fill`/`None`/`ScaleDown`。 |
| `Image(pathOrUrl)` / `ImageFromFile(path)` / `ImageFromUrl(url)` | 通过系统原生解码器加载本地图片或远程 URL（使用网络图片前需注册 `ImageLoader.UrlFetcher`）。 |
| **`LiveImage(Scene.Image image, IReader<ulong> frameVersion, fit, placeholder?)`** | 面向高频视频帧/实时画面预览：原地更新 `image.Pix` 后调用 `image.Changed()` 并递增 `frameVersion`，全程复用单张 GPU 纹理，无纹理分配泄漏。 |
| `Canvas(Action<Scene, Rect, float> draw)` | 轻量自定义矢量/图元画布，直接向 `Scene` 提交绘制操作。 |

```csharp
// 使用 Scene.NewImageRGBA 分配唯一纹理 ID，避免与默认 ID=0 冲突
var liveImg = Luno.Scene.Scene.NewImageRGBA(640, 360, new byte[640 * 360 * 4]);
var frameVer = State<ulong>(0);

// 视图中绑定
var preview = LiveImage(liveImg, frameVer, ImageFit.Contain,
    placeholder: () => EmptyState("等待画面...")).FlexGrow(1f);

// 每帧更新（在 UI 线程调用）
liveImg.Changed();
frameVer.Set(liveImg.Version());
```

---

## 5. 导航、列表与数据控件

- **列表与条件渲染**：
  - `Show(condition, whenTrue, whenFalse?)` / `Match(source, builder)`：按条件挂载/卸载子树，卸载时自动回收内部响应式副作用。
  - `ForEach` / `ForEachLive`：按稳定键最小化更新列表；`ForEachLive` 在同键数据替换后保留节点焦点与行内状态。
- **虚拟化与大数据控件**：
  - `VirtualList<T>` / `VirtualGrid<T, TKey>` / `VirtualizingPanel.Create<T, TKey>`：仅挂载可视区与缓冲区行，配合 `ScrollController.ScrollIntoView(index)` 定位、`CollectionView<T>` 过滤排序分组。
  - `DataGrid<T, TKey>`：固定表头、拖拽列宽、拖动表头重排、点击/Shift 多列排序、`SelectionModel<TKey>` 多选以及行级右键回调 `secondaryClick`（右键未选中行自动选中，右键已选中的多选行保留多选）。
  - `TreeView<T, TKey>`：按展开状态懒加载子节点，异步场景可配合 `AsyncChildren<T>`，支持行级右键回调 `secondaryClick`。
- **导航**：
  - `Tabs(Signal<int> activeIndex, params string[] labels)`：分段标签栏；宽度不足时自动切换为带省略号与左右按钮（`‹ …` / `… ›`）的横向滚动交互（支持滚轮与激活项自动滚入视野），标注 `.NoEllipsis()` 时改为保持全宽并约束窗口最小宽度。
  - `TabView<T, TKey>`：可关闭、可重排的完整标签页控件。
  - `Breadcrumb<T, TKey>`：层级面包屑路径导航。
  - `TitleBar(...)` / `WindowBuilder.CustomTitleBar(...)`：框架风格统一的自绘窗口顶栏（Windows 11 自动启用原生圆角、DWM 阴影与工作区最大化约束），支持左侧/居中（如搜索框）/右侧自定义插槽、空白区拖拽移动、双击最大化与矢量绘制的最小化/最大化/关闭按钮。

---

## 6. 浮层与交互能力

- **`Dialog(open, title, body, footer?, maxWidth?)`**：模态毛玻璃弹窗，挂载到 `UiTree.OverlayRoot`，支持 `Esc` / 遮罩关闭与进退场动画。
- **`el.WithTooltip(text / Func<string?>)`**：悬停延迟提示气泡。
- **`Overlays.ShowToast(tree, message, kind, durationSeconds)`**（或 `window.Toast(...)`）：自动消失通知条。
- **`ContextMenu`**：支持元素级 `.OnSecondaryClick(...)` / `.OnContextMenu(() => [...])`（按命中元素向上冒泡，设置 `e.Handled = true` 阻止回退到全局）、列表控件（`DataGrid`/`VirtualGrid`/`TreeView`）的 `secondaryClick` 回调，以及全局 `UiTree.SecondaryClick` / `WindowBuilder.OnContextMenu`。
- **`Draggable` / `DropTarget`**：跨元素拖放数据或文件，拖动时自动在浮层渲染跟随指针的预览幽灵。
- **`Command` / `BindCommand`**：在按钮、菜单与快捷键间复用动作，优先匹配焦点所在局部范围。
- **常用样式与交互修饰**：
  - `.PassThroughPointer()`：让装饰性覆层穿透指针与拖放命中测试。
  - `.WordWrap(bool)` / `.NoWrap(bool)` / `.MaxLines(int, ellipsis)`：精细控制换行与省略。
  - `.NoEllipsis()` / `WindowBuilder.AutoMinSize(bool)`：禁止指定控件（如按钮、标签栏）被压缩省略，并自动计算最小内容尺寸同步到原生窗口 `IWindow.MinSize`，防止用户把窗体拖得过小导致控件重叠。
  - `LunoApp.Create().BackgroundResident(tray => ...)`：显式启用托盘后台常驻（默认最后窗口关闭即退出）。

---

## 7. 编写自定义控件

业务专属或高度定制的交互控件（如代码编辑器、ROI 标注画布、波形图等）无需修改 `Luno.Ui`，直接基于 `new Element(ElementKind.Box)` 与以下公开扩展点即可编写：

| 扩展点 | 用途 |
| --- | --- |
| `el.OnCustomPaint((scene, el, scale, opacity) => ...)` | 向 `Luno.Scene.Scene` 发射裁剪、填充、阴影、图片、字形等原生图元 |
| `el.Tree` / `el.Tree?.TextSystem` | 访问当前 UI 树、主题、剪贴板（`Clipboard`）、帧时钟（`Clock`）与原生文本引擎（支持 `TextSpan` 多色分段着色与 `clipTopDip`/`clipBottomDip` 视口裁剪） |
| `el.MarkPaintDirty()` / `el.MarkLayoutDirty()` | 状态变化后精准触发重绘或重新布局 |
| `el.OnScrollWheel((dx, dy) => bool)` | 拦截自定义滚轮滚动逻辑 |
| `el.WithCustomVerticalScroll(metricsProvider, scrollToY)` | 接入框架统一的竖向滚动条绘制与拖拽跳转 |
| `el.AcceptsTextInput` / `OnKeyDown` / `OnTextInput` / `OnTextComposition` / `WithCaretRect` | 接入键盘、中文 IME 预编辑与候选窗光标定位 |

```csharp
float scrollY = 0f;

var el = new Element(ElementKind.Box)
    .Focusable(true)
    .Overflow(Overflow.Hidden)
    .Radius(10f);

el.OnScrollWheel((dx, dy) =>
  {
      scrollY = Math.Clamp(scrollY + dy, 0f, 1000f);
      el.MarkPaintDirty();
      return true;
  })
  .WithCustomVerticalScroll(
      metricsProvider: () => (ContentHeight: 1200f, ViewHeight: el.LayoutRect.H, ScrollY: scrollY),
      scrollToY: nextY => { scrollY = nextY; el.MarkPaintDirty(); })
  .OnCustomPaint((scene, node, scale, opacity) =>
  {
      var ts = node.Tree?.TextSystem;
      if (ts is null) return;
      // 使用 ts.Layout(..., spans) / ts.Paint(..., clipTopDip, clipBottomDip) 与 scene.Ops 绘制
  });
```
