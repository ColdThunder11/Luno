// Ported from MyGo (MIT), internal/scene/fold.go.

using System.Collections.Generic;

namespace Luno.Scene;

public partial class Scene
{
    /// <summary>FoldTranslations' flag. Go keeps an atomic pointer to the
    /// fold function; the port folds that indirection into this volatile
    /// flag, which behaves the same: Fold is a no-op until it is set.</summary>
    internal static volatile bool _foldEnabled;
}

/// <summary>
/// TranslationFolder folds the transforms of a scene's ops that only
/// translate (an element's Translate, which animations move) into their
/// geometry, reusing its memory from scene to scene: renderers then draw
/// them as they draw ops without transforms, the GPU's with the shaders of
/// those (gpu.Class), not the general one, and the CPU's without sampling
/// pixels on a grid. Both renderers fold, so that they keep drawing the
/// same pixels.
///
/// Renderers fold once FoldTranslations was called, which package ui does
/// where it makes translations: apps that never translate carry none of
/// the code.
/// </summary>
public class TranslationFolder
{
    internal readonly Scene _s = new();
    internal readonly List<Op> _ops = [];
    internal readonly List<Glyph> _glyphs = [];

    /// <summary>
    /// FoldTranslations makes renderers fold the ops that only translate
    /// (TranslationFolder), from the next scene they draw. Package ui calls it
    /// as it builds a view, before drawing it, each frame, and wherever it makes
    /// a translation, on any goroutine: it sets fold only the first time, and
    /// costs a load after.
    /// </summary>
    public static void FoldTranslations()
    {
        Scene._foldEnabled = true;
    }

    /// <summary>
    /// Fold returns s, or, when any of its ops only translates, a copy of it
    /// with those folded: fills and shadows, and images and glyphs moved by
    /// whole pixels, glyphs without transforms of their own (renderers round
    /// their places, a glyph's bitmap staying on whole pixels without a
    /// transform), and clips: their edges are computed where they fall, as a
    /// fill's, rather than rasterized into a mask each frame the clip moves.
    /// Effects and holes keep their transforms. The copy holds until the next
    /// Fold. Before FoldTranslations, it returns s.
    /// </summary>
    public Scene Fold(Scene s)
    {
        if (!Scene._foldEnabled)
        {
            return s;
        }
        return FoldAll(s);
    }

    Scene FoldAll(Scene s)
    {
        int first = -1;
        for (int i = 0; i < s.Ops.Count; i++)
        {
            if (Folds(s, s.Ops[i]))
            {
                first = i;
                break;
            }
        }
        if (first < 0)
        {
            return s;
        }
        _ops.Clear();
        _ops.AddRange(s.Ops);
        s.CopyTo(_s);
        _s.Ops = _ops;
        bool copied = false;
        var ops = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_ops);
        for (int i = first; i < ops.Length; i++)
        {
            ref Op op = ref ops[i];
            if (!Folds(s, op))
            {
                continue;
            }
            float x = op.Transform.X, y = op.Transform.Y;
            op.Transform = default;
            op.Rect.X += x;
            op.Rect.Y += y;
            switch (op.Kind)
            {
                case Kind.OpShadow:
                    if (!op.Cast.Empty())
                    {
                        op.Cast.X += x;
                        op.Cast.Y += y;
                    }
                    break;
                case Kind.OpGlyphs:
                    if (!copied)
                    {
                        _glyphs.Clear();
                        _glyphs.AddRange(s.Glyphs);
                        _s.Glyphs = _glyphs;
                        copied = true;
                    }
                    var glyphs = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_glyphs);
                    for (int j = op.Start; j < op.End; j++)
                    {
                        glyphs[j].X = (float)Math.Round((double)glyphs[j].X, MidpointRounding.AwayFromZero) + x;
                        glyphs[j].Y = (float)Math.Round((double)glyphs[j].Y, MidpointRounding.AwayFromZero) + y;
                    }
                    break;
            }
            if (op.Kind == Kind.OpFill || op.Kind == Kind.OpGlyphs || op.Kind == Kind.OpPushClip)
            {
                // The points of gradients, a clip's masking it among them.
                op.MoveGradient(x, y);
            }
        }
        return _s;
    }

    /// <summary>folds reports whether Fold folds op of s.</summary>
    internal static bool Folds(Scene s, in Op op)
    {
        if (!op.Transform.Translation(out float x, out float y))
        {
            return false;
        }
        bool whole = x == (float)Math.Truncate(x) && y == (float)Math.Truncate(y);
        switch (op.Kind)
        {
            case Kind.OpFill or Kind.OpShadow or Kind.OpPushClip:
                return true;
            case Kind.OpImage:
                // Images sample their texels where they fall, which the CPU's
                // renderer and the GPU's place apart between pixels.
                return whole;
            case Kind.OpGlyphs:
                if (!whole || op.Start < 0 || op.Start > op.End || op.End > s.Glyphs.Count)
                {
                    return false;
                }
                for (int i = op.Start; i < op.End; i++)
                {
                    if (s.Glyphs[i].Transform.Set)
                    {
                        return false;
                    }
                }
                return true;
        }
        return false;
    }
}

public partial struct Affine
{
    /// <summary>
    /// Translation returns how far m moves, when it only translates.
    /// </summary>
    public bool Translation(out float x, out float y)
    {
        if (!Set || A != 1 || B != 0 || C != 0 || D != 1 || G != 0 || H != 0)
        {
            x = 0;
            y = 0;
            return false;
        }
        x = X;
        y = Y;
        return true;
    }
}
