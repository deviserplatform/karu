using System.Runtime.InteropServices;

namespace Karu.Model.Themes;

/// <summary>Answers "is this path a regular file?" on Unix without opening it, so a FIFO, device or socket named <c>theme.css</c>
/// can be refused before any call that could block. .NET's portable file API (<c>FileAttributes</c>, <c>UnixFileMode</c>) cannot
/// tell a regular file from those, and <c>CanSeek</c> cannot either (devices seek), so this uses one path-based, no-follow system
/// call per platform whose ABI is a documented, architecture-independent contract:
/// <list type="bullet">
/// <item><b>Linux</b>: <c>statx(AT_FDCWD, path, AT_SYMLINK_NOFOLLOW, STATX_TYPE, &amp;buf)</c> (Linux 4.11, glibc 2.28). <c>struct statx</c> is
/// the same on every architecture (include/uapi/linux/stat.h): 256 bytes, <c>stx_mask</c> u32 at offset 0, <c>stx_mode</c> u16 at
/// offset 28; <c>S_IFMT</c> 0170000, <c>S_IFREG</c> 0100000; <c>AT_FDCWD</c> -100, <c>AT_SYMLINK_NOFOLLOW</c> 0x100, <c>STATX_TYPE</c> 1.</item>
/// <item><b>macOS</b>: <c>getattrlist(path, &amp;attrlist, buf, size, FSOPT_NOFOLLOW)</c> asking <c>ATTR_CMN_OBJTYPE</c> (XNU bsd/sys/attr.h):
/// <c>struct attrlist</c> is 24 bytes (u16 bitmapcount = 5, u16 reserved, then five u32 groups; commonattr at offset 4 = 0x8), the reply
/// is u32 length then u32 <c>fsobj_type_t</c> (<c>enum vtype</c>, <c>VREG</c> = 1 in bsd/sys/vnode.h). This avoids <c>struct stat</c>,
/// whose layout differs between the legacy and 64-bit-inode ABIs. <c>FSOPT_NOFOLLOW</c> = 1.</item>
/// </list>
/// Any other Unix, a libc without the entry point, or a failing call is answered "cannot tell", which the reader reports as
/// <c>unreadable</c> (fail closed). Windows never calls this: its regular files are checked with the portable attributes.</summary>
static class ThemeFileKind
{
    public enum Kind { Regular, NotRegular, Missing, Unknown }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    static extern int Statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] buffer);

    [DllImport("libc", EntryPoint = "getattrlist", SetLastError = true)]
    static extern int GetAttrList([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte[] attrList, byte[] buffer, nuint size, nuint options);

    const int ENOENT = 2, ENOTDIR = 20; // identical on Linux and macOS

    /// <summary>Classifies the final path component without following a symbolic link and without opening it.</summary>
    public static Kind Of(string path)
    {
        try
        {
            if (OperatingSystem.IsLinux()) return LinuxKind(path);
            if (OperatingSystem.IsMacOS()) return MacKind(path);
            return Kind.Unknown;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or ArgumentException)
        {
            return Kind.Unknown;
        }
    }

    static Kind LinuxKind(string path)
    {
        const int AtFdcwd = -100, AtSymlinkNoFollow = 0x100;
        const uint StatxType = 1;
        const int ModeOffset = 28;
        const int SIfmt = 0xF000, SIfreg = 0x8000;
        var buf = new byte[256];
        if (Statx(AtFdcwd, path, AtSymlinkNoFollow, StatxType, buf) != 0) return Failure(Marshal.GetLastWin32Error());
        if ((BitConverter.ToUInt32(buf, 0) & StatxType) == 0) return Kind.Unknown; // the file system did not report the type
        var mode = BitConverter.ToUInt16(buf, ModeOffset);
        return (mode & SIfmt) == SIfreg ? Kind.Regular : Kind.NotRegular;
    }

    static Kind MacKind(string path)
    {
        const uint FsoptNoFollow = 1;
        const uint AttrCmnObjType = 0x8;
        const uint Vreg = 1;
        var list = new byte[24];
        BitConverter.TryWriteBytes(list.AsSpan(0, 2), (ushort)5); // ATTR_BIT_MAP_COUNT
        BitConverter.TryWriteBytes(list.AsSpan(4, 4), AttrCmnObjType);
        var buf = new byte[16];
        if (GetAttrList(path, list, buf, (nuint)buf.Length, (nuint)FsoptNoFollow) != 0) return Failure(Marshal.GetLastWin32Error());
        if (BitConverter.ToUInt32(buf, 0) < 8) return Kind.Unknown;
        return BitConverter.ToUInt32(buf, 4) == Vreg ? Kind.Regular : Kind.NotRegular;
    }

    static Kind Failure(int errno) => errno is ENOENT or ENOTDIR ? Kind.Missing : Kind.Unknown;
}
