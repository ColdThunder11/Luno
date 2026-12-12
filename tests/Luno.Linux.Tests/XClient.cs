// The desktop's protocols on a live display, with the tests as another client
// of the server: the clipboard's selections, the drag and drop of files, and
// the tray's docking of icons. What the tests play is the desktop's side of
// each: the client that takes what the app copied by asking a selection, and
// that answers when the app pastes; the drag's source; the tray's manager.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Linux.Interop;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

/// <summary>A connection of the tests' own to the server: another client,
/// playing the desktop's part.</summary>
internal sealed unsafe partial class XClient : IDisposable
{
    /// <summary>How much the client puts in one property where it sends pieces.</summary>
    private const int Piece = 50_000;

    private const int NewValue = 0, Delete = 1;

    private readonly nint _display;
    private readonly nint _asked;    // its window: it asks through it, and is answered in it
    private readonly nint _property; // where the answers to its asks are put
    private readonly nint _utf8, _targets, _incr;
    private readonly Dictionary<nint, string> _owned = []; // what it copied, by selection
    private readonly Dictionary<nint, int> _given = [];   // the pieces sent in pieces, by window asked
    private readonly List<(nint Type, nint Window, nint[] Data)> _messages = [];
    private MemoryStream? _taking;
    private readonly List<Giving> _giving = []; // transfers in pieces, one for each window asking
    private byte[] _answer = [];

    /// <summary>Whether to answer who asks for what it copied: a client may keep silent.</summary>
    internal bool Silent { get; set; }

    internal XClient()
    {
        _display = Xlib.XOpenDisplay(null);
        if (_display == 0)
        {
            throw new InvalidOperationException("the tests' connection to the display");
        }
        _asked = NewWindow(EventMask.PropertyChange | EventMask.StructureNotify);
        _property = Xlib.XInternAtom(_display, "LUNO_TEST", 0);
        _utf8 = Xlib.XInternAtom(_display, "UTF8_STRING", 0);
        _targets = Xlib.XInternAtom(_display, "TARGETS", 0);
        _incr = Xlib.XInternAtom(_display, "INCR", 0);
    }

    internal nint Display => _display;

    /// <summary>The window the client asks selections through.</summary>
    internal nint Window => _asked;

    /// <summary>Makes a window of the client's, never shown, told of the events the mask names.</summary>
    internal nint NewWindow(long events)
    {
        return Xlib.CreateWindow(_display, Xlib.XDefaultRootWindow(_display), 0, 0, 1, 1, 0, 0, Cw.EventMask, (nuint)events, 0);
    }

    internal nint Owner(nint selection) => Xlib.XGetSelectionOwner(_display, selection);

    /// <summary>Copies, as another client does: takes a selection, holding the text for whoever asks.</summary>
    internal void Copy(nint selection, string text)
    {
        _owned[selection] = text;
        Xlib.XSetSelectionOwner(_display, selection, _asked, 0);
        Xlib.XSync(_display, 0); // on the server now, whichever client asks
    }

    /// <summary>Lets a selection go, as a client that copied does when it goes.</summary>
    internal void LetGo(nint selection)
    {
        _owned.Remove(selection);
        Xlib.XSetSelectionOwner(_display, selection, 0, 0);
        Xlib.XSync(_display, 0); // on the server now, whichever client asks
    }

    /// <summary>Asks the owner of a selection for a target: the answer comes to <see cref="Poll"/>.</summary>
    internal void Ask(nint selection, nint target)
    {
        _answer = [];
        Answered = false;
        Xlib.XDeleteProperty(_display, _asked, _property);
        Xlib.XConvertSelection(_display, selection, target, _property, _asked, 0);
        Xlib.XFlush(_display);
    }

    /// <summary>Whether the answer to the ask came whole.</summary>
    internal bool Answered { get; private set; }

    /// <summary>The answer's bytes: empty where the owner gave none.</summary>
    internal byte[] Answer => _answer;

    /// <summary>How many pieces an answer came in, where it came in pieces.</summary>
    internal int Pieces { get; private set; }

    /// <summary>How many pieces were sent to a window that asked in pieces.</summary>
    internal int PiecesGivenTo(nint window) => _given.TryGetValue(window, out int pieces) ? pieces : 0;

    /// <summary>Takes what the server sent this client so far: the answers to
    /// its asks, in pieces as they come, and the asks of it, answered as a
    /// client of the desktop answers them.</summary>
    internal void Poll()
    {
        while (Xlib.XPending(_display) > 0)
        {
            Xlib.XNextEvent(_display, out XEvent ev);
            Take(ev);
        }
        Xlib.XFlush(_display); // what it asked of the server since, as the taking of a piece
    }

    /// <summary>Says what the client took, where LUNO_X11_TRACE is set.</summary>
    private static void Say(string what)
    {
        if (Environment.GetEnvironmentVariable("LUNO_X11_TRACE") is { Length: > 0 })
        {
            Console.Error.WriteLine("client: " + what);
        }
    }

