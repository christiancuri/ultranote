using System.Runtime.InteropServices.WindowsRuntime;
using UltraNote.Bridge.Export;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace UltraNote.App.Exporting;

/// <summary>
/// Builds one tall PNG from captures of its bands: the browser cannot paint an image taller than its largest texture
/// (16,384 pixels, less without a GPU) in one go.
/// </summary>
internal static class PngComposer
{
    private const int BandPixelHeight = 4096;

    /// <param name="capture">A PNG of the band that starts at the first argument with the height of the second, in CSS pixels.</param>
    public static async Task<byte[]> ComposeAsync(int width, int height, double scale, Func<double, double, Task<byte[]>> capture)
    {
        var pixels = new byte[(long)width * height * 4];
        for (var top = 0; top < height; top += BandPixelHeight)
        {
            var bandHeight = Math.Min(BandPixelHeight, height - top);
            var band = await capture(top / scale, bandHeight / scale);
            await Task.Run(() => CopyBandAsync(band, pixels, width, bandHeight, top));
        }

        // Large notes are large bitmaps: encode away from the UI thread.
        return await Task.Run(() => EncodeAsync(pixels, width, height, 96 * scale));
    }

    private static async Task CopyBandAsync(byte[] png, byte[] pixels, int width, int height, int top)
    {
        using var stream = new MemoryStream(png, writable: false).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if (decoder.PixelWidth != width || decoder.PixelHeight != height)
        {
            throw new ExportException(
                ExportError.RasterizationFailed,
                $"The image could not be created: a band is {decoder.PixelWidth} x {decoder.PixelHeight} px instead of {width} x {height}.");
        }

        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage);
        data.DetachPixelData().CopyTo(pixels, (long)top * width * 4);
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, int width, int height, double dpi)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, dpi, dpi, pixels);
        await encoder.FlushAsync();
        var data = new byte[stream.Size];
        await stream.GetInputStreamAt(0).ReadAsync(data.AsBuffer(), (uint)data.Length, InputStreamOptions.None);
        return data;
    }
}
