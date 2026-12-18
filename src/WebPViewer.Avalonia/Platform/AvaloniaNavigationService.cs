using WebPViewer.Shared.Abstractions;

namespace WebPViewer.Avalonia.Platform;

/// <summary>
/// Avalonia implementation of <see cref="INavigationService"/>.
/// </summary>
public class AvaloniaNavigationService : INavigationService
{
    /// <inheritdoc />
    public void NavigateToViewer(string filePath)
    {
        // TODO: Phase 2, Sprint 5, Task 5.4 — Implement view navigation
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public void NavigateToExport(string filePath)
    {
        // TODO: Phase 2 — Implement export dialog navigation
        throw new NotImplementedException();
    }
}
