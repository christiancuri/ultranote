using UltraNote.Bridge.Export;

namespace UltraNote.Bridge.Tests;

public class ExportTests
{
    [Theory]
    [InlineData("US")]
    [InlineData("CA")]
    [InlineData("MX")]
    [InlineData("CO")]
    [InlineData("CL")]
    [InlineData("PH")]
    [InlineData("us")]
    public void Us_Letter_where_it_is_customary(string region) => Assert.Equal(PaperSize.UsLetter, PaperSize.ForRegion(region));

    [Theory]
    [InlineData("BR")]
    [InlineData("PT")]
    [InlineData("DE")]
    [InlineData("GB")]
    [InlineData("JP")]
    [InlineData("AR")]
    [InlineData("001")]
    [InlineData("")]
    [InlineData(null)]
    public void A4_everywhere_else(string? region) => Assert.Equal(PaperSize.A4, PaperSize.ForRegion(region));

    [Fact]
    public void Formats_have_file_extensions() =>
        Assert.Equal(["pdf", "pdf", "png", "txt", "md"], Enum.GetValues<ExportFormat>().Select(format => format.FileExtension()));

    [Fact]
    public void Images_are_exactly_twice_the_layout() => Assert.Equal((1600, 324), ImageLimits.PixelSize(800, 162));

    [Fact]
    public void The_height_cap_is_the_macOS_one()
    {
        Assert.Equal((1600, 32768), ImageLimits.PixelSize(800, 16384));
        var tall = Assert.Throws<ExportException>(() => ImageLimits.PixelSize(800, 16385));
        Assert.Equal(ExportError.ImageTooTall, tall.Error);
        Assert.Equal(
            "This note is too long to export as one image (32770 px tall; the limit is 32768 px). Export it as PDF instead.", tall.Message);
        Assert.Equal(ExportError.ImageTooLarge, Assert.Throws<ExportException>(() => ImageLimits.PixelSize(8000, 16000)).Error);
        Assert.Equal(ExportError.RasterizationFailed, Assert.Throws<ExportException>(() => ImageLimits.PixelSize(800, 0)).Error);
        Assert.Equal(ExportError.RasterizationFailed, Assert.Throws<ExportException>(() => ImageLimits.PixelSize(double.NaN, 1)).Error);
    }
}
