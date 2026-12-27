using System.Drawing;

namespace WebPViewer.Core.Models;

/// <summary>Part of the crop selection grabbed by the pointer. Corners combine two edges.</summary>
[Flags]
public enum CropHandle
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,

    /// <summary>Inside the selection: moves it without resizing.</summary>
    Move = 16
}

/// <summary>
/// Crop selection in image pixels, edited by dragging: edges and corners resize it,
/// the inside moves it, and dragging anywhere else draws a new one.
/// </summary>
public sealed class CropSelection
{
    private readonly int _imageWidth;
    private readonly int _imageHeight;

    // State captured when a drag starts
    private CropHandle _dragHandle;
    private double _dragX, _dragY;
    private double _startLeft, _startTop, _startRight, _startBottom;

    public CropSelection(int imageWidth, int imageHeight, Rectangle? initial = null)
    {
        _imageWidth = imageWidth;
        _imageHeight = imageHeight;

        var area = initial is { } rect
            ? EditGeometry.ClampCrop(rect, imageWidth, imageHeight)
            : new Rectangle(0, 0, imageWidth, imageHeight);
        (Left, Top, Right, Bottom) = (area.Left, area.Top, area.Right, area.Bottom);
    }

    public double Left { get; private set; }
    public double Top { get; private set; }
    public double Right { get; private set; }
    public double Bottom { get; private set; }

    /// <summary>The selection rounded to whole pixels.</summary>
    public Rectangle Bounds => EditGeometry.ClampCrop(
        Rectangle.FromLTRB(
            (int)Math.Round(Left), (int)Math.Round(Top),
            (int)Math.Round(Right), (int)Math.Round(Bottom)),
        _imageWidth, _imageHeight);

    /// <summary>True when nothing would be cropped.</summary>
    public bool IsFullImage => Bounds == new Rectangle(0, 0, _imageWidth, _imageHeight);

    /// <summary>Selects the whole image.</summary>
    public void Reset() => (Left, Top, Right, Bottom) = (0, 0, _imageWidth, _imageHeight);

    /// <summary>
    /// Finds what a pointer at this position would grab.
    /// <see cref="CropHandle.None"/> means a drag draws a new selection; that includes the
    /// inside of a selection that covers the whole image, which has nowhere to move.
    /// </summary>
    public CropHandle HitTest(double x, double y, double tolerance)
    {
        // In a small selection, keep a third of each side free for moving it.
        double reachX = Math.Min(tolerance, (Right - Left) / 3);
        double reachY = Math.Min(tolerance, (Bottom - Top) / 3);

        if (x < Left - tolerance || x > Right + tolerance || y < Top - tolerance || y > Bottom + tolerance)
            return CropHandle.None;

        var handle = CropHandle.None;
        if (x <= Left + reachX) handle |= CropHandle.Left;
        else if (x >= Right - reachX) handle |= CropHandle.Right;
        if (y <= Top + reachY) handle |= CropHandle.Top;
        else if (y >= Bottom - reachY) handle |= CropHandle.Bottom;

        if (handle != CropHandle.None) return handle;
        return IsFullImage ? CropHandle.None : CropHandle.Move;
    }

    /// <summary>Starts a drag with the handle returned by <see cref="HitTest"/>.</summary>
    public void BeginDrag(CropHandle handle, double x, double y)
    {
        _dragHandle = handle;
        (_dragX, _dragY) = (x, y);
        (_startLeft, _startTop, _startRight, _startBottom) = (Left, Top, Right, Bottom);
    }

    /// <summary>
    /// Updates the selection for the current pointer position.
    /// <paramref name="minSize"/> is the smallest side allowed. A new selection is only
    /// drawn once the drag is that long, so a plain click keeps the current one.
    /// </summary>
    public void DragTo(double x, double y, double minSize)
    {
        double minWidth = Math.Clamp(minSize, 1, _imageWidth);
        double minHeight = Math.Clamp(minSize, 1, _imageHeight);

        if (_dragHandle == CropHandle.None)
        {
            double x0 = Math.Clamp(_dragX, 0, _imageWidth), x1 = Math.Clamp(x, 0, _imageWidth);
            double y0 = Math.Clamp(_dragY, 0, _imageHeight), y1 = Math.Clamp(y, 0, _imageHeight);
            if (Math.Abs(x1 - x0) < minWidth || Math.Abs(y1 - y0) < minHeight)
            {
                CancelDrag();
                return;
            }

            (Left, Right) = (Math.Min(x0, x1), Math.Max(x0, x1));
            (Top, Bottom) = (Math.Min(y0, y1), Math.Max(y0, y1));
            return;
        }

        double dx = x - _dragX, dy = y - _dragY;

        if (_dragHandle == CropHandle.Move)
        {
            dx = Math.Clamp(dx, -_startLeft, _imageWidth - _startRight);
            dy = Math.Clamp(dy, -_startTop, _imageHeight - _startBottom);
            (Left, Right) = (_startLeft + dx, _startRight + dx);
            (Top, Bottom) = (_startTop + dy, _startBottom + dy);
            return;
        }

        if (_dragHandle.HasFlag(CropHandle.Left))
            Left = Math.Max(0, Math.Min(_startLeft + dx, _startRight - minWidth));
        if (_dragHandle.HasFlag(CropHandle.Right))
            Right = Math.Min(_imageWidth, Math.Max(_startRight + dx, _startLeft + minWidth));
        if (_dragHandle.HasFlag(CropHandle.Top))
            Top = Math.Max(0, Math.Min(_startTop + dy, _startBottom - minHeight));
        if (_dragHandle.HasFlag(CropHandle.Bottom))
            Bottom = Math.Min(_imageHeight, Math.Max(_startBottom + dy, _startTop + minHeight));
    }

    /// <summary>Restores the selection as it was when the drag started.</summary>
    public void CancelDrag()
        => (Left, Top, Right, Bottom) = (_startLeft, _startTop, _startRight, _startBottom);
}
