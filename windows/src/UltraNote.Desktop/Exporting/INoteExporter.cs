namespace UltraNote.Desktop.Exporting;

public enum ExportKind
{
    /// <summary>Pages of the region's paper size.</summary>
    PaginatedPdf,

    /// <summary>The whole note on one tall page.</summary>
    ContinuousPdf,
    Png,
    Text,
    Markdown,
}

/// <summary>Why a note could not be rendered.</summary>
public enum ExportFailure
{
    Unknown,
    Busy,
    Pdf,
    ImageTooTall,
    ImageTooLarge,
    Image,
}

/// <summary>Thrown by an <see cref="INoteExporter"/>. The message is for logs; the app words the reason.</summary>
public sealed class ExportFailedException(ExportFailure reason, string message, Exception? inner = null) : Exception(message, inner)
{
    public ExportFailure Reason { get; } = reason;
}

/// <summary>
/// Renders notes in the hidden export view, never in the editor the user is typing in. The view implements it; UI thread only.
/// </summary>
public interface INoteExporter
{
    /// <summary>The bytes of the file. Not called for <see cref="ExportKind.Markdown"/>, which needs no rendering.</summary>
    Task<byte[]> RenderAsync(ExportKind kind, string markdown);

    /// <summary>Lays the note out like the paginated PDF and opens the print dialog.</summary>
    Task PrintAsync(string markdown);
}
