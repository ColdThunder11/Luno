// The C library is called through source-generated imports for what the base
// class library has no way to do: waiting on file descriptors the runtime does
// not own, and the System V shared memory that MIT-SHM takes.

using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>A file descriptor poll waits on.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    /// <summary>The descriptor, or negative to ignore the entry.</summary>
    public int Fd;

    /// <summary>What to wait for: bits of <see cref="PollEvents"/>.</summary>
    public short Events;
    public short Revents;
}

internal static class PollEvents
{
    public const short In = 0x001;
    public const short Hup = 0x010;
}

/// <summary>What a shared memory control call does.</summary>
internal static class ShmControl
{
    /// <summary>Marks the segment to go away once nothing maps it any more.</summary>
    public const int RemoveId = 0;
}

internal static class PipeFlags
{
    /// <summary>Close the descriptors in children the process spawns.</summary>
    public const int CloseOnExec = 0x80000;

    /// <summary>Never wait to write: a wake whose byte does not fit has one
    /// waiting already, and a thread that wakes the loop must not wait for it.</summary>
    public const int NonBlocking = 0x800;
}

/// <summary>What setlocale names the category of a locale for.</summary>
internal static class LocaleCategory
{
    public const int CharacterType = 0;
}

internal static unsafe partial class LibC
{
    // glibc names its C library libc.so.6, musl (Alpine) libc.so. The imports
    // name "libc", and this picks the library.
    private static readonly string[] Names = ["libc.so.6", "libc.so"];

    static LibC()
    {
        NativeLibrary.SetDllImportResolver(typeof(LibC).Assembly, static (name, _, _) =>
        {
            if (name != "libc")
            {
                return 0;
            }
            foreach (string soname in Names)
            {
                if (NativeLibrary.TryLoad(soname, out nint handle))
                {
                    return handle;
                }
            }
            return 0;
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DescriptorPair
    {
        public int Read;
        public int Write;
    }

    /// <summary>Waits for the descriptors, at most timeout milliseconds: a
    /// negative timeout waits until one is ready. Returns how many are, or -1.</summary>
    [LibraryImport("libc", EntryPoint = "poll")]
    internal static partial int Poll(PollFd* fds, nuint count, int timeout);

    [LibraryImport("libc", EntryPoint = "pipe2")]
    private static partial int MakePipe(DescriptorPair* fds, int flags);

    [LibraryImport("libc", EntryPoint = "read")]
    internal static partial nint ReadFd(int fd, void* buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "write")]
    internal static partial nint WriteFd(int fd, void* buffer, nuint count);

    [LibraryImport("libc", EntryPoint = "close")]
    internal static partial int CloseFd(int fd);

    [LibraryImport("libc", EntryPoint = "shmget")]
    internal static partial int ShmGet(int key, nuint size, int flags);

    [LibraryImport("libc", EntryPoint = "shmat")]
    internal static partial void* ShmAt(int id, void* address, int flags);

    [LibraryImport("libc", EntryPoint = "shmdt")]
    internal static partial int ShmDt(void* address);

    [LibraryImport("libc", EntryPoint = "shmctl")]
    internal static partial int ShmControl(int id, int command, void* buffer);

    [LibraryImport("libc", EntryPoint = "setlocale")]
    internal static partial nint SetLocale(int category, byte* locale);

    [LibraryImport("libc", EntryPoint = "getpid")]
    internal static partial int GetPid();

    /// <summary>Makes the pipe that wakes the event loop: null when the system
    /// has no descriptors left.</summary>
    internal static DescriptorPair? MakeWakePipe()
    {
        DescriptorPair pair = default;
        return MakePipe(&pair, PipeFlags.CloseOnExec | PipeFlags.NonBlocking) == 0 ? pair : null;
    }

    /// <summary>Reads what the wake pipe holds, without blocking.</summary>
    internal static void Drain(int fd)
    {
        byte* scratch = stackalloc byte[256];
        while (ReadFd(fd, scratch, 256) > 0)
        {
        }
    }

    /// <summary>Puts a byte in the wake pipe, for the loop to find when it waits.</summary>
    internal static void Wake(int fd)
    {
        byte one = 1;
        _ = WriteFd(fd, &one, 1);
    }
}
