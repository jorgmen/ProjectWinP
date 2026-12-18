using System.Buffers.Binary;

namespace WebPViewer.Core.Decoding;

/// <summary>
/// Managed parser for the WebP RIFF container. Reads canvas size, loop count and
/// per-frame durations straight from the VP8X / ANIM / ANMF chunk headers, so
/// animation metadata can be obtained without decoding a single pixel.
/// </summary>
internal static class WebPContainer
{
    private const byte AnimationFlag = 0x02;

    internal readonly record struct AnimationInfo(
        int CanvasWidth,
        int CanvasHeight,
        int LoopCount,
        int[] FrameDurationsMs);

    /// <summary>
    /// Returns <c>true</c> when the data is a RIFF/WEBP container whose VP8X chunk
    /// has the animation flag set.
    /// </summary>
    internal static bool IsAnimated(ReadOnlySpan<byte> data)
    {
        if (!HasRiffWebPHeader(data)) return false;

        int offset = 12;
        while (offset + 8 <= data.Length)
        {
            var tag = data.Slice(offset, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4, 4));

            if (tag.SequenceEqual("VP8X"u8))
            {
                return offset + 9 <= data.Length && (data[offset + 8] & AnimationFlag) != 0;
            }

            long next = offset + 8L + ((size + 1) & ~1u);
            if (next > int.MaxValue) break;
            offset = (int)next;
        }

        return false;
    }

    /// <summary>
    /// Parses the animation chunks. Returns <c>false</c> for static images or
    /// containers that do not carry ANMF frames.
    /// </summary>
    internal static bool TryReadAnimationInfo(ReadOnlySpan<byte> data, out AnimationInfo info)
    {
        info = default;
        if (!HasRiffWebPHeader(data)) return false;

        int canvasWidth = 0, canvasHeight = 0, loopCount = 0;
        bool animated = false;
        var durations = new List<int>();

        int offset = 12;
        while (offset + 8 <= data.Length)
        {
            var tag = data.Slice(offset, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4, 4));
            int payload = offset + 8;

            if (tag.SequenceEqual("VP8X"u8) && payload + 10 <= data.Length)
            {
                animated = (data[payload] & AnimationFlag) != 0;
                canvasWidth = ReadUInt24(data, payload + 4) + 1;
                canvasHeight = ReadUInt24(data, payload + 7) + 1;
                if (!animated) return false;
            }
            else if (tag.SequenceEqual("ANIM"u8) && payload + 6 <= data.Length)
            {
                loopCount = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(payload + 4, 2));
            }
            else if (tag.SequenceEqual("ANMF"u8) && payload + 16 <= data.Length)
            {
                durations.Add(ReadUInt24(data, payload + 12));
            }

            long next = payload + ((size + 1) & ~1u);
            if (next > int.MaxValue) break;
            offset = (int)next;
        }

        if (!animated || durations.Count == 0) return false;

        info = new AnimationInfo(canvasWidth, canvasHeight, loopCount, durations.ToArray());
        return true;
    }

    private static bool HasRiffWebPHeader(ReadOnlySpan<byte> data)
        => data.Length >= 12
           && data[..4].SequenceEqual("RIFF"u8)
           && data.Slice(8, 4).SequenceEqual("WEBP"u8);

    private static int ReadUInt24(ReadOnlySpan<byte> data, int offset)
        => data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
}
