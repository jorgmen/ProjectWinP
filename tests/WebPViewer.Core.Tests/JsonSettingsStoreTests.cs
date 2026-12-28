using WebPViewer.Core.Settings;

namespace WebPViewer.Core.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("webpviewer-settings").FullName;

    private string FilePath => Path.Combine(_dir, "app", "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Save_WritesTheFileBeforeReturning()
    {
        var store = new JsonSettingsStore(FilePath);
        store.Set("window.x", -120);
        store.Set("recent.files", new List<string> { "a.webp", "b.jpg" });
        store.Save();

        var reloaded = new JsonSettingsStore(FilePath);
        Assert.Equal(-120, reloaded.Get<int?>("window.x", null));
        Assert.Null(reloaded.Get<int?>("window.y", null));
        Assert.Equal(["a.webp", "b.jpg"], reloaded.Get("recent.files", new List<string>()));
    }

    [Fact]
    public void Save_ReplacesPreviousSettings_WithoutLeavingTemporaryFiles()
    {
        for (int i = 0; i < 10; i++)
        {
            var store = new JsonSettingsStore(FilePath);
            store.Set("window.width", 800 + i);
            store.Save();
        }

        Assert.Equal(809, new JsonSettingsStore(FilePath).Get("window.width", 0));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
    }
}
