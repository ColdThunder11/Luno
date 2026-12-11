// Views into a scene's shared lists, for the Go slices that point into
// Scene.Words and Scene.Stops: an effect's uniforms and quads, and a
// clip's stops, are (list, start, count) triples, so re-pointing one at
// another range never allocates and the lists stay the single storage.

using System.Numerics;

namespace Luno.Scene;

/// <summary>A Go []uint32 slice: a list, a start and a count.</summary>
public struct UintSlice
{
    public List<uint>? List;
    public int Start;
    public int Count;

    public UintSlice(List<uint>? list, int start, int count) { List = list; Start = start; Count = count; }

    public uint this[int i]
    {
        get => List![Start + i];
        set => List![Start + i] = value;
    }

    /// <summary>Go's slices.Equal: the same words, nil counting as empty.</summary>
    public bool EqualContent(UintSlice o)
    {
        if (Count != o.Count)
        {
            return false;
        }
        for (int i = 0; i < Count; i++)
        {
            if (this[i] != o[i])
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>A Go []Stop slice: a list, a start and a count.</summary>
public struct StopSlice
{
    public List<Stop>? List;
    public int Start;
    public int Count;

    public StopSlice(List<Stop>? list, int start, int count) { List = list; Start = start; Count = count; }

    public Stop this[int i]
    {
        get => List![Start + i];
        set => List![Start + i] = value;
    }

    /// <summary>Go's slices.Equal: the same stops, nil counting as empty.</summary>
    public bool EqualContent(StopSlice o)
    {
        if (Count != o.Count)
        {
            return false;
        }
        for (int i = 0; i < Count; i++)
        {
            if (this[i] != o[i])
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>Per-component access Go's [4]float32 and [3]float32 indexing
/// had, which System.Numerics vectors do without.</summary>
public static class Vec
{
    public static float At(Vector4 v, int i) => i switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };
    public static ref float At(ref Vector4 v, int i)
    {
        if (i == 0) { return ref v.X; }
        if (i == 1) { return ref v.Y; }
        if (i == 2) { return ref v.Z; }
        return ref v.W;
    }
    public static float At(Vector3 v, int i) => i switch { 0 => v.X, 1 => v.Y, _ => v.Z };
    public static ref float At(ref Vector3 v, int i)
    {
        if (i == 0) { return ref v.X; }
        if (i == 1) { return ref v.Y; }
        return ref v.Z;
    }
    public static float At(Vector2 v, int i) => i == 0 ? v.X : v.Y;
    public static ref float At(ref Vector2 v, int i)
    {
        if (i == 0) { return ref v.X; }
        return ref v.Y;
    }
}
