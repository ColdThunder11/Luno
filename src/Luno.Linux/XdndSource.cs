// Non-blocking XDND v5 file drag source for Linux (X11).
// Owns XdndSelection on the source window, tracks the XdndAware target under the pointer,
// sends XdndEnter / XdndPosition / XdndLeave / XdndDrop, and serves text/uri-list via SelectionRequest.

using System;
using System.Collections.Generic;
using Luno.Linux.Interop;

namespace Luno.Linux;

internal sealed unsafe class XdndSource
{
    private const int ProtocolVersion = 5;
    private const uint DragGrabMask = unchecked((uint)(EventMask.ButtonRelease | EventMask.PointerMotion | EventMask.ButtonMotion));

    private readonly LinuxWindow _window;
    private readonly LinuxBackend _backend;

    private bool _dragging;
    private byte[] _uriPayload = [];
    private nint _target;
    private bool _targetAccepts;
    private int _targetVersion;

    internal XdndSource(LinuxWindow window)
    {
        _window = window;
        _backend = window.Backend;
    }

    internal bool IsDragging => _dragging;

    internal bool Begin(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0 || _dragging) return false;
        byte[] payload = XdndTarget.FormatUriList(paths);
        if (payload.Length == 0) return false;

        nint display = _backend.Display;
        Atoms atoms = _backend.Atoms;

        Xlib.XSetSelectionOwner(display, atoms.XdndSelection, _window.Handle, 0);
        if (Xlib.XGetSelectionOwner(display, atoms.XdndSelection) != _window.Handle)
        {
            return false;
        }

        _uriPayload = payload;
        _dragging = true;
        _target = 0;
        _targetAccepts = false;
        _targetVersion = ProtocolVersion;

