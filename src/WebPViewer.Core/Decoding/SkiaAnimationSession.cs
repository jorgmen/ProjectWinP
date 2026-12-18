using SkiaSharp;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// <see cref="IAnimationSession"/> for Skia-decoded animations (GIF, animated
/// formats supported by SKCodec). Keeps one <see cref="SKCodec"/> and a
/// composited canvas alive so each new frame is decoded on top of the previous
/// one (<c>SKCodecOptions.PriorFrame</c>) instead of re-decoding from frame 0.
/// </summary>
internal sealed class SkiaAnimationSession : IAnimationSession
{
    private const int MinFrameDurationMs = 20;

    private readonly SKData _data;
    private readonly SKCodec _codec;
    private readonly SKCodecFrameInfo[] _frameInfos;
    private readonly SKImageInfo _info;
    private readonly byte[] _canvas;
    private bool _disposed;

    public int Width => _info.Width;
    public int Height => _info.Height;
    public int FrameCount { get; }
    public int CurrentFrameIndex { get; private set; } = -1;

    private SkiaAnimationSession(SKData data, SKCodec codec)
    {
        _data = data;
        _codec = codec;
        _frameInfos = codec.FrameInfo ?? Array.Empty<SKCodecFrameInfo>();
        FrameCount = Math.Max(codec.FrameCount, 1);
        _info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        _canvas = new byte[_info.BytesSize];
    }

    public static SkiaAnimationSession Open(string filePath)
    {
        // Compressed bytes stay in memory for the session; the file is not kept open
        // (so it can be deleted / renamed while the animation is playing).
        var data = SKData.Create(filePath)
            ?? throw new InvalidOperationException($"Could not read '{filePath}'.");
        var codec = SKCodec.Create(data);
        if (codec is null)
        {
            data.Dispose();
            throw new InvalidOperationException($"SkiaSharp could not decode '{filePath}'.");
        }
        return new SkiaAnimationSession(data, codec);
    }

    /// <summary>Frame duration in milliseconds, clamped like <see cref="SkiaImageDecoder.LoadMetadata"/>.</summary>
    public int GetFrameDuration(int frameIndex)
        => frameIndex < _frameInfos.Length ? Math.Max(_frameInfos[frameIndex].Duration, MinFrameDurationMs) : 100;

    public int ReadNextFrame(Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int next = CurrentFrameIndex + 1 >= FrameCount ? 0 : CurrentFrameIndex + 1;
        DecodeFrame(next);
        CopyCanvas(destination);
        return next;
    }

    public void SeekToFrame(int frameIndex, Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, FrameCount);

        if (frameIndex != CurrentFrameIndex)
        {
            DecodeFrame(frameIndex);
        }
        CopyCanvas(destination);
    }

    private void DecodeFrame(int frameIndex)
    {
        if (FrameCount <= 1)
        {
            SkiaImageDecoder.DecodeInto(_codec, _info, _canvas, new SKCodecOptions());
            CurrentFrameIndex = 0;
            return;
        }

        int priorFrame = -1;
        if (frameIndex > 0 && frameIndex == CurrentFrameIndex + 1 && frameIndex < _frameInfos.Length)
        {
            var info = _frameInfos[frameIndex];
            int previous = frameIndex - 1;

            // The canvas holds the fully composited previous frame. Skia can build on it
            // as long as it is at or after the required frame and was not meant to be
            // restored to an even earlier state.
            if (info.RequiredFrame != -1 && info.RequiredFrame <= previous
                && _frameInfos[previous].DisposalMethod != SKCodecAnimationDisposalMethod.RestorePrevious)
            {
                priorFrame = previous;
            }
        }

        if (priorFrame == -1)
        {
            // Independent frame (or random access): Skia decodes any required
            // frame itself. Start from a transparent canvas.
            Array.Clear(_canvas);
        }

        SkiaImageDecoder.DecodeInto(_codec, _info, _canvas, new SKCodecOptions(frameIndex, priorFrame));
        CurrentFrameIndex = frameIndex;
    }

    private void CopyCanvas(Span<byte> destination)
    {
        if (destination.Length < _canvas.Length)
            throw new ArgumentException($"Destination must be at least {_canvas.Length} bytes.", nameof(destination));
        _canvas.CopyTo(destination);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _codec.Dispose();
        _data.Dispose();
    }
}
