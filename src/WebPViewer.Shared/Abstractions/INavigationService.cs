namespace WebPViewer.Shared.Abstractions;

/// <summary>
/// UI-agnostic navigation service for navigating between views.
/// Each platform (WinUI, Avalonia) provides its own implementation.
/// </summary>
public interface INavigationService
{
    /// <summary>
    /// Navigates to the image viewer view for the specified file.
    /// </summary>
    /// <param name="filePath">Path to the WebP file to view.</param>
    void NavigateToViewer(string filePath);

    /// <summary>
    /// Navigates to the export dialog for the specified file.
    /// </summary>
    /// <param name="filePath">Path to the WebP file to export.</param>
    void NavigateToExport(string filePath);
}
