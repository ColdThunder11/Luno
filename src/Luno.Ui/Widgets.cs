// Declarative C# widget factories for retained widgets.
// Every widget builds retained Element nodes once and binds reactive state
// via Luno.Reactive so updates touch only the affected nodes.

using System;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>Gets the active <see cref="UiTree"/>'s theme signal inside a view builder or effect.</summary>
    public static Theme CurrentTheme => UiBuildScope.Current?.Theme.Get() ?? Theme.Dark;

    /// <summary>Shorthand for creating a reactive <see cref="Signal{T}"/> without repeating the namespace.</summary>
    public static Signal<T> State<T>(T initial) => Reactive.Reactive.NewSignal(initial);

    /// <summary>Shorthand for creating a derived <see cref="Memo{T}"/> without repeating the namespace.</summary>
    public static Memo<T> Computed<T>(Func<T> compute) => Reactive.Reactive.NewMemo(compute);

    /// <summary>Watches <paramref name="source"/> and invokes <paramref name="onChange"/> whenever its value changes (Vue watch style; auto-disposed with the active scope).</summary>
    public static Watch<T> Watch<T>(IReader<T> source, Action<T, T> onChange, bool immediate = false) =>
        Watch(source.Get, onChange, immediate);

    /// <summary>Watches <paramref name="source"/> and invokes <paramref name="onChange"/> whenever its value changes (Vue watch style; auto-disposed with the active scope).</summary>
    public static Watch<T> Watch<T>(Func<T> source, Action<T, T> onChange, bool immediate = false)
    {
        bool initialized = false;
        return Reactive.Reactive.NewWatch(
            source,
            (next, prev) =>
            {
                if (!initialized)
                {
                    initialized = true;
                    if (!immediate) return;
                    onChange(next, next);
                    return;
                }
                onChange(next, prev);
            },
            EqualityComparer<T>.Default.Equals);
    }

    /// <summary>Creates a reactive <see cref="AnimatedFloat"/> that smoothly tracks <paramref name="target"/> inside the active view scope.</summary>
    public static AnimatedFloat AnimateFloat(Func<float> target, AnimationSpec? spec = null)
    {
        UiTree tree = UiBuildScope.Current
            ?? throw new InvalidOperationException("Views.AnimateFloat must be called inside a UiTree view builder.");
        float initial = Reactive.Reactive.Untrack(target);
        var anim = new AnimatedFloat(tree, initial, spec);
        Reactive.Reactive.OnCleanup(anim.Dispose);
        Reactive.Reactive.NewEffect(() => anim.Set(target()));
        return anim;
    }

    /// <summary>Creates a reactive <see cref="AnimatedColor"/> that smoothly interpolates <paramref name="target"/> in Oklab space.</summary>
    public static AnimatedColor AnimateColor(Func<Color> target, AnimationSpec? spec = null)
    {
        UiTree tree = UiBuildScope.Current
            ?? throw new InvalidOperationException("Views.AnimateColor must be called inside a UiTree view builder.");
        Color initial = Reactive.Reactive.Untrack(target);
        var anim = new AnimatedColor(tree, initial, spec);
        Reactive.Reactive.OnCleanup(anim.Dispose);
        Reactive.Reactive.NewEffect(() => anim.Set(target()));
        return anim;
    }

    public static Element Box(params ReadOnlySpan<Element?> children) =>
        new Element(ElementKind.Box).AddRange(children);

    public static Element Column(params ReadOnlySpan<Element?> children) =>
        new Element(ElementKind.Box).Direction(Direction.Column).AddRange(children);

    public static Element Row(params ReadOnlySpan<Element?> children) =>
        new Element(ElementKind.Box).Direction(Direction.Row).AlignItems(Align.Center).AddRange(children);

    public static Element ScrollView(params ReadOnlySpan<Element?> children) =>
        Column(children).Scrollable();

    public static Element Spacer(float flexGrow = 1f) =>
        new Element(ElementKind.Spacer).FlexGrow(flexGrow);

    public static Element Divider() =>
        new Element(ElementKind.Box)
            .Height(1f)
            .BackgroundToken(ThemeColor.BorderSubtle);

    public static Element Text(string content) =>
        new Element(ElementKind.Text) { TextContent = content };

    public static Element Text(Func<string> reactiveContent) =>
        new Element(ElementKind.Text).BindText(reactiveContent);

    /// <summary>Creates a text element bound directly to a <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public static Element Text<T>(IReader<T> reader, Func<T, string>? format = null) =>
        new Element(ElementKind.Text).BindText(reader, format);

    /// <summary>Alias for <see cref="Text(string)"/> that avoids colliding with the <c>Luno.Text</c> namespace under <c>using static Luno.Ui.Views</c>.</summary>
    public static Element Label(string content) => Text(content);

    /// <summary>Alias for <see cref="Text(Func{string})"/> that avoids colliding with the <c>Luno.Text</c> namespace under <c>using static Luno.Ui.Views</c>.</summary>
    public static Element Label(Func<string> reactiveContent) => Text(reactiveContent);

    /// <summary>Creates a label bound directly to a <see cref="Signal{T}"/> or <see cref="Memo{T}"/> (e.g. <c>Label(greeting)</c> or <c>Label(count)</c>).</summary>
    public static Element Label<T>(IReader<T> reader, Func<T, string>? format = null) => Text(reader, format);

    public static Element Card(params ReadOnlySpan<Element?> children) =>
        Column(children)
            .Padding(22f)
            .Gap(14f)
            .Radius(16f)
            .BackgroundToken(ThemeColor.CardBackground)
            .BorderToken(1f, ThemeColor.Border)
            .ShadowToken(0f, 10f, 28f, ThemeColor.Shadow);

    public static Element Badge(string text) =>
        CreateBadge(Text(text));

    public static Element Badge(Func<string> reactiveText) =>
        CreateBadge(Text(reactiveText));

    public static Element Badge<T>(IReader<T> reader, Func<T, string>? format = null) =>
        CreateBadge(Text(reader, format));

    private static Element CreateBadge(Element label)
    {
        label.FontSize(12f).FontWeight(FontWeight.SemiBold).NoWrap().MaxLines(1);
        return Row(label)
            .Padding(4f, 10f)
            .Radius(999f)
            .Justify(Justify.Center)
            .Overflow(Overflow.Hidden)
            .FlexShrink(0f)
            .BackgroundToken(ThemeColor.BadgeBackground)
            .TextColorToken(ThemeColor.BadgeText);
    }

    public static Element Button(string label, Action? onClick = null) =>
        CreateButton(Text(label), primary: false, onClick);

    public static Element Button(Func<string> reactiveLabel, Action? onClick = null) =>
        CreateButton(Text(reactiveLabel), primary: false, onClick);

    public static Element Button<T>(IReader<T> reactiveLabel, Action? onClick = null, Func<T, string>? format = null) =>
        CreateButton(Text(reactiveLabel, format), primary: false, onClick);

    public static Element PrimaryButton(string label, Action? onClick = null) =>
        CreateButton(Text(label), primary: true, onClick);

    public static Element PrimaryButton(Func<string> reactiveLabel, Action? onClick = null) =>
        CreateButton(Text(reactiveLabel), primary: true, onClick);

    public static Element PrimaryButton<T>(IReader<T> reactiveLabel, Action? onClick = null, Func<T, string>? format = null) =>
        CreateButton(Text(reactiveLabel, format), primary: true, onClick);

    private static Element CreateButton(Element label, bool primary, Action? onClick)
    {
        label.FontSize(14f).FontWeight(primary ? FontWeight.SemiBold : FontWeight.Medium).NoWrap().MaxLines(1);
        Element btn = Row(label)
            .Padding(8f, 16f)
            .Gap(6f)
            .Justify(Justify.Center)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .Radius(10f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors | TransitionProperties.Transform);

        if (primary)
        {
            btn.BackgroundToken(ThemeColor.Accent)
               .Border(0f, default)
               .TextColorToken(ThemeColor.AccentText)
               .Hover(static h => h.SetBackgroundToken(ThemeColor.AccentHover))
               .Pressed(static p =>
               {
                   p.SetBackgroundToken(ThemeColor.AccentPressed);
                   p.Scale = 0.97f;
               })
               .Focused(static f =>
               {
                   f.BorderWidth = 2f;
                   f.BorderColor = new Color(255, 255, 255, 190);
               });
        }
        else
        {
            btn.BackgroundToken(ThemeColor.Surface)
               .BorderToken(1f, ThemeColor.Border)
               .TextColorToken(ThemeColor.Text)
               .Hover(static h => h.SetBackgroundToken(ThemeColor.SurfaceHover))
               .Pressed(static p =>
               {
                   p.SetBackgroundToken(ThemeColor.SurfacePressed);
                   p.Scale = 0.97f;
               })
               .Focused(static f =>
               {
                   f.BorderWidth = 1.5f;
                   f.SetBorderColorToken(ThemeColor.Accent);
               });
        }

        if (onClick is not null)
        {
            btn.OnClick(onClick);
        }
        return btn.AccessibleRole(AccessibilityRole.Button, leaf: true);
    }

    public static Element Checkbox(Signal<bool> value, string label = "")
    {
        Element mark = Text("✓")
            .FontSize(12f)
            .FontWeight(FontWeight.Bold)
            .NoWrap()
            .AccessibleHidden()
            .BindVisible(() => value.Get());

        Element box = Row(mark)
            .Size(20f, 20f)
            .Justify(Justify.Center)
            .AlignItems(Align.Center)
            .Radius(6f)
            .FlexShrink(0f)
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
            .TextColorToken(ThemeColor.AccentText)
            .BindValue(value.Get, static (el, on) =>
            {
                if (on)
                {
                    el.BackgroundToken(ThemeColor.Accent)
                      .Border(1.5f, default);
                }
                else
                {
                    el.BackgroundToken(ThemeColor.Surface)
                      .BorderToken(1.5f, ThemeColor.Border);
                }
            });

        Element container = string.IsNullOrEmpty(label)
            ? Row(box)
            : Row(box, Text(label).FontSize(14f).NoWrap().TextColorToken(ThemeColor.Text));

        return container
            .Gap(8f)
            .Padding(4f, 6f)
            .Radius(8f)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .Hover(static h => h.SetBackgroundToken(ThemeColor.Surface))
            .Pressed(static p => p.SetBackgroundToken(ThemeColor.SurfacePressed))
            .Focused(static f =>
            {
                f.BorderWidth = 1.5f;
                f.SetBorderColorToken(ThemeColor.Accent);
            })
            .OnClick(() => value.Update(v => !v))
            .AccessibleRole(AccessibilityRole.CheckBox, leaf: true)
            .AccessibleChecked(() => value.Get(), () => value.Update(v => !v));
    }

    /// <summary>Pill toggle switch bound to a <see cref="Signal{T}"/> boolean, with spring-animated thumb motion.</summary>
    public static Element Switch(Signal<bool> value, string? label = null)
    {
        AnimatedFloat? pos = null;
        Element track = Box()
            .Size(42f, 24f)
            .Radius(12f)
            .FlexShrink(0f)
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors);

        track.RunInScope(scope =>
        {
            _ = scope;
            if (track.Tree is { } tree)
            {
                pos = new AnimatedFloat(tree, value.Peek() ? 1f : 0f, AnimationSpec.Snappy);
                Reactive.Reactive.OnCleanup(pos.Dispose);
                Reactive.Reactive.NewEffect(() => pos.Set(value.Get() ? 1f : 0f));
                Reactive.Reactive.NewEffect(() =>
                {
                    pos.Get();
                    track.MarkPaintDirty();
                });
            }
        });

        track.BindValue(value.Get, static (el, on) =>
        {
            if (on)
            {
                el.BackgroundToken(ThemeColor.Accent)
                  .Border(1f, default);
            }
            else
            {
                el.BackgroundToken(ThemeColor.SurfaceHover)
                  .BorderToken(1f, ThemeColor.Border);
            }
        })
        .OnCustomPaint((scene, el, scale, opacity) =>
        {
            float p = Math.Clamp(pos?.Peek() ?? (value.Peek() ? 1f : 0f), 0f, 1f);
            Rect r = el.LayoutRect;
            float thumbSize = 18f;
            float travel = MathF.Max(0f, r.W - thumbSize - 6f);
            float tx = r.X + 3f + travel * p;
            float ty = r.Y + (r.H - thumbSize) * 0.5f;
            var thumbRect = new Rect(tx * scale, ty * scale, thumbSize * scale, thumbSize * scale);
            var thumbRadii = new System.Numerics.Vector4(thumbSize * 0.5f * scale);
            scene.Ops.Add(new Luno.Scene.Op
            {
                Kind = Luno.Scene.OpKind.Shadow,
                Rect = new Rect(thumbRect.X, thumbRect.Y + 1f * scale, thumbRect.W, thumbRect.H),
                Radii = thumbRadii,
                Blur = 3f * scale,
                Color = new Color(0, 0, 0, 80),
                Cast = thumbRect,
                CastRadii = thumbRadii,
                Opacity = opacity,
            });
            scene.Ops.Add(new Luno.Scene.Op
            {
                Kind = Luno.Scene.OpKind.Fill,
                Rect = thumbRect,
                Radii = thumbRadii,
                Color = new Color(255, 255, 255, 255),
                Opacity = opacity,
            });
        }, volatilePaint: false);

        Element container = string.IsNullOrEmpty(label)
            ? Row(track)
            : Row(track, Text(label).FontSize(14f).NoWrap().TextColorToken(ThemeColor.Text));

        return container
            .Gap(10f)
            .Padding(4f, 6f)
            .Radius(10f)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
            .Hover(static h => h.SetBackgroundToken(ThemeColor.Surface))
            .Focused(static f =>
            {
                f.BorderWidth = 1.5f;
                f.SetBorderColorToken(ThemeColor.Accent);
            })
            .OnClick(() => value.Update(v => !v))
            .AccessibleRole(AccessibilityRole.Switch, leaf: true)
            .AccessibleChecked(() => value.Get(), () => value.Update(v => !v));
    }

    /// <summary>Interactive horizontal slider bound to a <see cref="Signal{T}"/> float in [min, max].</summary>
    public static Element Slider(Signal<float> value, float min = 0f, float max = 100f)
    {
        float span = MathF.Max(1e-5f, max - min);
        Element host = Box()
            .Height(28f)
            .MinWidth(120f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .AccessibleRole(AccessibilityRole.Slider, leaf: true)
            .AccessibleRange(() => value.Get(), min, max, span * 0.05f, v => value.Set((float)Math.Clamp(v, min, max)));

        void UpdateFromPointer(PointerEvent e)
        {
            float pad = 10f;
            float trackW = MathF.Max(1f, host.LayoutRect.W - pad * 2f);
            float t = Math.Clamp((e.LocalX - pad) / trackW, 0f, 1f);
            value.Set(min + t * span);
        }

        host.OnPointerDown(UpdateFromPointer)
            .OnPointerMove(e =>
            {
                if (host.IsPressed) UpdateFromPointer(e);
            })
            .OnKeyDown(e =>
            {
                float step = span * 0.05f;
                if (e.Key == Key.Left) { value.Update(v => Math.Clamp(v - step, min, max)); e.Handled = true; }
                else if (e.Key == Key.Right) { value.Update(v => Math.Clamp(v + step, min, max)); e.Handled = true; }
                else if (e.Key == Key.Home) { value.Set(min); e.Handled = true; }
                else if (e.Key == Key.End) { value.Set(max); e.Handled = true; }
            })
            .BindValue(value.Get, static (el, _) => el.MarkPaintDirty())
            .OnCustomPaint((scene, el, scale, opacity) =>
            {
                Theme t = el.Tree?.Theme.Peek() ?? Theme.Dark;
                float frac = Math.Clamp((value.Peek() - min) / span, 0f, 1f);
                Rect r = el.LayoutRect;
                float pad = 10f;
                float trackW = MathF.Max(1f, r.W - pad * 2f);
                float trackH = 6f;
                float trackX = r.X + pad;
                float trackY = r.Y + (r.H - trackH) * 0.5f;

                // Track background
                scene.Ops.Add(new Luno.Scene.Op
                {
                    Kind = Luno.Scene.OpKind.Fill,
                    Rect = new Rect(trackX * scale, trackY * scale, trackW * scale, trackH * scale),
                    Radii = new System.Numerics.Vector4(trackH * 0.5f * scale),
                    Color = t.SurfaceHover,
                    Opacity = opacity,
                });

                // Filled portion
                float fillW = trackW * frac;
                if (fillW > 0.5f)
                {
                    scene.Ops.Add(new Luno.Scene.Op
                    {
                        Kind = Luno.Scene.OpKind.Fill,
                        Rect = new Rect(trackX * scale, trackY * scale, fillW * scale, trackH * scale),
                        Radii = new System.Numerics.Vector4(trackH * 0.5f * scale),
                        Color = t.Accent,
                        Opacity = opacity,
                    });
                }

                // Thumb
                float thumbSize = el.IsPressed ? 20f : (el.IsHovered || el.IsFocused ? 19f : 17f);
                float thumbX = trackX + fillW - thumbSize * 0.5f;
                float thumbY = r.Y + (r.H - thumbSize) * 0.5f;
                var thumbRect = new Rect(thumbX * scale, thumbY * scale, thumbSize * scale, thumbSize * scale);
                var thumbRadii = new System.Numerics.Vector4(thumbSize * 0.5f * scale);

                scene.Ops.Add(new Luno.Scene.Op
                {
                    Kind = Luno.Scene.OpKind.Shadow,
                    Rect = new Rect(thumbRect.X, thumbRect.Y + 2f * scale, thumbRect.W, thumbRect.H),
                    Radii = thumbRadii,
                    Blur = 6f * scale,
                    Color = t.Shadow,
                    Cast = thumbRect,
                    CastRadii = thumbRadii,
                    Opacity = opacity,
                });
                scene.Ops.Add(new Luno.Scene.Op
                {
                    Kind = Luno.Scene.OpKind.Fill,
                    Rect = thumbRect,
                    Radii = thumbRadii,
                    Color = new Color(255, 255, 255, 255),
                    Border = new System.Numerics.Vector4((el.IsFocused ? 2.5f : 1.5f) * scale),
                    BorderColor = t.Accent,
                    Opacity = opacity,
                });
            }, volatilePaint: false);

        return host;
    }

    /// <summary>Horizontal progress bar displaying a spring-smoothed reactive fraction in [0, 1].</summary>
    public static Element ProgressBar(IReader<float> value, float max = 1f, float height = 8f) =>
        ProgressBar(() => max > 0f ? value.Get() / max : 0f, height);

    public static Element ProgressBar(Func<float> fraction, float height = 8f)
    {
        AnimatedFloat? animated = null;
        Element bar = Box()
            .Height(height)
            .Radius(height * 0.5f)
            .AccessibleRole(AccessibilityRole.ProgressBar, leaf: true)
            .AccessibleRange(() => Math.Clamp(fraction(), 0f, 1f) * 100.0, 0.0, 100.0, 1.0);

        bar.RunInScope(scope =>
        {
            _ = scope;
            if (bar.Tree is { } tree)
            {
                float initial = Math.Clamp(Reactive.Reactive.Untrack(fraction), 0f, 1f);
                animated = new AnimatedFloat(tree, initial, AnimationSpec.Smooth);
                Reactive.Reactive.OnCleanup(animated.Dispose);
                Reactive.Reactive.NewEffect(() => animated.Set(Math.Clamp(fraction(), 0f, 1f)));
                Reactive.Reactive.NewEffect(() =>
                {
                    animated.Get();
                    bar.MarkPaintDirty();
                });
            }
        });

        return bar
            .OnCustomPaint((scene, el, scale, opacity) =>
            {
                Theme t = el.Tree?.Theme.Peek() ?? Theme.Dark;
                float f = Math.Clamp(animated?.Peek() ?? Reactive.Reactive.Untrack(fraction), 0f, 1f);
                Rect r = el.LayoutRect;
                var radii = new System.Numerics.Vector4(r.H * 0.5f * scale);
                scene.Ops.Add(new Luno.Scene.Op
                {
                    Kind = Luno.Scene.OpKind.Fill,
                    Rect = new Rect(r.X * scale, r.Y * scale, r.W * scale, r.H * scale),
                    Radii = radii,
                    Color = t.SurfaceHover,
                    Opacity = opacity,
                });
                float fillW = r.W * f;
                if (fillW > 0.5f)
                {
                    scene.Ops.Add(new Luno.Scene.Op
                    {
                        Kind = Luno.Scene.OpKind.Fill,
                        Rect = new Rect(r.X * scale, r.Y * scale, fillW * scale, r.H * scale),
                        Radii = radii,
                        Paint = Luno.Scene.Paint.Oklab,
                        Color = t.Accent,
                        Color2 = t.Success,
                        Gradient = new System.Numerics.Vector4(r.X * scale, r.Y * scale, (r.X + r.W) * scale, r.Y * scale),
                        Opacity = opacity,
                    });
                }
            }, volatilePaint: false);
    }

    /// <summary>Single-line text input with IME, caret, selection, and clipboard support.</summary>
    public static Element TextInput(
        Signal<string> value,
        string placeholder = "",
        bool isPassword = false,
        Action<string>? onSubmit = null)
    {
        var el = new Element(ElementKind.Box);
        el.InputController = new TextInputController(el, value, placeholder, isPassword, onSubmit);
        return el;
    }

    /// <summary>Multiline text editor with wrapping, vertical scroll, Up/Down nav, IME, clipboard, optional read-only mode, and optional sticky auto-follow-bottom for live logs.</summary>
    public static Element TextArea(Signal<string> value, string placeholder = "", bool readOnly = false, bool autoFollowBottom = false)
    {
        var el = new Element(ElementKind.Box);
        _ = new TextAreaController(el, value, placeholder, readOnly, autoFollowBottom);
        return el;
    }

    /// <summary>Read-only text supporting click/drag/double-click selection and Ctrl+C copy.</summary>
    public static Element SelectableText(string content) => RichWidgets.CreateSelectableText(() => content);

    /// <summary>Reactive read-only selectable text.</summary>
    public static Element SelectableText(Func<string> reactiveContent) => RichWidgets.CreateSelectableText(reactiveContent);

    /// <summary>Renders a <see cref="Scene.Image"/> with aspect-ratio <paramref name="fit"/> and optional corner radius.</summary>
    public static Element Image(Scene.Image image, ImageFit fit = ImageFit.Contain, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateImage(image, fit, pixelated, grayscale);

    /// <summary>Renders a <see cref="Scene.Image"/> bound reactively to a <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public static Element Image(IReader<Scene.Image?> source, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateReactiveImage(source.Get, fit, placeholder, pixelated, grayscale);

    /// <summary>Renders a <see cref="Scene.Image"/> bound to a reactive expression.</summary>
    public static Element Image(Func<Scene.Image?> source, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateReactiveImage(source, fit, placeholder, pixelated, grayscale);

    /// <summary>
    /// Renders a live streaming <see cref="Scene.Image"/> updated in-place via <see cref="Scene.Image.Changed"/>
    /// whenever <paramref name="frameVersion"/> increments, reusing a single GPU texture with zero texture leaks.
    /// </summary>
    public static Element LiveImage(Scene.Image image, IReader<ulong> frameVersion, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateReactiveImage(() =>
        {
            _ = frameVersion.Get();
            return image.W > 0 && image.H > 0 ? image : null;
        }, fit, placeholder, pixelated, grayscale);

    /// <summary>Loads and renders an image from a local file path or HTTP(S) URL via native OS decoding (Windows WIC / macOS ImageIO).</summary>
    public static Element Image(string pathOrUrl, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateImageFromSource(pathOrUrl, fit, placeholder, pixelated, grayscale);

    /// <summary>Loads and renders an image from a local file path via native OS decoding (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF).</summary>
    public static Element ImageFromFile(string path, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateImageFromSource(path, fit, placeholder, pixelated, grayscale);

    /// <summary>Asynchronously downloads and decodes an image from an HTTP(S) URL with optional placeholder.</summary>
    public static Element ImageFromUrl(string url, ImageFit fit = ImageFit.Contain, Func<Element>? placeholder = null, bool pixelated = false, bool grayscale = false) =>
        RichWidgets.CreateImageFromUrl(url, fit, placeholder, pixelated, grayscale);

    /// <summary>Custom drawing surface emitting directly into <see cref="Scene.Scene"/>.</summary>
    public static Element Canvas(Action<Scene.Scene, Rect, float> draw) =>
        RichWidgets.CreateCanvas(draw);

    /// <summary>Fixed-row-height virtualized scrolling list mounting only visible rows.</summary>
    public static Element VirtualList<TItem>(
        IReader<IReadOnlyList<TItem>> items,
        float rowHeight,
        Func<TItem, int, Element> rowBuilder,
        int overscan = 2, ScrollController? scroll = null) =>
        VirtualizingPanel.Build(items.Get, (_, i) => i, rowBuilder, Math.Max(1, rowHeight), scroll, 0, overscan, null).MinHeight(120);

    /// <summary>Fixed-row-height virtualized scrolling list mounting only visible rows.</summary>
    public static Element VirtualList<TItem>(
        Func<IReadOnlyList<TItem>> items,
        float rowHeight,
        Func<TItem, int, Element> rowBuilder,
        int overscan = 2, ScrollController? scroll = null) =>
        VirtualizingPanel.Build(items, (_, i) => i, rowBuilder, Math.Max(1, rowHeight), scroll, 0, overscan, null).MinHeight(120);

    /// <summary>Modal dialog overlay mounted onto <see cref="UiTree.OverlayRoot"/> while <paramref name="open"/> is true.</summary>
    public static Element Dialog(
        Signal<bool> open,
        string title,
        Func<Element> body,
        Func<Element>? footer = null,
        float maxWidth = 440f,
        bool backdropBlur = true) =>
        Overlays.Dialog(open, title, body, footer, maxWidth, backdropBlur);

    /// <summary>Dropdown selector popping its option menu onto <see cref="UiTree.OverlayRoot"/>.</summary>
    public static Element Select(Signal<int> selectedIndex, string[] options, string placeholder = "请选择...") =>
        Overlays.Select(selectedIndex, options, placeholder);

    /// <summary>
    /// Segmented tab strip bound to an active tab index signal.
    /// Automatically switches to an interactive left/right scroll strip with ellipsis indicators
    /// (<c>‹ …</c> / <c>… ›</c>) when the available width is narrower than the tabs, unless the
    /// developer opts out via <see cref="Element.NoEllipsis"/> to enforce window minimum width instead.
    /// </summary>
    public static Element Tabs(Signal<int> activeIndex, params string[] labels) =>
        CreateTabs(activeIndex, labels.Length, i => Text(labels[i]));

    /// <summary>Creates a segmented tab bar whose labels update reactively (e.g. live item counts).</summary>
    public static Element Tabs(Signal<int> activeIndex, params Func<string>[] labels) =>
        CreateTabs(activeIndex, labels.Length, i => Text(labels[i]));

    private static Element CreateTabs(Signal<int> activeIndex, int count, Func<int, Element> createLabel)
    {
        const float tabGap = 4f;
        const float basePad = 4f;

        Signal<bool> isOverflow = State(false);
        Signal<bool> canLeft = State(false);
        Signal<bool> canRight = State(false);

        var items = new Element[count];
        for (int i = 0; i < count; i++)
        {
            int idx = i;
            Element tabLabel = createLabel(i).FontSize(13.5f).NoWrap();
            items[i] = Row(tabLabel)
                .Padding(7f, 14f)
                .Radius(8f)
                .Justify(Justify.Center)
                .AlignItems(Align.Center)
                .FlexShrink(0f)
                .Cursor(Cursor.Pointer)
                .Focusable(true)
                .AccessibleRole(AccessibilityRole.Tab, leaf: true)
                .AccessibleSelected(() => activeIndex.Get() == idx)
                .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
                .OnClick(() => activeIndex.Set(idx))
                .BindStyle(el =>
                {
                    Theme t = ThemeOf(el);
                    bool selected = activeIndex.Get() == idx;
                    tabLabel.FontWeight(selected ? FontWeight.SemiBold : FontWeight.Medium);
                    if (selected)
                    {
                        el.Background(t.CardBackground)
                          .Border(1f, t.Border)
                          .Color(t.Text)
                          .Hover(h => h.Background = t.CardBackground);
                    }
                    else
                    {
                        el.Background(default)
                          .Border(1f, default)
                          .Color(t.TextMuted)
                          .Hover(h => h.Background = t.SurfaceHover);
                    }
                });
        }

        Element outer = null!;
        Element viewport = null!;

        float TotalTabsWidth()
        {
            float sum = 0f;
            for (int i = 0; i < items.Length; i++)
            {
                sum += items[i].MeasuredSize.Width;
            }
            if (items.Length > 1) sum += tabGap * (items.Length - 1);
            return sum;
        }

        void SyncScrollButtons(float viewW)
        {
            float totalW = TotalTabsWidth();
            float maxScroll = MathF.Max(0f, totalW - viewW);
            float clamped = Math.Clamp(viewport.ScrollX, 0f, maxScroll);
            if (MathF.Abs(clamped - viewport.ScrollX) > 0.25f)
            {
                viewport.ScrollX = clamped;
                viewport.MarkLayoutDirty();
            }
            bool left = isOverflow.Peek() && clamped > 0.5f;
            bool right = isOverflow.Peek() && clamped < maxScroll - 0.5f;
            if (canLeft.Peek() != left) canLeft.Set(left);
            if (canRight.Peek() != right) canRight.Set(right);
        }

        void ScrollByStep(float delta)
        {
            if (!isOverflow.Peek()) return;
            float viewW = viewport.LayoutRect.W;
            float maxScroll = MathF.Max(0f, TotalTabsWidth() - viewW);
            if (maxScroll <= 0.5f) return;
            float next = Math.Clamp(viewport.ScrollX + delta, 0f, maxScroll);
            if (MathF.Abs(next - viewport.ScrollX) > 0.25f)
            {
                viewport.ScrollX = next;
                viewport.MarkLayoutDirty();
            }
            SyncScrollButtons(viewW);
        }

        void EnsureActiveVisible(int idx)
        {
            if (!isOverflow.Peek() || idx < 0 || idx >= items.Length) return;
            float viewW = viewport.LayoutRect.W;
            if (viewW <= 1f) return;
            float tabLeft = 0f;
            for (int i = 0; i < idx; i++)
            {
                tabLeft += items[i].MeasuredSize.Width + tabGap;
            }
            float tabRight = tabLeft + items[idx].MeasuredSize.Width;
            float maxScroll = MathF.Max(0f, TotalTabsWidth() - viewW);
            float next = viewport.ScrollX;
            if (tabLeft < next) next = tabLeft;
            else if (tabRight > next + viewW) next = tabRight - viewW;
            next = Math.Clamp(next, 0f, maxScroll);
            if (MathF.Abs(next - viewport.ScrollX) > 0.25f)
            {
                viewport.ScrollX = next;
                viewport.MarkLayoutDirty();
            }
            SyncScrollButtons(viewW);
        }

        Element MakeArrowButton(string glyph, string tooltip, Func<bool> enabled, Action onStep)
        {
            Element lbl = Text(glyph).FontSize(14f).FontWeight(FontWeight.SemiBold).NoWrap();
            return Row(lbl)
                .Width(22f)
                .Height(26f)
                .Radius(7f)
                .Justify(Justify.Center)
                .AlignItems(Align.Center)
                .FlexShrink(0f)
                .Cursor(Cursor.Pointer)
                .AccessibleHidden()
                .WithTooltip(tooltip)
                .OnClick(() => { if (enabled()) onStep(); })
                .BindStyle(el =>
                {
                    Theme t = ThemeOf(el);
                    bool on = enabled();
                    el.Background(on ? t.CardBackground : t.Surface)
                      .Border(1f, on ? t.Border : t.BorderSubtle)
                      .Color(on ? t.Text : t.TextMuted)
                      .Opacity(on ? 1f : 0.45f)
                      .Hover(h => h.Background = on ? t.SurfaceHover : t.Surface);
                });
        }

        Element MakeEllipsisIndicator(Func<bool> show, Action onStep) =>
            Text("…")
                .FontSize(12f)
                .Width(12f)
                .TextAlign(TextAlign.Center)
                .NoWrap()
                .FlexShrink(0f)
                .Cursor(Cursor.Pointer)
                .AccessibleHidden()
                .OnClick(() => { if (show()) onStep(); })
                .BindStyle(el =>
                {
                    bool visible = show();
                    el.Color(ThemeOf(el).TextMuted)
                      .Opacity(visible ? 1f : 0f)
                      .Cursor(visible ? Cursor.Pointer : Cursor.Default);
                });

        Element leftCtrl = Row(
            MakeArrowButton("‹", "向左移动标签", canLeft.Get, () => ScrollByStep(-MathF.Max(90f, viewport.LayoutRect.W * 0.65f))),
            MakeEllipsisIndicator(canLeft.Get, () => ScrollByStep(-MathF.Max(90f, viewport.LayoutRect.W * 0.65f)))
        )
            .Gap(2f)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .AccessibleHidden()
            .BindVisible(isOverflow.Get);

        Element rightCtrl = Row(
            MakeEllipsisIndicator(canRight.Get, () => ScrollByStep(MathF.Max(90f, viewport.LayoutRect.W * 0.65f))),
            MakeArrowButton("›", "向右移动标签", canRight.Get, () => ScrollByStep(MathF.Max(90f, viewport.LayoutRect.W * 0.65f)))
        )
            .Gap(2f)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .AccessibleHidden()
            .BindVisible(isOverflow.Get);

        viewport = Row(items)
            .Gap(tabGap)
            .Overflow(Overflow.Scroll)
            .FlexGrow(1f)
            .FlexShrink(1f)
            .MinWidth(0f);

        outer = Row(leftCtrl, viewport, rightCtrl)
            .Gap(4f)
            .Padding(basePad)
            .Radius(11f)
            .AlignItems(Align.Center)
            .Overflow(Overflow.Hidden)
            .MinWidth(MathF.Min(150f, MathF.Max(96f, count * 48f)))
            .AccessibleRole(AccessibilityRole.TabList)
            .BackgroundToken(ThemeColor.Surface)
            .BorderToken(1f, ThemeColor.BorderSubtle);

        outer.Arranging = (innerW, _) =>
        {
            bool allowOverflow = !(outer.Style.NoEllipsis ?? false);
            float totalW = TotalTabsWidth();
            bool nextOv = allowOverflow && innerW > 1f && totalW > innerW + 0.5f;
            if (isOverflow.Peek() != nextOv)
            {
                isOverflow.Set(nextOv);
                if (!nextOv)
                {
                    viewport.ScrollX = 0f;
                    if (canLeft.Peek()) canLeft.Set(false);
                    if (canRight.Peek()) canRight.Set(false);
                }
            }
        };

        viewport.Arranging = (viewW, _) =>
        {
            if (isOverflow.Peek())
            {
                SyncScrollButtons(viewW);
            }
            else if (viewport.ScrollX != 0f)
            {
                viewport.ScrollX = 0f;
            }
        };

        outer.OnScrollWheel((dx, dy) =>
        {
            if (!isOverflow.Peek()) return false;
            float delta = MathF.Abs(dx) > 0.01f ? dx : dy;
            if (MathF.Abs(delta) < 0.01f) return false;
            ScrollByStep(delta);
            return true;
        });

        outer.RunInScope(_ =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                int idx = activeIndex.Get();
                EnsureActiveVisible(idx);
            });
        });

        return outer;
    }

    /// <summary>Conditionally mounts <paramref name="whenTrue"/> or <paramref name="whenFalse"/> bound directly to a boolean signal/memo.</summary>
    public static Element Show(IReader<bool> condition, Func<Element> whenTrue, Func<Element>? whenFalse = null, bool keepAlive = false) =>
        Show(condition.Get, whenTrue, whenFalse, keepAlive);

    /// <summary>
    /// Conditionally mounts either <paramref name="whenTrue"/> or <paramref name="whenFalse"/>
    /// inside a retained slot container. When <paramref name="keepAlive"/> is true, inactive branches
    /// stay suspended in a 2-entry LRU cache instead of being destroyed and rebuilt on toggle.
    /// </summary>
    public static Element Show(Func<bool> condition, Func<Element> whenTrue, Func<Element>? whenFalse = null, bool keepAlive = false) =>
        Match(condition, show => show ? whenTrue() : whenFalse?.Invoke(), keepAlive ? 2 : 0);

    /// <summary>
    /// Multi-branch reactive view switcher bound directly to a <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.
    /// Ideal with C# <c>switch</c> expressions (e.g. tab routing). When <paramref name="keepAlive"/> is greater than 0,
    /// up to that many most-recently-used branch subtrees are retained in an LRU cache (preserving state, scroll,
    /// and text/layout caches) and least-recently-used inactive branches are disposed on eviction.
    /// </summary>
    public static Element Match<T>(IReader<T> source, Func<T, Element?> builder, int keepAlive = 0) =>
        Match(source.Get, builder, keepAlive);

    /// <summary>
    /// Multi-branch reactive view switcher that mounts the <see cref="Element"/> returned by
    /// <paramref name="builder"/> whenever <paramref name="selector"/> yields a new value.
    /// Set <paramref name="keepAlive"/> &gt; 0 to retain up to that many most-recently-used branches in an LRU cache.
    /// </summary>
    public static Element Match<T>(Func<T> selector, Func<T, Element?> builder, int keepAlive = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keepAlive);
        var host = new Element(ElementKind.Box);
        bool hasLast = false;
        T lastValue = default!;
        Owner? activeOwner = null;
        Element? activeNode = null;
        LruBranchCache<NullableKey<T>>? cache = keepAlive > 0 ? new LruBranchCache<NullableKey<T>>(keepAlive) : null;
        LruBranchCache<NullableKey<T>>.Entry? activeEntry = null;

        static void DisposeCachedEntry(Element container, LruBranchCache<NullableKey<T>>.Entry entry)
        {
            if (ReferenceEquals(entry.Node.Parent, container))
            {
                container.Remove(entry.Node);
            }
            else
            {
                entry.Node.DetachFromTree();
            }
            entry.Owner.Dispose();
        }

        host.RunInScope(scope =>
        {
            if (cache is not null)
            {
                Reactive.Reactive.OnCleanup(() =>
                {
                    activeEntry = null;
                    cache.Clear(e => DisposeCachedEntry(host, e));
                });
            }

            Reactive.Reactive.NewEffect(() =>
            {
                T current = selector();
                if (hasLast && EqualityComparer<T>.Default.Equals(lastValue, current)) return;
                hasLast = true;
                lastValue = current;

                if (cache is not null)
                {
                    if (activeEntry is not null)
                    {
                        host.SuspendChild(activeEntry.Node);
                        activeEntry = null;
                    }

                    var key = new NullableKey<T>(current);
                    if (cache.TryTouch(key, out var hit))
                    {
                        activeEntry = hit;
                        host.Visible(true);
                        host.ResumeChild(hit.Node);
                        return;
                    }

                    Owner cachedBranch = null!;
                    scope.Run(() => cachedBranch = Reactive.Reactive.NewOwner());
                    Element? cachedBuilt = null;
                    UiTree? cachedTree = host.Tree;
                    try
                    {
                        if (cachedTree is not null)
                        {
                            UiBuildScope.Run(cachedTree, host.Context, () => cachedBranch.Run(() => cachedBuilt = builder(current)));
                        }
                        else
                        {
                            cachedBranch.Run(() => cachedBuilt = builder(current));
                        }
                    }
                    catch
                    {
                        cachedBranch.Dispose();
                        throw;
                    }

                    if (cachedBuilt is null)
                    {
                        cachedBranch.Dispose();
                        if (host.Children.Count == 0)
                        {
                            host.Visible(false);
                        }
                        return;
                    }

                    var entry = new LruBranchCache<NullableKey<T>>.Entry(key, cachedBuilt, cachedBranch);
                    activeEntry = entry;
                    host.Visible(true);
                    host.Add(cachedBuilt);
                    cache.Put(entry, victim => DisposeCachedEntry(host, victim));
                    return;
                }

                Element? retiringNode = activeNode;
                Owner? retiringOwner = activeOwner;
                activeNode = null;
                activeOwner = null;

                if (retiringNode is not null)
                {
                    if (retiringNode.ExitStyle is not null && retiringNode.Style.Transition.HasValue)
                    {
                        Element ghost = retiringNode;
                        Owner? ghostOwner = retiringOwner;
                        ghost.BeginExit(() =>
                        {
                            host.Remove(ghost);
                            ghostOwner?.Dispose();
                            if (host.Children.Count == 0)
                            {
                                host.Visible(false);
                            }
                        });
                    }
                    else
                    {
                        host.Remove(retiringNode);
                        retiringOwner?.Dispose();
                    }
                }

                Owner branch = null!;
                scope.Run(() => branch = Reactive.Reactive.NewOwner());
                Element? built = null;
                UiTree? tree = host.Tree;
                if (tree is not null)
                {
                    UiBuildScope.Run(tree, host.Context, () => branch.Run(() => built = builder(current)));
                }
                else
                {
                    branch.Run(() => built = builder(current));
                }

                if (built is null)
                {
                    branch.Dispose();
                    if (host.Children.Count == 0)
                    {
                        host.Visible(false);
                    }
                    return;
                }

                activeOwner = branch;
                activeNode = built;
                host.Visible(true);
                host.Add(built);
            });
        });

        return host;
    }

    private static Theme ThemeOf(Element el) =>
        el.Tree?.Theme.Get() ?? Theme.Dark;
}
