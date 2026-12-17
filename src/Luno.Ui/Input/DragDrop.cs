using System;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Text;

namespace Luno.Ui;

public enum DropOperation { None, Copy, Move, Link }
public sealed record DragData(
    object? Value = null,
    IReadOnlyList<string>? Files = null,
    string? Label = null,
    Func<Element>? Preview = null);
public readonly record struct DropEvent(DragData Data, float X, float Y, Modifiers Mods, DropOperation Operation);

public sealed partial class Element
{
    internal Func<DragData?>? DragSource;
    internal Func<DropEvent, DropOperation>? AcceptDrop;
    internal Action<DropEvent>? DropHandler;
    internal Action<bool>? DragHover;
    internal Action<DropEvent?>? DragOverHandler;

    public Element Draggable(Func<DragData?> source)
    {
        DragSource = source;
        IsInteractive = true;
        return this;
    }

    public Element DropTarget(Action<DropEvent> drop, Func<DropEvent, DropOperation>? accept = null,
        Action<bool>? hover = null, Action<DropEvent?>? dragOver = null)
    {
        DropHandler = drop;
        AcceptDrop = accept;
        DragHover = hover;
        DragOverHandler = dragOver;
        return this;
    }
}

/// <summary>Routes a drag to the innermost accepting target. Payloads are never moved or deleted automatically.</summary>
public sealed class DragDropManager
{
    private readonly UiTree _tree;
    private Element? _source, _target, _ghost;
    private float _startX, _startY;
    private DragData? _data;
    private DropEvent _current;
    private int? _timer;
    private float _scrollStep;
    internal Func<IReadOnlyList<string>, bool>? StartNative;
    internal DragDropManager(UiTree tree) => _tree = tree;
    public bool Active => _data != null;
    public Element? Target => _target;

    internal void Arm(Element element, PointerEvent e)
    {
        Cancel();
        _startX = e.X;
        _startY = e.Y;
        for (Element? node = element; node != null; node = node.Parent)
        {
            if (node.DragSource != null) { _source = node; break; }
            // Sliders, text selections and resize handles own their pointer gesture.
            if (node.PointerMoveHandler != null || node.ClickHandler != null) break;
        }
    }

    internal bool Move(float x, float y, Modifiers mods)
    {
        if (_data == null)
        {
            if (_source?.Tree != _tree || MathF.Abs(x - _startX) + MathF.Abs(y - _startY) < 5) return false;
            _data = _source.DragSource!();
            _source = null;
            if (_data == null) return false;
            MountGhost(_data, x, y);
        }
        if (_data.Files is { Count: > 0 } paths && (x < 0 || y < 0 || x >= _tree.ViewportWidth || y >= _tree.ViewportHeight)
            && StartNative?.Invoke(paths) == true)
        {
            Cancel();
            if (_tree.PointerCapture is { } captured) _tree.ReleasePointer(captured);
            return true;
        }
        PositionGhost(x, y);
        Route(_data, x, y, mods);
        return true;
    }

    private void MountGhost(DragData data, float x, float y)
    {
        RemoveGhost();
        Element? content = null;
        if (data.Preview is not null)
        {
            UiBuildScope.Run(_tree, null, () => content = data.Preview());
        }
        else if (!string.IsNullOrEmpty(data.Label))
        {
            UiBuildScope.Run(_tree, null, () =>
            {
                Theme t = _tree.Theme.Peek();
                content = Views.Row(Views.Label(data.Label).FontSize(13f).FontWeight(FontWeight.Medium).NoWrap())
                    .Padding(6f, 12f)
                    .Radius(8f)
                    .Background(t.CardBackground)
                    .Border(1.5f, t.Accent)
                    .Color(t.Text)
                    .Shadow(0f, 8f, 20f, t.Shadow);
            });
        }
        if (content is null) return;

        _ghost = content
            .Absolute(left: x + 12f, top: y + 12f)
            .ZIndex(960)
            .Opacity(0.86f)
            .PassThroughPointer(true);
        _tree.OverlayRoot.Add(_ghost);
    }

    private void PositionGhost(float x, float y)
    {
        if (_ghost is null) return;
        _ghost.Absolute(left: x + 12f, top: y + 12f);
    }

    private void RemoveGhost()
    {
        if (_ghost is not null)
        {
            _tree.OverlayRoot.Remove(_ghost);
            _ghost = null;
        }
    }

    private void Route(DragData data, float x, float y, Modifiers mods)
    {
        _current = new(data, x, y, mods, DropOperation.Copy);
        Element? next = null;
        var hit = _tree.DropHit(x, y);
        for (var node = hit; node != null; node = node.Parent)
        {
            if (node.IsDisabled || node.DropHandler == null) continue;
            var operation = node.AcceptDrop?.Invoke(_current) ?? DropOperation.Copy;
            if (operation == DropOperation.None) continue;
            _current = _current with { Operation = operation };
            next = node;
            break;
        }
        if (_target != next)
        {
            _target?.DragHover?.Invoke(false);
            _target?.DragOverHandler?.Invoke(null);
            _target = next;
            next?.DragHover?.Invoke(true);
        }
        _target?.DragOverHandler?.Invoke(_current);
        if (!Active) return;
        _scrollStep = 0;
        for (var el = hit; el != null; el = el.Parent)
        {
            if (el.ScrollWheelHandler == null && el.Style.Overflow != Overflow.Scroll) continue;
            var rect = el.LayoutRect;
            _scrollStep = y < rect.Y + 20 ? -16 : y > rect.Y + rect.H - 20 ? 16 : 0;
            break;
        }
        if (_scrollStep == 0 || _timer != null) return;
        _timer = _tree.Clock.ScheduleAfter(0.04, () =>
        {
            _timer = null;
            var current = _current;
            if (!Active || _scrollStep == 0 || !_tree.HandleScroll(current.X, current.Y, 0, _scrollStep)) return;
            _tree.Layout(_tree.ViewportWidth, _tree.ViewportHeight);
            if (Active) Route(current.Data, current.X, current.Y, current.Mods);
        });
    }

    public bool Drop(DragData data, float x, float y, Modifiers mods = 0)
    {
        try
        {
            Route(data, x, y, mods);
            if (_target?.Tree != _tree) return false;
            _target.DropHandler!(_current);
            return true;
        }
        finally { Cancel(); }
    }

    internal bool Finish(float x, float y, Modifiers mods)
    {
        _source = null;
        if (_data == null) return false;
        Drop(_data, x, y, mods);
        return true;
    }

    public void Cancel()
    {
        if (_timer is int timer) _tree.Clock.CancelTimer(timer);
        _timer = null;
        _data = null;
        _source = null;
        RemoveGhost();
        var target = _target;
        _target = null;
        target?.DragHover?.Invoke(false);
        target?.DragOverHandler?.Invoke(null);
    }
}
