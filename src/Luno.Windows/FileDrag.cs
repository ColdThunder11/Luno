// Hand-written NativeAOT-compatible OLE DoDragDrop file drag source (IDataObject + IDropSource + IEnumFORMATETC).
// Zero reflection, zero built-in COM marshalling — uses fixed unmanaged vtables and [UnmanagedCallersOnly].

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.Windows.Interop;

namespace Luno.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct FORMATETC
{
    public ushort cfFormat;
    public nint ptd;
    public uint dwAspect;
    public int lindex;
    public uint tymed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct STGMEDIUM
{
    public uint tymed;
    public nint hGlobal;
    public nint pUnkForRelease;
}

internal static unsafe class Win32FileDrag
{
    private const uint DvAspectContent = 1;
    private const uint TymedHGlobal = 1;
    private const uint DataDirGet = 1;
    private const uint DropEffectCopy = 1;
    private const uint MkLButton = 0x0001;

    private const int S_OK = 0;
    private const int S_FALSE = 1;
    private const int DRAGDROP_S_DROP = 0x00040100;
    private const int DRAGDROP_S_CANCEL = 0x00040101;
    private const int DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_POINTER = unchecked((int)0x80004003);
    private const int E_NOTIMPL = unchecked((int)0x80004001);
    private const int E_INVALIDARG = unchecked((int)0x80070057);
    private const int E_OUTOFMEMORY = unchecked((int)0x8007000E);
    private const int DV_E_FORMATETC = unchecked((int)0x80040064);
    private const int OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003);

    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IID_IDropSource = new("00000121-0000-0000-C000-000000000046");
    private static readonly Guid IID_IDataObject = new("0000010E-0000-0000-C000-000000000046");
    private static readonly Guid IID_IEnumFORMATETC = new("00000103-0000-0000-C000-000000000046");

    private static readonly nint* DropSourceVtbl = BuildDropSourceVtbl();
    private static readonly nint* DataObjectVtbl = BuildDataObjectVtbl();
    private static readonly nint* EnumFormatVtbl = BuildEnumFormatVtbl();

    [StructLayout(LayoutKind.Sequential)]
    private struct DropSourceObj
    {
        public nint* Vtbl;
        public int RefCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataObjectObj
    {
        public nint* Vtbl;
        public int RefCount;
        public nint PathsHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnumFormatObj
    {
        public nint* Vtbl;
        public int RefCount;
        public int Index;
    }

    /// <summary>Starts a native Windows OLE copy drag for <paramref name="paths"/>.</summary>
    internal static bool BeginFileDrag(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0) return false;
        var list = new List<string>(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(paths[i])) list.Add(paths[i]);
        }
        if (list.Count == 0) return false;

        int oleHr = Win32.OleInitialize(null);
        // S_OK (0) or S_FALSE (1, already initialized STA) are both valid; RPC_E_CHANGED_MODE fails.
        if (oleHr < 0) return false;

        DataObjectObj* dataObj = CreateDataObject(list.ToArray());
        DropSourceObj* dropSrc = CreateDropSource();
        if (dataObj == null || dropSrc == null)
        {
            if (dataObj != null) ReleaseDataObject(dataObj);
            if (dropSrc != null) ReleaseDropSource(dropSrc);
            return false;
        }

        try
        {
            Win32.ReleaseCapture();
            uint effect = 0;
            int hr = Win32.DoDragDrop((nint)dataObj, (nint)dropSrc, DropEffectCopy, &effect);
            return hr == DRAGDROP_S_DROP || hr == DRAGDROP_S_CANCEL || effect != 0;
        }
        finally
        {
            ReleaseDataObject(dataObj);
            ReleaseDropSource(dropSrc);
        }
    }

    internal static nint CreateTestDataObject(string[] paths) => (nint)CreateDataObject(paths);
    internal static void ReleaseTestDataObject(nint ptr)
    {
        if (ptr != 0) ReleaseDataObject((DataObjectObj*)ptr);
    }

    internal static int QueryTestDataObject(nint ptr, FORMATETC* fmt) => QueryGetDataManaged(fmt);
    internal static int GetTestDataObject(nint ptr, FORMATETC* fmt, STGMEDIUM* med) => GetDataManaged((DataObjectObj*)ptr, fmt, med);

    private static DropSourceObj* CreateDropSource()
    {
        var obj = (DropSourceObj*)NativeMemory.Alloc((nuint)sizeof(DropSourceObj));
        obj->Vtbl = DropSourceVtbl;
        obj->RefCount = 1;
        return obj;
    }

