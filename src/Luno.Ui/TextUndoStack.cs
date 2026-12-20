// Bounded Undo/Redo history stack with typing-burst coalescing for TextInput and TextArea.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Luno.Ui;

internal enum TextEditKind : byte
{
    Other = 0,
    Insert = 1,
    Delete = 2,
}

internal readonly record struct TextSnapshot(string Text, int Caret, int Anchor);

internal sealed class TextUndoStack
{
    private const int MaxEntries = 200;
    private const double CoalesceSeconds = 0.8;

    private readonly List<TextSnapshot> _undo = [];
    private readonly List<TextSnapshot> _redo = [];
    private TextEditKind _lastKind = TextEditKind.Other;
    private long _lastTimestamp;
    private int _lastEndOffset = -1;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Clears all undo/redo history (e.g. when a different document is loaded).</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _lastKind = TextEditKind.Other;
        _lastTimestamp = 0;
        _lastEndOffset = -1;
    }

    /// <summary>Ends the current typing burst so the next edit always starts a fresh undo entry.</summary>
    public void BreakCoalescing()
    {
        _lastKind = TextEditKind.Other;
        _lastEndOffset = -1;
    }

    /// <summary>Records the state right before an edit is applied.</summary>
    public void RecordBeforeEdit(string beforeText, int beforeCaret, int beforeAnchor, TextEditKind kind, int editStart, int replacementLen, bool hasBreakChar)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = _lastTimestamp == 0 ? double.MaxValue : Stopwatch.GetElapsedTime(_lastTimestamp, now).TotalSeconds;

        bool canCoalesce = kind != TextEditKind.Other
            && kind == _lastKind
            && !hasBreakChar
            && elapsed <= CoalesceSeconds
            && _undo.Count > 0
            && (kind == TextEditKind.Insert ? editStart == _lastEndOffset : editStart + 1 == _lastEndOffset || editStart == _lastEndOffset);

        if (!canCoalesce)
        {
            if (_undo.Count >= MaxEntries)
            {
                _undo.RemoveAt(0);
            }
            _undo.Add(new TextSnapshot(beforeText, beforeCaret, beforeAnchor));
        }

        _redo.Clear();
        _lastKind = hasBreakChar ? TextEditKind.Other : kind;
        _lastTimestamp = now;
        _lastEndOffset = editStart + replacementLen;
    }

    public bool TryUndo(string currentText, int currentCaret, int currentAnchor, out TextSnapshot restored)
    {
        if (_undo.Count == 0)
        {
            restored = default;
            return false;
        }
        BreakCoalescing();
        _redo.Add(new TextSnapshot(currentText, currentCaret, currentAnchor));
        int last = _undo.Count - 1;
        restored = _undo[last];
        _undo.RemoveAt(last);
        return true;
    }

    public bool TryRedo(string currentText, int currentCaret, int currentAnchor, out TextSnapshot restored)
    {
        if (_redo.Count == 0)
        {
            restored = default;
            return false;
        }
        BreakCoalescing();
        _undo.Add(new TextSnapshot(currentText, currentCaret, currentAnchor));
        int last = _redo.Count - 1;
        restored = _redo[last];
        _redo.RemoveAt(last);
        return true;
    }
}
