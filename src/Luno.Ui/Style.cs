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
/// (hover, pressed, disabled) to override only specific visual fields. Cold property groups
/// (typography, effects/transforms, positioning/bounds) are lazily allocated on first write,
/// and semantic theme colors can be stored as compact <see cref="ThemeColor"/> tokens resolved
/// on demand against the active <see cref="UiTree.Theme"/> without per-element reactive effects.
/// </summary>
public sealed class Style
{
    private sealed class BoundsData
    {
        public Align? AlignSelf;
        public Edges? Margin;
        public float? MinWidth;
        public float? MaxWidth;
        public float? MinHeight;
        public float? MaxHeight;
        public bool? FlexWrap;
        public PositionMode? Position;
        public float? Left;
        public float? Top;
        public float? Right;
        public float? Bottom;
        public int? ZIndex;

        public BoundsData Clone() => new()
        {
            AlignSelf = AlignSelf,
            Margin = Margin,
            MinWidth = MinWidth,
            MaxWidth = MaxWidth,
            MinHeight = MinHeight,
            MaxHeight = MaxHeight,
            FlexWrap = FlexWrap,
            Position = Position,
            Left = Left,
            Top = Top,
            Right = Right,
            Bottom = Bottom,
            ZIndex = ZIndex,
        };
    }

    private sealed class EffectsData
    {
        public ImageFit? ImageFit;
        public GradientFill? Gradient;
        public BoxShadow? Shadow;
        public ThemeColor ShadowColorToken;
        public float? BackdropBlur;
        public Cursor? Cursor;
        public float? TranslateX;
        public float? TranslateY;
        public float? Scale;
        public StyleTransition? Transition;

        public EffectsData Clone() => new()
        {
            ImageFit = ImageFit,
            Gradient = Gradient,
            Shadow = Shadow,
            ShadowColorToken = ShadowColorToken,
            BackdropBlur = BackdropBlur,
            Cursor = Cursor,
            TranslateX = TranslateX,
            TranslateY = TranslateY,
            Scale = Scale,
            Transition = Transition,
        };
    }

    private sealed class TextData
    {
        public string? FontFamily;
        public float? FontSize;
        public FontWeight? FontWeight;
        public bool? Italic;
        public float? LineHeight;
        public Color? TextColor;
        public ThemeColor TextColorToken;
        public TextAlign? TextAlign;
        public int? MaxLines;
        public bool? Ellipsis;
        public bool? NoEllipsis;
        public bool? Strikethrough;
        public bool? NoWrap;

        public TextData Clone() => new()
        {
            FontFamily = FontFamily,
            FontSize = FontSize,
            FontWeight = FontWeight,
            Italic = Italic,
            LineHeight = LineHeight,
            TextColor = TextColor,
            TextColorToken = TextColorToken,
            TextAlign = TextAlign,
            MaxLines = MaxLines,
            Ellipsis = Ellipsis,
            NoEllipsis = NoEllipsis,
            Strikethrough = Strikethrough,
            NoWrap = NoWrap,
        };
    }

    internal Element? Owner;

    private Color? _background;
    private ThemeColor _bgToken;
    private Color? _borderColor;
    private ThemeColor _borderColorToken;

    private BoundsData? _bounds;
    private EffectsData? _effects;
    private TextData? _text;

    private BoundsData EnsureBounds() => _bounds ??= new BoundsData();
    private EffectsData EnsureEffects() => _effects ??= new EffectsData();
    private TextData EnsureText() => _text ??= new TextData();

    private Theme ActiveTheme => Owner?.Tree?.Theme.Peek() ?? Theme.Dark;

    // Hot layout fields
    public Direction? Direction { get; set; }
    public Align? AlignItems { get; set; }
    public Justify? JustifyContent { get; set; }
    public float? Gap { get; set; }
    public Edges? Padding { get; set; }
    public float? Width { get; set; }
    public float? Height { get; set; }
    public float? FlexGrow { get; set; }
    public float? FlexShrink { get; set; }
    public Overflow? Overflow { get; set; }
    public bool? Visible { get; set; }

