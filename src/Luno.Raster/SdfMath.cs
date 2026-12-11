// Ported in spirit from MyGo (MIT), internal/raster/corner.go & internal/gpu/vulkan/shader.glsl.
// Matches shader.glsl's SDF rounded rectangles, continuous corners, Evan Wallace
// box shadows, Oklab/sRGB gradients, stripes, and dashed borders mathematically.

using System.Numerics;
using System.Runtime.CompilerServices;
using Luno.Core;
using Luno.Scene;

namespace Luno.Raster;

internal readonly struct ContCorner
{
    public const float Extent = 1.528665f;

    public readonly float R;
    public readonly float E;
    public readonly float Eff;
    public readonly float Cx;
    public readonly float Cy;

    public ContCorner(float r, float rh, float rv, float w, float h)
    {
        R = r;
        E = Extent * r;
        Cx = Clamp01((Extent - w / MathF.Max(r + rh, 1e-6f)) / (Extent - 1f));
        Cy = Clamp01((Extent - h / MathF.Max(r + rv, 1e-6f)) / (Extent - 1f));
        Eff = E + (r - E) * MathF.Max(Cx, Cy);
    }

    public float Dist(float u, float v)
    {
        float ax = MathF.Max(0f, 1f - u / E);
        float ay = MathF.Max(0f, 1f - v / E);
        float l = MathF.Sqrt(ax * ax + ay * ay);
        float hi = MathF.Max(ax, ay);
        float lo = MathF.Min(ax, ay);
        float rho = hi > 0f ? MathF.Min(lo / hi, 1f) : 0f;
        float p = (((-0.926054f * rho + 3.15601f) * rho - 3.64122f) * rho + 1.26803f) * rho + 0.268531f;
        float f1 = l + 1f - 1f / (1f - rho * rho * MathF.Min(l, 1f) * p);
        float qx = MathF.Max(0f, ax * Extent - (Extent - 1f));
        float qy = MathF.Max(0f, ay * Extent - (Extent - 1f));
        float f2 = MathF.Sqrt(qx * qx + qy * qy) * 0.654166f + 0.345834f;
        float s = ay > ax ? 1f : -1f;
        float w = Clamp01(0.5f - s + s * rho);
        float fx = f1 + (f2 - f1) * Cx;
        float fy = f1 + (f2 - f1) * Cy;
        return MathF.Min(MathF.Max(Eff - u, Eff - v), 0f) + E * (fx + (fy - fx) * w - 1f);
    }

    public float Inset(float v)
    {
        if (v >= E || R <= 0f)
        {
            return 0f;
        }
        float lo = v < R ? R - MathF.Sqrt(v * (2f * R - v)) : 0f;
        float hi = E - MathF.Sqrt(v * (2f * E - v));
        float dlo = Dist(lo, v);
        float dhi = Dist(hi, v);
        if (dlo <= 0f) return lo;
        if (dhi >= 0f) return hi;

        int side = 0;
        for (int n = 0; n < 5; n++)
        {
            float m = (lo * dhi - hi * dlo) / (dhi - dlo);
            float dm = Dist(m, v);
            if (dm > 0f)
            {
                lo = m;
                dlo = dm;
                if (side == 1) dhi *= 0.5f;
                side = 1;
            }
            else
            {
                hi = m;
                dhi = dm;
                if (side == -1) dlo *= 0.5f;
                side = -1;
            }
        }
        return (lo * dhi - hi * dlo) / (dhi - dlo);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
}

internal static class SdfMath
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Coverage(float d) => Clamp01(0.5f - d);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float AreaCoverage(float px, float py, Rect rect)
    {
        float cx = Clamp01(MathF.Min(rect.X + rect.W, px + 0.5f) - MathF.Max(rect.X, px - 0.5f));
        float cy = Clamp01(MathF.Min(rect.Y + rect.H, py + 0.5f) - MathF.Max(rect.Y, py - 0.5f));
        return cx * cy;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SdRoundRect(float px, float py, Rect rect, Vector4 radii)
    {
        float hx = rect.W * 0.5f;
        float hy = rect.H * 0.5f;
        float qx = px - rect.X - hx;
        float qy = py - rect.Y - hy;
        float r = qx < 0f
            ? (qy < 0f ? radii.X : radii.W)
            : (qy < 0f ? radii.Y : radii.Z);
        float ax = MathF.Abs(qx) - hx + r;
        float ay = MathF.Abs(qy) - hy + r;
        float ox = MathF.Max(ax, 0f);
        float oy = MathF.Max(ay, 0f);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(ax, ay), 0f) - r;
    }

    public static float RectCoverage(float px, float py, Rect rect, Vector4 radii)
    {
        if (radii == Vector4.Zero)
        {
            return AreaCoverage(px, py, rect);
        }
        if (radii.X < 0f || radii.Y < 0f || radii.Z < 0f || radii.W < 0f)
        {
            Vector4 abs = Vector4.Abs(radii);
            return ContCoverage(px, py, rect, abs);
        }
        return Coverage(SdRoundRect(px, py, rect, radii));
    }

    private static float ContCoverage(float px, float py, Rect rect, Vector4 r)
    {
        var c0 = new ContCorner(r.X, r.Y, r.W, rect.W, rect.H);
        var c1 = new ContCorner(r.Y, r.X, r.Z, rect.W, rect.H);
        var c2 = new ContCorner(r.Z, r.W, r.Y, rect.W, rect.H);
        var c3 = new ContCorner(r.W, r.Z, r.X, rect.W, rect.H);

        float d = ContValue(px, py, rect, c0, c1, c2, c3, out bool curved);
        if (!curved)
        {
            return AreaCoverage(px, py, rect);
        }
        if (MathF.Abs(d) > 2f)
        {
            return d < 0f ? 1f : 0f;
        }
        const float h = 1f / 16f;
        float dx = ContValue(px + h, py, rect, c0, c1, c2, c3, out _);
        float dy = ContValue(px, py + h, rect, c0, c1, c2, c3, out _);
        return Clamp01(0.5f - d * h / MathF.Max(MathF.Abs(dx - d) + MathF.Abs(dy - d), 1e-6f));
    }

    private static float ContValue(
        float px, float py, Rect rect,
        in ContCorner c0, in ContCorner c1, in ContCorner c2, in ContCorner c3,
        out bool curved)
    {
        float dl = px - rect.X;
        float dt = py - rect.Y;
        float dr = rect.X + rect.W - px;
        float db = rect.Y + rect.H - py;
        float val = MathF.Max(MathF.Max(-dl, -dt), MathF.Max(-dr, -db));
        curved = false;

        if (c0.R > 0f && dl < c0.E && dt < c0.E) { val = MathF.Max(val, c0.Dist(dl, dt)); curved = true; }
        if (c1.R > 0f && dr < c1.E && dt < c1.E) { val = MathF.Max(val, c1.Dist(dr, dt)); curved = true; }
        if (c2.R > 0f && dr < c2.E && db < c2.E) { val = MathF.Max(val, c2.Dist(dr, db)); curved = true; }
        if (c3.R > 0f && dl < c3.E && db < c3.E) { val = MathF.Max(val, c3.Dist(dl, db)); curved = true; }
        return val;
    }

    public static float LocalValue(float px, float py, Rect rect, Vector4 radii)
    {
        if (radii.X < 0f || radii.Y < 0f || radii.Z < 0f || radii.W < 0f)
        {
            Vector4 r = Vector4.Abs(radii);
            var c0 = new ContCorner(r.X, r.Y, r.W, rect.W, rect.H);
            var c1 = new ContCorner(r.Y, r.X, r.Z, rect.W, rect.H);
            var c2 = new ContCorner(r.Z, r.W, r.Y, rect.W, rect.H);
            var c3 = new ContCorner(r.W, r.Z, r.X, rect.W, rect.H);
            return ContValue(px, py, rect, c0, c1, c2, c3, out _);
        }
        return SdRoundRect(px, py, rect, radii);
    }

    public static float LocalCoverage(float fx, float fy, float lx, float ly, Rect rect, Vector4 radii, bool transformed, in Affine inv)
    {
        if (!transformed)
        {
            return RectCoverage(lx, ly, rect, radii);
        }
        if (inv.Perspective())
        {
            (float dxX, float dxY) = inv.Point(fx + 0.5f, fy + 0.5f);
            (float dyX, float dyY) = inv.Point(fx + 0.5f, fy - 0.5f);
            dxX -= lx; dxY -= ly;
            dyX -= lx; dyY -= ly;
            float reach = MathF.Max(MathF.Abs(dxX) + MathF.Abs(dxY), MathF.Abs(dyX) + MathF.Abs(dyY)) * 2f;
            float d = LocalValue(lx, ly, rect, radii);
            if (d < -reach) return 1f;
            if (d > reach) return 0f;
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
            {
                float oy = (sy + 0.5f) * 0.25f - 0.5f;
                for (int sx = 0; sx < 4; sx++)
                {
                    float ox = (sx + 0.5f) * 0.25f - 0.5f;
                    (float qx, float qy) = inv.Point(fx + ox, fy + oy);
                    if (LocalValue(qx, qy, rect, radii) <= 0f) hits++;
                }
            }
            return hits * (1f / 16f);
        }
        else
        {
            float dxX = inv.A, dxY = inv.B;
            float dyX = inv.C, dyY = inv.D;
            float ax = (dxX + dyX) * 0.5f, ay = (dxY + dyY) * 0.5f;
            float bx = (dxX - dyX) * 0.5f, by = (dxY - dyY) * 0.5f;
            float reach = MathF.Max(MathF.Abs(ax) + MathF.Abs(ay), MathF.Abs(bx) + MathF.Abs(by)) * 2f;
            float d = LocalValue(lx, ly, rect, radii);
            if (d < -reach) return 1f;
            if (d > reach) return 0f;
            int hits = 0;
            for (int sy = 0; sy < 4; sy++)
            {
                float oy = (sy + 0.5f) * 0.25f - 0.5f;
                for (int sx = 0; sx < 4; sx++)
                {
                    float ox = (sx + 0.5f) * 0.25f - 0.5f;
                    float qx = lx + dxX * ox + dyX * oy;
                    float qy = ly + dxY * ox + dyY * oy;
                    if (LocalValue(qx, qy, rect, radii) <= 0f) hits++;
                }
            }
            return hits * (1f / 16f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ErfApprox(float x)
    {
        float s = MathF.Sign(x);
        float a = MathF.Abs(x);
        float t = 1f + (0.278393f + (0.230389f + 0.078108f * (a * a)) * a) * a;
        t *= t;
        return s - s / (t * t);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Gaussian(float x, float sigma) =>
        MathF.Exp(-(x * x) / (2f * sigma * sigma)) / (2.50662827463f * sigma);

    private static float ShadowX(float x, float y, float sigma, float corner, float hx, float hy, bool continuous, in ContCorner cc)
    {
        float curved;
        if (continuous)
        {
            float v = hy - MathF.Abs(y);
            curved = v < cc.E ? hx - cc.Inset(v) : hx;
        }
        else
        {
            float delta = MathF.Min(hy - corner - MathF.Abs(y), 0f);
            curved = hx - corner + MathF.Sqrt(MathF.Max(0f, corner * corner - delta * delta));
        }
        float scale = 0.70710678f / sigma;
        float i0 = 0.5f + 0.5f * ErfApprox((x - curved) * scale);
        float i1 = 0.5f + 0.5f * ErfApprox((x + curved) * scale);
        return i1 - i0;
    }

    public static float BoxShadow(float px, float py, Rect rect, float sigma, Vector4 radii)
    {
        Vector4 absR = Vector4.Abs(radii);
        float corner = MathF.Max(MathF.Max(absR.X, absR.Y), MathF.Max(absR.Z, absR.W));
        bool continuous = (radii.X < 0f || radii.Y < 0f || radii.Z < 0f || radii.W < 0f) && corner > 0f;
        ContCorner cc = continuous ? new ContCorner(corner, corner, corner, rect.W, rect.H) : default;

        float hx = rect.W * 0.5f;
        float hy = rect.H * 0.5f;
        float qx = px - rect.X - hx;
        float qy = py - rect.Y - hy;
        float low = qy - hy;
        float high = qy + hy;
        float from = Math.Clamp(-3f * sigma, low, high);
        float to = Math.Clamp(3f * sigma, low, high);
        float dy = (to - from) * 0.25f;
        float y = from + dy * 0.5f;
        float v = 0f;
        for (int n = 0; n < 4; n++)
        {
            v += ShadowX(qx, qy - y, sigma, corner, hx, hy, continuous, in cc) * Gaussian(y, sigma) * dy;
            y += dy;
        }
        return v;
    }

    public static float Dash(float px, float py, Rect rect, Vector4 bw)
    {
        float qx = px - rect.X;
        float qy = py - rect.Y;
        float dt = bw.X > 0f ? qy / bw.X : 1e9f;
        float dr = bw.Y > 0f ? (rect.W - qx) / bw.Y : 1e9f;
        float db = bw.Z > 0f ? (rect.H - qy) / bw.Z : 1e9f;
        float dl = bw.W > 0f ? qx / bw.W : 1e9f;

        float s, len, w;
        if (dt <= dr && dt <= db && dt <= dl) { s = qx; len = rect.W; w = bw.X; }
        else if (dr <= db && dr <= dl) { s = qy; len = rect.H; w = bw.Y; }
        else if (db <= dl) { s = rect.W - qx; len = rect.W; w = bw.Z; }
        else { s = rect.H - qy; len = rect.H; w = bw.W; }

        float n = MathF.Max(1f, MathF.Floor((len / (3f * w) + 1f) * 0.5f + 0.5f));
        float period = 6f * w;
        if (n * period <= len) n += 1f;
        if ((n - 1f) * period > len) n -= 1f;
        float seg = len / (2f * n - 1f);
        float k = MathF.Floor(s / seg);
        float f = s - k * seg;
        float edge = MathF.Min(f, seg - f);
        return Coverage(k - 2f * MathF.Floor(k * 0.5f) < 0.5f ? -edge : edge);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ToSrgbChannel(float v)
    {
        float a = MathF.Abs(v);
        float s = a <= 0.0031308f ? a * 12.92f : 1.055f * MathF.Pow(a, 1f / 2.4f) - 0.055f;
        return MathF.CopySign(s, v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 FromOklab(Vector3 lab)
    {
        float l = lab.X + 0.3963377774f * lab.Y + 0.2158037573f * lab.Z;
        float m = lab.X - 0.1055613458f * lab.Y - 0.0638541728f * lab.Z;
        float s = lab.X - 0.0894841775f * lab.Y - 1.2914855480f * lab.Z;
        l = l * l * l;
        m = m * m * m;
        s = s * s * s;
        return new Vector3(
            ToSrgbChannel(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s),
            ToSrgbChannel(-1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s),
            ToSrgbChannel(-0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector4 Premul(Vector4 straight) =>
        new(straight.X * straight.W, straight.Y * straight.W, straight.Z * straight.W, straight.W);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector4 Straight(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);

    public static Vector4 EvalPaint(
        float px, float py,
        Paint mode,
        Rect rect,
        Vector4 c1, Vector4 c2,
        Vector4 grad,
        ReadOnlySpan<Stop> stops)
    {
        if (mode == Paint.Solid)
        {
            return Premul(c1);
        }
        if (mode == Paint.Stripes)
        {
            float s = (px - rect.X) * grad.X + (py - rect.Y) * grad.Y;
            float phase = s - grad.W * MathF.Floor(s / grad.W);
            float cov = Coverage(MathF.Min(MathF.Max(-phase, phase - grad.Z), grad.W - phase));
            return Premul(c1) * cov + Premul(c2) * (1f - cov);
        }
        if (mode == Paint.Linear || mode == Paint.Oklab)
        {
            float dx = grad.Z - grad.X;
            float dy = grad.W - grad.Y;
            float t = Clamp01(((px - grad.X) * dx + (py - grad.Y) * dy) / MathF.Max(dx * dx + dy * dy, 0.0001f));
            float a = c1.W + (c2.W - c1.W) * t;
            if (mode == Paint.Linear)
            {
                Vector4 p1 = Premul(c1);
                Vector4 p2 = Premul(c2);
                return Vector4.Lerp(p1, p2, t);
            }
            if (a <= 0f)
            {
                return Vector4.Zero;
            }
            Vector3 lab1 = RgbToOklab(new Vector3(c1.X, c1.Y, c1.Z)) * c1.W;
            Vector3 lab2 = RgbToOklab(new Vector3(c2.X, c2.Y, c2.Z)) * c2.W;
            Vector3 lab = Vector3.Lerp(lab1, lab2, t) / a;
            Vector3 rgb = Vector3.Clamp(FromOklab(lab), Vector3.Zero, Vector3.One);
            return new Vector4(rgb * a, a);
        }

        // Multi-stop gradients (LinearStops, Conic, Radial — sRGB or Oklab).
        float gt;
        if (mode == Paint.LinearStops || mode == Paint.LinearStopsOklab)
        {
            float dx = grad.Z - grad.X;
            float dy = grad.W - grad.Y;
            gt = ((px - grad.X) * dx + (py - grad.Y) * dy) / MathF.Max(dx * dx + dy * dy, 0.0001f);
        }
        else if (mode == Paint.Conic || mode == Paint.ConicOklab)
        {
            float dx = px - grad.X;
            float dy = py - grad.Y;
            gt = (MathF.Atan2(dx, -dy) - grad.Z) * 0.15915494309189535f;
            gt -= MathF.Floor(gt);
        }
        else
        {
            float dx = px - grad.X;
            float dy = py - grad.Y;
            gt = MathF.Sqrt(dx * dx + dy * dy) / MathF.Max(grad.Z, 0.0001f);
        }

        bool useOklab = mode is Paint.LinearStopsOklab or Paint.ConicOklab or Paint.RadialOklab;
        return EvalStops(stops, gt, useOklab);
    }

    private static Vector4 EvalStops(ReadOnlySpan<Stop> stops, float t, bool oklab)
    {
        if (stops.IsEmpty)
        {
            return Vector4.Zero;
        }
        if (t <= stops[0].At)
        {
            return Premul(Straight(stops[0].Color));
        }
        int last = stops.Length - 1;
        if (t >= stops[last].At)
        {
            return Premul(Straight(stops[last].Color));
        }
        Stop a = stops[0], b = stops[last];
        for (int i = 1; i < last; i++)
        {
            if (t < stops[i].At)
            {
                b = stops[i];
                break;
            }
            a = stops[i];
        }
        float f = Clamp01((t - a.At) / MathF.Max(b.At - a.At, 1e-6f));
        Vector4 ca = Straight(a.Color);
        Vector4 cb = Straight(b.Color);
        float alpha = ca.W + (cb.W - ca.W) * f;
        if (!oklab)
        {
            return Vector4.Lerp(Premul(ca), Premul(cb), f);
        }
        if (alpha <= 0f)
        {
            return Vector4.Zero;
        }
        Vector3 labA = Scene.Scene.Oklab(a.Color) * ca.W;
        Vector3 labB = Scene.Scene.Oklab(b.Color) * cb.W;
        Vector3 rgb = Vector3.Clamp(FromOklab(Vector3.Lerp(labA, labB, f) / alpha), Vector3.Zero, Vector3.One);
        return new Vector4(rgb * alpha, alpha);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float ToLinearChannel(float c)
    {
        float a = MathF.Abs(c);
        float l = a <= 0.04045f ? a / 12.92f : MathF.Pow((a + 0.055f) / 1.055f, 2.4f);
        return MathF.CopySign(l, c);
    }

    private static Vector3 RgbToOklab(Vector3 srgb)
    {
        float lr = ToLinearChannel(srgb.X);
        float lg = ToLinearChannel(srgb.Y);
        float lb = ToLinearChannel(srgb.Z);
        float l = MathF.Cbrt(0.4122214708f * lr + 0.5363325363f * lg + 0.0514459929f * lb);
        float m = MathF.Cbrt(0.2119034982f * lr + 0.6806995451f * lg + 0.1073969566f * lb);
        float s = MathF.Cbrt(0.0883024619f * lr + 0.2817188376f * lg + 0.6299787005f * lb);
        return new Vector3(
            0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
            1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
            0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }
}
