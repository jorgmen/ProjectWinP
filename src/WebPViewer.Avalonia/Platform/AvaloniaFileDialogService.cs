using WebPViewer.Shared.Abstractions;

namespace WebPViewer.Avalonia.Platform;

/// <summary>
/// Avalonia implementation of <see cref="IFileDialogService"/>.
/// Uses Avalonia's cross-platform file dialog API.
/// </summary>
public class AvaloniaFileDialogService : IFileDialogService
{
    /// <inheritdoc />
    public Task<string?> OpenFileAsync(IReadOnlyList<string> filters)
    {
        // TODO: Phase 2, Sprint 5, Task 5.4 — Implement using Avalonia StorageProvider
        throw new NotImplementedException();
    }

    /// <inheritdoc />
    public Task<string?> SaveFileAsync(string defaultName, IReadOnlyList<string> filters)
    {
        // TODO: Phase 2, Sprint 5, Task 5.4 — Implement using Avalonia StorageProvider
        throw new NotImplementedException();
    }
}
