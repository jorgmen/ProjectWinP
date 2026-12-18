using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Tests.Helpers;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Unit tests for <see cref="WebPDecoder"/>.
/// Fixtures are generated on-the-fly using libwebp's own encoder so every
/// test is self-contained and requires no external .webp sample files.
/// </summary>
[Collection("NativeLibrary")]
public class WebPDecoderTests
{
    private readonly WebPDecoder _decoder = new();

    // =========================================================================
    //  LoadMetadata — static image
    // =========================================================================

    [Fact]
    public void LoadMetadata_StaticImage_ReturnsCorrectDimensions()
    {
        byte[] webp = TestWebPFactory.CreateStaticBGRA(8, 6);
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(8, meta.Width);
        Assert.Equal(6, meta.Height);
    }

    [Fact]
    public void LoadMetadata_StaticImage_FrameCountIsOne()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(1, meta.FrameCount);
        Assert.False(meta.IsAnimated);
    }

    [Fact]
    public void LoadMetadata_StaticImage_TotalDurationIsZero()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(0, meta.TotalDurationMs);
    }

    [Fact]
    public void LoadMetadata_StaticImage_FileSizeBytesMatchesInput()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(webp.Length, meta.FileSizeBytes);
    }

    [Fact]
    public void LoadMetadata_StreamSource_FilePathFallsBackToStreamLabel()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp); // not a FileStream

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal("Stream", meta.FilePath);
    }

    // =========================================================================
    //  LoadMetadata — animated image
    // =========================================================================

    [Fact]
    public void LoadMetadata_AnimatedImage_ReturnsCorrectFrameCount()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(2, meta.FrameCount);
        Assert.True(meta.IsAnimated);
    }

    [Fact]
    public void LoadMetadata_AnimatedImage_ReturnsCorrectCanvasDimensions()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(6, 8);
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        Assert.Equal(6, meta.Width);
        Assert.Equal(8, meta.Height);
    }

    [Fact]
    public void LoadMetadata_AnimatedImage_TotalDurationMatchesFrameSum()
    {
        // Frame 0 = 100 ms, Frame 1 = 200 ms → total = 300 ms (last timestamp)
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        WebPImage meta = _decoder.LoadMetadata(stream);

        // The last timestamp returned by WebPAnimDecoderGetNext is cumulative
        Assert.Equal(300, meta.TotalDurationMs);
    }

    // =========================================================================
    //  LoadMetadata — error cases
    // =========================================================================

    [Fact]
    public void LoadMetadata_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _decoder.LoadMetadata((Stream)null!));
    }

    [Fact]
    public void LoadMetadata_EmptyStream_ThrowsArgumentException()
    {
        using var stream = new MemoryStream(Array.Empty<byte>());
        Assert.Throws<ArgumentException>(() => _decoder.LoadMetadata(stream));
    }

    [Fact]
    public void LoadMetadata_InvalidData_ThrowsInvalidDataException()
    {
        byte[] garbage = [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01, 0x02, 0x03];
        using var stream = new MemoryStream(garbage);
        Assert.Throws<InvalidDataException>(() => _decoder.LoadMetadata(stream));
    }

    // =========================================================================
    //  DecodeFrame — static image
    // =========================================================================

    [Fact]
    public void DecodeFrame_StaticImage_FrameZero_ReturnsBGRABuffer()
    {
        const int W = 4, H = 4;
        byte[] webp = TestWebPFactory.CreateStaticBGRA(W, H);
        using var stream = new MemoryStream(webp);

        byte[] pixels = _decoder.DecodeFrame(stream, 0);

        Assert.Equal(W * H * 4, pixels.Length);
    }

    [Fact]
    public void DecodeFrame_StaticImage_PixelValuesMatchEncodedColour()
    {
        // Solid red (BGRA: 0, 0, 255, 255)
        const int W = 2, H = 2;
        byte[] webp = TestWebPFactory.CreateStaticBGRA(W, H, b: 0, g: 0, r: 255, a: 255);
        using var stream = new MemoryStream(webp);

        byte[] pixels = _decoder.DecodeFrame(stream, 0);

        // Lossless encode/decode must preserve exact colour values
        Assert.Equal(0,   pixels[0]); // B
        Assert.Equal(0,   pixels[1]); // G
        Assert.Equal(255, pixels[2]); // R
        Assert.Equal(255, pixels[3]); // A
    }

    [Fact]
    public void DecodeFrame_StaticImage_AlphaChannel_IsPreserved()
    {
        const int W = 2, H = 2;
        byte[] webp = TestWebPFactory.CreateStaticBGRA(W, H, b: 100, g: 150, r: 200, a: 128);
        using var stream = new MemoryStream(webp);

        byte[] pixels = _decoder.DecodeFrame(stream, 0);

        Assert.Equal(128, pixels[3]); // alpha must survive round-trip
    }

    // =========================================================================
    //  DecodeFrame — animated image
    // =========================================================================

    [Fact]
    public void DecodeFrame_AnimatedImage_FrameZero_ReturnsCorrectSize()
    {
        const int W = 4, H = 4;
        byte[] webp = TestWebPFactory.CreateAnimated(W, H);
        using var stream = new MemoryStream(webp);

        byte[] pixels = _decoder.DecodeFrame(stream, 0);

        Assert.Equal(W * H * 4, pixels.Length);
    }

    [Fact]
    public void DecodeFrame_AnimatedImage_FrameOne_ReturnsCorrectSize()
    {
        const int W = 4, H = 4;
        byte[] webp = TestWebPFactory.CreateAnimated(W, H);
        using var stream = new MemoryStream(webp);

        byte[] pixels = _decoder.DecodeFrame(stream, 1);

        Assert.Equal(W * H * 4, pixels.Length);
    }

    [Fact]
    public void DecodeFrame_AnimatedImage_TwoFrames_HaveDifferentPixels()
    {
        // Frame 0 = green, Frame 1 = blue — they must differ
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);

        byte[] frame0;
        using (var s = new MemoryStream(webp))
            frame0 = _decoder.DecodeFrame(s, 0);

        byte[] frame1;
        using (var s = new MemoryStream(webp))
            frame1 = _decoder.DecodeFrame(s, 1);

        Assert.False(frame0.SequenceEqual(frame1), "Frames should contain different pixel data.");
    }

    // =========================================================================
    //  DecodeFrame — error cases
    // =========================================================================

    [Fact]
    public void DecodeFrame_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _decoder.DecodeFrame((Stream)null!, 0));
    }

    [Fact]
    public void DecodeFrame_EmptyStream_ThrowsArgumentException()
    {
        using var stream = new MemoryStream(Array.Empty<byte>());
        Assert.Throws<ArgumentException>(() => _decoder.DecodeFrame(stream, 0));
    }

    [Fact]
    public void DecodeFrame_NegativeFrameIndex_ThrowsArgumentOutOfRangeException()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);
        Assert.Throws<ArgumentOutOfRangeException>(() => _decoder.DecodeFrame(stream, -1));
    }

    [Fact]
    public void DecodeFrame_FrameIndexBeyondCount_ThrowsArgumentOutOfRangeException()
    {
        // Static image has 1 frame; requesting frame 1 must throw.
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);
        Assert.Throws<ArgumentOutOfRangeException>(() => _decoder.DecodeFrame(stream, 1));
    }

    [Fact]
    public void DecodeFrame_InvalidData_ThrowsInvalidDataException()
    {
        byte[] garbage = [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01, 0x02, 0x03];
        using var stream = new MemoryStream(garbage);
        Assert.Throws<InvalidDataException>(() => _decoder.DecodeFrame(stream, 0));
    }

    // =========================================================================
    //  DecodeAllFrames — static image
    // =========================================================================

    [Fact]
    public void DecodeAllFrames_StaticImage_ReturnsSingleFrame()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Single(frames);
    }

    [Fact]
    public void DecodeAllFrames_StaticImage_FrameHasCorrectDimensions()
    {
        const int W = 8, H = 6;
        byte[] webp = TestWebPFactory.CreateStaticBGRA(W, H);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(W, frames[0].Width);
        Assert.Equal(H, frames[0].Height);
    }

    [Fact]
    public void DecodeAllFrames_StaticImage_PixelDataHasCorrectLength()
    {
        const int W = 4, H = 4;
        byte[] webp = TestWebPFactory.CreateStaticBGRA(W, H);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(W * H * 4, frames[0].PixelData.Length);
    }

    [Fact]
    public void DecodeAllFrames_StaticImage_FrameIndexIsZero()
    {
        byte[] webp = TestWebPFactory.DefaultStatic();
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(0, frames[0].Index);
    }

    // =========================================================================
    //  DecodeAllFrames — animated image
    // =========================================================================

    [Fact]
    public void DecodeAllFrames_AnimatedImage_ReturnsTwoFrames()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(2, frames.Count);
    }

    [Fact]
    public void DecodeAllFrames_AnimatedImage_FrameIndicesAreSequential()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(0, frames[0].Index);
        Assert.Equal(1, frames[1].Index);
    }

    [Fact]
    public void DecodeAllFrames_AnimatedImage_AllFramesHaveCorrectDimensions()
    {
        const int W = 6, H = 6;
        byte[] webp = TestWebPFactory.CreateAnimated(W, H);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        foreach (AnimationFrame frame in frames)
        {
            Assert.Equal(W, frame.Width);
            Assert.Equal(H, frame.Height);
            Assert.Equal(W * H * 4, frame.PixelData.Length);
        }
    }

    [Fact]
    public void DecodeAllFrames_AnimatedImage_DurationsArePositive()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.All(frames, f => Assert.True(f.DurationMs > 0, $"Frame {f.Index} has non-positive duration: {f.DurationMs}"));
    }

    [Fact]
    public void DecodeAllFrames_AnimatedImage_FrameDurationsMatchEmbeddedValues()
    {
        // TestWebPFactory embeds frame0=100ms, frame1=200ms
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.Equal(100, frames[0].DurationMs);
        Assert.Equal(200, frames[1].DurationMs);
    }

    [Fact]
    public void DecodeAllFrames_AnimatedImage_FramesHaveDifferentPixelData()
    {
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);
        using var stream = new MemoryStream(webp);

        IReadOnlyList<AnimationFrame> frames = _decoder.DecodeAllFrames(stream);

        Assert.False(
            frames[0].PixelData.SequenceEqual(frames[1].PixelData),
            "Animated frames should have distinct pixel data.");
    }

    // =========================================================================
    //  DecodeAllFrames — error cases
    // =========================================================================

    [Fact]
    public void DecodeAllFrames_NullStream_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _decoder.DecodeAllFrames((Stream)null!));
    }

    [Fact]
    public void DecodeAllFrames_EmptyStream_ThrowsArgumentException()
    {
        using var stream = new MemoryStream(Array.Empty<byte>());
        Assert.Throws<ArgumentException>(() => _decoder.DecodeAllFrames(stream));
    }

    [Fact]
    public void DecodeAllFrames_InvalidData_ThrowsInvalidDataException()
    {
        byte[] garbage = [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01, 0x02, 0x03];
        using var stream = new MemoryStream(garbage);
        Assert.Throws<InvalidDataException>(() => _decoder.DecodeAllFrames(stream));
    }
}