    private static DataObjectObj* CreateDataObject(string[] paths)
    {
        var obj = (DataObjectObj*)NativeMemory.Alloc((nuint)sizeof(DataObjectObj));
        obj->Vtbl = DataObjectVtbl;
        obj->RefCount = 1;
        obj->PathsHandle = GCHandle.ToIntPtr(GCHandle.Alloc(paths));
        return obj;
    }

    private static EnumFormatObj* CreateEnumFormat(int index = 0)
    {
        var obj = (EnumFormatObj*)NativeMemory.Alloc((nuint)sizeof(EnumFormatObj));
        obj->Vtbl = EnumFormatVtbl;
        obj->RefCount = 1;
        obj->Index = index;
        return obj;
    }

    private static bool IsHDropFormat(FORMATETC* fmt) =>
        fmt != null
        && fmt->cfFormat == Win32Clipboard.CfHDrop
        && (fmt->dwAspect & DvAspectContent) != 0
        && (fmt->tymed & TymedHGlobal) != 0;

    // ── IDropSource vtable ──

    private static nint* BuildDropSourceVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(5 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<DropSourceObj*, Guid*, nint*, int>)&DropQueryInterface;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<DropSourceObj*, uint>)&DropAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<DropSourceObj*, uint>)&DropRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<DropSourceObj*, int, uint, int>)&DropQueryContinue;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<DropSourceObj*, uint, int>)&DropGiveFeedback;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DropQueryInterface(DropSourceObj* self, Guid* riid, nint* ppv)
    {
        if (ppv == null) return E_POINTER;
        if (*riid == IID_IUnknown || *riid == IID_IDropSource)
        {
            *ppv = (nint)self;
            Interlocked.Increment(ref self->RefCount);
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint DropAddRef(DropSourceObj* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint DropRelease(DropSourceObj* self) => ReleaseDropSource(self);

    private static uint ReleaseDropSource(DropSourceObj* self)
    {
        int r = Interlocked.Decrement(ref self->RefCount);
        if (r == 0) NativeMemory.Free(self);
        return (uint)r;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DropQueryContinue(DropSourceObj* self, int fEscapePressed, uint grfKeyState)
    {
        if (fEscapePressed != 0) return DRAGDROP_S_CANCEL;
        if ((grfKeyState & MkLButton) == 0) return DRAGDROP_S_DROP;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DropGiveFeedback(DropSourceObj* self, uint dwEffect) => DRAGDROP_S_USEDEFAULTCURSORS;

    // ── IDataObject vtable ──

    private static nint* BuildDataObjectVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(12 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, Guid*, nint*, int>)&DataQueryInterface;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, uint>)&DataAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, uint>)&DataRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, STGMEDIUM*, int>)&DataGetData;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, STGMEDIUM*, int>)&DataGetDataHere;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, int>)&DataQueryGetData;
        v[6] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, FORMATETC*, int>)&DataGetCanonicalFormatEtc;
        v[7] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, STGMEDIUM*, int, int>)&DataSetData;
        v[8] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, uint, nint*, int>)&DataEnumFormatEtc;
        v[9] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, FORMATETC*, uint, nint, uint*, int>)&DataDAdvise;
        v[10] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, uint, int>)&DataDUnadvise;
        v[11] = (nint)(delegate* unmanaged[Stdcall]<DataObjectObj*, nint*, int>)&DataEnumDAdvise;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataQueryInterface(DataObjectObj* self, Guid* riid, nint* ppv)
    {
        if (ppv == null) return E_POINTER;
        if (*riid == IID_IUnknown || *riid == IID_IDataObject)
        {
            *ppv = (nint)self;
            Interlocked.Increment(ref self->RefCount);
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint DataAddRef(DataObjectObj* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint DataRelease(DataObjectObj* self) => ReleaseDataObject(self);

    private static uint ReleaseDataObject(DataObjectObj* self)
    {
        int r = Interlocked.Decrement(ref self->RefCount);
        if (r == 0)
        {
            if (self->PathsHandle != 0)
            {
                GCHandle.FromIntPtr(self->PathsHandle).Free();
                self->PathsHandle = 0;
            }
            NativeMemory.Free(self);
        }
        return (uint)r;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataGetData(DataObjectObj* self, FORMATETC* pformatetcIn, STGMEDIUM* pmedium) =>
        GetDataManaged(self, pformatetcIn, pmedium);

    private static int GetDataManaged(DataObjectObj* self, FORMATETC* pformatetcIn, STGMEDIUM* pmedium)
    {
        if (pformatetcIn == null || pmedium == null) return E_INVALIDARG;
        *pmedium = default;
        if (!IsHDropFormat(pformatetcIn)) return DV_E_FORMATETC;

        if (self->PathsHandle == 0) return DV_E_FORMATETC;
        var paths = (string[])GCHandle.FromIntPtr(self->PathsHandle).Target!;
        nint hMem = Win32Clipboard.BuildDropFilesGlobal(paths);
        if (hMem == 0) return E_OUTOFMEMORY;

        pmedium->tymed = TymedHGlobal;
        pmedium->hGlobal = hMem;
        pmedium->pUnkForRelease = 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataGetDataHere(DataObjectObj* self, FORMATETC* pformatetc, STGMEDIUM* pmedium) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataQueryGetData(DataObjectObj* self, FORMATETC* pformatetc) => QueryGetDataManaged(pformatetc);

    private static int QueryGetDataManaged(FORMATETC* pformatetc) =>
        IsHDropFormat(pformatetc) ? S_OK : DV_E_FORMATETC;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataGetCanonicalFormatEtc(DataObjectObj* self, FORMATETC* pformatectIn, FORMATETC* pformatetcOut)
    {
        if (pformatetcOut == null) return E_INVALIDARG;
        *pformatetcOut = default;
        return E_NOTIMPL;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataSetData(DataObjectObj* self, FORMATETC* pformatetc, STGMEDIUM* pmedium, int fRelease) => E_NOTIMPL;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataEnumFormatEtc(DataObjectObj* self, uint dwDirection, nint* ppenumFormatEtc)
    {
        if (ppenumFormatEtc == null) return E_INVALIDARG;
        if (dwDirection != DataDirGet)
        {
            *ppenumFormatEtc = 0;
            return E_NOTIMPL;
        }
        *ppenumFormatEtc = (nint)CreateEnumFormat(0);
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataDAdvise(DataObjectObj* self, FORMATETC* pformatetc, uint advf, nint pAdvSink, uint* pdwConnection) =>
        OLE_E_ADVISENOTSUPPORTED;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataDUnadvise(DataObjectObj* self, uint dwConnection) => OLE_E_ADVISENOTSUPPORTED;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DataEnumDAdvise(DataObjectObj* self, nint* ppenumAdvise)
    {
        if (ppenumAdvise != null) *ppenumAdvise = 0;
        return OLE_E_ADVISENOTSUPPORTED;
    }

    // ── IEnumFORMATETC vtable ──

    private static nint* BuildEnumFormatVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(7 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, Guid*, nint*, int>)&EnumQueryInterface;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, uint>)&EnumAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, uint>)&EnumRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, uint, FORMATETC*, uint*, int>)&EnumNext;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, uint, int>)&EnumSkip;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, int>)&EnumReset;
        v[6] = (nint)(delegate* unmanaged[Stdcall]<EnumFormatObj*, nint*, int>)&EnumClone;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumQueryInterface(EnumFormatObj* self, Guid* riid, nint* ppv)
    {
        if (ppv == null) return E_POINTER;
        if (*riid == IID_IUnknown || *riid == IID_IEnumFORMATETC)
        {
            *ppv = (nint)self;
            Interlocked.Increment(ref self->RefCount);
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint EnumAddRef(EnumFormatObj* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint EnumRelease(EnumFormatObj* self)
    {
        int r = Interlocked.Decrement(ref self->RefCount);
        if (r == 0) NativeMemory.Free(self);
        return (uint)r;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumNext(EnumFormatObj* self, uint celt, FORMATETC* rgelt, uint* pceltFetched)
    {
        if (rgelt == null) return E_INVALIDARG;
        uint fetched = 0;
        if (celt > 0 && self->Index == 0)
        {
            rgelt[0] = new FORMATETC
            {
                cfFormat = (ushort)Win32Clipboard.CfHDrop,
                ptd = 0,
                dwAspect = DvAspectContent,
                lindex = -1,
                tymed = TymedHGlobal,
            };
            self->Index = 1;
            fetched = 1;
        }
        if (pceltFetched != null) *pceltFetched = fetched;
        return fetched == celt ? S_OK : S_FALSE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumSkip(EnumFormatObj* self, uint celt)
    {
        self->Index += (int)celt;
        return self->Index <= 1 ? S_OK : S_FALSE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumReset(EnumFormatObj* self)
    {
        self->Index = 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumClone(EnumFormatObj* self, nint* ppenum)
    {
        if (ppenum == null) return E_INVALIDARG;
        *ppenum = (nint)CreateEnumFormat(self->Index);
        return S_OK;
    }
}
