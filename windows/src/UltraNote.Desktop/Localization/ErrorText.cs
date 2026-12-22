using UltraNote.Core;
using UltraNote.Desktop.Exporting;

namespace UltraNote.Desktop.Localization;

/// <summary>Words an error for the user. Exception messages are for logs and never shown.</summary>
public static class ErrorText
{
    public static string For(Exception error, Strings strings)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return error switch
        {
            NoteNotFoundException note => strings.Format(StringKey.ErrorNoteNotFound, NotePath.Stem(note.Path)),
            FolderNotFoundException folder => strings.Format(StringKey.ErrorFolderNotFound, folder.Path),
            InvalidNotePathException path => strings.Format(StringKey.ErrorInvalidPath, path.Path),
            InvalidMoveException move => strings.Format(StringKey.ErrorInvalidMove, NotePath.Stem(NotePath.Name(move.Path))),
            NoteFileBusyException busy => strings.Format(StringKey.ErrorFileBusy, Path.GetFileName(busy.Path)),
            AttachmentException attachment => For(attachment, strings),
            ExportFailedException export => strings[For(export.Reason)],
            UnauthorizedAccessException => strings[StringKey.ErrorAccessDenied],
            IOException io => strings[IsDiskFull(io) ? StringKey.ErrorDiskFull : StringKey.ErrorDisk],
            _ => strings[StringKey.ErrorUnexpected],
        };
    }

    private static string For(AttachmentException error, Strings strings) => error.Kind switch
    {
        AttachmentErrorKind.NotAnImage => strings.Format(StringKey.ErrorNotAnImage, error.FileName ?? ""),
        AttachmentErrorKind.TooLarge => strings.Format(StringKey.ErrorImageTooLarge, Megabytes(error.Bytes), Megabytes(error.Limit)),
        AttachmentErrorKind.Unreadable => strings.Format(StringKey.ErrorImageUnreadable, error.FileName ?? ""),
        _ => strings[StringKey.ErrorImageData],
    };

    private static StringKey For(ExportFailure reason) => reason switch
    {
        ExportFailure.Busy => StringKey.ErrorExportBusy,
        ExportFailure.Pdf => StringKey.ErrorExportPdf,
        ExportFailure.ImageTooTall => StringKey.ErrorExportTooTall,
        ExportFailure.ImageTooLarge => StringKey.ErrorExportTooLarge,
        ExportFailure.Image => StringKey.ErrorExportImage,
        _ => StringKey.ErrorUnexpected,
    };

    /// <summary>One decimal, rounded up: a file just over the limit never reads as equal to it.</summary>
    private static decimal Megabytes(long bytes) => Math.Ceiling(bytes / (1024m * 1024m) * 10) / 10;

    /// <summary><c>ERROR_HANDLE_DISK_FULL</c> and <c>ERROR_DISK_FULL</c>.</summary>
    private static bool IsDiskFull(IOException error) => (error.HResult & 0xFFFF) is 39 or 112;
}
