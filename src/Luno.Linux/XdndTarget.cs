// Files dropped on a window from the desktop's file manager: X11's drag and
// drop protocol, XDND. The window says it accepts drops; what is dragged
// tells it what it carries, and the window takes the files as the drop comes.
//
// The protocol is the freedesktop's, in its fifth version. What is dragged —
// the source — tells the window it came over it (XdndEnter), where the pointer
// is as it moves (XdndPosition), and that it let go (XdndDrop). The window
// answers whether it takes the drop (XdndStatus), asks the source for the
// files through the XdndSelection, as a paste asks a selection, and says how
// the drop went (XdndFinished).

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Luno.Linux.Interop;

namespace Luno.Linux;

/// <summary>A window's side of the drag and drop protocol: it takes files.</summary>
internal sealed unsafe class XdndTarget
{
    private const int StatusAccept = 1;
    private const int StatusWantPosition = 2;
    private const int PropertyNewValue = 0;

    private readonly LinuxWindow _window;
    private readonly LinuxBackend _backend;
    private nint _source;          // what is dragged over the window: its window
    private bool _carriesFiles;    // it says it has files
    private int _rootX, _rootY;
    private bool _positioned;      // it said where the pointer is since it came over
    private bool _letGo;           // it let go before saying where the pointer was
    private MemoryStream? _pieces; // the files as they come in pieces

    internal XdndTarget(LinuxWindow window)
    {
        _window = window;
        _backend = window.Backend;
    }

    /// <summary>Takes a message of the protocol. Returns whether it was one.</summary>
    internal bool ClientMessage(XEvent ev)
    {
        Atoms atoms = _backend.Atoms;
        nint type = ev.MessageType;
        if (type == atoms.XdndEnter)
        {
            // The first word is the source's window. Three types follow in
            // the next words, and the top byte of the second word says whether
            // more are in a property of the source's window.
            _source = ev.DataL0;
            _positioned = false;
            _letGo = false;
            _carriesFiles = ev.DataL2 == atoms.TextUriList || ev.DataL3 == atoms.TextUriList || ev.DataL4 == atoms.TextUriList;
            if ((ev.DataL1 >> 24) != 0)
            {
                _carriesFiles = Array.IndexOf(XProperties.Words(_backend.Display, _source, atoms.XdndTypeList), (long)atoms.TextUriList) >= 0;
            }
            return true;
        }
        if (type == atoms.XdndPosition)
        {
            _rootX = (short)(ev.DataL2 >> 16);
            _rootY = (short)ev.DataL2;
            _positioned = true;
            if (_letGo)
            {
                // Where the pointer is came after the letting go: the drop is now.
                Drop(ev.DataL2);
            }
            else
            {
                Status(_carriesFiles, false, ev.DataL3);
            }
            return true;
        }
        if (type == atoms.XdndLeave)
        {
            _source = 0;
            _positioned = false;
            _letGo = false;
            return true;
        }
        if (type == atoms.XdndDrop)
        {
            if (_positioned)
            {
                Drop(ev.DataL1);
            }
            else
            {
                // The source let go without the window having heard where the
                // pointer was: the protocol has the window ask, and take the
                // drop where the answer comes.
                _letGo = true;
                Status(_carriesFiles, true, 0);
            }
            return true;
        }
        return false;
    }

    /// <summary>Takes the events of the protocol's selection, XdndSelection:
    /// the files the source was asked for. Returns whether one was: the rest
    /// are the clipboard's.</summary>
    internal bool SelectionEvent(XEvent ev)
    {
        Atoms atoms = _backend.Atoms;
        if (ev.Type != Ev.SelectionNotify || ev.NotifySelection != atoms.XdndSelection)
        {
            return false;
        }
        if (_source != 0)
        {
            if (ev.NotifyProperty != 0 && ev.NotifyTarget == atoms.TextUriList)
            {
                TookFiles(ev.NotifyProperty);
            }
            else
            {
                Finished(false);
            }
        }
        return true;
    }

    /// <summary>Takes the filling of the property the files come in, where
    /// they come in pieces.</summary>
    internal void PropertyNotify(XEvent ev)
    {
        if (_pieces is null || ev.PropertyState != PropertyNewValue || ev.Atom != _backend.Atoms.LunoSelection)
        {
            return;
        }
        nint display = _backend.Display;
        byte[] piece = XProperties.Bytes(display, _window.Handle, ev.Atom);
        Xlib.XDeleteProperty(display, _window.Handle, ev.Atom);
        if (piece.Length == 0)
        {
            byte[] all = _pieces.ToArray();
            _pieces.Dispose();
            _pieces = null;
            Received(all);
        }
        else
        {
            _pieces.Write(piece);
        }
    }

    /// <summary>Tells the source whether the window takes the drop, and, as
    /// asked, to say where the pointer is.</summary>
    private void Status(bool accept, bool wantPosition, nint action)
    {
        if (_source == 0)
        {
            return;
        }
        nint display = _backend.Display;
        XEvent message = default;
        message.Type = Ev.ClientMessage;
        message.Display = display;
        message.Window = _source; // the message is for the source
        message.MessageType = _backend.Atoms.XdndStatus;
        message.Format = 32;
        message.DataL0 = _window.Handle;
        message.DataL1 = (accept ? StatusAccept : 0) | (wantPosition ? StatusWantPosition : 0);
        message.DataL2 = 0; // no rectangle: the pointer is watched in all of the window
        // The action taken is the one the source asked for, or a copy where it named none.
        // The action taken is the one the source asked for, a copy where it named none, and none where the drop is not taken.
        message.DataL3 = !accept ? 0 : action != 0 ? action : _backend.Atoms.XdndActionCopy;
        Xlib.XSendEvent(display, _source, 0, 0, &message);
        Xlib.XFlush(display);
    }

