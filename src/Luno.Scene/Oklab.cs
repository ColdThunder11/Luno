// Ported from MyGo (MIT), internal/scene/oklab.go.

using System.Numerics;
using Luno.Core;

namespace Luno.Scene;

public partial class Scene
{
    /// <summary>
    /// Oklab returns c, in sRGB, in the Oklab color space, as the renderers
    /// mix gradients in it: the CPU's from this, the GPU's from the stops'
    /// values it gives them, or from the same math in their shaders.
    /// </summary>
    public static Vector3 Oklab(Color c)
    {
        float r = ToLinear(c.R / 255f), g = ToLinear(c.G / 255f), b = ToLinear(c.B / 255f);
        // The sums are float32 in Go, widened only for the cbrt.
        float l = (float)Math.Cbrt((double)(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b));
        float m = (float)Math.Cbrt((double)(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b));
        float s = (float)Math.Cbrt((double)(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b));
        return new Vector3(
            0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
            1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
            0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    internal static float ToLinear(float c)
    {
        if (c <= 0.04045f)
        {
            return c / 12.92f;
        }
        return (float)Math.Pow((double)((c + 0.055f) / 1.055f), 2.4);
    }
}
