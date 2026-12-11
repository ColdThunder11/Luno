// Helpers the ported tests share.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;

namespace Luno.Scene.Tests;

internal static class T
{
    /// <summary>A scene of w×h pixels with ops, as the Go tests build with
    /// a struct literal.</summary>
    internal static Scene Scene(int w, int h, params Op[] ops)
    {
        var s = new Luno.Scene.Scene { Width = w, Height = h };
        s.Ops.AddRange(ops);
        return s;
    }

    /// <summary>Go's bytes.Repeat.</summary>
    internal static byte[] Repeat(byte b, int n)
    {
        var pix = new byte[n];
        Array.Fill(pix, b);
        return pix;
    }

    internal static List<uint> Words(params uint[] words) => [.. words];

    /// <summary>Go's math.Float32bits.</summary>
    internal static uint Bits(float v) => BitConverter.SingleToUInt32Bits(v);

    internal static float Float(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    /// <summary>Go's r4 helper of transform_test.go.</summary>
    internal static Vector4 R4(float v) => new(v, v, v, v);

    internal static bool SameBytes(List<byte> a, List<byte> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }
        return true;
    }
}
