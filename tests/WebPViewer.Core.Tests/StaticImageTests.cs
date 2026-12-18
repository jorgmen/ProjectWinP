using SkiaSharp;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Tests for the static-image path: header-only metadata, decoding straight into
/// a caller-owned buffer, and not caching static frames.
/// </summary>
[Collection("NativeLibrary")]
public class StaticImageTests
{
    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static ImagePipeline CreatePipeline(FrameCache cache)
        => new(new IImageDecoder[] { new WebPDecoder(), new SkiaImageDecoder() }, cache);

    [Fact]
    public void LoadMetadata_LargeStaticFile_HeaderOnlyMatchesFullRead()
    {
        var path = Sample("static_sample.webp"); // > 64 KB → header-only path
        Assert.True(new FileInfo(path).Length > 64 * 1024);

        var decoder = new WebPDecoder();
        var fromPath = decoder.LoadMetadata(path);
        using var stream = File.OpenRead(path);
        var fromStream = decoder.LoadMetadata(stream);

        Assert.Equal(fromStream.Width, fromPath.Width);
        Assert.Equal(fromStream.Height, fromPath.Height);
        Assert.Equal(1, fromPath.FrameCount);
        Assert.Equal(new FileInfo(path).Length, fromPath.FileSizeBytes);
    }

    [Theory]
    [InlineData("static_sample.webp", 0)]
    [InlineData("animated_sample.webp", 5)]
    [InlineData("gif_sample.gif", 3)]
    public void DecodeFrameInto_MatchesDecodeFrame(string name, int frameIndex)
    {
        var path = Sample(name);
        IImageDecoder decoder = name.EndsWith(".webp") ? new WebPDecoder() : new SkiaImageDecoder();
        var meta = decoder.LoadMetadata(path);

        var expected = decoder.DecodeFrame(path, frameIndex);
        var actual = new byte[meta.Width * meta.Height * 4];
        Array.Fill(actual, (byte)0xAB); // must be fully overwritten
        ((IDirectFrameDecoder)decoder).DecodeFrameInto(path, frameIndex, actual);

        Assert.True(expected.AsSpan().SequenceEqual(actual), $"{name} frame {frameIndex} differs");
    }

    [Fact]
    public void DecodeFrameInto_Png_MatchesDecodeFrame()
    {
        var path = Path.Combine(Path.GetTempPath(), $"webpviewer-test-{Guid.NewGuid():N}.png");
        try
        {
            using (var bmp = new SKBitmap(new SKImageInfo(7, 5, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
            {
                bmp.Erase(new SKColor(10, 20, 30, 255));
                using var img = SKImage.FromBitmap(bmp);
                using var png = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, png.ToArray());
            }

            var decoder = new SkiaImageDecoder();
            var expected = decoder.DecodeFrame(path, 0);
            var actual = new byte[7 * 5 * 4];
            decoder.DecodeFrameInto(path, 0, actual);

            Assert.True(expected.AsSpan().SequenceEqual(actual));
            Assert.Equal(30, actual[0]); // B
            Assert.Equal(10, actual[2]); // R
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Pipeline_DecodeFrameIntoAsync_FillsBufferWithoutCaching()
    {
        using var cache = new FrameCache();
        var pipeline = CreatePipeline(cache);
        var image = await pipeline.LoadAsync(Sample("static_sample.webp"));

        var buffer = new byte[image.Width * image.Height * 4];
        await pipeline.DecodeFrameIntoAsync(image, 0, buffer);

        Assert.Equal(0, cache.Count);
        Assert.True(buffer.AsSpan().SequenceEqual(new WebPDecoder().DecodeFrame(image.FilePath, 0)));
    }

    [Fact]
    public async Task Pipeline_DecodeFrameIntoAsync_RejectsSmallBuffer()
    {
        var pipeline = CreatePipeline(new FrameCache());
        var image = await pipeline.LoadAsync(Sample("static_sample.webp"));

        await Assert.ThrowsAsync<ArgumentException>(() => pipeline.DecodeFrameIntoAsync(image, 0, new byte[16]));
    }

    [Fact]
    public async Task Pipeline_GetFrameAsync_DoesNotCacheStaticImages()
    {
        using var cache = new FrameCache();
        var pipeline = CreatePipeline(cache);

        var image = await pipeline.LoadAsync(Sample("static_sample.webp"));
        await pipeline.GetFrameAsync(image, 0);

        Assert.Equal(0, cache.Count);
    }
}
