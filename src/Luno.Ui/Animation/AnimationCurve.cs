// Easing curves, damped spring physics (with mid-flight velocity preservation),
// and Oklab perceptual color interpolation for Luno.Ui animations.
// Inspired by MyGo (MIT), ui/animated.go & internal/motion.

using System;
using System.Numerics;
using Luno.Core;

namespace Luno.Ui;

/// <summary>A time-remapping curve mapping normalized progress t in [0, 1] to [0, 1].</summary>
public readonly struct Easing
{
    private readonly byte _kind;
    private readonly float _x1, _y1, _x2, _y2;

    private Easing(byte kind, float x1 = 0f, float y1 = 0f, float x2 = 1f, float y2 = 1f)
    {
        _kind = kind;
        _x1 = x1;
        _y1 = y1;
        _x2 = x2;
        _y2 = y2;
    }

    public static readonly Easing Linear = new(0);
    public static readonly Easing EaseOut = CubicBezier(0.16f, 1f, 0.3f, 1f);
    public static readonly Easing EaseIn = CubicBezier(0.42f, 0f, 1f, 1f);
    public static readonly Easing EaseInOut = CubicBezier(0.4f, 0f, 0.2f, 1f);
    public static readonly Easing Standard = CubicBezier(0.2f, 0f, 0f, 1f);

    public static Easing CubicBezier(float x1, float y1, float x2, float y2) =>
        new(1, Math.Clamp(x1, 0f, 1f), y1, Math.Clamp(x2, 0f, 1f), y2);

    public float Sample(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        if (_kind == 0) return t;

        // Solve bezierX(u) = t using Newton-Raphson with bisection fallback.
        float u = t;
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 6; i++)
        {
            float x = SampleCubic(_x1, _x2, u) - t;
            if (MathF.Abs(x) < 1e-5f) break;
            if (x < 0f) lo = u; else hi = u;
            float dx = SampleCubicDerivative(_x1, _x2, u);
            if (MathF.Abs(dx) > 1e-5f)
            {
                float next = u - x / dx;
                u = next > lo && next < hi ? next : 0.5f * (lo + hi);
            }
            else
            {
                u = 0.5f * (lo + hi);
            }
        }
        return SampleCubic(_y1, _y2, u);
    }

    private static float SampleCubic(float p1, float p2, float u)
    {
        float inv = 1f - u;
        return 3f * inv * inv * u * p1 + 3f * inv * u * u * p2 + u * u * u;
    }

    private static float SampleCubicDerivative(float p1, float p2, float u)
    {
        float inv = 1f - u;
        return 3f * inv * inv * p1 + 6f * inv * u * (p2 - p1) + 3f * u * u * (1f - p2);
    }
}

/// <summary>Damped harmonic oscillator parameters for natural, interruptible UI motion.</summary>
public readonly record struct Spring(
    float Stiffness = 300f,
    float Damping = 28f,
    float Mass = 1f,
    float Precision = 0.001f)
{
    public static readonly Spring Snappy = new(Stiffness: 440f, Damping: 34f, Mass: 1f, Precision: 0.001f);
    public static readonly Spring Smooth = new(Stiffness: 260f, Damping: 28f, Mass: 1f, Precision: 0.001f);
    public static readonly Spring Bouncy = new(Stiffness: 320f, Damping: 16f, Mass: 1f, Precision: 0.001f);
    public static readonly Spring Gentle = new(Stiffness: 180f, Damping: 24f, Mass: 1f, Precision: 0.001f);
}

/// <summary>Describes how an animation moves toward a target: either a timed curve or a physical spring.</summary>
public readonly struct AnimationSpec
{
    public readonly bool IsSpring;
    public readonly Spring Spring;
    public readonly float DurationSeconds;
    public readonly float DelaySeconds;
    public readonly Easing Easing;
    public readonly bool NonMotion;

    private AnimationSpec(bool isSpring, Spring spring, float duration, float delay, Easing easing, bool nonMotion)
    {
        IsSpring = isSpring;
        Spring = spring;
        DurationSeconds = duration;
        DelaySeconds = delay;
        Easing = easing;
        NonMotion = nonMotion;
    }

    public static AnimationSpec Tween(float durationSeconds, Easing? easing = null, float delaySeconds = 0f, bool nonMotion = false) =>
        new(false, default, MathF.Max(0f, durationSeconds), MathF.Max(0f, delaySeconds), easing ?? Easing.EaseOut, nonMotion);

    public static AnimationSpec FromSpring(Spring spring, float delaySeconds = 0f, bool nonMotion = false) =>
        new(true, spring, 0f, MathF.Max(0f, delaySeconds), Easing.Linear, nonMotion);

    public static readonly AnimationSpec Fast = Tween(0.13f, Easing.EaseOut);
    public static readonly AnimationSpec Normal = Tween(0.22f, Easing.EaseOut);
    public static readonly AnimationSpec Snappy = FromSpring(Spring.Snappy);
    public static readonly AnimationSpec Smooth = FromSpring(Spring.Smooth);
    public static readonly AnimationSpec Bouncy = FromSpring(Spring.Bouncy);
}

