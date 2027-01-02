using System.Runtime.InteropServices.WindowsRuntime;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
    private readonly DispatcherTimer _hideControlsTimer;

    /// <summary>
    /// Streaming frame reader for the current animated image. Frames are decoded
    /// one at a time in the background, so only a single frame is held in memory.
    /// </summary>
    private AnimationFrameReader? _animation;

    /// <summary>Bitmap reused for every frame of the current image (no per-frame allocations).</summary>
    private WriteableBitmap? _frameBitmap;

    /// <summary>
    /// Image whose pixels are on screen. Differs from the view model's current image
    /// while a new one is still being decoded.
    /// </summary>
    private WebPImage? _displayedImage;

    /// <summary>Incremented on every load so a slow, superseded load can detect it.</summary>
    private int _loadGeneration;

    /// <summary>
    /// Background decode currently writing into <see cref="_frameBitmap"/>. Awaited before
    /// the bitmap is written again, so two loads never write the same buffer at once.
    /// </summary>
    private Task _frameBitmapWrite = Task.CompletedTask;

    // ── Task 4.1 — Directory browsing ───────────────────────────────────────

    /// <summary>All the images in the same directory as the currently open image.</summary>
    private List<string> _directoryFiles = new();

    /// <summary>Listing that <see cref="_directoryFiles"/> comes from; null while a new folder is being listed.</summary>
    private FolderIndex? _folderIndex;

    /// <summary>Background update of the directory list started by the last load.</summary>
    private Task _directoryUpdate = Task.CompletedTask;

    /// <summary>Incremented on every directory update so a slow, superseded one can detect it.</summary>
    private int _directoryRequest;

    /// <summary>Index of the currently displayed file inside <see cref="_directoryFiles"/>.</summary>
    private int _currentDirectoryIndex = -1;

    // ── Task 3.7 — Theme tracking ────────────────────────────────────────────

    private ElementTheme _currentTheme = ElementTheme.Default;

    // ── Task 4.2 — Slideshow state ───────────────────────────────────────────

    private bool _isSlideshowActive;
    private int _slideshowIntervalSeconds = 5;
    private bool _isUpdatingZoomProgrammatically;

    /// <summary>Incremented on every slide change so a slow, superseded decode can detect it.</summary>
    private int _slideGeneration;

    /// <summary>The slide after the current one, decoded in advance.</summary>
    private (string FilePath, Task<WriteableBitmap?> Bitmap)? _nextSlide;

    // ── Task 4.6 — Settings ──────────────────────────────────────────────────

    private ISettingsStore? _settingsStore;
    private List<string> _recentFiles = new();
    private const int MaxRecentFiles = 10;

    /// <summary>Extensions the registered decoders can open.</summary>
    private readonly HashSet<string> _supportedExtensions;

    public MainWindow()
    {
        // Resolve services from DI
        var sp = App.Current.Services;
        _viewModel = sp.GetRequiredService<ImageViewerViewModel>();
        _slideshowViewModel = sp.GetRequiredService<SlideshowViewModel>();
        _imagePipeline = sp.GetRequiredService<IImagePipeline>();
        _supportedExtensions = new(_imagePipeline.GetSupportedExtensions(), StringComparer.OrdinalIgnoreCase);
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

        // Hides the floating controls once the mouse stops moving
        _hideControlsTimer = new DispatcherTimer { Interval = ControlsHideDelay };
        _hideControlsTimer.Tick += HideControlsTimer_Tick;

        // Listen for VM property changes
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;

        this.InitializeComponent();

        SetPlayPauseState(isPlaying: false);
        TrackPointerForFloatingControls();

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
        if (_isSlideshowActive) return; // the shortcut also works while the button is covered

        var fileDialogService = App.Current.Services.GetRequiredService<IFileDialogService>();
        var filters = _supportedExtensions.Select(ext => "*" + ext).ToList();
        var filePath = await fileDialogService.OpenFileAsync(filters);

        if (filePath is not null)
        {
            await LoadImageFromPathAsync(filePath);
        }
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isSlideshowActive || _viewModel.CurrentImage is null) return;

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

            // Opening another image discards an unfinished crop
            ExitCropMode();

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
            bool isFirstImage = ImageScrollViewer.Visibility == Visibility.Collapsed;
            DropHintPanel.Visibility = Visibility.Collapsed;
            ImageScrollViewer.Visibility = Visibility.Visible;

            // ── Tasks 5.3 / 5.4 — Show zoom bar; Fit is default on image load ─────
            ZoomControlBar.Visibility = Visibility.Visible;
            _viewModel.FitToWindowCommand.Execute(null);
            SetFitToggleState(isFit: true);
            _displayedImage = image;
            ApplyEditOptionsToView();
            if (isFirstImage) ShowFloatingControls();

            // Enable edit / file buttons
            ExportButton.IsEnabled = true;
            DeleteButton.IsEnabled = true;
            ResizeButton.IsEnabled = true;
            CropButton.IsEnabled = true;

            // Update title
            AppTitleText.Text = $"WebP Viewer — {Path.GetFileName(filePath)}";

            // Update status bar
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

            // ── Task 4.1 — Index the directory (in the background) ─────────
            _directoryUpdate = UpdateDirectoryAsync(filePath);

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

        if (isFit)
        {
            _viewModel.FitToWindowCommand.Execute(null);
            FitImageToWindow();
        }
        else
        {
            _viewModel.ActualSizeCommand.Execute(null);
            _isUpdatingZoomProgrammatically = ImageScrollViewer.ChangeView(null, null, 1.0f);
        }
    }

    /// <summary>
    /// Zooms so the visible part of the image (cropped and rotated) fills the viewer.
    /// While cropping it leaves a margin, so the handles on the border can be grabbed.
    /// </summary>
    private void FitImageToWindow()
    {
        // The viewport and the content size must be up to date to compute the zoom.
        ImageScrollViewer.UpdateLayout();
        if (_displayedImage is null || ImageScrollViewer.ViewportWidth <= 0 || ImageScrollViewer.ViewportHeight <= 0) return;

        var fitZoom = Math.Min(
            ImageScrollViewer.ViewportWidth / ImageStage.Width,
            ImageScrollViewer.ViewportHeight / ImageStage.Height);
        if (_isCropModeActive) fitZoom *= 0.85;
        fitZoom = Math.Clamp(fitZoom, 0.1, 10);

        // ViewChanged is raised later, so the flag stays set until it arrives.
        if (ImageScrollViewer.ChangeView(null, null, (float)fitZoom, disableAnimation: true))
        {
            _isUpdatingZoomProgrammatically = true;
        }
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

        if (!e.IsIntermediate) _isUpdatingZoomProgrammatically = false;
        if (_isCropModeActive) CropOverlay.SetZoom(ImageScrollViewer.ZoomFactor);
    }

    #endregion

    #region File Controls (Delete — Task 5.4)

    /// <summary>
    /// Task 5.4 — Delete button: moves the current image to the Recycle Bin
    /// and automatically navigates to the next image in the directory.
    /// </summary>
    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        // During the slideshow the open image is not the one on screen
        if (_isSlideshowActive || _viewModel.CurrentImage is null) return;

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
            // The next image is taken from the directory list, so it must be ready
            await _directoryUpdate;

            // Use Windows Storage API to send to Recycle Bin
            var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
            await storageFile.DeleteAsync(StorageDeleteOption.Default); // Default = Recycle Bin

            // Remove from the lists and navigate. Looked up by path: the current
            // position can point to another file, such as one that failed to load.
            RemoveFromRecentFiles(filePath);
            int deletedIndex = _directoryFiles.FindIndex(f => IsSamePath(f, filePath));
            if (deletedIndex >= 0)
            {
                _directoryFiles.RemoveAt(deletedIndex);
                _currentDirectoryIndex = deletedIndex; // now the image that followed it
            }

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
                _displayedImage = null;
                DeleteButton.IsEnabled = false;
                ExportButton.IsEnabled = false;
                ResizeButton.IsEnabled = false;
                CropButton.IsEnabled = false;
                UpdateDirectoryNavButtons();
            }
            else
            {
                // Clamp index and navigate to the next image
                _currentDirectoryIndex = Math.Clamp(_currentDirectoryIndex, 0, _directoryFiles.Count - 1);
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

        // Resizing applies to the cropped image
        var area = EditGeometry.GetKeptArea(_viewModel.EditOptions, _viewModel.CurrentImage.Width, _viewModel.CurrentImage.Height);
        int currentWidth = _viewModel.EditOptions.ResizeWidth ?? area.Width;
        int currentHeight = _viewModel.EditOptions.ResizeHeight ?? area.Height;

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
    private bool _resumeAnimationAfterCrop;

    /// <summary>
    /// Enters crop mode: shows the whole image with the current selection, and replaces
    /// the floating controls with the crop bar (Reset / Cancel / Apply).
    /// </summary>
    private void CropButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isCropModeActive || _displayedImage is not { } image || !ReferenceEquals(image, _viewModel.CurrentImage)) return;

        _isCropModeActive = true;
        _resumeAnimationAfterCrop = _viewModel.IsAnimating;
        StopAnimation();
        _viewModel.IsAnimating = false;

        SetEditingEnabled(false);
        FloatingControls.Visibility = Visibility.Collapsed;
        CropBar.Visibility = Visibility.Visible;
        CropOverlay.Visibility = Visibility.Visible;
        CropOverlay.Begin(image.Width, image.Height, _viewModel.EditOptions);

        SetFitToggleState(isFit: true);
        ApplyEditOptionsToView();
        CropOverlay.SetZoom(ImageScrollViewer.ZoomFactor);
        CropApplyButton.Focus(FocusState.Programmatic);
    }

    private void CropOverlay_SelectionChanged(object? sender, EventArgs e)
    {
        if (CropOverlay.Selection is not { } selection) return;
        var size = EditGeometry.GetRotatedSize(selection.Bounds.Size, _viewModel.EditOptions.RotationDegrees);
        CropSizeLabel.Text = $"{size.Width} × {size.Height}";
    }

    private void CropResetButton_Click(object sender, RoutedEventArgs e) => CropOverlay.Reset();

    private void CropCancelButton_Click(object sender, RoutedEventArgs e) => ExitCropMode();

    private void CropApplyButton_Click(object sender, RoutedEventArgs e) => ApplyCrop();

    /// <summary>Keeps the selected area. The file itself only changes when it is exported.</summary>
    private void ApplyCrop()
    {
        if (!_isCropModeActive || _displayedImage is not { } image || CropOverlay.Selection is not { } selection) return;

        var options = _viewModel.EditOptions;
        var oldArea = EditGeometry.GetKeptArea(options, image.Width, image.Height);
        var newArea = selection.Bounds;
        options.CropRect = selection.IsFullImage ? null : newArea;

        // A resize chosen before keeps its scale, so the new area is not distorted.
        if (options.ResizeWidth is { } width)
            options.ResizeWidth = Math.Max(1, (int)Math.Round((double)width * newArea.Width / oldArea.Width));
        if (options.ResizeHeight is { } height)
            options.ResizeHeight = Math.Max(1, (int)Math.Round((double)height * newArea.Height / oldArea.Height));

        ExitCropMode();
    }

    /// <summary>Leaves crop mode, showing the image with the crop that was last applied.</summary>
    private void ExitCropMode()
    {
        if (!_isCropModeActive) return;

        _isCropModeActive = false;
        CropOverlay.Visibility = Visibility.Collapsed;
        CropBar.Visibility = Visibility.Collapsed;
        FloatingControls.Visibility = Visibility.Visible;
        SetEditingEnabled(true);

        SetFitToggleState(isFit: true);
        ApplyEditOptionsToView();
        ShowFloatingControls();

        if (_resumeAnimationAfterCrop && _animation is not null)
        {
            _viewModel.IsAnimating = true;
            StartAnimation();
        }
    }

    /// <summary>Blocks the actions that make no sense in the middle of a crop.</summary>
    private void SetEditingEnabled(bool isEnabled)
    {
        ExportButton.IsEnabled = isEnabled;
        DeleteButton.IsEnabled = isEnabled;
        RotateButton.IsEnabled = isEnabled;
        FlipButton.IsEnabled = isEnabled;
        ResizeButton.IsEnabled = isEnabled;
        CropButton.IsEnabled = isEnabled;
        UpdateDirectoryNavButtons();
    }

    /// <summary>
    /// Shows the image as it will be exported: flipped, rotated and cropped.
    /// While cropping, the whole image is shown instead.
    /// </summary>
    private void ApplyEditOptionsToView()
    {
        // While another image is loading, the one on screen stays as it is.
        if (_displayedImage is not { } image || !ReferenceEquals(image, _viewModel.CurrentImage)) return;

        var options = _viewModel.EditOptions;
        var area = _isCropModeActive
            ? new System.Drawing.Rectangle(0, 0, image.Width, image.Height)
            : EditGeometry.GetKeptArea(options, image.Width, image.Height);
        var size = EditGeometry.GetRotatedSize(area.Size, options.RotationDegrees);
        var offset = EditGeometry.GetImageOffset(area, options, image.Width, image.Height);

        ImageRotateTransform.Angle = options.RotationDegrees;
        ImageScaleTransform.ScaleX = options.FlipHorizontal ? -1 : 1;
        ImageScaleTransform.ScaleY = options.FlipVertical ? -1 : 1;

        ImageGrid.Width = image.Width;
        ImageGrid.Height = image.Height;
        Canvas.SetLeft(ImageGrid, offset.X);
        Canvas.SetTop(ImageGrid, offset.Y);

        ImageStage.Width = size.Width;
        ImageStage.Height = size.Height;
        ImageStage.Clip = _isCropModeActive
            ? null // the crop handles stick out of the image
            : new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, size.Width, size.Height) };

        StatusDimensions.Text = options.CropRect is null || _isCropModeActive
            ? $"{size.Width} × {size.Height}"
            : $"{size.Width} × {size.Height} (cropped from {image.Width} × {image.Height})";

        if (FitToggleButton.IsChecked == true) FitImageToWindow();
    }

    #endregion

    #region Floating Controls Auto-Hide

    /// <summary>How long the mouse must stay still before the floating controls hide.</summary>
    private static readonly TimeSpan ControlsHideDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>Last pointer position over the viewer, in window coordinates; null when outside.</summary>
    private Windows.Foundation.Point? _pointerPosition;
    private bool _isPointerPressed;

    private void TrackPointerForFloatingControls()
    {
        // handledEventsToo: buttons, the slider and the crop overlay mark these events as handled.
        var handler = new PointerEventHandler(ViewerArea_PointerActivity);
        ViewerArea.AddHandler(UIElement.PointerMovedEvent, handler, true);
        ViewerArea.AddHandler(UIElement.PointerPressedEvent, handler, true);
        ViewerArea.AddHandler(UIElement.PointerReleasedEvent, handler, true);
        ViewerArea.PointerExited += (_, _) => _pointerPosition = null;
    }

    private void ViewerArea_PointerActivity(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        bool isPressed = point.Properties.IsLeftButtonPressed;

        // WinUI also raises PointerMoved when the content changes under a still mouse.
        if (_pointerPosition == point.Position && isPressed == _isPointerPressed) return;

        _pointerPosition = point.Position;
        _isPointerPressed = isPressed;
        ShowFloatingControls();
    }

    private void ShowFloatingControls()
    {
        FloatingControls.Opacity = 1;
        FloatingControls.IsHitTestVisible = true;
        _hideControlsTimer.Stop();
        _hideControlsTimer.Start();
    }

    private void HideControlsTimer_Tick(object? sender, object e)
    {
        // Keep them while dragging the slider or pointing at a control; the timer checks again.
        if (_pointerPosition is { } position &&
            (_isPointerPressed || VisualTreeHelper.FindElementsInHostCoordinates(position, FloatingControls).Any()))
        {
            return;
        }

        _hideControlsTimer.Stop();
        FloatingControls.Opacity = 0;
        FloatingControls.IsHitTestVisible = false;
    }

    #endregion

    #region Animation Playback

    private void ShowAnimationControls(WebPImage image)
    {
        AnimationControls.Visibility = Visibility.Visible;

        FrameScrubber.Visibility = Visibility.Visible;
        FrameScrubber.Maximum = image.FrameCount - 1;
        FrameScrubber.Value = 0;

        StatusFrameInfo.Text = $"Frame 1/{image.FrameCount}";
    }

    private void HideAnimationControls()
    {
        AnimationControls.Visibility = Visibility.Collapsed;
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

        SetPlayPauseState(isPlaying: true);

        // Decode the next frame in the background while the current one is shown.
        _animation.PrefetchNext();
        _animationTimer.Interval = GetFrameInterval(_viewModel.CurrentFrameIndex);
        _animationTimer.Start();
    }

    private void StopAnimation()
    {
        _animationTimer.Stop();
        SetPlayPauseState(isPlaying: false);
    }

    /// <summary>Icon-only button: the tooltip and the accessible name say what it does.</summary>
    private void SetPlayPauseState(bool isPlaying)
    {
        var action = isPlaying ? "Pause" : "Play";
        PlayPauseIcon.Kind = isPlaying ? MaterialIconKind.Pause : MaterialIconKind.Play;
        ToolTipService.SetToolTip(PlayPauseButton, $"{action} (Space)");
        AutomationProperties.SetName(PlayPauseButton, action);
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
    /// Points the directory list at the image just opened. The folder is listed in the
    /// background, and only when it is a different one or its files have changed.
    /// </summary>
    private async Task UpdateDirectoryAsync(string filePath)
    {
        // The slideshow walks the current list, so it must not change underneath it
        if (_isSlideshowActive) return;

        int request = ++_directoryRequest;
        if (_folderIndex?.IsFor(filePath) == true)
        {
            SetDirectoryFiles(_directoryFiles, filePath);
        }
        else
        {
            // The arrows must not go back to the previous folder while the new one is listed
            _folderIndex = null;
            SetDirectoryFiles(new List<string>(), filePath);
        }

        FolderIndex index;
        try
        {
            // An image missing from the list means the list is out of date
            index = await FolderIndex.GetAsync(filePath, _supportedExtensions, _currentDirectoryIndex >= 0 ? _folderIndex : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The image itself is open; there is just nothing to browse
            System.Diagnostics.Debug.WriteLine($"Folder not listed: {ex.Message}");
            return;
        }

        if (request != _directoryRequest || _isSlideshowActive || ReferenceEquals(index, _folderIndex)) return;

        // The user may have moved to another image of the folder meanwhile
        var current = _currentDirectoryIndex >= 0 ? _directoryFiles[_currentDirectoryIndex] : filePath;
        _folderIndex = index;
        SetDirectoryFiles(index.Files.ToList(), current);
    }

    private void SetDirectoryFiles(List<string> files, string currentFile)
    {
        _directoryFiles = files;
        _currentDirectoryIndex = files.FindIndex(f => IsSamePath(f, currentFile));

        // Update the slideshow VM with the file list
        _slideshowViewModel.Files = _directoryFiles;
        _slideshowViewModel.CurrentIndex = _currentDirectoryIndex >= 0 ? _currentDirectoryIndex : 0;

        UpdateDirectoryNavButtons();
    }

    private static bool IsSamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void UpdateDirectoryNavButtons()
    {
        bool hasMultiple = _directoryFiles.Count > 1;
        bool canNavigate = hasMultiple && !_isCropModeActive;
        PrevImageButton.IsEnabled = canNavigate;
        PrevImageButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        NextImageButton.IsEnabled = canNavigate;
        NextImageButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
        SlideshowButton.IsEnabled = canNavigate;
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

        // The arrow keys reach the viewer's buttons if the slideshow loses the focus
        if (_isSlideshowActive)
        {
            await MoveSlideAsync(delta);
            return;
        }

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
        if (_isSlideshowActive || _directoryFiles.Count < 2) return;

        _isSlideshowActive = true;

        // Enter fullscreen presentation mode
        RememberWindowBounds();
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);

        // Show the overlay; the layout must be up to date for it to take the focus
        SlideshowOverlay.Visibility = Visibility.Visible;
        SlideshowOverlay.UpdateLayout();
        SlideshowOverlay.Focus(FocusState.Programmatic);

        _slideshowTimer.Interval = TimeSpan.FromSeconds(_slideshowIntervalSeconds);
        _ = ShowSlideAsync(Math.Max(_currentDirectoryIndex, 0));
    }

    private void StopSlideshow()
    {
        if (!_isSlideshowActive) return;

        _isSlideshowActive = false;
        _slideshowTimer.Stop();
        _slideGeneration++;
        _nextSlide = null;

        // Exit fullscreen and hide the overlay
        var appWindow = GetAppWindowForCurrentWindow();
        appWindow.SetPresenter(AppWindowPresenterKind.Default);

        SlideshowOverlay.Visibility = Visibility.Collapsed;
        SlideshowLoadingRing.IsActive = false;
        SlideshowImageDisplay.Source = null;

        // Leave the viewer on the last slide. If it is the image already open,
        // it is not loaded again, so its edits are kept.
        var lastSlide = _directoryFiles[_currentDirectoryIndex];
        if (!IsSamePath(lastSlide, _viewModel.CurrentImage?.FilePath))
        {
            _ = LoadImageFromPathAsync(lastSlide);
        }
    }

    private async void SlideshowTimer_Tick(object? sender, object e) => await MoveSlideAsync(+1);

    private Task MoveSlideAsync(int delta)
        => ShowSlideAsync((_currentDirectoryIndex + delta + _directoryFiles.Count) % _directoryFiles.Count);

    /// <summary>
    /// Shows a slide without touching the main viewer, then prepares the next one.
    /// The timer restarts once the slide is on screen, so each one gets its full time.
    /// </summary>
    private async Task ShowSlideAsync(int index)
    {
        _slideshowTimer.Stop();
        int generation = ++_slideGeneration;
        _currentDirectoryIndex = index;
        _slideshowViewModel.CurrentIndex = index;

        var filePath = _directoryFiles[index];
        SlideshowFilenameText.Text = Path.GetFileName(filePath);
        SlideshowIndexText.Text = $"{index + 1} of {_directoryFiles.Count}";

        var decode = _nextSlide is { } next && next.FilePath == filePath ? next.Bitmap : DecodeSlideAsync(filePath);
        _nextSlide = null;
        SlideshowLoadingRing.IsActive = !decode.IsCompleted;
        var bitmap = await decode;

        // Another slide was requested meanwhile, or the slideshow ended.
        if (generation != _slideGeneration) return;

        SlideshowLoadingRing.IsActive = false;
        SlideshowImageDisplay.Source = bitmap;
        _slideshowTimer.Start();

        var nextPath = _directoryFiles[(index + 1) % _directoryFiles.Count];
        _nextSlide = (nextPath, DecodeSlideAsync(nextPath));
    }

    /// <summary>Decodes a slide in the background; null when the file cannot be opened.</summary>
    private async Task<WriteableBitmap?> DecodeSlideAsync(string filePath)
    {
        try
        {
            var image = await _imagePipeline.LoadAsync(filePath);

            // Decode straight into the new bitmap's pixel buffer (no intermediate array).
            var bitmap = new WriteableBitmap(image.Width, image.Height);
            await _imagePipeline.DecodeFrameIntoAsync(image, 0, PixelBufferMemory.For(bitmap));
            bitmap.Invalidate();
            return bitmap;
        }
        catch
        {
            // A broken image must not stop the slideshow
            return null;
        }
    }

    private async void SlideshowOverlay_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case Windows.System.VirtualKey.Escape:
            case Windows.System.VirtualKey.Space:
                e.Handled = true;
                StopSlideshow();
                break;

            case Windows.System.VirtualKey.Left:
                e.Handled = true;
                await MoveSlideAsync(-1);
                break;

            case Windows.System.VirtualKey.Right:
                e.Handled = true;
                await MoveSlideAsync(+1);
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
            // ESC — exit slideshow, crop mode or fullscreen, in that order
            case Windows.System.VirtualKey.Escape:
                if (_isSlideshowActive)
                {
                    StopSlideshow();
                    e.Handled = true;
                }
                else if (_isCropModeActive)
                {
                    ExitCropMode();
                    e.Handled = true;
                }
                else if (GetAppWindowForCurrentWindow().Presenter.Kind == AppWindowPresenterKind.FullScreen)
                {
                    ToggleFullScreen();
                    e.Handled = true;
                }
                break;

            // Enter — apply the crop
            case Windows.System.VirtualKey.Enter:
                if (_isCropModeActive)
                {
                    ApplyCrop();
                    e.Handled = true;
                }
                break;

            // Space — play/pause animation in main viewer
            case Windows.System.VirtualKey.Space:
                if (!_isSlideshowActive && !_isCropModeActive && _viewModel.CurrentImage?.IsAnimated == true)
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
            RememberWindowBounds();
            appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
    }

    private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Task 5.3 — Reapply fit zoom whenever the window is resized while Fit mode is active
        if (FitToggleButton.IsChecked == true) FitImageToWindow();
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

        // Restore window size, and its position unless that monitor is no longer connected
        var width = _settingsStore.Get("window.width", 1280);
        var height = _settingsStore.Get("window.height", 800);
        var appWindow = GetAppWindowForCurrentWindow();
        var size = new Windows.Graphics.SizeInt32(Math.Max(width, 400), Math.Max(height, 300));
        var x = _settingsStore.Get<int?>("window.x", null);
        var y = _settingsStore.Get<int?>("window.y", null);
        var bounds = new Windows.Graphics.RectInt32(x ?? 0, y ?? 0, size.Width, size.Height);
        if (x is not null && y is not null && DisplayArea.GetFromRect(bounds, DisplayAreaFallback.None) is not null)
        {
            appWindow.MoveAndResize(bounds);
        }
        else
        {
            appWindow.Resize(size);
        }

        if (_settingsStore.Get("window.maximized", false) && appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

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
        UpdateRecentMenu();
    }

    /// <summary>
    /// Stores the window size and position. Fullscreen, maximized and minimized windows
    /// keep the last normal ones, so the window can go back to them.
    /// </summary>
    private void RememberWindowBounds()
    {
        var appWindow = GetAppWindowForCurrentWindow();
        if (_settingsStore is null || appWindow.Presenter is not OverlappedPresenter presenter) return;
        if (presenter.State == OverlappedPresenterState.Minimized) return;

        bool isMaximized = presenter.State == OverlappedPresenterState.Maximized;
        _settingsStore.Set("window.maximized", isMaximized);
        if (isMaximized) return;

        _settingsStore.Set("window.width", appWindow.Size.Width);
        _settingsStore.Set("window.height", appWindow.Size.Height);
        _settingsStore.Set("window.x", appWindow.Position.X);
        _settingsStore.Set("window.y", appWindow.Position.Y);
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _animationTimer.Stop();
        _hideControlsTimer.Stop();
        _slideshowTimer.Stop();
        ReleaseAnimation();

        if (_settingsStore is null) return;

        RememberWindowBounds();

        // Persist theme
        _settingsStore.Set("ui.theme", _currentTheme.ToString());

        // Persist recent files
        _settingsStore.Set("recent.files", _recentFiles);

        // Synchronous on purpose: the process may end as soon as this method returns.
        try
        {
            _settingsStore.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The window is closing, there is nowhere to show this; the previous settings remain.
            System.Diagnostics.Debug.WriteLine($"Settings not saved: {ex.Message}");
        }
    }

    /// <summary>Adds a file to the top of the recent files list (max 10 entries).</summary>
    private void AddToRecentFiles(string filePath)
    {
        _recentFiles.RemoveAll(f => IsSamePath(f, filePath));
        _recentFiles.Insert(0, filePath);
        if (_recentFiles.Count > MaxRecentFiles)
            _recentFiles.RemoveAt(_recentFiles.Count - 1);
        UpdateRecentMenu();
    }

    private void RemoveFromRecentFiles(string filePath)
    {
        _recentFiles.RemoveAll(f => IsSamePath(f, filePath));
        UpdateRecentMenu();
    }

    /// <summary>Fills the recent files menu: file names, with the full path as tooltip.</summary>
    private void UpdateRecentMenu()
    {
        RecentMenu.Items.Clear();
        foreach (var filePath in _recentFiles)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileName(filePath) };
            ToolTipService.SetToolTip(item, filePath);
            item.Click += async (_, _) => await OpenRecentFileAsync(filePath);
            RecentMenu.Items.Add(item);
        }
        RecentButton.IsEnabled = _recentFiles.Count > 0;
    }

    private async Task OpenRecentFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            RemoveFromRecentFiles(filePath);
            ErrorBar.Title = "File not found";
            ErrorBar.Message = $"{filePath} was moved or deleted.";
            ErrorBar.IsOpen = true;
            return;
        }

        await LoadImageFromPathAsync(filePath);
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
