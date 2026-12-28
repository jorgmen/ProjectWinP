using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WebPViewer.Core.Models;
using WebPViewer.Shared.ViewModels;

namespace WebPViewer.WinUI.Views;

/// <summary>
/// Export dialog for exporting to PNG, JPEG, WebP or AVIF.
/// </summary>
public sealed partial class ExportDialog : ContentDialog
{
    public ExportViewModel ViewModel { get; }

    public ExportDialog(ExportViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        this.InitializeComponent();

        this.PrimaryButtonClick += ContentDialog_PrimaryButtonClick;
        
        // Select the correct initial format radio button
        InitializeFormatSelection();
    }

    private void InitializeFormatSelection()
    {
        switch (ViewModel.TargetFormat)
        {
            case ImageFormat.Png:
                PngRadio.IsChecked = true;
                break;
            case ImageFormat.Jpeg:
                JpegRadio.IsChecked = true;
                break;
            case ImageFormat.WebP:
                WebPRadio.IsChecked = true;
                break;
            case ImageFormat.Avif:
                AvifRadio.IsChecked = true;
                break;
        }
    }

    private void FormatRadioButton_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag && ViewModel != null)
        {
            if (Enum.TryParse<ImageFormat>(tag, true, out var format))
            {
                ViewModel.TargetFormat = format;
            }
        }
    }

    private async void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            await ViewModel.ExportCommand.ExecuteAsync(null);
            if (ViewModel.ExportComplete)
            {
                deferral.Complete();
            }
            else
            {
                args.Cancel = true;
                deferral.Complete();
            }
        }
        catch
        {
            args.Cancel = true;
            deferral.Complete();
        }
    }

    // Helper methods for x:Bind bindings

    public bool CanExport(string? targetPath, bool isExporting)
    {
        return !string.IsNullOrWhiteSpace(targetPath) && !isExporting;
    }

    public Visibility GetQualitySliderVisibility(ImageFormat format)
    {
        return format != ImageFormat.Png ? Visibility.Visible : Visibility.Collapsed;
    }

    public string GetQualitySliderHeader(int quality)
    {
        return $"Quality ({quality}%)";
    }

    public Visibility GetExportingProgressVisibility(bool isExporting)
    {
        return isExporting ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool HasErrorMessage(string? errorMessage)
    {
        return !string.IsNullOrWhiteSpace(errorMessage);
    }
}
