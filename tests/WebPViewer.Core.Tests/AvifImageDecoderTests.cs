using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>Opens AVIF files, both exported by the app and made by another encoder (avifenc).</summary>
public sealed class AvifImageDecoderTests : IDisposable
{
    // 64×32 images, left half red and right half blue, before the transformation in the name.
    private const string Rotated90CounterClockwise = "AAAAIGZ0eXBhdmlmAAAAAGF2aWZtaWYxbWlhZk1BMUEAAAD8bWV0YQAAAAAAAAAoaGRscgAAAAAAAAAAcGljdAAAAAAAAAAAAAAAAGxpYmF2aWYAAAAADnBpdG0AAAAAAAEAAAAeaWxvYwAAAABEAAABAAEAAAABAAABJAAAACsAAAAoaWluZgAAAAAAAQAAABppbmZlAgAAAAABAABhdjAxQ29sb3IAAAAAdGlwcnAAAABUaXBjbwAAABRpc3BlAAAAAAAAAEAAAAAgAAAAEHBpeGkAAAAAAwgICAAAAAxhdjFDgSAAAAAAABNjb2xybmNseAABAA0ABoAAAAAJaXJvdAEAAAAYaXBtYQAAAAAAAAABAAEFAQKDBIUAAAAzbWRhdBIACgk4FT/7CAhoNIAyHBZABhhhhACy0TSubUpEKNThlTsvXmz00XRIp4A=";
    private const string MirroredLeftToRight = "AAAAIGZ0eXBhdmlmAAAAAGF2aWZtaWYxbWlhZk1BMUEAAAD8bWV0YQAAAAAAAAAoaGRscgAAAAAAAAAAcGljdAAAAAAAAAAAAAAAAGxpYmF2aWYAAAAADnBpdG0AAAAAAAEAAAAeaWxvYwAAAABEAAABAAEAAAABAAABJAAAACsAAAAoaWluZgAAAAAAAQAAABppbmZlAgAAAAABAABhdjAxQ29sb3IAAAAAdGlwcnAAAABUaXBjbwAAABRpc3BlAAAAAAAAAEAAAAAgAAAAEHBpeGkAAAAAAwgICAAAAAxhdjFDgSAAAAAAABNjb2xybmNseAABAA0ABoAAAAAJaW1pcgEAAAAYaXBtYQAAAAAAAAABAAEFAQKDBIUAAAAzbWRhdBIACgk4FT/7CAhoNIAyHBZABhhhhACy0TSubUpEKNThlTsvXmz00XRIp4A=";

    // Two frames; the first one is the plain image, the second one has the colours exchanged.
    private const string Animated = "AAAALGZ0eXBhdmlzAAAAAGF2aWZhdmlzbXNmMWlzbzhtaWYxbWlhZk1BMUEAAADybWV0YQAAAAAAAAAoaGRscgAAAAAAAAAAcGljdAAAAAAAAAAAAAAAAGxpYmF2aWYAAAAADnBpdG0AAAAAAAEAAAAeaWxvYwAAAABEAAABAAEAAAABAAAD8wAAADEAAAAoaWluZgAAAAAAAQAAABppbmZlAgAAAAABAABhdjAxQ29sb3IAAAAAamlwcnAAAABLaXBjbwAAABRpc3BlAAAAAAAAAEAAAAAgAAAAEHBpeGkAAAAAAwgICAAAAAxhdjFDgSAAAAAAABNjb2xybmNseAABAA0ABoAAAAAXaXBtYQAAAAAAAAABAAEEAQKDBAAAAs1tb292AAAAeG12aGQBAAAAAAAAAOdeCjwAAAAA514KPAAAAB7//////////wABAAABAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAACTXRyYWsAAABodGtoZAEAAAEAAAAA514KPAAAAADnXgo8AAAAAQAAAAD//////////wAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAQAAAACAAAAAAACxlZHRzAAAAJGVsc3QBAAABAAAAAQAAAAAAAAACAAAAAAAAAAAAAQAAAAABsW1kaWEAAAAsbWRoZAEAAAAAAAAA514KPAAAAADnXgo8AAAAHgAAAAAAAAACVcQAAAAAAChoZGxyAAAAAAAAAABwaWN0AAAAAAAAAAAAAAAAbGliYXZpZgAAAAFVbWluZgAAABR2bWhkAAAAAQAAAAAAAAAAAAAAJGRpbmYAAAAcZHJlZgAAAAAAAAABAAAADHVybCAAAAABAAABFXN0YmwAAACVc3RzZAAAAAAAAAABAAAAhWF2MDEAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAQAAgAEgAAABIAAAAAAAAAAEKQU9NIENvZGluZwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAY//8AAAAMYXYxQ4EgAAAAAAATY29scm5jbHgAAQANAAaAAAAAEGNjc3QAAAAAfAAAAAAAABhzdHRzAAAAAAAAAAEAAAACAAAAAQAAABxzdHNjAAAAAAAAAAEAAAABAAAAAgAAAAEAAAAcc3RzegAAAAAAAAAAAAAAAgAAADEAAAAbAAAAFHN0Y28AAAAAAAAAAQAAA/MAAAAUc3RzcwAAAAAAAAABAAAAAQAAAFRtZGF0EgAKDSAAAAKn/za+aAhoNIAyHhAAsgAAAkAAALLRNK5tSkQo1OGVOy9ebPTRdEingBIAMhcwA8CAAABGsgAAAkAAAIAA3NMyolOrsA==";

    private static readonly SKColor Red = new(220, 30, 20);
    private static readonly SKColor Blue = new(20, 40, 210);

