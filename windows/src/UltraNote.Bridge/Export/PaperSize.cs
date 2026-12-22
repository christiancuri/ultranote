namespace UltraNote.Bridge.Export;

/// <summary>A paper size in points (1/72 inch), portrait.</summary>
public sealed record PaperSize(string Name, double Width, double Height)
{
    public static readonly PaperSize A4 = new("A4", 595.28, 841.89);
    public static readonly PaperSize UsLetter = new("Letter", 612, 792);

    /// <summary>CLDR supplemental data, <c>measurementData/paperSize[@type="US-Letter"]</c>.</summary>
    private static readonly HashSet<string> LetterRegions =
        new(StringComparer.OrdinalIgnoreCase) { "BZ", "CA", "CL", "CO", "CR", "GT", "MX", "NI", "PA", "PH", "PR", "SV", "US", "VE" };

    /// <summary>The customary paper of a two-letter region: US Letter in the regions listed by CLDR, A4 elsewhere.</summary>
    public static PaperSize ForRegion(string? regionCode) =>
        regionCode is not null && LetterRegions.Contains(regionCode) ? UsLetter : A4;
}
