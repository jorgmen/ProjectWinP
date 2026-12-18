using Microsoft.UI.Xaml;
using WebPViewer.Shared.Abstractions;
using Windows.Storage.Pickers;

namespace WebPViewer.WinUI.Platform;

/// <summary>
/// WinUI 3 implementation of <see cref="IFileDialogService"/>
/// using Windows App SDK file pickers.
/// Requires window handle initialization for non-packaged apps.
/// </summary>
public class WinUIFileDialogService : IFileDialogService
{
    /// <inheritdoc />
    public async Task<string?> OpenFileAsync(IReadOnlyList<string> filters)
    {
        var picker = new FileOpenPicker();

        // Get the window handle for non-packaged/unpackaged WinUI apps
        InitializeWithWindow(picker);

        // Add filter extensions (convert "*.webp" to ".webp")
        foreach (var filter in filters)
        {
            var ext = filter.StartsWith("*") ? filter[1..] : filter;
            picker.FileTypeFilter.Add(ext);
        }

        // Fallback — pickers require at least one filter
        if (picker.FileTypeFilter.Count == 0)
        {
            picker.FileTypeFilter.Add("*");
        }

        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
        picker.ViewMode = PickerViewMode.Thumbnail;

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    /// <inheritdoc />
    public async Task<string?> SaveFileAsync(string defaultName, IReadOnlyList<string> filters)
    {
        var picker = new FileSavePicker();

        // Get the window handle for non-packaged/unpackaged WinUI apps
        InitializeWithWindow(picker);

        picker.SuggestedFileName = defaultName;
        picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;

        // Build file type choices from filters (e.g., "*.png" → ".png")
        foreach (var filter in filters)
        {
            var ext = filter.StartsWith("*") ? filter[1..] : filter;
            var label = ext.TrimStart('.').ToUpperInvariant() + " File";
            picker.FileTypeChoices.Add(label, new List<string> { ext });
        }

        // Require at least one file type choice
        if (picker.FileTypeChoices.Count == 0)
        {
            picker.FileTypeChoices.Add("All Files", new List<string> { "." });
        }

        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    /// <summary>
    /// Associates the picker with the main window handle.
    /// Required for unpackaged WinUI 3 apps that don't run inside an AppContainer.
    /// </summary>
    private static void InitializeWithWindow(object picker)
    {
        var mainWindow = App.Current.MainWindow;
        if (mainWindow is null) return;

        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hWnd);
    }
}
