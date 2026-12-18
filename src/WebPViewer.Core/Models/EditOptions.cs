namespace WebPViewer.Core.Models;

/// <summary>
/// Contains parameters for basic image editing operations.
/// </summary>
public class EditOptions
{
    /// <summary>
    /// Rotation angle in degrees (0, 90, 180, 270).
    /// </summary>
    public int RotationDegrees { get; set; } = 0;

    /// <summary>
    /// Whether the image is flipped horizontally.
    /// </summary>
    public bool FlipHorizontal { get; set; }

    /// <summary>
    /// Whether the image is flipped vertically.
    /// </summary>
    public bool FlipVertical { get; set; }

    /// <summary>
    /// The crop rectangle in the original image coordinates.
    /// If null, no cropping is applied.
    /// </summary>
    public System.Drawing.Rectangle? CropRect { get; set; }

    /// <summary>
    /// The target width for resizing. If null, original width is used.
    /// </summary>
    public int? ResizeWidth { get; set; }

    /// <summary>
    /// The target height for resizing. If null, original height is used.
    /// </summary>
    public int? ResizeHeight { get; set; }

    /// <summary>
    /// Checks if any editing operations are specified.
    /// </summary>
    public bool HasEdits =>
        RotationDegrees != 0 ||
        FlipHorizontal ||
        FlipVertical ||
        CropRect.HasValue ||
        ResizeWidth.HasValue ||
        ResizeHeight.HasValue;
}
