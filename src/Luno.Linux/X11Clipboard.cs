// The system clipboard over X11's selections. X11 has no clipboard of its
// own: a client that copies owns the CLIPBOARD selection, and answers the
// clients that ask it for the text. The backend's own owner window holds what
// was copied, so it outlives the window it was copied in.
//
// The protocol is the ICCCM's (section 2, Peer-to-Peer Communication by Means
// of Selections): a client that pastes asks the selection's owner for a
// target, naming a property of its own window for the answer, which is
// announced by a SelectionNotify. More than one request can carry goes in
// pieces, as INCR: the owner puts a piece in the property each time the other
// client takes one.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Reads and writes plain UTF-8 text on the system clipboard.</summary>
internal sealed unsafe class X11Clipboard : IClipboard, IXEventSink, IDisposable
{
    /// <summary>How long to give the owner of a selection to answer a paste.</summary>
    private const int AnswerTimeoutMs = 1500;

    /// <summary>What a request has besides the data it carries, in bytes,
    /// taken off what the server takes at most.</summary>
    private const int RequestOverhead = 1024;

    /// <summary>How much text is taken from a selection at most: what came
    /// in pieces beyond it ends the paste, empty.</summary>
    private const int TakeMax = 16 << 20;

    private const int PropertyNewValue = 0, PropertyDelete = 1;

    private readonly LinuxBackend _backend;
    private readonly nint _window;
    private readonly int _piece; // the bytes one property carries at most
    private readonly List<Outgoing> _outgoing = []; // transfers in pieces, to the clients that asked

    private string _text = string.Empty; // what the app copied
    private string[] _files = [];        // local file paths when files were copied
    private bool _own;                   // the owner window holds the CLIPBOARD selection

    // What the owner of a selection was asked for, and its answer.
    private nint _askedSelection, _askedTarget;
    private byte[]? _answer;
    private bool _timedOut;              // the owner answered nothing in time
    private MemoryStream? _pieces;       // what came in pieces so far
    private bool _inPieces;
    private bool _disposed;

    internal X11Clipboard(LinuxBackend backend)
    {
        _backend = backend;
        // Never shown: a window is what a selection is asked through.
        _window = Xlib.CreateWindow(backend.Display, backend.Root, 0, 0, 1, 1, 0, 0, 0, 0, 0);
        _piece = Math.Max(4096, (Xlib.XMaxRequestSize(backend.Display) - RequestOverhead / 4) * 4);
        backend.Register(_window, this);
        Xlib.XSelectInput(backend.Display, _window, EventMask.PropertyChange | EventMask.StructureNotify);
    }

    /// <summary>The window that owns the clipboard as the app copies: what
    /// the server names as the selection's owner.</summary>
    internal nint Window => _window;

    /// <summary>Copies: the owner window takes the clipboard, with the text.</summary>
    public void WriteText(string text)
    {
        if (!_backend.IsMainThread)
        {
            // The connection to the server is the loop's thread's.
            string copied = text ?? string.Empty;
            _backend.Post(() => Own(copied));
            return;
        }
        Own(text);
    }

    private void Own(string text)
    {
        if (_disposed)
        {
            return;
        }
        _text = text ?? string.Empty;
        _files = [];
        _own = true;
        Xlib.XSetSelectionOwner(_backend.Display, _backend.Atoms.Clipboard, _window, 0);
        Xlib.XFlush(_backend.Display);
    }

