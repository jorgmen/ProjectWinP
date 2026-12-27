using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;
using Rect = System.Drawing.Rectangle;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Exports a generated image whose pixels encode their own coordinates
/// (red = x, green = y), so the output shows exactly which area was kept.
/// </summary>
public class CropExportTests
{
    private const int SourceWidth = 40;
    private const int SourceHeight = 30;

    private static async Task<SKBitmap> ExportAsync(EditOptions options)
    {
        var dir = Directory.CreateTempSubdirectory("webpviewer-crop").FullName;
        try
        {
            var input = Path.Combine(dir, "in.png");
            var output = Path.Combine(dir, "out.png");

            using (var source = new SKBitmap(SourceWidth, SourceHeight, SKColorType.Bgra8888, SKAlphaType.Unpremul))
            {
                for (int y = 0; y < SourceHeight; y++)
                    for (int x = 0; x < SourceWidth; x++)
                        source.SetPixel(x, y, new SKColor((byte)x, (byte)y, 200));
                using var data = source.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(input, data.ToArray());
            }

            var converter = new FormatConverter(new IImageDecoder[] { new SkiaImageDecoder() });
            await converter.ConvertAsync(input, output, ImageFormat.Png, editOptions: options);
            return SKBitmap.Decode(File.ReadAllBytes(output));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void AssertPixel(SKBitmap bitmap, int x, int y, int sourceX, int sourceY)
    {
        var pixel = bitmap.GetPixel(x, y);
        Assert.Equal((sourceX, sourceY), (pixel.Red, pixel.Green));
    }

    [Fact]
    public async Task Crop_KeepsOnlyTheSelectedArea()
    {
        using var result = await ExportAsync(new EditOptions { CropRect = new Rect(10, 5, 20, 12) });

        Assert.Equal((20, 12), (result.Width, result.Height));
        AssertPixel(result, 0, 0, 10, 5);
        AssertPixel(result, 19, 11, 29, 16);
    }

    [Fact]
    public async Task Crop_LargerThanImage_IsClampedToTheImage()
    {
        using var result = await ExportAsync(new EditOptions { CropRect = new Rect(30, 20, 100, 100) });

        Assert.Equal((10, 10), (result.Width, result.Height));
        AssertPixel(result, 0, 0, 30, 20);
    }

    [Fact]
    public async Task Crop_CoveringTheWholeImage_ChangesNothing()
    {
        using var result = await ExportAsync(new EditOptions { CropRect = new Rect(0, 0, SourceWidth, SourceHeight) });

        Assert.Equal((SourceWidth, SourceHeight), (result.Width, result.Height));
        AssertPixel(result, 39, 29, 39, 29);
    }

    [Fact]
    public async Task Crop_ThenRotate_KeepsTheSelectedArea()
    {
        using var result = await ExportAsync(new EditOptions
        {
            CropRect = new Rect(10, 5, 20, 12),
            RotationDegrees = 90
        });

        // Rotated clockwise: the bottom-left source corner becomes the top-left one.
        Assert.Equal((12, 20), (result.Width, result.Height));
        AssertPixel(result, 0, 0, 10, 16);
        AssertPixel(result, 11, 19, 29, 5);
    }

    [Fact]
    public async Task Crop_ThenFlip_KeepsTheSelectedArea()
    {
        using var result = await ExportAsync(new EditOptions
        {
            CropRect = new Rect(10, 5, 20, 12),
            FlipHorizontal = true
        });

        Assert.Equal((20, 12), (result.Width, result.Height));
        AssertPixel(result, 0, 0, 29, 5);
    }

    [Fact]
    public async Task Crop_ThenResize_ProducesTheRequestedSize()
    {
        using var result = await ExportAsync(new EditOptions
        {
            CropRect = new Rect(10, 5, 20, 12),
            ResizeWidth = 10,
            ResizeHeight = 6
        });

        Assert.Equal((10, 6), (result.Width, result.Height));
    }
}
