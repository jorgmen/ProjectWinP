using System.Drawing;

namespace WebPViewer.Core.Models;

/// <summary>
/// Size and position math shared by the export and the on-screen preview, so both
/// show the same result. Edits apply in this order: crop, then flip, then rotate.
/// </summary>
public static class EditGeometry
{
    /// <summary>Limits a crop rectangle to the image, keeping at least one pixel.</summary>
    public static Rectangle ClampCrop(Rectangle crop, int imageWidth, int imageHeight)
    {
        int left = Math.Clamp(crop.Left, 0, imageWidth - 1);
        int top = Math.Clamp(crop.Top, 0, imageHeight - 1);
        int right = Math.Clamp(crop.Right, left + 1, imageWidth);
        int bottom = Math.Clamp(crop.Bottom, top + 1, imageHeight);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>The part of the source image that is kept: the crop, or the whole image.</summary>
    public static Rectangle GetKeptArea(EditOptions options, int imageWidth, int imageHeight)
        => options.CropRect is { } crop
            ? ClampCrop(crop, imageWidth, imageHeight)
            : new Rectangle(0, 0, imageWidth, imageHeight);

    /// <summary>Size of an area once rotated by a multiple of 90 degrees.</summary>
    public static Size GetRotatedSize(Size area, int rotationDegrees)
        => rotationDegrees % 180 == 0 ? area : new Size(area.Height, area.Width);

    /// <summary>
    /// Where to place the top-left corner of the unrotated image, which is flipped and
    /// rotated around its own center, so that <paramref name="area"/> exactly fills a
    /// viewport of size <see cref="GetRotatedSize"/>.
    /// </summary>
    public static PointF GetImageOffset(Rectangle area, EditOptions options, int imageWidth, int imageHeight)
    {
        // Vector from the image center to the area center, flipped then rotated.
        double dx = area.X + area.Width / 2.0 - imageWidth / 2.0;
        double dy = area.Y + area.Height / 2.0 - imageHeight / 2.0;
        if (options.FlipHorizontal) dx = -dx;
        if (options.FlipVertical) dy = -dy;

        (dx, dy) = options.RotationDegrees switch
        {
            90 => (-dy, dx),
            180 => (-dx, -dy),
            270 => (dy, -dx),
            _ => (dx, dy)
        };

        var viewport = GetRotatedSize(area.Size, options.RotationDegrees);
        return new PointF(
            (float)(viewport.Width / 2.0 - dx - imageWidth / 2.0),
            (float)(viewport.Height / 2.0 - dy - imageHeight / 2.0));
    }
}