    public bool WriteFiles(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0) return false;
        var list = new List<string>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(paths[i])) list.Add(paths[i]);
        }
        if (list.Count == 0) return false;
        string[] copy = [.. list];
        if (!_backend.IsMainThread)
        {
            _backend.Post(() => OwnFiles(copy));
            return true;
        }
        return OwnFiles(copy);
    }

    private bool OwnFiles(string[] files)
    {
        if (_disposed || files.Length == 0) return false;
        _files = files;
        _text = string.Join('\n', files);
        _own = true;
        Xlib.XSetSelectionOwner(_backend.Display, _backend.Atoms.Clipboard, _window, 0);
        Xlib.XFlush(_backend.Display);
        return true;
    }

    public string[] ReadFiles()
    {
        if (!_backend.IsMainThread)
        {
            using var answered = new ManualResetEventSlim();
            string[] files = [];
            _backend.Post(() =>
            {
                try { files = ReadFilesOnLoop(); }
                finally { answered.Set(); }
            });
            return answered.Wait(TimeSpan.FromMilliseconds(AnswerTimeoutMs * 4)) ? files : [];
        }
        return ReadFilesOnLoop();
    }

    private string[] ReadFilesOnLoop()
    {
        nint display = _backend.Display;
        Atoms atoms = _backend.Atoms;
        if (_own && Xlib.XGetSelectionOwner(display, atoms.Clipboard) == _window)
        {
            return [.. _files];
        }
        if (Xlib.XGetSelectionOwner(display, atoms.Clipboard) == 0)
        {
            return [];
        }
        if (Ask(atoms.Clipboard, atoms.TextUriList) is { Length: > 0 } bytes)
        {
            return XdndTarget.Files(bytes);
        }
        if (!_timedOut && Ask(atoms.Clipboard, atoms.GnomeCopiedFiles) is { Length: > 0 } gnomeBytes)
        {
            return XdndTarget.Files(gnomeBytes);
        }
        return [];
    }

    /// <summary>Pastes: what was copied to the clipboard, or, where nothing
    /// was, what the pointer selected. Empty where there is neither.</summary>
    public string ReadText()
    {
        if (!_backend.IsMainThread)
        {
            // The connection to the server is the loop's thread's.
            using var answered = new ManualResetEventSlim();
            string text = string.Empty;
            _backend.Post(() =>
            {
                try
                {
                    text = ReadOnLoop();
                }
                finally
                {
                    answered.Set();
                }
            });
            return answered.Wait(TimeSpan.FromMilliseconds(AnswerTimeoutMs * 4)) ? text : string.Empty;
        }
        return ReadOnLoop();
    }

    private string ReadOnLoop()
    {
        nint display = _backend.Display;
        Atoms atoms = _backend.Atoms;
        if (_own && Xlib.XGetSelectionOwner(display, atoms.Clipboard) == _window)
        {
            return _text; // the app's own copying: an owner serves itself
        }
        // The clipboard where anything was copied; else what the pointer selected.
        nint selection = Xlib.XGetSelectionOwner(display, atoms.Clipboard) != 0 ? atoms.Clipboard
            : Xlib.XGetSelectionOwner(display, Xa.Primary) != 0 ? Xa.Primary : 0;
        if (selection == 0)
        {
            return string.Empty;
        }
        foreach ((nint target, Encoding encoding) in new[]
        {
            (atoms.Utf8String, Encoding.UTF8), (atoms.TextPlainUtf8, Encoding.UTF8), (Xa.String, Encoding.Latin1),
        })
        {
            if (Ask(selection, target) is { } bytes)
            {
                return encoding.GetString(bytes);
            }
            if (_timedOut)
            {
                break; // nothing was answered: the next target would not be either
            }
        }
        return string.Empty;
    }

    /// <summary>Asks the owner of a selection for a target, and waits for the
    /// answer: null where none came in time, or the owner gave none.</summary>
    private byte[]? Ask(nint selection, nint target)
    {
        nint display = _backend.Display;
        nint property = _backend.Atoms.LunoSelection;
        _pieces?.Dispose();
        _pieces = null;
        _answer = null;
        _inPieces = false;
        _askedSelection = selection;
        _askedTarget = target;
        Xlib.XDeleteProperty(display, _window, property);
        bool traced = _backend.TraceWanted;
        if (traced)
        {
            _backend.Trace($"  asking {(selection == _backend.Atoms.Clipboard ? "the clipboard" : "the pointer's selection")} for {TargetName(target)}");
        }
        Xlib.XConvertSelection(display, selection, target, property, _window, 0);
        Xlib.XFlush(display);
        bool came = _backend.WaitUntil(this, () => _answer is not null, AnswerTimeoutMs);
        _timedOut = !came;
        _askedTarget = 0;
        _inPieces = false;
        byte[]? answer = came ? _answer : null;
        _answer = null;
        _pieces?.Dispose();
        _pieces = null;
        if (traced)
        {
            _backend.Trace($"  {(answer is null ? came ? "nothing given" : "nothing in time" : $"{answer.Length} bytes came")}");
        }
        return answer is { Length: 0 } ? null : answer;
    }

    /// <summary>Takes the events of the owner window, and of the windows of
    /// the clients being sent pieces to.</summary>
    public void Event(XEvent ev)
    {
        if (ev.Window != _window)
        {
            TookPiece(ev);
            return;
        }
        switch (ev.Type)
        {
            case Ev.SelectionClear:
                // Another client copied: the app's copying is off the clipboard.
                if (ev.Atom == _backend.Atoms.Clipboard)
                {
                    _own = false;
                }
                break;
            case Ev.SelectionRequest:
                Answer(ev);
                break;
            case Ev.SelectionNotify:
                if (_askedTarget != 0 && ev.NotifySelection == _askedSelection && ev.NotifyTarget == _askedTarget)
                {
                    TookAnswer(ev);
                }
                break;
            case Ev.PropertyNotify:
                if (_inPieces && ev.PropertyState == PropertyNewValue && ev.Atom == _backend.Atoms.LunoSelection)
                {
                    TookPiece();
                }
                break;
        }
    }

    /// <summary>Answers a client that asks for what the app copied: which
    /// targets there are, or the text as one of them asks it.</summary>
    private void Answer(XEvent request)
    {
        Atoms atoms = _backend.Atoms;
        nint display = _backend.Display;
        nint property = request.Property != 0 ? request.Property : request.Target;
        bool given = false;
        if (_own && request.Selection == atoms.Clipboard)
        {
            if (request.Target == atoms.Targets)
            {
                long[] offered = _files.Length > 0
                    ? [atoms.Targets, atoms.TextUriList, atoms.GnomeCopiedFiles, atoms.Utf8String, atoms.TextPlainUtf8, atoms.TextPlain, atoms.Text, Xa.String]
                    : [atoms.Targets, atoms.Utf8String, atoms.TextPlainUtf8, atoms.TextPlain, atoms.Text, Xa.String];
                XProperties.Set(display, request.Requestor, property, Xa.Atom, offered);
                given = true;
            }
            else if (_files.Length > 0 && request.Target == atoms.TextUriList)
            {
                given = Give(request, property, atoms.TextUriList, XdndTarget.FormatUriList(_files));
            }
            else if (_files.Length > 0 && request.Target == atoms.GnomeCopiedFiles)
            {
                given = Give(request, property, atoms.GnomeCopiedFiles, XdndTarget.FormatGnomeCopiedFiles(_files));
            }
            else if (request.Target == atoms.Utf8String || request.Target == atoms.TextPlainUtf8
                || request.Target == atoms.TextPlain || request.Target == atoms.Text)
            {
                given = Give(request, property, atoms.Utf8String, Encoding.UTF8.GetBytes(_text));
            }
            else if (request.Target == Xa.String && IsLatin1(_text))
            {
                // The old encoding has the Western characters alone: more is not offered in it.
                given = Give(request, property, Xa.String, Encoding.Latin1.GetBytes(_text));
            }
        }
        _backend.Trace($"  selection request for {TargetName(request.Target)} {(given ? "given" : "refused")}");
        XEvent notify = default;
        notify.Type = Ev.SelectionNotify;
        notify.Display = display;
        notify.NotifyRequestor = request.Requestor;
        notify.NotifySelection = request.Selection;
        notify.NotifyTarget = request.Target;
        notify.NotifyProperty = given ? property : 0;
        notify.NotifyTime = request.SelectionTime;
        Xlib.XSendEvent(display, request.Requestor, 0, 0, &notify);
        Xlib.XFlush(display);
    }

    /// <summary>Puts the selection in a property of the asking client, whole
    /// where it fits in one request, else as pieces are taken: the protocol's
    /// INCR, which the property announces with how much is coming.</summary>
    private bool Give(XEvent request, nint property, nint type, byte[] bytes)
    {
        nint display = _backend.Display;
        if (bytes.Length <= _piece)
        {
            XProperties.SetBytes(display, request.Requestor, property, type, bytes);
            return true;
        }
        // Each client asking has a transfer of its own: a clipboard's manager
        // asks for whatever was copied, as the client pasting into does.
        bool registeredByUs = !_backend.IsRegistered(request.Requestor);
        var outgoing = new Outgoing(request.Requestor, property, type, bytes, registeredByUs);
        _outgoing.Add(outgoing);
        if (registeredByUs)
        {
            _backend.Register(request.Requestor, this);
            // The client's window is watched for its taking of the pieces. Several
            // clients may watch one window; the redirecting ones alone are one client's.
            bool watched = !_backend.Trap(() => Xlib.XSelectInput(display, request.Requestor, EventMask.PropertyChange | EventMask.StructureNotify));
            _backend.Trace($"  {bytes.Length} bytes go in pieces to {request.Requestor:x}: the window {(watched ? "is" : "is not")} watched");
        }
        XProperties.Set(display, request.Requestor, property, _backend.Atoms.Incr, [(long)bytes.Length]);
        return true;
    }

    /// <summary>A client asking took what is in the property, or went: the
    /// next piece goes in, or the empty one that ends its transfer.</summary>
    private void TookPiece(XEvent ev)
    {
        if (ev.Type == Ev.DestroyNotify)
        {
            for (int i = _outgoing.Count - 1; i >= 0; i--)
            {
                if (_outgoing[i].Window == ev.Window)
                {
                    End(_outgoing[i]);
                }
            }
            return;
        }
        if (ev.Type == Ev.PropertyNotify && ev.PropertyState == PropertyDelete)
        {
            Outgoing? outgoing = _outgoing.Find(o => o.Window == ev.Window && o.Property == ev.Atom);
            if (outgoing is null)
            {
                return;
            }
            int count = Math.Min(_piece, outgoing.Bytes.Length - outgoing.At);
            XProperties.SetBytes(_backend.Display, outgoing.Window, outgoing.Property, outgoing.Type, outgoing.Bytes.AsSpan(outgoing.At, count));
            outgoing.At += count;
            if (count == 0)
            {
                End(outgoing);
            }
        }
    }

    private void End(Outgoing outgoing)
    {
        _outgoing.Remove(outgoing);
        if (outgoing.RegisteredByUs && _outgoing.All(o => o.Window != outgoing.Window))
        {
            _backend.Unregister(outgoing.Window);
            _backend.Trap(() => Xlib.XSelectInput(_backend.Display, outgoing.Window, 0));
        }
    }

    /// <summary>The owner answered: with the text in the property, with the
    /// notice that pieces are coming, or with nothing, where it has none.</summary>
    private void TookAnswer(XEvent ev)
    {
        if (ev.NotifyProperty == 0)
        {
            _answer = [];
            return;
        }
        byte[] bytes = XProperties.Read(_backend.Display, _window, ev.NotifyProperty, out nint type);
        if (type != _backend.Atoms.Incr)
        {
            _answer = bytes;
            return;
        }
        // The property says how much is coming at least. Taking it tells the
        // owner to start, and each piece is taken as it comes.
        int expected = bytes.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : 0;
        _pieces = new MemoryStream(Math.Clamp(expected, 0, TakeMax));
        _inPieces = true;
        Xlib.XDeleteProperty(_backend.Display, _window, ev.NotifyProperty);
    }

    private void TookPiece()
    {
        nint display = _backend.Display;
        nint property = _backend.Atoms.LunoSelection;
        byte[] piece = XProperties.Bytes(display, _window, property);
        Xlib.XDeleteProperty(display, _window, property);
        if (piece.Length == 0 || _pieces is null || _pieces.Length + piece.Length > TakeMax)
        {
            // The empty piece ends the transfer; more than is taken ends it too.
            _answer = _pieces?.ToArray() ?? [];
            _pieces?.Dispose();
            _pieces = null;
            _inPieces = false;
            return;
        }
        _pieces.Write(piece);
    }

    private static bool IsLatin1(string text)
    {
        foreach (char c in text)
        {
            if (c > 0xff)
            {
                return false;
            }
        }
        return true;
    }

    private string TargetName(nint target)
    {
        if (!_backend.TraceWanted)
        {
            return string.Empty;
        }
        Atoms atoms = _backend.Atoms;
        if (target == atoms.Targets) return "the targets";
        if (target == atoms.Utf8String) return "UTF8_STRING";
        if (target == Xa.String) return "STRING";
        byte* name = Xlib.XGetAtomName(_backend.Display, target);
        if (name == null)
        {
            return "atom " + target;
        }
        string text = Marshal.PtrToStringUTF8((nint)name) ?? string.Empty;
        Xlib.XFree(name);
        return text;
    }

    /// <summary>A transfer in pieces, to the window of the client that asked.</summary>
    private sealed class Outgoing(nint window, nint property, nint type, byte[] bytes, bool registeredByUs)
    {
        internal readonly nint Window = window;
        internal readonly nint Property = property;
        internal readonly nint Type = type;
        internal readonly byte[] Bytes = bytes;
        internal readonly bool RegisteredByUs = registeredByUs;
        internal int At;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        foreach (Outgoing outgoing in _outgoing.ToArray())
        {
            End(outgoing);
        }
        _pieces?.Dispose();
        _pieces = null;
        _backend.Unregister(_window);
        Xlib.XDestroyWindow(_backend.Display, _window);
    }
}
