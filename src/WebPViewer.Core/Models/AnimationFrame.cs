namespace WebPViewer.Core.Models;

/// <summary>
/// Represents a single decoded frame from an animated WebP image.
/// </summary>
public sealed class AnimationFrame
{
    /// <summary>
    /// Gets the zero-based frame index.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>
    /// Gets the raw BGRA pixel data for this frame.
    /// </summary>
    public required byte[] PixelData { get; init; }

    /// <summary>
    /// Gets the frame width in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    /// Gets the frame height in pixels.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    /// Gets the display duration of this frame in milliseconds.
    /// </summary>
    public required int DurationMs { get; init; }

    /// <summary>
    /// Gets the timestamp (in ms) at which this frame should be displayed.
    /// </summary>
    public int TimestampMs { get; init; }
}
