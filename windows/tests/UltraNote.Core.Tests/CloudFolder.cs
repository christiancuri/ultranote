using System.Runtime.InteropServices;

namespace UltraNote.Core.Tests;

/// <summary>
/// A sync root of the Windows cloud files API, which OneDrive uses, with online-only files. No provider is connected, so
/// reading one fails instead of downloading it.
/// </summary>
internal sealed unsafe partial class CloudFolder : IDisposable
{
    private readonly string _root;

    public CloudFolder(string root)
    {
        _root = root;
        fixed (char* name = "UltraNoteTests", version = "1")
        {
            var registration = new SyncRegistration
            {
                StructSize = (uint)sizeof(SyncRegistration),
                ProviderName = name,
                ProviderVersion = version,
                ProviderId = Guid.NewGuid(),
            };
            var policies = new SyncPolicies
            {
                StructSize = (uint)sizeof(SyncPolicies),
                HydrationPrimary = 2, // CF_HYDRATION_POLICY_FULL
                PopulationPrimary = 3, // CF_POPULATION_POLICY_ALWAYS_FULL
            };
            Marshal.ThrowExceptionForHR(CfRegisterSyncRoot(root, &registration, &policies, 0));
        }
    }

    /// <summary>Creates an online-only file, or a folder when <paramref name="size"/> is <c>null</c>.</summary>
    public void Add(string folder, string name, long? size)
    {
        var identity = 1L;
        var now = DateTime.UtcNow.ToFileTimeUtc();
        fixed (char* relative = name)
        {
            var info = new PlaceholderInfo
            {
                RelativeFileName = relative,
                CreationTime = now,
                LastAccessTime = now,
                LastWriteTime = now,
                ChangeTime = now,
                FileAttributes = (uint)(size is null ? FileAttributes.Directory : FileAttributes.Normal),
                FileSize = size ?? 0,
                FileIdentity = &identity,
                FileIdentityLength = sizeof(long),
                Flags = 1 | 2, // No on-demand population, in sync.
            };
            Marshal.ThrowExceptionForHR(CfCreatePlaceholders(folder, &info, 1, 0, out _));
            Marshal.ThrowExceptionForHR(info.Result);
        }
    }

    public void Dispose() => Marshal.ThrowExceptionForHR(CfUnregisterSyncRoot(_root));

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CfRegisterSyncRoot(string path, SyncRegistration* registration, SyncPolicies* policies, uint flags);

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CfUnregisterSyncRoot(string path);

    [LibraryImport("cldapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CfCreatePlaceholders(string folder, PlaceholderInfo* infos, uint count, uint flags, out uint processed);

    [StructLayout(LayoutKind.Sequential)]
    private struct SyncRegistration
    {
        public uint StructSize;
        public char* ProviderName;
        public char* ProviderVersion;
        public void* SyncRootIdentity;
        public uint SyncRootIdentityLength;
        public void* FileIdentity;
        public uint FileIdentityLength;
        public Guid ProviderId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SyncPolicies
    {
        public uint StructSize;
        public ushort HydrationPrimary;
        public ushort HydrationModifier;
        public ushort PopulationPrimary;
        public ushort PopulationModifier;
        public uint InSync;
        public uint HardLink;
        public uint PlaceholderManagement;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PlaceholderInfo
    {
        public char* RelativeFileName;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
        public long FileSize;
        public void* FileIdentity;
        public uint FileIdentityLength;
        public uint Flags;
        public int Result;
        public long CreateUsn;
    }
}
