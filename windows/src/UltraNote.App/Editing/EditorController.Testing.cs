#if DEBUG
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace UltraNote.App.Editing;

// Hooks of the self-test (Debug builds only).
public sealed partial class EditorController
{
    internal async Task<JsonNode?> EvaluateAsync(string script)
    {
        await WaitUntilReadyAsync();
        return await _page!.EvaluateAsync(script, _configuration.CallTimeout);
    }

    /// <summary>Crashes the page's own process.</summary>
    internal async Task CrashPageAsync()
    {
        try
        {
            await _page!.DevToolsAsync("Page.crash", "{}", TimeSpan.FromSeconds(5));
        }
        catch (Exception exception) when (exception is EditorException or TimeoutException || EditorPage.IsHostFailure(exception))
        {
            // The answer dies with the process.
        }
    }

    /// <summary>Kills the browser process this app started, by its id.</summary>
    internal Task KillBrowserAsync()
    {
        using var browser = Process.GetProcessById((int)_page!.Core.BrowserProcessId);
        browser.Kill();
        return Task.CompletedTask;
    }
}
#endif
