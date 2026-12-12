// Rich UI widgets: SelectableText (read-only selection + Ctrl+C), Image, Canvas,
// and VirtualList (O(visible rows) virtualized scrolling for 100k+ item lists).

using System;
using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal static class RichWidgets
{
    public static Element CreateSelectableText(Func<string> getter)
    {
        var el = new Element(ElementKind.Box);
        int anchor = 0, caret = 0;
        TextLayout? cached = null;
        string? cachedText = null;
        float cachedW = -1f;

        TextLayout? GetLayout()
        {
            TextSystem? ts = el.Tree?.TextSystem;
            if (ts is null) return null;
            string s = getter() ?? string.Empty;
            float w = el.LayoutRect.W > 0f ? el.LayoutRect.W : 0f;
            if (cached is not null && cachedText == s && MathF.Abs(cachedW - w) < 0.5f) return cached;
            var style = new TextStyle(el.Style.FontFamily ?? "system-ui", el.Style.FontSize ?? 14f, el.Style.FontWeight ?? FontWeight.Regular, el.Style.Italic ?? false, el.Style.LineHeight ?? 20f);
            cached = ts.Layout(s, in style, maxWidth: w);
            cachedText = s;
            cachedW = w;
            return cached;
        }

        el.Focusable(true)
          .Cursor(Cursor.Text)
          .MinHeight(22f)
          .BindStyle(e =>
          {
              string s = getter() ?? string.Empty;
              if (anchor > s.Length) anchor = s.Length;
              if (caret > s.Length) caret = s.Length;
              if (e.Tree?.TextSystem is { } ts && e.Style.Width is null)
              {
                  var st = new TextStyle(e.Style.FontFamily ?? "system-ui", e.Style.FontSize ?? 14f, e.Style.FontWeight ?? FontWeight.Regular, e.Style.Italic ?? false, e.Style.LineHeight ?? 20f);
                  TextLayout measured = ts.Layout(s, in st, maxWidth: 0f);
                  e.MinWidth(MathF.Ceiling(measured.Width + 2f));
                  e.MinHeight(MathF.Max(20f, MathF.Ceiling(measured.Height)));
              }
              e.MarkPaintDirty();
          })
          .OnPointerDown(pe =>
          {
              TextLayout? tl = GetLayout();
              if (tl is null) return;
              int idx = tl.HitTest(pe.LocalX, pe.LocalY);
              if (pe.Clicks >= 3) { anchor = 0; caret = (getter() ?? "").Length; }
              else if (pe.Clicks == 2) { anchor = tl.MovePrevWord(idx); caret = tl.MoveNextWord(idx); }
              else { anchor = caret = idx; }
              el.MarkPaintDirty();
          })
          .OnPointerMove(pe =>
          {
              if (!el.IsPressed) return;
              TextLayout? tl = GetLayout();
              if (tl is null) return;
              caret = tl.HitTest(pe.LocalX, pe.LocalY);
              el.MarkPaintDirty();
          })
          .OnKeyDown(ke =>
          {
              bool cmd = OperatingSystem.IsMacOS() ? (ke.Mods & Modifiers.Super) != 0 : (ke.Mods & Modifiers.Ctrl) != 0;
              string s = getter() ?? string.Empty;
              if (cmd && ke.Key == Key.A)
              {
                  anchor = 0;
                  caret = s.Length;
                  el.MarkPaintDirty();
                  ke.Handled = true;
              }
              else if (cmd && ke.Key == Key.C && anchor != caret && el.Tree is { } tree)
              {
                  int a = Math.Min(anchor, caret), b = Math.Max(anchor, caret);
                  tree.Clipboard.WriteText(s[a..b]);
                  ke.Handled = true;
              }
          })
          .OnCustomPaint((scene, node, scale, opacity) =>
          {
              TextSystem? ts = node.Tree?.TextSystem;
              TextLayout? tl = GetLayout();
              if (ts is null || tl is null) return;
              Theme th = node.Tree?.Theme.Peek() ?? Theme.Dark;
              Rect r = node.LayoutRect;

              if (node.IsFocused && anchor != caret)
              {
                  int a = Math.Min(anchor, caret), b = Math.Max(anchor, caret);
                  var selColor = new Color(th.Accent.R, th.Accent.G, th.Accent.B, 96);
                  TextSelectionPaint.PaintSelection(scene, tl.SelectionRects(a, b), r.X, r.Y, scale, selColor, opacity);
              }
              Color col = node.Style.TextColor ?? th.Text;
              ts.Paint(scene, tl, r.X, r.Y, scale, TextSelectionPaint.ApplyOpacity(col, opacity));
          });

        return el;
    }

    public static Element CreateImage(
        Scene.Image image,
        ImageFit fit = ImageFit.Contain,
        bool pixelated = false,
        bool grayscale = false)
    {
        return new Element(ElementKind.Box)
            .Size(image.W, image.H)
            .OnCustomPaint((scene, el, scale, opacity) =>
            {
                PaintImageOp(scene, el, image, fit, pixelated, grayscale, scale, opacity);
            });
    }

    public static Element CreateReactiveImage(
        Func<Scene.Image?> source,
        ImageFit fit = ImageFit.Contain,
        Func<Element>? placeholder = null,
        bool pixelated = false,
        bool grayscale = false)
    {
        Scene.Image? current = null;
        Element? phNode = null;
        Element box = new Element(ElementKind.Box)
            .Overflow(Overflow.Hidden)
            .Justify(Justify.Center)
            .AlignItems(Align.Center);

        box.BindStyle(el =>
        {
            Scene.Image? next = source();
            if (ReferenceEquals(next, current) && (next is not null || phNode is not null || placeholder is null))
            {
                return;
            }
            current = next;
            if (next is not null)
            {
                if (phNode is not null)
                {
                    el.Remove(phNode);
                    phNode = null;
                }
            }
            else if (placeholder is not null && phNode is null)
            {
                UiBuildScope.Run(el.Tree!, el.Context, () => phNode = placeholder());
                el.Add(phNode!);
            }
            el.MarkPaintDirty();
        });

        box.OnCustomPaint((scene, el, scale, opacity) =>
        {
            if (current is { W: > 0, H: > 0 } img)
            {
                PaintImageOp(scene, el, img, fit, pixelated, grayscale, scale, opacity);
            }
        });

        return box;
    }

    public static Element CreateImageFromSource(
        string pathOrUrl,
        ImageFit fit = ImageFit.Contain,
        Func<Element>? placeholder = null,
        bool pixelated = false,
        bool grayscale = false)
    {
        if (Uri.TryCreate(pathOrUrl, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return CreateImageFromUrl(pathOrUrl, fit, placeholder, pixelated, grayscale);
        }
        Scene.Image? loaded = ImageLoader.TryFromFile(pathOrUrl);
        if (loaded is not null)
        {
            return CreateImage(loaded, fit, pixelated, grayscale);
        }
        return CreateReactiveImage(() => null, fit, placeholder, pixelated, grayscale);
    }

    public static Element CreateImageFromUrl(
        string url,
        ImageFit fit = ImageFit.Contain,
        Func<Element>? placeholder = null,
        bool pixelated = false,
        bool grayscale = false)
    {
        Signal<Scene.Image?> imgSignal = Reactive.Reactive.NewSignal<Scene.Image?>(null);
        Element el = CreateReactiveImage(imgSignal.Get, fit, placeholder, pixelated, grayscale);

        el.RunInScope(_scope =>
        {
            var cts = new System.Threading.CancellationTokenSource();
            Reactive.Reactive.OnCleanup(() =>
            {
                cts.Cancel();
                cts.Dispose();
            });

            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    Scene.Image decoded = await ImageLoader.FromUrlAsync(url, cts.Token).ConfigureAwait(false);
                    if (cts.IsCancellationRequested) return;
                    Action apply = () =>
                    {
                        if (!cts.IsCancellationRequested) imgSignal.Set(decoded);
                    };
                    if (ImageLoader.PostToMain is { } post) post(apply);
                    else apply();
                }
                catch
                {
                    // Keep placeholder visible on network/decode error.
                }
            }, cts.Token);
        });

        return el;
    }

    private static void PaintImageOp(
        Scene.Scene scene,
        Element el,
        Scene.Image image,
        ImageFit fit,
        bool pixelated,
        bool grayscale,
        float scale,
        float opacity)
    {
        if (image.W <= 0 || image.H <= 0) return;
        (Rect dst, Rect src) = ImageLoader.ComputeFitRects(el.LayoutRect, image.W, image.H, el.Style.ImageFit ?? fit);
        if (dst.Empty() || src.Empty()) return;

        CornerRadius rad = el.Style.Radius ?? CornerRadius.Zero;
        scene.Ops.Add(new Op
        {
            Kind = OpKind.Image,
            Rect = new Rect(dst.X * scale, dst.Y * scale, dst.W * scale, dst.H * scale),
            Radii = rad.ToVector4(scale),
            Continuous = rad.Continuous,
            Image = image,
            Src = src,
            Pixelated = pixelated,
            Grayscale = grayscale,
            Opacity = opacity,
        });
    }

    public static Element CreateCanvas(Action<Scene.Scene, Rect, float> draw)
    {
        return new Element(ElementKind.Box)
            .Overflow(Overflow.Hidden)
            .OnCustomPaint((scene, el, scale, _) =>
            {
                draw(scene, el.LayoutRect, scale);
            });
    }

    /// <summary>
    /// Fixed-row-height virtualized scrolling list: mounts ONLY the visible window of rows (+2 overscan),
    /// handling tens of thousands of items with O(visible) DOM nodes and memory.
    /// </summary>
    public static Element CreateVirtualList<TItem>(
        Func<IReadOnlyList<TItem>> items,
        float rowHeight,
        Func<TItem, int, Element> rowBuilder,
        int overscan = 2)
    {
        rowHeight = MathF.Max(1f, rowHeight);
        Signal<float> scrollY = Reactive.Reactive.NewSignal(0f);
        Signal<float> viewHeight = Reactive.Reactive.NewSignal(320f);

        Element viewport = new Element(ElementKind.Box)
            .Overflow(Overflow.Hidden)
            .MinHeight(120f);

        // Mounted rows keyed by row index inside the active window.
        var mounted = new Dictionary<int, (Element Node, Owner Scope)>();
        int lastStart = -1, lastEnd = -1;
        float totalHeight = 0f;
        IReadOnlyList<TItem>? lastItems = null;

        Element content = new Element(ElementKind.Box);
        viewport.Add(content);

        viewport.RunInScope(scope =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                IReadOnlyList<TItem> list = items();
                float totalH = list.Count * rowHeight;
                totalHeight = totalH;
                float vh = MathF.Max(rowHeight, viewHeight.Get());
                float maxScroll = MathF.Max(0f, totalH - vh);
                float sy = Math.Clamp(scrollY.Get(), 0f, maxScroll);
                viewport.ScrollContentHeight = totalH;
                viewport.ScrollY = sy;

                int first = Math.Max(0, (int)MathF.Floor(sy / rowHeight) - overscan);
                int last = Math.Min(list.Count - 1, (int)MathF.Ceiling((sy + vh) / rowHeight) + overscan);
                bool listChanged = !ReferenceEquals(list, lastItems);

                float rowRight = totalH > vh + 1f ? 14f : 0f;

                if (!listChanged && first == lastStart && last == lastEnd)
                {
                    // Only reposition mounted rows smoothly for scroll offset!
                    foreach (var kv in mounted)
                    {
                        kv.Value.Node.Absolute(left: 0f, top: kv.Key * rowHeight - sy, right: rowRight);
                    }
                    return;
                }

                lastItems = list;
                lastStart = first;
                lastEnd = last;

                // Retire rows outside [first, last] (or all if source list instance changed).
                var toRemove = new List<int>();
                foreach (var kv in mounted)
                {
                    if (listChanged || kv.Key < first || kv.Key > last)
                    {
                        toRemove.Add(kv.Key);
                    }
                }
                foreach (int idx in toRemove)
                {
                    var entry = mounted[idx];
                    content.Remove(entry.Node);
                    entry.Scope.Dispose();
                    mounted.Remove(idx);
                }

                // Mount visible window rows
                for (int i = first; i <= last; i++)
                {
                    if (mounted.TryGetValue(i, out var existing))
                    {
                        existing.Node.Absolute(left: 0f, top: i * rowHeight - sy, right: rowRight);
                        continue;
                    }

                    Owner rowOwner = null!;
                    scope.Run(() => rowOwner = Reactive.Reactive.NewOwner());
                    Element rowNode = null!;
                    UiTree? tree = viewport.Tree;
                    if (tree is not null)
                    {
                        UiBuildScope.Run(tree, viewport.Context, () => rowOwner.Run(() => rowNode = rowBuilder(list[i], i)));
                    }
                    else
                    {
                        rowOwner.Run(() => rowNode = rowBuilder(list[i], i));
                    }
                    rowNode.Height(rowHeight).Absolute(left: 0f, top: i * rowHeight - sy, right: rowRight);
                    mounted[i] = (rowNode, rowOwner);
                    content.Add(rowNode);
                }
            });
        });

        // Observe viewport height on paint (scrollbar itself is drawn & dragged uniformly by UiPainter/UiTree).
        viewport.OnCustomPaint((_, el, _, _) =>
        {
            float h = el.LayoutRect.H;
            if (h > 1f && MathF.Abs(h - viewHeight.Peek()) > 1f)
            {
                viewHeight.Set(h);
            }
        });

        viewport.ScrollbarMetricsProvider = () => (totalHeight, MathF.Max(1f, viewport.LayoutRect.H), scrollY.Peek());
        viewport.ScrollToYHandler = nextY =>
        {
            float maxScroll = MathF.Max(0f, totalHeight - MathF.Max(1f, viewport.LayoutRect.H));
            float clamped = Math.Clamp(nextY, 0f, maxScroll);
            if (MathF.Abs(clamped - scrollY.Peek()) < 0.01f) return;
            scrollY.Set(clamped);
        };

        // Handle wheel scrolling directly on VirtualList!
        viewport.ScrollWheelHandler = (dx, dy) =>
        {
            _ = dx;
            float totalH = totalHeight;
            float vh = MathF.Max(1f, viewport.LayoutRect.H);
            float maxScroll = MathF.Max(0f, totalH - vh);
            float next = Math.Clamp(scrollY.Peek() + dy, 0f, maxScroll);
            if (MathF.Abs(next - scrollY.Peek()) < 0.01f) return false;
            scrollY.Set(next);
            return true;
        };

        return viewport;
    }
}
