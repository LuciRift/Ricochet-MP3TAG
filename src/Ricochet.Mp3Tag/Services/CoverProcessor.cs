using System.Runtime.InteropServices.WindowsRuntime;
using Ricochet.Mp3Tag.Core.Actions;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Ricochet.Mp3Tag.Services;

/// <summary>
/// Resizes and re-encodes cover images with Windows Imaging (WIC), so the
/// core library needs no image code of its own.
/// </summary>
public sealed class CoverProcessor : ICoverProcessor
{
    public static readonly CoverProcessor Instance = new();

    public (byte[] Data, string MimeType)? Adjust(byte[] data, int maxSize, string format, int quality, bool onlyShrink) =>
        AdjustAsync(data, maxSize, format, quality, onlyShrink).GetAwaiter().GetResult();

    private static async Task<(byte[] Data, string MimeType)?> AdjustAsync(byte[] data, int maxSize, string format, int quality, bool onlyShrink)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(data.AsBuffer());
        input.Seek(0);
        BitmapDecoder decoder;
        try
        {
            decoder = await BitmapDecoder.CreateAsync(input);
        }
        catch (Exception)
        {
            return null;
        }

        uint width = decoder.PixelWidth, height = decoder.PixelHeight;
        var longest = Math.Max(width, height);
        var resize = maxSize > 0 && (longest > maxSize || (!onlyShrink && longest < maxSize));
        if (resize)
        {
            var scale = (double)maxSize / longest;
            width = Math.Max(1, (uint)Math.Round(width * scale));
            height = Math.Max(1, (uint)Math.Round(height * scale));
        }

        var wantPng = format.Equals("png", StringComparison.OrdinalIgnoreCase);
        var wantJpeg = format.Equals("jpg", StringComparison.OrdinalIgnoreCase) || format.Equals("jpeg", StringComparison.OrdinalIgnoreCase);
        var isPng = decoder.DecoderInformation.CodecId == BitmapDecoder.PngDecoderId;
        var isJpeg = decoder.DecoderInformation.CodecId == BitmapDecoder.JpegDecoderId;
        if (!resize && (!wantPng || isPng) && (!wantJpeg || isJpeg)) return null;

        var encoderId = wantPng || (!wantJpeg && isPng) ? BitmapEncoder.PngEncoderId : BitmapEncoder.JpegEncoderId;
        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.RespectExifOrientation,
            ColorManagementMode.ColorManageToSRgb);

        using var output = new InMemoryRandomAccessStream();
        BitmapEncoder encoder;
        if (encoderId == BitmapEncoder.JpegEncoderId)
        {
            var options = new BitmapPropertySet
            {
                { "ImageQuality", new BitmapTypedValue(Math.Clamp(quality, 1, 100) / 100f, Windows.Foundation.PropertyType.Single) },
            };
            encoder = await BitmapEncoder.CreateAsync(encoderId, output, options);
        }
        else
        {
            encoder = await BitmapEncoder.CreateAsync(encoderId, output);
        }
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, width, height, 96, 96, pixels.DetachPixelData());
        await encoder.FlushAsync();

        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return (bytes, encoderId == BitmapEncoder.JpegEncoderId ? "image/jpeg" : "image/png");
    }
}
