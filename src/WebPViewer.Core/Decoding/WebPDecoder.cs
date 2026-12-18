using System.Runtime.InteropServices;
using WebPViewer.Core.Models;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// libwebp P/Invoke implementation of <see cref="IWebPDecoder"/>.
/// Decodes both static and animated WebP images.
/// </summary>
/// <remarks>
/// Performance notes:
/// <list type="bullet">
///   <item><description>Metadata is read from the RIFF chunk headers (<see cref="WebPContainer"/>); no pixels are decoded.</description></item>
///   <item><description>Animated frames are produced by a long-lived <see cref="WebPAnimationSession"/>
///   (see <see cref="OpenAnimation"/>), so playback costs one decode per frame.</description></item>
///   <item><description>Compressed bytes are read once into a pinned array; libwebp reads them in place.</description></item>
/// </list>
/// </remarks>
public class WebPDecoder : IWebPDecoder, IAnimatedImageDecoder, IDirectFrameDecoder
{
    /// <summary>
    /// Frames with a duration at or below this value are shown for
    /// <see cref="DefaultFrameDurationMs"/>, matching browser behaviour.
    /// </summary>
    private const int MinFrameDurationMs = 10;
    private const int DefaultFrameDurationMs = 100;

    /// <summary>
    /// Bytes read from the start of a file to obtain static-image metadata.
    /// libwebp only needs the RIFF/VP8/VP8L/VP8X headers for <c>WebPGetInfo</c>.
    /// </summary>
    private const int MetadataHeaderBytes = 64 * 1024;

    /// <inheritdoc />
    public IReadOnlyList<string> SupportedExtensions { get; } = new[] { ".webp" };

    // -------------------------------------------------------------------------
    //  File-path overloads
    // -------------------------------------------------------------------------

    /// <inheritdoc />
    public WebPImage LoadMetadata(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var fs = OpenRead(filePath);
        long length = fs.Length;
        if (length == 0) throw new ArgumentException("Stream is empty", nameof(filePath));

        // Static images: the headers are enough — don't read megabytes of pixel data
        // just to learn the dimensions. Animated images need every ANMF header,
        // so they fall back to reading the whole file.
        if (length > MetadataHeaderBytes)
        {
            byte[] header = new byte[MetadataHeaderBytes];
            fs.ReadExactly(header);
            if (!WebPContainer.IsAnimated(header)
                && NativeInterop.WebPGetInfo(header, (nuint)header.Length, out int w, out int h) != 0)
            {
                return new WebPImage
                {
                    FilePath = filePath,
                    Width = w,
                    Height = h,
                    FrameCount = 1,
                    FileSizeBytes = length,
                    Format = ImageFormat.WebP
                };
            }
            fs.Position = 0;
        }

        return BuildMetadata(ReadStream(fs, pinned: false), filePath);
    }

    /// <inheritdoc />
    public byte[] DecodeFrame(string filePath, int frameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        return DecodeFrameCore(ReadFile(filePath, pinned: true), frameIndex);
    }

    /// <inheritdoc />
    public IReadOnlyList<AnimationFrame> DecodeAllFrames(string filePath)
        => DecodeAllFramesCore(ReadFile(filePath, pinned: true));

    /// <inheritdoc />
    public void DecodeFrameInto(string filePath, int frameIndex, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);

        // Static images don't need a pinned copy: the P/Invoke marshaller pins the array for the call.
        byte[] data = ReadFile(filePath, pinned: false);
        if (frameIndex == 0 && !WebPContainer.IsAnimated(data))
        {
            DecodeStaticInto(data, destination);
            return;
        }

