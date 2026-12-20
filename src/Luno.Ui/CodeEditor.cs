// Reusable CodeEditor widget with line-number gutter, syntax highlighting via TextSpan,
// current-line highlight, Tab/Shift+Tab/auto-indent, Ctrl+S save, and an inline autocomplete popup.

using System;
using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

/// <summary>One autocomplete entry displayed inside <see cref="Views.CodeEditor"/>'s inline completion popup.</summary>
public sealed record CodeCompletionItem(
    string Label,
    string InsertText,
    string KindTag = "",
    string Detail = "",
    Color? KindColor = null,
    int CaretOffsetFromEnd = 0);

/// <summary>Replacement span and ranked candidate list returned by a <see cref="Views.CodeEditor"/> completion provider.</summary>
public sealed record CodeCompletionResult(
    int ReplaceStart,
    int ReplaceEnd,
    IReadOnlyList<CodeCompletionItem> Items);

/// <summary>Configuration callbacks for <see cref="Views.CodeEditor"/>.</summary>
public sealed class CodeEditorOptions
{
    public string Placeholder { get; init; } = "";
    public bool ReadOnly { get; init; }
    public bool ShowLineNumbers { get; init; } = true;
    public int TabSize { get; init; } = 4;
    public Func<string, bool, Luno.Text.TextSpan[]>? SyntaxHighlighter { get; init; }
    public Func<string, int, bool, CodeCompletionResult?>? CompletionProvider { get; init; }
    public Action<int, int>? OnCaretChanged { get; init; }
    public Action? OnSaveShortcut { get; init; }
}

internal sealed class CodeEditorController
{
    private const float GutterWidthDip = 48f;
    private const float GutterGapDip = 10f;
    private const float PopupRowHeightDip = 24f;
    private const int PopupMaxVisibleRows = 8;
    private const float PopupPaddingDip = 4f;
    private const double BlinkIntervalSeconds = 0.53;

    private readonly Element _el;
    private readonly Signal<string> _value;
    private readonly CodeEditorOptions _options;

    private int _caret;
    private int _anchor;
    private float _preferredX = -1f;
    private string _composition = string.Empty;
    private int _compCaret;
    private float _scrollY;
    private bool _caretVisible = true;
    private int _blinkTimerId;

    private TextLayout? _layout;
    private string? _layoutText;
    private TextStyle _layoutStyle;
    private float _layoutWidth = -1f;
    private bool _layoutDark;
    private int[] _logicalLineNumbers = [];
    private readonly TextUndoStack _undo = new();
    private string _lastInternalValue;

    // Autocomplete popup state
    private CodeCompletionResult? _completion;
    private int _completionSelectedIdx;
    private int _completionScrollIdx;
    private Rect _popupRectDip;
    private bool _popupVisible;

