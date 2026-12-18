using WebPViewer.Core.Models;

namespace WebPViewer.Core.Services;

/// <summary>
/// Defines the contract for converting WebP images to other formats.
/// </summary>
public interface IFormatConverter
{
    /// <summary>
    /// Converts a WebP file to the specified output format.
    /// </summary>
    /// <param name="inputPath">Path to the source WebP file.</param>
    /// <param name="outputPath">Path where the converted file will be saved.</param>
    /// <param name="format">Target image format (PNG, JPEG, BMP).</param>
    /// <param name="quality">
    /// Encoder quality, 0–100. Only meaningful for lossy formats (JPEG).
    /// PNG and BMP are lossless; for those this value is ignored.
    /// Defaults to 85.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    Task ConvertAsync(string inputPath, string outputPath, ImageFormat format, int quality = 85, EditOptions? editOptions = null, CancellationToken ct = default);
}
