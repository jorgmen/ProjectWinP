using ImageMagick;
using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>Exports real pixels to every offered format and reads the files back.</summary>
public sealed class ExportFormatsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("webpviewer-export").FullName;
    private readonly FormatConverter _converter = new(new IImageDecoder[] { new SkiaImageDecoder() });

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A 64×48 PNG: left half red, right half blue.</summary>
    private string CreateSource()
    {
        var path = Path.Combine(_dir, "source.png");
        using var bitmap = new SKBitmap(64, 48, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                bitmap.SetPixel(x, y, x < 32 ? new SKColor(220, 30, 20) : new SKColor(20, 40, 210));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Theory]
    [InlineData(ImageFormat.Png, "out.png", MagickFormat.Png)]
    [InlineData(ImageFormat.Jpeg, "out.jpg", MagickFormat.Jpeg)]
    [InlineData(ImageFormat.Jpeg, "out.jpeg", MagickFormat.Jpeg)]
    [InlineData(ImageFormat.WebP, "out.webp", MagickFormat.WebP)]
    [InlineData(ImageFormat.Avif, "out.avif", MagickFormat.Avif)]
    public async Task Export_WritesTheFormatWithTheRightPixels(ImageFormat format, string name, MagickFormat expected)
    {
        var output = Path.Combine(_dir, name);

        await _converter.ConvertAsync(CreateSource(), output, format, quality: 90);

        using var result = new MagickImage(File.ReadAllBytes(output));
        Assert.Equal(expected, result.Format);
        Assert.Equal((64u, 48u), (result.Width, result.Height));
        AssertColor(result, 10, 24, 220, 30, 20);
        AssertColor(result, 53, 24, 20, 40, 210);
        Assert.Equal(2, Directory.GetFiles(_dir).Length); // no temporary file left behind
    }

    private static void AssertColor(MagickImage image, int x, int y, int red, int green, int blue)
    {
        using var pixels = image.GetPixels();
        var color = pixels.GetPixel(x, y).ToColor()!;
        Assert.InRange(color.R, red - 12, red + 12);
        Assert.InRange(color.G, green - 12, green + 12);
        Assert.InRange(color.B, blue - 12, blue + 12);
    }

    [Theory]
    [InlineData(ImageFormat.WebP, "alpha.webp")]
    [InlineData(ImageFormat.Avif, "alpha.avif")]
    public async Task Export_KeepsTransparency(ImageFormat format, string name)
    {
        var source = Path.Combine(_dir, "transparent.png");
        using (var bitmap = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Unpremul))
        {
            bitmap.Erase(SKColors.Transparent);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(source, data.ToArray());
        }

        var output = Path.Combine(_dir, name);
        await _converter.ConvertAsync(source, output, format);

        using var result = new MagickImage(File.ReadAllBytes(output));
        using var pixels = result.GetPixels();
        Assert.True(result.HasAlpha);
        Assert.InRange(pixels.GetPixel(16, 16).ToColor()!.A, 0, 3);
    }

    [Fact]
    public async Task FailedExport_LeavesTheExistingFileIntact()
    {
        // WebP cannot be wider than 16383 pixels, so the encoder fails.
        var source = Path.Combine(_dir, "wide.png");
        using (var bitmap = new SKBitmap(17000, 1, SKColorType.Bgra8888, SKAlphaType.Unpremul))
        {
            bitmap.Erase(SKColors.Red);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(source, data.ToArray());
        }
        var output = Path.Combine(_dir, "existing.webp");
        File.WriteAllText(output, "original");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _converter.ConvertAsync(source, output, ImageFormat.WebP));

        Assert.Equal("original", File.ReadAllText(output));
        Assert.Equal(2, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public async Task Export_DoesNotReplaceAnAnimationWithItsFirstFrame()
    {
        var animation = Path.Combine(_dir, "animation.gif");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", "gif_sample.gif"), animation);
        var original = File.ReadAllBytes(animation);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _converter.ConvertAsync(animation, animation, ImageFormat.WebP));

        Assert.Equal(original, File.ReadAllBytes(animation));
    }
}
