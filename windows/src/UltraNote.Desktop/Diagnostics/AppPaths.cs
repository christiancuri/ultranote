namespace UltraNote.Desktop.Diagnostics;

/// <summary>
/// Where the app keeps its data: <c>%LOCALAPPDATA%\UltraNote Data</c>. Not <c>%LOCALAPPDATA%\UltraNote</c>: Velopack empties the
/// install folder on update.
/// </summary>
public sealed record AppPaths(string DataRoot)
{
    public const string DataFolderName = "UltraNote Data";

    public string Logs => Path.Combine(DataRoot, "logs");

    public static AppPaths ForCurrentUser() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolderName));
}
