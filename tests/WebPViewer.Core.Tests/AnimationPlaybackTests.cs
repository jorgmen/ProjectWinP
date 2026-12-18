using WebPViewer.Core.Decoding;
using WebPViewer.Core.Services;
using WebPViewer.Core.Tests.Helpers;

namespace WebPViewer.Core.Tests;

/// <summary>
/// Tests for the streaming animation path: container metadata, persistent
/// decoding sessions (WebP + GIF), <see cref="AnimationFrameReader"/> and the
/// byte-bounded <see cref="FrameCache"/>.
/// </summary>
[Collection("NativeLibrary")]
public class AnimationPlaybackTests
{
    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static string WriteTemp(byte[] data)
    {
        var path = Path.Combine(Path.GetTempPath(), $"webpviewer-test-{Guid.NewGuid():N}.webp");
        File.WriteAllBytes(path, data);
        return path;
    }

    // ── Metadata ───────────────────────────────────────────────────────────

    [Fact]
    public void LoadMetadata_AnimatedImage_ReportsPerFrameDurations()
    {
        using var stream = new MemoryStream(TestWebPFactory.CreateAnimated(4, 4));
        var meta = new WebPDecoder().LoadMetadata(stream);

        Assert.Equal(new[] { 100, 200 }, meta.FrameDurationsMs);
        Assert.Equal(300, meta.TotalDurationMs);
    }

    [Fact]
    public void LoadMetadata_AnimatedSample_DurationsMatchFrameCount()
    {
        var meta = new WebPDecoder().LoadMetadata(Sample("animated_sample.webp"));

        Assert.Equal(meta.FrameCount, meta.FrameDurationsMs.Count);
        Assert.All(meta.FrameDurationsMs, d => Assert.True(d > 0));
        Assert.Equal(meta.FrameDurationsMs.Sum(), meta.TotalDurationMs);
    }

    // ── Pixel format ───────────────────────────────────────────────────────

    [Fact]
    public void DecodeFrame_AnimatedImage_ReturnsBgraNotRgba()
    {
        // Frame 0 is green (B=0,G=200,R=0); frame 1 is blue (B=200,G=0,R=0).
        var decoder = new WebPDecoder();
        byte[] webp = TestWebPFactory.CreateAnimated(4, 4);

        byte[] frame1 = decoder.DecodeFrame(new MemoryStream(webp), 1);

        Assert.Equal(200, frame1[0]); // B
        Assert.Equal(0, frame1[1]);   // G
        Assert.Equal(0, frame1[2]);   // R
        Assert.Equal(255, frame1[3]); // A
    }

    // ── WebP session ───────────────────────────────────────────────────────