    private void Take(XEvent ev)
    {
        switch (ev.Type)
        {
            case Ev.SelectionRequest:
                if (!Silent)
                {
                    Serve(ev);
                }
                break;
            case Ev.SelectionClear:
                Say($"lost selection {ev.Atom}");
                _owned.Remove(ev.Atom);
                break;
            case Ev.SelectionNotify:
                if (ev.NotifyProperty == 0)
                {
                    _answer = [];
                    Answered = true;
                }
                else
                {
                    byte[] bytes = XProperties.Read(_display, _asked, ev.NotifyProperty, out nint type);
                    if (type != _incr)
                    {
                        _answer = bytes;
                        Answered = true;
                    }
                    else
                    {
                        // Pieces are coming: taking the notice has them start.
                        Say($"told {BinaryPrimitives.ReadInt32LittleEndian(bytes)} bytes come in pieces");
                        Pieces = 0;
                        _taking = new MemoryStream();
                        Xlib.XDeleteProperty(_display, _asked, ev.NotifyProperty);
                        Xlib.XFlush(_display);
                    }
                }
                break;
            case Ev.PropertyNotify:
                if (_taking is not null && ev.Window == _asked && ev.Atom == _property && ev.PropertyState == NewValue)
                {
                    byte[] piece = XProperties.Bytes(_display, _asked, _property);
                    Xlib.XDeleteProperty(_display, _asked, _property);
                    Say($"piece of {piece.Length} bytes taken, {_taking.Length} so far");
                    Xlib.XFlush(_display);
                    if (piece.Length == 0)
                    {
                        _answer = _taking.ToArray();
                        _taking.Dispose();
                        _taking = null;
                        Answered = true;
                    }
                    else
                    {
                        Pieces++;
                        _taking.Write(piece);
                    }
                }
                else if (ev.PropertyState == Delete)
                {
                    // A window asking took its piece: the next goes in, or the empty one that ends its transfer.
                    Giving? giving = _giving.Find(g => g.Window == ev.Window && g.Property == ev.Atom);
                    if (giving is not null)
                    {
                        int count = Math.Min(Piece, giving.Bytes.Length - giving.At);
                        XProperties.SetBytes(_display, giving.Window, giving.Property, giving.Type, giving.Bytes.AsSpan(giving.At, count));
                        giving.At += count;
                        if (count > 0)
                        {
                            _given[giving.Window] = PiecesGivenTo(giving.Window) + 1;
                        }
                        else
                        {
                            _giving.Remove(giving);
                        }
                        Xlib.XFlush(_display);
                    }
                }
                break;
            case Ev.ClientMessage:
                _messages.Add((ev.MessageType, ev.Window, [ev.DataL0, ev.DataL1, ev.DataL2, ev.DataL3, ev.DataL4]));
                break;
        }
    }

