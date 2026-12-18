using System.Runtime.InteropServices;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// <see cref="IAnimationSession"/> over a single, long-lived libwebp
/// <c>WebPAnimDecoder</c>. The compressed bytes live on the pinned object heap
/// for the lifetime of the session (libwebp keeps pointers into them), so no
/// unmanaged copy is needed.
/// </summary>
internal sealed class WebPAnimationSession : IAnimationSession
{
    private readonly byte[] _data;
    private IntPtr _decoder;

    /// <summary>libwebp's canvas for <see cref="CurrentFrameIndex"/> (valid until the next GetNext/Reset).</summary>
    private IntPtr _lastFrame;

    public int Width { get; }
    public int Height { get; }
    public int FrameCount { get; }
    public int CurrentFrameIndex { get; private set; } = -1;

    private WebPAnimationSession(byte[] pinnedData, IntPtr decoder, NativeInterop.WebPAnimInfo info)
    {
        _data = pinnedData;
        _decoder = decoder;
        Width = (int)info.CanvasWidth;
        Height = (int)info.CanvasHeight;
        FrameCount = (int)info.FrameCount;
    }

    /// <summary>Creates a session from a file on disk.</summary>
    public static WebPAnimationSession Open(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                      bufferSize: 1, FileOptions.SequentialScan);
        long length = fs.Length;
        if (length == 0) throw new InvalidDataException("File is empty.");
        if (length > int.MaxValue) throw new InvalidDataException("File is too large.");

        // Pinned object heap: stable address for libwebp without an extra native copy.
        byte[] data = GC.AllocateUninitializedArray<byte>((int)length, pinned: true);
        fs.ReadExactly(data);
        return Create(data);
    }

    /// <summary>Creates a session over an array allocated with <c>pinned: true</c>.</summary>
    internal static WebPAnimationSession Create(byte[] pinnedData)
    {
        var webpData = new NativeInterop.WebPData
        {
            Bytes = Marshal.UnsafeAddrOfPinnedArrayElement(pinnedData, 0),
            Size = (nuint)pinnedData.Length
        };

        IntPtr decoder = NativeInterop.WebPAnimDecoderNewBgra(ref webpData);
        if (decoder == IntPtr.Zero)
        {
            throw new InvalidDataException("Failed to initialize WebP animation decoder.");
        }

        if (NativeInterop.WebPAnimDecoderGetInfo(decoder, out var info) == 0 || info.FrameCount == 0)
        {
            NativeInterop.WebPAnimDecoderDelete(decoder);
            throw new InvalidDataException("Failed to get WebP animation info.");
        }

        return new WebPAnimationSession(pinnedData, decoder, info);
    }

    public int ReadNextFrame(Span<byte> destination)
    {
        ThrowIfDisposed();

        if (NativeInterop.WebPAnimDecoderHasMoreFrames(_decoder) == 0)
        {
            Rewind();
        }

        DecodeNextInto(destination);
        return CurrentFrameIndex;
    }

    public void SeekToFrame(int frameIndex, Span<byte> destination)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, FrameCount);

        if (frameIndex == CurrentFrameIndex && _lastFrame != IntPtr.Zero)
        {
            CopyFrame(_lastFrame, destination);
            return;
        }

        if (frameIndex < CurrentFrameIndex)
        {
            Rewind();
        }

        // Intermediate frames are composited by libwebp into its own canvas;
        // only the requested one is copied out.
        while (CurrentFrameIndex < frameIndex - 1)
        {
            DecodeNextInto(Span<byte>.Empty);
        }

        DecodeNextInto(destination);
    }

    private void Rewind()
    {
        NativeInterop.WebPAnimDecoderReset(_decoder);
        CurrentFrameIndex = -1;
        _lastFrame = IntPtr.Zero;
    }

    private void DecodeNextInto(Span<byte> destination)
    {
        if (NativeInterop.WebPAnimDecoderGetNext(_decoder, out IntPtr buffer, out _) == 0)
        {
            _lastFrame = IntPtr.Zero;
            throw new InvalidDataException($"Failed to decode frame at index {CurrentFrameIndex + 1}.");
        }

        CurrentFrameIndex++;
        _lastFrame = buffer;

        if (!destination.IsEmpty)
        {
            CopyFrame(buffer, destination);
        }
    }

    private void CopyFrame(IntPtr frame, Span<byte> destination)
    {
        int byteCount = Width * Height * 4;
        if (destination.Length < byteCount)
        {
            throw new ArgumentException($"Destination must be at least {byteCount} bytes.", nameof(destination));
        }

        unsafe
        {
            new ReadOnlySpan<byte>((void*)frame, byteCount).CopyTo(destination);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_decoder == IntPtr.Zero, this);

    public void Dispose()
    {
        if (_decoder != IntPtr.Zero)
        {
            NativeInterop.WebPAnimDecoderDelete(_decoder);
            _decoder = IntPtr.Zero;
            _lastFrame = IntPtr.Zero;
        }
        GC.KeepAlive(_data);
    }
}
