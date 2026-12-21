// Options and exception types for headless E2E testing with LunoUI.Testing.

using System;
using Luno.Ui;

namespace Luno.Headless;

/// <summary>Selects which text shaping and rasterization engine is used in headless tests.</summary>
public enum HeadlessTextMode : byte
{
    /// <summary>
    /// Deterministic cross-platform monospace stub engine (<see cref="Luno.Text.StubTextEngine"/>).
    /// Produces byte-identical layouts and PNG snapshots across Windows, Linux, and macOS CI hosts.
    /// </summary>
    Deterministic = 0,

    /// <summary>
    /// Uses the current OS native text engine (DirectWrite on Windows, CoreText on macOS,
    /// FreeType + HarfBuzz + Fontconfig on Linux — completely independent of X11/DISPLAY),
    /// falling back to <see cref="Deterministic"/> if native font libraries are unavailable.
    /// </summary>
    Native = 1,
}

/// <summary>Configuration for launching a headless <see cref="LunoTestApp"/>.</summary>
public sealed record HeadlessOptions(
    int Width = 960,
    int Height = 640,
    float Scale = 1f,
    Theme? InitialTheme = null,
    HeadlessTextMode TextMode = HeadlessTextMode.Deterministic,
    bool? AutoMinSize = null,
    string Title = "Luno Headless");

/// <summary>Exception thrown when a headless E2E assertion fails (test-framework agnostic).</summary>
public sealed class HeadlessAssertionException(string message) : Exception(message);
