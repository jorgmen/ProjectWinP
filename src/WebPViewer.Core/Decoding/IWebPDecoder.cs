namespace WebPViewer.Core.Decoding;

/// <summary>
/// Defines the contract for decoding WebP images (static and animated).
/// </summary>
public interface IWebPDecoder : IImageDecoder
{
    /// <summary>
    /// Loads metadata (dimensions, frame count, etc.) from a WebP stream.
    /// </summary>
    /// <param name="stream">A readable stream containing WebP data.</param>
    /// <returns>A <see cref="Models.WebPImage"/> with metadata populated.</returns>
    Models.WebPImage LoadMetadata(Stream stream);

    /// <summary>
    /// Decodes a single frame from a WebP stream.
    /// </summary>
    /// <param name="stream">A readable stream containing WebP data.</param>
    /// <param name="frameIndex">Zero-based frame index (0 for static images).</param>
    /// <returns>Raw BGRA pixel buffer for the requested frame.</returns>
    byte[] DecodeFrame(Stream stream, int frameIndex);

    /// <summary>
    /// Decodes all frames from an animated WebP stream.
    /// </summary>
    /// <param name="stream">A readable stream containing animated WebP data.</param>
    /// <returns>List of decoded animation frames with pixel data and timing.</returns>
    IReadOnlyList<Models.AnimationFrame> DecodeAllFrames(Stream stream);
}
