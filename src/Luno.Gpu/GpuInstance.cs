// Ported in spirit from MyGo (MIT), internal/gpu/gpu.go.
// Matches struct Inst in src/Luno.Vulkan/Shaders/shader.glsl (14 * vec4 = 224 bytes).

using System.Numerics;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.Gpu;

/// <summary>One instanced quad consumed directly by GPU vertex/fragment shaders.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuInstance
{
    public Vector4 Rect;
    public Vector4 Radii;
    public Vector4 Inner;
    public Vector4 Color;
    public Vector4 Color2;
    public Vector4 Border;
    public Vector4 Grad;
    public Vector4 Uv;
    public Vector4 Clip;
    public Vector4 ClipRadii;
    public Vector4 Params;
    public Vector4 Transform0;
    public Vector4 Transform1;
    public Vector4 Transform2;

    public const int ByteSize = 14 * 16; // 224 bytes

    private static readonly Vector4 Unclipped = new(-1e6f, -1e6f, 2e6f, 2e6f);

    /// <summary>Creates an unclipped rounded rectangle fill (optional uniform border).</summary>
    public static GpuInstance Fill(
        Rect rect,
        Vector4 radii,
        Color color,
        float borderWidth = 0f,
        Color borderColor = default,
        float opacity = 1f,
        bool continuousCorners = false)
    {
        Vector4 r = continuousCorners ? -radii : radii;
        Vector4 inner = borderWidth > 0f
            ? new Vector4(
                MathF.Max(MathF.Abs(radii.X) - borderWidth, 0f),
                MathF.Max(MathF.Abs(radii.Y) - borderWidth, 0f),
                MathF.Max(MathF.Abs(radii.Z) - borderWidth, 0f),
                MathF.Max(MathF.Abs(radii.W) - borderWidth, 0f))
            : Vector4.Zero;
        if (continuousCorners)
        {
            inner = -inner;
        }
        return new GpuInstance
        {
            Rect = new Vector4(rect.X, rect.Y, rect.W, rect.H),
            Radii = r,
            Inner = inner,
            Color = ToStraight(color),
            Border = ToStraight(borderColor),
            Uv = borderWidth > 0f ? new Vector4(borderWidth) : Vector4.Zero,
            Clip = Unclipped,
            Params = new Vector4(0f, 0f, 0f, opacity),
            Transform0 = new Vector4(1f, 0f, 0f, 0f),
            Transform1 = new Vector4(0f, 1f, 0f, 0f),
            Transform2 = Vector4.Zero,
        };
    }

    /// <summary>Creates a linear gradient rounded rectangle fill (Oklab or sRGB).</summary>
    public static GpuInstance LinearGradient(
        Rect rect,
        Vector4 radii,
        Color startColor,
        Color endColor,
        Vector2 startPoint,
        Vector2 endPoint,
        bool oklab = true,
        float opacity = 1f,
        bool continuousCorners = false)
    {
        GpuInstance inst = Fill(rect, radii, startColor, opacity: opacity, continuousCorners: continuousCorners);
        inst.Color2 = ToStraight(endColor);
        inst.Grad = new Vector4(startPoint.X, startPoint.Y, endPoint.X, endPoint.Y);
        inst.Params.Z = oklab ? 2f : 1f;
        return inst;
    }

    /// <summary>Creates a soft outer drop shadow for a rounded rectangle.</summary>
    public static GpuInstance DropShadow(
        Rect shadowRect,
        Vector4 radii,
        float sigma,
        Color color,
        Rect castRect = default,
        Vector4 castRadii = default,
        float opacity = 1f,
        bool continuousCorners = false)
    {
        return new GpuInstance
        {
            Rect = new Vector4(shadowRect.X, shadowRect.Y, shadowRect.W, shadowRect.H),
            Radii = continuousCorners ? -radii : radii,
            Inner = continuousCorners ? -castRadii : castRadii,
            Color = ToStraight(color),
            Uv = new Vector4(castRect.X, castRect.Y, castRect.W, castRect.H),
            Clip = Unclipped,
            Params = new Vector4(1f, 0f, sigma, opacity),
            Transform0 = new Vector4(1f, 0f, 0f, 0f),
            Transform1 = new Vector4(0f, 1f, 0f, 0f),
            Transform2 = Vector4.Zero,
        };
    }

    internal static Vector4 ToStraight(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
}
