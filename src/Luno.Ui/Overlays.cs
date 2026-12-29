// Overlay & popup widgets rendered on UiTree.OverlayRoot (above clipping containers):
// Dialog (modal), Select (dropdown), ContextMenu, Tooltip, and Toast notifications.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

public enum ToastKind : byte
{
    Info = 0,
    Success = 1,
    Danger = 2,
}

public readonly record struct MenuItem(string Label, Action? OnClick = null, bool Disabled = false, bool IsSeparator = false)
{
    public static readonly MenuItem Separator = new(string.Empty, null, false, true);
}

public static class Overlays
{
    private sealed class ActiveMenuEntry(Element backdrop, Action? dismiss)
    {
        public readonly Element Backdrop = backdrop;
        public readonly Action? Dismiss = dismiss;
    }

    private static readonly ConditionalWeakTable<UiTree, ActiveMenuEntry> ActiveMenus = new();
    private static readonly ConditionalWeakTable<UiTree, Element> ToastStacks = new();

    internal static void RegisterActiveMenu(UiTree tree, Element backdrop, Action? dismiss = null)
    {
        DismissContextMenu(tree);
        ActiveMenus.AddOrUpdate(tree, new ActiveMenuEntry(backdrop, dismiss));
    }

    /// <summary>Opens a floating context menu at (<paramref name="xDip"/>, <paramref name="yDip"/>) inside <paramref name="tree"/>.</summary>
    public static void ShowContextMenu(UiTree tree, float xDip, float yDip, params MenuItem[] items) =>
        ShowContextMenu(tree, xDip, yDip, minWidth: 196f, highlightedIndex: -1, items);

    internal static void ShowContextMenu(UiTree tree, float xDip, float yDip, float minWidth, int highlightedIndex, params MenuItem[] items)
    {
        DismissContextMenu(tree);
        if (items.Length == 0) return;

        float menuW = MathF.Max(150f, minWidth);
        float estH = 12f;
        foreach (MenuItem it in items) estH += it.IsSeparator ? 9f : 32f;

        float x = xDip;
        float y = yDip;
        if (tree.ViewportWidth > 0f && x + menuW > tree.ViewportWidth - 8f)
            x = MathF.Max(8f, tree.ViewportWidth - menuW - 8f);
        if (tree.ViewportHeight > 0f && y + estH > tree.ViewportHeight - 8f)
            y = MathF.Max(8f, tree.ViewportHeight - estH - 8f);

        Element backdrop = new Element(ElementKind.Box)
            .Absolute(left: 0f, top: 0f, right: 0f, bottom: 0f)
            .ZIndex(900)
            .OnPointerDown(_ => DismissContextMenu(tree))
            .OnSecondaryClick(e => { DismissContextMenu(tree); e.Handled = true; })
            .OnKeyDown(e =>
            {
                if (e.Key == Key.Escape)
                {
                    DismissContextMenu(tree);
                    e.Handled = true;
                }
            });

        Element panel = Views.Column()
            .Absolute(left: x, top: y)
            .Width(menuW)
            .Padding(6f)
            .Gap(2f)
            .Radius(12f)
            .ZIndex(901)
            .Enter(e => { e.Opacity = 0f; e.TranslateY = -4f; })
            .Transition(AnimationSpec.Fast)
            .OnPointerDown(e => e.Handled = true)
            .BindStyle(el =>
            {
                Theme t = tree.Theme.Get();
                el.Background(t.CardBackground)
                  .Border(1f, t.Border)
                  .Shadow(0f, 10f, 28f, t.Shadow);
            });

        for (int i = 0; i < items.Length; i++)
        {
            MenuItem item = items[i];
            if (item.IsSeparator)
            {
                panel.Add(Views.Divider().Margin(4f, 6f));
                continue;
            }
            MenuItem captured = item;
            bool isSelected = i == highlightedIndex;
            Element itemLabel = Views.Label(captured.Label)
                .FontSize(13.5f)
                .FontWeight(isSelected ? FontWeight.SemiBold : FontWeight.Regular)
                .MaxLines(1, ellipsis: true)
                .FlexGrow(1f)
                .MinWidth(0f);
            Element row = Views.Row(itemLabel)
                .Padding(6f, 10f)
                .Radius(7f)
                .Overflow(Overflow.Hidden)
                .Cursor(Cursor.Pointer)
                .Disabled(captured.Disabled)
                .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
                .BindStyle(el =>
                {
                    Theme t = tree.Theme.Get();
                    el.Background(isSelected ? new Color(t.Accent.R, t.Accent.G, t.Accent.B, 34) : default)
                      .Color(isSelected ? t.Accent : t.Text)
                      .Hover(h => h.Background = t.SurfaceHover)
                      .Pressed(p => p.Background = t.SurfacePressed);
                })
                .WithTooltip(() => itemLabel.CachedTextLayout?.IsTruncated == true ? captured.Label.TrimStart('✓', ' ') : null, delaySeconds: 0.30)
                .OnClick(() =>
                {
                    DismissContextMenu(tree);
                    captured.OnClick?.Invoke();
                });
            panel.Add(row);
        }

        backdrop.Add(panel);
        ActiveMenus.AddOrUpdate(tree, new ActiveMenuEntry(backdrop, null));
        tree.OverlayRoot.Add(backdrop);
        tree.Focus(backdrop);
    }

