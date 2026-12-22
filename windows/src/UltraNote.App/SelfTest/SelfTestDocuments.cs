using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace UltraNote.App.SelfTest;

/// <summary>Reads back what the exports wrote: page sizes and pixels.</summary>
internal static class SelfTestDocuments
{
    public sealed record Pixels(int Width, int Height, byte[] Bgra)
    {
        /// <summary>Pixels that are clearly red: the attachment of the image note.</summary>
        public int Red => Count((blue, green, red) => red > 200 && green < 60 && blue < 60);

        public int NotWhite => Count((blue, green, red) => red < 250 || green < 250 || blue < 250);

        private int Count(Func<byte, byte, byte, bool> matches)
        {
            var count = 0;
            for (var index = 0; index + 3 < Bgra.Length; index += 4)
            {
                count += matches(Bgra[index], Bgra[index + 1], Bgra[index + 2]) ? 1 : 0;
            }

            return count;
        }
    }

    /// <param name="WidthPoints">Of the first page.</param>
    /// <param name="Pages">Every page rendered at one pixel per point.</param>
    public sealed record Pdf(double WidthPoints, double HeightPoints, IReadOnlyList<Pixels> Pages);

    public static async Task<Pdf> ReadPdfAsync(byte[] data)
    {
        using var stream = await StreamAsync(data);
        var document = await PdfDocument.LoadFromStreamAsync(stream);
        var pages = new List<Pixels>();
        double width = 0, height = 0;
        for (uint index = 0; index < document.PageCount; index++)
        {
            using var page = document.GetPage(index);
            // Windows measures pages at 96 per inch.
            var (pageWidth, pageHeight) = (page.Size.Width * 0.75, page.Size.Height * 0.75);
            if (index == 0)
            {
                (width, height) = (pageWidth, pageHeight);
            }

            using var image = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(image, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Round(pageWidth),
                DestinationHeight = (uint)Math.Round(pageHeight),
            });
            pages.Add(await DecodeAsync(image));
        }

        return new Pdf(Math.Round(width, 2), Math.Round(height, 2), pages);
    }

    public static async Task<Pixels> ReadPngAsync(byte[] data)
    {
        using var stream = await StreamAsync(data);
        return await DecodeAsync(stream);
    }

    public static async Task<byte[]> RedPngAsync(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index + 2] = pixels[index + 3] = 255;
        }

        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, pixels);
        await encoder.FlushAsync();
        var data = new byte[stream.Size];
        await stream.GetInputStreamAt(0).ReadAsync(data.AsBuffer(), (uint)data.Length, InputStreamOptions.None);
        return data;
    }

    private static async Task<InMemoryRandomAccessStream> StreamAsync(byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(data.AsBuffer());
        stream.Seek(0);
        return stream;
    }

    private static async Task<Pixels> DecodeAsync(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);
        return new Pixels((int)decoder.PixelWidth, (int)decoder.PixelHeight, data.DetachPixelData());
    }
}
