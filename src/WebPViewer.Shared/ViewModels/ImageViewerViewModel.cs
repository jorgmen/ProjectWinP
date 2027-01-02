using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;
using WebPViewer.Shared.Abstractions;

namespace WebPViewer.Shared.ViewModels;

/// <summary>
/// ViewModel for the main image viewer.
/// Manages image display state, zoom, pan, and animation playback.
/// Framework-agnostic — uses CommunityToolkit.Mvvm.
/// </summary>
public partial class ImageViewerViewModel(IImagePipeline imagePipeline, IFileDialogService fileDialogService) : ObservableObject
{
    private readonly IImagePipeline _imagePipeline = imagePipeline ?? throw new ArgumentNullException(nameof(imagePipeline));
    private readonly IFileDialogService _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));

    [ObservableProperty]
    private WebPImage? _currentImage;

    [ObservableProperty]
    private int _currentFrameIndex;

    [ObservableProperty]
    private bool _isAnimating;

    [ObservableProperty]
    private double _zoomLevel = 1.0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFitToWindow))]
    private FitMode _fitMode = FitMode.FitToWindow;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private EditOptions _editOptions = new();

    public bool IsFitToWindow => FitMode == FitMode.FitToWindow;

    [RelayCommand]
    private async Task OpenFileAsync(CancellationToken ct)
    {
        var filters = _imagePipeline.GetSupportedExtensions().Select(ext => "*" + ext).ToList();
        var filePath = await _fileDialogService.OpenFileAsync(filters);

        if (filePath is not null)
        {
            await LoadImageAsync(filePath, ct);
        }
    }

    [RelayCommand]
    private async Task LoadImageAsync(string filePath, CancellationToken ct)
    {
        try
        {
            IsLoading = true;
            ErrorMessage = null;
            IsAnimating = false;
            CurrentFrameIndex = 0;
            EditOptions = new EditOptions();

            CurrentImage = await _imagePipeline.LoadAsync(filePath, ct);
        }
        catch (OperationCanceledException)
        {
            // User cancelled — no action needed
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Failed to load image: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Sets an image whose metadata was already loaded by the view, resetting
    /// per-image state exactly like <see cref="LoadImageCommand"/> but without
    /// reading and parsing the file a second time.
    /// </summary>
    public void SetLoadedImage(WebPImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ErrorMessage = null;
        IsAnimating = false;
        CurrentFrameIndex = 0;
        EditOptions = new EditOptions();
        CurrentImage = image;
    }

    [RelayCommand]
    private void NextFrame()
    {
        if (CurrentImage is null || !CurrentImage.IsAnimated) return;
        CurrentFrameIndex = (CurrentFrameIndex + 1) % CurrentImage.FrameCount;
    }

    [RelayCommand]
    private void PrevFrame()
    {
        if (CurrentImage is null || !CurrentImage.IsAnimated) return;
        CurrentFrameIndex = (CurrentFrameIndex - 1 + CurrentImage.FrameCount) % CurrentImage.FrameCount;
    }

    [RelayCommand]
    private void TogglePlay()
    {
        if (CurrentImage is null || !CurrentImage.IsAnimated) return;
        IsAnimating = !IsAnimating;
    }

    [RelayCommand]
    private void ZoomIn()
    {
        ZoomLevel = Math.Min(ZoomLevel * 1.25, 10.0);
        FitMode = FitMode.Manual;
    }

    [RelayCommand]
    private void ZoomOut()
    {
        ZoomLevel = Math.Max(ZoomLevel / 1.25, 0.1);
        FitMode = FitMode.Manual;
    }

    [RelayCommand]
    private void FitToWindow()
    {
        FitMode = FitMode.FitToWindow;
        ZoomLevel = 1.0;
    }

    [RelayCommand]
    private void ActualSize()
    {
        FitMode = FitMode.ActualSize;
        ZoomLevel = 1.0;
    }

    [RelayCommand]
    private void RotateRight()
    {
        EditOptions.RotationDegrees = (EditOptions.RotationDegrees + 90) % 360;
        OnPropertyChanged(nameof(EditOptions));
    }

    [RelayCommand]
    private void RotateLeft()
    {
        EditOptions.RotationDegrees = (EditOptions.RotationDegrees - 90 + 360) % 360;
        OnPropertyChanged(nameof(EditOptions));
    }

    [RelayCommand]
    private void FlipHorizontal()
    {
        EditOptions.FlipHorizontal = !EditOptions.FlipHorizontal;
        OnPropertyChanged(nameof(EditOptions));
    }

    [RelayCommand]
    private void FlipVertical()
    {
        EditOptions.FlipVertical = !EditOptions.FlipVertical;
        OnPropertyChanged(nameof(EditOptions));
    }

    public void NotifyEditOptionsChanged()
    {
        OnPropertyChanged(nameof(EditOptions));
    }
}

/// <summary>
/// Describes how the image is fitted within the viewer.
/// </summary>
public enum FitMode
{
    /// <summary>Scale to fit the window while preserving aspect ratio.</summary>
    FitToWindow,

    /// <summary>Display at 100% (1:1 pixel) size.</summary>
    ActualSize,

    /// <summary>User-controlled zoom level.</summary>
    Manual
}
