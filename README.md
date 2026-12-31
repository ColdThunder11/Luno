# Luno

<p align="center">
  <img src="assets/luno-icon.png" alt="Luno" width="128" />
</p>

<p align="center">
  <strong>English</strong> | <a href="README_CN.md">简体中文</a>
</p>

Luno is a pure C# (.NET 10) fine-grained reactive desktop UI framework supporting Windows, macOS, and Linux (X11, experimental), with full NativeAOT support.

| Platform | Window & Input | Default GPU Backend | Text | Images |
| --- | --- | --- | --- | --- |
| Windows | Win32, IMM32 | Direct3D 11 (fallback: Vulkan 1.3 → CPU) | DirectWrite | WIC |
| macOS | AppKit, NSTextInputClient | Metal | CoreText, CoreGraphics | ImageIO |
| Linux (experimental) | X11, XKB, XIM | Vulkan 1.3 | FreeType, Fontconfig | Built-in PNG decoder, optional gdk-pixbuf |

Luno hand-writes all native API bindings with zero third-party C# binding packages. Platform runtimes still rely on native OS libraries, and a pure CPU software rasterizer is included as an automatic fallback when no GPU is available.

## Key Features

- **Rendering** — Oklab gradients, continuous rounded corners, outer/inner shadows, backdrop blur, and incremental dirty-rect repainting.
- **Layout & Controls** — Flex, Grid, Stack, absolute positioning, and scrolling. Built-in buttons, form inputs, text editors, virtualized lists/grids, dialogs, and overlays.
- **Animation** — Easing curves, spring physics, style transitions, and enter/exit transitions with `ReduceMotion` support.
- **Desktop Integration** — Clipboard, native file dialogs, drag & drop, notifications, and system tray icons (with menu bar icons and Dock badges on macOS).

## Quick Start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run from the repository root (SDK selection rules are defined in [global.json](global.json)):

```sh
dotnet build Luno.slnx -c Release
dotnet run --project examples/Luno.Example -c Release --no-build

# Force the CPU software renderer
dotnet run --project examples/Luno.Example -c Release --no-build -- --cpu
```

The [complete example](examples/Luno.Example) showcases a task list, multiline text editing, desktop integration, a 10,000-row virtual list, frosted-glass dialogs, and spring animations.

## Building a UI

Install the main NuGet package in a .NET 10 executable project (or reference [Luno.csproj](src/Luno/Luno.csproj) directly) and place the following in `Program.cs`:

```sh
dotnet add package LunoUI --prerelease
```

> Installing `LunoUI` pulls in all 13 modular sub-packages (`LunoUI.Core`, `LunoUI.Reactive`, `LunoUI.Controls`, and the rendering/platform backends) along with the `netstandard2.0` compile-time Roslyn analyzer `Luno.Analyzers` under `analyzers/dotnet/cs/` (compatible with Visual Studio, Rider, VS Code, and `dotnet build`). C# namespaces remain concise (`Luno`, `Luno.Ui`). You can also install individual sub-packages standalone (such as `LunoUI.Reactive` or `LunoUI.Raster`).

```csharp
using Luno;
using Luno.Ui;
using static Luno.Ui.Views;

LunoApp.Run("Luno Hello", () =>
{
    var count = State(0);
    return Center(
        Column(
            Label(() => $"Count: {count.Value}").Title(),
            PrimaryButton("+1", () => count.Value++),
            Button("Reset", () => count.Value = 0).Disabled(() => count.Value == 0)
        ).Gap(12)
    );
});
```

### Components, Layout, and Bindings

- `Build()` executes once when a component mounts. Common properties accept constants, readers, or reactive lambdas—such as `.Width(160)`, `.Width(widthSignal)` (`Signal<float>`), or `.Width(() => expanded.Value ? 320 : 160)`. Reading `.Value` directly into a static parameter evaluates only once; use `.Peek()` for an intentional non-tracking snapshot.
- `Modifier.Create().Padding(8, 12).Radius(10).Surface()` can be reused across elements via `.Apply(modifier)`, while subsequent chained calls like `.Padding(16)` affect only the current element. See [TodoPage](examples/Luno.Example/Views/TodoPage.cs).
- `Grid(3, a, b, c).Gap(8)` arranges equal-width columns per row sized to the tallest child. `Stack(Image(cover).Cover(), Label("Title").Left(16).Bottom(16))` layers children in declaration order while preserving explicit child sizes.
- `Provide(state, () => new SettingsPage())` supplies scoped context during subtree construction. Components retrieve the nearest matching value via `Use<AppState>()` (capture the resolved value for event callbacks). Windows automatically provide `LunoApp.UseWindow()`. Parameterless components can start with `LunoApp.Create().SystemTheme().Window<HomePage>("App").Run()`, automatically following OS light/dark theme changes.

