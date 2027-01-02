namespace WebPViewer.Core.Services;

/// <summary>
/// The images of one folder, sorted by name, together with the folder's modification time.
/// That time changes when a file is added, deleted or renamed, so comparing it is enough to
/// know whether the folder has to be listed again.
/// </summary>
public sealed class FolderIndex
{
    private readonly DateTime _modifiedUtc;

    private FolderIndex(string folder, DateTime modifiedUtc, IReadOnlyList<string> files)
    {
        Folder = folder;
        _modifiedUtc = modifiedUtc;
        Files = files;
    }

    /// <summary>Path of the folder.</summary>
    public string Folder { get; }

    /// <summary>Full paths of its images.</summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>
    /// Returns <paramref name="current"/> if it is still valid for the folder of
    /// <paramref name="filePath"/>, or lists the folder on a background thread.
    /// </summary>
    /// <param name="filePath">Full path of the image being opened.</param>
    /// <param name="extensions">Extensions to include, with their leading dot.</param>
    /// <param name="current">The index obtained last time, if any.</param>
    public static Task<FolderIndex> GetAsync(string filePath, IReadOnlySet<string> extensions, FolderIndex? current)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(extensions);

        return Task.Run(() =>
        {
            var folder = Path.GetDirectoryName(filePath)
                ?? throw new ArgumentException("The path has no folder.", nameof(filePath));

            // Read before listing: a change made meanwhile is then noticed the next time.
            var modifiedUtc = Directory.GetLastWriteTimeUtc(folder);
            if (current is not null && current.IsFor(filePath) && current._modifiedUtc == modifiedUtc) return current;

            var files = Directory
                .EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Where(f => extensions.Contains(Path.GetExtension(f)))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new FolderIndex(folder, modifiedUtc, files);
        });
    }

    /// <summary>True when <paramref name="filePath"/> is directly inside this folder.</summary>
    public bool IsFor(string filePath)
        => string.Equals(Path.GetDirectoryName(filePath), Folder, StringComparison.OrdinalIgnoreCase);
}