    public CodeEditorController(Element el, Signal<string> value, CodeEditorOptions options)
    {
        _el = el;
        _value = value;
        _options = options;
        _caret = _anchor = 0;
        _lastInternalValue = value.Peek() ?? string.Empty;

        el.AcceptsTextInput = !options.ReadOnly;
        el.AccessibleRole(AccessibilityRole.TextArea, leaf: true)
          .AccessibleValue(() => value.Get() ?? string.Empty,
              options.ReadOnly ? null : s => value.Set(s.Replace("\r\n", "\n").Replace('\r', '\n')));
        if (!string.IsNullOrEmpty(options.Placeholder)) el.AccessibleDescription(options.Placeholder);

        el.Focusable(true)
          .Cursor(Cursor.Text)
          .Overflow(Overflow.Hidden)
          .FontFamily("Consolas")
          .FontSize(13f)
          .LineHeight(20f)
          .MinHeight(180f)
          .Padding(new Edges(8f, 16f, 8f, 8f))
          .Radius(10f)
          .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
          .OnPointerDown(HandlePointerDown)
          .OnPointerMove(HandlePointerMove)
          .OnKeyDown(HandleKeyDown)
          .OnTextInput(HandleTextInput)
          .OnTextComposition(HandleTextComposition)
          .OnFocusChanged(HandleFocusChanged)
          .OnCustomPaint(Paint)
          .WithCaretRect(GetCaretRectDip);

        el.ScrollWheelHandler = (dx, dy) =>
        {
            _ = dx;
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            if (tl is null) return false;
            (_, _, _, float innerH) = TextAreaBox();
            float maxScroll = MathF.Max(0f, tl.Height - innerH);
            float next = Math.Clamp(_scrollY + dy, 0f, maxScroll);
            if (MathF.Abs(next - _scrollY) < 0.01f) return false;
            _scrollY = next;
            _el.MarkPaintDirty();
            return true;
        };

        el.ScrollbarMetricsProvider = () =>
        {
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            (_, _, _, float innerH) = TextAreaBox();
            float contentH = tl?.Height ?? 0f;
            float maxScroll = MathF.Max(0f, contentH - innerH);
            if (_scrollY > maxScroll) _scrollY = maxScroll;
            return (contentH, innerH, _scrollY);
        };

        el.ScrollToYHandler = nextY =>
        {
            TextLayout? tl = EnsureLayout(BuildDisplayText(out _, out _, out _));
            if (tl is null) return;
            (_, _, _, float innerH) = TextAreaBox();
            float maxScroll = MathF.Max(0f, tl.Height - innerH);
            float clamped = Math.Clamp(nextY, 0f, maxScroll);
            if (MathF.Abs(clamped - _scrollY) < 0.01f) return;
            _scrollY = clamped;
            _el.MarkPaintDirty();
        };

        el.BindStyle(e =>
        {
            string cur = value.Get() ?? string.Empty;
            if (!ReferenceEquals(cur, _lastInternalValue) && !string.Equals(cur, _lastInternalValue, StringComparison.Ordinal))
            {
                _lastInternalValue = cur;
                _caret = 0;
                _anchor = 0;
                _preferredX = -1f;
                _scrollY = 0f;
                _composition = string.Empty;
                _compCaret = 0;
                _undo.Clear();
                DismissCompletion();
                NotifyCaretPosition();
            }
            else
            {
                if (_caret > cur.Length) _caret = cur.Length;
                if (_anchor > cur.Length) _anchor = cur.Length;
                if (cur.Length == 0) _scrollY = 0f;
            }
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
    private float GutterTotalW => _options.ShowLineNumbers ? (GutterWidthDip + GutterGapDip) : 0f;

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

    private (float X, float Y, float W, float H) BorderBox()
    {
        float bw = _el.Style.BorderWidth ?? 0f;
        Rect r = _el.LayoutRect;
        return (
            r.X + bw,
            r.Y + bw,
            MathF.Max(1f, r.W - bw * 2f),
            MathF.Max(1f, r.H - bw * 2f));
    }

    private (float X, float Y, float W, float H) TextAreaBox()
    {
        Edges pad = _el.Style.Padding ?? Edges.Zero;
        (float bx, float by, float bw, float bh) = BorderBox();
        float leftOffset = _options.ShowLineNumbers ? (GutterWidthDip + GutterGapDip) : pad.Left;
        return (
            bx + leftOffset,
            by + pad.Top,
            MathF.Max(1f, bw - leftOffset - pad.Right),
            MathF.Max(1f, bh - pad.Vertical));
    }

    private TextLayout? EnsureLayout(string text)
    {
        TextSystem? ts = _el.Tree?.TextSystem;
        if (ts is null) return null;
        (_, _, float textW, _) = TextAreaBox();
        Style s = _el.Style;
        bool isDark = (_el.Tree?.Theme.Peek() ?? Theme.Dark).IsDark;
        var style = new TextStyle(
            s.FontFamily ?? "Consolas",
            s.FontSize ?? 13f,
            s.FontWeight ?? FontWeight.Regular,
            s.Italic ?? false,
            s.LineHeight ?? 20f);

        if (_layout is not null
            && _layoutText == text
            && _layoutStyle == style
            && _layoutDark == isDark
            && MathF.Abs(_layoutWidth - textW) < 0.5f)
        {
            return _layout;
        }

        Luno.Text.TextSpan[] spans = _options.SyntaxHighlighter is not null && text.Length > 0
            ? _options.SyntaxHighlighter(text, isDark)
            : [];

        _layout = ts.Layout(text, in style, maxWidth: textW, spans: spans);
        _layoutText = text;
        _layoutStyle = style;
        _layoutWidth = textW;
        _layoutDark = isDark;
        RebuildLogicalLineNumbers(text, _layout);
        return _layout;
    }

    private void RebuildLogicalLineNumbers(string text, TextLayout layout)
    {
        int count = layout.Lines.Length;
        _logicalLineNumbers = new int[count];
        int logicalLine = 1;
        for (int i = 0; i < count; i++)
        {
            LayoutLine ln = layout.Lines[i];
            if (i == 0 || (ln.Start > 0 && ln.Start <= text.Length && text[ln.Start - 1] == '\n'))
            {
                _logicalLineNumbers[i] = logicalLine++;
            }
            else
            {
                _logicalLineNumbers[i] = 0; // soft-wrapped continuation line
            }
        }
    }

    private void EnsureCaretVisible(TextLayout? tl, int visualCaret)
    {
        if (tl is null || tl.Lines.Length == 0) return;
        (_, _, _, float innerH) = TextAreaBox();
        CaretInfo ci = tl.CaretAt(visualCaret);
        LayoutLine line = tl.Lines[Math.Clamp(ci.LineIndex, 0, tl.Lines.Length - 1)];
        if (line.Top < _scrollY) _scrollY = MathF.Max(0f, line.Top);
        else if (line.Top + line.Height > _scrollY + innerH) _scrollY = MathF.Max(0f, line.Top + line.Height - innerH);
        float maxScroll = MathF.Max(0f, tl.Height - innerH);
        _scrollY = Math.Clamp(_scrollY, 0f, maxScroll);
        NotifyCaretPosition();
    }

    private void NotifyCaretPosition()
    {
        if (_options.OnCaretChanged is null) return;
        string raw = _value.Peek() ?? string.Empty;
        int c = Math.Clamp(_caret, 0, raw.Length);
        int line = 1;
        int col = 1;
        for (int i = 0; i < c; i++)
        {
            if (raw[i] == '\n') { line++; col = 1; }
            else col++;
        }
        _options.OnCaretChanged(line, col);
    }

    private Rect GetCaretRectDip()
    {
        string display = BuildDisplayText(out _, out _, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);
        (float tx, float ty, _, float th) = TextAreaBox();
        if (tl is null) return new Rect(tx, ty, 1.5f, MathF.Min(20f, th));
        CaretInfo ci = tl.CaretAt(visualCaret);
        float caretY = Math.Clamp(ty + ci.Y - _scrollY, ty, ty + th);
        return new Rect(tx + ci.X, caretY, 1.5f, ci.Height > 0f ? ci.Height : 18f);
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
            DismissCompletion();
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

    private void RefreshCompletion(bool manualInvoke)
    {
        if (_options.ReadOnly || _options.CompletionProvider is null || _composition.Length > 0 || HasSelection)
        {
            DismissCompletion();
            return;
        }
        string raw = _value.Peek() ?? string.Empty;
        CodeCompletionResult? res = _options.CompletionProvider(raw, Math.Clamp(_caret, 0, raw.Length), manualInvoke);
        if (res is null || res.Items.Count == 0)
        {
            DismissCompletion();
            return;
        }
        _completion = res;
        _completionSelectedIdx = 0;
        _completionScrollIdx = 0;
        _popupVisible = true;
        _el.MarkPaintDirty();
    }

    private void DismissCompletion()
    {
        if (!_popupVisible && _completion is null) return;
        _popupVisible = false;
        _completion = null;
        _completionSelectedIdx = 0;
        _completionScrollIdx = 0;
        _el.MarkPaintDirty();
    }

    private void AcceptSelectedCompletion()
    {
        if (!_popupVisible || _completion is null || (uint)_completionSelectedIdx >= (uint)_completion.Items.Count)
            return;

        CodeCompletionResult res = _completion;
        CodeCompletionItem item = res.Items[_completionSelectedIdx];
        DismissCompletion();

        ReplaceRange(res.ReplaceStart, res.ReplaceEnd, item.InsertText);
        if (item.CaretOffsetFromEnd != 0)
        {
            string raw = _value.Peek() ?? string.Empty;
            _caret = _anchor = Math.Clamp(_caret + item.CaretOffsetFromEnd, 0, raw.Length);
            EnsureCaretVisible(EnsureLayout(raw), _caret);
            _el.MarkPaintDirty();
        }
    }

    private void HandlePointerDown(PointerEvent e)
    {
        // Intercept click inside the floating autocomplete popup first
        if (_popupVisible && _completion is not null && _popupRectDip.Contains(e.X, e.Y))
        {
            int relRow = (int)MathF.Floor((e.Y - _popupRectDip.Y - PopupPaddingDip) / PopupRowHeightDip);
            int idx = _completionScrollIdx + relRow;
            if ((uint)idx < (uint)_completion.Items.Count)
            {
                _completionSelectedIdx = idx;
                AcceptSelectedCompletion();
                e.Handled = true;
                return;
            }
        }

        DismissCompletion();
        _composition = string.Empty;
        _compCaret = 0;
        _preferredX = -1f;
        string display = BuildDisplayText(out _, out _, out _);
        TextLayout? tl = EnsureLayout(display);
        if (tl is null) return;
        (float tx, float ty, _, _) = TextAreaBox();
        int idxHit = tl.HitTest(MathF.Max(0f, e.X - tx), e.Y - ty + _scrollY);

        if (e.Clicks >= 3) { _anchor = 0; _caret = display.Length; }
        else if (e.Clicks == 2) { _anchor = tl.MovePrevWord(idxHit); _caret = tl.MoveNextWord(idxHit); }
        else if ((e.Mods & Modifiers.Shift) != 0) { _caret = idxHit; }
        else { _anchor = _caret = idxHit; }

        EnsureCaretVisible(tl, _caret);
        _undo.BreakCoalescing();
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandlePointerMove(PointerEvent e)
    {
        if (!_el.IsPressed || _popupVisible) return;
        string display = BuildDisplayText(out _, out _, out _);
        TextLayout? tl = EnsureLayout(display);
        if (tl is null) return;
        (float tx, float ty, _, _) = TextAreaBox();
        _caret = tl.HitTest(MathF.Max(0f, e.X - tx), e.Y - ty + _scrollY);
        EnsureCaretVisible(tl, _caret);
        _undo.BreakCoalescing();
        ResetCaretBlink();
        _el.MarkPaintDirty();
    }

    private void HandleTextInput(string text)
    {
        if (_options.ReadOnly) return;
        _composition = string.Empty;
        _compCaret = 0;
        _preferredX = -1f;
        string clean = text.Replace("\r\n", "\n").Replace('\r', '\n');
        ReplaceSelection(clean);
        ResetCaretBlink();

        if (clean.Length == 1 && (char.IsLetterOrDigit(clean[0]) || clean[0] is '_' or ':' or '.'))
            RefreshCompletion(manualInvoke: false);
        else
            DismissCompletion();
    }

    private void HandleTextComposition(string text, int caret)
    {
        if (_options.ReadOnly) return;
        DismissCompletion();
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

        // Ctrl+S save shortcut
        if (e.Key == Key.S && cmd && !shift)
        {
            DismissCompletion();
            _options.OnSaveShortcut?.Invoke();
            e.Handled = true;
            return;
        }

        // Ctrl+Space manual autocomplete trigger
        if (e.Key == Key.Space && cmd)
        {
            RefreshCompletion(manualInvoke: true);
            e.Handled = true;
            return;
        }

        // Intercept popup navigation when autocomplete is open
        if (_popupVisible && _completion is not null && _completion.Items.Count > 0)
        {
            int count = _completion.Items.Count;
            switch (e.Key)
            {
                case Key.Down:
                    _completionSelectedIdx = (_completionSelectedIdx + 1) % count;
                    EnsurePopupSelectionVisible();
                    _el.MarkPaintDirty();
                    e.Handled = true;
                    return;
                case Key.Up:
                    _completionSelectedIdx = (_completionSelectedIdx - 1 + count) % count;
                    EnsurePopupSelectionVisible();
                    _el.MarkPaintDirty();
                    e.Handled = true;
                    return;
                case Key.Tab:
                case Key.Enter:
                    AcceptSelectedCompletion();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    DismissCompletion();
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.Tab:
                if (_options.ReadOnly) return;
                _preferredX = -1f;
                if (shift) UnindentCurrentLine();
                else ReplaceSelection(new string(' ', Math.Clamp(_options.TabSize, 2, 8)));
                e.Handled = true;
                return;

            case Key.Enter:
                if (_options.ReadOnly) return;
                _preferredX = -1f;
                InsertAutoIndentedNewline();
                e.Handled = true;
                return;

            case Key.Left:
                DismissCompletion();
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
                DismissCompletion();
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
                DismissCompletion();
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
                DismissCompletion();
                if (tl is not null && tl.Lines.Length > 0)
                {
                    (_, _, _, float innerH) = TextAreaBox();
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
                DismissCompletion();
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
                DismissCompletion();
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
                if (_options.ReadOnly) return;
                _preferredX = -1f;
                if (HasSelection) ReplaceSelection(string.Empty);
                else if (_caret > 0)
                {
                    int target = tl is not null ? (wordMod ? tl.MovePrevWord(_caret) : tl.MovePrevCluster(_caret)) : _caret - 1;
                    ReplaceRange(target, _caret, string.Empty);
                }
                if (_popupVisible) RefreshCompletion(manualInvoke: false);
                e.Handled = true;
                return;

            case Key.Delete:
                if (_options.ReadOnly) return;
                DismissCompletion();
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
                DismissCompletion();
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
                if (_options.ReadOnly) return;
                DismissCompletion();
                if (HasSelection && _el.Tree is { } treeX)
                {
                    (int s0, int s1) = Selection;
                    treeX.Clipboard.WriteText(raw[s0..s1]);
                    ReplaceSelection(string.Empty);
                }
                e.Handled = true;
                return;

            case Key.Z when cmd && !shift:
                if (_options.ReadOnly) return;
                DismissCompletion();
                if (_undo.TryUndo(raw, _caret, _anchor, out TextSnapshot undoSnap))
                    ApplySnapshot(undoSnap);
                e.Handled = true;
                return;

            case Key.Y when cmd:
            case Key.Z when cmd && shift:
                if (_options.ReadOnly) return;
                DismissCompletion();
                if (_undo.TryRedo(raw, _caret, _anchor, out TextSnapshot redoSnap))
                    ApplySnapshot(redoSnap);
                e.Handled = true;
                return;

            case Key.V when cmd:
                if (_options.ReadOnly) return;
                DismissCompletion();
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

    private void InsertAutoIndentedNewline()
    {
        string raw = _value.Peek() ?? string.Empty;
        (int s0, _) = Selection;
        int lineStart = s0 > 0 ? raw.LastIndexOf('\n', s0 - 1) + 1 : 0;
        int indentEnd = lineStart;
        while (indentEnd < s0 && (raw[indentEnd] == ' ' || raw[indentEnd] == '\t'))
            indentEnd++;
        string baseIndent = raw[lineStart..indentEnd];
        string trimmedBefore = raw[indentEnd..s0].TrimEnd();

        bool extraIndent = trimmedBefore.EndsWith('{')
            || trimmedBefore.EndsWith("then", StringComparison.Ordinal)
            || trimmedBefore.EndsWith("do", StringComparison.Ordinal)
            || trimmedBefore.EndsWith("else", StringComparison.Ordinal)
            || trimmedBefore.EndsWith("repeat", StringComparison.Ordinal)
            || (trimmedBefore.Contains("function", StringComparison.Ordinal) && trimmedBefore.EndsWith(')'));

        string indent = extraIndent ? baseIndent + new string(' ', Math.Clamp(_options.TabSize, 2, 8)) : baseIndent;
        ReplaceSelection("\n" + indent);
    }

    private void UnindentCurrentLine()
    {
        string raw = _value.Peek() ?? string.Empty;
        int c = Math.Clamp(_caret, 0, raw.Length);
        int lineStart = c > 0 ? raw.LastIndexOf('\n', c - 1) + 1 : 0;
        int remove = 0;
        int maxRemove = Math.Clamp(_options.TabSize, 2, 8);
        while (remove < maxRemove && lineStart + remove < raw.Length && raw[lineStart + remove] == ' ')
            remove++;
        if (remove == 0 && lineStart < raw.Length && raw[lineStart] == '\t')
            remove = 1;
        if (remove > 0)
        {
            int newCaret = Math.Max(lineStart, c - remove);
            ReplaceRange(lineStart, lineStart + remove, string.Empty);
            _caret = _anchor = Math.Clamp(newCaret, 0, (_value.Peek() ?? string.Empty).Length);
            _el.MarkPaintDirty();
        }
    }

    private void EnsurePopupSelectionVisible()
    {
        if (_completionSelectedIdx < _completionScrollIdx)
            _completionScrollIdx = _completionSelectedIdx;
        else if (_completionSelectedIdx >= _completionScrollIdx + PopupMaxVisibleRows)
            _completionScrollIdx = _completionSelectedIdx - PopupMaxVisibleRows + 1;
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
        _lastInternalValue = updated;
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
        _lastInternalValue = snap.Text;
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
        float bw = el.Style.BorderWidth ?? 0f;
        CornerRadius rad = el.Style.Radius ?? CornerRadius.All(10f);
        var innerRadii = new Vector4(
            MathF.Max(0f, rad.TopLeft - bw) * scale,
            MathF.Max(0f, rad.TopRight - bw) * scale,
            MathF.Max(0f, rad.BottomRight - bw) * scale,
            MathF.Max(0f, rad.BottomLeft - bw) * scale);
        (float boxX, float boxY, float boxW, float boxH) = BorderBox();
        (float textX, float textYBox, float textW, float textH) = TextAreaBox();

        scene.Ops.Add(new Op
        {
            Kind = OpKind.PushClip,
            Rect = new Rect(boxX * scale, boxY * scale, boxW * scale, boxH * scale),
            Radii = innerRadii,
        });

        string display = BuildDisplayText(out int compStart, out int compLen, out int visualCaret);
        TextLayout? tl = EnsureLayout(display);

        // Gutter background & divider flush against the inner rounded border
        if (_options.ShowLineNumbers)
        {
            Color gutterBg = theme.IsDark ? new Color(18, 22, 32, 180) : new Color(238, 242, 248, 225);
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(boxX * scale, boxY * scale, GutterWidthDip * scale, boxH * scale),
                Color = TextSelectionPaint.ApplyOpacity(gutterBg, opacity),
                Opacity = 1f,
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect((boxX + GutterWidthDip) * scale, boxY * scale, MathF.Max(1f, scale), boxH * scale),
                Color = TextSelectionPaint.ApplyOpacity(theme.BorderSubtle, opacity),
                Opacity = 1f,
            });
        }

        if (display.Length == 0 && !string.IsNullOrEmpty(_options.Placeholder))
        {
            var phStyle = new TextStyle(el.Style.FontFamily ?? "Consolas", el.Style.FontSize ?? 13f, LineHeight: el.Style.LineHeight ?? 20f);
            TextLayout ph = ts.Layout(_options.Placeholder, in phStyle, maxWidth: textW);
            ts.Paint(scene, ph, textX, textYBox, scale, TextSelectionPaint.ApplyOpacity(theme.TextMuted, opacity),
                clipTopDip: boxY - 4f, clipBottomDip: boxY + boxH + 4f);
        }

        CaretInfo activeCaret = default;
        if (tl is not null)
        {
            float maxScroll = MathF.Max(0f, tl.Height - textH);
            if (_scrollY > maxScroll) _scrollY = maxScroll;
            float textY = textYBox - _scrollY;
            activeCaret = tl.CaretAt(visualCaret);

            // Subtle active-line highlight spanning the full code area
            if (el.IsFocused && (uint)activeCaret.LineIndex < (uint)tl.Lines.Length)
            {
                LayoutLine curLine = tl.Lines[activeCaret.LineIndex];
                Color hl = theme.IsDark ? new Color(255, 255, 255, 14) : new Color(59, 130, 246, 18);
                float hlX = _options.ShowLineNumbers ? boxX + GutterWidthDip + 1f : boxX;
                float hlW = MathF.Max(1f, boxX + boxW - hlX);
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect(hlX * scale, (textY + curLine.Top) * scale, hlW * scale, curLine.Height * scale),
                    Color = TextSelectionPaint.ApplyOpacity(hl, opacity),
                    Opacity = 1f,
                });
            }

            // Paint line numbers in the gutter (only for visible lines)
            if (_options.ShowLineNumbers)
            {
                var numStyle = new TextStyle("Consolas", MathF.Max(11f, (el.Style.FontSize ?? 13f) - 1.5f), LineHeight: el.Style.LineHeight ?? 20f);
                Color numMuted = TextSelectionPaint.ApplyOpacity(theme.TextMuted, opacity * 0.78f);
                Color numActive = TextSelectionPaint.ApplyOpacity(theme.Text, opacity);
                for (int i = 0; i < tl.Lines.Length; i++)
                {
                    LayoutLine ln = tl.Lines[i];
                    float ly = textY + ln.Top;
                    if (ly + ln.Height < boxY - 4f) continue;
                    if (ly > boxY + boxH + 4f) break;
                    int logNo = i < _logicalLineNumbers.Length ? _logicalLineNumbers[i] : 0;
                    if (logNo <= 0) continue;

                    TextLayout numTl = ts.Layout(logNo.ToString(), in numStyle, maxWidth: GutterWidthDip - 10f, align: TextAlign.End);
                    float ny = ly + MathF.Max(0f, (ln.Height - numTl.Height) * 0.5f);
                    ts.Paint(scene, numTl, boxX + 2f, ny, scale, i == activeCaret.LineIndex && el.IsFocused ? numActive : numMuted);
                }
            }

            if (el.IsFocused && HasSelection && compLen == 0)
            {
                (int s0, int s1) = Selection;
                var selColor = new Color(theme.Accent.R, theme.Accent.G, theme.Accent.B, 96);
                TextSelectionPaint.PaintSelection(scene, tl.SelectionRects(s0, s1), textX, textY, scale, selColor, opacity);
            }

            if (el.IsFocused && compLen > 0)
            {
                TextSelectionPaint.PaintComposition(scene, tl.SelectionRects(compStart, compStart + compLen), textX, textY, scale, theme.Accent, opacity);
            }

            if (display.Length > 0)
            {
                Color textColor = el.Style.TextColor ?? theme.Text;
                ts.Paint(scene, tl, textX, textY, scale, TextSelectionPaint.ApplyOpacity(textColor, opacity),
                    clipTopDip: boxY - 4f, clipBottomDip: boxY + boxH + 4f);
            }

            if (!_options.ReadOnly && el.IsFocused && !el.IsDisabled && (_caretVisible || compLen > 0))
            {
                TextSelectionPaint.PaintCaret(scene, activeCaret, 18f, textX, textY, scale, theme.Accent, opacity);
            }

            // Paint inline autocomplete popup directly next to the caret
            if (_popupVisible && _completion is not null && _completion.Items.Count > 0 && el.IsFocused)
            {
                PaintCompletionPopup(scene, ts, theme, scale, opacity, boxX, boxY, boxW, boxH, textX + activeCaret.X, textY + activeCaret.Y, activeCaret.Height);
            }
        }

        scene.Ops.Add(new Op { Kind = OpKind.PopClip });
    }

    private void PaintCompletionPopup(
        Scene.Scene scene,
        TextSystem ts,
        Theme theme,
        float scale,
        float opacity,
        float innerX,
        float innerY,
        float innerW,
        float innerH,
        float caretDipX,
        float caretDipY,
        float caretDipH)
    {
        IReadOnlyList<CodeCompletionItem> items = _completion!.Items;
        int visibleCount = Math.Min(PopupMaxVisibleRows, items.Count);
        float popupW = MathF.Min(MathF.Max(260f, innerW * 0.56f), MathF.Max(180f, innerW - 12f));
        float popupH = visibleCount * PopupRowHeightDip + PopupPaddingDip * 2f;

        float px = Math.Clamp(caretDipX, innerX + GutterTotalW, MathF.Max(innerX + GutterTotalW, innerX + innerW - popupW - 4f));
        float belowY = caretDipY + MathF.Max(18f, caretDipH) + 3f;
        float py = (belowY + popupH <= innerY + innerH - 2f)
            ? belowY
            : MathF.Max(innerY + 2f, caretDipY - popupH - 3f);

        _popupRectDip = new Rect(px, py, popupW, popupH);

        // Backdrop rounded card with border
        Color cardBg = theme.IsDark ? new Color(24, 29, 41, 248) : new Color(255, 255, 255, 250);
        scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(px * scale, py * scale, popupW * scale, popupH * scale),
            Color = TextSelectionPaint.ApplyOpacity(cardBg, opacity),
            Radii = new Vector4(8f * scale),
            Border = new Vector4(MathF.Max(1f, scale)),
            BorderColor = TextSelectionPaint.ApplyOpacity(theme.Border, opacity),
            Opacity = 1f,
        });

        var tagStyle = new TextStyle("Consolas", 10.5f, FontWeight.SemiBold);
        var labelStyle = new TextStyle("Consolas", 12.5f, FontWeight.Medium);
        var detailStyle = new TextStyle("system-ui", 11f, FontWeight.Regular);

        for (int row = 0; row < visibleCount; row++)
        {
            int idx = _completionScrollIdx + row;
            if ((uint)idx >= (uint)items.Count) break;
            CodeCompletionItem item = items[idx];
            float ry = py + PopupPaddingDip + row * PopupRowHeightDip;
            bool selected = idx == _completionSelectedIdx;

            if (selected)
            {
                Color selBg = new Color(theme.Accent.R, theme.Accent.G, theme.Accent.B, theme.IsDark ? (byte)64 : (byte)42);
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect((px + 3f) * scale, ry * scale, (popupW - 6f) * scale, PopupRowHeightDip * scale),
                    Color = TextSelectionPaint.ApplyOpacity(selBg, opacity),
                    Radii = new Vector4(5f * scale),
                    Opacity = 1f,
                });
            }

            float cursorX = px + 8f;
            if (!string.IsNullOrEmpty(item.KindTag))
            {
                Color kc = item.KindColor ?? theme.Accent;
                float tagW = 34f;
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect(cursorX * scale, (ry + 4f) * scale, tagW * scale, (PopupRowHeightDip - 8f) * scale),
                    Color = TextSelectionPaint.ApplyOpacity(new Color(kc.R, kc.G, kc.B, 34), opacity),
                    Radii = new Vector4(4f * scale),
                    Opacity = 1f,
                });
                TextLayout tagTl = ts.Layout(item.KindTag, in tagStyle, maxWidth: tagW, align: TextAlign.Center);
                ts.Paint(scene, tagTl, cursorX, ry + (PopupRowHeightDip - tagTl.Height) * 0.5f, scale, TextSelectionPaint.ApplyOpacity(kc, opacity));
                cursorX += tagW + 7f;
            }

            float remainW = MathF.Max(40f, px + popupW - cursorX - 8f);
            float labelBudget = string.IsNullOrEmpty(item.Detail) ? remainW : MathF.Min(165f, remainW * 0.48f);
            TextLayout lblTl = ts.Layout(item.Label, in labelStyle, maxWidth: labelBudget, maxLines: 1, ellipsis: true);
            ts.Paint(scene, lblTl, cursorX, ry + (PopupRowHeightDip - lblTl.Height) * 0.5f, scale,
                TextSelectionPaint.ApplyOpacity(theme.Text, opacity));

            if (!string.IsNullOrEmpty(item.Detail))
            {
                float detX = cursorX + MathF.Min(labelBudget, lblTl.Width) + 10f;
                float detW = px + popupW - detX - 8f;
                if (detW > 36f)
                {
                    TextLayout detTl = ts.Layout(item.Detail, in detailStyle, maxWidth: detW, maxLines: 1, ellipsis: true);
                    ts.Paint(scene, detTl, detX, ry + (PopupRowHeightDip - detTl.Height) * 0.5f, scale,
                        TextSelectionPaint.ApplyOpacity(theme.TextMuted, opacity));
                }
            }
        }
    }
}
