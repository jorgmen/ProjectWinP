using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>
/// The same upright picture stored in each of the 8 EXIF orientations must always
/// open and export upright.
/// </summary>
public sealed class ExifOrientationTests : IDisposable
{
    // Upright picture, larger than a copy tile and with sides that are not multiples of it:
    // red | green
    // blue | white
    private const int Width = 80;
    private const int Height = 48;

    private readonly string _dir = Directory.CreateTempSubdirectory("webpviewer-exif").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static SKColor UprightColor(int x, int y) => (x < Width / 2, y < Height / 2) switch
    {
        (true, true) => new SKColor(255, 0, 0),
        (false, true) => new SKColor(0, 255, 0),
        (true, false) => new SKColor(0, 0, 255),
        _ => new SKColor(255, 255, 255)
    };

    /// <summary>Upright position of an encoded pixel, as the EXIF standard defines each orientation.</summary>
    private static (int X, int Y) ToUpright(int orientation, int x, int y) => orientation switch
    {
        2 => (Width - 1 - x, y),
        3 => (Width - 1 - x, Height - 1 - y),
        4 => (x, Height - 1 - y),
        5 => (y, x),
        6 => (Width - 1 - y, x),
        7 => (Width - 1 - y, Height - 1 - x),
        8 => (y, Height - 1 - x),
        _ => (x, y)
    };

    private string CreatePhoto(int orientation)
    {
        bool swapped = orientation >= 5;
        using var bitmap = new SKBitmap(swapped ? Height : Width, swapped ? Width : Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                var (uprightX, uprightY) = ToUpright(orientation, x, y);
                bitmap.SetPixel(x, y, UprightColor(uprightX, uprightY));
            }
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = data.ToArray();

        // EXIF segment with a single tag: Orientation (0x0112)
        byte[] exif =
        [
            0xFF, 0xE1, 0, 34,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0,
            0, 0, 0, 0
        ];
        var path = Path.Combine(_dir, $"photo{orientation}.jpg");
        File.WriteAllBytes(path, [.. jpeg[..2], .. exif, .. jpeg[2..]]);
        return path;
    }

    private static void AssertUpright(Func<int, int, SKColor> getPixel)
    {
        foreach (var (x, y) in new[] { (2, 2), (Width - 3, 2), (2, Height - 3), (Width - 3, Height - 3), (35, 20), (45, 28) })
        {
            var expected = UprightColor(x, y);
            var actual = getPixel(x, y);
            Assert.InRange(actual.Red, expected.Red - 30, expected.Red + 30);
            Assert.InRange(actual.Green, expected.Green - 30, expected.Green + 30);
            Assert.InRange(actual.Blue, expected.Blue - 30, expected.Blue + 30);
        }
    }

    public static TheoryData<int> Orientations => [1, 2, 3, 4, 5, 6, 7, 8];

    [Theory]
    [MemberData(nameof(Orientations))]
    public void Photo_OpensUpright(int orientation)
    {
        var path = CreatePhoto(orientation);
        var decoder = new SkiaImageDecoder();

        var image = decoder.LoadMetadata(path);
        var pixels = decoder.DecodeFrame(path, 0);
        var direct = new byte[pixels.Length];
        decoder.DecodeFrameInto(path, 0, direct);

        Assert.Equal((Width, Height), (image.Width, image.Height));
        Assert.Equal(pixels, direct);
        AssertUpright((x, y) =>
        {
            int i = (y * Width + x) * 4;
            return new SKColor(pixels[i + 2], pixels[i + 1], pixels[i]);
        });
    }

    [Theory]
    [MemberData(nameof(Orientations))]
    public async Task Photo_ExportsUpright(int orientation)
    {
        var output = Path.Combine(_dir, "out.png");
        var converter = new FormatConverter(new IImageDecoder[] { new SkiaImageDecoder() });

        await converter.ConvertAsync(CreatePhoto(orientation), output, ImageFormat.Png);

        using var result = SKBitmap.Decode(File.ReadAllBytes(output));
        Assert.Equal((Width, Height), (result.Width, result.Height));
        AssertUpright(result.GetPixel);
    }

    [Fact]
    public async Task Crop_OnRotatedPhoto_UsesUprightCoordinates()
    {
        var output = Path.Combine(_dir, "crop.png");
        var converter = new FormatConverter(new IImageDecoder[] { new SkiaImageDecoder() });
        var options = new EditOptions { CropRect = new System.Drawing.Rectangle(50, 4, 20, 10) };

        await converter.ConvertAsync(CreatePhoto(6), output, ImageFormat.Png, editOptions: options);

        using var result = SKBitmap.Decode(File.ReadAllBytes(output));
        Assert.Equal((20, 10), (result.Width, result.Height));
        Assert.InRange(result.GetPixel(10, 5).Green, 225, 255);
        Assert.InRange(result.GetPixel(10, 5).Red, 0, 30);
    }
}
