// Declarative per-element style transitions: smoothly interpolates colors (in Oklab),
// opacity, corner radius, and 2D pose transforms (TranslateX/Y, Scale) at paint time
// without re-running reactive bindings or relayouting the tree.

using System;
using Luno.Core;

namespace Luno.Ui;

[Flags]
public enum TransitionProperties : byte
{
    None = 0,
    Colors = 1 << 0,
    Opacity = 1 << 1,
    Radius = 1 << 2,
    Transform = 1 << 3,
    All = Colors | Opacity | Radius | Transform,
}

public readonly record struct StyleTransition(
    AnimationSpec Spec,
    TransitionProperties Properties = TransitionProperties.All)
{
    public static StyleTransition Fast(TransitionProperties properties = TransitionProperties.All) =>
        new(AnimationSpec.Fast, properties);

    public static StyleTransition Smooth(TransitionProperties properties = TransitionProperties.All) =>
        new(AnimationSpec.Smooth, properties);

    public static StyleTransition Snappy(TransitionProperties properties = TransitionProperties.All) =>
        new(AnimationSpec.Snappy, properties);
}

internal struct ResolvedVisuals
{
    public Color Background;
    public Color BorderColor;
    public Color TextColor;
    public float Opacity;
    public float Radius;
    public float TranslateX;
    public float TranslateY;
    public float Scale;
}

/// <summary>Per-element runtime interpolation state driven by <see cref="FrameClock"/>.</summary>
internal sealed class ElementTransitionState(Element owner) : IAnimationTicker
{
    private bool _initialized;

    private Color _bgFrom, _bgTarget, _bgCurrent;
    private ScalarTrack _bgProgress;

    private Color _borderFrom, _borderTarget, _borderCurrent;
    private ScalarTrack _borderProgress;

    private Color _textFrom, _textTarget, _textCurrent;
    private ScalarTrack _textProgress;

    private ScalarTrack _opacity;
    private ScalarTrack _radius;
    private ScalarTrack _tx;
    private ScalarTrack _ty;
    private ScalarTrack _scale;

    public bool IsActive =>
        _bgProgress.IsActive || _borderProgress.IsActive || _textProgress.IsActive
        || _opacity.IsActive || _radius.IsActive || _tx.IsActive || _ty.IsActive || _scale.IsActive;

    public ResolvedVisuals Resolve(
        in ResolvedVisuals target,
        in StyleTransition transition,
        ResolvedVisuals? enterInitial,
        UiTree? tree)
    {
        double now = tree?.Clock.NowSeconds ?? 0.0;
        bool reduceMotion = tree?.ReduceMotion ?? false;
        AnimationSpec spec = transition.Spec;
        TransitionProperties props = transition.Properties;

        if (!_initialized)
        {
            _initialized = true;
            ResolvedVisuals start = enterInitial ?? target;

            _bgFrom = _bgTarget = _bgCurrent = start.Background;
            _bgProgress.Jump(1f, now);

            _borderFrom = _borderTarget = _borderCurrent = start.BorderColor;
            _borderProgress.Jump(1f, now);

            _textFrom = _textTarget = _textCurrent = start.TextColor;
            _textProgress.Jump(1f, now);

            _opacity.Jump(start.Opacity, now);
            _radius.Jump(start.Radius, now);
            _tx.Jump(start.TranslateX, now);
            _ty.Jump(start.TranslateY, now);
            _scale.Jump(start.Scale, now);

            if (!enterInitial.HasValue)
            {
                return target;
            }
        }

        bool anyStarted = false;

        if ((props & TransitionProperties.Colors) != 0)
        {
            anyStarted |= RetargetColor(ref _bgFrom, ref _bgTarget, ref _bgCurrent, ref _bgProgress, target.Background, spec, now);
            anyStarted |= RetargetColor(ref _borderFrom, ref _borderTarget, ref _borderCurrent, ref _borderProgress, target.BorderColor, spec, now);
            anyStarted |= RetargetColor(ref _textFrom, ref _textTarget, ref _textCurrent, ref _textProgress, target.TextColor, spec, now);
        }
        else
        {
            _bgCurrent = _bgTarget = target.Background;
            _borderCurrent = _borderTarget = target.BorderColor;
            _textCurrent = _textTarget = target.TextColor;
        }

        if ((props & TransitionProperties.Opacity) != 0)
        {
            anyStarted |= RetargetScalar(ref _opacity, target.Opacity, spec, now, instant: false);
        }
        else
        {
            _opacity.Jump(target.Opacity, now);
        }

        if ((props & TransitionProperties.Radius) != 0)
        {
            anyStarted |= RetargetScalar(ref _radius, target.Radius, spec, now, instant: reduceMotion);
        }
        else
        {
            _radius.Jump(target.Radius, now);
        }

        if ((props & TransitionProperties.Transform) != 0)
        {
            anyStarted |= RetargetScalar(ref _tx, target.TranslateX, spec, now, instant: reduceMotion && !spec.NonMotion);
            anyStarted |= RetargetScalar(ref _ty, target.TranslateY, spec, now, instant: reduceMotion && !spec.NonMotion);
            anyStarted |= RetargetScalar(ref _scale, target.Scale, spec, now, instant: reduceMotion && !spec.NonMotion);
        }
        else
        {
            _tx.Jump(target.TranslateX, now);
            _ty.Jump(target.TranslateY, now);
            _scale.Jump(target.Scale, now);
        }

        if (anyStarted && tree is not null)
        {
            tree.Clock.Register(this);
        }

        return new ResolvedVisuals
        {
            Background = _bgCurrent,
            BorderColor = _borderCurrent,
            TextColor = _textCurrent,
            Opacity = Math.Clamp(_opacity.Value, 0f, 1f),
            Radius = MathF.Max(0f, _radius.Value),
            TranslateX = _tx.Value,
            TranslateY = _ty.Value,
            Scale = MathF.Max(0.01f, _scale.Value),
        };
    }

