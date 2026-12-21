// Idiomatic C# style primitives for Luno.Ui (layout, visuals, typography, and state overlays).

using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Text;

namespace Luno.Ui;

public enum Direction : byte
{
    Column = 0,
    Row = 1,
}

public enum Align : byte
{
    Start = 0,
    Center = 1,
    End = 2,
    Stretch = 3,
}

public enum Justify : byte
{
    Start = 0,
    Center = 1,
    End = 2,
    SpaceBetween = 3,
    SpaceAround = 4,
    SpaceEvenly = 5,
}

public enum Overflow : byte
{
    Visible = 0,
    Hidden = 1,
    Scroll = 2,
}

public enum PositionMode : byte
{
    Relative = 0,
    Absolute = 1,
}

public readonly record struct Edges(float Top, float Right, float Bottom, float Left)
{
    public static readonly Edges Zero = new(0f, 0f, 0f, 0f);

    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;

    public static Edges All(float value) => new(value, value, value, value);
    public static Edges Symmetric(float vertical, float horizontal) => new(vertical, horizontal, vertical, horizontal);
    public static Edges Only(float top = 0f, float right = 0f, float bottom = 0f, float left = 0f) => new(top, right, bottom, left);
}

public readonly record struct CornerRadius(float TopLeft, float TopRight, float BottomRight, float BottomLeft, bool Continuous = true)
{
    public static readonly CornerRadius Zero = new(0f, 0f, 0f, 0f, false);

    public static CornerRadius All(float radius, bool continuous = true) =>
        new(radius, radius, radius, radius, continuous);

    public Vector4 ToVector4(float scale) =>
        new(TopLeft * scale, TopRight * scale, BottomRight * scale, BottomLeft * scale);
}

public readonly record struct BoxShadow(
    float OffsetX,
    float OffsetY,
    float Blur,
    float Spread,
    Color Color,
    bool Inset = false);

public readonly record struct GradientFill(
    Color Start,
    Color End,
    float AngleDegrees = 135f,
    bool Oklab = true);

/// <summary>
/// Style bag for an <see cref="Element"/>. Nullable properties allow state overlays
/// (hover, pressed, disabled) to override only specific visual fields.
/// </summary>
public sealed class Style
{
    // Layout
    public Direction? Direction { get; set; }
    public Align? AlignItems { get; set; }
    public Align? AlignSelf { get; set; }
    public Justify? JustifyContent { get; set; }
    public float? Gap { get; set; }
    public Edges? Padding { get; set; }
    public Edges? Margin { get; set; }
    public float? Width { get; set; }
    public float? Height { get; set; }
    public float? MinWidth { get; set; }
    public float? MaxWidth { get; set; }
    public float? MinHeight { get; set; }
    public float? MaxHeight { get; set; }
    public float? FlexGrow { get; set; }
    public float? FlexShrink { get; set; }
    public bool? FlexWrap { get; set; }
    public PositionMode? Position { get; set; }
    public float? Left { get; set; }
    public float? Top { get; set; }
    public float? Right { get; set; }
    public float? Bottom { get; set; }
    public int? ZIndex { get; set; }
    public Overflow? Overflow { get; set; }
    public bool? Visible { get; set; }

    // Visual
    public ImageFit? ImageFit { get; set; }
    public Color? Background { get; set; }
    public GradientFill? Gradient { get; set; }
    public float? BorderWidth { get; set; }
    public Color? BorderColor { get; set; }
    public CornerRadius? Radius { get; set; }
    public BoxShadow? Shadow { get; set; }
    public float? BackdropBlur { get; set; }
    public float? Opacity { get; set; }
    public Cursor? Cursor { get; set; }
    public float? TranslateX { get; set; }
    public float? TranslateY { get; set; }
    public float? Scale { get; set; }
    public StyleTransition? Transition { get; set; }

    // Typography (inherited down the element tree when unset)
    public string? FontFamily { get; set; }
    public float? FontSize { get; set; }
    public FontWeight? FontWeight { get; set; }
    public bool? Italic { get; set; }
    public float? LineHeight { get; set; }
    public Color? TextColor { get; set; }
    public TextAlign? TextAlign { get; set; }
    public int? MaxLines { get; set; }
    public bool? Ellipsis { get; set; }
    /// <summary>Forbids ellipsis truncation / flex shrinking on this control and contributes its full intrinsic size to window minimum size enforcement.</summary>
    public bool? NoEllipsis { get; set; }
    public bool? Strikethrough { get; set; }
    public bool? NoWrap { get; set; }