    public static void DismissContextMenu(UiTree tree)
    {
        if (ActiveMenus.TryGetValue(tree, out ActiveMenuEntry? existing))
        {
            ActiveMenus.Remove(tree);
            if (existing.Dismiss is not null)
            {
                existing.Dismiss();
            }
            else if (existing.Backdrop.Parent == tree.OverlayRoot)
            {
                tree.OverlayRoot.Remove(existing.Backdrop);
            }
        }
    }

    /// <summary>Shows a transient auto-dismissing toast banner in the bottom-right corner.</summary>
    public static void ShowToast(UiTree tree, string message, ToastKind kind = ToastKind.Info, double durationSeconds = 2.6)
    {
        if (!ToastStacks.TryGetValue(tree, out Element? stack) || stack.Parent != tree.OverlayRoot)
        {
            stack = Views.Column()
                .Absolute(right: 20f, bottom: 20f)
                .Gap(8f)
                .AlignItems(Align.End)
                .ZIndex(950);
            stack.NonBlockingOverlay = true;
            ToastStacks.AddOrUpdate(tree, stack);
            tree.OverlayRoot.Add(stack);
        }

        Element toast = Views.Row(
                Views.Label(message).FontSize(13.5f).FontWeight(FontWeight.Medium).NoWrap())
            .Padding(10f, 16f)
            .Radius(11f)
            .AccessibleRole(AccessibilityRole.Text, leaf: true)
            .AccessibleName(message)
            .AccessibleLive(kind == ToastKind.Danger ? AccessibilityLiveRegion.Assertive : AccessibilityLiveRegion.Polite)
            .Enter(e => { e.Opacity = 0f; e.TranslateY = 12f; })
            .Exit(e => { e.Opacity = 0f; e.TranslateY = 8f; })
            .Transition(AnimationSpec.Normal)
            .BindStyle(el =>
            {
                Theme t = tree.Theme.Get();
                Color accent = kind switch
                {
                    ToastKind.Success => t.Success,
                    ToastKind.Danger => t.Danger,
                    _ => t.Accent,
                };
                el.Background(t.CardBackground)
                  .Border(1.5f, new Color(accent.R, accent.G, accent.B, 170))
                  .Color(t.Text)
                  .Shadow(0f, 8f, 22f, t.Shadow);
            });

        stack.Add(toast);
        tree.Clock.ScheduleAfter(durationSeconds, () =>
        {
            if (toast.Parent == stack)
            {
                toast.BeginExit(() =>
                {
                    stack.Remove(toast);
                    if (stack.Children.Count == 0)
                    {
                        ToastStacks.Remove(tree);
                        if (stack.Parent == tree.OverlayRoot)
                        {
                            tree.OverlayRoot.Remove(stack);
                        }
                    }
                });
            }
        });
    }

    /// <summary>Attaches a hover tooltip to <paramref name="target"/> rendered in <see cref="UiTree.OverlayRoot"/>.</summary>
    public static Element WithTooltip(this Element target, string text, double delaySeconds = 0.42) =>
        WithTooltip(target, () => text, delaySeconds);

