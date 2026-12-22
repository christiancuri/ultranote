namespace UltraNote.Bridge;

public enum NavigationAction
{
    /// <summary>Stays inside the editor bundle.</summary>
    Allow,

    /// <summary>Leaves the app: cancel the navigation and hand the URL to the host.</summary>
    OpenExternally,

    Cancel,
}

/// <summary>What the web view does with a navigation. <paramref name="Url"/> is set for <see cref="NavigationAction.OpenExternally"/>.</summary>
public sealed record NavigationDecision(NavigationAction Action, Uri? Url = null);

/// <summary>
/// Navigation is locked to the editor's origin. A link the user activated that points elsewhere goes to the host (default
/// browser); anything else is dropped.
/// </summary>
public static class NavigationPolicy
{
    public static NavigationDecision Decide(string? url, bool isLinkActivation)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return new(NavigationAction.Cancel);
        }

        if (IsEditorOrigin(parsed))
        {
            return new(NavigationAction.Allow);
        }

        return isLinkActivation && IsExternal(parsed) ? new(NavigationAction.OpenExternally, parsed) : new(NavigationAction.Cancel);
    }

    /// <summary>Validates the URL of an <c>openLink</c> message. Null when it must not be opened.</summary>
    public static Uri? ExternalUrl(string? text) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var url) && IsExternal(url) ? url : null;

    /// <summary>Scheme, host and port of the editor, without credentials.</summary>
    public static bool IsEditorOrigin(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.IsAbsoluteUri && url.Scheme == BridgeContract.Scheme && url.IsDefaultPort && url.UserInfo.Length == 0
            && string.Equals(url.Host, BridgeContract.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The schemes the host may be asked to open. Note content is untrusted input: <c>file:</c> and app-launching custom
    /// schemes never leave the editor. The editor's own origin exists nowhere else, so it is not opened either.
    /// </summary>
    private static bool IsExternal(Uri url) =>
        (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeMailto) && !IsEditorOrigin(url);
}
