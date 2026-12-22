using System.Diagnostics;
using UltraNote.Bridge;
using Windows.System;

namespace UltraNote.App.Editing;

// What the page tells the app.
public sealed partial class EditorController
{
    private long _lastRevision;

    /// <summary>A page that came back counts from 1 again; revisions given to the app only ever grow.</summary>
    private long _revisionOffset;

    /// <summary>Debounced autosave from the page, 300 ms after the last edit.</summary>
    public event Action<ContentChangedMessage>? ContentChanged;

    /// <summary>The page reported an edit whose text could not be read. The argument is the id of the note on screen.</summary>
    public event Action<string>? UnreadableEdit;

    /// <summary>
    /// One of <see cref="Configuration.Shortcuts"/> was pressed while the page had focus; the argument is
    /// <see cref="AppShortcut.Id"/>.
    /// </summary>
    public event Action<string>? ShortcutPressed;

    /// <summary>
    /// Image files dropped from Explorer, with the point in view units. Store them and insert each with
    /// <see cref="InsertImageAsync"/>.
    /// </summary>
    public event Action<IReadOnlyList<string>, EditorPoint>? ImageFilesDropped;

    /// <summary><c>aiAsk</c>: a request from the AI panel (answer with <see cref="SendAIEventAsync"/>).</summary>
    public event Action<AIAskMessage>? AIAsk;

    /// <summary><c>aiCancel</c>: stop the request with this id.</summary>
    public event Action<string>? AICancel;

    /// <summary><c>aiReset</c>: the AI panel closed; forget the conversation.</summary>
    public event Action? AIReset;

    /// <summary><c>aiOpenSettings</c>: open Settings on the AI tab.</summary>
    public event Action? AIOpenSettings;

    /// <summary>A page-side log line.</summary>
    public event Action<LogMessage>? PageLog;

    /// <summary>A host-side problem worth seeing during development: a dropped message, a refused link, a file not served.</summary>
    public event Action<string>? Diagnostic;

    /// <summary>Store a pasted image, return its <c>attachments/&lt;file&gt;</c> path. An exception rejects the page's promise.</summary>
    public Func<SaveAttachmentMessage, Task<string>>? SaveAttachment { get; set; }

    /// <summary>Let the user choose an image and store it; null when cancelled.</summary>
    public Func<Task<string?>>? PickImage { get; set; }

    /// <summary>A link that leaves the app (<c>http</c>, <c>https</c> or <c>mailto</c> only). Default: the default browser.</summary>
    public Action<Uri> OpenLink { get; set; } = url => _ = Launcher.LaunchUriAsync(url);

    private async Task<string?> ReceiveAsync(EditorMessage message)
    {
        switch (message)
        {
            case ContentChangedMessage change:
                _lastRevision = _revisionOffset + change.Revision;
                if (_note?.Id == change.NoteId)
                {
                    _note = (change.NoteId, change.Markdown);
                }

                ContentChanged?.Invoke(change with { Revision = _lastRevision });
                return null;
            case OpenLinkMessage link:
                if (NavigationPolicy.ExternalUrl(link.Url) is { } url)
                {
                    OpenLink(url);
                }
                else
                {
                    Diagnose($"refused to open {link.Url}");
                }

                return null;
            case SaveAttachmentMessage image:
                return AttachmentReply.Json(await (SaveAttachment ?? throw Unhandled(message))(image));
            case PickImageMessage:
                return await (PickImage ?? throw Unhandled(message))() is { } path ? AttachmentReply.Json(path) : null;
            case LogMessage line:
                PageLog?.Invoke(line);
                return null;
            case AIAskMessage ask:
                AIAsk?.Invoke(ask);
                return null;
            case AICancelMessage cancel:
                AICancel?.Invoke(cancel.RequestId);
                return null;
            case AIResetMessage:
                AIReset?.Invoke();
                return null;
            case AIOpenSettingsMessage:
                AIOpenSettings?.Invoke();
                return null;
            default:
                return null;
        }
    }

    private static InvalidOperationException Unhandled(EditorMessage message) => new($"This editor view does not handle {message.Type}.");

    private void OnUnreadable(string? type)
    {
        if (type == ContentChangedMessage.TypeName && _note is { } note)
        {
            UnreadableEdit?.Invoke(note.Id);
        }
    }

    private void OnShortcut(string id) => ShortcutPressed?.Invoke(id);

    private void OnImagesDropped(IReadOnlyList<string> files, EditorPoint point) => ImageFilesDropped?.Invoke(files, point);

    private void Diagnose(string message)
    {
        Debug.WriteLine("editor-host: " + message);
        Diagnostic?.Invoke(message);
    }

#if DEBUG
    private void MenuLog(string message) => Diagnose(message);
#else
    private static Action<string>? MenuLog => null;
#endif
}
