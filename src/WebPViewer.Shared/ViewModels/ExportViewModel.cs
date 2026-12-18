using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WebPViewer.Core.Models;
using WebPViewer.Core.Services;
using WebPViewer.Shared.Abstractions;

namespace WebPViewer.Shared.ViewModels;

/// <summary>
/// ViewModel for the export (Save As) dialog.
/// Manages format selection and export execution.
/// </summary>
public partial class ExportViewModel : ObservableObject
{
    private readonly IFormatConverter _formatConverter;
    private readonly IFileDialogService _fileDialogService;

    [ObservableProperty]
    private string? _sourcePath;

    [ObservableProperty]
    private ImageFormat _targetFormat = ImageFormat.Png;

    [ObservableProperty]
    private string? _targetPath;

    [ObservableProperty]
    private bool _isExporting;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _exportComplete;

    [ObservableProperty]
    private int _jpegQuality = 85;

    public EditOptions? EditOptions { get; set; }

    public ExportViewModel(IFormatConverter formatConverter, IFileDialogService fileDialogService)
    {
        _formatConverter = formatConverter ?? throw new ArgumentNullException(nameof(formatConverter));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
    }

    partial void OnTargetFormatChanged(ImageFormat value)
    {
        if (!string.IsNullOrEmpty(TargetPath))
        {
            var extension = value switch
            {
                ImageFormat.Png => ".png",
                ImageFormat.Jpeg => ".jpg",
                ImageFormat.Bmp => ".bmp",
                _ => ".png"
            };
            try
            {
                TargetPath = Path.ChangeExtension(TargetPath, extension);
            }
            catch { }
        }
    }

    [RelayCommand]
    public async Task BrowseTargetAsync()
    {
        if (string.IsNullOrWhiteSpace(SourcePath)) return;

        var extension = TargetFormat switch
        {
            ImageFormat.Png => ".png",
            ImageFormat.Jpeg => ".jpg",
            ImageFormat.Bmp => ".bmp",
            _ => ".png"
        };

        var defaultName = Path.GetFileNameWithoutExtension(SourcePath) + extension;
        var filters = new List<string> { $"*{extension}" };

        var savePath = await _fileDialogService.SaveFileAsync(defaultName, filters);
        if (savePath is not null)
        {
            TargetPath = savePath;
        }
    }

    [RelayCommand]
    private async Task ExportAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(SourcePath)) return;

        try
        {
            IsExporting = true;
            ErrorMessage = null;
            ExportComplete = false;

            // Determine output file extension
            var extension = TargetFormat switch
            {
                ImageFormat.Png => ".png",
                ImageFormat.Jpeg => ".jpg",
                ImageFormat.Bmp => ".bmp",
                _ => throw new InvalidOperationException($"Unsupported target format: {TargetFormat}")
            };

            var defaultName = Path.GetFileNameWithoutExtension(SourcePath) + extension;
            var filters = new List<string> { $"*{extension}" };

            var savePath = TargetPath ?? await _fileDialogService.SaveFileAsync(defaultName, filters);
            if (savePath is null) return;

            TargetPath = savePath;

            await _formatConverter.ConvertAsync(SourcePath, savePath, TargetFormat, JpegQuality, EditOptions, ct);
            ExportComplete = true;
        }
        catch (OperationCanceledException)
        {
            // User cancelled
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Export failed: {ex.Message}";
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        // The CancellationToken from ExportAsync handles actual cancellation
        // This command is for UI binding to close the dialog
    }
}
