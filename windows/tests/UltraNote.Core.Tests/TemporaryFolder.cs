using System.Text;

namespace UltraNote.Core.Tests;

/// <summary>A fresh folder under the system temporary directory, one per test.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    public TemporaryFolder() => Directory.CreateDirectory(Root);

    public string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"UltraNoteCoreTests-{Guid.NewGuid():N}");

    public string Path(string relative) => System.IO.Path.Combine(Root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public void Write(string relative, string text) => File.WriteAllBytes(Path(relative), Encoding.UTF8.GetBytes(text));

    public string Read(string relative) => Encoding.UTF8.GetString(File.ReadAllBytes(Path(relative)));

    public void MakeDirectory(string relative) => Directory.CreateDirectory(Path(relative));

    public bool Exists(string relative) => System.IO.Path.Exists(Path(relative));

    /// <summary>The names at the top level, sorted.</summary>
    public string[] Names() => [.. new DirectoryInfo(Root).EnumerateFileSystemInfos().Select(entry => entry.Name).Order(StringComparer.Ordinal)];

    /// <summary>Removes only this test's own uniquely named folder, without following links.</summary>
    public void Dispose() => NoteFiles.DeleteTree(new DirectoryInfo(Root));
}

/// <summary>A test of NTFS or Windows sharing behavior: skipped elsewhere.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Needs Windows: NTFS attributes, junctions, cloud files or file sharing.";
        }
    }
}
