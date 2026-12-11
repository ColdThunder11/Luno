# 移植约定

Luno 的大部分算法库移植自 MyGo（`D:\Code\mygo`，MIT 许可）。移植的是**算法和文档里写明的行为**，
不是 Go 的写法。有几条规则必须遵守，否则会破坏 MyGo 刻意维持的性质：稳态零分配、单线程、AOT 兼容。

## 第一条规则：先用 .NET 标准库

**.NET 基类库有替代的，直接用基类库，不要把 Go 的惯用法照抄一遍。Luno 不是 MyGo 的逐行复刻。**

动手写一个辅助类型之前先问：C# 里这件事本来怎么做？

| Go 的写法 | C# 里直接用 |
|---|---|
| 切片 `[]T`、`append` | `List<T>`；要 `Span<T>` 视图用 `CollectionsMarshal.AsSpan(list)` |
| 给缓冲区腾位置 | `Array.EnsureCapacity(ref array, n)`、`Array.Resize`、`ArrayPool<T>` |
| `map[K]V` | `Dictionary<K, V>`、`HashSet<T>`（类的键就是引用相等，等于 Go 的指针键） |
| `min` / `max` / `clamp` | `Math.Min` / `Math.Max` / `Math.Clamp`、`MathF` |
| 排序、查找、去重 | `Array.Sort`、`span.Sort`、`span.IndexOf` / `Contains` / `BinarySearch`、`Distinct` |
| `strings.Builder` | `StringBuilder` |
| `[]rune`、UTF-8 解码 | `Rune`、`Encoding.UTF8`、`Marshal.PtrToStringUTF8` |
| `sync/atomic` | `Interlocked` |
| `time.Duration` | `TimeSpan` |
| `sync.Once` | `Lazy<T>` |
| `[2]float32`、`[4]float32` | `System.Numerics.Vector2` / `Vector4`（.NET 7+ 已原生支持索引器 `v[i]`） |
| 定长内联数组 `[N]T` | `[System.Runtime.CompilerServices.InlineArray(N)]`（支持值类型与引用类型） |
| 纯二维仿射矩阵 | `System.Numerics.Matrix3x2`（注意乘法顺序和转置约定）；带透视项的 3×3 投影矩阵用自研 `Affine` |
| `comparable` | `EqualityComparer<T>.Default`，不加 `IEquatable<T>` 约束 |
| `sort.Search` | `span.BinarySearch`，或自己写但说明原因 |

冷路径上的 LINQ 可以用（`using System.Linq`）；热路径不用 LINQ，原因见下文。

## 基类库没有的才自己写

- **领域类型**：`Rect`、`IntRect`、`Color`、`Affine`、`Op`、`Scene` 等。它们是 Luno 的模型，不是 Go 的复制品。
  `Color`、`Rect` 不用 `System.Drawing`：那是 GDI+ 的 NuGet 包，只在 Windows 上能用，WebAssembly 用不了，
  所以 WPF、Avalonia、MAUI 也都自带一份。
- **`Affine` 不用 `Matrix3x2`**：它是带透视项的 3×3 投影矩阵，`Matrix3x2` 表达不了。
- **平台绑定**：Win32、Vulkan、DirectWrite 的 P/Invoke 全部手写，这是项目的硬约束（不依赖绑定库）。
- 系统相关的信息优先用基类库：`Environment.SystemDirectory`、`Microsoft.Win32.Registry`，而不是再写一遍 P/Invoke。
- 测试用的 `Luno.Testing` 是仓库自带的极小运行器：基类库里没有测试框架，xUnit/NUnit/MSTest 都是第三方包。
  如果以后想用 `dotnet test`，换成标准测试框架即可，测试代码的形式不变。

每保留一个「基类库里好像有类似东西」的自写类型，都要能说出理由。

## 通用规则

