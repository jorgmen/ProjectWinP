using WebPViewer.Core.Models;

namespace WebPViewer.Core.Services;

/// <summary>
/// Defines the image pipeline: load → decode → cache → output.
/// Supports WebP, PNG, JPEG, and GIF via pluggable decoders (tasks 4.8–4.10).
/// </summary>
public interface IImagePipeline
{
    /// <summary>
    /// Returns the set of file extensions handled by all registered decoders.
    /// Each extension is lowercase with a leading dot (e.g. ".webp", ".png").
    /// </summary>
    IReadOnlyList<string> GetSupportedExtensions();

    /// <summary>
    /// Asynchronously loads an image from the specified file path
    /// and returns its metadata. Accepts WebP, PNG, JPEG, and GIF files.
    /// </summary>
    /// <param name="filePath">Absolute path to an image file.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A <see cref="WebPImage"/> with metadata populated.</returns>
    Task<WebPImage> LoadAsync(string filePath, CancellationToken ct = default);

    /// <summary>
    /// Asynchronously retrieves decoded pixel data for a specific frame.
    /// Uses caching to avoid redundant decoding.
    /// </summary>
    /// <param name="image">The image to decode a frame from.</param>
    /// <param name="frameIndex">Zero-based frame index.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Raw BGRA pixel buffer.</returns>
    Task<byte[]> GetFrameAsync(WebPImage image, int frameIndex, CancellationToken ct = default);

    /// <summary>
    /// Opens a sequential frame reader for an animated image. Each frame is decoded
    /// once, on demand, instead of decoding and keeping every frame in memory.
    /// The caller owns (and must dispose) the returned session.
    /// </summary>
    /// <param name="image">An animated image previously returned by <see cref="LoadAsync"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<Decoding.IAnimationSession> OpenAnimationAsync(WebPImage image, CancellationToken ct = default);

    /// <summary>
    /// Decodes a frame straight into <paramref name="destination"/> (typically the
    /// native pixel buffer of a UI bitmap) on a background thread. Nothing is cached
    /// and no intermediate array is allocated when the decoder supports it.
    /// </summary>
    /// <param name="image">The image to decode a frame from.</param>
    /// <param name="frameIndex">Zero-based frame index.</param>
    /// <param name="destination">BGRA8888 buffer of at least <c>Width * Height * 4</c> bytes.
    /// It must stay valid, and must not be read, until the returned task completes.</param>
    /// <param name="ct">Cancellation token.</param>
    Task DecodeFrameIntoAsync(WebPImage image, int frameIndex, Memory<byte> destination, CancellationToken ct = default);
}
