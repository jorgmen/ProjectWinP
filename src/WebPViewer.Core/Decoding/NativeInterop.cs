using System.Runtime.InteropServices;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// Raw P/Invoke signatures for libwebp native library.
/// Reference: https://developers.google.com/speed/webp/docs/api
/// </summary>
internal static partial class NativeInterop
{
    private const string LibWebP = "libwebp";
    private const string LibWebPDemux = "libwebpdemux";

    // --- Basic Decoding API ---

    /// <summary>
    /// Retrieves basic image info (width, height) from WebP data.
    /// </summary>
    [LibraryImport(LibWebP, EntryPoint = "WebPGetInfo")]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int WebPGetInfo(
        [In] byte[] data,
        nuint dataSize,
        out int width,
        out int height);

    /// <summary>
    /// Decodes WebP data into BGRA pixel format.
    /// </summary>
    [LibraryImport(LibWebP, EntryPoint = "WebPDecodeBGRA")]
    internal static partial IntPtr WebPDecodeBGRA(
        [In] byte[] data,
        nuint dataSize,
        out int width,
        out int height);

    /// <summary>
    /// Decodes WebP data into a caller-provided BGRA buffer (no native allocation).
    /// Returns <paramref name="output"/> on success, <see cref="IntPtr.Zero"/> on failure.
    /// </summary>
    [LibraryImport(LibWebP, EntryPoint = "WebPDecodeBGRAInto")]
    internal static partial IntPtr WebPDecodeBGRAInto(
        [In] byte[] data,
        nuint dataSize,
        IntPtr output,
        nuint outputBufferSize,
        int outputStride);

    /// <summary>
    /// Frees memory allocated by WebP decode functions.
    /// </summary>
    [LibraryImport(LibWebP, EntryPoint = "WebPFree")]
    internal static partial void WebPFree(IntPtr ptr);

    // --- Animation Decoding API ---

    /// <summary>
    /// Creates a new WebP animation decoder instance.
    /// This is the internal versioned entry point; the public API macro
    /// <c>WebPAnimDecoderNew</c> is inlined in the C header and calls this.
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderNewInternal")]
    private static partial IntPtr WebPAnimDecoderNewInternal(
        ref WebPData webpData,
        IntPtr decOptions,
        int abiVersion);

    /// <summary>ABI version constant matching the bundled libwebpdemux build.</summary>
    private const int WebPDemuxAbiVersion = 0x0107;

    /// <summary>
    /// Public wrapper that forwards to <c>WebPAnimDecoderNewInternal</c> with
    /// the correct ABI version, matching the behaviour of the C header macro.
    /// </summary>
    internal static IntPtr WebPAnimDecoderNew(ref WebPData webpData, IntPtr decOptions)
        => WebPAnimDecoderNewInternal(ref webpData, decOptions, WebPDemuxAbiVersion);

    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderOptionsInitInternal")]
    [return: MarshalAs(UnmanagedType.I4)]
    private static partial int WebPAnimDecoderOptionsInitInternal(ref WebPAnimDecoderOptions options, int abiVersion);

    /// <summary>
    /// Initialises <see cref="WebPAnimDecoderOptions"/> with libwebp defaults
    /// (equivalent to the <c>WebPAnimDecoderOptionsInit</c> header macro).
    /// </summary>
    internal static bool WebPAnimDecoderOptionsInit(ref WebPAnimDecoderOptions options)
        => WebPAnimDecoderOptionsInitInternal(ref options, WebPDemuxAbiVersion) != 0;

    /// <summary>
    /// Creates an animation decoder that outputs BGRA (straight alpha), the same
    /// layout produced by <see cref="WebPDecodeBGRA"/> for static images.
    /// Without explicit options libwebp defaults to RGBA, which swaps the red and
    /// blue channels when the buffer is displayed as BGRA.
    /// </summary>
    internal static IntPtr WebPAnimDecoderNewBgra(ref WebPData webpData)
    {
        var options = default(WebPAnimDecoderOptions);
        if (!WebPAnimDecoderOptionsInit(ref options))
        {
            return IntPtr.Zero;
        }

        options.ColorMode = ModeBgra;
        options.UseThreads = 1;

        unsafe
        {
            return WebPAnimDecoderNewInternal(ref webpData, (IntPtr)(&options), WebPDemuxAbiVersion);
        }
    }

    /// <summary>
    /// Rewinds the animation decoder so the next <c>GetNext</c> returns frame 0.
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderReset")]
    internal static partial void WebPAnimDecoderReset(IntPtr decoder);

    /// <summary>
    /// Checks if there are more frames to decode.
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderHasMoreFrames")]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int WebPAnimDecoderHasMoreFrames(IntPtr decoder);

    /// <summary>
    /// Decodes the next animation frame.
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderGetNext")]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int WebPAnimDecoderGetNext(
        IntPtr decoder,
        out IntPtr buffer,
        out int timestamp);

    /// <summary>
    /// Gets animation info (canvas size, frame count, etc.).
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderGetInfo")]
    [return: MarshalAs(UnmanagedType.I4)]
    internal static partial int WebPAnimDecoderGetInfo(
        IntPtr decoder,
        out WebPAnimInfo info);

    /// <summary>
    /// Deletes the animation decoder and frees associated memory.
    /// </summary>
    [LibraryImport(LibWebPDemux, EntryPoint = "WebPAnimDecoderDelete")]
    internal static partial void WebPAnimDecoderDelete(IntPtr decoder);

    // --- Native Structures ---

    /// <summary><c>WEBP_CSP_MODE.MODE_BGRA</c>.</summary>
    internal const int ModeBgra = 3;

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct WebPAnimDecoderOptions
    {
        public int ColorMode;   // WEBP_CSP_MODE
        public int UseThreads;  // 0 or 1
        public fixed uint Padding[7];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WebPData
    {
        public IntPtr Bytes;
        public nuint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WebPAnimInfo
    {
        public uint CanvasWidth;
        public uint CanvasHeight;
        public uint LoopCount;
        public uint BgColor;
        public uint FrameCount;
        // Padding fields reserved by libwebp
        public uint Pad0;
        public uint Pad1;
        public uint Pad2;
        public uint Pad3;
    }
}
