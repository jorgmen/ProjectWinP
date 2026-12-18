namespace WebPViewer.Shared.Abstractions;

/// <summary>
/// UI-facing service contract for the image viewer functionality.
/// Implemented by platform-specific UI layers.
/// </summary>
public interface IImageViewerService
{
    /// <summary>
    /// Displays the specified pixel data as an image in the UI.
    /// </summary>
    /// <param name="pixelData">Raw BGRA pixel buffer.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    void DisplayImage(byte[] pixelData, int width, int height);

    /// <summary>
    /// Gets the current display dimensions of the viewer control.
    /// </summary>
    /// <returns>Tuple of (width, height) in device-independent pixels.</returns>
    (double Width, double Height) GetViewerSize();
}
