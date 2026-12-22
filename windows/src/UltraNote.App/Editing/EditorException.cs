namespace UltraNote.App.Editing;

public enum EditorError
{
    /// <summary><see cref="EditorController.LoadAsync"/> was never called.</summary>
    NotLoaded,
    ReadyTimedOut,

    /// <summary>The page reported another mode than the one it was loaded in.</summary>
    ModeMismatch,
    LoadFailed,

    /// <summary>The WebView2 process died during the call, or the view was closed.</summary>
    ProcessTerminated,

    /// <summary>The WebView2 Runtime is not installed on this machine.</summary>
    RuntimeMissing,
    CallTimedOut,

    /// <summary>The JavaScript function threw, or its promise rejected.</summary>
    ScriptFailed,

    /// <summary>The function returned something the contract does not allow.</summary>
    UnexpectedResult,
}

/// <summary>A failed operation of the editor or the export view. The message is English, for logs.</summary>
public sealed class EditorException(EditorError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public EditorError Error { get; } = error;
}