    public bool Step(double nowSeconds)
    {
        bool active = false;

        if (_bgProgress.IsActive)
        {
            _bgProgress.Step(nowSeconds);
            _bgCurrent = _bgProgress.IsActive ? ColorLerp.Oklab(_bgFrom, _bgTarget, Math.Clamp(_bgProgress.Value, 0f, 1f)) : _bgTarget;
            active |= _bgProgress.IsActive;
        }
        if (_borderProgress.IsActive)
        {
            _borderProgress.Step(nowSeconds);
            _borderCurrent = _borderProgress.IsActive ? ColorLerp.Oklab(_borderFrom, _borderTarget, Math.Clamp(_borderProgress.Value, 0f, 1f)) : _borderTarget;
            active |= _borderProgress.IsActive;
        }
        if (_textProgress.IsActive)
        {
            _textProgress.Step(nowSeconds);
            _textCurrent = _textProgress.IsActive ? ColorLerp.Oklab(_textFrom, _textTarget, Math.Clamp(_textProgress.Value, 0f, 1f)) : _textTarget;
            active |= _textProgress.IsActive;
        }
        if (_opacity.IsActive) { _opacity.Step(nowSeconds); active |= _opacity.IsActive; }
        if (_radius.IsActive) { _radius.Step(nowSeconds); active |= _radius.IsActive; }
        if (_tx.IsActive) { _tx.Step(nowSeconds); active |= _tx.IsActive; }
        if (_ty.IsActive) { _ty.Step(nowSeconds); active |= _ty.IsActive; }
        if (_scale.IsActive) { _scale.Step(nowSeconds); active |= _scale.IsActive; }

        owner.MarkPaintDirty();
        return active;
    }

    public void Detach(UiTree? tree) => tree?.Clock.Unregister(this);

    private static bool RetargetColor(
        ref Color from, ref Color target, ref Color current, ref ScalarTrack progress,
        Color desired, AnimationSpec spec, double now)
    {
        if (desired == target) return progress.IsActive;
        from = current;
        target = desired;
        progress.Jump(0f, now);
        progress.Retarget(1f, spec, now, instant: false);
        if (!progress.IsActive) current = desired;
        return progress.IsActive;
    }

    private static bool RetargetScalar(ref ScalarTrack track, float desired, AnimationSpec spec, double now, bool instant)
    {
        if (MathF.Abs(desired - track.Target) <= 1e-4f) return track.IsActive;
        track.Retarget(desired, spec, now, instant);
        return track.IsActive;
    }
}
