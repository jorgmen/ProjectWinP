namespace WebPViewer.Core.Decoding;

/// <summary>
/// A stateful, sequential reader over the frames of an animated image.
/// Keeps the codec (and the compressed file bytes) alive between frames so that
/// playing an animation costs exactly one decode per displayed frame, instead of
/// re-decoding from frame 0 every time.
/// <para>
/// Instances are <b>not</b> thread-safe: callers must serialise access
/// (see <see cref="Services.AnimationFrameReader"/>).
/// </para>
/// </summary>
public interface IAnimationSession : IDisposable
{
    /// <summary>Canvas width in pixels.</summary>
    int Width { get; }

    /// <summary>Canvas height in pixels.</summary>
    int Height { get; }

    /// <summary>Total number of frames.</summary>
    int FrameCount { get; }

    /// <summary>Index of the frame most recently written by this session; -1 before the first read.</summary>
    int CurrentFrameIndex { get; }

    /// <summary>
    /// Decodes the next frame (wrapping to frame 0 after the last one) into
    /// <paramref name="destination"/> as BGRA8888 with straight alpha.
    /// </summary>
    /// <returns>The index of the decoded frame.</returns>
    int ReadNextFrame(Span<byte> destination);

    /// <summary>
    /// Decodes the frame at <paramref name="frameIndex"/> into <paramref name="destination"/>.
    /// Seeking forward continues from the current position; seeking backwards rewinds.
    /// </summary>
    void SeekToFrame(int frameIndex, Span<byte> destination);
}

/// <summary>
/// Implemented by decoders that can open an <see cref="IAnimationSession"/>
/// for animated images (WebP, GIF).
/// </summary>
public interface IAnimatedImageDecoder
{
    /// <summary>Opens a sequential frame reader for the animated image at <paramref name="filePath"/>.</summary>
    IAnimationSession OpenAnimation(string filePath);
}
