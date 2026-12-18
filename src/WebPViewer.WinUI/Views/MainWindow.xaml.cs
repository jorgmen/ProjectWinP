using System.Runtime.InteropServices.WindowsRuntime;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using WebPViewer.Core.Decoding;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;
using WebPViewer.Core.Settings;
using WebPViewer.Shared.Abstractions;
using WebPViewer.Shared.ViewModels;
using WebPViewer.WinUI.Converters;
using WebPViewer.WinUI.Platform;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace WebPViewer.WinUI.Views;

/// <summary>
/// Main application window.
/// Hosts the image viewer with Mica backdrop, custom title bar,
/// toolbar controls, drag-and-drop, animation playback,
/// directory browsing (Task 4.1), fullscreen slideshow (Task 4.2),
/// dark/light theme toggle (Task 3.7), and the split top control bar
/// with a centered floating bottom zoom bar (Tasks 5.3 &amp; 5.4).
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly ImageViewerViewModel _viewModel;
    private readonly SlideshowViewModel _slideshowViewModel;
    private readonly IImagePipeline _imagePipeline;
    private readonly DispatcherTimer _animationTimer;
    private readonly DispatcherTimer _slideshowTimer;

    /// <summary>
    /// Streaming frame reader for the current animated image. Frames are decoded
    /// one at a time in the background, so only a single frame is held in memory.
    /// </summary>
    private AnimationFrameReader? _animation;

    /// <summary>Bitmap reused for every frame of the current image (no per-frame allocations).</summary>
    private WriteableBitmap? _frameBitmap;

    /// <summary>Incremented on every load so a slow, superseded load can detect it.</summary>
    private int _loadGeneration;

    /// <summary>
    /// Background decode currently writing into <see cref="_frameBitmap"/>. Awaited before
    /// the bitmap is written again, so two loads never write the same buffer at once.
    /// </summary>
    private Task _frameBitmapWrite = Task.CompletedTask;

    // ── Task 4.1 — Directory browsing ───────────────────────────────────────

    /// <summary>All .webp files in the same directory as the currently open image.</summary>
    private List<string> _directoryFiles = new();

    /// <summary>Index of the currently displayed file inside <see cref="_directoryFiles"/>.</summary>
    private int _currentDirectoryIndex = -1;

    // ── Task 3.7 — Theme tracking ────────────────────────────────────────────

    private ElementTheme _currentTheme = ElementTheme.Default;

    // ── Task 4.2 — Slideshow state ───────────────────────────────────────────

    private bool _isSlideshowActive;
    private int _slideshowIntervalSeconds = 5;
    private bool _isUpdatingZoomProgrammatically;

    // ── Task 4.6 — Settings ──────────────────────────────────────────────────

    private ISettingsStore? _settingsStore;
    private List<string> _recentFiles = new();
    private const int MaxRecentFiles = 10;

    // ── Supported extensions for multi-format viewer (tasks 4.8–4.10) ──────

    private static readonly HashSet<string> _supportedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".webp", ".png", ".jpg", ".jpeg", ".gif",
            ".bmp", ".tif", ".tiff", ".ico"
        };

    public MainWindow()
    {
        // Resolve services from DI
        var sp = App.Current.Services;
        _viewModel = sp.GetRequiredService<ImageViewerViewModel>();
        _slideshowViewModel = sp.GetRequiredService<SlideshowViewModel>();
        _imagePipeline = sp.GetRequiredService<IImagePipeline>();
        _settingsStore = sp.GetRequiredService<ISettingsStore>();

        // Configure custom title bar
        SetupTitleBar();

        // Set up default window size (restored later from settings)
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));

        // Animation timer — interval set dynamically per frame
        _animationTimer = new DispatcherTimer();
        _animationTimer.Tick += AnimationTimer_Tick;

        // Slideshow timer — advances to the next image
        _slideshowTimer = new DispatcherTimer();
        _slideshowTimer.Tick += SlideshowTimer_Tick;

        // Listen for VM property changes
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;

        this.InitializeComponent();

        // ── Task 4.6 — Restore persisted settings after XAML is ready ───────
        this.Activated += MainWindow_FirstActivated;

        // Save settings on close
        this.Closed += MainWindow_Closed;
    }

    #region Title Bar

    private void SetupTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
    }

    private AppWindow GetAppWindowForCurrentWindow()
    {
        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        return AppWindow.GetFromWindowId(windowId);
    }

    #endregion

    #region File Open & Drag-and-Drop

    private async void OpenButton_Click(object sender, RoutedEventArgs e)
    {
        var fileDialogService = App.Current.Services.GetRequiredService<IFileDialogService>();
        // Task 4.8–4.10: include all supported image formats in the open dialog
        var filters = new List<string> { "*.webp", "*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.tif", "*.tiff" };
        var filePath = await fileDialogService.OpenFileAsync(filters);

        if (filePath is not null)
        {
            await LoadImageFromPathAsync(filePath);
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentImage is null) return;

        var formatConverter = App.Current.Services.GetRequiredService<IFormatConverter>();
        var fileDialogService = App.Current.Services.GetRequiredService<IFileDialogService>();
        var exportViewModel = new ExportViewModel(formatConverter, fileDialogService)
        {
            SourcePath = _viewModel.CurrentImage.FilePath,
            TargetFormat = ImageFormat.Png,
            EditOptions = _viewModel.EditOptions
        };

        var dialog = new ExportDialog(exportViewModel)
        {
            XamlRoot = this.Content.XamlRoot
        };

        await dialog.ShowAsync();
    }

    private async void Grid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Open image";
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
        }
    }

    private async void Grid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        var items = await e.DataView.GetStorageItemsAsync();
        foreach (var item in items)
        {
            if (item is StorageFile file &&
                _supportedExtensions.Contains(Path.GetExtension(file.Name)))
            {
                await LoadImageFromPathAsync(file.Path);
                break;
            }
        }
    }

    /// <summary>
    /// Opens a file from a path passed via command-line args (e.g., "Open with" shell integration).
    /// </summary>
    public async Task OpenFromArgsAsync(string filePath)
    {
        await LoadImageFromPathAsync(filePath);
    }

    #endregion

    #region Image Loading

    private async Task LoadImageFromPathAsync(string filePath)
    {
        try
        {
            LoadingRing.IsActive = true;
            ErrorBar.IsOpen = false;
            StopAnimation();
            ReleaseAnimation();
            int generation = ++_loadGeneration;

            // Load metadata via the pipeline (header parsing only — no pixel decode)
            var image = await _imagePipeline.LoadAsync(filePath);
            if (generation != _loadGeneration) return;

            // Update the VM (reuses the metadata instead of loading the file again)
            _viewModel.SetLoadedImage(image);

            // Decode the first frame for display
            if (image.IsAnimated)
            {
                // Animated: open a streaming session; frames are decoded on demand.
                var session = await _imagePipeline.OpenAnimationAsync(image);
                var reader = new AnimationFrameReader(session);
                if (generation != _loadGeneration)
                {
                    reader.Dispose();
                    return;
                }

                _animation = reader;
                await reader.SeekAsync(0);
                await WaitForFrameBitmapWriteAsync();
                if (generation != _loadGeneration) return;
                DisplayFrame(reader.FrameBuffer, reader.Width, reader.Height);
            }
            else
            {
                // Static: decode straight into the bitmap's own pixel buffer —
                // no intermediate array, nothing cached.
                await WaitForFrameBitmapWriteAsync();
                if (generation != _loadGeneration) return;

                var bitmap = EnsureFrameBitmap(image.Width, image.Height);
                _frameBitmapWrite = _imagePipeline.DecodeFrameIntoAsync(image, 0, PixelBufferMemory.For(bitmap));
                await _frameBitmapWrite;
                if (generation != _loadGeneration) return;
                PresentFrameBitmap();
            }

            // Update UI state
            DropHintPanel.Visibility = Visibility.Collapsed;
            ImageScrollViewer.Visibility = Visibility.Visible;

            // ── Tasks 5.3 / 5.4 — Show zoom bar; Fit is default on image load ─────
            ZoomControlBar.Visibility = Visibility.Visible;
            SetFitToggleState(isFit: true);
            _viewModel.FitToWindowCommand.Execute(null);

            _isUpdatingZoomProgrammatically = true;
            if (ImageScrollViewer.ViewportWidth > 0 && ImageScrollViewer.ViewportHeight > 0)
            {
                var scaleX = (float)(ImageScrollViewer.ViewportWidth / image.Width);
                var scaleY = (float)(ImageScrollViewer.ViewportHeight / image.Height);
                var fitZoom = Math.Min(scaleX, scaleY);
                fitZoom = Math.Max(0.1f, Math.Min(fitZoom, 10f));
                ImageScrollViewer.ChangeView(null, null, fitZoom);
            }
            _isUpdatingZoomProgrammatically = false;

            // Enable edit / file buttons
            ExportButton.IsEnabled = true;
            DeleteButton.IsEnabled = true;
            ResizeButton.IsEnabled = true;
            CropButton.IsEnabled = true;

            // Update title
            AppTitleText.Text = $"WebP Viewer — {Path.GetFileName(filePath)}";

            // Update status bar
            StatusDimensions.Text = $"{image.Width} × {image.Height}";
            StatusFileSize.Text = FormatFileSize(image.FileSizeBytes);
            StatusZoom.Text = $"{ImageScrollViewer.ZoomFactor * 100:F0}%";

            // Configure animation controls
            if (image.IsAnimated)
            {
                ShowAnimationControls(image);
                _viewModel.IsAnimating = true;
                StartAnimation();
            }
            else
            {
                HideAnimationControls();
            }

            // ── Task 4.1 — Index the directory ─────────────────────────────
            IndexDirectory(filePath);

            // ── Task 4.6 — Track recent files ───────────────────────────────
            AddToRecentFiles(filePath);
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Error";
            ErrorBar.Message = $"Failed to load image: {ex.Message}";
            ErrorBar.IsOpen = true;
        }
        finally
        {
            LoadingRing.IsActive = false;
        }
    }

    /// <summary>
    /// Copies BGRA pixels into the shared <see cref="_frameBitmap"/>. A new bitmap is
    /// only created when the image size changes, so animation playback does not
    /// allocate a full-size buffer (and GPU surface) on every frame.
    /// </summary>
    private void DisplayFrame(byte[] bgraPixels, int width, int height)
    {
        var bitmap = EnsureFrameBitmap(width, height);
        bgraPixels.CopyTo(0, bitmap.PixelBuffer, 0u, width * height * 4);
        PresentFrameBitmap();
    }

    /// <summary>Returns the shared bitmap, creating a new one only when the size changes.</summary>
    private WriteableBitmap EnsureFrameBitmap(int width, int height)
    {
        if (_frameBitmap is null || _frameBitmap.PixelWidth != width || _frameBitmap.PixelHeight != height)
        {
            _frameBitmap = new WriteableBitmap(width, height);
        }
        return _frameBitmap;
    }

    /// <summary>Pushes the shared bitmap's pixels to the screen.</summary>
    private void PresentFrameBitmap()
    {
        if (_frameBitmap is null) return;

        _frameBitmap.Invalidate();
        if (!ReferenceEquals(ImageDisplay.Source, _frameBitmap))
        {
            ImageDisplay.Source = _frameBitmap;
        }
    }

    /// <summary>Waits for a previous background decode into the shared bitmap (errors are reported by that load).</summary>
    private async Task WaitForFrameBitmapWriteAsync()
    {
        try
        {
            await _frameBitmapWrite;
        }
        catch
        {
            // Already surfaced by the load that started it.
        }
    }

    /// <summary>Stops using the current animation session and frees its native decoder.</summary>
    private void ReleaseAnimation()
    {
        _animation?.Dispose();
        _animation = null;
    }

    /// <summary>Display duration of a frame from the image metadata (min 16 ms).</summary>
    private TimeSpan GetFrameInterval(int frameIndex)
    {
        var durations = _viewModel.CurrentImage?.FrameDurationsMs;
        int ms = durations is not null && frameIndex >= 0 && frameIndex < durations.Count ? durations[frameIndex] : 100;
        return TimeSpan.FromMilliseconds(Math.Max(ms, 16));
    }

    private static string FormatFileSize(long bytes)
    {
        return bytes switch
        {
            >= 1_048_576 => $"{bytes / 1_048_576.0:F1} MB",
            >= 1_024 => $"{bytes / 1_024.0:F1} KB",
            _ => $"{bytes} B"
        };
    }

    #endregion

    #region Zoom Controls (Tasks 5.3 & 5.4)

    /// <summary>
    /// Updates the single Fit/1:1 ToggleButton visual state and label.
    /// <para>isFit=true → checked state → "Fit" label + FitToScreen icon.</para>
    /// <para>isFit=false → unchecked state → "1:1" label + ImageSizeSelectActual icon.</para>
    /// </summary>
    private void SetFitToggleState(bool isFit)
    {
        FitToggleButton.IsChecked = isFit;
        FitToggleLabel.Text = isFit ? "Fit" : "1:1";
        FitToggleIcon.Kind = isFit
            ? Material.Icons.MaterialIconKind.FitToScreen
            : Material.Icons.MaterialIconKind.ImageSizeSelectActual;
        _viewModel.FitMode = isFit ? FitMode.FitToWindow : FitMode.ActualSize;
    }

    private void ZoomInButton_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingZoomProgrammatically = true;
        SetFitToggleState(isFit: false);
        FitToggleButton.IsChecked = null; // indeterminate = manual zoom
        _viewModel.FitMode = FitMode.Manual;

        var newZoom = Math.Min(ImageScrollViewer.ZoomFactor * 1.25f, 10f);
        ImageScrollViewer.ChangeView(null, null, newZoom);
        _viewModel.ZoomInCommand.Execute(null);
        _isUpdatingZoomProgrammatically = false;
    }

    private void ZoomOutButton_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingZoomProgrammatically = true;
        FitToggleButton.IsChecked = null; // indeterminate = manual zoom
        _viewModel.FitMode = FitMode.Manual;

        var newZoom = Math.Max(ImageScrollViewer.ZoomFactor / 1.25f, 0.1f);
        ImageScrollViewer.ChangeView(null, null, newZoom);
        _viewModel.ZoomOutCommand.Execute(null);
        _isUpdatingZoomProgrammatically = false;
    }

    /// <summary>
    /// Task 5.3 — Single Fit/1:1 toggle button handler.
    /// Checked → Fit-to-window. Unchecked → Actual size (1:1).
    /// </summary>
    private void FitToggleButton_Click(object sender, RoutedEventArgs e)
    {
        bool isFit = FitToggleButton.IsChecked == true;
        SetFitToggleState(isFit);

        _isUpdatingZoomProgrammatically = true;
        if (isFit)
        {
            _viewModel.FitToWindowCommand.Execute(null);
            if (_viewModel.CurrentImage is not null)
            {
                var scaleX = (float)(ImageScrollViewer.ViewportWidth / _viewModel.CurrentImage.Width);
                var scaleY = (float)(ImageScrollViewer.ViewportHeight / _viewModel.CurrentImage.Height);
                var fitZoom = Math.Min(scaleX, scaleY);
                fitZoom = Math.Max(0.1f, Math.Min(fitZoom, 10f));
                ImageScrollViewer.ChangeView(null, null, fitZoom);
            }
        }
        else
        {
            _viewModel.ActualSizeCommand.Execute(null);
            ImageScrollViewer.ChangeView(null, null, 1.0f);
        }
        _isUpdatingZoomProgrammatically = false;
    }

    private void ImageScrollViewer_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        var pct = $"{ImageScrollViewer.ZoomFactor * 100:F0}%";
        StatusZoom.Text = pct;
        ZoomLevelLabel.Text = pct;

        if (!_isUpdatingZoomProgrammatically)
        {
            // Manual pan/pinch/wheel interaction — leave toggle in indeterminate state
            FitToggleButton.IsChecked = null;
            FitToggleLabel.Text = pct;
            FitToggleIcon.Kind = Material.Icons.MaterialIconKind.Magnify;
            _viewModel.ZoomLevel = ImageScrollViewer.ZoomFactor;
            _viewModel.FitMode = FitMode.Manual;
        }
    }

    #endregion

    #region File Controls (Delete — Task 5.4)

    /// <summary>
    /// Task 5.4 — Delete button: moves the current image to the Recycle Bin
    /// and automatically navigates to the next image in the directory.
    /// </summary>
    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentImage is null) return;

        var filePath = _viewModel.CurrentImage.FilePath;
        var fileName = Path.GetFileName(filePath);

        // Confirm before deleting
        var dialog = new ContentDialog
        {
            Title = "Delete Image",
            Content = $"Move \u201c{fileName}\u201d to the Recycle Bin?",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.Content.XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        try
        {
            // Use Windows Storage API to send to Recycle Bin
            var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
            await storageFile.DeleteAsync(StorageDeleteOption.Default); // Default = Recycle Bin

            // Remove from directory index and navigate
            _directoryFiles.RemoveAt(_currentDirectoryIndex);

            if (_directoryFiles.Count == 0)
            {
                // No more files — reset to empty state
                _currentDirectoryIndex = -1;
                ImageScrollViewer.Visibility = Visibility.Collapsed;
                ZoomControlBar.Visibility = Visibility.Collapsed;
                DropHintPanel.Visibility = Visibility.Visible;
                AppTitleText.Text = "WebP Viewer";
                StopAnimation();
                HideAnimationControls();
                _viewModel.CurrentImage = null;
                DeleteButton.IsEnabled = false;
                ExportButton.IsEnabled = false;
                ResizeButton.IsEnabled = false;
                CropButton.IsEnabled = false;
                UpdateDirectoryNavButtons();
            }
            else
            {
                // Clamp index and navigate to the next image
                _currentDirectoryIndex = Math.Min(_currentDirectoryIndex, _directoryFiles.Count - 1);
                await LoadImageFromPathAsync(_directoryFiles[_currentDirectoryIndex]);
            }
        }
        catch (Exception ex)
        {
            ErrorBar.Title = "Delete Failed";
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    #endregion

    #region Edit Controls

    private void RotateButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.RotateRightCommand.Execute(null);
    }

    private void FlipButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.FlipHorizontalCommand.Execute(null);
    }

    private async void ResizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentImage is null) return;

        int currentWidth = _viewModel.EditOptions.ResizeWidth ?? _viewModel.CurrentImage.Width;
        int currentHeight = _viewModel.EditOptions.ResizeHeight ?? _viewModel.CurrentImage.Height;

        var dialog = new ResizeDialog(currentWidth, currentHeight)
        {
            XamlRoot = this.Content.XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            _viewModel.EditOptions.ResizeWidth = dialog.ImageWidth;
            _viewModel.EditOptions.ResizeHeight = dialog.ImageHeight;
            _viewModel.NotifyEditOptionsChanged();
        }
    }

    private bool _isCropModeActive;
    private bool _isDraggingCrop;
    private Windows.Foundation.Point _cropStartPoint;

    private void CropButton_Click(object sender, RoutedEventArgs e)
    {
        _isCropModeActive = !_isCropModeActive;
        CropCanvas.Visibility = _isCropModeActive ? Visibility.Visible : Visibility.Collapsed;

        if (_isCropModeActive)
        {
            CropButton.Label = "Cancel Crop";
            CropButton.Icon = MaterialPathIcon.Create(MaterialIconKind.Close);
            CropRectangle.Visibility = Visibility.Collapsed;
            _viewModel.EditOptions.CropRect = null;
        }
        else
        {
            CropButton.Label = "Crop";
            CropButton.Icon = MaterialPathIcon.Create(MaterialIconKind.Crop);
            
            // If we have a crop rectangle drawn, save it
            if (CropRectangle.Visibility == Visibility.Visible && _viewModel.CurrentImage != null)
            {
                var left = Canvas.GetLeft(CropRectangle);
                var top = Canvas.GetTop(CropRectangle);
                var width = CropRectangle.Width;
                var height = CropRectangle.Height;

                _viewModel.EditOptions.CropRect = new System.Drawing.Rectangle(
                    (int)Math.Max(0, left),
                    (int)Math.Max(0, top),
                    (int)Math.Min(_viewModel.CurrentImage.Width - left, width),
                    (int)Math.Min(_viewModel.CurrentImage.Height - top, height)
                );
                _viewModel.NotifyEditOptionsChanged();
            }
        }
    }

    private void CropCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isCropModeActive) return;

        _isDraggingCrop = true;
        _cropStartPoint = e.GetCurrentPoint(CropCanvas).Position;
        
        Canvas.SetLeft(CropRectangle, _cropStartPoint.X);
        Canvas.SetTop(CropRectangle, _cropStartPoint.Y);
        CropRectangle.Width = 0;
        CropRectangle.Height = 0;
        CropRectangle.Visibility = Visibility.Visible;

        CropCanvas.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void CropCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCrop) return;

        var currentPoint = e.GetCurrentPoint(CropCanvas).Position;

        var minX = Math.Min(_cropStartPoint.X, currentPoint.X);
        var minY = Math.Min(_cropStartPoint.Y, currentPoint.Y);
        var width = Math.Abs(currentPoint.X - _cropStartPoint.X);
        var height = Math.Abs(currentPoint.Y - _cropStartPoint.Y);

        Canvas.SetLeft(CropRectangle, minX);
        Canvas.SetTop(CropRectangle, minY);
        CropRectangle.Width = width;
        CropRectangle.Height = height;

        e.Handled = true;
    }

    private void CropCanvas_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDraggingCrop) return;

        _isDraggingCrop = false;
        CropCanvas.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void ApplyEditOptionsToView()
    {
        if (ImageRotateTransform != null)
        {
            ImageRotateTransform.Angle = _viewModel.EditOptions.RotationDegrees;
        }
        
        if (ImageScaleTransform != null)
        {
            ImageScaleTransform.ScaleX = _viewModel.EditOptions.FlipHorizontal ? -1 : 1;
            ImageScaleTransform.ScaleY = _viewModel.EditOptions.FlipVertical ? -1 : 1;
        }
    }

    #endregion

    #region Animation Playback

    private void ShowAnimationControls(WebPImage image)
    {
        AnimationSeparator.Visibility = Visibility.Visible;
        PrevFrameButton.Visibility = Visibility.Visible;
        PlayPauseButton.Visibility = Visibility.Visible;
        NextFrameButton.Visibility = Visibility.Visible;

        FrameScrubber.Visibility = Visibility.Visible;
        FrameScrubber.Maximum = image.FrameCount - 1;
        FrameScrubber.Value = 0;

        StatusFrameInfo.Text = $"Frame 1/{image.FrameCount}";
    }

    private void HideAnimationControls()
    {
        AnimationSeparator.Visibility = Visibility.Collapsed;
        PrevFrameButton.Visibility = Visibility.Collapsed;
        PlayPauseButton.Visibility = Visibility.Collapsed;
        NextFrameButton.Visibility = Visibility.Collapsed;
        FrameScrubber.Visibility = Visibility.Collapsed;
        StatusFrameInfo.Text = string.Empty;
        ReleaseAnimation();
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.TogglePlayCommand.Execute(null);

        if (_viewModel.IsAnimating)
            StartAnimation();
        else
            StopAnimation();
    }

    private void StartAnimation()
    {
        if (_animation is null) return;

        PlayPauseButton.Icon = MaterialPathIcon.Create(MaterialIconKind.Pause);
        PlayPauseButton.Label = "Pause";

        // Decode the next frame in the background while the current one is shown.
        _animation.PrefetchNext();
        _animationTimer.Interval = GetFrameInterval(_viewModel.CurrentFrameIndex);
        _animationTimer.Start();
    }

    private void StopAnimation()
    {
        _animationTimer.Stop();
        PlayPauseButton.Icon = MaterialPathIcon.Create(MaterialIconKind.Play);
        PlayPauseButton.Label = "Play";
    }

    private void AnimationTimer_Tick(object? sender, object e)
    {
        var reader = _animation;
        if (reader is null || _viewModel.CurrentImage is null) return;

        int frameIndex;
        try
        {
            if (!reader.TryTakeFrame(out frameIndex))
            {
                // The background decode is running late (or a seek just finished):
                // make sure a decode is queued and check again shortly instead of
                // waiting a whole frame duration.
                reader.PrefetchNext();
                _animationTimer.Interval = TimeSpan.FromMilliseconds(4);
                return;
            }
        }
        catch (Exception ex)
        {
            StopAnimation();
            _viewModel.IsAnimating = false;
            ShowFrameError(ex);
            return;
        }

        DisplayFrame(reader.FrameBuffer, reader.Width, reader.Height);

        // The buffer has been copied to the bitmap: start decoding the next frame now.
        reader.PrefetchNext();

        _viewModel.CurrentFrameIndex = frameIndex;
        UpdateFramePosition(frameIndex);
        _animationTimer.Interval = GetFrameInterval(frameIndex);
    }

    private async void PrevFrameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_animation is null || _viewModel.CurrentImage is null) return;
        StopAnimation();
        _viewModel.IsAnimating = false;
        _viewModel.PrevFrameCommand.Execute(null);
        await ShowFrameAsync(_viewModel.CurrentFrameIndex);
    }

    private async void NextFrameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_animation is null || _viewModel.CurrentImage is null) return;
        StopAnimation();
        _viewModel.IsAnimating = false;
        _viewModel.NextFrameCommand.Execute(null);
        await ShowFrameAsync(_viewModel.CurrentFrameIndex);
    }

    private async void FrameScrubber_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_animation is null || _viewModel.CurrentImage is null) return;

        var frameIndex = (int)e.NewValue;
        if (frameIndex < 0 || frameIndex >= _animation.FrameCount) return;

        if (_viewModel.IsAnimating)
        {
            StopAnimation();
            _viewModel.IsAnimating = false;
        }

        _viewModel.CurrentFrameIndex = frameIndex;
        await ShowFrameAsync(frameIndex);
    }

    /// <summary>
    /// Decodes and shows a specific frame (random access). While the scrubber is
    /// dragged, intermediate positions are coalesced and only the latest is decoded.
    /// </summary>
    private async Task ShowFrameAsync(int frameIndex)
    {
        var reader = _animation;
        if (reader is null) return;

        int shown;
        try
        {
            shown = await reader.SeekAsync(frameIndex);
        }
        catch (Exception ex)
        {
            ShowFrameError(ex);
            return;
        }

        // -1: superseded by a newer seek, or the image changed meanwhile.
        if (shown < 0 || !ReferenceEquals(reader, _animation)) return;

        DisplayFrame(reader.FrameBuffer, reader.Width, reader.Height);
        UpdateFramePosition(shown);
    }

    private void UpdateFramePosition(int frameIndex)
    {
        FrameScrubber.ValueChanged -= FrameScrubber_ValueChanged;
        FrameScrubber.Value = frameIndex;
        FrameScrubber.ValueChanged += FrameScrubber_ValueChanged;

        if (_viewModel.CurrentImage is not null)
        {
            StatusFrameInfo.Text = $"Frame {frameIndex + 1}/{_viewModel.CurrentImage.FrameCount}";
        }
    }

    private void ShowFrameError(Exception ex)
    {
        ErrorBar.Title = "Error";
        ErrorBar.Message = $"Failed to decode frame: {ex.Message}";
        ErrorBar.IsOpen = true;
    }

    #endregion

    #region Task 3.7 — Dark / Light Theme Toggle

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        // Cycle: Default → Light → Dark → Default
        _currentTheme = _currentTheme switch
        {
            ElementTheme.Default => ElementTheme.Light,
            ElementTheme.Light => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        ApplyTheme(_currentTheme);
    }

    private void ApplyTheme(ElementTheme theme)
    {
        // Apply to the root content element so it cascades through the entire tree
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = theme;
        }

        // Swap the theme button icon to reflect the active theme
        var themeIconKind = theme switch
        {
            ElementTheme.Light => MaterialIconKind.WeatherSunny,  // Sun icon
            ElementTheme.Dark  => MaterialIconKind.WeatherNight,   // Moon icon
            _                  => MaterialIconKind.ThemeLightDark  // Auto / contrast icon
        };
        ThemeButton.Icon = MaterialPathIcon.Create(themeIconKind);

        ThemeButton.Label = theme switch
        {
            ElementTheme.Light => "Light Theme",
            ElementTheme.Dark  => "Dark Theme",
            _                  => "System Theme"
        };
    }

    #endregion

    #region Task 4.1 — Directory Browsing

    /// <summary>
    /// Reads all supported image files from the directory of the given file path,
    /// sorts them by name, and tracks the current index.
    /// Supports WebP, PNG, JPEG, GIF, BMP (tasks 4.8–4.10).
    /// </summary>
    private void IndexDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (dir is null)
        {
            _directoryFiles.Clear();
            _currentDirectoryIndex = -1;
            UpdateDirectoryNavButtons();
            return;
        }

        _directoryFiles = Directory
            .EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Where(f => _supportedExtensions.Contains(Path.GetExtension(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _currentDirectoryIndex = _directoryFiles.FindIndex(
            f => string.Equals(f, filePath, StringComparison.OrdinalIgnoreCase));

        // Update the slideshow VM with the file list
        _slideshowViewModel.Files = _directoryFiles;
        _slideshowViewModel.CurrentIndex = _currentDirectoryIndex >= 0 ? _currentDirectoryIndex : 0;

        UpdateDirectoryNavButtons();
    }

    private void UpdateDirectoryNavButtons()
    {
        bool hasMultiple = _directoryFiles.Count > 1;
        PrevImageButton.IsEnabled = hasMultiple;
        PrevImageButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        NextImageButton.IsEnabled = hasMultiple;
        NextImageButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        SlideshowButton.IsEnabled = hasMultiple;
    }

    private async void PrevImageButton_Click(object sender, RoutedEventArgs e)
    {
        await NavigateDirectoryAsync(-1);
    }

    private async void NextImageButton_Click(object sender, RoutedEventArgs e)
    {
        await NavigateDirectoryAsync(+1);
    }

    private async Task NavigateDirectoryAsync(int delta)
    {
        if (_directoryFiles.Count == 0) return;

        _currentDirectoryIndex = (_currentDirectoryIndex + delta + _directoryFiles.Count) % _directoryFiles.Count;
        await LoadImageFromPathAsync(_directoryFiles[_currentDirectoryIndex]);
    }

    #endregion

    #region Task 4.2 — Slideshow Mode

    private void SlideshowButton_Click(object sender, RoutedEventArgs e)
    {
        StartSlideshow();
    }

    private void StartSlideshow()
    {
        if (_directoryFiles.Count < 2) return;

        _isSlideshowActive = true;

        // Enter fullscreen presentation mode
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);

        // Show the overlay and populate it
        SlideshowOverlay.Visibility = Visibility.Visible;
        SlideshowOverlay.Focus(FocusState.Programmatic);
        UpdateSlideshowDisplay();

        // Start the auto-advance timer
        _slideshowTimer.Interval = TimeSpan.FromSeconds(_slideshowIntervalSeconds);
        _slideshowTimer.Start();
    }

    private void StopSlideshow()
    {
        if (!_isSlideshowActive) return;

        _isSlideshowActive = false;
        _slideshowTimer.Stop();

        // Exit fullscreen and hide the overlay
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.SetPresenter(AppWindowPresenterKind.Default);

        SlideshowOverlay.Visibility = Visibility.Collapsed;
        SlideshowImageDisplay.Source = null;
    }

    private async void SlideshowTimer_Tick(object? sender, object e)
    {
        // Advance to the next image in the directory
        _currentDirectoryIndex = (_currentDirectoryIndex + 1) % _directoryFiles.Count;
        _slideshowViewModel.CurrentIndex = _currentDirectoryIndex;

        await LoadSlideshowFrameAsync(_directoryFiles[_currentDirectoryIndex]);
        UpdateSlideshowDisplay();
    }

    /// <summary>Loads an image into the slideshow overlay without touching the main viewer.</summary>
    private async Task LoadSlideshowFrameAsync(string filePath)
    {
        SlideshowLoadingRing.IsActive = true;
        try
        {
            var image = await _imagePipeline.LoadAsync(filePath);

            // Decode straight into the new bitmap's pixel buffer (no intermediate array).
            var bitmap = new WriteableBitmap(image.Width, image.Height);
            await _imagePipeline.DecodeFrameIntoAsync(image, 0, PixelBufferMemory.For(bitmap));
            bitmap.Invalidate();
            SlideshowImageDisplay.Source = bitmap;
        }
        catch
        {
            // Skip broken images silently during slideshow
        }
        finally
        {
            SlideshowLoadingRing.IsActive = false;
        }
    }

    private void UpdateSlideshowDisplay()
    {
        if (_currentDirectoryIndex < 0 || _currentDirectoryIndex >= _directoryFiles.Count) return;

        var filePath = _directoryFiles[_currentDirectoryIndex];
        SlideshowFilenameText.Text = Path.GetFileName(filePath);
        SlideshowIndexText.Text = $"{_currentDirectoryIndex + 1} of {_directoryFiles.Count}";

        // Load first frame immediately if not already shown
        _ = LoadSlideshowFrameAsync(filePath);
    }

    private async void SlideshowOverlay_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
            case Windows.System.VirtualKey.Space:
                StopSlideshow();
                e.Handled = true;
                break;

            case Windows.System.VirtualKey.Left:
                _slideshowTimer.Stop();
                _currentDirectoryIndex = (_currentDirectoryIndex - 1 + _directoryFiles.Count) % _directoryFiles.Count;
                await LoadSlideshowFrameAsync(_directoryFiles[_currentDirectoryIndex]);
                UpdateSlideshowDisplay();
                _slideshowTimer.Start();
                e.Handled = true;
                break;

            case Windows.System.VirtualKey.Right:
                _slideshowTimer.Stop();
                _currentDirectoryIndex = (_currentDirectoryIndex + 1) % _directoryFiles.Count;
                await LoadSlideshowFrameAsync(_directoryFiles[_currentDirectoryIndex]);
                UpdateSlideshowDisplay();
                _slideshowTimer.Start();
                e.Handled = true;
                break;
        }
    }

    private void SlideshowIntervalBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (double.IsNaN(args.NewValue)) return;

        _slideshowIntervalSeconds = (int)Math.Clamp(args.NewValue, 1, 60);
        _slideshowViewModel.Interval = _slideshowIntervalSeconds;

        if (_isSlideshowActive)
        {
            _slideshowTimer.Stop();
            _slideshowTimer.Interval = TimeSpan.FromSeconds(_slideshowIntervalSeconds);
            _slideshowTimer.Start();
        }
    }

    #endregion

    #region Task 4.5 — Keyboard Shortcuts

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // ESC — exit slideshow or crop mode
            case Windows.System.VirtualKey.Escape:
                if (_isSlideshowActive)
                {
                    StopSlideshow();
                    e.Handled = true;
                }
                else if (_isCropModeActive)
                {
                    CropButton_Click(CropButton, null!);
                    e.Handled = true;
                }
                break;

            // Space — play/pause animation in main viewer
            case Windows.System.VirtualKey.Space:
                if (!_isSlideshowActive && _viewModel.CurrentImage?.IsAnimated == true)
                {
                    PlayPauseButton_Click(PlayPauseButton, null!);
                    e.Handled = true;
                }
                break;

            // F11 — toggle fullscreen (non-slideshow)
            case Windows.System.VirtualKey.F11:
                if (!_isSlideshowActive)
                {
                    ToggleFullScreen();
                    e.Handled = true;
                }
                break;
        }
    }

    /// <summary>Toggles the window between fullscreen and default presenter.</summary>
    private void ToggleFullScreen()
    {
        var appWindow = GetAppWindowForCurrentWindow();
        if (appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            appWindow.SetPresenter(AppWindowPresenterKind.Default);
        }
        else
        {
            appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Task 5.3 — Reapply fit zoom whenever the window is resized while Fit mode is active
        if (FitToggleButton.IsChecked == true && _viewModel.CurrentImage != null)
        {
            _isUpdatingZoomProgrammatically = true;
            var scaleX = (float)(ImageScrollViewer.ViewportWidth / _viewModel.CurrentImage.Width);
            var scaleY = (float)(ImageScrollViewer.ViewportHeight / _viewModel.CurrentImage.Height);
            var fitZoom = Math.Min(scaleX, scaleY);
            fitZoom = Math.Max(0.1f, Math.Min(fitZoom, 10f));
            ImageScrollViewer.ChangeView(null, null, fitZoom);
            _isUpdatingZoomProgrammatically = false;
        }
    }

    #endregion

    #region Task 4.6 — Settings Persistence

    /// <summary>Called once on first activation to restore persisted settings.</summary>
    private void MainWindow_FirstActivated(object sender, WindowActivatedEventArgs args)
    {
        // Unsubscribe so this only runs once
        this.Activated -= MainWindow_FirstActivated;
        RestoreSettings();
    }

    private void RestoreSettings()
    {
        if (_settingsStore is null) return;

        // Restore window size
        var width = _settingsStore.Get("window.width", 1280);
        var height = _settingsStore.Get("window.height", 800);
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.Resize(new Windows.Graphics.SizeInt32(Math.Max(width, 400), Math.Max(height, 300)));

        // Restore theme
        var themeName = _settingsStore.Get("ui.theme", "Default");
        if (Enum.TryParse<ElementTheme>(themeName, out var theme))
        {
            _currentTheme = theme;
            ApplyTheme(theme);
        }

        // Restore recent files list
        var recent = _settingsStore.Get<List<string>>("recent.files", new List<string>());
        _recentFiles = recent ?? new List<string>();
    }

    private async void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _animationTimer.Stop();
        ReleaseAnimation();

        if (_settingsStore is null) return;

        // Persist window size
        var appWindow = GetAppWindowForCurrentWindow();
        var size = appWindow.Size;
        _settingsStore.Set("window.width", size.Width);
        _settingsStore.Set("window.height", size.Height);

        // Persist theme
        _settingsStore.Set("ui.theme", _currentTheme.ToString());

        // Persist recent files
        _settingsStore.Set("recent.files", _recentFiles);

        await _settingsStore.SaveAsync();
    }

    /// <summary>Adds a file to the top of the recent files list (max 10 entries).</summary>
    private void AddToRecentFiles(string filePath)
    {
        _recentFiles.RemoveAll(f => string.Equals(f, filePath, StringComparison.OrdinalIgnoreCase));
        _recentFiles.Insert(0, filePath);
        if (_recentFiles.Count > MaxRecentFiles)
            _recentFiles.RemoveAt(_recentFiles.Count - 1);
    }

    #endregion

    #region ViewModel Sync

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageViewerViewModel.IsLoading))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                LoadingRing.IsActive = _viewModel.IsLoading;
            });
        }
        else if (e.PropertyName == nameof(ImageViewerViewModel.ErrorMessage))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_viewModel.ErrorMessage is not null)
                {
                    ErrorBar.Title = "Error";
                    ErrorBar.Message = _viewModel.ErrorMessage;
                    ErrorBar.IsOpen = true;
                }
            });
        }
        else if (e.PropertyName == nameof(ImageViewerViewModel.EditOptions))
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                ApplyEditOptionsToView();
            });
        }
    }

    #endregion
}