    /// <summary>Answers a client asking for what this client copied, as the
    /// desktop's clients answer: the targets it has, the text as UTF-8 or, in
    /// the old encoding, where it can be; much in pieces, as the protocol's INCR.</summary>
    private void Serve(XEvent request)
    {
        if (!_owned.TryGetValue(request.Selection, out string? text))
        {
            text = null;
        }
        nint property = request.Property != 0 ? request.Property : request.Target;
        bool given = false;
        if (text is not null)
        {
            if (request.Target == _targets)
            {
                XProperties.Set(_display, request.Requestor, property, Xa.Atom, [_targets, _utf8, Xa.String]);
                given = true;
            }
            else if (request.Target == Xa.String)
            {
                given = IsLatin1(text);
                if (given)
                {
                    XProperties.SetBytes(_display, request.Requestor, property, Xa.String, Encoding.Latin1.GetBytes(text));
                }
            }
            else
            {
                // Any other target is answered in UTF-8, typed as the target says.
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                if (bytes.Length <= Piece)
                {
                    XProperties.SetBytes(_display, request.Requestor, property, request.Target, bytes);
                }
                else
                {
                    // Each window asking has a transfer of its own: a clipboard's manager asks, as the client pasting does.
                    _given[request.Requestor] = 0;
                    _giving.Add(new Giving(request.Requestor, property, request.Target, bytes));
                    // Several clients may watch one window for its properties' changes.
                    Xlib.XSelectInput(_display, request.Requestor, EventMask.PropertyChange | EventMask.StructureNotify);
                    XProperties.Set(_display, request.Requestor, property, _incr, [(long)bytes.Length]);
                }
                given = true;
            }
        }
        Say($"asked for selection {request.Selection}, target {request.Target}, by window {request.Requestor:x}: {(given ? "given" : "refused")}");
        XEvent notify = default;
        notify.Type = Ev.SelectionNotify;
        notify.Display = _display;
        notify.NotifyRequestor = request.Requestor;
        notify.NotifySelection = request.Selection;
        notify.NotifyTarget = request.Target;
        notify.NotifyProperty = given ? property : 0;
        notify.NotifyTime = request.SelectionTime;
        Xlib.XSendEvent(_display, request.Requestor, 0, 0, &notify);
        Xlib.XFlush(_display);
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

    /// <summary>The words of a 32-bit property of a window: empty where it has none.</summary>
    internal long[] Words(nint window, nint property) => XProperties.Words(_display, window, property);

    /// <summary>Sets a 32-bit property of a window of the client's.</summary>
    internal void Set(nint window, nint property, nint type, params long[] words) => XProperties.Set(_display, window, property, type, words);

    /// <summary>Sends a message of a protocol to a window, as the server reports one to its client.</summary>
    internal void Send(nint to, nint window, nint type, params nint[] data)
    {
        XEvent message = default;
        message.Type = Ev.ClientMessage;
        message.Display = _display;
        message.Window = window;
        message.MessageType = type;
        message.Format = 32;
        message.DataL0 = data.Length > 0 ? data[0] : 0;
        message.DataL1 = data.Length > 1 ? data[1] : 0;
        message.DataL2 = data.Length > 2 ? data[2] : 0;
        message.DataL3 = data.Length > 3 ? data[3] : 0;
        message.DataL4 = data.Length > 4 ? data[4] : 0;
        Xlib.XSendEvent(_display, to, 0, 0, &message);
        Xlib.XFlush(_display);
    }

    /// <summary>Sends a click of a button to a window, as the server reports one to its client.</summary>
    internal void Click(nint window, uint button)
    {
        XEvent press = default;
        press.Type = Ev.ButtonPress;
        press.Display = _display;
        press.Window = window;
        press.Detail = button;
        Xlib.XSendEvent(_display, window, 0, 0, &press);
        Xlib.XFlush(_display);
    }

    /// <summary>Whether a message of a type was sent to this client, and is
    /// there for <see cref="TakeMessage"/>.</summary>
    internal bool HasMessage(nint type)
    {
        foreach ((nint sent, _, _) in _messages)
        {
            if (sent == type)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>A message this client was sent, of a type, which it takes:
    /// null where none came. The words are the message's five.</summary>
    internal (nint Window, nint[] Data)? TakeMessage(nint type)
    {
        for (int i = 0; i < _messages.Count; i++)
        {
            if (_messages[i].Type == type)
            {
                (nint Type, nint Window, nint[] Data) message = _messages[i];
                _messages.RemoveAt(i);
                return (message.Window, message.Data);
            }
        }
        return null;
    }

    /// <summary>The windows a window has in it.</summary>
    internal nint[] Children(nint window)
    {
        if (Xlib.XQueryTree(_display, window, out _, out _, out nint* children, out uint count) == 0 || children == null)
        {
            return [];
        }
        try
        {
            return new Span<nint>(children, (int)count).ToArray();
        }
        finally
        {
            Xlib.XFree((void*)children);
        }
    }

    /// <summary>Where a window is on the screen.</summary>
    internal (int X, int Y) Place(nint window)
    {
        Xlib.XTranslateCoordinates(_display, window, Xlib.XDefaultRootWindow(_display), 0, 0, out int x, out int y, out _);
        return (x, y);
    }

    [LibraryImport("libX11.so.6")]
    private static partial int XReparentWindow(nint display, nint window, nint parent, int x, int y);

    /// <summary>Takes a window out of the window manager's hands, as a tray's own window
    /// is: it shows where it was put, as soon as it is mapped.</summary>
    internal void MakeUnmanaged(nint window)
    {
        XSetWindowAttributes attributes = default;
        attributes.OverrideRedirect = 1;
        Xlib.XChangeWindowAttributes(_display, window, Cw.OverrideRedirect, &attributes);
    }

    /// <summary>Takes a window into another, as a tray's manager takes an icon in.</summary>
    internal void TakeIn(nint window, nint parent) => XReparentWindow(_display, window, parent, 0, 0);

    /// <summary>Shows a window of the client's, at a size.</summary>
    internal void Show(nint window, int width, int height)
    {
        Xlib.XResizeWindow(_display, window, (uint)width, (uint)height);
        Xlib.XMapWindow(_display, window);
        Xlib.XFlush(_display);
    }

    /// <summary>Whether a window says it is to be embedded, as a tray icon.s
    /// window does: of version 0 of XEmbed, the one Luno speaks.</summary>
    internal bool IsEmbedded(nint window)
        => Words(window, Xlib.XInternAtom(_display, "_XEMBED_INFO", 0)) is [0L, _];

    /// <summary>Waits for the server to send this client an event that makes
    /// done hold, taking what comes meanwhile. Tells whether one did.</summary>
    internal bool WaitUntil(Func<bool> done, int timeoutMs)
    {
        double deadline = StopwatchNow() + timeoutMs;
        while (!done())
        {
            Poll();
            if (done())
            {
                return true;
            }
            if (StopwatchNow() > deadline)
            {
                return false;
            }
            Thread.Sleep(5);
        }
        return true;
    }

    private static double StopwatchNow() => Environment.TickCount64;

    /// <summary>A transfer in pieces, to the window of the client that asked.</summary>
    private sealed class Giving(nint window, nint property, nint type, byte[] bytes)
    {
        internal readonly nint Window = window;
        internal readonly nint Property = property;
        internal readonly nint Type = type;
        internal readonly byte[] Bytes = bytes;
        internal int At;
    }

    public void Dispose()
    {
        Xlib.XCloseDisplay(_display);
    }
}