    /// <summary>Attaches a dynamic hover tooltip to <paramref name="target"/>; returning null/empty suppresses display.</summary>
    public static Element WithTooltip(this Element target, Func<string?> textProvider, double delaySeconds = 0.42)
    {
        int timerId = 0;
        Element? tip = null;
        UiTree? activeTree = null;

        void Hide()
        {
            UiTree? tr = activeTree ?? target.Tree;
            if (tr is not null && timerId != 0)
            {
                tr.Clock.CancelTimer(timerId);
            }
            timerId = 0;
            if (tip is not null && tr is not null)
            {
                tr.OverlayRoot.Remove(tip);
                tip = null;
            }
            activeTree = null;
        }

        Action? prevEnter = target.PointerEnterHandler;
        Action? prevLeave = target.PointerLeaveHandler;
        Action<PointerEvent>? prevDown = target.PointerDownHandler;

        target.RunInScope(_ => Reactive.Reactive.OnCleanup(Hide));

        target.OnPointerEnter(() =>
        {
            prevEnter?.Invoke();
            if (target.Tree is not { } tree) return;
            Hide();
            activeTree = tree;
            timerId = tree.Clock.ScheduleAfter(delaySeconds, () =>
            {
                timerId = 0;
                if (!target.IsHovered || target.Tree is null) return;
                string? text = textProvider();
                if (string.IsNullOrEmpty(text)) return;

                Rect r = target.LayoutRect;
                float maxTipW = tree.ViewportWidth > 0f ? MathF.Min(420f, MathF.Max(180f, tree.ViewportWidth - 16f)) : 420f;
                float x = r.X;
                float y = r.Y + r.H + 6f;
                if (tree.ViewportHeight > 0f && y + 40f > tree.ViewportHeight)
                {
                    y = MathF.Max(6f, r.Y - 40f);
                }
                if (tree.ViewportWidth > 0f && x + MathF.Min(maxTipW, 260f) > tree.ViewportWidth - 8f)
                {
                    x = MathF.Max(8f, tree.ViewportWidth - MathF.Min(maxTipW, 260f) - 8f);
                }

                tip = Views.Row(Views.Label(text).FontSize(12f).MaxWidth(maxTipW - 20f))
                    .Absolute(left: x, top: y)
                    .MaxWidth(maxTipW)
                    .Padding(6f, 10f)
                    .Radius(7f)
                    .ZIndex(980)
                    .PassThroughPointer(true)
                    .Enter(e => { e.Opacity = 0f; e.TranslateY = -3f; })
                    .Transition(AnimationSpec.Fast)
                    .BindStyle(el =>
                    {
                        Theme th = tree.Theme.Get();
                        el.Background(th.CardBackground)
                          .Border(1f, th.Border)
                          .Color(th.Text)
                          .Shadow(0f, 6f, 16f, th.Shadow);
                    });
                tip.NonBlockingOverlay = true;
                tree.OverlayRoot.Add(tip);
            });
        });

        target.OnPointerLeave(() =>
        {
            prevLeave?.Invoke();
            Hide();
        });

        target.OnPointerDown(pe =>
        {
            Hide();
            prevDown?.Invoke(pe);
        });

        return target;
    }

    /// <summary>Mounts a modal dialog overlay onto <see cref="UiTree.OverlayRoot"/> while <paramref name="open"/> is true.</summary>
    public static Element Dialog(
        Signal<bool> open,
        string title,
        Func<Element> body,
        Func<Element>? footer = null,
        float maxWidth = 440f,
        bool backdropBlur = true)
    {
        // Lightweight anchor element in the normal tree whose Reactive effect manages the overlay layer.
        var anchor = new Element(ElementKind.Box).Visible(false);
        Element? activeOverlay = null;
        Owner? overlayOwner = null;
        UiTree? mountedTree = null;

        anchor.RunInScope(scope =>
        {
            Reactive.Reactive.OnCleanup(() =>
            {
                UiTree? tr = mountedTree ?? anchor.Tree;
                if (activeOverlay is not null && tr is not null)
                {
                    tr.OverlayRoot.Remove(activeOverlay);
                }
                overlayOwner?.Dispose();
                activeOverlay = null;
                overlayOwner = null;
                mountedTree = null;
            });

            Reactive.Reactive.NewEffect(() =>
            {
                bool isOpen = open.Get();
                UiTree? tree = anchor.Tree;
                if (tree is null) return;
                mountedTree = tree;

                if (!isOpen)
                {
                    if (activeOverlay is not null)
                    {
                        Element closing = activeOverlay;
                        Owner? closingOwner = overlayOwner;
                        activeOverlay = null;
                        overlayOwner = null;
                        closing.BeginExit(() =>
                        {
                            tree.OverlayRoot.Remove(closing);
                            closingOwner?.Dispose();
                        });
                    }
                    return;
                }

                if (activeOverlay is not null) return;

                Owner own = null!;
                scope.Run(() => own = Reactive.Reactive.NewOwner());
                overlayOwner = own;

                Element overlay = null!;
                UiBuildScope.Run(tree, anchor.Context, () => own.Run(() =>
                {
                    Element card = Views.Card(
                        Views.Row(
                            Views.Label(title)
                                .FontSize(17f)
                                .FontWeight(FontWeight.Bold)
                                .BindStyle(el => el.Color(tree.Theme.Get().Text)),
                            Views.Spacer(),
                            Views.Button("×", () => open.Set(false))
                                .Padding(4f, 10f)
                                .AccessibleName("Close")
                                .WithTag("dialog-close")
                        ).Gap(10f).NoShrink(),
                        Views.Divider().NoShrink(),
                        Views.ScrollView(body())
                            .FlexShrink(1f)
                            .MinHeight(0f)
                            .WithTag("dialog-body")
                    )
                    .Width(maxWidth)
                    .AccessibleRole(AccessibilityRole.Dialog)
                    .AccessibleName(title)
                    .AccessibleModal(true)
                    .Enter(e => { e.Opacity = 0f; e.Scale = 0.94f; e.TranslateY = 8f; })
                    .Exit(e => { e.Opacity = 0f; e.Scale = 0.96f; })
                    .Transition(AnimationSpec.Snappy)
                    .OnPointerDown(e => e.Handled = true)
                    .WithTag("dialog-card");

                    if (footer is not null)
                    {
                        card.Add(Views.Divider().NoShrink());
                        card.Add(footer().NoShrink());
                    }

                    overlay = Views.Column(card)
                        .Absolute(left: 0f, top: 0f, right: 0f, bottom: 0f)
                        .Justify(Justify.Center)
                        .AlignItems(Align.Center)
                        .Padding(24f)
                        .ZIndex(800)
                        .Background(new Color(8, 12, 22, 148))
                        .Enter(e => e.Opacity = 0.02f)
                        .Exit(e => e.Opacity = 0f)
                        .Transition(AnimationSpec.Fast)
                        .Focusable(true)
                        .WithTag("dialog-backdrop")
                        .OnPointerDown(e =>
                        {
                            if (!e.Handled) open.Set(false);
                        })
                        .OnKeyDown(e =>
                        {
                            if (e.Key == Key.Escape)
                            {
                                open.Set(false);
                                e.Handled = true;
                            }
                        });

                    if (backdropBlur)
                    {
                        overlay.BackdropBlur(8f);
                    }
                }));

                activeOverlay = overlay;
                tree.OverlayRoot.Add(overlay);
                tree.Focus(overlay);
            });
        });

        return anchor;
    }

