using System.Runtime.InteropServices;
using SkiaSharp;

namespace WebPViewer.Core.Decoding;

/// <summary>Turns pixels stored with an EXIF orientation into the upright image.</summary>
internal static class ExifOrientation
{
    // Rotating reads rows and writes columns; small tiles keep both in the CPU cache.
    private const int TileSize = 32;

    /// <summary>True when the upright image has the encoded width and height exchanged.</summary>
    public static bool SwapsAxes(SKEncodedOrigin orientation) => orientation
        is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
        or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>
    /// Copies 32-bit pixels of a <paramref name="width"/> × <paramref name="height"/> encoded
    /// image into <paramref name="destination"/>, rotated and mirrored to be upright.
    /// </summary>
    public static void CopyUpright(ReadOnlySpan<byte> source, int width, int height, SKEncodedOrigin orientation, Span<byte> destination)
    {
        var from = MemoryMarshal.Cast<byte, uint>(source)[..(width * height)];
        var to = MemoryMarshal.Cast<byte, uint>(destination)[..(width * height)];

        // Position in the upright image of the first encoded pixel, and how far it moves
        // for each encoded column (stepX) and row (stepY).
        int last = width * height - 1;
        var (start, stepX, stepY) = orientation switch
        {
            SKEncodedOrigin.TopRight => (width - 1, -1, width),
            SKEncodedOrigin.BottomRight => (last, -1, -width),
            SKEncodedOrigin.BottomLeft => (last - (width - 1), 1, -width),
            SKEncodedOrigin.LeftTop => (0, height, 1),
            SKEncodedOrigin.RightTop => (height - 1, height, -1),
            SKEncodedOrigin.RightBottom => (last, -height, -1),
            SKEncodedOrigin.LeftBottom => (last - (height - 1), -height, 1),
            _ => (0, 1, width)
        };

        for (int tileY = 0; tileY < height; tileY += TileSize)
        {
            int endY = Math.Min(tileY + TileSize, height);
            for (int tileX = 0; tileX < width; tileX += TileSize)
            {
                int endX = Math.Min(tileX + TileSize, width);
                for (int y = tileY; y < endY; y++)
                {
                    int target = start + tileX * stepX + y * stepY;
                    foreach (uint pixel in from[(y * width + tileX)..(y * width + endX)])
                    {
                        to[target] = pixel;
                        target += stepX;
                    }
                }
            }
        }
    }
}
