using ImageMagick;
using WebPViewer.Core.Models;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// Decodes AVIF with Magick.NET, because the Skia bundled with SkiaSharp has no AVIF decoder.
/// Creating this class does not load the ImageMagick library; opening an AVIF does.
///
/// Rotation and mirroring stored in the file are already applied by the library, both to
/// the size and to the pixels. Animated AVIF files show their first frame.
/// </summary>
public class AvifImageDecoder : IImageDecoder, IDirectFrameDecoder
{
    /// <summary>Rows converted at a time, to avoid a second buffer with the whole image.</summary>
    private const int RowsPerBlock = 64;

    /// <inheritdoc />
    public IReadOnlyList<string> SupportedExtensions { get; } = [".avif"];

    /// <inheritdoc />
    public WebPImage LoadMetadata(string filePath)
    {
        var data = ReadFile(filePath);
        try
        {
            // Parses the header only; no pixels are decoded.
            var info = new MagickImageInfo(data, AvifSettings());
            return new WebPImage
            {
                FilePath = filePath,
                Width = (int)info.Width,
                Height = (int)info.Height,
                FrameCount = 1,
                FileSizeBytes = data.Length,
                Format = ImageFormat.Avif
            };
        }
        catch (MagickException ex)
        {
            throw DecodeError(filePath, ex);
        }
    }

    /// <inheritdoc />
    public byte[] DecodeFrame(string filePath, int frameIndex)
    {
        using var image = Decode(filePath, frameIndex);
        var pixels = GC.AllocateUninitializedArray<byte>(ByteCount(image));
        CopyPixels(image, pixels);
        return pixels;
    }

    /// <inheritdoc />
    public void DecodeFrameInto(string filePath, int frameIndex, Span<byte> destination)
    {
        using var image = Decode(filePath, frameIndex);
        if (destination.Length < ByteCount(image))
            throw new ArgumentException($"Destination must be at least {ByteCount(image)} bytes.", nameof(destination));

        CopyPixels(image, destination);
    }

    /// <inheritdoc />
    public IReadOnlyList<AnimationFrame> DecodeAllFrames(string filePath)
    {
        using var image = Decode(filePath, 0);
        var pixels = GC.AllocateUninitializedArray<byte>(ByteCount(image));
        CopyPixels(image, pixels);
        return
        [
            new AnimationFrame
            {
                Index = 0,
                PixelData = pixels,
                Width = (int)image.Width,
                Height = (int)image.Height,
                DurationMs = 0,
                TimestampMs = 0
            }
        ];
    }

    private static MagickImage Decode(string filePath, int frameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(frameIndex, 0);
        var data = ReadFile(filePath);
        try
        {
            return new MagickImage(data, AvifSettings());
        }
        catch (MagickException ex)
        {
            throw DecodeError(filePath, ex);
        }
    }

    // Given as bytes: ImageMagick reads characters such as '%' or '[0]' in a path as instructions.
    private static byte[] ReadFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return File.ReadAllBytes(filePath);
    }

    // The format is fixed so that other content with an .avif name is rejected, not guessed.
    private static MagickReadSettings AvifSettings() => new() { Format = MagickFormat.Avif };

    private static InvalidOperationException DecodeError(string filePath, MagickException inner)
        => new($"'{filePath}' is not a valid AVIF image.", inner);

    private static int ByteCount(MagickImage image) => checked((int)(image.Width * image.Height * 4));

    /// <summary>Writes the image as BGRA8888 with straight alpha.</summary>
    private static void CopyPixels(MagickImage image, Span<byte> destination)
    {
        int width = (int)image.Width, height = (int)image.Height;
        using var pixels = image.GetPixelsUnsafe();
        for (int y = 0; y < height; y += RowsPerBlock)
        {
            int rows = Math.Min(RowsPerBlock, height - y);
            var block = pixels.ToByteArray(0, y, (uint)width, (uint)rows, PixelMapping.BGRA)
                ?? throw new InvalidOperationException("The image pixels could not be read.");
            block.CopyTo(destination[(y * width * 4)..]);
        }
    }
}
