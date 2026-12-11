// Declarative C# widget factories inspired by MyGo's retained widget model.
// Every widget builds retained Element nodes once and binds reactive state
// via Luno.Reactive so updates touch only the affected nodes.

using System;
using Luno.Core;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

public static class Views
{
    /// <summary>Gets the active <see cref="UiTree"/>'s theme signal inside a view builder or effect.</summary>
    public static Theme CurrentTheme => UiBuildScope.Current?.Theme.Get() ?? Theme.Dark;

    public static Element Box(params Element[] children) =>
        new Element(ElementKind.Box).AddRange(children);

    public static Element Column(params Element[] children) =>
        new Element(ElementKind.Box).Direction(Direction.Column).AddRange(children);

    public static Element Row(params Element[] children) =>
        new Element(ElementKind.Box).Direction(Direction.Row).AlignItems(Align.Center).AddRange(children);

    public static Element Spacer(float flexGrow = 1f) =>
        new Element(ElementKind.Spacer).FlexGrow(flexGrow);

    public static Element Divider() =>
        new Element(ElementKind.Box)
            .Height(1f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Background(t.BorderSubtle);
            });

    public static Element Text(string content) =>
        new Element(ElementKind.Text) { TextContent = content };

    public static Element Text(Func<string> reactiveContent) =>
        new Element(ElementKind.Text).BindText(reactiveContent);

    /// <summary>Alias for <see cref="Text(string)"/> that avoids colliding with the <c>Luno.Text</c> namespace under <c>using static Luno.Ui.Views</c>.</summary>
    public static Element Label(string content) => Text(content);

    /// <summary>Alias for <see cref="Text(Func{string})"/> that avoids colliding with the <c>Luno.Text</c> namespace under <c>using static Luno.Ui.Views</c>.</summary>
    public static Element Label(Func<string> reactiveContent) => Text(reactiveContent);

    public static Element Card(params Element[] children) =>
        Column(children)
            .Padding(24f)
            .Gap(16f)
            .Radius(18f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Background(t.CardBackground)
                  .Border(1f, t.Border)
                  .Shadow(0f, 10f, 28f, t.Shadow);
            });

    public static Element Badge(string text) =>
        CreateBadge(Text(text));

    public static Element Badge(Func<string> reactiveText) =>
        CreateBadge(Text(reactiveText));

    private static Element CreateBadge(Element label)
    {
        label.FontSize(12f).FontWeight(FontWeight.SemiBold).NoWrap();
        return Row(label)
            .Padding(4f, 10f)
            .Radius(999f)
            .Justify(Justify.Center)
            .FlexShrink(0f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Background(t.BadgeBackground)
                  .Color(t.BadgeText);
            });
    }

    public static Element Button(string label, Action? onClick = null) =>
        CreateButton(Text(label), primary: false, onClick);

    public static Element Button(Func<string> reactiveLabel, Action? onClick = null) =>
        CreateButton(Text(reactiveLabel), primary: false, onClick);

    public static Element PrimaryButton(string label, Action? onClick = null) =>
        CreateButton(Text(label), primary: true, onClick);

    public static Element PrimaryButton(Func<string> reactiveLabel, Action? onClick = null) =>
        CreateButton(Text(reactiveLabel), primary: true, onClick);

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
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                if (primary)
                {
                    el.Background(t.Accent)
                      .Border(0f, default)
                      .Color(t.AccentText)
                      .Hover(h => h.Background = t.AccentHover)
                      .Pressed(p => p.Background = t.AccentPressed);
                }
                else
                {
                    el.Background(t.Surface)
                      .Border(1f, t.Border)
                      .Color(t.Text)
                      .Hover(h => h.Background = t.SurfaceHover)
                      .Pressed(p => p.Background = t.SurfacePressed);
                }
            });

        if (onClick is not null)
        {
            btn.OnClick(onClick);
        }
        return btn;
    }

    public static Element Checkbox(Signal<bool> value, string label)
    {
        Element mark = Text("✓")
            .FontSize(12f)
            .FontWeight(FontWeight.Bold)
            .NoWrap()
            .BindVisible(() => value.Get());

        Element box = Row(mark)
            .Size(20f, 20f)
            .Justify(Justify.Center)
            .AlignItems(Align.Center)
            .Radius(6f)
            .FlexShrink(0f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                bool on = value.Get();
                if (on)
                {
                    el.Background(t.Accent)
                      .Border(0f, default)
                      .Color(t.AccentText);
                }
                else
                {
                    el.Background(t.Surface)
                      .Border(1.5f, t.Border)
                      .Color(t.AccentText);
                }
            });

        Element text = Text(label)
            .FontSize(14f)
            .NoWrap()
            .BindStyle(el => el.Color(ThemeOf(el).Text));

        return Row(box, text)
            .Gap(8f)
            .Padding(4f, 6f)
            .Radius(8f)
            .AlignItems(Align.Center)
            .FlexShrink(0f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Hover(h => h.Background = t.Surface)
                  .Pressed(p => p.Background = t.SurfacePressed);
            })
            .OnClick(() => value.Update(v => !v));
    }

    /// <summary>
    /// Conditionally mounts either <paramref name="whenTrue"/> or <paramref name="whenFalse"/>
    /// inside a retained slot container. Unmounted branches have their reactive owners disposed.
    /// </summary>
    public static Element Show(Func<bool> condition, Func<Element> whenTrue, Func<Element>? whenFalse = null)
    {
        var host = new Element(ElementKind.Box);
        bool? lastState = null;
        Owner? branchOwner = null;

        host.RunInScope(scope =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                bool show = condition();
                if (lastState == show) return;
                lastState = show;

                branchOwner?.Dispose();
                branchOwner = null;
                host.ClearChildren();

                Func<Element>? builder = show ? whenTrue : whenFalse;
                if (builder is null)
                {
                    host.Visible(false);
                    return;
                }

                host.Visible(true);
                Owner branch = null!;
                scope.Run(() => branch = Reactive.Reactive.NewOwner());
                branchOwner = branch;
                Element? built = null;
                UiTree? tree = host.Tree;
                if (tree is not null)
                {
                    UiBuildScope.Run(tree, () => branch.Run(() => built = builder()));
                }
                else
                {
                    branch.Run(() => built = builder());
                }
                if (built is not null)
                {
                    host.Add(built);
                }
            });
        });

        return host;
    }

    private static Theme ThemeOf(Element el) =>
        el.Tree?.Theme.Get() ?? Theme.Dark;
}
