using System.Text.Json.Nodes;
using UltraNote.App.Editing;
using UltraNote.Bridge;

namespace UltraNote.App.Exporting;

/// <summary>
/// A layout of the export page with an exact width and pixel ratio, independent of the display. Disposing puts the page back.
/// </summary>
internal sealed class FixedLayout : IAsyncDisposable
{
    private const string StyleId = "ultranote-continuous";

    private readonly EditorPage _page;
    private readonly double _width;
    private readonly double _scale;
    private readonly TimeSpan _timeout;

    private FixedLayout(EditorPage page, double width, double scale, TimeSpan timeout) =>
        (_page, _width, _scale, _timeout) = (page, width, scale, timeout);

    public static async Task<FixedLayout> StartAsync(EditorPage page, double width, double scale, TimeSpan timeout)
    {
        var layout = new FixedLayout(page, width, scale, timeout);
        await layout.ResizeAsync(1);
        return layout;
    }

    /// <summary>
    /// Prints with the page's styles for the screen and without margins: the page's own <c>@page</c> margins win over the ones
    /// of the print settings, and a minimum height of one page (<c>100vh</c>) would start a second one.
    /// </summary>
    public async Task PrintAsOnScreenAsync()
    {
        await SendAsync("Emulation.setEmulatedMedia", new JsonObject { ["media"] = "screen" });
        await _page.EvaluateAsync(
            $"void document.head.insertAdjacentHTML('beforeend', '<style id=\"{StyleId}\">@page {{ margin: 0 }} .editor-root {{ min-height: 0 }}</style>')", _timeout);
    }

    /// <summary>
    /// The height of the document in CSS pixels, which the view then gets. It is measured in a view 1 px high, so that heights
    /// relative to the view (<c>100vh</c>) do not count.
    /// </summary>
    public async Task<int> FitHeightAsync()
    {
        await ResizeAsync(1);
        await SettleAsync();
        var value = await _page.EvaluateAsync(
            "Math.ceil(Math.max(document.documentElement.scrollHeight, document.body.scrollHeight))", _timeout);
        var height = Math.Max(1, value is JsonValue number && number.TryGetValue(out int pixels) ? pixels : 1);
        // Taller views than a screen are only needed for `vh`, which the export does not use past this point.
        await ResizeAsync(Math.Min(height, 2000));
        await SettleAsync();
        return height;
    }

    /// <summary>A PNG of the full width from <paramref name="top"/>, in CSS pixels.</summary>
    public async Task<byte[]> CaptureAsync(double top, double height)
    {
        var parameters = new JsonObject
        {
            ["format"] = "png",
            ["captureBeyondViewport"] = true,
            ["clip"] = new JsonObject { ["x"] = 0, ["y"] = top, ["width"] = _width, ["height"] = height, ["scale"] = 1 },
        };
        var answer = JsonNode.Parse(await _page.DevToolsAsync("Page.captureScreenshot", parameters.ToJsonString(), _timeout));
        return Convert.FromBase64String((string?)answer?["data"] ?? string.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _page.EvaluateAsync($"void document.getElementById('{StyleId}')?.remove()", _timeout);
            await SendAsync("Emulation.setEmulatedMedia", new JsonObject { ["media"] = string.Empty });
            await SendAsync("Emulation.clearDeviceMetricsOverride", []);
        }
        catch (Exception exception) when (exception is EditorException or TimeoutException or ScriptException || EditorPage.IsHostFailure(exception))
        {
            // The page is gone or stuck; the next export notices.
        }
    }

    private Task<string> ResizeAsync(int height) => SendAsync("Emulation.setDeviceMetricsOverride", new JsonObject
    {
        ["width"] = (int)_width,
        ["height"] = height,
        ["deviceScaleFactor"] = _scale,
        ["mobile"] = false,
    });

    /// <summary>Timer ticks rather than frames: a page nobody sees may not get any.</summary>
    private Task<JsonNode?> SettleAsync() => _page.EvaluateAsync(
        "new Promise((done) => setTimeout(() => { void document.body.offsetHeight; setTimeout(() => done(null), 30) }, 30))", _timeout);

    private Task<string> SendAsync(string method, JsonObject parameters) => _page.DevToolsAsync(method, parameters.ToJsonString(), _timeout);
}