    [Fact]
    public void WebPSession_ReadNextFrame_WrapsAroundAfterLastFrame()
    {
        var path = WriteTemp(TestWebPFactory.CreateAnimated(4, 4));
        try
        {
            using var session = new WebPDecoder().OpenAnimation(path);
            var buffer = new byte[session.Width * session.Height * 4];

            Assert.Equal(0, session.ReadNextFrame(buffer));
            Assert.Equal(1, session.ReadNextFrame(buffer));
            Assert.Equal(0, session.ReadNextFrame(buffer));
            Assert.Equal(200, buffer[1]); // green again
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WebPSession_SequentialFrames_MatchRandomAccessDecode()
    {
        var path = Sample("animated_sample.webp");
        var decoder = new WebPDecoder();
        using var session = decoder.OpenAnimation(path);
        var buffer = new byte[session.Width * session.Height * 4];

        var checkpoints = new HashSet<int> { 0, 1, 37, session.FrameCount - 1 };
        for (int i = 0; i < session.FrameCount; i++)
        {
            Assert.Equal(i, session.ReadNextFrame(buffer));
            if (checkpoints.Contains(i))
            {
                Assert.True(buffer.AsSpan().SequenceEqual(decoder.DecodeFrame(path, i)), $"Frame {i} differs");
            }
        }
    }

    [Fact]
    public void WebPSession_SeekBackwards_ProducesSameFrame()
    {
        var path = Sample("animated_sample.webp");
        using var session = new WebPDecoder().OpenAnimation(path);
        var a = new byte[session.Width * session.Height * 4];
        var b = new byte[a.Length];

        session.SeekToFrame(20, a);
        session.SeekToFrame(5, b);
        session.SeekToFrame(20, b);

        Assert.True(a.AsSpan().SequenceEqual(b));
    }

    // ── GIF session ────────────────────────────────────────────────────────

    [Fact]
    public void GifSession_SequentialFrames_MatchRandomAccessDecode()
    {
        var path = Sample("gif_sample.gif");
        var decoder = new SkiaImageDecoder();
        using var session = decoder.OpenAnimation(path);
        var buffer = new byte[session.Width * session.Height * 4];

        Assert.True(session.FrameCount > 1);
        for (int i = 0; i < session.FrameCount; i++)
        {
            session.ReadNextFrame(buffer);
            Assert.True(buffer.AsSpan().SequenceEqual(decoder.DecodeFrame(path, i)), $"GIF frame {i} differs");
        }
    }

    [Fact]
    public void GifDecoder_DecodeAllFrames_ReturnsEveryFrame()
    {
        var path = Sample("gif_sample.gif");
        var decoder = new SkiaImageDecoder();
        var meta = decoder.LoadMetadata(path);

        var frames = decoder.DecodeAllFrames(path);

        Assert.Equal(meta.FrameCount, frames.Count);
        Assert.Equal(meta.FrameDurationsMs, frames.Select(f => f.DurationMs));
    }

    // ── AnimationFrameReader ───────────────────────────────────────────────

    [Fact]
    public async Task Reader_PrefetchThenTake_YieldsFramesInOrder()
    {
        using var reader = new AnimationFrameReader(new WebPDecoder().OpenAnimation(Sample("animated_sample.webp")));

        for (int expected = 0; expected < 5; expected++)
        {
            reader.PrefetchNext();
            int index;
            while (!reader.TryTakeFrame(out index))
            {
                await Task.Delay(1);
            }
            Assert.Equal(expected, index);
        }
    }

    [Fact]
    public async Task Reader_ConcurrentSeeks_AreCoalescedToLatestTarget()
    {
        var path = Sample("animated_sample.webp");
        using var reader = new AnimationFrameReader(new WebPDecoder().OpenAnimation(path));
        reader.PrefetchNext();

        var first = reader.SeekAsync(10);
        var second = reader.SeekAsync(30);
        var third = reader.SeekAsync(12);

        var results = await Task.WhenAll(first, second, third);

        Assert.Equal(-1, results[1]);
        Assert.Equal(-1, results[2]);
        Assert.Equal(12, results[0]);
        Assert.True(reader.FrameBuffer.AsSpan().SequenceEqual(new WebPDecoder().DecodeFrame(path, 12)));
    }

    // ── Pipeline ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Pipeline_OpenAnimationAsync_ReturnsSessionForWebPAndGif()
    {
        var pipeline = new ImagePipeline(new IImageDecoder[] { new WebPDecoder(), new SkiaImageDecoder() }, new FrameCache());

        foreach (var name in new[] { "animated_sample.webp", "gif_sample.gif" })
        {
            var image = await pipeline.LoadAsync(Sample(name));
            using var session = await pipeline.OpenAnimationAsync(image);
            Assert.Equal(image.FrameCount, session.FrameCount);
            Assert.Equal(image.Width, session.Width);
            Assert.Equal(image.Height, session.Height);
        }
    }

    // ── FrameCache ─────────────────────────────────────────────────────────

    [Fact]
    public void FrameCache_EvictsLeastRecentlyUsed_WhenOverByteBudget()
    {
        using var cache = new FrameCache(maxFrames: 50, maxBytes: 1000);
        cache.Set("a", new byte[400]);
        cache.Set("b", new byte[400]);
        Assert.True(cache.TryGet("a", out _)); // a becomes most recent

        cache.Set("c", new byte[400]);         // 1200 > 1000 → evict b

        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.Equal(800, cache.CurrentBytes);
    }

    [Fact]
    public void FrameCache_DoesNotStoreFramesLargerThanBudget()
    {
        using var cache = new FrameCache(maxFrames: 50, maxBytes: 1000);
        cache.Set("small", new byte[100]);
        cache.Set("huge", new byte[5000]);

        Assert.False(cache.TryGet("huge", out _));
        Assert.True(cache.TryGet("small", out _));
    }
}
