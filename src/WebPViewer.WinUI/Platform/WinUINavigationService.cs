using WebPViewer.Shared.Abstractions;
using WebPViewer.WinUI.Views;

namespace WebPViewer.WinUI.Platform;

/// <summary>
/// WinUI 3 implementation of <see cref="INavigationService"/>.
/// Triggers image loading and export dialog display through the MainWindow.
/// </summary>
public class WinUINavigationService : INavigationService
{
    /// <inheritdoc />
    public void NavigateToViewer(string filePath)
    {
        if (App.Current.MainWindow is MainWindow mainWindow)
        {
            _ = mainWindow.OpenFromArgsAsync(filePath);
        }
    }

    /// <inheritdoc />
    public void NavigateToExport(string filePath)
    {
        // TODO: Sprint 4 — Show ExportDialog with filePath
        // This will be implemented when the ExportDialog UI is completed.
    }
}
