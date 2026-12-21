// Lightweight in-memory layout auditor for headless E2E tests.
// Detects flow sibling overlap, container/viewport overflow, unexpected text truncation/bleed,
// collapsed visible controls, and violated NoEllipsis minimum sizes without false positives.

using System;
using System.Collections.Generic;
using System.Text;
using Luno.Core;
using Luno.Platform;
using Luno.Ui;

namespace Luno.Headless;

public enum LayoutIssueSeverity : byte
{
    Warning = 0,
    Error = 1,
}

public enum LayoutIssueCode : byte
{
    SiblingOverlap = 1,
    ParentOverflow = 2,
    ViewportOverflow = 3,
    TextBleed = 4,
    ButtonTruncated = 5,
    TextTruncated = 6,
    CollapsedVisible = 7,
    MinSizeExceeded = 8,
}

public sealed record LayoutIssue(
    LayoutIssueCode Code,
    LayoutIssueSeverity Severity,
    string Path,
    string? Tag,
    string? Text,
    Rect Bounds,
    Rect? RelatedBounds,
    string Message);

public sealed class LayoutAuditOptions
{
    public bool CheckSiblingOverlap { get; set; } = true;
    public bool CheckParentOverflow { get; set; } = true;
    public bool CheckViewportOverflow { get; set; } = true;
    public bool CheckTextBleed { get; set; } = true;
    public bool CheckButtonTruncation { get; set; } = true;
    public bool CheckAllTextTruncation { get; set; } = false;
    public bool CheckCollapsedVisible { get; set; } = true;
    public bool CheckMinSize { get; set; } = true;
    public float ToleranceDip { get; set; } = 2.0f;
    public HashSet<string>? IgnoreTags { get; set; }
    public HashSet<string>? AllowTruncatedTags { get; set; }
}

