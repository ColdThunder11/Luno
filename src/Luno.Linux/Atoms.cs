// The atoms the window manager protocols, the selections and the drag and
// drop protocol name their properties and messages with.

using Luno.Linux.Interop;

namespace Luno.Linux;

/// <summary>The atoms the backend uses, interned once. An atom is 0 when the
/// server does not know the name.</summary>
internal sealed unsafe class Atoms
{
    internal Atoms(nint display, int screen)
    {
        WmProtocols = Xlib.XInternAtom(display, "WM_PROTOCOLS", 0);
        WmDeleteWindow = Xlib.XInternAtom(display, "WM_DELETE_WINDOW", 0);
        WmState = Xlib.XInternAtom(display, "WM_STATE", 0);
        MotifWmHints = Xlib.XInternAtom(display, "_MOTIF_WM_HINTS", 0);

        NetWmName = Xlib.XInternAtom(display, "_NET_WM_NAME", 0);
        NetWmUserTime = Xlib.XInternAtom(display, "_NET_WM_USER_TIME", 0);
        NetSupportingWmCheck = Xlib.XInternAtom(display, "_NET_SUPPORTING_WM_CHECK", 0);
        NetWmPid = Xlib.XInternAtom(display, "_NET_WM_PID", 0);
        NetWmIcon = Xlib.XInternAtom(display, "_NET_WM_ICON", 0);
        NetWmState = Xlib.XInternAtom(display, "_NET_WM_STATE", 0);
        NetWmStateMaximizedHorz = Xlib.XInternAtom(display, "_NET_WM_STATE_MAXIMIZED_HORZ", 0);
        NetWmStateMaximizedVert = Xlib.XInternAtom(display, "_NET_WM_STATE_MAXIMIZED_VERT", 0);
        NetWmStateAbove = Xlib.XInternAtom(display, "_NET_WM_STATE_ABOVE", 0);
        NetWmStateFullScreen = Xlib.XInternAtom(display, "_NET_WM_STATE_FULLSCREEN", 0);
        NetWmStateDemandsAttention = Xlib.XInternAtom(display, "_NET_WM_STATE_DEMANDS_ATTENTION", 0);
        NetWmWindowType = Xlib.XInternAtom(display, "_NET_WM_WINDOW_TYPE", 0);
        NetWmWindowTypeNormal = Xlib.XInternAtom(display, "_NET_WM_WINDOW_TYPE_NORMAL", 0);
        NetWmAllowedActions = Xlib.XInternAtom(display, "_NET_WM_ALLOWED_ACTIONS", 0);
        NetWmMoveResize = Xlib.XInternAtom(display, "_NET_WM_MOVERESIZE", 0);
        NetActiveWindow = Xlib.XInternAtom(display, "_NET_ACTIVE_WINDOW", 0);
        Utf8String = Xlib.XInternAtom(display, "UTF8_STRING", 0);

        Clipboard = Xlib.XInternAtom(display, "CLIPBOARD", 0);
        Targets = Xlib.XInternAtom(display, "TARGETS", 0);
        Multiple = Xlib.XInternAtom(display, "MULTIPLE", 0);
        AtomPair = Xlib.XInternAtom(display, "ATOM_PAIR", 0);
        Text = Xlib.XInternAtom(display, "TEXT", 0);
        TextPlain = Xlib.XInternAtom(display, "text/plain", 0);
        TextPlainUtf8 = Xlib.XInternAtom(display, "text/plain;charset=utf-8", 0);
        TextUriList = Xlib.XInternAtom(display, "text/uri-list", 0);
        GnomeCopiedFiles = Xlib.XInternAtom(display, "x-special/gnome-copied-files", 0);
        Incr = Xlib.XInternAtom(display, "INCR", 0);
        // Where the app asks selections to put what it asks them for.
        LunoSelection = Xlib.XInternAtom(display, "LUNO_SELECTION", 0);

        XdndAware = Xlib.XInternAtom(display, "XdndAware", 0);
        XdndEnter = Xlib.XInternAtom(display, "XdndEnter", 0);
        XdndLeave = Xlib.XInternAtom(display, "XdndLeave", 0);
        XdndPosition = Xlib.XInternAtom(display, "XdndPosition", 0);
        XdndStatus = Xlib.XInternAtom(display, "XdndStatus", 0);
        XdndDrop = Xlib.XInternAtom(display, "XdndDrop", 0);
        XdndFinished = Xlib.XInternAtom(display, "XdndFinished", 0);
        XdndSelection = Xlib.XInternAtom(display, "XdndSelection", 0);
        XdndTypeList = Xlib.XInternAtom(display, "XdndTypeList", 0);
        XdndActionCopy = Xlib.XInternAtom(display, "XdndActionCopy", 0);

        Manager = Xlib.XInternAtom(display, "MANAGER", 0);
        NetSystemTray = Xlib.XInternAtom(display, "_NET_SYSTEM_TRAY_S" + screen, 0);
        NetSystemTrayOpcode = Xlib.XInternAtom(display, "_NET_SYSTEM_TRAY_OPCODE", 0);
        NetSystemTrayOrientation = Xlib.XInternAtom(display, "_NET_SYSTEM_TRAY_ORIENTATION", 0);
        Xembed = Xlib.XInternAtom(display, "_XEMBED", 0);
        XembedInfo = Xlib.XInternAtom(display, "_XEMBED_INFO", 0);
    }

    internal nint WmProtocols { get; }
    internal nint WmDeleteWindow { get; }
    internal nint WmState { get; }
    internal nint MotifWmHints { get; }

    internal nint NetWmName { get; }
    internal nint NetWmUserTime { get; }
    internal nint NetSupportingWmCheck { get; }
    internal nint NetWmPid { get; }
    internal nint NetWmIcon { get; }
    internal nint NetWmState { get; }
    internal nint NetWmStateMaximizedHorz { get; }
    internal nint NetWmStateMaximizedVert { get; }
    internal nint NetWmStateAbove { get; }
    internal nint NetWmStateFullScreen { get; }
    internal nint NetWmStateDemandsAttention { get; }
    internal nint NetWmWindowType { get; }
    internal nint NetWmWindowTypeNormal { get; }
    internal nint NetWmAllowedActions { get; }
    internal nint NetWmMoveResize { get; }
    internal nint NetActiveWindow { get; }
    internal nint Utf8String { get; }

    internal nint Clipboard { get; }
    internal nint Targets { get; }
    internal nint Multiple { get; }
    internal nint AtomPair { get; }
    internal nint Text { get; }
    internal nint TextPlain { get; }
    internal nint TextPlainUtf8 { get; }
    internal nint TextUriList { get; }
    internal nint GnomeCopiedFiles { get; }
    internal nint Incr { get; }
    internal nint LunoSelection { get; }

    internal nint XdndAware { get; }
    internal nint XdndEnter { get; }
    internal nint XdndLeave { get; }
    internal nint XdndPosition { get; }
    internal nint XdndStatus { get; }
    internal nint XdndDrop { get; }
    internal nint XdndFinished { get; }
    internal nint XdndSelection { get; }
    internal nint XdndTypeList { get; }
    internal nint XdndActionCopy { get; }

    internal nint Manager { get; }
    internal nint NetSystemTray { get; }
    internal nint NetSystemTrayOpcode { get; }
    internal nint NetSystemTrayOrientation { get; }
    internal nint Xembed { get; }
    internal nint XembedInfo { get; }
}