    /// <summary>Asks the source for the files, as a paste asks a selection.</summary>
    private void Drop(nint time)
    {
        _letGo = false;
        if (!_carriesFiles)
        {
            Finished(false);
            return;
        }
        _pieces?.Dispose();
        _pieces = null;
        nint display = _backend.Display;
        nint property = _backend.Atoms.LunoSelection;
        Xlib.XDeleteProperty(display, _window.Handle, property);
        Xlib.XConvertSelection(display, _backend.Atoms.XdndSelection, _backend.Atoms.TextUriList, property, _window.Handle, time);
        Xlib.XFlush(display);
    }

    /// <summary>The source put the files in the property: whole, or as a
    /// notice that pieces are coming, which fill it one at a time.</summary>
    private void TookFiles(nint property)
    {
        nint display = _backend.Display;
        byte[] bytes = XProperties.Read(display, _window.Handle, property, out nint type);
        if (type != _backend.Atoms.Incr)
        {
            Xlib.XDeleteProperty(display, _window.Handle, property);
            Received(bytes);
            return;
        }
        // Taking the property tells the source to start sending the pieces.
        _pieces = new MemoryStream();
        Xlib.XDeleteProperty(display, _window.Handle, property);
    }

    private void Received(byte[] uriList)
    {
        string[] files = Files(uriList);
        _backend.Trace($"  {files.Length} files dropped");
        if (files.Length > 0)
        {
            if (Xlib.XTranslateCoordinates(_backend.Display, _backend.Root, _window.Handle,
                _rootX, _rootY, out int x, out int y, out _) != 0)
                _window.Handler.FilesDropped(files, x / _window.Scale, y / _window.Scale);
            else _window.Handler.FilesDropped(files);
        }
        Finished(files.Length > 0);
    }

    /// <summary>Says how the drop went: taken, as a copy, or not taken.</summary>
    private void Finished(bool taken)
    {
        if (_source != 0)
        {
            nint display = _backend.Display;
            XEvent message = default;
            message.Type = Ev.ClientMessage;
            message.Display = display;
            message.Window = _source; // the message is for the source
            message.MessageType = _backend.Atoms.XdndFinished;
            message.Format = 32;
            message.DataL0 = _window.Handle;
            message.DataL1 = taken ? 1 : 0;
            message.DataL2 = taken ? _backend.Atoms.XdndActionCopy : 0;
            Xlib.XSendEvent(display, _source, 0, 0, &message);
            Xlib.XFlush(display);
        }
        _source = 0;
        _positioned = false;
        _letGo = false;
    }

    /// <summary>The files a text/uri-list names: the paths of its lines that
    /// are files on this machine. Other URIs, comments and blank lines are not.</summary>
    internal static string[] Files(ReadOnlySpan<byte> uriList)
    {
        var files = new List<string>();
        foreach (string line in Encoding.UTF8.GetString(uriList).Split('\n', '\r'))
        {
            string uri = line.Trim();
            if (uri.Length == 0 || uri[0] == '#')
            {
                continue; // a comment, as the format allows
            }
            // file:///path, or file://localhost/path: the path is the URI's, as a file name.
            if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string rest = uri[7..];
            int slash = rest.IndexOf('/');
            if (slash < 0 || (slash > 0 && !rest.AsSpan(0, slash).Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            {
                continue; // a file on another machine
            }
            files.Add(Uri.UnescapeDataString(rest[slash..]));
        }
        return [.. files];
    }

    /// <summary>Encodes local file paths as RFC 2483 <c>text/uri-list</c> bytes.</summary>
    internal static byte[] FormatUriList(IReadOnlyList<string> paths)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < paths.Count; i++)
        {
            string? p = paths[i];
            if (string.IsNullOrWhiteSpace(p)) continue;
            sb.Append(ToFileUri(p)).Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>Encodes local file paths as <c>x-special/gnome-copied-files</c> copy payload.</summary>
    internal static byte[] FormatGnomeCopiedFiles(IReadOnlyList<string> paths)
    {
        var sb = new StringBuilder("copy");
        for (int i = 0; i < paths.Count; i++)
        {
            string? p = paths[i];
            if (string.IsNullOrWhiteSpace(p)) continue;
            sb.Append('\n').Append(ToFileUri(p));
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    internal static string ToFileUri(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (!normalized.StartsWith('/')) normalized = "/" + normalized;
        var sb = new StringBuilder("file://", normalized.Length + 16);
        foreach (byte b in Encoding.UTF8.GetBytes(normalized))
        {
            bool safe = (b >= 'a' && b <= 'z') || (b >= 'A' && b <= 'Z') || (b >= '0' && b <= '9')
                || b is (byte)'/' or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~';
            if (safe) sb.Append((char)b);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return sb.ToString();
    }
}
