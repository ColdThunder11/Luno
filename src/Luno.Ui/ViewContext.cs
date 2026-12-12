namespace Luno.Ui;

internal sealed record ViewContext(Type Key, object Value, ViewContext? Parent);

public static partial class Views
{
    /// <summary>Provides a value while building this subtree, including deferred branches and rows.</summary>
    public static Element Provide<T>(T value, Func<Element> content) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(value);
        var previous = UiBuildScope.Context;
        UiBuildScope.Context = new(typeof(T), value, previous);
        try { return content(); }
        finally { UiBuildScope.Context = previous; }
    }

    /// <summary>Resolve the nearest provider during construction. Capture the result for callbacks.</summary>
    public static T Use<T>() where T : notnull
    {
        for (var entry = UiBuildScope.Context; entry != null; entry = entry.Parent)
            if (entry.Key == typeof(T)) return (T)entry.Value;
        throw new InvalidOperationException($"No provider for {typeof(T)} in the current view.");
    }
}
