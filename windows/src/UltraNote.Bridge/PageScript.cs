using System.Text.Json;
using System.Text.Json.Nodes;

namespace UltraNote.Bridge;

/// <summary>
/// The script injected before the page's own scripts. It provides the message handler WebKit has on macOS
/// (<c>window.webkit.messageHandlers.ultranote</c>, with a promise per message) over WebView2's one-way messages, and forwards
/// the app's shortcuts.
/// </summary>
public static class PageScript
{
    private const string Template = """
        (() => {
          if (window !== window.top || location.origin !== __ORIGIN__) return;
          const channel = window.chrome.webview;
          const pending = new Map();
          let last = 0;
          channel.addEventListener('message', (event) => {
            const { id, reply, error } = event.data ?? {};
            const waiting = pending.get(id);
            if (!waiting) return;
            pending.delete(id);
            if (typeof error === 'string') waiting.reject(new Error(error));
            else waiting.resolve(reply ?? null);
          });
          const postMessage = (body) => new Promise((resolve, reject) => {
            const id = ++last;
            pending.set(id, { resolve, reject });
            channel.postMessage({ id, body });
          });
          window.webkit = { messageHandlers: { __HANDLER__: { postMessage } } };

          const shortcuts = __SHORTCUTS__;
          const matches = (event, shortcut) => {
            if (event.ctrlKey !== shortcut.ctrl || event.shiftKey !== shortcut.shift || event.altKey !== shortcut.alt) return false;
            if (event.key.toLowerCase() === shortcut.key.toLowerCase()) return true;
            // A layout without Latin letters: use the key's position.
            return /^[a-z]$/.test(shortcut.key) && !/^[a-z]$/i.test(event.key) && event.code === 'Key' + shortcut.key.toUpperCase();
          };
          window.addEventListener('keydown', (event) => {
            if (event.isComposing || event.metaKey || event.getModifierState('AltGraph')) return;
            const shortcut = shortcuts.find((candidate) => matches(event, candidate));
            if (!shortcut) return;
            event.preventDefault();
            event.stopImmediatePropagation();
            if (!event.repeat) channel.postMessage({ shortcut: shortcut.id });
          }, true);
        })();
        """;

    public static string Build(IEnumerable<AppShortcut> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        return Template
            .Replace("__ORIGIN__", JsonSerializer.Serialize(BridgeContract.Origin.TrimEnd('/')), StringComparison.Ordinal)
            .Replace("__HANDLER__", BridgeContract.MessageHandlerName, StringComparison.Ordinal)
            .Replace("__SHORTCUTS__", new JsonArray([.. shortcuts.Select(shortcut => shortcut.Json())]).ToJsonString(), StringComparison.Ordinal);
    }
}

/// <summary>
/// What <see cref="PageScript"/> posts: a bridge message (<see cref="Id"/> and <see cref="Body"/>, the envelope as JSON text) or
/// an app shortcut.
/// </summary>
public sealed record PageMessage(long Id, string? Body, string? Shortcut)
{
    /// <summary>Null for anything the script does not send.</summary>
    public static PageMessage? Parse(string json)
    {
        JsonObject? members;
        try
        {
            members = JsonNode.Parse(json) as JsonObject;
            if (BridgeJson.AsString(members?["shortcut"]) is { } shortcut)
            {
                return new PageMessage(0, null, shortcut);
            }
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }

        return BridgeJson.AsNumber(members?["id"]) is { } id && BridgeJson.AsString(members?["body"]) is { } body
            ? new PageMessage((long)id, body, null)
            : null;
    }

    /// <summary>Resolves the page's promise with a JSON text or null.</summary>
    public static string Reply(long id, string? reply) =>
        new JsonObject { ["id"] = id, ["reply"] = reply }.ToJsonString();

    /// <summary>Rejects the page's promise.</summary>
    public static string Rejection(long id, string error) =>
        new JsonObject { ["id"] = id, ["error"] = error }.ToJsonString();
}

/// <summary>A JavaScript function that threw, or whose promise was rejected.</summary>
public sealed class ScriptException(string message) : Exception(message);

/// <summary>Reads what <c>Runtime.evaluate</c> answers.</summary>
public static class ScriptResult
{
    /// <summary>The parameters that run <paramref name="expression"/>, await its promise and return its value as JSON.</summary>
    public static string Request(string expression) => new JsonObject
    {
        ["expression"] = expression,
        ["awaitPromise"] = true,
        ["returnByValue"] = true,
    }.ToJsonString();

    /// <summary>The value (null for null and undefined). Throws <see cref="ScriptException"/> for a JavaScript error.</summary>
    public static JsonNode? Parse(string json)
    {
        JsonNode? answer;
        try
        {
            answer = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new ScriptException("unreadable result: " + exception.Message);
        }

        if (answer?["exceptionDetails"] is { } details)
        {
            var message = BridgeJson.AsString(details["exception"]?["description"])
                ?? BridgeJson.AsString(details["exception"]?["value"])
                ?? BridgeJson.AsString(details["text"])
                ?? "unknown error";
            // The description carries the stack: the first line is the message.
            throw new ScriptException(message.Split('\n')[0]);
        }

        var value = answer?["result"]?["value"];
        return value?.DeepClone();
    }
}
