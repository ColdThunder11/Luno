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
/// Uses an indexed binary min-heap for O(1) next-wake queries and O(log N)
/// scheduling/cancellation, with reusable scratch buffers for zero steady-state allocations.
/// </summary>
public sealed class FrameClock
{
    private readonly List<IAnimationTicker> _tickers = [];
    private readonly HashSet<IAnimationTicker> _tickerSet = [];
    private readonly List<IAnimationTicker> _tickerSnapshot = [];

    private readonly List<ScheduledTimer> _timerHeap = [];
    private readonly Dictionary<int, int> _timerIndex = [];
    private readonly List<Action> _dueScratch = [];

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

    /// <summary>Earliest pending timer delay in seconds, or null if idle (O(1) via min-heap root).</summary>
    public double? NextWakeDelaySeconds
    {
        get
        {
            if (_tickers.Count > 0) return 0.0;
            if (_timerHeap.Count == 0) return null;
            return Math.Max(0.0, _timerHeap[0].DueAt - NowSeconds);
        }
    }

    internal void Register(IAnimationTicker ticker)
    {
        if (_tickerSet.Add(ticker))
        {
            _tickers.Add(ticker);
            WakeRequested?.Invoke();
        }
    }

    internal void Unregister(IAnimationTicker ticker)
    {
        if (_tickerSet.Remove(ticker))
        {
            _tickers.Remove(ticker);
        }
    }

    /// <summary>Schedules a one-shot callback after <paramref name="delaySeconds"/>; returns a cancellation handle.</summary>
    public int ScheduleAfter(double delaySeconds, Action callback)
    {
        int id = _nextTimerId++;
        int pos = _timerHeap.Count;
        _timerHeap.Add(new ScheduledTimer
        {
            Id = id,
            DueAt = NowSeconds + Math.Max(0.0, delaySeconds),
            Callback = callback,
        });
        _timerIndex[id] = pos;
        HeapSiftUp(pos);
        WakeRequested?.Invoke();
        return id;
    }

    public void CancelTimer(int id)
    {
        if (id == 0 || !_timerIndex.Remove(id, out int pos)) return;
        HeapRemoveAt(pos);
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

        // Fire due timers first (e.g., caret blink toggle) using reusable scratch list.
        if (_timerHeap.Count > 0 && _timerHeap[0].DueAt <= nowSeconds + 1e-6)
        {
            int baseCount = _dueScratch.Count;
            while (_timerHeap.Count > 0 && _timerHeap[0].DueAt <= nowSeconds + 1e-6)
            {
                ScheduledTimer top = _timerHeap[0];
                _timerIndex.Remove(top.Id);
                HeapRemoveAt(0);
                _dueScratch.Add(top.Callback);
            }
            if (_dueScratch.Count > baseCount)
            {
                changed = true;
                try
                {
                    for (int i = baseCount; i < _dueScratch.Count; i++)
                    {
                        _dueScratch[i]();
                    }
                }
                finally
                {
                    _dueScratch.RemoveRange(baseCount, _dueScratch.Count - baseCount);
                }
            }
        }

        // Advance active per-frame animation tickers using reusable snapshot buffer (zero per-frame array allocation).
        if (_tickers.Count > 0)
        {
            int snapStart = _tickerSnapshot.Count;
            int count = _tickers.Count;
            if (_tickerSnapshot.Capacity < snapStart + count)
            {
                _tickerSnapshot.Capacity = snapStart + count;
            }
            for (int i = 0; i < count; i++)
            {
                _tickerSnapshot.Add(_tickers[i]);
            }

            try
            {
                int snapEnd = _tickerSnapshot.Count;
                for (int i = snapStart; i < snapEnd; i++)
                {
                    IAnimationTicker ticker = _tickerSnapshot[i];
                    if (!_tickerSet.Contains(ticker)) continue;
                    bool stillActive = ticker.Step(nowSeconds);
                    changed = true;
                    if (!stillActive && _tickerSet.Remove(ticker))
                    {
                        _tickers.Remove(ticker);
                    }
                }
            }
            finally
            {
                _tickerSnapshot.RemoveRange(snapStart, _tickerSnapshot.Count - snapStart);
            }
        }

        return changed;
    }

    internal void Clear()
    {
        _tickers.Clear();
        _tickerSet.Clear();
        _tickerSnapshot.Clear();
        _timerHeap.Clear();
        _timerIndex.Clear();
        _dueScratch.Clear();
    }

    private void HeapRemoveAt(int pos)
    {
        int last = _timerHeap.Count - 1;
        if (pos < last)
        {
            ScheduledTimer moved = _timerHeap[last];
            _timerHeap[pos] = moved;
            _timerIndex[moved.Id] = pos;
            _timerHeap.RemoveAt(last);
            int up = HeapSiftUp(pos);
            if (up == pos) HeapSiftDown(pos);
        }
        else
        {
            _timerHeap.RemoveAt(last);
        }
    }

    private int HeapSiftUp(int idx)
    {
        ScheduledTimer item = _timerHeap[idx];
        while (idx > 0)
        {
            int parent = (idx - 1) >> 1;
            ScheduledTimer p = _timerHeap[parent];
            if (IsEarlier(in item, in p))
            {
                _timerHeap[idx] = p;
                _timerIndex[p.Id] = idx;
                idx = parent;
            }
            else
            {
                break;
            }
        }
        _timerHeap[idx] = item;
        _timerIndex[item.Id] = idx;
        return idx;
    }

    private void HeapSiftDown(int idx)
    {
        int count = _timerHeap.Count;
        ScheduledTimer item = _timerHeap[idx];
        while (true)
        {
            int left = (idx << 1) + 1;
            if (left >= count) break;
            int right = left + 1;
            int best = left;
            if (right < count && IsEarlier(_timerHeap[right], _timerHeap[left]))
            {
                best = right;
            }
            ScheduledTimer child = _timerHeap[best];
            if (IsEarlier(in child, in item))
            {
                _timerHeap[idx] = child;
                _timerIndex[child.Id] = idx;
                idx = best;
            }
            else
            {
                break;
            }
        }
        _timerHeap[idx] = item;
        _timerIndex[item.Id] = idx;
    }

    private static bool IsEarlier(in ScheduledTimer a, in ScheduledTimer b) =>
        a.DueAt < b.DueAt || (a.DueAt == b.DueAt && a.Id < b.Id);
}
