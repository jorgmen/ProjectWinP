using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WebPViewer.Core.Models;

namespace WebPViewer.WinUI.Controls;

/// <summary>
/// Crop editor drawn over the image: darkens what will be removed and shows a frame
/// with handles. It works in image pixels; <see cref="SetZoom"/> keeps the frame and
/// the handles the same size on screen at any zoom.
/// </summary>
public sealed partial class CropOverlay : Canvas
{
    // Sizes on screen, independent of the zoom
    private const double HandleSize = 14;
    private const double FrameThickness = 2;
    private const double GrabDistance = 18;
    private const double MinSelectionSize = 8;

    private static readonly CropHandle[] HandleKinds =
    {
        CropHandle.Left | CropHandle.Top, CropHandle.Top, CropHandle.Right | CropHandle.Top,
        CropHandle.Left, CropHandle.Right,
        CropHandle.Left | CropHandle.Bottom, CropHandle.Bottom, CropHandle.Right | CropHandle.Bottom
    };

    /// <summary>Invisible, larger than the image, so handles on its border are easy to grab.</summary>
    private readonly Rectangle _hitArea = new() { Fill = new SolidColorBrush(Colors.Transparent) };

    private readonly RectangleGeometry _imageGeometry = new();
    private readonly RectangleGeometry _holeGeometry = new();
    private readonly Rectangle _frame = new() { Stroke = new SolidColorBrush(Colors.White), IsHitTestVisible = false };
    private readonly Rectangle[] _handles = new Rectangle[HandleKinds.Length];

    private EditOptions _orientation = new();
    private InputSystemCursorShape? _cursorShape;
    private double _pixel = 1; // image pixels per screen pixel
    private bool _isDragging;

    /// <summary>Raised whenever the selected area changes.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Current selection, or null before <see cref="Begin"/>.</summary>
    public CropSelection? Selection { get; private set; }

    public CropOverlay()
    {
        // Without this, touch drags would pan the ScrollViewer.
        ManipulationMode = ManipulationModes.None;

        var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
        shade.Children.Add(_imageGeometry);
        shade.Children.Add(_holeGeometry);

        Children.Add(_hitArea);
        Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = shade,
            Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0, 0, 0)),
            IsHitTestVisible = false
        });
        Children.Add(_frame);

        for (int i = 0; i < _handles.Length; i++)
        {
            _handles[i] = new Rectangle
            {
                Fill = new SolidColorBrush(Colors.White),
                Stroke = new SolidColorBrush(Colors.Black),
                IsHitTestVisible = false
            };
            Children.Add(_handles[i]);
        }

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCaptureLost += (_, _) => _isDragging = false;
    }

    /// <summary>Starts editing, from the crop already applied if there is one.</summary>
    public void Begin(int imageWidth, int imageHeight, EditOptions options)
    {
        _isDragging = false;
        _orientation = options;
        _imageGeometry.Rect = new Windows.Foundation.Rect(0, 0, imageWidth, imageHeight);
        Selection = new CropSelection(imageWidth, imageHeight, options.CropRect);
        OnSelectionChanged();
    }

    /// <summary>Selects the whole image.</summary>
    public void Reset()
    {
        if (Selection is null) return;
        Selection.Reset();
        OnSelectionChanged();
    }

    /// <summary>Adapts the frame and handles to the current zoom.</summary>
    public void SetZoom(double zoom)
    {
        _pixel = 1 / zoom;
        Redraw();
    }

    private void OnSelectionChanged()
    {
        Redraw();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Redraw()
    {
        if (Selection is not { } s) return;

        double grab = GrabDistance * _pixel;
        var image = _imageGeometry.Rect;
        Place(_hitArea, -grab, -grab, image.Width + 2 * grab, image.Height + 2 * grab);

        _holeGeometry.Rect = new Windows.Foundation.Rect(s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top);
        _frame.StrokeThickness = FrameThickness * _pixel;
        Place(_frame, s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top);

        double size = HandleSize * _pixel;
        for (int i = 0; i < _handles.Length; i++)
        {
            var kind = HandleKinds[i];
            double x = kind.HasFlag(CropHandle.Left) ? s.Left : kind.HasFlag(CropHandle.Right) ? s.Right : (s.Left + s.Right) / 2;
            double y = kind.HasFlag(CropHandle.Top) ? s.Top : kind.HasFlag(CropHandle.Bottom) ? s.Bottom : (s.Top + s.Bottom) / 2;
            _handles[i].StrokeThickness = _pixel;
            Place(_handles[i], x - size / 2, y - size / 2, size, size);
        }
    }

    private static void Place(FrameworkElement element, double x, double y, double width, double height)
    {
        SetLeft(element, x);
        SetTop(element, y);
        element.Width = width;
        element.Height = height;
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (Selection is null || !point.Properties.IsLeftButtonPressed) return;

        var (x, y) = (point.Position.X, point.Position.Y);
        Selection.BeginDrag(Selection.HitTest(x, y, GrabDistance * _pixel), x, y);
        _isDragging = CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (Selection is null) return;
        var position = e.GetCurrentPoint(this).Position;

        if (_isDragging)
        {
            Selection.DragTo(position.X, position.Y, MinSelectionSize * _pixel);
            OnSelectionChanged();
            e.Handled = true;
        }
        else
        {
            UpdateCursor(Selection.HitTest(position.X, position.Y, GrabDistance * _pixel));
        }
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    /// <summary>Shows what a drag would do, accounting for the image being rotated or flipped.</summary>
    private void UpdateCursor(CropHandle handle)
    {
        bool horizontal = (handle & (CropHandle.Left | CropHandle.Right)) != 0;
        bool vertical = (handle & (CropHandle.Top | CropHandle.Bottom)) != 0;
        bool isQuarterTurn = _orientation.RotationDegrees % 180 != 0;

        InputSystemCursorShape shape;
        if (handle == CropHandle.None)
        {
            shape = InputSystemCursorShape.Cross;
        }
        else if (handle == CropHandle.Move)
        {
            shape = InputSystemCursorShape.SizeAll;
        }
        else if (horizontal && vertical)
        {
            // Each quarter turn or single flip swaps the two diagonals.
            bool isMainDiagonal = handle.HasFlag(CropHandle.Left) == handle.HasFlag(CropHandle.Top);
            bool swap = isQuarterTurn ^ _orientation.FlipHorizontal ^ _orientation.FlipVertical;
            shape = isMainDiagonal ^ swap
                ? InputSystemCursorShape.SizeNorthwestSoutheast
                : InputSystemCursorShape.SizeNortheastSouthwest;
        }
        else
        {
            shape = horizontal ^ isQuarterTurn
                ? InputSystemCursorShape.SizeWestEast
                : InputSystemCursorShape.SizeNorthSouth;
        }

        if (shape == _cursorShape) return;
        _cursorShape = shape;
        ProtectedCursor = InputSystemCursor.Create(shape);
    }
}