### List Updates

`ForEach` tracks rows by a stable unique key—reordering preserves existing nodes, and rows are rebuilt only when their item changes according to the default equality comparer. Index callbacks receive a zero-based reactive index. To preserve keyboard focus and in-row state when an item with the same key is replaced, use `ForEachLive` and read the latest item inside reactive bindings:

```csharp
var users = State(new[] { new { Id = 1, Name = "Alice" } });
var list = ForEachLive(users, key: user => user.Id,
    render: (user, index) => Label(() => $"{index.Value + 1}. {user.Value.Name}"),
    empty: () => EmptyState("No users"));
```

### Desktop Controls

Run the sample app and open the [Desktop Controls](examples/Luno.Example/Views/DesktopPage.cs) page to switch between table and grid views, multi-select, marquee-select, resize columns, and rename items inline. For the full control catalog and custom widget guide, see [Controls Guide (CN)](docs/controls.md).

```csharp
var rows = State<IReadOnlyList<string>>(["Documents", "Downloads", "Music"]);
var selected = new SelectionModel<string>();
var columns = new DataGridState<string>(
    new DataColumn<string>("Name", 240, s => Label(s), string.CompareOrdinal));
return DataGrid(rows.Get, s => s, selected, columns).Grow();
```

- **Data & Navigation**: `DataGrid`, `VirtualGrid`, `VirtualList`, `VirtualizingPanel`, `CollectionView<T>`, `TreeView`, `SplitView`, `TabView`, `Breadcrumb`, `Expander`, and `EditableLabel`.
- **Forms & Live Views**: `TextInput`, `TextArea` (with read-only mode and sticky auto-follow-bottom), `NumberInput`, `Select`, `MultiSelect`, `Switch`, `Checkbox`, `Slider`, `LiveImage` (in-place single-texture streaming), and `Canvas`.
- **Interaction & Extensibility**: `Command`/`BindCommand`, `Draggable`/`DropTarget` (with floating ghost preview), overlays (`Dialog`, `Tooltip`, `Toast`, `ContextMenu`), and public custom-widget hooks (`OnCustomPaint`, `Element.Tree`, `UiTree.TextSystem`, `OnScrollWheel`, `WithCustomVerticalScroll`).
- **App Lifecycle**: Exits automatically when the last window closes (with `Ctrl+C`/`SIGTERM` handling); opt into tray background residency explicitly with `LunoApp.Create().BackgroundResident(...)`.

### Querying Platform Capabilities

Starting from `OnReady`, read `App.Capabilities` on the main thread for a current [PlatformCapabilities](src/Luno.Platform/PlatformCapabilities.cs) snapshot—for instance, checking `App.Capabilities.FileDialogs` before opening a picker.

| Property | Meaning |
| --- | --- |
| `Clipboard`, `FileDialogs`, `TrayIcon`, `Notifications` | Whether the desktop service is available. On Linux, tray hosts may appear or disappear per session and can be re-queried before use. |
| `FileClipboard`, `FileDragSource` | File-path clipboard and dragging files out to external apps (currently implemented on macOS). |
| `D3D11`, `Metal`, `Vulkan` | Whether a default GPU device can be obtained (cached on first query). Actual per-window renderer still depends on configuration and surface creation. |
| `NativeImageDecoding` | Whether a system image decoder is available. Linux always decodes PNG via the built-in decoder even without gdk-pixbuf. |
| `HarfBuzz`, `FriBidi`, `XShm` | Optional Linux text shaping, bidi layout, and X11 shared-memory extensions. |

Capability checks never trigger OS permission prompts. Callers should still handle user cancellation, permission denials, and runtime failures.

### Compile-Time Analyzers

