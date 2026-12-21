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
        bool autoWidth = false;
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
              if (e.Tree?.TextSystem is { } ts && (e.Style.Width is null || autoWidth))
              {
                  var st = new TextStyle(e.Style.FontFamily ?? "system-ui", e.Style.FontSize ?? 14f, e.Style.FontWeight ?? FontWeight.Regular, e.Style.Italic ?? false, e.Style.LineHeight ?? 20f);
                  TextLayout measured = ts.Layout(s, in st, maxWidth: 0f);
                  autoWidth = true;
                  e.Width(MathF.Ceiling(measured.Width + 2f));
                  e.MinHeight(MathF.Max(20f, MathF.Ceiling(measured.Height)));
              }
              e.MinContentWidthOverride = (e.Style.NoEllipsis ?? false) ? null : 0f;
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
          }, volatilePaint: false);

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
            }, volatilePaint: false);
    }

    public static Element CreateReactiveImage(
        Func<Scene.Image?> source,
        ImageFit fit = ImageFit.Contain,
        Func<Element>? placeholder = null,
        bool pixelated = false,
        bool grayscale = false)
    {
        Scene.Image? current = null;
        ulong currentVersion = 0;
        Element? phNode = null;
        Element box = new Element(ElementKind.Box)
            .Overflow(Overflow.Hidden)
            .Justify(Justify.Center)
            .AlignItems(Align.Center);

        box.BindStyle(el =>
        {
            Scene.Image? next = source();
            ulong nextVersion = next?.Version() ?? 0;
            if (ReferenceEquals(next, current) && nextVersion == currentVersion && (next is not null || phNode is not null || placeholder is null))
            {
                return;
            }
            current = next;
            currentVersion = nextVersion;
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
        }, volatilePaint: false);

        return box;
    }

    public static Element CreateImageFromSource(
        string pathOrUrl,
        ImageFit fit = ImageFit.Contain,
        Func<Element>? placeholder = null,
        bool pixelated = false,
        bool grayscale = false)
    {
        if (pathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || pathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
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
            int disposed = 0;
            Reactive.Reactive.OnCleanup(() =>
            {
                System.Threading.Volatile.Write(ref disposed, 1);
                try { cts.Cancel(); } catch (ObjectDisposedException) { }
            });

            System.Threading.CancellationToken token = cts.Token;
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    Scene.Image decoded = await ImageLoader.FromUrlAsync(url, token).ConfigureAwait(false);
                    if (System.Threading.Volatile.Read(ref disposed) != 0) return;
                    Action apply = () =>
                    {
                        if (System.Threading.Volatile.Read(ref disposed) == 0) imgSignal.Set(decoded);
                    };
                    if (ImageLoader.PostToMain is { } post) post(apply);
                    else apply();
                }
                catch
                {
                    // Keep placeholder visible on network/decode error.
                }
                finally
                {
                    cts.Dispose();
                }
            });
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
        var el = new Element(ElementKind.Box)
            .Overflow(Overflow.Hidden)
            .OnCustomPaint((scene, node, scale, _) =>
            {
                draw(scene, node.LayoutRect, scale);
            });
        el.VolatileCustomPaint = true;
        return el;
    }
}
