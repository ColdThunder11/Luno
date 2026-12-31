// Built-in light and dark color palettes for Luno.Ui widgets.

using Luno.Core;

namespace Luno.Ui;

internal enum ThemeColor : byte
{
    None = 0,
    WindowBackground,
    CardBackground,
    Surface,
    SurfaceHover,
    SurfacePressed,
    Border,
    BorderSubtle,
    Text,
    TextMuted,
    Accent,
    AccentHover,
    AccentPressed,
    AccentText,
    BadgeBackground,
    BadgeText,
    Success,
    Danger,
    Shadow,
    AccentBorder,
}

public sealed record Theme
{
    public required bool IsDark { get; init; }
    public required Color WindowBackground { get; init; }
    public required Color CardBackground { get; init; }
    public required Color Surface { get; init; }
    public required Color SurfaceHover { get; init; }
    public required Color SurfacePressed { get; init; }
    public required Color Border { get; init; }
    public required Color BorderSubtle { get; init; }
    public required Color Text { get; init; }
    public required Color TextMuted { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentPressed { get; init; }
    public required Color AccentText { get; init; }
    public required Color BadgeBackground { get; init; }
    public required Color BadgeText { get; init; }
    public required Color Success { get; init; }
    public required Color Danger { get; init; }
    public required Color Shadow { get; init; }

    internal Color Resolve(ThemeColor token) => token switch
    {
        ThemeColor.WindowBackground => WindowBackground,
        ThemeColor.CardBackground => CardBackground,
        ThemeColor.Surface => Surface,
        ThemeColor.SurfaceHover => SurfaceHover,
        ThemeColor.SurfacePressed => SurfacePressed,
        ThemeColor.Border => Border,
        ThemeColor.BorderSubtle => BorderSubtle,
        ThemeColor.Text => Text,
        ThemeColor.TextMuted => TextMuted,
        ThemeColor.Accent => Accent,
        ThemeColor.AccentHover => AccentHover,
        ThemeColor.AccentPressed => AccentPressed,
        ThemeColor.AccentText => AccentText,
        ThemeColor.BadgeBackground => BadgeBackground,
        ThemeColor.BadgeText => BadgeText,
        ThemeColor.Success => Success,
        ThemeColor.Danger => Danger,
        ThemeColor.Shadow => Shadow,
        ThemeColor.AccentBorder => new Color(Accent.R, Accent.G, Accent.B, 140),
        _ => default,
    };

    public static Theme Dark { get; } = new()
    {
        IsDark = true,
        WindowBackground = new Color(18, 22, 32, 255),
        CardBackground = new Color(26, 32, 46, 255),
        Surface = new Color(38, 46, 64, 255),
        SurfaceHover = new Color(50, 60, 82, 255),
        SurfacePressed = new Color(32, 39, 54, 255),
        Border = new Color(255, 255, 255, 42),
        BorderSubtle = new Color(255, 255, 255, 22),
        Text = new Color(242, 246, 255, 255),
        TextMuted = new Color(156, 170, 196, 255),
        Accent = new Color(78, 140, 255, 255),
        AccentHover = new Color(102, 158, 255, 255),
        AccentPressed = new Color(58, 118, 232, 255),
        AccentText = new Color(255, 255, 255, 255),
        BadgeBackground = new Color(78, 140, 255, 42),
        BadgeText = new Color(148, 194, 255, 255),
        Success = new Color(76, 206, 146, 255),
        Danger = new Color(240, 96, 108, 255),
        Shadow = new Color(0, 0, 0, 128),
    };

    public static Theme Light { get; } = new()
    {
        IsDark = false,
        WindowBackground = new Color(242, 245, 250, 255),
        CardBackground = new Color(255, 255, 255, 255),
        Surface = new Color(244, 246, 251, 255),
        SurfaceHover = new Color(232, 237, 246, 255),
        SurfacePressed = new Color(220, 227, 240, 255),
        Border = new Color(20, 32, 56, 38),
        BorderSubtle = new Color(20, 32, 56, 18),
        Text = new Color(22, 28, 42, 255),
        TextMuted = new Color(96, 110, 136, 255),
        Accent = new Color(36, 108, 240, 255),
        AccentHover = new Color(54, 124, 250, 255),
        AccentPressed = new Color(26, 88, 212, 255),
        AccentText = new Color(255, 255, 255, 255),
        BadgeBackground = new Color(36, 108, 240, 26),
        BadgeText = new Color(28, 92, 214, 255),
        Success = new Color(28, 158, 98, 255),
        Danger = new Color(216, 62, 78, 255),
        Shadow = new Color(18, 28, 48, 36),
    };
}
