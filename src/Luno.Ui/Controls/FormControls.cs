// General-purpose form & layout controls: NumberInput (int/double), Expander, and MultiSelect.

using System;
using System.Collections.Generic;
using System.Globalization;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>Integer numeric input with +/- steppers, keyboard arrow support, and [min, max] clamping.</summary>
    public static Element NumberInput(
        Signal<int> value,
        int min = int.MinValue,
        int max = int.MaxValue,
        int step = 1,
        string? suffix = null)
    {
        if (step <= 0) step = 1;
        Signal<string> text = State(value.Peek().ToString(CultureInfo.InvariantCulture));
        bool syncing = false;

        void Commit(int next)
        {
            int clamped = Math.Clamp(next, min, max);
            syncing = true;
            try
            {
                value.Set(clamped);
                text.Set(clamped.ToString(CultureInfo.InvariantCulture));
            }
            finally
            {
                syncing = false;
            }
        }

        void ParseText(string raw)
        {
            if (syncing) return;
            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                Commit(parsed);
            }
            else
            {
                syncing = true;
                text.Set(value.Peek().ToString(CultureInfo.InvariantCulture));
                syncing = false;
            }
        }

        return BuildNumberInputShell(
            text,
            onStep: dir => Commit(value.Peek() + dir * step),
            onCommitText: ParseText,
            canDec: () => value.Get() > min,
            canInc: () => value.Get() < max,
            syncExternal: () =>
            {
                int v = value.Get();
                if (!syncing)
                {
                    string s = v.ToString(CultureInfo.InvariantCulture);
                    if (text.Peek() != s) text.Set(s);
                }
            },
            suffix: suffix);
    }

    /// <summary>Floating-point numeric input with +/- steppers, decimal precision, and [min, max] clamping.</summary>
    public static Element NumberInput(
        Signal<double> value,
        double min = double.NegativeInfinity,
        double max = double.PositiveInfinity,
        double step = 0.1,
        int decimals = 2,
        string? suffix = null)
    {
        if (step <= 0) step = 0.1;
        int places = Math.Clamp(decimals, 0, 6);
        string fmt = places == 0 ? "0" : "0." + new string('#', places);

        string Format(double v) => Math.Round(v, places).ToString(fmt, CultureInfo.InvariantCulture);

        Signal<string> text = State(Format(value.Peek()));
        bool syncing = false;

        void Commit(double next)
        {
            double clamped = Math.Round(Math.Clamp(next, min, max), places);
            syncing = true;
            try
            {
                value.Set(clamped);
                text.Set(Format(clamped));
            }
            finally
            {
                syncing = false;
            }
        }

        void ParseText(string raw)
        {
            if (syncing) return;
            if (double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed))
            {
                Commit(parsed);
            }
            else
            {
                syncing = true;
                text.Set(Format(value.Peek()));
                syncing = false;
            }
        }

        return BuildNumberInputShell(
            text,
            onStep: dir => Commit(value.Peek() + dir * step),
            onCommitText: ParseText,
            canDec: () => value.Get() > min + 1e-9,
            canInc: () => value.Get() < max - 1e-9,
            syncExternal: () =>
            {
                double v = value.Get();
                if (!syncing)
                {
                    string s = Format(v);
                    if (text.Peek() != s) text.Set(s);
                }
            },
            suffix: suffix);
    }

    private static Element BuildNumberInputShell(
        Signal<string> text,
        Action<int> onStep,
        Action<string> onCommitText,
        Func<bool> canDec,
        Func<bool> canInc,
        Action syncExternal,
        string? suffix)
    {
        Element decBtn = Button("−", () => onStep(-1))
            .Padding(4f, 9f)
            .Height(34f)
            .Radius(8f)
            .FlexShrink(0f)
            .BindStyle(el => el.Disabled(!canDec()));

        Element incBtn = Button("+", () => onStep(1))
            .Padding(4f, 9f)
            .Height(34f)
            .Radius(8f)
            .FlexShrink(0f)
            .BindStyle(el => el.Disabled(!canInc()));

        Element input = TextInput(text, onSubmit: onCommitText)
            .Height(34f)
            .MinWidth(68f)
            .FlexGrow(1f);
        Action<bool>? prevFocus = input.FocusChangedHandler;
        Action<KeyEvent>? prevKey = input.KeyDownHandler;
        input.OnFocusChanged(focused =>
            {
                prevFocus?.Invoke(focused);
                if (!focused) onCommitText(text.Peek());
            })
            .OnKeyDown(e =>
            {
                if (e.Key == Key.Up) { onStep(1); e.Handled = true; return; }
                if (e.Key == Key.Down) { onStep(-1); e.Handled = true; return; }
                prevKey?.Invoke(e);
            });

        Element row = Row(decBtn, input).Gap(4f).AlignItems(Align.Center);
        if (!string.IsNullOrEmpty(suffix))
        {
            row.Add(Label(suffix).FontSize(12.5f).Muted().NoWrap().Padding(0f, 4f));
        }
        row.Add(incBtn);
        row.RunInScope(_ => Reactive.Reactive.NewEffect(syncExternal));
        return row;
    }

    /// <summary>Collapsible section with clickable header chevron and lazy-mounted reactive content.</summary>
    public static Element Expander(
        string title,
        Func<Element> content,
        bool initiallyExpanded = false,
        Element? headerTrailing = null) =>
        Expander(title, State(initiallyExpanded), content, headerTrailing);

    /// <summary>Collapsible section bound to an external <see cref="Signal{T}"/> expanded state.</summary>
    public static Element Expander(
        string title,
        Signal<bool> expanded,
        Func<Element> content,
        Element? headerTrailing = null)
    {
        Element chevron = Label(() => expanded.Get() ? "▾" : "▸")
            .FontSize(12f)
            .Width(16f)
            .NoWrap()
            .BindStyle(el => el.Color(ThemeOf(el).TextMuted));

        Element titleEl = Label(title)
            .FontSize(13.5f)
            .FontWeight(FontWeight.SemiBold)
            .NoWrap()
            .BindStyle(el => el.Color(ThemeOf(el).Text));

        Element header = Row(chevron, titleEl, Spacer())
            .Gap(6f)
            .Padding(10f, 12f)
            .AlignItems(Align.Center)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .AccessibleRole(AccessibilityRole.Button, leaf: false)
            .AccessibleName(title)
            .OnClick(() => expanded.Update(v => !v))
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Hover(h => h.Background = t.SurfaceHover);
            });

        if (headerTrailing is not null)
        {
            Action<PointerEvent>? prevDown = headerTrailing.PointerDownHandler;
            headerTrailing.OnPointerDown(e =>
            {
                prevDown?.Invoke(e);
                e.Handled = true;
            });
            header.Add(headerTrailing);
        }

        Element bodySlot = Show(expanded, () =>
            Column(Divider(), Box(content()).Padding(10f, 12f)));

        return Column(header, bodySlot)
            .Radius(10f)
            .Overflow(Overflow.Hidden)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Background(t.Surface)
                  .Border(1f, t.Border);
            });
    }

    /// <summary>Multi-select dropdown widget popping a toggleable checklist onto <see cref="UiTree.OverlayRoot"/>.</summary>
    public static Element MultiSelect(
        Signal<IReadOnlyList<int>> selectedIndices,
        string[] options,
        string placeholder = "请选择...")
    {
        string FormatSummary(IReadOnlyList<int> sel)
        {
            if (sel.Count == 0) return placeholder;
            if (sel.Count <= 3)
            {
                var names = new List<string>(sel.Count);
                for (int i = 0; i < sel.Count; i++)
                {
                    int idx = sel[i];
                    if (idx >= 0 && idx < options.Length) names.Add(options[idx]);
                }
                return names.Count > 0 ? string.Join(", ", names) : placeholder;
            }
            return $"已选 {sel.Count} 项";
        }

        string FormatFull(IReadOnlyList<int> sel)
        {
            if (sel.Count == 0) return string.Empty;
            var names = new List<string>(sel.Count);
            for (int i = 0; i < sel.Count; i++)
            {
                int idx = sel[i];
                if (idx >= 0 && idx < options.Length) names.Add(options[idx]);
            }
            return string.Join("、", names);
        }

        Element summaryLabel = Label(() => FormatSummary(selectedIndices.Get()))
            .FontSize(13.5f)
            .MaxLines(1, ellipsis: true)
            .FlexGrow(1f)
            .MinWidth(0f)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Color(selectedIndices.Get().Count == 0 ? t.TextMuted : t.Text);
            });

        Element trigger = Row(
                summaryLabel,
                Label("▾").FontSize(12f).NoWrap().FlexShrink(0f))
            .Padding(8f, 12f)
            .Gap(8f)
            .MinWidth(120f)
            .Overflow(Overflow.Hidden)
            .Radius(10f)
            .Cursor(Cursor.Pointer)
            .Focusable(true)
            .AccessibleRole(AccessibilityRole.ComboBox, leaf: true)
            .AccessibleValue(() => FormatSummary(selectedIndices.Get()))
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
            .WithTooltip(() =>
            {
                IReadOnlyList<int> sel = selectedIndices.Peek();
                if (sel.Count == 0) return null;
                return (summaryLabel.CachedTextLayout?.IsTruncated == true || sel.Count > 3)
                    ? FormatFull(sel)
                    : null;
            }, delaySeconds: 0.30)
            .BindStyle(el =>
            {
                Theme t = ThemeOf(el);
                el.Background(t.Surface)
                  .Border(1f, t.Border)
                  .Color(t.Text)
                  .Hover(h => h.Background = t.SurfaceHover)
                  .Focused(f => { f.BorderWidth = 1.5f; f.BorderColor = t.Accent; });
            });

        trigger.OnClick(() =>
        {
            if (trigger.Tree is not { } tree) return;
            ShowMultiSelectPopup(tree, trigger, selectedIndices, options);
        });

        return trigger;
    }

    private static void ShowMultiSelectPopup(
        UiTree tree,
        Element trigger,
        Signal<IReadOnlyList<int>> selectedIndices,
        string[] options)
    {
        Overlays.DismissContextMenu(tree);
        Rect r = trigger.LayoutRect;
        float menuW = MathF.Max(200f, r.W);
        float estH = MathF.Min(280f, options.Length * 32f + 46f);
        float x = r.X;
        float y = r.Y + r.H + 4f;
        if (tree.ViewportWidth > 0f && x + menuW > tree.ViewportWidth - 8f)
            x = MathF.Max(8f, tree.ViewportWidth - menuW - 8f);
        if (tree.ViewportHeight > 0f && y + estH > tree.ViewportHeight - 8f)
            y = MathF.Max(8f, r.Y - estH - 4f);

        Owner popupOwner = tree.CreateChildOwner();
        Element backdrop = null!;
        bool closed = false;

        void Close()
        {
            if (closed) return;
            closed = true;
            if (backdrop is not null && backdrop.Parent == tree.OverlayRoot)
            {
                tree.OverlayRoot.Remove(backdrop);
            }
            popupOwner.Dispose();
        }

        void ToggleIndex(int idx)
        {
            IReadOnlyList<int> cur = selectedIndices.Peek();
            var next = new List<int>(cur.Count + 1);
            bool found = false;
            for (int i = 0; i < cur.Count; i++)
            {
                if (cur[i] == idx) found = true;
                else next.Add(cur[i]);
            }
            if (!found) next.Add(idx);
            next.Sort();
            selectedIndices.Set(next);
        }

        UiBuildScope.Run(tree, trigger.Context, () => popupOwner.Run(() =>
        {
            Element listCol = Column().Gap(2f).MaxHeight(220f).Scrollable();
            for (int i = 0; i < options.Length; i++)
            {
                int idx = i;
                string label = options[i];
                Element optLabel = Label(label)
                    .FontSize(13.5f)
                    .MaxLines(1, ellipsis: true)
                    .FlexGrow(1f)
                    .MinWidth(0f);
                Element row = Row(
                        Label(() => ContainsIndex(selectedIndices.Get(), idx) ? "☑" : "☐").FontSize(13.5f).Width(18f).NoWrap().FlexShrink(0f),
                        optLabel)
                    .Padding(6f, 10f)
                    .Gap(6f)
                    .Radius(7f)
                    .Overflow(Overflow.Hidden)
                    .Cursor(Cursor.Pointer)
                    .WithTooltip(() => optLabel.CachedTextLayout?.IsTruncated == true ? label : null, delaySeconds: 0.30)
                    .OnClick(() => ToggleIndex(idx))
                    .BindStyle(el =>
                    {
                        Theme t = tree.Theme.Get();
                        bool on = ContainsIndex(selectedIndices.Get(), idx);
                        el.Background(on ? new Color(t.Accent.R, t.Accent.G, t.Accent.B, 30) : default)
                          .Color(on ? t.Accent : t.Text)
                          .Hover(h => h.Background = t.SurfaceHover);
                    });
                listCol.Add(row);
            }

            Element actions = Row(
                Button("全选", () =>
                {
                    var all = new int[options.Length];
                    for (int i = 0; i < options.Length; i++) all[i] = i;
                    selectedIndices.Set(all);
                }).Padding(4f, 8f).FontSize(12f),
                Button("清空", () => selectedIndices.Set(Array.Empty<int>())).Padding(4f, 8f).FontSize(12f),
                Spacer(),
                PrimaryButton("完成", Close).Padding(4f, 10f).FontSize(12f)
            ).Gap(6f).Padding(4f, 4f);

            Element panel = Column(listCol, Divider(), actions)
                .Absolute(left: x, top: y)
                .Width(menuW)
                .Padding(6f)
                .Gap(4f)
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

            backdrop = new Element(ElementKind.Box)
                .Absolute(left: 0f, top: 0f, right: 0f, bottom: 0f)
                .ZIndex(900)
                .Focusable(true)
                .OnPointerDown(_ => Close())
                .OnKeyDown(e =>
                {
                    if (e.Key == Key.Escape)
                    {
                        Close();
                        e.Handled = true;
                    }
                });
            backdrop.Add(panel);
        }));

        Overlays.RegisterActiveMenu(tree, backdrop, Close);
        tree.OverlayRoot.Add(backdrop);
        tree.Focus(backdrop);
    }

    private static bool ContainsIndex(IReadOnlyList<int> list, int idx)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == idx) return true;
        }
        return false;
    }
}
