using Luno.Core;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Immutable sequence of operations applied to each element's own style.</summary>
public sealed class Modifier
{
    private readonly Action<Element>? _apply;
    private Modifier(Action<Element>? apply) => _apply = apply;
    public static Modifier Create() => new(null);
    public Modifier Then(Action<Element> operation) => new(_apply + operation);
    internal void ApplyTo(Element target) => _apply?.Invoke(target);
    public Modifier Padding(float all) => Then(el => el.Padding(all));
    public Modifier Padding(float vertical, float horizontal) => Then(el => el.Padding(vertical, horizontal));
    public Modifier Radius(float radius) => Then(el => el.Radius(radius));
    public Modifier Gap(float gap) => Then(el => el.Gap(gap));
    public Modifier Background(Color color) => Then(el => el.Background(color));
    public Modifier Surface(bool border = true) => Then(el => el.Surface(border));
}

public static class ElementExtensions
{
    public static Element Apply(this Element el, Modifier modifier)
    {
        modifier.ApplyTo(el);
        return el;
    }

    public static Element Title(this Element el) => el.FontSize(22).Bold();
    public static Element Heading(this Element el) => el.FontSize(16).SemiBold();
    public static Element Body(this Element el) => el.FontSize(14).Regular();
    public static Element Caption(this Element el) => el.FontSize(12).Muted();
    public static Element Danger(this Element el) => el.ThemeStyle(static (e, t) => e.Color(t.Danger));
    public static Element Center(this Element el) => el.Justify(Justify.Center).AlignItems(Align.Center);
    public static Element SpaceBetween(this Element el) => el.Justify(Justify.SpaceBetween);
    public static Element Size(this Element el, float side) => el.Size(side, side);
    public static Element Expand(this Element el) => el.Grow().NoShrink();
    public static Element Panel(this Element el) => el.Padding(8, 12).Radius(10).Surface();
    public static Element Left(this Element el, float x) => el.Absolute(x, el.Style.Top, el.Style.Right, el.Style.Bottom);
    public static Element Right(this Element el, float x) => el.Absolute(el.Style.Left, el.Style.Top, x, el.Style.Bottom);
    public static Element Top(this Element el, float y) => el.Absolute(el.Style.Left, y, el.Style.Right, el.Style.Bottom);
    public static Element Bottom(this Element el, float y) => el.Absolute(el.Style.Left, el.Style.Top, el.Style.Right, y);

    public static Element Cover(this Element el)
    {
        el.Style.ImageFit = ImageFit.Cover;
        el.MarkPaintDirty();
        return el;
    }

    public static Element Placeholder(this Element el, string text)
    {
        Input(el).SetPlaceholder(text);
        return el;
    }

    public static Element OnSubmit(this Element el, Action<string> submit)
    {
        Input(el).Submit = submit;
        return el;
    }

    private static TextInputController Input(Element el) =>
        el.InputController ?? throw new InvalidOperationException("This method requires a TextInput.");

    public static Element Strikethrough(this Element el, bool enabled = true)
    {
        el.Style.Strikethrough = enabled;
        el.MarkPaintDirty();
        return el;
    }

    public static Element Muted(this Element el, bool muted) => el.ThemeStyle((e, t) => e.Color(muted ? t.TextMuted : t.Text));
    public static Element Muted(this Element el, Func<bool> muted) => el.ThemeStyle((e, t) => e.Color(muted() ? t.TextMuted : t.Text));
    public static Element Muted(this Element el, IReader<bool> muted) => el.Muted(muted.Get);
    public static Element Disabled(this Element el, Func<bool> value) => el.BindDisabled(value);
    public static Element Disabled(this Element el, IReader<bool> value) => el.BindDisabled(value);
    public static Element Visible(this Element el, Func<bool> value) => el.BindVisible(value);
    public static Element Visible(this Element el, IReader<bool> value) => el.BindVisible(value);

