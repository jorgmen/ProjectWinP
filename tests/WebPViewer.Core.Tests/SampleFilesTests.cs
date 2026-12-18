using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Integration tests verifying the pipeline against actual provided WebP sample files.
/// </summary>
[Collection("NativeLibrary")]
public class SampleFilesTests
{
    private readonly IWebPDecoder _decoder;
    private readonly IImagePipeline _pipeline;

    public SampleFilesTests()
    {
        _decoder = new WebPDecoder();
        var frameCache = new FrameCache();
        _pipeline = new ImagePipeline(new IImageDecoder[] { _decoder, new SkiaImageDecoder() }, frameCache);
    }

    [Fact]
    public async Task Pipeline_LoadStaticSample_ReturnsCorrectMetadata()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "static_sample.webp");
        Assert.True(File.Exists(samplePath), $"Sample file missing at {samplePath}");

        var image = await _pipeline.LoadAsync(samplePath);

        Assert.NotNull(image);
        Assert.Equal(samplePath, image.FilePath);
        Assert.False(image.IsAnimated);
        Assert.Equal(1, image.FrameCount);
        Assert.True(image.Width > 0);
        Assert.True(image.Height > 0);
    }

    [Fact]
    public async Task Pipeline_LoadAnimatedSample_ReturnsCorrectMetadata()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "animated_sample.webp");
        Assert.True(File.Exists(samplePath), $"Sample file missing at {samplePath}");

        var image = await _pipeline.LoadAsync(samplePath);

        Assert.NotNull(image);
        Assert.Equal(samplePath, image.FilePath);
        Assert.True(image.IsAnimated);
        Assert.True(image.FrameCount > 1);
        Assert.True(image.Width > 0);
        Assert.True(image.Height > 0);
        Assert.True(image.TotalDurationMs > 0);
    }

    [Fact]
    public async Task Pipeline_DecodeStaticSampleFrame_ReturnsPixelData()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "static_sample.webp");
        var image = await _pipeline.LoadAsync(samplePath);

        var pixels = await _pipeline.GetFrameAsync(image, 0);

        Assert.NotNull(pixels);
        Assert.Equal(image.Width * image.Height * 4, pixels.Length);
    }

    [Fact]
    public async Task Pipeline_DecodeAnimatedSampleFrames_ReturnsPixelData()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "animated_sample.webp");
        var image = await _pipeline.LoadAsync(samplePath);

        // Decode first frame
        var pixels0 = await _pipeline.GetFrameAsync(image, 0);
        Assert.NotNull(pixels0);
        Assert.Equal(image.Width * image.Height * 4, pixels0.Length);

        // Decode second frame if exists
        if (image.FrameCount > 1)
        {
            var pixels1 = await _pipeline.GetFrameAsync(image, 1);
            Assert.NotNull(pixels1);
            Assert.Equal(image.Width * image.Height * 4, pixels1.Length);
            
            // Check they aren't completely identical references (they shouldn't be anyway from the pipeline)
            Assert.NotSame(pixels0, pixels1);
        }
    }
}
