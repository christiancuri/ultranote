using Microsoft.Web.WebView2.Core;

namespace UltraNote.App.Editing;

/// <summary>
/// The WebView2 browser process shared by the editor and the exports: one environment per app, with its data in the app data
/// folder. Use it from the UI thread. After the browser process died, the next <see cref="GetAsync"/> starts a new one.
/// </summary>
/// <param name="userDataFolder">Where WebView2 keeps its profile.</param>
/// <param name="language">Interface language of the browser parts (<c>pt-BR</c>), or null for the one of Windows.</param>
public sealed class WebViewEnvironment(string userDataFolder, string? language = null)
{
    public const string FolderName = "WebView2";

    private Task<CoreWebView2Environment>? _environment;

    /// <summary>The installed WebView2 version, or null when the runtime is missing.</summary>
    public static string? InstalledVersion
    {
        get
        {
            try
            {
                var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return string.IsNullOrEmpty(version) ? null : version;
            }
            catch (Exception exception) when (exception is IOException or System.Runtime.InteropServices.COMException)
            {
                return null;
            }
        }
    }

    public async Task<CoreWebView2Environment> GetAsync()
    {
        if (InstalledVersion is null)
        {
            throw new EditorException(EditorError.RuntimeMissing, "The WebView2 Runtime is not installed.");
        }

        var creation = _environment ??= CreateAsync();
        try
        {
            return await creation;
        }
        catch
        {
            if (ReferenceEquals(_environment, creation))
            {
                _environment = null;
            }

            throw;
        }
    }

    /// <summary>Forgets an environment whose browser process is gone.</summary>
    internal void Discard(CoreWebView2Environment environment)
    {
        if (_environment is { IsCompletedSuccessfully: true } current && ReferenceEquals(current.Result, environment))
        {
            _environment = null;
        }
    }

    private async Task<CoreWebView2Environment> CreateAsync()
    {
        Directory.CreateDirectory(userDataFolder);
        var options = new CoreWebView2EnvironmentOptions
        {
            // A crash dump of the page can hold note text: it is never sent anywhere.
            IsCustomCrashReportingEnabled = true,
        };
        if (language is not null)
        {
            options.Language = language;
        }

        var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, options);
        environment.BrowserProcessExited += (sender, _) => Discard(sender);
        return environment;
    }
}
