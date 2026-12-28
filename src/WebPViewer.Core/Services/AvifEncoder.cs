using ImageMagick;
using SkiaSharp;

namespace WebPViewer.Core.Services;

/// <summary>
/// Encodes AVIF with Magick.NET, because the Skia bundled with SkiaSharp has no AVIF encoder.
/// Kept apart so the ImageMagick library is only loaded when an AVIF is exported.
/// </summary>
internal static class AvifEncoder
{
    public static byte[] Encode(SKImage image, int quality)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pixels = GC.AllocateUninitializedArray<byte>(info.BytesSize);
        unsafe
        {
            fixed (byte* p = pixels)
            {
                if (!image.ReadPixels(info, (IntPtr)p, info.RowBytes, 0, 0))
                    throw new InvalidOperationException("The image pixels could not be read.");
            }
        }

        var settings = new PixelReadSettings((uint)info.Width, (uint)info.Height, StorageType.Char, PixelMapping.BGRA);
        using var output = new MagickImage();
        output.ReadPixels(pixels, settings);
        output.Quality = (uint)Math.Clamp(quality, 1, 100);
        // AV1 is slow to encode. Against the default (6), 8 takes a third of the time on a
        // 10-megapixel photo (2 s instead of 7 s) for the same file size and a very similar quality.
        output.Settings.SetDefine("heic:speed", "8");
        return output.ToByteArray(MagickFormat.Avif);
    }
}
