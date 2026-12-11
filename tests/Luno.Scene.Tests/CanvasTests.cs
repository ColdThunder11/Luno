// Ported from MyGo (MIT), internal/scene/canvas_test.go.

using System.Collections.Generic;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class CanvasTests
{
    /// <summary>
    /// TestSceneReset checks that a scene emptied for another frame keeps its
    /// storage and takes the new frame.
    /// </summary>
    public static void TestSceneReset()
    {
        Image img = NewImageRGBA(2, 2, new byte[16]);
        var s = new Scene
        {
            Width = 10, Height = 10, Clear = new Color { R = 255 }, Drawn = IntPoint.Pt(5, 5),
        };
        s.Ops.Add(new Op { Kind = OpKind.Fill });
        s.Glyphs.Add(new Glyph());
        s.Stops.Add(new Stop());
        s.Effects.Add(new EffectOp());
        s.Wide.Add(default);
        s.Words.Add(1);
        s.Canvases.Add(img);
        s.Reset(20, 30, new Color { B = 255 });
        Assert.True(s.Width == 20 && s.Height == 30 && s.Clear == new Color { B = 255 } && s.Drawn == default,
            $"Reset kept the old frame: {s.Width}, {s.Height}, {s.Clear}, {s.Drawn}");
        Assert.True(s.Ops.Count == 0 && s.Glyphs.Count == 0 && s.Stops.Count == 0 && s.Effects.Count == 0 &&
            s.Wide.Count == 0 && s.Words.Count == 0 && s.Canvases.Count == 0,
            "Reset kept the old frame's drawing");
    }

    /// <summary>
    /// TestNewImages checks how images are made, told apart, and how their
    /// pixels come and go.
    /// </summary>
    public static void TestNewImages()
    {
        // A canvas draws from a scene of its own.
        Image c = NewCanvas(8, 6);
        Assert.True(c.W == 8 && c.H == 6 && c.Version() == 1 && c.ID() != 0 &&
            c.Scene != null && c.Scene.Width == 8 && c.Scene.Height == 6, "NewCanvas");

        // An RGBA picture with tight rows keeps its pixels.
        Rgba rgba = Rgba.New(IntRect.Rect(0, 0, 4, 3));
        Image m = NewImage(rgba);
        Assert.True(m.W == 4 && m.H == 3 && ReferenceEquals(m.Pix, rgba.Pix) && m.Version() == 1,
            "NewImage of RGBA");
        // With its rows padded, they are made over.
        var padded = new Rgba { Pix = new byte[8 * 4], Stride = 8, Rect = IntRect.Rect(0, 0, 5, 2) };
        m = NewImage(padded);
        Assert.True(m.W == 5 && m.H == 2 && m.Pix!.Length == 5 * 4 * 2 && !ReferenceEquals(m.Pix, padded.Pix),
            "NewImage of padded RGBA");
        // Two images have two identities, for the texture caches.
        Assert.True(m.ID() != c.ID(), "two images with one identity");

        // Pixels come back when an owner dropped them, once; Uploaded runs the
        // owner's drop again.
        int restores = 0, drops = 0;
        m = NewImageRGBA(2, 2, null);
        m.Restore = () => { restores++; return new byte[16]; };
        m.Dropped = () => drops++;
        byte[]? pix = m.Pixels();
        Assert.True(pix != null && pix.Length == 16 && restores == 1,
            $"Pixels of a dropped image = {(pix?.Length ?? 0)} bytes, restored {restores} times");
        m.Pixels();
        Assert.Equal(1, restores, "Pixels restored for the same pixels");
        m.Uploaded();
        Assert.Equal(1, drops, "Uploaded did not run the owner's drop");
        // An image with no pixels and no restore has none to give.
        Assert.Null(c.Pixels(), "Pixels of a canvas");
    }

    /// <summary>
    /// TestSceneEachCanvas checks the canvases a scene draws anew or shows,
    /// each once, those a canvas shows before it.
    /// </summary>
    public static void TestSceneEachCanvas()
    {
        Image a = NewCanvas(4, 4);
        Image b = NewCanvas(4, 4);
        Image loose = NewImageRGBA(2, 2, new byte[16]);
        var s = new Scene { Width = 10, Height = 10 };
        s.Canvases.Add(a);
        s.Ops.AddRange(
        [
            new Op { Kind = OpKind.Image, Image = b, Src = new Rect(0, 0, 4, 4) },
            new Op { Kind = OpKind.Image, Image = loose, Src = new Rect(0, 0, 2, 2) },
            new Op { Kind = OpKind.Image, Image = a, Src = new Rect(0, 0, 4, 4) },
        ]);
        var got = new List<Image>();
        s.EachCanvas(got.Add);
        // The canvas of the scene, then the one its ops show; the image with
        // no scene of its own is no canvas, and the canvas shown twice comes
        // once.
        Assert.True(got.Count == 2 && ReferenceEquals(got[0], a) && ReferenceEquals(got[1], b),
            $"EachCanvas = {got.Count} canvases, want {a.ID()} then {b.ID()}");

        // A canvas showing another canvas is drawn after it.
        Image inner = NewCanvas(2, 2);
        inner.Scene!.Ops.Add(new Op { Kind = OpKind.Image, Image = a, Src = new Rect(0, 0, 4, 4) });
        s = new Scene { Width = 10, Height = 10 };
        s.Canvases.Add(b);
        s.Canvases.Add(inner);
        got.Clear();
        s.EachCanvas(got.Add);
        Assert.True(got.Count == 3 && ReferenceEquals(got[0], b) && ReferenceEquals(got[1], a) && ReferenceEquals(got[2], inner),
            $"EachCanvas of nested canvases = {got.Count} canvases, want b, a, inner");
    }

    /// <summary>
    /// TestSceneBackdropOf checks that a scene's backdrops end at its frame,
    /// and at the edge of the part of it that is drawn.
    /// </summary>
    public static void TestSceneBackdropOf()
    {
        var s = new Scene { Width = 100, Height = 100 };
        Assert.True(s.BackdropOf(new Rect(10, 10, 60, 60), 8, 100, 100).Area == IntRect.Rect(0, 0, 98, 98),
            "BackdropOf");
        s.Drawn = IntPoint.Pt(50, 60);
        Assert.True(s.BackdropOf(new Rect(10, 10, 60, 60), 8, 100, 100).Area == IntRect.Rect(0, 0, 50, 60),
            "BackdropOf of a partly drawn frame");
    }
}