When installing `LunoUI` via NuGet, `Luno.Analyzers` (`netstandard2.0`, supported in Visual Studio, Rider, VS Code, and `dotnet build`) is automatically enabled from `analyzers/dotnet/cs/`. For source-tree development, see the analyzer reference in [Luno.Example.csproj](examples/Luno.Example/Luno.Example.csproj) (`OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"`). Analyzers run only at compile/design time with zero runtime footprint.

| ID | Diagnostic |
| --- | --- |
| LUNO001 | Static view argument directly reads a reactive value (offers a code fix to wrap in a lambda) |
| LUNO002 | View function returning `Element` reads a reactive value directly in an `if` condition |
| LUNO003 | Constructing UI views inside a `NewEffect` callback |
| LUNO004 | Generating list keys with `Guid.NewGuid()` or `Random.Next*` |

## Testing, CI, and Publishing

- **Testing & CI**: Platform test scripts (Windows, macOS, Linux/WSL), debug environment variables, and GitHub Actions workflows — see [Testing & CI (CN)](docs/testing-ci.md).
- **Packaging & Platform Publishing**: NuGet packing/Trusted Publishing, NativeAOT publishing & trimming options, macOS signing/dependency checks, and Linux (X11) runtime dependencies/limitations — see [Publishing Guide (CN)](docs/publishing.md).

## Module Structure

| Module | Responsibility |
| --- | --- |
| `src/Luno.Core` | Core geometry and color primitives (`Color`, `Rect`, `IntRect`, `Oklab`, System32 DLL pinning) |
| `src/Luno.Reactive` | Fine-grained reactive graph (`Signal`, `Memo`, `Effect`, `Owner`, `Store`) |
| `src/Luno.Scene` | Renderer-agnostic display list (`Scene`, `Op`, `Atlas`, `Differ` incremental dirty rects, shadows, backdrop blur) |
| `src/Luno.Text` | Platform-independent text layout, wrapping, caret navigation, hit-testing, and selection |
| `src/Luno.Raster` | Standalone multi-threaded CPU software renderer (`RasterSurfaceRenderer`) |
| `src/Luno.Gpu` | Shared GPU batching (`SceneBuilder`) and 224-byte `GpuInstance` layout |
| `src/Luno.D3D11` | Hand-written Direct3D 11 renderer for Windows (embedded DXBC SM5.0 shaders, backdrop blur, dirty rects, ClearType dual-source blending) |
| `src/Luno.Vulkan` | Hand-written Vulkan 1.3 renderer (embedded SPIR-V shaders, backdrop blur, dirty rects, dual-source blending) |
| `src/Luno.Metal` | Hand-written native Metal renderer (embedded MSL shaders, backdrop blur, dirty rects, dual-source blending) |
| `src/Luno.Platform` | Cross-platform window, surface, input, clipboard, file dialog, notification, and tray abstractions |
| `src/Luno.Windows` | Win32 windowing, DirectWrite COM, IMM32 IME, WIC image decoding, file dialogs, and system tray |
| `src/Luno.MacOS` | Cocoa/AppKit windowing, `NSTextInputClient` IME, CoreText, ImageIO, menu bar tray, and Dock integration |
| `src/Luno.Linux` | X11 windowing/event loop (MIT-SHM, XKB/XIM), FreeType/Fontconfig/HarfBuzz/FriBidi text, built-in PNG decoder, desktop integration |
| `src/Luno.Analyzers` | Optional compile-time Roslyn diagnostics and code fixes for reactive UI usage |
| `src/Luno.Ui` | Retained UI framework, Flex/Grid/Stack layout, animation engine, overlays, and desktop controls |
| `src/Luno` | Application entry point and static facade (`App.Run`, `App.NewWindow`, `App.FileDialogs`, etc.) |

## Documentation & License

- [Controls Guide (CN)](docs/controls.md)
- [Testing & CI (CN)](docs/testing-ci.md)
- [Publishing Guide (CN)](docs/publishing.md)
- [Development & Design Rules (CN)](docs/rule.md)

Luno's reactive graph, display list, and renderers incorporate algorithms ported from [MyGo](https://github.com/egoist/mygo) (MIT); see [Third-Party Notices](THIRD-PARTY-NOTICES.md). Licensed under the [MIT License](LICENSE).
