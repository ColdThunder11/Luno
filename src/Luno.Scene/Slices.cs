// Zero-allocation range view into a shared List<T> (such as Scene.Words and
// Scene.Stops), so re-pointing at another range never allocates and the list
// stays the single backing storage.

using System.Runtime.InteropServices;

namespace Luno.Scene;

/// <summary>A non-allocating slice view into a <see cref="List{T}"/>.</summary>
public readonly struct ListSlice<T>(List<T>? list, int start, int count) where T : IEquatable<T>
{
    public readonly List<T>? List = list;
    public readonly int Start = start;
    public readonly int Count = count;

    public T this[int i]
    {
        get => List![Start + i];
        set => List![Start + i] = value;
    }

    public ReadOnlySpan<T> AsSpan() =>
        List is null || Count == 0 ? ReadOnlySpan<T>.Empty : CollectionsMarshal.AsSpan(List).Slice(Start, Count);

    public bool SequenceEqual(ListSlice<T> other) => AsSpan().SequenceEqual(other.AsSpan());
}
