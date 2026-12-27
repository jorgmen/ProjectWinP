using WebPViewer.Core.Models;
using Rect = System.Drawing.Rectangle;

namespace WebPViewer.Core.Tests;

public class CropSelectionTests
{
    private static CropSelection Create(Rect? initial = null) => new(400, 300, initial);

    private static void Drag(CropSelection selection, double x0, double y0, double x1, double y1)
    {
        selection.BeginDrag(selection.HitTest(x0, y0, 10), x0, y0);
        selection.DragTo(x1, y1, 5);
    }

    [Fact]
    public void StartsWithTheWholeImage()
    {
        Assert.True(Create().IsFullImage);
    }

    [Fact]
    public void DraggingInsideTheWholeImage_DrawsANewSelection_InAnyDirection()
    {
        var selection = Create();
        Drag(selection, 200, 150, 50, 40);
        Assert.Equal(Rect.FromLTRB(50, 40, 200, 150), selection.Bounds);
    }

    [Fact]
    public void DraggingACorner_ResizesOnlyThatCorner()
    {
        var selection = Create();
        Drag(selection, 2, 2, 52, 32);
        Assert.Equal(Rect.FromLTRB(50, 30, 400, 300), selection.Bounds);
    }

    [Fact]
    public void DraggingAnEdge_StopsAtTheOppositeEdge()
    {
        var selection = Create(new Rect(100, 100, 100, 100));
        Drag(selection, 200, 150, 0, 150);
        Assert.Equal(Rect.FromLTRB(100, 100, 105, 200), selection.Bounds);
    }

    [Fact]
    public void DraggingInside_MovesAndStopsAtTheImageBorder()
    {
        var selection = Create(new Rect(100, 100, 100, 100));
        Drag(selection, 150, 150, 1000, 160);
        Assert.Equal(new Rect(300, 110, 100, 100), selection.Bounds);
    }

    [Fact]
    public void PlainClickOutside_KeepsTheSelection()
    {
        var selection = Create(new Rect(100, 100, 100, 100));
        Drag(selection, 20, 20, 22, 21);
        Assert.Equal(new Rect(100, 100, 100, 100), selection.Bounds);
    }

    /// <summary>
    /// Places the image as the viewer does and checks that the corners of the kept
    /// area land on the corners of the viewport, for every flip and rotation.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllOrientations))]
    public void ImageOffset_MakesTheKeptAreaFillTheViewport(int rotation, bool flipH, bool flipV)
    {
        const int w = 400, h = 300;
        var area = new Rect(30, 50, 120, 70);
        var options = new EditOptions { RotationDegrees = rotation, FlipHorizontal = flipH, FlipVertical = flipV };

        var offset = EditGeometry.GetImageOffset(area, options, w, h);
        var viewport = EditGeometry.GetRotatedSize(area.Size, rotation);

        // Same transform as the XAML: scale, then rotate, around the image center.
        (double X, double Y) ToViewport(double x, double y)
        {
            double cx = (x - w / 2.0) * (flipH ? -1 : 1), cy = (y - h / 2.0) * (flipV ? -1 : 1);
            double a = rotation * Math.PI / 180;
            return (offset.X + w / 2.0 + cx * Math.Cos(a) - cy * Math.Sin(a),
                    offset.Y + h / 2.0 + cx * Math.Sin(a) + cy * Math.Cos(a));
        }

        var p = ToViewport(area.Left, area.Top);
        var q = ToViewport(area.Right, area.Bottom);
        Assert.Equal(0, Math.Min(p.X, q.X), 3);
        Assert.Equal(0, Math.Min(p.Y, q.Y), 3);
        Assert.Equal(viewport.Width, Math.Max(p.X, q.X), 3);
        Assert.Equal(viewport.Height, Math.Max(p.Y, q.Y), 3);
    }

    public static IEnumerable<object[]> AllOrientations()
        => from rotation in new[] { 0, 90, 180, 270 }
           from flipH in new[] { false, true }
           from flipV in new[] { false, true }
           select new object[] { rotation, flipH, flipV };
}
