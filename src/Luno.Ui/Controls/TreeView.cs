using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Expansion is independent of selection and survives a new snapshot of the roots.</summary>
public sealed class TreeViewState<TKey> where TKey : notnull
{
    private readonly Signal<HashSet<TKey>> _expanded = Views.State(new HashSet<TKey>());
    public IReadOnlySet<TKey> Expanded => _expanded.Get();
    public ScrollController Scroll { get; } = new();
    public void Expand(TKey key, bool expanded = true)
    {
        var next = new HashSet<TKey>(_expanded.Peek());
        if (expanded ? next.Add(key) : next.Remove(key)) _expanded.Set(next);
    }
    public void Restore(IEnumerable<TKey> keys) => _expanded.Set(keys.ToHashSet());
}

/// <summary>Lazy child source. The supplied dispatcher posts completions to the UI thread.</summary>
public sealed class AsyncChildren<T>(Func<T, CancellationToken, Task<IReadOnlyList<T>>> load, Action<Action> post) : IDisposable
{
    private readonly Signal<IReadOnlyList<T>> _children = Views.State<IReadOnlyList<T>>([]);
    private readonly Signal<Exception?> _error = Views.State<Exception?>(null);
    private readonly Signal<bool> _loading = Views.State(false);
    public IReader<IReadOnlyList<T>> Items => _children;
    public IReader<Exception?> Error => _error;
    public IReader<bool> Loading => _loading;
    private CancellationTokenSource? _request;
    private bool _loaded;
    private bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }

    private void Cancel()
    {
        var request = _request;
        _request = null;
        request?.Cancel();
        _loading.Set(false);
    }

    public void SetExpanded(T item, bool expanded)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!expanded) Cancel();
        else if (!_loaded && _request == null) Reload(item);
    }

    public void Reload(T item)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var previous = _request;
        var request = _request = new();
        previous?.Cancel();
        _loading.Set(true);
        _error.Set(null);
        _ = Run(item, request);
    }

    private async Task Run(T item, CancellationTokenSource request)
    {
        IReadOnlyList<T>? result = null;
        Exception? error = null;
        try { result = await load(item, request.Token).ConfigureAwait(false); }
        catch (Exception ex) { error = ex; }
        post(() =>
        {
            request.Dispose();
            if (_request != request) return;
            _request = null;
            _loaded = error == null;
            _error.Set(error);
            if (result != null) _children.Set(result);
            _loading.Set(false);
        });
    }
}

public static partial class Views
{
    private readonly record struct Branch<T>(T Item, int Depth, int Parent, bool Open, bool CanExpand);

    public static Element TreeView<T, TKey>(Func<IReadOnlyList<T>> roots, Func<T, TKey> key,
        Func<T, IReadOnlyList<T>> children, Func<T, bool> hasChildren, Func<T, Element> render,
        SelectionModel<TKey> selection, TreeViewState<TKey>? state = null,
        Action<T>? activate = null, Action<T, bool>? expansionChanged = null,
        float rowHeight = 30, float indent = 18,
        Action<T, float, float>? secondaryClick = null) where TKey : notnull
    {
        state ??= new();
        var flat = Computed<IReadOnlyList<Branch<T>>>(() =>
        {
            var result = new List<Branch<T>>();
            var seen = new HashSet<TKey>();
            var expanded = state.Expanded;
            void Visit(IReadOnlyList<T> nodes, int level, int parent)
            {
                foreach (var item in nodes)
                {
                    var id = key(item);
                    if (!seen.Add(id)) throw new ArgumentException("TreeView keys must be unique and the tree acyclic.");
                    bool folder = hasChildren(item);
                    bool open = folder && expanded.Contains(id);
                    int index = result.Count;
                    result.Add(new(item, level, parent, open, folder));
                    if (open) Visit(children(item), level + 1, index);
                }
            }
            Visit(roots(), 0, -1);
            return result;
        });

        void Toggle(Branch<T> node)
        {
            if (!node.CanExpand) return;
            state.Expand(key(node.Item), !node.Open);
            expansionChanged?.Invoke(node.Item, !node.Open);
        }

        bool Navigate(KeyEvent e, IReadOnlyList<Branch<T>> list, int index)
        {
            if (index < 0 || e.Key is not (Key.Left or Key.Right)) return false;
            var node = list[index];
            bool right = e.Key == Key.Right;
            if (node.CanExpand && node.Open != right) Toggle(node);
            else
            {
                int target = right ? index + 1 : node.Parent;
                if (target >= 0 && target < list.Count && (!right || list[target].Parent == index))
                {
                    selection.Select(key(list[target].Item));
                    state.Scroll.ScrollIntoView(target);
                }
            }
            return true;
        }

        Element RowFor(Branch<T> node)
        {
            var disclosure = Box().Width(20).NoShrink().AlignSelf(Align.Stretch).Center();
            if (node.CanExpand)
                disclosure.Add(Label(node.Open ? "▾" : "▸")).OnClick(() => Toggle(node));
            return Row(disclosure, render(node.Item).Grow()).Padding(Edges.Only(left: node.Depth * indent));
        }
        return ItemsView(flat.Get, node => key(node.Item), selection, RowFor, rowHeight, 0,
            node => { if (node.CanExpand) Toggle(node); else activate?.Invoke(node.Item); },
            state.Scroll, navigate: Navigate,
            secondaryClick: secondaryClick is null ? null : (node, x, y) => secondaryClick(node.Item, x, y));
    }
}
