namespace WebPViewer.Shared.Abstractions;

/// <summary>
/// UI-agnostic service contract for file open/save dialogs.
/// Each platform (WinUI, Avalonia) provides its own implementation.
/// </summary>
public interface IFileDialogService
{
    /// <summary>
    /// Shows a file open dialog and returns the selected file path.
    /// </summary>
    /// <param name="filters">File type filters (e.g., "*.webp", "*.png").</param>
    /// <returns>The selected file path, or null if cancelled.</returns>
    Task<string?> OpenFileAsync(IReadOnlyList<string> filters);

    /// <summary>
    /// Shows a file save dialog and returns the selected target path.
    /// </summary>
    /// <param name="defaultName">Suggested file name.</param>
    /// <param name="filters">File type filters for the save dialog.</param>
    /// <returns>The selected save path, or null if cancelled.</returns>
    Task<string?> SaveFileAsync(string defaultName, IReadOnlyList<string> filters);
}