/// <summary>
/// Scalar motion track supporting both timed easing curves and damped springs.
/// Retargeting mid-flight preserves velocity so interruptions feel fluid.
/// </summary>
internal struct ScalarTrack
{
    private double _startTime;
    private double _lastTime;
    private float _from;
    private float _target;
    private float _value;
    private float _velocity;
    private AnimationSpec _spec;
    private bool _active;

    public float Value => _value;
    public float Target => _target;
    public float Velocity => _velocity;
    public bool IsActive => _active;

    public void Jump(float value, double now)
    {
        _from = _target = _value = value;
        _velocity = 0f;
        _startTime = _lastTime = now;
        _active = false;
    }

    public void Retarget(float target, AnimationSpec spec, double now, bool instant = false)
    {
        if (instant || (!spec.IsSpring && spec.DurationSeconds <= 1e-4f && spec.DelaySeconds <= 1e-4f))
        {
            Jump(target, now);
            return;
        }
        if (MathF.Abs(target - _target) <= 1e-6f && (_active || MathF.Abs(target - _value) <= 1e-6f))
        {
            return;
        }
        _from = _value;
        _target = target;
        _spec = spec;
        _startTime = now + spec.DelaySeconds;
        _lastTime = now;
        _active = true;
    }

    /// <summary>Advances the track to <paramref name="now"/>; returns true if the value changed.</summary>
    public bool Step(double now)
    {
        if (!_active) return false;
        if (now < _startTime)
        {
            _lastTime = now;
            return false;
        }

        float prev = _value;
        if (_spec.IsSpring)
        {
            double dtTotal = Math.Clamp(now - Math.Max(_lastTime, _startTime), 0.0, 0.1);
            _lastTime = now;

            Spring s = _spec.Spring;
            float mass = MathF.Max(0.01f, s.Mass);
            float k = MathF.Max(0.1f, s.Stiffness);
            float c = MathF.Max(0f, s.Damping);
            float eps = MathF.Max(1e-5f, s.Precision * MathF.Max(1f, MathF.Abs(_target - _from)));

            // Sub-step semi-implicit Euler at <= 1/240s for unconditional numerical stability.
            const double maxSub = 1.0 / 240.0;
            int steps = Math.Max(1, (int)Math.Ceiling(dtTotal / maxSub));
            float dt = (float)(dtTotal / steps);
            for (int i = 0; i < steps; i++)
            {
                float disp = _value - _target;
                float accel = (-k * disp - c * _velocity) / mass;
                _velocity += accel * dt;
                _value += _velocity * dt;
            }

            if (MathF.Abs(_value - _target) <= eps && MathF.Abs(_velocity) <= eps * 10f)
            {
                _value = _target;
                _velocity = 0f;
                _active = false;
            }
        }
        else
        {
            float elapsed = (float)(now - _startTime);
            float dur = MathF.Max(1e-4f, _spec.DurationSeconds);
            float t = Math.Clamp(elapsed / dur, 0f, 1f);
            float eased = _spec.Easing.Sample(t);
            float next = _from + (_target - _from) * eased;
            float dt = (float)Math.Max(1e-4, now - _lastTime);
            _velocity = (next - _value) / dt;
            _value = next;
            _lastTime = now;

            if (t >= 1f)
            {
                _value = _target;
                _velocity = 0f;
                _active = false;
            }
        }

        return MathF.Abs(_value - prev) > 1e-6f || !_active;
    }
}

/// <summary>Perceptual Oklab color interpolation matching Luno.Scene's color math.</summary>
internal static class ColorLerp
{
    public static Color Oklab(Color a, Color b, float t)
    {
        if (t <= 0f) return a;
        if (t >= 1f) return b;
        if (a == b) return a;

        // Handle transparent endpoints cleanly: keep the opaque color's chroma so fading doesn't gray out.
        if (a.A == 0 && b.A > 0)
        {
            return new Color(b.R, b.G, b.B, ToByte(b.A * t));
        }
        if (b.A == 0 && a.A > 0)
        {
            return new Color(a.R, a.G, a.B, ToByte(a.A * (1f - t)));
        }

        Vector3 la = SrgbToOklab(a);
        Vector3 lb = SrgbToOklab(b);
        Vector3 m = Vector3.Lerp(la, lb, t);
        (byte r, byte g, byte bl) = OklabToSrgb(m);
        byte alpha = ToByte(a.A + (b.A - a.A) * t);
        return new Color(r, g, bl, alpha);
    }

    private static Vector3 SrgbToOklab(Color c)
    {
        float r = ToLinear(c.R / 255f);
        float g = ToLinear(c.G / 255f);
        float b = ToLinear(c.B / 255f);

        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);

        return new Vector3(
            0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
            1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
            0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    private static (byte R, byte G, byte B) OklabToSrgb(Vector3 lab)
    {
        float l_ = lab.X + 0.3963377774f * lab.Y + 0.2158037573f * lab.Z;
        float m_ = lab.X - 0.1055613458f * lab.Y - 0.0638541728f * lab.Z;
        float s_ = lab.X - 0.0894841775f * lab.Y - 1.2914855480f * lab.Z;

        float l = l_ * l_ * l_;
        float m = m_ * m_ * m_;
        float s = s_ * s_ * s_;

        float r = +4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
        float g = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
        float b = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;

        return (ToByte(FromLinear(r) * 255f), ToByte(FromLinear(g) * 255f), ToByte(FromLinear(b) * 255f));
    }

    private static float ToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float FromLinear(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
}