    private readonly string _dir = Directory.CreateTempSubdirectory("webpviewer-avif").FullName;
    private readonly AvifImageDecoder _decoder = new();
    private readonly FormatConverter _converter = new(new IImageDecoder[] { new SkiaImageDecoder(), new AvifImageDecoder() });

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, byte[] content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>Exports a 200×150 image, left half red and right half as given, to AVIF.</summary>
    private async Task<string> ExportAvifAsync(SKColor right, string name = "exported.avif")
    {
        using var bitmap = new SKBitmap(200, 150, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                bitmap.SetPixel(x, y, x < 100 ? Red : right);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        var output = Path.Combine(_dir, name);
        await _converter.ConvertAsync(Write("source.png", png.ToArray()), output, ImageFormat.Avif, quality: 90);
        return output;
    }

    private static void AssertPixel(byte[] bgra, int width, int x, int y, SKColor expected)
    {
        int i = (y * width + x) * 4;
        Assert.InRange(bgra[i], expected.Blue - 12, expected.Blue + 12);
        Assert.InRange(bgra[i + 1], expected.Green - 12, expected.Green + 12);
        Assert.InRange(bgra[i + 2], expected.Red - 12, expected.Red + 12);
        Assert.InRange(bgra[i + 3], expected.Alpha - 3, expected.Alpha + 3);
    }

    [Fact]
    public async Task ExportedAvif_OpensWithTheSameSizeAndPixels()
    {
        var path = await ExportAvifAsync(Blue);

        var image = _decoder.LoadMetadata(path);
        var pixels = _decoder.DecodeFrame(path, 0);

        Assert.Equal((200, 150, 1), (image.Width, image.Height, image.FrameCount));
        Assert.Equal(ImageFormat.Avif, image.Format);
        Assert.Equal(new FileInfo(path).Length, image.FileSizeBytes);
        Assert.Equal(200 * 150 * 4, pixels.Length);
        foreach (int y in new[] { 0, 75, 149 }) // rows from every block the decoder copies
        {
            AssertPixel(pixels, 200, 20, y, Red);
            AssertPixel(pixels, 200, 180, y, Blue);
        }

        var direct = new byte[pixels.Length];
        _decoder.DecodeFrameInto(path, 0, direct);
        Assert.True(pixels.AsSpan().SequenceEqual(direct));
    }

    [Fact]
    public async Task Transparency_IsKeptWithStraightAlpha()
    {
        var halfGreen = new SKColor(40, 200, 60, 128);

        var pixels = _decoder.DecodeFrame(await ExportAvifAsync(halfGreen), 0);

        AssertPixel(pixels, 200, 20, 75, Red);
        AssertPixel(pixels, 200, 180, 75, halfGreen);
    }

    [Fact]
    public void RotatedPhoto_IsUpright()
    {
        var path = Write("rotated.avif", Convert.FromBase64String(Rotated90CounterClockwise));

        var image = _decoder.LoadMetadata(path);
        var pixels = _decoder.DecodeFrame(path, 0);

        Assert.Equal((32, 64), (image.Width, image.Height));
        AssertPixel(pixels, 32, 16, 5, Blue);
        AssertPixel(pixels, 32, 16, 58, Red);
    }

    [Fact]
    public void MirroredPhoto_IsUpright()
    {
        var path = Write("mirrored.avif", Convert.FromBase64String(MirroredLeftToRight));

        var pixels = _decoder.DecodeFrame(path, 0);

        AssertPixel(pixels, 64, 5, 16, Blue);
        AssertPixel(pixels, 64, 58, 16, Red);
    }

    [Fact]
    public void AnimatedAvif_ShowsItsFirstFrame()
    {
        var path = Write("animated.avif", Convert.FromBase64String(Animated));

        var image = _decoder.LoadMetadata(path);
        var pixels = _decoder.DecodeFrame(path, 0);

        Assert.False(image.IsAnimated);
        AssertPixel(pixels, 64, 5, 16, Red);
        AssertPixel(pixels, 64, 58, 16, Blue);
    }

    [Fact]
    public async Task FileNameWithSpecialCharacters_Opens()
    {
        var path = await ExportAvifAsync(Blue, "100%d [0].avif");

        Assert.Equal(200, _decoder.LoadMetadata(path).Width);
        Assert.Equal(200 * 150 * 4, _decoder.DecodeFrame(path, 0).Length);
    }

    [Theory]
    [InlineData("out.png", ImageFormat.Png)]
    [InlineData("out.jpg", ImageFormat.Jpeg)]
    [InlineData("out.webp", ImageFormat.WebP)]
    [InlineData("out.avif", ImageFormat.Avif)]
    public async Task Avif_CanBeExportedToEveryFormat(string name, ImageFormat format)
    {
        var output = Path.Combine(_dir, name);

        await _converter.ConvertAsync(await ExportAvifAsync(Blue), output, format, quality: 90);

        using var result = new ImageMagick.MagickImage(File.ReadAllBytes(output));
        Assert.Equal((200u, 150u), (result.Width, result.Height));
        using var pixels = result.GetPixels();
        var color = pixels.GetPixel(180, 75).ToColor()!;
        Assert.InRange(color.B, Blue.Blue - 15, Blue.Blue + 15);
        Assert.InRange(color.R, Blue.Red - 15, Blue.Red + 15);
    }

    [Fact]
    public void InvalidFile_GivesAClearError()
    {
        var path = Write("fake.avif", "this is not an image"u8.ToArray());

        Assert.Throws<InvalidOperationException>(() => _decoder.LoadMetadata(path));
        Assert.Throws<InvalidOperationException>(() => _decoder.DecodeFrame(path, 0));
    }
}
