using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace UltraNote.Core;

/// <summary>
/// The atomic replace of NTFS with POSIX semantics. Unlike <see cref="File.Move(string, string, bool)"/>, it works while a sync
/// tool or a scanner has the old file open with delete sharing: that program goes on reading the old bytes.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsRename
{
    private const uint DeleteAccess = 0x10000, OpenExisting = 3, OpenReparsePoint = 0x200000;
    private const int FileRenameInfoEx = 22;
    private const uint ReplaceIfExists = 1, PosixSemantics = 2;

    /// <summary>Renames <paramref name="source"/> over <paramref name="destination"/>; both are full paths on one volume.</summary>
    public static void Replace(string source, string destination)
    {
        if (TryReplace(source, destination))
        {
            return;
        }
        // Not every volume knows it (FAT, network shares): the older call decides there. When the reason was another one, it
        // fails too, with the usual exception.
        File.Move(source, destination, overwrite: true);
    }

    private static bool TryReplace(string source, string destination)
    {
        using var file = CreateFile(
            Extended(source), DeleteAccess, FileShare.ReadWrite | FileShare.Delete, 0, OpenExisting, OpenReparsePoint, 0);
        if (file.IsInvalid)
        {
            return false;
        }
        var name = Extended(destination);
        var nameOffset = (2 * sizeof(nint)) + sizeof(uint); // Flags (padded), RootDirectory and FileNameLength come first.
        var size = nameOffset + ((name.Length + 1) * sizeof(char));
        var info = (RenameInfo*)NativeMemory.AllocZeroed((nuint)Math.Max(size, sizeof(RenameInfo)));
        try
        {
            info->Flags = ReplaceIfExists | PosixSemantics;
            info->FileNameLength = (uint)(name.Length * sizeof(char));
            name.CopyTo(new Span<char>((byte*)info + nameOffset, name.Length));
            return SetFileInformationByHandle(file, FileRenameInfoEx, info, (uint)size);
        }
        finally
        {
            NativeMemory.Free(info);
        }
    }

    /// <summary>The form of a full path that has no length limit.</summary>
    private static string Extended(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(
        string path, uint access, FileShare share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int kind, RenameInfo* info, uint size);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RenameInfo
    {
        public uint Flags;
        public nint RootDirectory;
        public uint FileNameLength;
        public char FileName;
    }
}