    public static Element Width(this Element el, Func<float> value) => el.BindStyle(e => e.Width(value()));
    public static Element Width(this Element el, IReader<float> value) => el.Width(value.Get);
    public static Element Height(this Element el, Func<float> value) => el.BindStyle(e => e.Height(value()));
    public static Element Height(this Element el, IReader<float> value) => el.Height(value.Get);
    public static Element MinWidth(this Element el, Func<float> value) => el.BindStyle(e => e.MinWidth(value()));
    public static Element MinWidth(this Element el, IReader<float> value) => el.MinWidth(value.Get);
    public static Element MinHeight(this Element el, Func<float> value) => el.BindStyle(e => e.MinHeight(value()));
    public static Element MinHeight(this Element el, IReader<float> value) => el.MinHeight(value.Get);
    public static Element MaxWidth(this Element el, Func<float> value) => el.BindStyle(e => e.MaxWidth(value()));
    public static Element MaxWidth(this Element el, IReader<float> value) => el.MaxWidth(value.Get);
    public static Element MaxHeight(this Element el, Func<float> value) => el.BindStyle(e => e.MaxHeight(value()));
    public static Element MaxHeight(this Element el, IReader<float> value) => el.MaxHeight(value.Get);
    public static Element Size(this Element el, Func<float> value) => el.BindStyle(e => e.Size(value()));
    public static Element Size(this Element el, IReader<float> value) => el.Size(value.Get);
    public static Element Padding(this Element el, Func<float> value) => el.BindStyle(e => e.Padding(value()));
    public static Element Padding(this Element el, IReader<float> value) => el.Padding(value.Get);
    public static Element Margin(this Element el, Func<float> value) => el.BindStyle(e => e.Margin(value()));
    public static Element Margin(this Element el, IReader<float> value) => el.Margin(value.Get);
    public static Element Radius(this Element el, Func<float> value) => el.BindStyle(e => e.Radius(value()));
    public static Element Radius(this Element el, IReader<float> value) => el.Radius(value.Get);
    public static Element Gap(this Element el, Func<float> value) => el.BindStyle(e => e.Gap(value()));
    public static Element Gap(this Element el, IReader<float> value) => el.Gap(value.Get);
    public static Element Grow(this Element el, Func<float> value) => el.BindStyle(e => e.Grow(value()));
    public static Element Grow(this Element el, IReader<float> value) => el.Grow(value.Get);
    public static Element Opacity(this Element el, Func<float> value) => el.BindStyle(e => e.Opacity(value()));
    public static Element Opacity(this Element el, IReader<float> value) => el.Opacity(value.Get);
    public static Element Scale(this Element el, Func<float> value) => el.BindStyle(e => e.Scale(value()));
    public static Element Scale(this Element el, IReader<float> value) => el.Scale(value.Get);
    public static Element FontSize(this Element el, Func<float> value) => el.BindStyle(e => e.FontSize(value()));
    public static Element FontSize(this Element el, IReader<float> value) => el.FontSize(value.Get);
    public static Element LineHeight(this Element el, Func<float> value) => el.BindStyle(e => e.LineHeight(value()));
    public static Element LineHeight(this Element el, IReader<float> value) => el.LineHeight(value.Get);
    public static Element Strikethrough(this Element el, Func<bool> value) => el.BindStyle(e => e.Strikethrough(value()));
    public static Element Strikethrough(this Element el, IReader<bool> value) => el.Strikethrough(value.Get);
    public static Element NoWrap(this Element el, Func<bool> value) => el.BindStyle(e => e.NoWrap(value()));
    public static Element NoWrap(this Element el, IReader<bool> value) => el.NoWrap(value.Get);
    public static Element NoEllipsis(this Element el, Func<bool> value) => el.BindStyle(e => e.NoEllipsis(value()));
    public static Element NoEllipsis(this Element el, IReader<bool> value) => el.NoEllipsis(value.Get);
    public static Element Italic(this Element el, Func<bool> value) => el.BindStyle(e => e.Italic(value()));
    public static Element Italic(this Element el, IReader<bool> value) => el.Italic(value.Get);
    public static Element Wrap(this Element el, Func<bool> value) => el.BindStyle(e => e.Wrap(value()));
    public static Element Wrap(this Element el, IReader<bool> value) => el.Wrap(value.Get);
    public static Element Color(this Element el, Func<Color> value) => el.BindStyle(e => e.Color(value()));
    public static Element Color(this Element el, IReader<Color> value) => el.Color(value.Get);
    public static Element Background(this Element el, Func<Color> value) => el.BindStyle(e => e.Background(value()));
    public static Element Background(this Element el, IReader<Color> value) => el.Background(value.Get);
}
