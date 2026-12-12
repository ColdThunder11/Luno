// The pointer's shapes over Luno's windows: libXcursor's, from the cursor
// theme the desktop set, and where there is none the shapes of X's cursor font.

using System;
using System.Collections.Generic;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>The cursors of a display by Luno's shape, made as they are first asked for.</summary>
internal sealed unsafe class X11Cursors
{
    private readonly LinuxBackend _backend;
    private readonly Dictionary<Cursor, nint> _cursors = [];

    internal X11Cursors(LinuxBackend backend)
    {
        _backend = backend;
    }

    /// <summary>The cursor that shows a shape over the backend's windows.</summary>
    internal nint For(Cursor shape)
    {
        if (_cursors.TryGetValue(shape, out nint cursor))
        {
            return cursor;
        }
        cursor = Make(shape);
        _cursors[shape] = cursor;
        return cursor;
    }

    private nint Make(Cursor shape)
    {
        nint display = _backend.Display;
        if (shape == Cursor.None)
        {
            return Invisible();
        }
        (string Name, uint Font) spec = shape switch
        {
            Cursor.Pointer => ("pointer", CursorFont.Hand2),
            Cursor.Text => ("xterm", CursorFont.XTerm),
            Cursor.VerticalText => ("vertical-text", CursorFont.XTerm),
            Cursor.Crosshair => ("crosshair", CursorFont.Crosshair),
            Cursor.ResizeEW or Cursor.ResizeE or Cursor.ResizeW or Cursor.ResizeColumn => ("sb_h_double_arrow", CursorFont.SbHDoubleArrow),
            Cursor.ResizeNS or Cursor.ResizeN or Cursor.ResizeS or Cursor.ResizeRow => ("sb_v_double_arrow", CursorFont.SbVDoubleArrow),
            Cursor.ResizeNWSE => ("bottom_left_corner", CursorFont.BottomLeftCorner),
            Cursor.ResizeNESW => ("bottom_right_corner", CursorFont.BottomRightCorner),
            Cursor.NotAllowed => ("not-allowed", CursorFont.Pirate),
            Cursor.NoDrop => ("no-drop", CursorFont.Pirate),
            Cursor.Grab => ("grab", CursorFont.Hand1),
            Cursor.Grabbing => ("grabbing", CursorFont.Hand2),
            Cursor.Copy => ("copy", CursorFont.Hand2),
            Cursor.Alias => ("alias", CursorFont.Hand2),
            Cursor.ContextMenu => ("context-menu", CursorFont.LeftPtr),
            Cursor.Progress => ("progress", CursorFont.Watch),
            Cursor.Wait => ("watch", CursorFont.Watch),
            Cursor.Help => ("help", CursorFont.QuestionArrow),
            Cursor.Cell => ("cell", CursorFont.Crosshair),
            Cursor.ZoomIn => ("zoom-in", CursorFont.Sizing),
            Cursor.ZoomOut => ("zoom-out", CursorFont.Sizing),
            Cursor.Move => ("fleur", CursorFont.Fleur),
            Cursor.AllScroll => ("move", CursorFont.Fleur),
            _ => ("left_ptr", CursorFont.LeftPtr),
        };
        nint themed = Xcursor.Load(display, spec.Name);
        return themed != 0 ? themed : Xlib.XCreateFontCursor(display, spec.Font);
    }

    /// <summary>A cursor of one transparent pixel: a pixmap and its mask, both empty.</summary>
    private nint Invisible()
    {
        nint display = _backend.Display;
        nint pixmap = Xlib.XCreatePixmap(display, _backend.Root, 1, 1, 1);
        nint gc = Xlib.XCreateGC(display, pixmap, 0, null);
        Xlib.XSetForeground(display, gc, 0);
        Xlib.XFillRectangle(display, pixmap, gc, 0, 0, 1, 1);
        XColor black = default;
        nint cursor = Xlib.XCreatePixmapCursor(display, pixmap, pixmap, &black, &black, 0, 0);
        Xlib.XFreeGC(display, gc);
        Xlib.XFreePixmap(display, pixmap);
        return cursor;
    }
}
