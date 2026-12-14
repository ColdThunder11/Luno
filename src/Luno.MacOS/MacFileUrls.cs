using Luno.MacOS.Interop;

namespace Luno.MacOS;

/// <summary>File URLs shared by the clipboard and drag pasteboards. Call inside an autorelease pool.</summary>
internal static unsafe class MacFileUrls
{
    internal static string[] Read(nint pasteboard)
    {
        if (!ObjC.RespondsTo(pasteboard, "readObjectsForClasses:options:")) return [];
        nint classes = ObjC.SendNint(ObjC.GetClass("NSArray"), ObjC.Sel("arrayWithObject:"), ObjC.GetClass("NSURL"));
        nint urls = ObjC.SendNint(pasteboard, ObjC.Sel("readObjectsForClasses:options:"), classes, 0);
        if (urls == 0) return [];
        var paths = new List<string>();
        nint count = ObjC.CFArrayGetCount(urls);
        for (nint i = 0; i < count; i++)
        {
            nint url = ObjC.CFArrayGetValueAtIndex(urls, i);
            if (ObjC.SendBool(url, ObjC.Sel("isFileURL")) == 0) continue;
            string path = ObjC.ReadNSString(ObjC.SendNint(url, ObjC.Sel("path")));
            if (Path.IsPathFullyQualified(path)) paths.Add(path);
        }
        return paths.ToArray();
    }

    internal static nint Create(string path) =>
        Path.IsPathFullyQualified(path) && !path.Contains('\0')
            ? ObjC.SendNint(ObjC.GetClass("NSURL"), ObjC.Sel("fileURLWithPath:"), ObjC.NSString(path))
            : 0;

    internal static bool Write(nint pasteboard, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || !ObjC.RespondsTo(pasteboard, "writeObjects:")) return false;
        nint urls = ObjC.SendNint(ObjC.GetClass("NSMutableArray"), ObjC.Sel("array"));
        foreach (string path in paths)
        {
            nint url = Create(path);
            if (url == 0) return false;
            ObjC.SendVoid(urls, ObjC.Sel("addObject:"), url);
        }
        ObjC.SendNint(pasteboard, ObjC.Sel("clearContents"));
        return ObjC.SendBool(pasteboard, ObjC.Sel("writeObjects:"), urls) != 0;
    }
}
