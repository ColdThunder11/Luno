namespace Luno.Ui;

public static partial class Views
{
    public static Element Center(params ReadOnlySpan<Element?> children) => Column(children).Center();
    public static Element Wrap(params ReadOnlySpan<Element?> children) => Row(children).Wrap();

    /// <summary>Layers children in source order. Unpositioned children fill the available space.</summary>
    public static Element Stack(params ReadOnlySpan<Element?> children) =>
        new Element { IsStack = true }.AddRange(children);

    /// <summary>Equal-width columns with rows sized to the tallest item in each row.</summary>
    public static Element Grid(int columns, params ReadOnlySpan<Element?> children)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        return new Element { GridColumns = columns }.AddRange(children);
    }

    public static Element EmptyState(string message) => Center(Label(message).Muted()).Padding(16);
    public static Element IconButton(string glyph, Action onClick) => Button(glyph, onClick).Padding(6).Center();
}
