// Reactive animated values (AnimatedFloat & AnimatedColor) driven by FrameClock.
// Readable inside any Luno.Reactive effect/memo/binding just like Signal<T>.

using System;
using Luno.Core;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>
/// A reactive float that moves smoothly toward targets along a curve or damped spring
/// on the <see cref="UiTree"/>'s <see cref="FrameClock"/>.
/// </summary>
public sealed class AnimatedFloat : IReader<float>, IAnimationTicker, IDisposable
{
    private readonly UiTree _tree;
    private readonly Signal<float> _value;
    private readonly Signal<bool> _resting;
    private readonly AnimationSpec _defaultSpec;
    private ScalarTrack _track;
    private bool _disposed;

    public AnimatedFloat(UiTree tree, float initialValue, AnimationSpec? spec = null)
    {
        _tree = tree;
        _defaultSpec = spec ?? AnimationSpec.Smooth;
        _value = Reactive.Reactive.NewSignal(initialValue).OwnedWrite();
        _resting = Reactive.Reactive.NewSignal(true).OwnedWrite();
        _track.Jump(initialValue, tree.Clock.NowSeconds);
    }

    public float Get() => _value.Get();
    public float Peek() => _value.Peek();
    public float Target => _track.Target;
    public bool IsResting => _resting.Get();

    public void Set(float target, AnimationSpec? specOverride = null)
    {
        if (_disposed) return;
        AnimationSpec spec = specOverride ?? _defaultSpec;
        bool instant = _tree.ReduceMotion && !spec.NonMotion;
        _track.Retarget(target, spec, _tree.Clock.NowSeconds, instant);
        if (_track.IsActive)
        {
            _resting.Set(false);
            _tree.Clock.Register(this);
        }
        else
        {
            _value.Set(_track.Value);
            _resting.Set(true);
        }
    }

    public void Jump(float value)
    {
        if (_disposed) return;
        _tree.Clock.Unregister(this);
        _track.Jump(value, _tree.Clock.NowSeconds);
        _value.Set(value);
        _resting.Set(true);
    }

    bool IAnimationTicker.Step(double nowSeconds)
    {
        if (_disposed) return false;
        if (_track.Step(nowSeconds))
        {
            _value.Set(_track.Value);
        }
        if (!_track.IsActive)
        {
            _resting.Set(true);
            return false;
        }
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tree.Clock.Unregister(this);
    }
}

/// <summary>
/// A reactive <see cref="Color"/> that interpolates smoothly in perceptual Oklab space.
/// </summary>
public sealed class AnimatedColor : IReader<Color>, IAnimationTicker, IDisposable
{
    private readonly UiTree _tree;
    private readonly Signal<Color> _value;
    private readonly AnimationSpec _defaultSpec;
    private Color _from;
    private Color _target;
    private ScalarTrack _progress;
    private bool _disposed;

    public AnimatedColor(UiTree tree, Color initialColor, AnimationSpec? spec = null)
    {
        _tree = tree;
        _defaultSpec = spec ?? AnimationSpec.Fast;
        _from = _target = initialColor;
        _value = Reactive.Reactive.NewSignal(initialColor).OwnedWrite();
        _progress.Jump(1f, tree.Clock.NowSeconds);
    }

    public Color Get() => _value.Get();
    public Color Peek() => _value.Peek();
    public Color Target => _target;

    public void Set(Color target, AnimationSpec? specOverride = null)
    {
        if (_disposed || target == _target) return;
        _from = _value.Peek();
        _target = target;
        AnimationSpec spec = specOverride ?? _defaultSpec;
        _progress.Jump(0f, _tree.Clock.NowSeconds);
        _progress.Retarget(1f, spec, _tree.Clock.NowSeconds, instant: false);
        if (_progress.IsActive)
        {
            _tree.Clock.Register(this);
        }
        else
        {
            _value.Set(target);
        }
    }

    public void Jump(Color color)
    {
        if (_disposed) return;
        _tree.Clock.Unregister(this);
        _from = _target = color;
        _progress.Jump(1f, _tree.Clock.NowSeconds);
        _value.Set(color);
    }

    bool IAnimationTicker.Step(double nowSeconds)
    {
        if (_disposed) return false;
        if (_progress.Step(nowSeconds))
        {
            _value.Set(ColorLerp.Oklab(_from, _target, Math.Clamp(_progress.Value, 0f, 1f)));
        }
        if (!_progress.IsActive)
        {
            _value.Set(_target);
            return false;
        }
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tree.Clock.Unregister(this);
    }
}
