// Shared scene test helpers.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;

namespace Luno.Scene.Tests;

internal static class T
{
    /// <summary>Creates a scene with the given dimensions and operations.</summary>
    internal static Scene Scene(int w, int h, params Op[] ops)
    {
        var s = new Luno.Scene.Scene { Width = w, Height = h };
        s.Ops.AddRange(ops);
        return s;
    }

    /// <summary>Creates an array of n copies of the given byte.</summary>
    internal static byte[] Repeat(byte b, int n)
    {
        var pix = new byte[n];
        Array.Fill(pix, b);
        return pix;
    }

    internal static List<uint> Words(params uint[] words) => [.. words];

    /// <summary>Returns the bit pattern of a float.</summary>
    internal static uint Bits(float v) => BitConverter.SingleToUInt32Bits(v);

    internal static float Float(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    /// <summary>Sets all four components to the same value.</summary>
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
