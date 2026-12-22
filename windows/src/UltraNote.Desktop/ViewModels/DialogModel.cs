namespace UltraNote.Desktop.ViewModels;

/// <summary>
/// A question on screen. The view shows it while the owner's <c>Dialog</c> holds it, and sets that to <c>null</c> when it is
/// cancelled.
/// </summary>
public abstract class DialogModel(string title, string acceptText, string cancelText) : ObservableObject
{
    public string Title { get; } = title;

    public string AcceptText { get; } = acceptText;

    public string CancelText { get; } = cancelText;

    /// <summary>Whether the accept button is enabled.</summary>
    public virtual bool CanAccept => true;

    /// <summary>The accept button: closes the dialog and does it.</summary>
    public abstract Task AcceptAsync();
}

/// <summary>A yes or no question before something that deletes. Cancel is the default button.</summary>
public sealed class ConfirmationModel(string title, string text, string acceptText, string cancelText, Func<Task> accept)
    : DialogModel(title, acceptText, cancelText)
{
    public string Text { get; } = text;

    public override Task AcceptAsync() => accept();
}
