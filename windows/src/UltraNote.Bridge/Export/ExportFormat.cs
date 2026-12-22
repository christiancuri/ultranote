using System.Globalization;

namespace UltraNote.Bridge.Export;

public enum ExportFormat
{
    /// <summary>PDF split into pages of the region's paper size.</summary>
    PaginatedPdf,

    /// <summary>PDF with the whole note on one tall page.</summary>
    ContinuousPdf,

    /// <summary>The whole note as one image at 2x.</summary>
    Png,
    Text,
    Markdown,
}

public static class ExportFormats
{
    /// <summary>File extension without the dot.</summary>
    public static string FileExtension(this ExportFormat format) => format switch
    {
        ExportFormat.PaginatedPdf or ExportFormat.ContinuousPdf => "pdf",
        ExportFormat.Png => "png",
        ExportFormat.Text => "txt",
        _ => "md",
    };
}

public enum ExportError
{
    /// <summary>Nothing has been rendered yet.</summary>
    NothingRendered,

    /// <summary>Another export of the same renderer is still running.</summary>
    Busy,
    PrintFailed,

    /// <summary>Taller than <see cref="ImageLimits.MaxPixelHeight"/>.</summary>
    ImageTooTall,

    /// <summary>Width x height is beyond what can be held in memory, whatever the height cap.</summary>
    ImageTooLarge,
    RasterizationFailed,
}

/// <summary>A failed export. The message is English; the app shows its own text for <see cref="Error"/>.</summary>
public sealed class ExportException(ExportError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public ExportError Error { get; } = error;
}

/// <summary>How large an exported image may be, the same as on macOS.</summary>
public static class ImageLimits
{
    public const double DefaultScale = 2;

    /// <summary>About 16,000 CSS px of note at 2x. A bitmap this tall and 1600 px wide takes about 210 MB while it is encoded.</summary>
    public const int MaxPixelHeight = 32768;

    /// <summary>Hard ceiling on width x height: 128 million pixels are about 512 MB of bitmap.</summary>
    public const long MaxPixelCount = 128_000_000;

    /// <summary>The pixel size of an image of <paramref name="width"/> x <paramref name="height"/> CSS px, or an <see cref="ExportException"/>.</summary>
    public static (int Width, int Height) PixelSize(
        double width, double height, double scale = DefaultScale, int maxPixelHeight = MaxPixelHeight)
    {
        var pixelWidth = Math.Round(width * scale, MidpointRounding.AwayFromZero);
        var pixelHeight = Math.Round(height * scale, MidpointRounding.AwayFromZero);
        if (!(pixelWidth >= 1 && pixelHeight >= 1 && pixelWidth < int.MaxValue && pixelHeight < int.MaxValue))
        {
            throw new ExportException(ExportError.RasterizationFailed, "The image could not be created.");
        }

        if (pixelHeight > maxPixelHeight)
        {
            throw new ExportException(ExportError.ImageTooTall, string.Create(
                CultureInfo.InvariantCulture,
                $"This note is too long to export as one image ({pixelHeight} px tall; the limit is {maxPixelHeight} px). Export it as PDF instead."));
        }

        if (pixelWidth * pixelHeight > MaxPixelCount)
        {
            throw new ExportException(ExportError.ImageTooLarge, string.Create(
                CultureInfo.InvariantCulture,
                $"This note is too large to export as one image ({pixelWidth} x {pixelHeight} px). Export it as PDF instead."));
        }

        return ((int)pixelWidth, (int)pixelHeight);
    }
}
