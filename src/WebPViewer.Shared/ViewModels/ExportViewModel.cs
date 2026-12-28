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
    private int _quality = 85;

    public EditOptions? EditOptions { get; set; }

    public ExportViewModel(IFormatConverter formatConverter, IFileDialogService fileDialogService)
    {
        _formatConverter = formatConverter ?? throw new ArgumentNullException(nameof(formatConverter));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
    }

    /// <summary>File extensions of an export format, the default one first.</summary>
    private static string[] ExtensionsOf(ImageFormat format) => format switch
    {
        ImageFormat.Png => [".png"],
        ImageFormat.Jpeg => [".jpg", ".jpeg"],
        ImageFormat.WebP => [".webp"],
        ImageFormat.Avif => [".avif"],
        _ => throw new InvalidOperationException($"Unsupported target format: {format}")
    };

    private Task<string?> AskTargetPathAsync(string sourcePath)
    {
        var extensions = ExtensionsOf(TargetFormat);
        var defaultName = Path.GetFileNameWithoutExtension(sourcePath) + extensions[0];
        return _fileDialogService.SaveFileAsync(defaultName, extensions.Select(e => $"*{e}").ToList());
    }

    partial void OnTargetFormatChanged(ImageFormat value)
    {
        if (!string.IsNullOrEmpty(TargetPath))
        {
            var newPath = Path.ChangeExtension(TargetPath, ExtensionsOf(value)[0]);

            // The save dialog asks before replacing a file, but it only asked about the old
            // name. If the new one is taken (maybe by the source image), it must be chosen again.
            TargetPath = File.Exists(newPath) ? null : newPath;
        }
    }

    [RelayCommand]
    public async Task BrowseTargetAsync()
    {
        if (string.IsNullOrWhiteSpace(SourcePath)) return;

        var savePath = await AskTargetPathAsync(SourcePath);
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

            var savePath = TargetPath ?? await AskTargetPathAsync(SourcePath);
            if (savePath is null) return;

            TargetPath = savePath;

            await _formatConverter.ConvertAsync(SourcePath, savePath, TargetFormat, Quality, EditOptions, ct);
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
