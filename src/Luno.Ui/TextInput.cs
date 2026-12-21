// Full-featured single-line TextInput widget with Chinese IME inline composition,
// caret positioning, mouse click/drag/double-click selection, keyboard word navigation,
// clipboard (Ctrl+C/X/V/A), placeholder, password masking, and horizontal scrolling.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal sealed class TextInputController
{
    private readonly Element _el;
    private readonly Signal<string> _value;
    private string _placeholder;
    private readonly bool _isPassword;
    internal Action<string>? Submit { get; set; }

    internal Action? CancelEdit;
    internal Action? Blurred;
    internal void SelectPrefix(int length)
    {
        _anchor = 0;
        _caret = Math.Clamp(length, 0, _value.Peek().Length);
        _scrollX = 0;
        _el.MarkPaintDirty();
    }

    internal void SetPlaceholder(string text)
    {
        _placeholder = text;
        _placeholderLayout = null;
        _el.MarkPaintDirty();
    }

    private int _caret;
    private int _anchor;
    private string _composition = string.Empty;
    private int _compCaret;
    private float _scrollX;

    private bool _caretVisible = true;
    private int _blinkTimerId;
    private const double BlinkIntervalSeconds = 0.53;

    private TextLayout? _layout;
    private string? _layoutText;
    private TextStyle _layoutStyle;

    private TextLayout? _placeholderLayout;
    private TextStyle _placeholderStyle;
    private readonly TextUndoStack _undo = new();

    public TextInputController(
        Element el,
        Signal<string> value,
        string placeholder,
        bool isPassword,
        Action<string>? onSubmit)
    {
        _el = el;
        _value = value;
        _placeholder = placeholder;
        _isPassword = isPassword;
        Submit = onSubmit;

        _caret = _anchor = value.Peek().Length;

        el.IsPassword = isPassword;
        el.AcceptsTextInput = true;
        el.AccessibleRole(AccessibilityRole.TextInput, leaf: true)
          .AccessibleValue(() => value.Get() ?? string.Empty, s => value.Set(SanitizeSingleLine(s)));
        if (!string.IsNullOrEmpty(placeholder)) el.AccessibleDescription(placeholder);
        el.Focusable(true)
          .Cursor(Cursor.Text)
          .Overflow(Overflow.Hidden)
          .Height(38f)
          .Padding(8f, 12f)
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

        // Keep caret clamped & repaint whenever external code mutates the signal.
        el.BindStyle(e =>
        {
            string cur = value.Get() ?? string.Empty;
            if (_caret > cur.Length) _caret = cur.Length;
            if (_anchor > cur.Length) _anchor = cur.Length;
            if (cur.Length == 0) _scrollX = 0f;
            Theme t = e.Tree?.Theme.Get() ?? Theme.Dark;
            e.Background(t.Surface)
             .Border(1.5f, t.Border)
             .Color(t.Text)
             .Hover(h => h.BorderColor = new Color(t.Accent.R, t.Accent.G, t.Accent.B, 140))
             .Focused(f =>
             {
                 f.BorderColor = t.Accent;
                 f.BorderWidth = 2f;
             });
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
            string combined = string.Concat(raw.AsSpan(0, s0), _composition, raw.AsSpan(s1));
            return _isPassword ? new string('•', combined.Length) : combined;
        }

        compStart = 0;
        compLen = 0;
        visualCaret = c;
        return _isPassword ? new string('•', raw.Length) : raw;
    }

    private TextStyle CurrentTextStyle()
    {
        Style s = _el.Style;
        return new TextStyle(
            s.FontFamily ?? "system-ui",
            s.FontSize ?? 14f,
            s.FontWeight ?? FontWeight.Regular,
            s.Italic ?? false,
            s.LineHeight ?? 0f);
    }

    private TextLayout? EnsureLayout(string text)
    {
        TextSystem? ts = _el.Tree?.TextSystem;
        if (ts is null) return null;
        TextStyle style = CurrentTextStyle();
        if (_layout is not null && _layoutText == text && _layoutStyle == style)
        {
            return _layout;
        }
        _layout = ts.Layout(text, in style, maxWidth: 0f);
        _layoutText = text;
        _layoutStyle = style;
        return _layout;
    }

    private TextLayout? EnsurePlaceholderLayout()
    {
        if (string.IsNullOrEmpty(_placeholder)) return null;
        TextSystem? ts = _el.Tree?.TextSystem;
        if (ts is null) return null;
        TextStyle style = CurrentTextStyle();
        if (_placeholderLayout is not null && _placeholderStyle == style)
        {
            return _placeholderLayout;
        }
        _placeholderLayout = ts.Layout(_placeholder, in style, maxWidth: 0f);
        _placeholderStyle = style;
        return _placeholderLayout;
    }

    private (float InnerX, float InnerY, float InnerW, float InnerH) InnerBox()
    {
        Edges pad = _el.Style.Padding ?? Edges.Zero;
        float bw = (_el.IsFocused && !_el.IsDisabled ? _el.FocusedStyle?.BorderWidth : null)
            ?? _el.Style.BorderWidth ?? 0f;
        Rect r = _el.LayoutRect;
        // Single-line input: honor horizontal padding for scroll clipping, but use the full
        // interior height inside the border vertically so compact heights (e.g. 32-34 DIP)
        // center glyphs cleanly without chopping descenders or punctuation.
        return (
            r.X + pad.Left + bw,
            r.Y + bw,
            MathF.Max(1f, r.W - pad.Horizontal - bw * 2f),
            MathF.Max(1f, r.H - bw * 2f));
    }

    private void EnsureCaretVisible(TextLayout? tl, int visualCaret)
    {
        if (tl is null) return;
        (_, _, float innerW, _) = InnerBox();
        CaretInfo ci = tl.CaretAt(visualCaret);
        float margin = 4f;
        if (ci.X - _scrollX > innerW - margin)
        {
            _scrollX = MathF.Max(0f, ci.X - innerW + margin);
        }
        else if (ci.X - _scrollX < 0f)
        {
            _scrollX = MathF.Max(0f, ci.X);
        }
        float maxScroll = MathF.Max(0f, tl.Width - innerW + margin);
        _scrollX = Math.Clamp(_scrollX, 0f, maxScroll);
    }

    private Rect GetCaretRectDip()
    {
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);
        (float innerX, float innerY, _, float innerH) = InnerBox();
        if (tl is null)
        {
            return new Rect(innerX, innerY, 1.5f, innerH);
        }
        EnsureCaretVisible(tl, visualCaret);
        CaretInfo ci = tl.CaretAt(visualCaret);
        float textY = innerY + (innerH - tl.Height) * 0.5f;
        float h = ci.Height > 0f ? ci.Height : innerH;
        return new Rect(innerX + ci.X - _scrollX, textY + ci.Y, 1.5f, h);
    }

    private void HandleFocusChanged(bool focused)
    {
        if (focused)
        {
            ResetCaretBlink();
        }
        else
        {
            StopCaretBlink();
            Blurred?.Invoke();
            if (_composition.Length > 0)
            {
                _composition = string.Empty;
                _compCaret = 0;
            }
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

    private void StopCaretBlink()
    {
        if (_el.Tree is { } tree && _blinkTimerId != 0)
        {
            tree.Clock.CancelTimer(_blinkTimerId);
        }
        _blinkTimerId = 0;
        _caretVisible = true;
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
        string display = BuildDisplayText(out _, out _, out _);
        TextLayout? tl = EnsureLayout(display);
        if (tl is null) return;

        (float innerX, float innerY, _, float innerH) = InnerBox();
        float textY = innerY + (innerH - tl.Height) * 0.5f;
        int idx = tl.HitTest(e.X - innerX + _scrollX, e.Y - textY);

        if (e.Clicks >= 3)
        {
            _anchor = 0;
            _caret = display.Length;
        }
        else if (e.Clicks == 2)
        {
            _anchor = tl.MovePrevWord(idx);
            _caret = tl.MoveNextWord(idx);
        }
        else if ((e.Mods & Modifiers.Shift) != 0)
        {
            _caret = idx;
        }
        else
        {
            _anchor = _caret = idx;
        }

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

        (float innerX, float innerY, _, float innerH) = InnerBox();
        float textY = innerY + (innerH - tl.Height) * 0.5f;
        _caret = tl.HitTest(e.X - innerX + _scrollX, e.Y - textY);
        EnsureCaretVisible(tl, _caret);
        _undo.BreakCoalescing();
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandleTextInput(string text)
    {
        _composition = string.Empty;
        _compCaret = 0;
        InsertAtSelection(SanitizeSingleLine(text));
        ResetCaretBlink();
    }

    private void HandleTextComposition(string text, int caret)
    {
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
        TextLayout? tl = EnsureLayout(_isPassword ? new string('•', raw.Length) : raw);
        ResetCaretBlink();

        // If IME is actively composing, let Escape cancel; other editing keys clear composition if passed through.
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
            case Key.Left:
                if (!shift && HasSelection)
                {
                    _caret = _anchor = Selection.Start;
                }
                else
                {
                    _caret = tl is not null
                        ? (wordMod ? tl.MovePrevWord(_caret) : tl.MovePrevCluster(_caret))
                        : Math.Max(0, _caret - 1);
                    if (!shift) _anchor = _caret;
                }
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Right:
                if (!shift && HasSelection)
                {
                    _caret = _anchor = Selection.End;
                }
                else
                {
                    _caret = tl is not null
                        ? (wordMod ? tl.MoveNextWord(_caret) : tl.MoveNextCluster(_caret))
                        : Math.Min(raw.Length, _caret + 1);
                    if (!shift) _anchor = _caret;
                }
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Up:
            case Key.Home:
                _caret = 0;
                if (!shift) _anchor = 0;
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Down:
            case Key.End:
                _caret = raw.Length;
                if (!shift) _anchor = _caret;
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.Backspace:
                if (HasSelection)
                {
                    DeleteSelection();
                }
                else if (_caret > 0)
                {
                    int target = tl is not null
                        ? (wordMod ? tl.MovePrevWord(_caret) : tl.MovePrevCluster(_caret))
                        : _caret - 1;
                    ReplaceRange(target, _caret, string.Empty);
                }
                e.Handled = true;
                return;

            case Key.Delete:
                if (HasSelection)
                {
                    DeleteSelection();
                }
                else if (_caret < raw.Length)
                {
                    int target = tl is not null
                        ? (wordMod ? tl.MoveNextWord(_caret) : tl.MoveNextCluster(_caret))
                        : _caret + 1;
                    ReplaceRange(_caret, target, string.Empty);
                }
                e.Handled = true;
                return;

            case Key.A when cmd:
                _anchor = 0;
                _caret = raw.Length;
                EnsureCaretVisible(tl, _caret);
                _el.MarkPaintDirty();
                e.Handled = true;
                return;

            case Key.C when cmd:
                if (!_isPassword && HasSelection && _el.Tree is { } treeC)
                {
                    (int s0, int s1) = Selection;
                    treeC.Clipboard.WriteText(raw[s0..s1]);
                }
                e.Handled = true;
                return;

            case Key.X when cmd:
                if (!_isPassword && HasSelection && _el.Tree is { } treeX)
                {
                    (int s0, int s1) = Selection;
                    treeX.Clipboard.WriteText(raw[s0..s1]);
                    DeleteSelection();
                }
                e.Handled = true;
                return;

            case Key.Z when cmd && !shift:
                if (_undo.TryUndo(raw, _caret, _anchor, out TextSnapshot undoSnap))
                {
                    ApplySnapshot(undoSnap);
                }
                e.Handled = true;
                return;

            case Key.Y when cmd:
            case Key.Z when cmd && shift:
                if (_undo.TryRedo(raw, _caret, _anchor, out TextSnapshot redoSnap))
                {
                    ApplySnapshot(redoSnap);
                }
                e.Handled = true;
                return;

            case Key.V when cmd:
                if (_el.Tree is { } treeV)
                {
                    string pasted = SanitizeSingleLine(treeV.Clipboard.ReadText());
                    if (pasted.Length > 0)
                    {
                        _undo.BreakCoalescing();
                        InsertAtSelection(pasted);
                        _undo.BreakCoalescing();
                    }
                }
                e.Handled = true;
                return;

            case Key.Enter:
                Submit?.Invoke(raw);
                e.Handled = true;
                return;

            case Key.Escape:
                if (CancelEdit != null) CancelEdit();
                else _el.Tree?.Focus(null);
                e.Handled = true;
                return;
        }
    }

    private void InsertAtSelection(string text)
    {
        if (text.Length == 0 && !HasSelection) return;
        (int s0, int s1) = Selection;
        ReplaceRange(s0, s1, text);
    }

    private void DeleteSelection()
    {
        (int s0, int s1) = Selection;
        if (s1 > s0)
        {
            ReplaceRange(s0, s1, string.Empty);
        }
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
        bool hasBreak = replacement.Length > 0 && char.IsWhiteSpace(replacement[0]);
        _undo.RecordBeforeEdit(raw, _caret, _anchor, kind, start, replacement.Length, hasBreak);

        _caret = _anchor = start + replacement.Length;
        _value.Set(updated);
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        EnsureCaretVisible(EnsureLayout(display), visualCaret);
        _el.MarkPaintDirty();
    }

    private void ApplySnapshot(TextSnapshot snap)
    {
        _caret = Math.Clamp(snap.Caret, 0, snap.Text.Length);
        _anchor = Math.Clamp(snap.Anchor, 0, snap.Text.Length);
        _value.Set(snap.Text);
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        EnsureCaretVisible(EnsureLayout(display), visualCaret);
        _el.MarkPaintDirty();
    }

    private static string SanitizeSingleLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
    }

    private void Paint(Scene.Scene scene, Element el, float scale, float opacity)
    {
        TextSystem? ts = el.Tree?.TextSystem;
        if (ts is null) return;

        Theme theme = el.Tree?.Theme.Peek() ?? Theme.Dark;
        (float innerX, float innerY, float innerW, float innerH) = InnerBox();

        // Inner clip so long text scrolls cleanly inside the padded box.
        scene.Ops.Add(new Op
        {
            Kind = OpKind.PushClip,
            Rect = new Rect(innerX * scale, innerY * scale, innerW * scale, innerH * scale),
        });

        string display = BuildDisplayText(out int compStart, out int compLen, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);

        if (display.Length == 0)
        {
            TextLayout? ph = EnsurePlaceholderLayout();
            if (ph is not null)
            {
                float phY = innerY + (innerH - ph.Height) * 0.5f;
                ts.Paint(scene, ph, innerX, phY, scale, TextSelectionPaint.ApplyOpacity(theme.TextMuted, opacity));
            }
        }

        if (tl is not null)
        {
            EnsureCaretVisible(tl, visualCaret);
            float textX = innerX - _scrollX;
            float textY = innerY + (innerH - tl.Height) * 0.5f;

            // 1. Selection highlight (when focused and not composing)
            if (el.IsFocused && HasSelection && compLen == 0)
            {
                (int s0, int s1) = Selection;
                var selColor = new Color(theme.Accent.R, theme.Accent.G, theme.Accent.B, 96);
                TextSelectionPaint.PaintSelection(scene, tl.SelectionRects(s0, s1), textX, textY, scale, selColor, opacity);
            }

            // 2. IME composition underline & soft tint
            if (el.IsFocused && compLen > 0)
            {
                TextSelectionPaint.PaintComposition(scene, tl.SelectionRects(compStart, compStart + compLen), textX, textY, scale, theme.Accent, opacity);
            }

            // 3. Text glyphs
            if (display.Length > 0)
            {
                Color textColor = el.Style.TextColor ?? theme.Text;
                ts.Paint(scene, tl, textX, textY, scale, TextSelectionPaint.ApplyOpacity(textColor, opacity));
            }

            // 4. Caret beam (blinks on 530ms timer when focused and idle)
            if (el.IsFocused && !el.IsDisabled && (_caretVisible || compLen > 0))
            {
                CaretInfo ci = tl.CaretAt(visualCaret);
                TextSelectionPaint.PaintCaret(scene, ci, MathF.Min(innerH, 18f), textX, textY, scale, theme.Accent, opacity);
            }
        }

        scene.Ops.Add(new Op { Kind = OpKind.PopClip });
    }
}