        Xlib.XGrabPointer(display, _window.Handle, 0, DragGrabMask, GrabMode.Async, GrabMode.Async, 0, 0, 0);
        Xlib.XFlush(display);
        return true;
    }

    internal bool HandleEvent(XEvent ev)
    {
        if (_dragging)
        {
            switch (ev.Type)
            {
                case Ev.MotionNotify:
                    OnMotion(ev.XRoot, ev.YRoot, ev.Time);
                    return true;
                case Ev.ButtonRelease:
                    OnRelease(ev.Time);
                    return true;
                case Ev.KeyPress:
                    // Escape cancels drag
                    if (ev.Detail == 9)
                    {
                        Cancel();
                        return true;
                    }
                    break;
            }
        }

        if (ev.Type == Ev.ClientMessage)
        {
            Atoms atoms = _backend.Atoms;
            if (ev.MessageType == atoms.XdndStatus && _dragging && ev.DataL0 == _target)
            {
                _targetAccepts = (ev.DataL1 & 1) != 0;
                return true;
            }
            if (ev.MessageType == atoms.XdndFinished)
            {
                _uriPayload = [];
                return true;
            }
        }

        if (ev.Type == Ev.SelectionRequest && ev.Selection == _backend.Atoms.XdndSelection)
        {
            AnswerSelection(ev);
            return true;
        }

        if (ev.Type == Ev.SelectionClear && ev.Atom == _backend.Atoms.XdndSelection)
        {
            if (_dragging) Cancel();
            _uriPayload = [];
            return true;
        }

        return false;
    }

    private void OnMotion(int rootX, int rootY, nint time)
    {
        nint next = FindXdndAwareTarget(rootX, rootY, out int version);
        if (next != _target)
        {
            if (_target != 0) SendLeave(_target);
            _target = next;
            _targetAccepts = false;
            _targetVersion = Math.Min(ProtocolVersion, Math.Max(3, version));
            if (_target != 0) SendEnter(_target, _targetVersion);
        }
        if (_target != 0)
        {
            SendPosition(_target, rootX, rootY, time);
        }
    }

    private void OnRelease(nint time)
    {
        nint display = _backend.Display;
        Xlib.XUngrabPointer(display, 0);
        _dragging = false;

        if (_target != 0 && _targetAccepts)
        {
            SendDrop(_target, time);
        }
        else if (_target != 0)
        {
            SendLeave(_target);
            _uriPayload = [];
        }
        _target = 0;
        _targetAccepts = false;
        Xlib.XFlush(display);
    }

    internal void Cancel()
    {
        if (!_dragging) return;
        nint display = _backend.Display;
        Xlib.XUngrabPointer(display, 0);
        if (_target != 0) SendLeave(_target);
        _dragging = false;
        _target = 0;
        _targetAccepts = false;
        _uriPayload = [];
        Xlib.XFlush(display);
    }

    private nint FindXdndAwareTarget(int rootX, int rootY, out int version)
    {
        version = 0;
        nint display = _backend.Display;
        nint current = _backend.Root;
        int x = rootX, y = rootY;
        for (int depth = 0; depth < 32; depth++)
        {
            if (Xlib.XTranslateCoordinates(display, _backend.Root, current, rootX, rootY, out x, out y, out nint child) == 0 || child == 0)
            {
                break;
            }
            if (child == _window.Handle) return 0;
            long[] aware = XProperties.Words(display, child, _backend.Atoms.XdndAware);
            if (aware.Length > 0 && aware[0] >= 3)
            {
                version = (int)aware[0];
                return child;
            }
            current = child;
        }
        return 0;
    }

    private void SendEnter(nint target, int version)
    {
        Atoms atoms = _backend.Atoms;
        XEvent msg = default;
        msg.Type = Ev.ClientMessage;
        msg.Display = _backend.Display;
        msg.Window = target;
        msg.MessageType = atoms.XdndEnter;
        msg.Format = 32;
        msg.DataL0 = _window.Handle;
        msg.DataL1 = (nint)version << 24;
        msg.DataL2 = atoms.TextUriList;
        Xlib.XSendEvent(_backend.Display, target, 0, 0, &msg);
        Xlib.XFlush(_backend.Display);
    }

    private void SendPosition(nint target, int rootX, int rootY, nint time)
    {
        Atoms atoms = _backend.Atoms;
        XEvent msg = default;
        msg.Type = Ev.ClientMessage;
        msg.Display = _backend.Display;
        msg.Window = target;
        msg.MessageType = atoms.XdndPosition;
        msg.Format = 32;
        msg.DataL0 = _window.Handle;
        msg.DataL1 = 0;
        msg.DataL2 = ((nint)(ushort)rootX << 16) | (ushort)rootY;
        msg.DataL3 = time;
        msg.DataL4 = atoms.XdndActionCopy;
        Xlib.XSendEvent(_backend.Display, target, 0, 0, &msg);
        Xlib.XFlush(_backend.Display);
    }

    private void SendLeave(nint target)
    {
        XEvent msg = default;
        msg.Type = Ev.ClientMessage;
        msg.Display = _backend.Display;
        msg.Window = target;
        msg.MessageType = _backend.Atoms.XdndLeave;
        msg.Format = 32;
        msg.DataL0 = _window.Handle;
        Xlib.XSendEvent(_backend.Display, target, 0, 0, &msg);
    }

    private void SendDrop(nint target, nint time)
    {
        XEvent msg = default;
        msg.Type = Ev.ClientMessage;
        msg.Display = _backend.Display;
        msg.Window = target;
        msg.MessageType = _backend.Atoms.XdndDrop;
        msg.Format = 32;
        msg.DataL0 = _window.Handle;
        msg.DataL2 = time;
        Xlib.XSendEvent(_backend.Display, target, 0, 0, &msg);
    }

    private void AnswerSelection(XEvent request)
    {
        Atoms atoms = _backend.Atoms;
        nint display = _backend.Display;
        nint property = request.Property != 0 ? request.Property : request.Target;
        bool given = false;
        if (_uriPayload.Length > 0)
        {
            if (request.Target == atoms.Targets)
            {
                XProperties.Set(display, request.Requestor, property, Xa.Atom, [atoms.Targets, atoms.TextUriList]);
                given = true;
            }
            else if (request.Target == atoms.TextUriList)
            {
                XProperties.SetBytes(display, request.Requestor, property, atoms.TextUriList, _uriPayload);
                given = true;
            }
        }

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
}
