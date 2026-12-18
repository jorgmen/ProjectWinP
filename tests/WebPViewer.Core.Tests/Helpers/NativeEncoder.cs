using System.Runtime.InteropServices;

namespace WebPViewer.Core.Tests.Helpers;

/// <summary>
/// Test-only P/Invoke wrappers for libwebp encoding functions.
/// Used exclusively to generate valid in-memory WebP fixtures for unit tests.
/// </summary>
internal static partial class NativeEncoder
{
    private const string LibWebP = "libwebp";

    /// <summary>
    /// Encodes BGRA pixel data to lossless WebP format.
    /// </summary>
    /// <returns>Number of bytes in the output buffer, or 0 on error.</returns>
    [LibraryImport(LibWebP, EntryPoint = "WebPEncodeLosslessBGRA")]
    internal static partial nuint WebPEncodeLosslessBGRA(
        [In] byte[] bgra,
        int width,
        int height,
        int stride,
        out IntPtr output);

    /// <summary>
    /// Encodes RGBA pixel data to lossless WebP format.
    /// </summary>
    /// <returns>Number of bytes in the output buffer, or 0 on error.</returns>
    [LibraryImport(LibWebP, EntryPoint = "WebPEncodeLosslessRGBA")]
    internal static partial nuint WebPEncodeLosslessRGBA(
        [In] byte[] rgba,
        int width,
        int height,
        int stride,
        out IntPtr output);

    /// <summary>
    /// Frees memory allocated by WebP encode functions.
    /// </summary>
    [LibraryImport(LibWebP, EntryPoint = "WebPFree")]
    internal static partial void WebPFree(IntPtr ptr);
}
