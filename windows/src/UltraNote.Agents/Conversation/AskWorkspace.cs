namespace UltraNote.Agents;

/// <summary>
/// The dedicated working directory of the CLI children. It stays empty, so a model confined to its working directory can
/// read nothing.
/// </summary>
public sealed record AskWorkspace(string Directory)
{
    /// <summary><c>%LOCALAPPDATA%\UltraNote Data\AIWorkspace</c>.</summary>
    public static AskWorkspace Standard => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltraNote Data", "AIWorkspace"));

    /// <summary>Creates the directory if needed.</summary>
    public void Prepare() => System.IO.Directory.CreateDirectory(Directory);
}