    /// <summary>Dropdown selector widget that pops its option list onto <see cref="UiTree.OverlayRoot"/>.</summary>
    public static Element Select(Signal<int> selectedIndex, string[] options, string placeholder = "请选择...")
    {
        string CurrentDisplay()
        {
            int idx = selectedIndex.Peek();
            return idx >= 0 && idx < options.Length ? options[idx] : placeholder;
        }

        Element valueLabel = Views.Label(() =>
            {
                int idx = selectedIndex.Get();
                return idx >= 0 && idx < options.Length ? options[idx] : placeholder;
            })
            .FontSize(13.5f)
            .MaxLines(1, ellipsis: true)
            .FlexGrow(1f)
            .MinWidth(0f);

        Element trigger = Views.Row(
                valueLabel,
                Views.Label("▾").FontSize(12f).NoWrap().FlexShrink(0f))
            .Padding(8f, 12f)
            .Gap(8f)
            .MinWidth(120f)
            .Overflow(Overflow.Hidden)
            .Radius(10f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .AccessibleRole(AccessibilityRole.ComboBox, leaf: true)
            .AccessibleValue(() =>
            {
                int idx = selectedIndex.Get();
                return idx >= 0 && idx < options.Length ? options[idx] : placeholder;
            })
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
            .WithTooltip(() => valueLabel.CachedTextLayout?.IsTruncated == true ? CurrentDisplay() : null, delaySeconds: 0.30)
            .BindStyle(el =>
            {
                Theme t = el.Tree?.Theme.Get() ?? Theme.Dark;
                el.Background(t.Surface)
                  .Border(1f, t.Border)
                  .Color(t.Text)
                  .Hover(h => h.Background = t.SurfaceHover)
                  .Focused(f => { f.BorderWidth = 1.5f; f.BorderColor = t.Accent; });
            });

        trigger.OnClick(() =>
        {
            if (trigger.Tree is not { } tree) return;
            var menuItems = new MenuItem[options.Length];
            int current = selectedIndex.Peek();
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                string prefix = idx == current ? "✓ " : "   ";
                menuItems[i] = new MenuItem(prefix + options[i], () => selectedIndex.Set(idx));
            }
            Rect r = trigger.LayoutRect;
            ShowContextMenu(tree, r.X, r.Y + r.H + 4f, minWidth: MathF.Max(160f, r.W), highlightedIndex: current, menuItems);
        });

        return trigger;
    }
}
