// Lightweight component base class for organizing Luno UI into clean, cohesive components.
// Components build their retained Element subtree once and bind fine-grained signals directly.

using System;
using System.Collections.Generic;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Base class for modular UI components that construct a retained <see cref="Element"/> subtree once.</summary>
public abstract class Component
{
    /// <summary>Constructs the retained <see cref="Element"/> tree for this component.</summary>
    public abstract Element Build();

    /// <summary>Allows passing a <see cref="Component"/> directly wherever an <see cref="Element"/> is expected.</summary>
    public static implicit operator Element(Component component) => component.Build();

    /// <summary>Shorthand for creating a reactive <see cref="Signal{T}"/>.</summary>
    protected static Signal<T> State<T>(T initial) => Reactive.Reactive.NewSignal(initial);

    /// <summary>Shorthand for creating a derived <see cref="Memo{T}"/>.</summary>
    protected static Memo<T> Computed<T>(Func<T> compute) => Reactive.Reactive.NewMemo(compute);

    /// <summary>Watches <paramref name="source"/> and runs <paramref name="onChange"/> whenever its value changes (auto-disposed with the component scope).</summary>
    protected static Watch<T> Watch<T>(IReader<T> source, Action<T, T> onChange, bool immediate = false) =>
        Views.Watch(source, onChange, immediate);

    /// <summary>Watches <paramref name="source"/> and runs <paramref name="onChange"/> whenever its value changes (auto-disposed with the component scope).</summary>
    protected static Watch<T> Watch<T>(Func<T> source, Action<T, T> onChange, bool immediate = false) =>
        Views.Watch(source, onChange, immediate);

    /// <summary>Registers a cleanup callback that runs automatically when this component unmounts.</summary>
    protected static void OnCleanup(Action dispose) => Reactive.Reactive.OnCleanup(dispose);
}
