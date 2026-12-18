using System.Runtime.InteropServices;

namespace WebPViewer.Core.Tests.Helpers;

/// <summary>
/// Generates valid in-memory WebP byte arrays for unit testing.
/// Uses libwebp's own encoder so fixtures are guaranteed to be decodable.
/// </summary>
internal static class TestWebPFactory
{
    // ---------------------------------------------------------------------------
    //  Static WebP helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Creates a lossless WebP encoded from a block of solid BGRA colour.
    /// </summary>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="b">Blue channel value (0–255).</param>
    /// <param name="g">Green channel value (0–255).</param>
    /// <param name="r">Red channel value (0–255).</param>
    /// <param name="a">Alpha channel value (0–255).</param>
    /// <returns>WebP file bytes ready to feed into a <see cref="MemoryStream"/>.</returns>
    public static byte[] CreateStaticBGRA(int width, int height, byte b = 0, byte g = 128, byte r = 0, byte a = 255)
    {
        int stride = width * 4;
        byte[] bgra = new byte[stride * height];

        for (int i = 0; i < width * height; i++)
        {
            bgra[i * 4 + 0] = b;
            bgra[i * 4 + 1] = g;
            bgra[i * 4 + 2] = r;
            bgra[i * 4 + 3] = a;
        }

        nuint size = NativeEncoder.WebPEncodeLosslessBGRA(bgra, width, height, stride, out IntPtr ptr);
        if (size == 0 || ptr == IntPtr.Zero)
        {
            throw new InvalidOperationException($"WebPEncodeLosslessBGRA failed for {width}×{height}.");
        }

        try
        {
            byte[] webpData = new byte[(int)size];
            Marshal.Copy(ptr, webpData, 0, (int)size);
            return webpData;
        }
        finally
        {
            NativeEncoder.WebPFree(ptr);
        }
    }

    /// <summary>
    /// Returns a 4×4 green static WebP (default fixture for most tests).
    /// </summary>
    public static byte[] DefaultStatic() => CreateStaticBGRA(4, 4, b: 0, g: 200, r: 0, a: 255);

    // ---------------------------------------------------------------------------
    //  Animated WebP helpers (hand-assembled RIFF container)
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Builds a minimal 2-frame animated WebP by hand-assembling the RIFF
    /// container around two lossless VP8L bitstreams.
    /// Frame 0 = green (100 ms), Frame 1 = blue (200 ms).
    /// </summary>
    /// <param name="width">Canvas width in pixels.</param>
    /// <param name="height">Canvas height in pixels.</param>
    public static byte[] CreateAnimated(int width = 4, int height = 4)
    {
        // Encode two raw VP8L frames (strip the outer RIFF+WEBP+VP8L wrapper to
        // get the bare bitstream that goes inside ANMF → then we rebuild them).
        byte[] frame0WebP = CreateStaticBGRA(width, height, b: 0,   g: 200, r: 0,   a: 255); // green
        byte[] frame1WebP = CreateStaticBGRA(width, height, b: 200, g: 0,   r: 0,   a: 255); // blue

        // Each CreateStaticBGRA() returns a self-contained WebP file:
        //   RIFF[size]WEBP VP8L[size][bitstream]
        // The ANMF payload embeds the bare VP8L chunk (tag + size + data).
        byte[] vp8lChunk0 = ExtractVP8LChunk(frame0WebP);
        byte[] vp8lChunk1 = ExtractVP8LChunk(frame1WebP);

        // Durations (ms): frame 0 = 100 ms, frame 1 = 200 ms
        return AssembleAnimatedWebP(width, height, new[]
        {
            (vp8lChunk0, 100),
            (vp8lChunk1, 200),
        });
    }

    // ---------------------------------------------------------------------------
    //  Private helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Extracts the VP8L chunk bytes (FourCC + size + data) from a full WebP file.
    /// </summary>
    private static byte[] ExtractVP8LChunk(byte[] webpFile)
    {
        // Layout: RIFF(4) size(4) WEBP(4) [chunks...]
        // A chunk is: FourCC(4) chunkSize(4) chunkData(chunkSize)
        int offset = 12; // skip RIFF header + WEBP marker
        while (offset + 8 <= webpFile.Length)
        {
            string tag = System.Text.Encoding.ASCII.GetString(webpFile, offset, 4);
            int chunkSize = BitConverter.ToInt32(webpFile, offset + 4);
            if (tag == "VP8L")
            {
                int totalChunkBytes = 8 + chunkSize;
                byte[] chunk = new byte[totalChunkBytes];
                Buffer.BlockCopy(webpFile, offset, chunk, 0, totalChunkBytes);
                return chunk;
            }
            offset += 8 + ((chunkSize + 1) & ~1); // advance past chunk, align to 2 bytes
        }
        throw new InvalidDataException("VP8L chunk not found in WebP file.");
    }

    /// <summary>
    /// Assembles a RIFF animated WebP container from pre-encoded VP8L chunks.
    /// </summary>
    private static byte[] AssembleAnimatedWebP(
        int width,
        int height,
        (byte[] Vp8lChunk, int DurationMs)[] frames)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // --- RIFF header placeholder ---
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(0u);          // placeholder for file size
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WEBP"));

        // --- VP8X chunk (10-byte payload) ---
        // ANIMATION_FLAG = 0x00000002
        bw.Write(System.Text.Encoding.ASCII.GetBytes("VP8X"));
        bw.Write(10u);         // chunk size
        bw.Write(0x00000002u); // flags: Animation
        WriteUInt24LE(bw, (uint)(width  - 1)); // canvas width  - 1
        WriteUInt24LE(bw, (uint)(height - 1)); // canvas height - 1

        // --- ANIM chunk (6-byte payload) ---
        bw.Write(System.Text.Encoding.ASCII.GetBytes("ANIM"));
        bw.Write(6u);          // chunk size
        bw.Write(0xFFFFFFFFu); // background colour (white, BGRA)
        bw.Write((ushort)0);   // loop count (0 = infinite)

        // --- ANMF chunks ---
        foreach ((byte[] vp8lChunk, int durationMs) in frames)
        {
            // ANMF payload: X(3) Y(3) W-1(3) H-1(3) duration(3) flags(1) frame_data
            int anmfPayload = 3 + 3 + 3 + 3 + 3 + 1 + vp8lChunk.Length;

            bw.Write(System.Text.Encoding.ASCII.GetBytes("ANMF"));
            bw.Write((uint)anmfPayload);
            WriteUInt24LE(bw, 0);                    // Frame X / 2
            WriteUInt24LE(bw, 0);                    // Frame Y / 2
            WriteUInt24LE(bw, (uint)(width  - 1));   // Frame width  - 1
            WriteUInt24LE(bw, (uint)(height - 1));   // Frame height - 1
            WriteUInt24LE(bw, (uint)durationMs);     // Duration ms
            bw.Write((byte)0x00);                    // Flags (no alpha blending, dispose=0)
            bw.Write(vp8lChunk);

            // Pad to even size
            if (anmfPayload % 2 != 0) bw.Write((byte)0);
        }

        // --- Patch RIFF file size ---
        long totalLength = ms.Position;
        ms.Position = 4;
        bw.Write((uint)(totalLength - 8)); // RIFF size = total - 8 (RIFF tag + size field)
        ms.Position = totalLength;

        return ms.ToArray();
    }

    private static void WriteUInt24LE(BinaryWriter bw, uint value)
    {
        bw.Write((byte)(value & 0xFF));
        bw.Write((byte)((value >> 8) & 0xFF));
        bw.Write((byte)((value >> 16) & 0xFF));
    }
}
