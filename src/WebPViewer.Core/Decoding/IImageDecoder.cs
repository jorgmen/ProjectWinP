using WebPViewer.Core.Models;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// Abstraction for format-specific image decoders (task 4.12 pre-requisite).
/// Implementations exist for WebP (via libwebp P/Invoke), AVIF (via Magick.NET) and the
/// formats decoded by SkiaSharp: PNG, JPEG, GIF, BMP, ICO and WBMP.
/// </summary>
public interface IImageDecoder
{
    /// <summary>
    /// Returns the file extensions handled by this decoder (e.g. ".png", ".jpg").
    /// Extensions must be lowercase and include the leading dot.
    /// </summary>
    IReadOnlyList<string> SupportedExtensions { get; }

    /// <summary>
    /// Loads image metadata (dimensions, frame count, durations) without decoding pixels.
    /// </summary>
    WebPImage LoadMetadata(string filePath);

    /// <summary>
    /// Decodes a single frame and returns a raw BGRA8888 pixel buffer.
    /// </summary>
    byte[] DecodeFrame(string filePath, int frameIndex);

    /// <summary>
    /// Decodes all frames from an animated image in a single pass.
    /// This avoids the O(N²) cost of calling <see cref="DecodeFrame"/> for each
    /// index sequentially, since many codecs must iterate from frame 0 every time.
    /// </summary>
    /// <param name="filePath">Absolute path to the image file.</param>
    /// <returns>List of decoded animation frames with pixel data and timing.</returns>
    IReadOnlyList<Models.AnimationFrame> DecodeAllFrames(string filePath);
}