    public Style Clone() => new()
    {
        Direction = Direction,
        AlignItems = AlignItems,
        AlignSelf = AlignSelf,
        JustifyContent = JustifyContent,
        Gap = Gap,
        Padding = Padding,
        Margin = Margin,
        Width = Width,
        Height = Height,
        MinWidth = MinWidth,
        MaxWidth = MaxWidth,
        MinHeight = MinHeight,
        MaxHeight = MaxHeight,
        FlexGrow = FlexGrow,
        FlexShrink = FlexShrink,
        FlexWrap = FlexWrap,
        Position = Position,
        Left = Left,
        Top = Top,
        Right = Right,
        Bottom = Bottom,
        ZIndex = ZIndex,
        Overflow = Overflow,
        Visible = Visible,
        ImageFit = ImageFit,
        Background = Background,
        Gradient = Gradient,
        BorderWidth = BorderWidth,
        BorderColor = BorderColor,
        Radius = Radius,
        Shadow = Shadow,
        BackdropBlur = BackdropBlur,
        Opacity = Opacity,
        Cursor = Cursor,
        TranslateX = TranslateX,
        TranslateY = TranslateY,
        Scale = Scale,
        Transition = Transition,
        FontFamily = FontFamily,
        FontSize = FontSize,
        FontWeight = FontWeight,
        Italic = Italic,
        LineHeight = LineHeight,
        TextColor = TextColor,
        TextAlign = TextAlign,
        MaxLines = MaxLines,
        Ellipsis = Ellipsis,
        NoEllipsis = NoEllipsis,
        Strikethrough = Strikethrough,
        NoWrap = NoWrap,
    };

    /// <summary>Applies non-null properties from <paramref name="overlay"/> onto this style.</summary>
    public void MergeFrom(Style? overlay)
    {
        if (overlay is null) return;
        if (overlay.Direction is { } dir) Direction = dir;
        if (overlay.AlignItems is { } ai) AlignItems = ai;
        if (overlay.AlignSelf is { } als) AlignSelf = als;
        if (overlay.JustifyContent is { } jc) JustifyContent = jc;
        if (overlay.Gap is { } gap) Gap = gap;
        if (overlay.Padding is { } pad) Padding = pad;
        if (overlay.Margin is { } mar) Margin = mar;
        if (overlay.Width is { } w) Width = w;
        if (overlay.Height is { } h) Height = h;
        if (overlay.MinWidth is { } minW) MinWidth = minW;
        if (overlay.MaxWidth is { } maxW) MaxWidth = maxW;
        if (overlay.MinHeight is { } minH) MinHeight = minH;
        if (overlay.MaxHeight is { } maxH) MaxHeight = maxH;
        if (overlay.FlexGrow is { } fg) FlexGrow = fg;
        if (overlay.FlexShrink is { } fs) FlexShrink = fs;
        if (overlay.FlexWrap is { } fwWrap) FlexWrap = fwWrap;
        if (overlay.Position is { } pos) Position = pos;
        if (overlay.Left is { } left) Left = left;
        if (overlay.Top is { } top) Top = top;
        if (overlay.Right is { } right) Right = right;
        if (overlay.Bottom is { } bottom) Bottom = bottom;
        if (overlay.ZIndex is { } zi) ZIndex = zi;
        if (overlay.Overflow is { } ov) Overflow = ov;
        if (overlay.Visible is { } vis) Visible = vis;
        if (overlay.ImageFit is { } fit) ImageFit = fit;
        if (overlay.Background is { } bg) Background = bg;
        if (overlay.Gradient is { } grad) Gradient = grad;
        if (overlay.BorderWidth is { } bw) BorderWidth = bw;
        if (overlay.BorderColor is { } bc) BorderColor = bc;
        if (overlay.Radius is { } rad) Radius = rad;
        if (overlay.Shadow is { } sh) Shadow = sh;
        if (overlay.BackdropBlur is { } bb) BackdropBlur = bb;
        if (overlay.Opacity is { } op) Opacity = op;
        if (overlay.Cursor is { } cur) Cursor = cur;
        if (overlay.TranslateX is { } tx) TranslateX = tx;
        if (overlay.TranslateY is { } ty) TranslateY = ty;
        if (overlay.Scale is { } sc) Scale = sc;
        if (overlay.Transition is { } tr) Transition = tr;
        if (overlay.FontFamily is not null) FontFamily = overlay.FontFamily;
        if (overlay.FontSize is { } fz) FontSize = fz;
        if (overlay.FontWeight is { } fw) FontWeight = fw;
        if (overlay.Italic is { } it) Italic = it;
        if (overlay.LineHeight is { } lh) LineHeight = lh;
        if (overlay.TextColor is { } tc) TextColor = tc;
        if (overlay.TextAlign is { } ta) TextAlign = ta;
        if (overlay.MaxLines is { } ml) MaxLines = ml;
        if (overlay.Ellipsis is { } el) Ellipsis = el;
        if (overlay.NoEllipsis is { } ne) NoEllipsis = ne;
        if (overlay.Strikethrough is { } strike) Strikethrough = strike;
        if (overlay.NoWrap is { } nw) NoWrap = nw;
    }
}