- **只移植算法、数据结构设计与边界语义，用自然的 C# 组织文件和类型**，不强求一比一照搬 Go 的文件名、包级函数或标识符前缀：
  - 接口以 `I` 开头（如 `IReader<T>`、`IGpuSource`）。
  - 枚举不带类型名重复前缀（如 `OpKind.Fill`、`Paint.Solid`，而非 `Kind.OpFill`、`Paint.PaintSolid`）。
  - 优先用泛型消除重复包装（如用 `ListSlice<T>` 替代手写多个类型专用切片），用栈上结构体 / `Span<T>` / `[InlineArray]` 避免热路径堆分配。
  - 重新抛出异常保留原始堆栈（`ExceptionDispatchInfo.Throw` 或 `throw;`）。
- 文件头加一行出处，保留 MIT 许可要求的署名：

  ```csharp
  // Ported from MyGo (MIT), internal/reactive/signal.go.
  ```

- 文档注释是规格说明，逐条忠实移植，保留英文，写成 `//` 注释（不要求 XML 文档格式）。
  注释里描述 Go 实现机制的句子（GC、goroutine、切片）改写成 C# 对应物的说法。
- 不用反射、`dynamic`、`Expression`、运行时代码生成。所有项目都开着 AOT 分析器，违规会直接编译失败。
- 热路径不用 LINQ，不装箱，不分配闭包。「热路径」指每帧或每次信号更新都会走的代码；其余地方按可读性来。

## 类型映射

| Go | C# |
|---|---|
| `float32` | `float` |
| `float64` | `double` |
| `int`（下标、长度、计数） | `int` |
| `int32` / `int64` | `int` / `long` |
| `uint32` / `uint64` | `uint` / `ulong` |
| `uintptr` | `nint` |
| `rune` | 文本/解码接口用 `System.Text.Rune`，纯码点整型运算用 `int`（对应 `Rune.Value`） |
| `byte` | `byte` |
| `bool` | `bool` |
| `error` | 异常，或失败属常态时用 `bool TryX(out T)` |

## 集合、类与结构体

- 集合默认用 `List<T>` 和基类库的其它集合，不再自己维护「数组加计数」。只有三种情况保留裸数组：
  内存必须是固定布局或非托管的（GPU 缓冲、互操作结构体）、按索引复用的暂存缓冲、固定容量的内联数组。
  保留时在字段旁写明原因。
- Go 里到处用 `*T` 传递的类型，C# 里做成 `class`；按值复制的做成 `struct`。
- Go 方法修改接收者时，C# 用 `class` 的实例方法，或 `struct` 加 `ref` 扩展方法。
- Go 的 `sync.Mutex` 在单线程的包里不需要；注释里说明「一切都在 UI 线程」的包不加锁。
  确有并发的包用 `lock`、`Interlocked`、`Thread` / `Task`，保持「常驻线程、不每帧分配」的性质。

## 接口与控制流

- Go 的结构化接口变成 C# `interface`。MyGo 用类型断言探测的可选能力接口，各自变成独立的小接口，用 `is` 判断。
- Go 的回调参数 `func(T)` 变成 `Action<T>`、`Func<...>` 委托。
- Go 的 `panic` 保持 `throw`，`recover` 保持 `try/catch`。

## 测试

每个测试项目是一个控制台程序，`Program.Main` 里用 `Test.Run("名字", () => { ... })` 逐个登记，断言用 `Assert`。
移植 MyGo 的 `_test.go` 时保留测试名和断言内容。依赖平台的测试（需要真实 GPU 或窗口的）标注 `[Platform]` 前缀放在单独的文件里。

## 构建与验证

```sh
dotnet build src/<项目>/<项目>.csproj -c Debug -nologo -v q
dotnet run --project tests/<项目>.Tests
# 批量运行全部测试项目：
pwsh -File tools/verify/test.ps1   # 或 powershell -ExecutionPolicy Bypass -File tools/verify/test.ps1
```

交付前两样都必须通过，并如实报告失败项。