    // Cold layout / positioning fields
    public Align? AlignSelf
    {
        get => _bounds?.AlignSelf;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().AlignSelf = value; }
    }
    public Edges? Margin
    {
        get => _bounds?.Margin;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Margin = value; }
    }
    public float? MinWidth
    {
        get => _bounds?.MinWidth;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().MinWidth = value; }
    }
    public float? MaxWidth
    {
        get => _bounds?.MaxWidth;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().MaxWidth = value; }
    }
    public float? MinHeight
    {
        get => _bounds?.MinHeight;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().MinHeight = value; }
    }
    public float? MaxHeight
    {
        get => _bounds?.MaxHeight;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().MaxHeight = value; }
    }
    public bool? FlexWrap
    {
        get => _bounds?.FlexWrap;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().FlexWrap = value; }
    }
    public PositionMode? Position
    {
        get => _bounds?.Position;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Position = value; }
    }
    public float? Left
    {
        get => _bounds?.Left;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Left = value; }
    }
    public float? Top
    {
        get => _bounds?.Top;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Top = value; }
    }
    public float? Right
    {
        get => _bounds?.Right;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Right = value; }
    }
    public float? Bottom
    {
        get => _bounds?.Bottom;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().Bottom = value; }
    }
    public int? ZIndex
    {
        get => _bounds?.ZIndex;
        set { if (value.HasValue || _bounds is not null) EnsureBounds().ZIndex = value; }
    }

    // Hot visual fields
    public Color? Background
    {
        get => _bgToken != ThemeColor.None ? ActiveTheme.Resolve(_bgToken) : _background;
        set { _bgToken = ThemeColor.None; _background = value; }
    }
    public float? BorderWidth { get; set; }
    public Color? BorderColor
    {
        get => _borderColorToken != ThemeColor.None ? ActiveTheme.Resolve(_borderColorToken) : _borderColor;
        set { _borderColorToken = ThemeColor.None; _borderColor = value; }
    }
    public CornerRadius? Radius { get; set; }
    public float? Opacity { get; set; }

    // Cold visual / effects / transform fields
    public ImageFit? ImageFit
    {
        get => _effects?.ImageFit;
        set { if (value.HasValue || _effects is not null) EnsureEffects().ImageFit = value; }
    }
    public GradientFill? Gradient
    {
        get => _effects?.Gradient;
        set { if (value.HasValue || _effects is not null) EnsureEffects().Gradient = value; }
    }
    public BoxShadow? Shadow
    {
        get
        {
            if (_effects is not { Shadow: { } s }) return null;
            return _effects.ShadowColorToken != ThemeColor.None
                ? s with { Color = ActiveTheme.Resolve(_effects.ShadowColorToken) }
                : s;
        }
        set
        {
            if (value.HasValue || _effects is not null)
            {
                EffectsData fx = EnsureEffects();
                fx.ShadowColorToken = ThemeColor.None;
                fx.Shadow = value;
            }
        }
    }
    public float? BackdropBlur
    {
        get => _effects?.BackdropBlur;
        set { if (value.HasValue || _effects is not null) EnsureEffects().BackdropBlur = value; }
    }
    public Cursor? Cursor
    {
        get => _effects?.Cursor;
        set { if (value.HasValue || _effects is not null) EnsureEffects().Cursor = value; }
    }
    public float? TranslateX
    {
        get => _effects?.TranslateX;
        set { if (value.HasValue || _effects is not null) EnsureEffects().TranslateX = value; }
    }
    public float? TranslateY
    {
        get => _effects?.TranslateY;
        set { if (value.HasValue || _effects is not null) EnsureEffects().TranslateY = value; }
    }
    public float? Scale
    {
        get => _effects?.Scale;
        set { if (value.HasValue || _effects is not null) EnsureEffects().Scale = value; }
    }
    public StyleTransition? Transition
    {
        get => _effects?.Transition;
        set { if (value.HasValue || _effects is not null) EnsureEffects().Transition = value; }
    }

    // Typography (inherited down the element tree when unset; lazy for non-text containers)
    public string? FontFamily
    {
        get => _text?.FontFamily;
        set { if (value is not null || _text is not null) EnsureText().FontFamily = value; }
    }
    public float? FontSize
    {
        get => _text?.FontSize;
        set { if (value.HasValue || _text is not null) EnsureText().FontSize = value; }
    }
    public FontWeight? FontWeight
    {
        get => _text?.FontWeight;
        set { if (value.HasValue || _text is not null) EnsureText().FontWeight = value; }
    }
    public bool? Italic
    {
        get => _text?.Italic;
        set { if (value.HasValue || _text is not null) EnsureText().Italic = value; }
    }
    public float? LineHeight
    {
        get => _text?.LineHeight;
        set { if (value.HasValue || _text is not null) EnsureText().LineHeight = value; }
    }
    public Color? TextColor
    {
        get
        {
            if (_text is null) return null;
            return _text.TextColorToken != ThemeColor.None
                ? ActiveTheme.Resolve(_text.TextColorToken)
                : _text.TextColor;
        }
        set
        {
            if (value.HasValue || _text is not null)
            {
                TextData td = EnsureText();
                td.TextColorToken = ThemeColor.None;
                td.TextColor = value;
            }
        }
    }
    public TextAlign? TextAlign
    {
        get => _text?.TextAlign;
        set { if (value.HasValue || _text is not null) EnsureText().TextAlign = value; }
    }
    public int? MaxLines
    {
        get => _text?.MaxLines;
        set { if (value.HasValue || _text is not null) EnsureText().MaxLines = value; }
    }
    public bool? Ellipsis
    {
        get => _text?.Ellipsis;
        set { if (value.HasValue || _text is not null) EnsureText().Ellipsis = value; }
    }
    /// <summary>Forbids ellipsis truncation / flex shrinking on this control and contributes its full intrinsic size to window minimum size enforcement.</summary>
    public bool? NoEllipsis
    {
        get => _text?.NoEllipsis;
        set { if (value.HasValue || _text is not null) EnsureText().NoEllipsis = value; }
    }
    public bool? Strikethrough
    {
        get => _text?.Strikethrough;
        set { if (value.HasValue || _text is not null) EnsureText().Strikethrough = value; }
    }
    public bool? NoWrap
    {
        get => _text?.NoWrap;
        set { if (value.HasValue || _text is not null) EnsureText().NoWrap = value; }
    }

    // Internal theme-token setters and exact-equality checks (avoiding false equality when switching token <-> explicit)
    internal bool HasExplicitBackground(Color color) => _bgToken == ThemeColor.None && _background == color;
    internal bool HasExplicitBorderColor(Color color) => _borderColorToken == ThemeColor.None && _borderColor == color;
    internal bool HasExplicitTextColor(Color color) => _text is { TextColorToken: ThemeColor.None } && _text.TextColor == color;
    internal bool HasExplicitShadow(in BoxShadow shadow) => _effects is { ShadowColorToken: ThemeColor.None } && _effects.Shadow == shadow;

    internal bool SetBackgroundToken(ThemeColor token)
    {
        if (_bgToken == token && _effects?.Gradient is null) return false;
        _bgToken = token;
        _background = null;
        if (_effects is not null) _effects.Gradient = null;
        return true;
    }

    internal bool SetBorderColorToken(ThemeColor token)
    {
        if (_borderColorToken == token) return false;
        _borderColorToken = token;
        _borderColor = null;
        return true;
    }

    internal bool SetTextColorToken(ThemeColor token)
    {
        if (_text is not null && _text.TextColorToken == token) return false;
        TextData td = EnsureText();
        td.TextColorToken = token;
        td.TextColor = null;
        return true;
    }

    internal bool SetShadowToken(float offsetX, float offsetY, float blur, ThemeColor token, float spread = 0f, bool inset = false)
    {
        var shadow = new BoxShadow(offsetX, offsetY, blur, spread, default, inset);
        if (_effects is not null && _effects.ShadowColorToken == token && _effects.Shadow == shadow) return false;
        EffectsData fx = EnsureEffects();
        fx.Shadow = shadow;
        fx.ShadowColorToken = token;
        return true;
    }

    public Style Clone() => new()
    {
        Owner = Owner,
        Direction = Direction,
        AlignItems = AlignItems,
        JustifyContent = JustifyContent,
        Gap = Gap,
        Padding = Padding,
        Width = Width,
        Height = Height,
        FlexGrow = FlexGrow,
        FlexShrink = FlexShrink,
        Overflow = Overflow,
        Visible = Visible,
        _background = _background,
        _bgToken = _bgToken,
        BorderWidth = BorderWidth,
        _borderColor = _borderColor,
        _borderColorToken = _borderColorToken,
        Radius = Radius,
        Opacity = Opacity,
        _bounds = _bounds?.Clone(),
        _effects = _effects?.Clone(),
        _text = _text?.Clone(),
    };

    /// <summary>Applies non-null properties from <paramref name="overlay"/> onto this style.</summary>
    public void MergeFrom(Style? overlay)
    {
        if (overlay is null) return;
        Owner ??= overlay.Owner;
        if (overlay.Direction is { } dir) Direction = dir;
        if (overlay.AlignItems is { } ai) AlignItems = ai;
        if (overlay.JustifyContent is { } jc) JustifyContent = jc;
        if (overlay.Gap is { } gap) Gap = gap;
        if (overlay.Padding is { } pad) Padding = pad;
        if (overlay.Width is { } w) Width = w;
        if (overlay.Height is { } h) Height = h;
        if (overlay.FlexGrow is { } fg) FlexGrow = fg;
        if (overlay.FlexShrink is { } fs) FlexShrink = fs;
        if (overlay.Overflow is { } ov) Overflow = ov;
        if (overlay.Visible is { } vis) Visible = vis;

        if (overlay._bgToken != ThemeColor.None)
        {
            _bgToken = overlay._bgToken;
            _background = null;
        }
        else if (overlay._background is { } bg)
        {
            _bgToken = ThemeColor.None;
            _background = bg;
        }

        if (overlay.BorderWidth is { } bw) BorderWidth = bw;
        if (overlay._borderColorToken != ThemeColor.None)
        {
            _borderColorToken = overlay._borderColorToken;
            _borderColor = null;
        }
        else if (overlay._borderColor is { } bc)
        {
            _borderColorToken = ThemeColor.None;
            _borderColor = bc;
        }

        if (overlay.Radius is { } rad) Radius = rad;
        if (overlay.Opacity is { } op) Opacity = op;

        if (overlay._bounds is { } b)
        {
            if (b.AlignSelf is { } als) AlignSelf = als;
            if (b.Margin is { } mar) Margin = mar;
            if (b.MinWidth is { } minW) MinWidth = minW;
            if (b.MaxWidth is { } maxW) MaxWidth = maxW;
            if (b.MinHeight is { } minH) MinHeight = minH;
            if (b.MaxHeight is { } maxH) MaxHeight = maxH;
            if (b.FlexWrap is { } fwWrap) FlexWrap = fwWrap;
            if (b.Position is { } pos) Position = pos;
            if (b.Left is { } left) Left = left;
            if (b.Top is { } top) Top = top;
            if (b.Right is { } right) Right = right;
            if (b.Bottom is { } bottom) Bottom = bottom;
            if (b.ZIndex is { } zi) ZIndex = zi;
        }

        if (overlay._effects is { } fx)
        {
            if (fx.ImageFit is { } fit) ImageFit = fit;
            if (fx.Gradient is { } grad) Gradient = grad;
            if (fx.Shadow is { } sh)
            {
                EffectsData dst = EnsureEffects();
                dst.Shadow = sh;
                dst.ShadowColorToken = fx.ShadowColorToken;
            }
            if (fx.BackdropBlur is { } bb) BackdropBlur = bb;
            if (fx.Cursor is { } cur) Cursor = cur;
            if (fx.TranslateX is { } tx) TranslateX = tx;
            if (fx.TranslateY is { } ty) TranslateY = ty;
            if (fx.Scale is { } sc) Scale = sc;
            if (fx.Transition is { } tr) Transition = tr;
        }

        if (overlay._text is { } td)
        {
            if (td.FontFamily is not null) FontFamily = td.FontFamily;
            if (td.FontSize is { } fz) FontSize = fz;
            if (td.FontWeight is { } fw) FontWeight = fw;
            if (td.Italic is { } it) Italic = it;
            if (td.LineHeight is { } lh) LineHeight = lh;
            if (td.TextColorToken != ThemeColor.None)
            {
                TextData dst = EnsureText();
                dst.TextColorToken = td.TextColorToken;
                dst.TextColor = null;
            }
            else if (td.TextColor is { } tc)
            {
                TextColor = tc;
            }
            if (td.TextAlign is { } ta) TextAlign = ta;
            if (td.MaxLines is { } ml) MaxLines = ml;
            if (td.Ellipsis is { } el) Ellipsis = el;
            if (td.NoEllipsis is { } ne) NoEllipsis = ne;
            if (td.Strikethrough is { } strike) Strikethrough = strike;
            if (td.NoWrap is { } nw) NoWrap = nw;
        }
    }
}
