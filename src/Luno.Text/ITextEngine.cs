// Ported in spirit from MyGo (MIT), internal/text/engine.go.
// Platform text engine abstraction implemented by DirectWrite on Windows
// (and Canvas 2D on WebAssembly in M6).

using Luno.Scene;

namespace Luno.Text;

/// <summary>Platform text stack: font resolution, paragraph shaping/wrapping, and glyph rasterization.</summary>
public interface ITextEngine : IDisposable
{
    /// <summary>Resolves the primary font for <paramref name="style"/>.</summary>
    Font ResolveFont(in TextStyle style);

    /// <summary>Shapes and wraps a single paragraph (no newlines) into visual lines of at most <paramref name="maxWidth"/> DIPs (0 = no wrap).</summary>
    ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false);

    /// <summary>Rasterizes a single glyph at <paramref name="scale"/> device pixels per DIP and subpixel horizontal offset <paramref name="dx"/> in [0, 1).</summary>
    GlyphBitmap RasterizeGlyph(Font font, uint glyphId, float scale, float dx, bool subpixel);

    /// <summary>Number of horizontal subpixel bins per pixel for caching glyphs of <paramref name="font"/>.</summary>
    int SubpixelBins(Font font, float scale, bool subpixel);

    /// <summary>Snaps a baseline Y coordinate in device pixels.</summary>
    float SnapBaseline(float y);

    /// <summary>Returns renderer gamma/contrast parameters and whether ClearType subpixel antialiasing is enabled.</summary>
    (TextParams Params, bool Subpixel) GetTextParams();
}
