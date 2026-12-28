using WebPViewer.Core.Models;

namespace WebPViewer.Core.Services;

/// <summary>
/// Defines the contract for converting images between formats.
/// </summary>
public interface IFormatConverter
{
    /// <summary>
    /// Converts an image file to the specified output format. The output file is only
    /// created or replaced once the conversion has succeeded.
    /// </summary>
    /// <param name="inputPath">Path to the source image file.</param>
    /// <param name="outputPath">Path where the converted file will be saved.</param>
    /// <param name="format">Target image format (PNG, JPEG, WebP, AVIF).</param>
    /// <param name="quality">
    /// Encoder quality, 0–100, for the lossy formats (JPEG, WebP, AVIF).
    /// PNG is lossless and ignores it.
    /// Defaults to 85.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    Task ConvertAsync(string inputPath, string outputPath, ImageFormat format, int quality = 85, EditOptions? editOptions = null, CancellationToken ct = default);
}
