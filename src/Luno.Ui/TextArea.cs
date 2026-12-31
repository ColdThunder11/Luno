// Multiline TextArea widget with word wrapping, vertical scrolling, Up/Down
// navigation preserving preferred X column, Chinese IME inline composition,
// selection, clipboard, and 530ms caret blink.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal sealed class TextAreaController
{
    private readonly Element _el;
    private readonly Signal<string> _value;
    private readonly string _placeholder;
    private readonly bool _readOnly;
    private readonly bool _autoFollowBottom;

    private int _caret;
    private int _anchor;
    private float _preferredX = -1f;
    private string _composition = string.Empty;
    private int _compCaret;
    private float _scrollY;
    private bool _pinnedToBottom;

    private bool _caretVisible = true;
    private int _blinkTimerId;
    private const double BlinkIntervalSeconds = 0.53;

    private TextLayout? _layout;
    private string? _layoutText;
    private TextStyle _layoutStyle;
    private float _layoutWidth = -1f;
    private readonly TextUndoStack _undo = new();

    public TextAreaController(Element el, Signal<string> value, string placeholder, bool readOnly = false, bool autoFollowBottom = false)
    {
        _el = el;
        _value = value;
        _placeholder = placeholder;
        _readOnly = readOnly;
        _autoFollowBottom = autoFollowBottom;
        _pinnedToBottom = autoFollowBottom;
        _caret = _anchor = readOnly ? 0 : (value.Peek() ?? string.Empty).Length;

        el.AcceptsTextInput = !readOnly;
        el.AccessibleRole(AccessibilityRole.TextArea, leaf: true)
          .AccessibleValue(() => value.Get() ?? string.Empty, readOnly ? null : s => value.Set(s.Replace("\r\n", "\n").Replace('\r', '\n')));
        if (!string.IsNullOrEmpty(placeholder)) el.AccessibleDescription(placeholder);
        el.Focusable(true)
          .Cursor(Cursor.Text)
          .Overflow(Overflow.Hidden)
          .MinHeight(96f)
          .Padding(new Edges(10f, 16f, 10f, 12f))
          .Radius(10f)
          .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
          .OnPointerDown(HandlePointerDown)
          .OnPointerMove(HandlePointerMove)
          .OnKeyDown(HandleKeyDown)
          .OnTextInput(HandleTextInput)
          .OnTextComposition(HandleTextComposition)
          .OnFocusChanged(HandleFocusChanged)
          .OnCustomPaint(Paint, volatilePaint: false)
          .WithCaretRect(GetCaretRectDip);

        el.ScrollWheelHandler = (dx, dy) =>
        {
            _ = dx;
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            if (tl is null) return false;
            (_, _, _, float innerH) = InnerBox();
            float maxScroll = MathF.Max(0f, tl.Height - innerH);
            float next = Math.Clamp(_scrollY + dy, 0f, maxScroll);
            _pinnedToBottom = _autoFollowBottom && (maxScroll - next <= 24f);
            if (MathF.Abs(next - _scrollY) < 0.01f) return false;
            _scrollY = next;
            _el.MarkPaintDirty();
            return true;
        };

        el.ScrollbarMetricsProvider = () =>
        {
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            (_, _, _, float innerH) = InnerBox();
            float contentH = tl?.Height ?? 0f;
            float maxScroll = MathF.Max(0f, contentH - innerH);
            SyncStickyScroll(maxScroll);
            return (contentH, innerH, _scrollY);
        };

        el.ScrollToYHandler = nextY =>
        {
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            if (tl is null) return;
            (_, _, _, float innerH) = InnerBox();
            float maxScroll = MathF.Max(0f, tl.Height - innerH);
            float clamped = Math.Clamp(nextY, 0f, maxScroll);
            _pinnedToBottom = _autoFollowBottom && (maxScroll - clamped <= 24f);
            if (MathF.Abs(clamped - _scrollY) < 0.01f) return;
            _scrollY = clamped;
            _el.MarkPaintDirty();
        };

        el.BackgroundToken(ThemeColor.Surface)
          .BorderToken(1.5f, ThemeColor.Border)
          .TextColorToken(ThemeColor.Text)
          .Hover(static h => h.SetBorderColorToken(ThemeColor.AccentBorder))
          .Focused(static f =>
          {
              f.SetBorderColorToken(ThemeColor.Accent);
              f.BorderWidth = 2f;
          });

        el.BindValue(() => value.Get() ?? string.Empty, (e, cur) =>
        {
            if (_caret > cur.Length) _caret = cur.Length;
            if (_anchor > cur.Length) _anchor = cur.Length;
            if (cur.Length == 0)
            {
                _scrollY = 0f;
                _pinnedToBottom = _autoFollowBottom;
            }
            e.MarkPaintDirty();
        });
    }

    private (int Start, int End) Selection => _anchor <= _caret ? (_anchor, _caret) : (_caret, _anchor);
    private bool HasSelection => _anchor != _caret;

    private string BuildDisplayText(out int compStart, out int compLen, out int visualCaret)
    {
        string raw = _value.Peek() ?? string.Empty;
        int c = Math.Clamp(_caret, 0, raw.Length);
        int a = Math.Clamp(_anchor, 0, raw.Length);
        (int s0, int s1) = a <= c ? (a, c) : (c, a);

        if (_composition.Length > 0)
        {
            compStart = s0;
            compLen = _composition.Length;
            visualCaret = s0 + Math.Clamp(_compCaret, 0, _composition.Length);
            return string.Concat(raw.AsSpan(0, s0), _composition, raw.AsSpan(s1));
        }

        compStart = 0;
        compLen = 0;
        visualCaret = c;
        return raw;
    }

    private (float InnerX, float InnerY, float InnerW, float InnerH) InnerBox()
    {
        Edges pad = _el.Style.Padding ?? Edges.Zero;
        float bw = _el.Style.BorderWidth ?? 0f;
        Rect r = _el.LayoutRect;
        return (
            r.X + pad.Left + bw,
            r.Y + pad.Top + bw,
            MathF.Max(1f, r.W - pad.Horizontal - bw * 2f),
            MathF.Max(1f, r.H - pad.Vertical - bw * 2f));
    }

    private TextLayout? EnsureLayout(string text)
    {
        TextSystem? ts = _el.Tree?.TextSystem;
        if (ts is null) return null;
        (_, _, float innerW, _) = InnerBox();
        Style s = _el.Style;
        var style = new TextStyle(
            s.FontFamily ?? "system-ui",
            s.FontSize ?? 14f,
            s.FontWeight ?? FontWeight.Regular,
            s.Italic ?? false,
            s.LineHeight ?? 21f);

        if (_layout is not null
            && _layoutText == text
            && _layoutStyle == style
            && MathF.Abs(_layoutWidth - innerW) < 0.5f)
        {
            return _layout;
        }
        if (_layout is not null
            && _layoutStyle == style
            && MathF.Abs(_layoutWidth - innerW) < 0.5f)
        {
            _layout = ts.LayoutAppend(_layout, text, in style, maxWidth: innerW);
        }
        else
        {
            _layout = ts.Layout(text, in style, maxWidth: innerW);
        }
        _layoutText = text;
        _layoutStyle = style;
        _layoutWidth = innerW;
        return _layout;
    }

    private void EnsureCaretVisible(TextLayout? tl, int visualCaret)
    {
        if (tl is null || tl.Lines.Length == 0) return;
        (_, _, _, float innerH) = InnerBox();
        CaretInfo ci = tl.CaretAt(visualCaret);
        LayoutLine line = tl.Lines[Math.Clamp(ci.LineIndex, 0, tl.Lines.Length - 1)];
        if (line.Top < _scrollY)
        {
            _scrollY = MathF.Max(0f, line.Top);
        }
        else if (line.Top + line.Height > _scrollY + innerH)
        {
            _scrollY = MathF.Max(0f, line.Top + line.Height - innerH);
        }
        float maxScroll = MathF.Max(0f, tl.Height - innerH);
        _scrollY = Math.Clamp(_scrollY, 0f, maxScroll);
    }

    private void SyncStickyScroll(float maxScroll)
    {
        if (_autoFollowBottom && _pinnedToBottom && !_el.IsScrollbarDragging)
        {
            _scrollY = maxScroll;
        }
        else if (_scrollY > maxScroll)
        {
            _scrollY = maxScroll;
        }
    }

    private Rect GetCaretRectDip()
    {
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);
        (float innerX, float innerY, _, float innerH) = InnerBox();
        if (tl is null) return new Rect(innerX, innerY, 1.5f, MathF.Min(20f, innerH));
        // Pure query for IME positioning: never mutate _scrollY here or scrolling away from the caret snaps back!
        CaretInfo ci = tl.CaretAt(visualCaret);
        float caretY = Math.Clamp(innerY + ci.Y - _scrollY, innerY, innerY + innerH);
        return new Rect(innerX + ci.X, caretY, 1.5f, ci.Height > 0f ? ci.Height : 18f);
    }

    private void HandleFocusChanged(bool focused)
    {
        if (focused) ResetCaretBlink();
        else
        {
            if (_el.Tree is { } tr && _blinkTimerId != 0) tr.Clock.CancelTimer(_blinkTimerId);
            _blinkTimerId = 0;
            _caretVisible = true;
            _composition = string.Empty;
            _compCaret = 0;
        }
        _el.MarkPaintDirty();
    }

    private void ResetCaretBlink()
    {
        _caretVisible = true;
        if (_el.Tree is not { } tree) return;
        tree.Clock.CancelTimer(_blinkTimerId);
        _blinkTimerId = 0;
        if (_el.IsFocused && !_el.IsDisabled)
        {
            _blinkTimerId = tree.Clock.ScheduleAfter(BlinkIntervalSeconds, OnBlinkTick);
        }
    }

    private void OnBlinkTick()
    {
        _blinkTimerId = 0;
        if (!_el.IsFocused || _el.IsDisabled || _el.Tree is not { } tree)
        {
            _caretVisible = true;
            return;
        }
        _caretVisible = _composition.Length > 0 || !_caretVisible;
        _el.MarkPaintDirty();
        _blinkTimerId = tree.Clock.ScheduleAfter(BlinkIntervalSeconds, OnBlinkTick);
    }

    private void HandlePointerDown(PointerEvent e)
    {
        _composition = string.Empty;
        _compCaret = 0;
        _preferredX = -1f;
        string display = BuildDisplayText(out _, out _, out _);
        TextLayout? tl = EnsureLayout(display);
        if (tl is null) return;
        (float innerX, float innerY, _, _) = InnerBox();
        int idx = tl.HitTest(e.X - innerX, e.Y - innerY + _scrollY);

        if (e.Clicks >= 3) { _anchor = 0; _caret = display.Length; }
        else if (e.Clicks == 2) { _anchor = tl.MovePrevWord(idx); _caret = tl.MoveNextWord(idx); }
        else if ((e.Mods & Modifiers.Shift) != 0) { _caret = idx; }
        else { _anchor = _caret = idx; }

        EnsureCaretVisible(tl, _caret);
        _undo.BreakCoalescing();
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandlePointerMove(PointerEvent e)
    {
        if (!_el.IsPressed) return;
        string display = BuildDisplayText(out _, out _, out _);
        TextLayout? tl = EnsureLayout(display);
        if (tl is null) return;
        (float innerX, float innerY, _, _) = InnerBox();
        _caret = tl.HitTest(e.X - innerX, e.Y - innerY + _scrollY);
        EnsureCaretVisible(tl, _caret);
        _undo.BreakCoalescing();
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandleTextInput(string text)
    {
        if (_readOnly) return;
        _composition = string.Empty;
        _compCaret = 0;
        _preferredX = -1f;
        ReplaceSelection(text.Replace("\r\n", "\n").Replace('\r', '\n'));
        ResetCaretBlink();
    }

    private void HandleTextComposition(string text, int caret)
    {
        if (_readOnly) return;
        _composition = text;
        _compCaret = Math.Clamp(caret, 0, text.Length);
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        EnsureCaretVisible(EnsureLayout(display), visualCaret);
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandleKeyDown(KeyEvent e)
    {
        bool cmd = OperatingSystem.IsMacOS() ? (e.Mods & Modifiers.Super) != 0 : (e.Mods & Modifiers.Ctrl) != 0;
        bool wordMod = OperatingSystem.IsMacOS() ? (e.Mods & Modifiers.Alt) != 0 : (e.Mods & Modifiers.Ctrl) != 0;
        bool shift = (e.Mods & Modifiers.Shift) != 0;
        string raw = _value.Peek() ?? string.Empty;
        TextLayout? tl = EnsureLayout(raw);
        ResetCaretBlink();

        if (_composition.Length > 0)
        {
            if (e.Key == Key.Escape)
            {
                _composition = string.Empty;
                _compCaret = 0;
                _el.MarkPaintDirty();
                e.Handled = true;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                if (_readOnly) return;
                _preferredX = -1f;
                ReplaceSelection("\n");
                e.Handled = true;
                return;

            case Key.Left:
                _preferredX = -1f;
                if (!shift && HasSelection) _caret = _anchor = Selection.Start;
                else
                {
                    _caret = tl is not null ? (wordMod ? tl.MovePrevWord(_caret) : tl.MovePrevCluster(_caret)) : Math.Max(0, _caret - 1);
                    if (!shift) _anchor = _caret;
                }
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Right:
                _preferredX = -1f;
                if (!shift && HasSelection) _caret = _anchor = Selection.End;
                else
                {
                    _caret = tl is not null ? (wordMod ? tl.MoveNextWord(_caret) : tl.MoveNextCluster(_caret)) : Math.Min(raw.Length, _caret + 1);
                    if (!shift) _anchor = _caret;
                }
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Up:
            case Key.Down:
                if (tl is not null && tl.Lines.Length > 0)
                {
                    CaretInfo ci = tl.CaretAt(_caret);
                    if (_preferredX < 0f) _preferredX = ci.X;
                    int nextLine = Math.Clamp(ci.LineIndex + (e.Key == Key.Up ? -1 : 1), 0, tl.Lines.Length - 1);
                    LayoutLine targetLine = tl.Lines[nextLine];
                    _caret = tl.HitTest(_preferredX, targetLine.Top + targetLine.Height * 0.5f);
                    if (!shift) _anchor = _caret;
                    EnsureCaretVisible(tl, _caret);
                    _el.MarkPaintDirty();
                }
                e.Handled = true;
                return;

            case Key.PageUp:
            case Key.PageDown:
                if (tl is not null && tl.Lines.Length > 0)
                {
                    (_, _, _, float innerH) = InnerBox();
                    CaretInfo ci = tl.CaretAt(_caret);
                    if (_preferredX < 0f) _preferredX = ci.X;
                    float targetY = ci.Y + (e.Key == Key.PageUp ? -innerH : innerH);
                    _caret = tl.HitTest(_preferredX, Math.Clamp(targetY, 0f, MathF.Max(0f, tl.Height - 1f)));
                    if (!shift) _anchor = _caret;
                    EnsureCaretVisible(tl, _caret);
                    _el.MarkPaintDirty();
                }
                e.Handled = true;
                return;

            case Key.Home:
                _preferredX = -1f;
                if (tl is not null && !cmd)
                {
                    CaretInfo ci = tl.CaretAt(_caret);
                    _caret = tl.Lines[ci.LineIndex].Start;
                }
                else _caret = 0;
                if (!shift) _anchor = _caret;
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.End:
                _preferredX = -1f;
                if (tl is not null && !cmd)
                {
                    CaretInfo ci = tl.CaretAt(_caret);
                    _caret = tl.Lines[ci.LineIndex].End;
                }
                else _caret = raw.Length;
                if (!shift) _anchor = _caret;
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Backspace:
                if (_readOnly) return;
                _preferredX = -1f;
                if (HasSelection) ReplaceSelection(string.Empty);
                else if (_caret > 0)
                {
                    int target = tl is not null ? (wordMod ? tl.MovePrevWord(_caret) : tl.MovePrevCluster(_caret)) : _caret - 1;
                    ReplaceRange(target, _caret, string.Empty);
                }
                e.Handled = true;
                return;

            case Key.Delete:
                if (_readOnly) return;
                _preferredX = -1f;
                if (HasSelection) ReplaceSelection(string.Empty);
                else if (_caret < raw.Length)
                {
                    int target = tl is not null ? (wordMod ? tl.MoveNextWord(_caret) : tl.MoveNextCluster(_caret)) : _caret + 1;
                    ReplaceRange(_caret, target, string.Empty);
                }
                e.Handled = true;
                return;

            case Key.A when cmd:
                _anchor = 0;
                _caret = raw.Length;
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.C when cmd:
                if (HasSelection && _el.Tree is { } treeC)
                {
                    (int s0, int s1) = Selection;
                    treeC.Clipboard.WriteText(raw[s0..s1]);
                }
                e.Handled = true;
                return;

            case Key.X when cmd:
                if (_readOnly) return;
                if (HasSelection && _el.Tree is { } treeX)
                {
                    (int s0, int s1) = Selection;
                    treeX.Clipboard.WriteText(raw[s0..s1]);
                    ReplaceSelection(string.Empty);
                }
                e.Handled = true;
                return;

            case Key.Z when cmd && !shift:
                if (_readOnly) return;
                if (_undo.TryUndo(raw, _caret, _anchor, out TextSnapshot undoSnap))
                {
                    ApplySnapshot(undoSnap);
                }
                e.Handled = true;
                return;

            case Key.Y when cmd:
            case Key.Z when cmd && shift:
                if (_readOnly) return;
                if (_undo.TryRedo(raw, _caret, _anchor, out TextSnapshot redoSnap))
                {
                    ApplySnapshot(redoSnap);
                }
                e.Handled = true;
                return;

            case Key.V when cmd:
                if (_readOnly) return;
                if (_el.Tree is { } treeV)
                {
                    string pasted = treeV.Clipboard.ReadText().Replace("\r\n", "\n").Replace('\r', '\n');
                    if (pasted.Length > 0)
                    {
                        _undo.BreakCoalescing();
                        ReplaceSelection(pasted);
                        _undo.BreakCoalescing();
                    }
                }
                e.Handled = true;
                return;

            case Key.Escape:
                _el.Tree?.Focus(null);
                e.Handled = true;
                return;
        }
    }

    private void ReplaceSelection(string replacement)
    {
        (int s0, int s1) = Selection;
        ReplaceRange(s0, s1, replacement);
    }

    private void ReplaceRange(int start, int end, string replacement)
    {
        string raw = _value.Peek() ?? string.Empty;
        start = Math.Clamp(start, 0, raw.Length);
        end = Math.Clamp(end, start, raw.Length);
        string updated = string.Concat(raw.AsSpan(0, start), replacement, raw.AsSpan(end));
        if (updated == raw) return;

        TextEditKind kind = replacement.Length == 1 && start == end ? TextEditKind.Insert
            : replacement.Length == 0 && end - start == 1 ? TextEditKind.Delete
            : TextEditKind.Other;
        bool hasBreak = replacement.Length > 0 && (char.IsWhiteSpace(replacement[0]) || replacement[0] == '\n');
        _undo.RecordBeforeEdit(raw, _caret, _anchor, kind, start, replacement.Length, hasBreak);

        _caret = _anchor = start + replacement.Length;
        _value.Set(updated);
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        EnsureCaretVisible(EnsureLayout(display), visualCaret);
        _el.MarkPaintDirty();
    }

    private void ApplySnapshot(TextSnapshot snap)
    {
        _preferredX = -1f;
        _caret = Math.Clamp(snap.Caret, 0, snap.Text.Length);
        _anchor = Math.Clamp(snap.Anchor, 0, snap.Text.Length);
        _value.Set(snap.Text);
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        EnsureCaretVisible(EnsureLayout(display), visualCaret);
        _el.MarkPaintDirty();
    }

    private void Paint(Scene.Scene scene, Element el, float scale, float opacity)
    {
        TextSystem? ts = el.Tree?.TextSystem;
        if (ts is null) return;
        Theme theme = el.Tree?.Theme.Peek() ?? Theme.Dark;
        (float innerX, float innerY, float innerW, float innerH) = InnerBox();

        scene.Ops.Add(new Op
        {
            Kind = OpKind.PushClip,
            Rect = new Rect(innerX * scale, innerY * scale, innerW * scale, innerH * scale),
        });

        string display = BuildDisplayText(out int compStart, out int compLen, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);

        if (display.Length == 0 && !string.IsNullOrEmpty(_placeholder))
        {
            var phStyle = new TextStyle(el.Style.FontFamily ?? "system-ui", el.Style.FontSize ?? 14f);
            TextLayout ph = ts.Layout(_placeholder, in phStyle, maxWidth: innerW);
            ts.Paint(scene, ph, innerX, innerY, scale, TextSelectionPaint.ApplyOpacity(theme.TextMuted, opacity));
        }

        if (tl is not null)
        {
            float maxScroll = MathF.Max(0f, tl.Height - innerH);
            SyncStickyScroll(maxScroll);
            float textY = innerY - _scrollY;

            if (el.IsFocused && HasSelection && compLen == 0)
            {
                (int s0, int s1) = Selection;
                var selColor = new Color(theme.Accent.R, theme.Accent.G, theme.Accent.B, 96);
                TextSelectionPaint.PaintSelection(scene, tl.SelectionRects(s0, s1), innerX, textY, scale, selColor, opacity);
            }

            if (el.IsFocused && compLen > 0)
            {
                TextSelectionPaint.PaintComposition(scene, tl.SelectionRects(compStart, compStart + compLen), innerX, textY, scale, theme.Accent, opacity);
            }

            if (display.Length > 0)
            {
                Color textColor = el.Style.TextColor ?? theme.Text;
                ts.Paint(scene, tl, innerX, textY, scale, TextSelectionPaint.ApplyOpacity(textColor, opacity),
                    clipTopDip: innerY - 4f, clipBottomDip: innerY + innerH + 4f);
            }

            if (!_readOnly && el.IsFocused && !el.IsDisabled && (_caretVisible || compLen > 0))
            {
                CaretInfo ci = tl.CaretAt(visualCaret);
                TextSelectionPaint.PaintCaret(scene, ci, 18f, innerX, textY, scale, theme.Accent, opacity);
            }
        }

        scene.Ops.Add(new Op { Kind = OpKind.PopClip });
    }
}
