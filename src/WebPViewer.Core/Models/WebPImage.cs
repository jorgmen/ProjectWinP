namespace WebPViewer.Core.Models;

/// <summary>
/// Represents a loaded image with its metadata.
/// Supports WebP (static and animated), PNG, JPEG, and GIF formats.
/// The class name is kept as <c>WebPImage</c> for backward compatibility;
/// the <see cref="Format"/> property identifies the actual format.
/// </summary>
public sealed class WebPImage
{
    /// <summary>
    /// Gets or sets the file path of the source image.
    /// </summary>
    public required string FilePath { get; init; }

    /// <summary>
    /// Gets the width of the image (or canvas width for animations) in pixels.
    /// </summary>
    public required int Width { get; init; }

    /// <summary>
    /// Gets the height of the image (or canvas height for animations) in pixels.
    /// </summary>
    public required int Height { get; init; }

    /// <summary>
    /// Gets whether this image contains animation frames.
    /// </summary>
    public bool IsAnimated => FrameCount > 1;

    /// <summary>
    /// Gets the total number of frames. 1 for static images.
    /// </summary>
    public required int FrameCount { get; init; }

    /// <summary>
    /// Gets the animation loop count. 0 means infinite loop.
    /// Only meaningful when <see cref="IsAnimated"/> is true.
    /// </summary>
    public int LoopCount { get; init; }

    /// <summary>
    /// Gets the total duration of the animation in milliseconds.
    /// 0 for static images.
    /// </summary>
    public int TotalDurationMs { get; init; }

    /// <summary>
    /// Gets the file size in bytes.
    /// </summary>
    public long FileSizeBytes { get; init; }

    /// <summary>
    /// Gets the detected format of this image.
    /// Defaults to <see cref="ImageFormat.WebP"/> for backward compatibility.
    /// </summary>
    public ImageFormat Format { get; init; } = ImageFormat.WebP;

    /// <summary>Per-frame durations in milliseconds (for animated GIF/WebP). May be empty for static images.</summary>
    public IReadOnlyList<int> FrameDurationsMs { get; init; } = Array.Empty<int>();
}