        // Animated frame: libwebp keeps pointers into the data for the decoder's lifetime.
        byte[] pinned = GC.AllocateUninitializedArray<byte>(data.Length, pinned: true);
        data.CopyTo(pinned, 0);
        using var session = WebPAnimationSession.Create(pinned);
        session.SeekToFrame(frameIndex, destination);
    }

    /// <inheritdoc />
    public IAnimationSession OpenAnimation(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return WebPAnimationSession.Open(filePath);
    }

    // -------------------------------------------------------------------------
    //  Stream overloads
    // -------------------------------------------------------------------------

    /// <inheritdoc />
    public WebPImage LoadMetadata(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        string filePath = stream is FileStream fs ? fs.Name : "Stream";
        return BuildMetadata(ReadStream(stream, pinned: false), filePath);
    }

    /// <inheritdoc />
    public byte[] DecodeFrame(Stream stream, int frameIndex)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        return DecodeFrameCore(ReadStream(stream, pinned: true), frameIndex);
    }

    /// <inheritdoc />
    public IReadOnlyList<AnimationFrame> DecodeAllFrames(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return DecodeAllFramesCore(ReadStream(stream, pinned: true));
    }

    // -------------------------------------------------------------------------
    //  Core implementations
    // -------------------------------------------------------------------------

    private static WebPImage BuildMetadata(byte[] data, string filePath)
    {
        if (NativeInterop.WebPGetInfo(data, (nuint)data.Length, out int width, out int height) == 0)
        {
            throw new InvalidDataException("Invalid WebP data: WebPGetInfo failed.");
        }

        int frameCount = 1;
        int loopCount = 0;
        int totalDurationMs = 0;
        int[] durations = Array.Empty<int>();

        if (WebPContainer.TryReadAnimationInfo(data, out var anim))
        {
            width = anim.CanvasWidth;
            height = anim.CanvasHeight;
            frameCount = anim.FrameDurationsMs.Length;
            loopCount = anim.LoopCount;
            durations = new int[frameCount];
            for (int i = 0; i < frameCount; i++)
            {
                durations[i] = NormalizeDuration(anim.FrameDurationsMs[i]);
                totalDurationMs += durations[i];
            }
        }

        return new WebPImage
        {
            FilePath = filePath,
            Width = width,
            Height = height,
            FrameCount = frameCount,
            LoopCount = loopCount,
            TotalDurationMs = totalDurationMs,
            FileSizeBytes = data.Length,
            Format = ImageFormat.WebP,
            FrameDurationsMs = durations
        };
    }

    private static byte[] DecodeFrameCore(byte[] data, int frameIndex)
    {
        // Fast path: static images skip the animation decoder entirely. We must NOT
        // take this shortcut for animated WebP — WebPDecodeBGRA returns the raw first
        // sub-chunk, not the composited canvas (disposal modes, blending, etc.).
        if (frameIndex == 0 && !WebPContainer.IsAnimated(data))
        {
            return DecodeStatic(data);
        }

        using var session = WebPAnimationSession.Create(data);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(session.Width * session.Height * 4);
        session.SeekToFrame(frameIndex, pixels);
        return pixels;
    }

    private static IReadOnlyList<AnimationFrame> DecodeAllFramesCore(byte[] data)
    {
        // Quick magic/header check to avoid calling native API with non-WebP data.
        if (data.Length < 12)
        {
            throw new InvalidDataException("Not a WebP file: data too short.");
        }

        bool isRiff = data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F';
        bool isWebP = data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P';
        if (!isRiff || !isWebP)
        {
            var magic = BitConverter.ToString(data, 0, Math.Min(12, data.Length));
            throw new InvalidDataException($"Not a WebP file (magic: {magic}).");
        }

        if (NativeInterop.WebPGetInfo(data, (nuint)data.Length, out int w, out int h) == 0)
        {
            throw new InvalidDataException("Invalid WebP data.");
        }

        if (!WebPContainer.TryReadAnimationInfo(data, out var anim))
        {
            return new[]
            {
                new AnimationFrame { Index = 0, PixelData = DecodeStatic(data), Width = w, Height = h, DurationMs = 0, TimestampMs = 0 }
            };
        }

        using var session = WebPAnimationSession.Create(data);
        var frames = new List<AnimationFrame>(session.FrameCount);
        int timestamp = 0;

        for (int i = 0; i < session.FrameCount; i++)
        {
            byte[] pixels = GC.AllocateUninitializedArray<byte>(session.Width * session.Height * 4);
            session.ReadNextFrame(pixels);

            int duration = i < anim.FrameDurationsMs.Length
                ? NormalizeDuration(anim.FrameDurationsMs[i])
                : DefaultFrameDurationMs;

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

    private static byte[] DecodeStatic(byte[] data)
    {
        if (NativeInterop.WebPGetInfo(data, (nuint)data.Length, out int w, out int h) == 0)
        {
            throw new InvalidDataException("Invalid WebP data.");
        }

        byte[] pixels = GC.AllocateUninitializedArray<byte>(w * h * 4);
        DecodeStaticInto(data, pixels);
        return pixels;
    }

    /// <summary>
    /// Decodes a static WebP straight into <paramref name="destination"/>
    /// (no native allocation, no intermediate copy).
    /// </summary>
    private static void DecodeStaticInto(byte[] data, Span<byte> destination)
    {
        if (NativeInterop.WebPGetInfo(data, (nuint)data.Length, out int w, out int h) == 0)
        {
            throw new InvalidDataException("Invalid WebP data.");
        }

        int byteCount = w * h * 4;
        if (destination.Length < byteCount)
        {
            throw new ArgumentException($"Destination must be at least {byteCount} bytes.", nameof(destination));
        }

        unsafe
        {
            fixed (byte* dst = destination)
            {
                IntPtr result = NativeInterop.WebPDecodeBGRAInto(data, (nuint)data.Length, (IntPtr)dst, (nuint)byteCount, w * 4);
                if (result == IntPtr.Zero)
                {
                    throw new InvalidDataException("Failed to decode static WebP image.");
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    //  Private helpers
    // -------------------------------------------------------------------------

    private static int NormalizeDuration(int durationMs)
        => durationMs <= MinFrameDurationMs ? DefaultFrameDurationMs : durationMs;

    private static byte[] ReadFile(string filePath, bool pinned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        using var fs = OpenRead(filePath);
        return ReadStream(fs, pinned);
    }

    private static FileStream OpenRead(string filePath)
        => new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
               bufferSize: 1, FileOptions.SequentialScan);

    /// <summary>
    /// Reads the remainder of <paramref name="stream"/> into a single exactly-sized
    /// array (pinned when it will be handed to libwebp's animation decoder).
    /// </summary>
    private static byte[] ReadStream(Stream stream, bool pinned)
    {
        byte[] data;
        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining > int.MaxValue) throw new InvalidDataException("Stream is too large.");
            data = GC.AllocateUninitializedArray<byte>((int)remaining, pinned);
            stream.ReadExactly(data);
        }
        else
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            data = GC.AllocateUninitializedArray<byte>((int)ms.Length, pinned);
            ms.GetBuffer().AsSpan(0, (int)ms.Length).CopyTo(data);
        }

        if (data.Length == 0)
        {
            throw new ArgumentException("Stream is empty", nameof(stream));
        }

        return data;
    }
}
