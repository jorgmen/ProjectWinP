namespace WebPViewer.Core.Services;

/// <summary>
/// Writes a file in one step: the content goes to a temporary file in the same folder, which
/// then replaces the target. If writing fails, an existing target keeps its content.
/// </summary>
internal static class AtomicFile
{
    public static void WriteAllBytes(string path, byte[] content)
    {
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, content);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }
    }
}
