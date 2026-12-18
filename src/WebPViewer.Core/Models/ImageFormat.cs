namespace WebPViewer.Core.Models;

/// <summary>
/// Supported image formats for viewing and export.
/// Extended in Sprint 4 (tasks 4.8–4.10) to include PNG, JPEG, and GIF viewer support.
/// </summary>
public enum ImageFormat
{
    /// <summary>WebP format (source and view format).</summary>
    WebP,

    /// <summary>PNG format (lossless — view and export).</summary>
    Png,

    /// <summary>JPEG format (lossy — view and export).</summary>
    Jpeg,

    /// <summary>BMP format (uncompressed export).</summary>
    Bmp,

    /// <summary>GIF format (static or animated — view only; export not supported).</summary>
    Gif,

    Tiff,
    Ico,
    Wbmp,
    Pkm,
    Ktx,
    Astc,
    Avif
}
