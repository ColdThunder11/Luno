// Demand-driven animation frame clock and timed repaint scheduler.
// Requests frames ONLY while animations are actively moving, or schedules a
// single wake delay for periodic visual updates like caret blink (0 idle frames).

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Luno.Ui;

internal interface IAnimationTicker
{
    /// <summary>Advances animation state to <paramref name="nowSeconds"/>; returns true while still active.</summary>
    bool Step(double nowSeconds);
}

/// <summary>
/// Manages monotonic frame time, active per-frame animation tickers, and
/// deferred wake timers (such as caret blink) for a <see cref="UiTree"/>.
/// Supports deterministic manual time advancement in headless tests.
/// </summary>
public sealed class FrameClock
{
    private readonly List<IAnimationTicker> _tickers = [];
    private readonly List<ScheduledTimer> _timers = [];
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    private bool _manualClock;
    private double _nowSeconds;
    private int _nextTimerId = 1;

    private struct ScheduledTimer
    {
        public int Id;
        public double DueAt;
        public Action Callback;
    }

    /// <summary>Raised when a new animation or scheduled timer requires the host to schedule a frame.</summary>
    public event Action? WakeRequested;

    public double NowSeconds => _manualClock ? _nowSeconds : _stopwatch.Elapsed.TotalSeconds;

    public bool HasActiveAnimations => _tickers.Count > 0;

    /// <summary>Earliest pending timer delay in seconds, or null if idle.</summary>
    public double? NextWakeDelaySeconds
    {
        get
        {
            if (_tickers.Count > 0) return 0.0;
            if (_timers.Count == 0) return null;
            double minDue = double.PositiveInfinity;
            for (int i = 0; i < _timers.Count; i++)
            {
                if (_timers[i].DueAt < minDue) minDue = _timers[i].DueAt;
            }
            return Math.Max(0.0, minDue - NowSeconds);
        }
    }

    internal void Register(IAnimationTicker ticker)
    {
        if (!_tickers.Contains(ticker))
        {
            _tickers.Add(ticker);
            WakeRequested?.Invoke();
        }
    }

    internal void Unregister(IAnimationTicker ticker)
    {
        _tickers.Remove(ticker);
    }

    /// <summary>Schedules a one-shot callback after <paramref name="delaySeconds"/>; returns a cancellation handle.</summary>
    public int ScheduleAfter(double delaySeconds, Action callback)
    {
        int id = _nextTimerId++;
        _timers.Add(new ScheduledTimer
        {
            Id = id,
            DueAt = NowSeconds + Math.Max(0.0, delaySeconds),
            Callback = callback,
        });
        WakeRequested?.Invoke();
        return id;
    }

    public void CancelTimer(int id)
    {
        if (id == 0) return;
        for (int i = _timers.Count - 1; i >= 0; i--)
        {
            if (_timers[i].Id == id)
            {
                _timers.RemoveAt(i);
                return;
            }
        }
    }

    /// <summary>Advances all due timers and active animation tickers to the current clock time.</summary>
    public bool Tick() => Tick(NowSeconds);

    /// <summary>Advances the clock deterministically by <paramref name="deltaSeconds"/> (primarily for tests).</summary>
    public bool Advance(double deltaSeconds)
    {
        if (!_manualClock)
        {
            _nowSeconds = _stopwatch.Elapsed.TotalSeconds;
            _manualClock = true;
        }
        _nowSeconds += Math.Max(0.0, deltaSeconds);
        return Tick(_nowSeconds);
    }

    internal bool Tick(double nowSeconds)
    {
        bool changed = false;

        // Fire due timers first (e.g., caret blink toggle).
        if (_timers.Count > 0)
        {
            List<Action>? due = null;
            for (int i = _timers.Count - 1; i >= 0; i--)
            {
                if (_timers[i].DueAt <= nowSeconds + 1e-6)
                {
                    (due ??= []).Add(_timers[i].Callback);
                    _timers.RemoveAt(i);
                }
            }
            if (due is not null)
            {
                changed = true;
                for (int i = due.Count - 1; i >= 0; i--)
                {
                    due[i]();
                }
            }
        }

        // Advance active per-frame animation tickers.
        if (_tickers.Count > 0)
        {
            // Snapshot count safely in case a ticker registers/unregisters another during Step.
            var snapshot = _tickers.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                IAnimationTicker ticker = snapshot[i];
                if (!_tickers.Contains(ticker)) continue;
                bool stillActive = ticker.Step(nowSeconds);
                changed = true;
                if (!stillActive)
                {
                    _tickers.Remove(ticker);
                }
            }
        }

        return changed;
    }

    internal void Clear()
    {
        _tickers.Clear();
        _timers.Clear();
    }
}
