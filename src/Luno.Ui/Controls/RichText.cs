// Inline multi-style rich text control (RichText + TextSpan) supporting mixed colors, weights,
// italics, font sizes, background highlights, underlines, strikethrough, and interactive links.

using System;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

/// <summary>An inline styled run rendered inside <see cref="Views.RichText(TextSpan[])"/>.</summary>
public sealed record TextSpan(
    string Text,
    Color? Color = null,
    Color? Background = null,
    FontWeight? Weight = null,
    bool Italic = false,
    float? FontSize = null,
    string? FontFamily = null,
    bool Underline = false,
    bool Strikethrough = false,
    Action? OnClick = null);

public static partial class Views
{
    /// <summary>Creates an inline styled <see cref="TextSpan"/> for use inside <see cref="RichText(TextSpan[])"/>.</summary>
    public static TextSpan Span(
        string text,
        Color? color = null,
        Color? background = null,
        FontWeight? weight = null,
        bool italic = false,
        float? fontSize = null,
        string? fontFamily = null,
        bool underline = false,
        bool strikethrough = false,
        Action? onClick = null) =>
        new(text, color, background, weight, italic, fontSize, fontFamily, underline, strikethrough, onClick);

    /// <summary>Creates a clickable accent-colored hyperlink span for <see cref="RichText(TextSpan[])"/>.</summary>
    public static TextSpan LinkSpan(string text, Action onClick) =>
        new(text, Underline: true, OnClick: onClick);

    /// <summary>Creates an inline monospace code pill span for <see cref="RichText(TextSpan[])"/>.</summary>
    public static TextSpan CodeSpan(string text) =>
        new(text, FontFamily: "monospace", Background: new Color(128, 148, 196, 46));

    /// <summary>Renders inline multi-style rich text that wraps across lines naturally.</summary>
    public static Element RichText(params TextSpan[] spans) =>
        BuildRichTextContainer(spans);

    /// <summary>Renders reactive inline multi-style rich text.</summary>
    public static Element RichText(Func<IReadOnlyList<TextSpan>> spans)
    {
        Element host = Column().Gap(4f);
        Owner? contentOwner = null;
        host.RunInScope(scope =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                IReadOnlyList<TextSpan> next = spans();
                contentOwner?.Dispose();
                contentOwner = null;
                host.ClearChildren();
                if (host.Tree is { } tree)
                {
                    Owner childOwner = tree.CreateChildOwner(scope);
                    contentOwner = childOwner;
                    UiBuildScope.Run(tree, host.Context, () => childOwner.Run(() => PopulateRichLines(host, next)));
                }
                else
                {
                    PopulateRichLines(host, next);
                }
            });
        });
        return host;
    }

    /// <summary>Renders reactive inline multi-style rich text bound to an <see cref="IReader{T}"/>.</summary>
    public static Element RichText(IReader<IReadOnlyList<TextSpan>> spans) => RichText(spans.Get);

    private static Element BuildRichTextContainer(IReadOnlyList<TextSpan> spans)
    {
        Element host = Column().Gap(4f);
        PopulateRichLines(host, spans);
        return host;
    }

    private static void PopulateRichLines(Element host, IReadOnlyList<TextSpan> spans)
    {
        Element currentLine = NewRichLine();
        bool lineHasContent = false;

        foreach (TextSpan span in spans)
        {
            if (string.IsNullOrEmpty(span.Text)) continue;
            string[] paragraphs = span.Text.Replace("\r\n", "\n").Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0)
                {
                    host.Add(currentLine);
                    currentLine = NewRichLine();
                    lineHasContent = false;
                }
                string seg = paragraphs[p];
                if (seg.Length == 0) continue;

                // Split into word/CJK-friendly inline tokens so Wrap flows naturally across lines.
                foreach (string token in SplitInlineTokens(seg))
                {
                    currentLine.Add(BuildSpanToken(span, token));
                    lineHasContent = true;
                }
            }
        }

        if (lineHasContent || host.Children.Count == 0)
        {
            host.Add(currentLine);
        }
    }

    private static Element NewRichLine() =>
        Row().Wrap().AlignItems(Align.Center).Gap(0f);

    private static Element BuildSpanToken(TextSpan span, string token)
    {
        Element el = Text(token);
        if (span.FontSize is { } fs) el.FontSize(fs);
        if (span.Weight is { } w) el.FontWeight(w);
        if (span.Italic) el.Italic();
        if (span.FontFamily is not null) el.FontFamily(span.FontFamily);
        if (span.Strikethrough) el.Strikethrough();

        bool isLink = span.OnClick is not null;
        if (span.Color is { } explicitColor)
        {
            el.Color(explicitColor);
        }
        else if (isLink)
        {
            el.ThemeStyle((e, t) => e.Color(t.Accent).Hover(h => h.TextColor = t.AccentHover));
        }

        if (span.Background is { } bg)
        {
            el.Background(bg).Padding(1f, 4f).Radius(4f);
        }

        if (isLink)
        {
            el.Cursor(Cursor.Pointer).OnClick(span.OnClick!).AccessibleRole(AccessibilityRole.Link, leaf: true);
        }

        if (span.Underline)
        {
            el.OnCustomPaint((scene, node, scale, opacity) =>
            {
                Color c = span.Color ?? (isLink ? (node.Tree?.Theme.Peek().Accent ?? new Color(96, 165, 250, 255)) : (node.Tree?.Theme.Peek().Text ?? Color.White));
                if (opacity < 0.999f) c = c.WithAlpha(opacity);
                Rect r = node.LayoutRect;
                float thickness = MathF.Max(1f, MathF.Round(scale));
                scene.Ops.Add(new Scene.Op
                {
                    Kind = Scene.OpKind.Fill,
                    Color = c,
                    Opacity = 1f,
                    Rect = new Rect(r.X * scale, MathF.Round((r.Y + r.H - 1.5f) * scale), r.W * scale, thickness),
                });
            }, volatilePaint: false);
        }

        return el;
    }

    private static IEnumerable<string> SplitInlineTokens(string text)
    {
        int i = 0;
        int n = text.Length;
        while (i < n)
        {
            int start = i;
            if (char.IsWhiteSpace(text[i]))
            {
                while (i < n && char.IsWhiteSpace(text[i])) i++;
            }
            else if (text[i] >= 0x2E80)
            {
                // CJK / fullwidth characters break individually for clean wrapping.
                i++;
            }
            else
            {
                while (i < n && !char.IsWhiteSpace(text[i]) && text[i] < 0x2E80) i++;
                // Attach single trailing space to the word token so wrapped lines don't start with leading space.
                if (i < n && text[i] == ' ') i++;
            }
            yield return text[start..i];
        }
    }
}