public sealed class LayoutAuditReport(
    float viewportWidth,
    float viewportHeight,
    float scale,
    IReadOnlyList<LayoutIssue> issues)
{
    public float ViewportWidth { get; } = viewportWidth;
    public float ViewportHeight { get; } = viewportHeight;
    public float Scale { get; } = scale;
    public IReadOnlyList<LayoutIssue> Issues { get; } = issues;
    public bool IsClean => Issues.Count == 0;

    public string ToSummary()
    {
        if (Issues.Count == 0)
            return $"Layout OK ({ViewportWidth:0.#}x{ViewportHeight:0.#} @{Scale:0.##}x, 0 issues)";
        var sb = new StringBuilder();
        sb.AppendLine($"Layout audit found {Issues.Count} issue(s) at {ViewportWidth:0.#}x{ViewportHeight:0.#} @{Scale:0.##}x:");
        for (int i = 0; i < Issues.Count; i++)
        {
            LayoutIssue it = Issues[i];
            sb.Append("  [").Append(it.Code).Append("] ").Append(it.Path);
            if (!string.IsNullOrEmpty(it.Tag)) sb.Append(" #").Append(it.Tag);
            if (!string.IsNullOrEmpty(it.Text)) sb.Append(" \"").Append(Truncate(it.Text, 24)).Append('"');
            sb.Append($" rect=({it.Bounds.X:0.#},{it.Bounds.Y:0.#},{it.Bounds.W:0.#}x{it.Bounds.H:0.#}): ")
              .AppendLine(it.Message);
        }
        return sb.ToString();
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}

/// <summary>Analyzes a laid-out <see cref="UiTree"/> for concrete layout bugs.</summary>
public static class LayoutAuditor
{
    public static LayoutAuditReport Audit(UiTree tree, float scale = 1f, LayoutAuditOptions? options = null)
    {
        options ??= new LayoutAuditOptions();
        var issues = new List<LayoutIssue>();
        float vw = tree.ViewportWidth;
        float vh = tree.ViewportHeight;
        var viewport = new Rect(0f, 0f, vw, vh);

        if (options.CheckMinSize && vw > 0f && vh > 0f)
        {
            (float minW, float minH) = tree.ComputeMinContentSize(out bool hasNoEllipsis);
            if (hasNoEllipsis && (minW > vw + options.ToleranceDip || minH > vh + options.ToleranceDip))
            {
                issues.Add(new LayoutIssue(
                    LayoutIssueCode.MinSizeExceeded,
                    LayoutIssueSeverity.Error,
                    "root",
                    tree.Root.Tag,
                    null,
                    new Rect(0f, 0f, MathF.Min(vw, minW), MathF.Min(vh, minH)),
                    viewport,
                    $"Viewport ({vw:0.#}x{vh:0.#}) is smaller than NoEllipsis minimum content size ({minW:0.#}x{minH:0.#})."));
            }
        }

        Walk(tree.Root, "root", clippedByAncestor: false, insideScroll: false, viewport, options, issues);
        return new LayoutAuditReport(vw, vh, scale, issues);
    }

    private static void Walk(
        Element el,
        string path,
        bool clippedByAncestor,
        bool insideScroll,
        Rect viewport,
        LayoutAuditOptions opt,
        List<LayoutIssue> issues)
    {
        if (!el.IsVisible || el.IsExiting) return;
        if (el.Tag is not null && opt.IgnoreTags is not null && opt.IgnoreTags.Contains(el.Tag)) return;

        Rect r = el.LayoutRect;
        float tol = opt.ToleranceDip;

        // 1. Collapsed visible element check (only meaningful text or interactive controls)
        if (opt.CheckCollapsedVisible && !clippedByAncestor && !insideScroll)
        {
            bool meaningful = (el.Kind == ElementKind.Text && !string.IsNullOrWhiteSpace(el.TextContent)) || el.IsInteractive;
            if (meaningful && (r.W <= 0.5f || r.H <= 0.5f))
            {
                issues.Add(new LayoutIssue(
                    LayoutIssueCode.CollapsedVisible,
                    LayoutIssueSeverity.Error,
                    path,
                    el.Tag,
                    el.Kind == ElementKind.Text ? el.TextContent : null,
                    r,
                    null,
                    $"Visible {(el.IsInteractive ? "interactive control" : "text")} collapsed to {r.W:0.#}x{r.H:0.#} DIP."));
            }
        }

        // 2. Viewport overflow for unclipped elements
        if (opt.CheckViewportOverflow && !clippedByAncestor && !insideScroll && r.W > 0.5f && r.H > 0.5f)
        {
            bool meaningful = (el.Kind == ElementKind.Text && !string.IsNullOrWhiteSpace(el.TextContent)) || el.IsInteractive;
            if (meaningful && (r.X < -tol || r.Y < -tol || r.X + r.W > viewport.W + tol || r.Y + r.H > viewport.H + tol))
            {
                issues.Add(new LayoutIssue(
                    LayoutIssueCode.ViewportOverflow,
                    LayoutIssueSeverity.Error,
                    path,
                    el.Tag,
                    el.Kind == ElementKind.Text ? el.TextContent : null,
                    r,
                    viewport,
                    $"Element extends outside viewport ({viewport.W:0.#}x{viewport.H:0.#})."));
            }
        }

        // 3. Text bleed & unexpected button truncation
        if (el.Kind == ElementKind.Text && el.CachedTextLayout is { } tl && !string.IsNullOrWhiteSpace(el.TextContent))
        {
            bool allowTrunc = el.Tag is not null && opt.AllowTruncatedTags is not null && opt.AllowTruncatedTags.Contains(el.Tag);
            if (!allowTrunc && el.Parent?.Tag is { } pTag && opt.AllowTruncatedTags is not null && opt.AllowTruncatedTags.Contains(pTag))
            {
                allowTrunc = true;
            }

            if (opt.CheckTextBleed && !clippedByAncestor && !insideScroll && r.W > 0.5f && tl.Width > r.W + tol + 2f)
            {
                issues.Add(new LayoutIssue(
                    LayoutIssueCode.TextBleed,
                    LayoutIssueSeverity.Error,
                    path,
                    el.Tag,
                    el.TextContent,
                    r,
                    new Rect(r.X, r.Y, tl.Width, r.H),
                    $"Text width ({tl.Width:0.#}) overflows its layout box ({r.W:0.#}) without clipping."));
            }

            if (!allowTrunc && tl.IsTruncated)
            {
                bool insideButton = IsInsideButton(el);
                if (opt.CheckButtonTruncation && insideButton)
                {
                    issues.Add(new LayoutIssue(
                        LayoutIssueCode.ButtonTruncated,
                        LayoutIssueSeverity.Error,
                        path,
                        el.Tag ?? el.Parent?.Tag,
                        el.TextContent,
                        el.Parent?.LayoutRect ?? r,
                        r,
                        $"Button text '{el.TextContent}' was truncated with ellipsis at width {r.W:0.#} DIP."));
                }
                else if (opt.CheckAllTextTruncation)
                {
                    issues.Add(new LayoutIssue(
                        LayoutIssueCode.TextTruncated,
                        LayoutIssueSeverity.Warning,
                        path,
                        el.Tag,
                        el.TextContent,
                        r,
                        null,
                        $"Text '{el.TextContent}' was truncated with ellipsis at width {r.W:0.#} DIP."));
                }
            }
        }

        int childCount = el.Children.Count;
        if (childCount == 0) return;

        Overflow ov = el.Style.Overflow ?? Overflow.Visible;
        bool elIsScroll = ov == Overflow.Scroll;
        bool elClips = ov is Overflow.Hidden or Overflow.Scroll;

        // 4. Sibling overlap & parent overflow among flow children (skip Stack)
        if (!el.IsStack)
        {
            List<(Element Child, string ChildPath)>? flow = null;
            for (int i = 0; i < childCount; i++)
            {
                Element ch = el.Children[i];
                if (!ch.IsVisible || ch.IsExiting || ch.HitTestTransparent || ch.Style.Position == PositionMode.Absolute)
                    continue;
                if (ch.Tag is not null && opt.IgnoreTags is not null && opt.IgnoreTags.Contains(ch.Tag))
                    continue;
                Rect cr = ch.LayoutRect;
                if (cr.W <= 0.5f || cr.H <= 0.5f) continue;

                string cPath = $"{path}/{i}";

                // Parent overflow check (for non-scrolling containers with unclipped overflow)
                if (opt.CheckParentOverflow && !elIsScroll && !elClips && r.W > 0.5f && r.H > 0.5f)
                {
                    if (cr.X < r.X - tol || cr.Y < r.Y - tol || cr.X + cr.W > r.X + r.W + tol || cr.Y + cr.H > r.Y + r.H + tol)
                    {
                        issues.Add(new LayoutIssue(
                            LayoutIssueCode.ParentOverflow,
                            LayoutIssueSeverity.Error,
                            cPath,
                            ch.Tag,
                            ch.Kind == ElementKind.Text ? ch.TextContent : null,
                            cr,
                            r,
                            $"Child overflows unclipped parent '{path}' ({r.W:0.#}x{r.H:0.#})."));
                    }
                }

                if (opt.CheckSiblingOverlap)
                {
                    flow ??= new List<(Element, string)>(childCount);
                    for (int prev = 0; prev < flow.Count; prev++)
                    {
                        (Element other, string otherPath) = flow[prev];
                        Rect or = other.LayoutRect;
                        float ix = MathF.Min(cr.X + cr.W, or.X + or.W) - MathF.Max(cr.X, or.X);
                        float iy = MathF.Min(cr.Y + cr.H, or.Y + or.H) - MathF.Max(cr.Y, or.Y);
                        if (ix > tol && iy > tol)
                        {
                            issues.Add(new LayoutIssue(
                                LayoutIssueCode.SiblingOverlap,
                                LayoutIssueSeverity.Error,
                                cPath,
                                ch.Tag,
                                ch.Kind == ElementKind.Text ? ch.TextContent : null,
                                cr,
                                or,
                                $"Overlaps sibling '{otherPath}'{(other.Tag is not null ? $" (#{other.Tag})" : "")} by {ix:0.#}x{iy:0.#} DIP."));
                        }
                    }
                    flow.Add((ch, cPath));
                }
            }
        }

        bool nextClipped = clippedByAncestor || elClips;
        bool nextScroll = insideScroll || elIsScroll;
        for (int i = 0; i < childCount; i++)
        {
            Walk(el.Children[i], $"{path}/{i}", nextClipped, nextScroll, viewport, opt, issues);
        }
    }

    private static bool IsInsideButton(Element textEl)
    {
        Element? p = textEl.Parent;
        int depth = 0;
        while (p is not null && depth < 3)
        {
            if (p.A11y?.Role == AccessibilityRole.Button) return true;
            p = p.Parent;
            depth++;
        }
        return false;
    }
}
