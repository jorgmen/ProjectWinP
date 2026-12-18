using SkiaSharp;
using WebPViewer.Core.Models;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// SkiaSharp-based decoder that handles PNG, JPEG, GIF, BMP, TIFF, ICO, and any
/// other format supported by the Skia codec bundled with SkiaSharp.
///
/// For animated GIF the decoder uses <see cref="SKCodec"/> to iterate frames
/// and extract per-frame durations, reusing the existing animation loop
/// infrastructure (<see cref="AnimationFrame"/>).
/// </summary>
public class SkiaImageDecoder : IImageDecoder, IAnimatedImageDecoder, IDirectFrameDecoder
{
    // ── Supported extensions ────────────────────────────────────────────────

    private static readonly string[] _extensions =
    [
        ".png",
        ".jpg", ".jpeg",
        ".gif",
        ".bmp",
        ".tiff", ".tif",
        ".ico",
        ".wbmp",
        ".pkm",
        ".ktx",
        ".astc",
        ".avif"
    ];

    /// <inheritdoc />
    public IReadOnlyList<string> SupportedExtensions => _extensions;

    // ── Metadata ────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public WebPImage LoadMetadata(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fileInfo = new FileInfo(filePath);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var format = ExtToFormat(ext);

        using var stream = File.OpenRead(filePath);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidOperationException($"SkiaSharp could not decode '{filePath}'.");

        var info = codec.Info;
        var frameCount = codec.FrameCount;
        if (frameCount == 0) frameCount = 1;

        // Extract per-frame durations for animated formats (GIF)
        var frameDurations = new int[frameCount];
        int totalMs = 0;
        if (frameCount > 1)
        {
            var frameInfos = codec.FrameInfo;
            for (int i = 0; i < frameCount; i++)
            {
                int dur = (frameInfos is not null && i < frameInfos.Length)
                    ? frameInfos[i].Duration   // already in ms for GIF
                    : 100;
                frameDurations[i] = Math.Max(dur, 20);  // clamp to ≥ 20 ms
                totalMs += frameDurations[i];
            }
        }

        return new WebPImage
        {
            FilePath = filePath,
            Width = info.Width,
            Height = info.Height,
            FrameCount = frameCount,
            TotalDurationMs = totalMs,
            FileSizeBytes = fileInfo.Exists ? fileInfo.Length : 0,
            Format = format,
            FrameDurationsMs = frameDurations
        };
    }

    // ── Frame decode ────────────────────────────────────────────────────────

    /// <inheritdoc />
    public byte[] DecodeFrame(string filePath, int frameIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);

        using var data = OpenData(filePath);
        using var codec = CreateCodec(data, filePath);
        var info = BgraInfo(codec);

        // Zero-initialised: animated frames may not cover the whole canvas.
        var pixels = new byte[info.BytesSize];
        DecodeInto(codec, info, pixels, FrameOptions(codec, frameIndex));
        return pixels;
    }

    /// <inheritdoc />
    public void DecodeFrameInto(string filePath, int frameIndex, Span<byte> destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);

        using var data = OpenData(filePath);
        using var codec = CreateCodec(data, filePath);
        var info = BgraInfo(codec);

        if (destination.Length < info.BytesSize)
            throw new ArgumentException($"Destination must be at least {info.BytesSize} bytes.", nameof(destination));

        // Animated frames may not cover the whole canvas: start from transparent.
        if (codec.FrameCount > 1)
            destination[..info.BytesSize].Clear();

        DecodeInto(codec, info, destination, FrameOptions(codec, frameIndex));
    }

    // SKData.Create(path) lets Skia read the file natively (no managed stream adapter).
    private static SKData OpenData(string filePath)
        => SKData.Create(filePath) ?? throw new InvalidOperationException($"Could not read '{filePath}'.");

    private static SKCodec CreateCodec(SKData data, string filePath)
        => SKCodec.Create(data) ?? throw new InvalidOperationException($"SkiaSharp could not decode '{filePath}'.");

    private static SKImageInfo BgraInfo(SKCodec codec)
        => new(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);

    // For frameIndex > 0 Skia composites the frame itself, decoding any required
    // prior frame (disposal / blending) internally.
    private static SKCodecOptions FrameOptions(SKCodec codec, int frameIndex)
        => codec.FrameCount > 1 ? new SKCodecOptions(frameIndex) : new SKCodecOptions();

    /// <inheritdoc />
    public IReadOnlyList<AnimationFrame> DecodeAllFrames(string filePath)
    {
        using var session = (SkiaAnimationSession)OpenAnimation(filePath);
        var frames = new List<AnimationFrame>(session.FrameCount);
        int timestamp = 0;

        for (int i = 0; i < session.FrameCount; i++)
        {
            var pixels = GC.AllocateUninitializedArray<byte>(session.Width * session.Height * 4);
            session.ReadNextFrame(pixels);
            int duration = session.GetFrameDuration(i);
            frames.Add(new AnimationFrame
            {
                Index = i,
                PixelData = pixels,
                Width = session.Width,
                Height = session.Height,
                DurationMs = duration,
                TimestampMs = timestamp
            });
            timestamp += duration;
        }

        return frames;
    }

    /// <inheritdoc />
    public IAnimationSession OpenAnimation(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return SkiaAnimationSession.Open(filePath);
    }

    internal static void DecodeInto(SKCodec codec, SKImageInfo info, Span<byte> destination, SKCodecOptions options)
    {
        SKCodecResult result;
        unsafe
        {
            fixed (byte* ptr = destination)
            {
                result = codec.GetPixels(info, (IntPtr)ptr, options);
            }
        }

        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            throw new InvalidOperationException($"Skia decode failed: {result}");
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static ImageFormat ExtToFormat(string ext) => ext switch
    {
        ".png" => ImageFormat.Png,
        ".jpg" or ".jpeg" => ImageFormat.Jpeg,
        ".gif" => ImageFormat.Gif,
        ".bmp" => ImageFormat.Bmp,
        ".tiff" or ".tif" => ImageFormat.Tiff,
        ".ico" => ImageFormat.Ico,
        ".wbmp" => ImageFormat.Wbmp,
        ".pkm" => ImageFormat.Pkm,
        ".ktx" => ImageFormat.Ktx,
        ".astc" => ImageFormat.Astc,
        ".avif" => ImageFormat.Avif,
        _ => ImageFormat.Png   // generic fallback
    };
}
