using WebPViewer.Core.Services;

namespace WebPViewer.Core.Tests;

public sealed class FolderIndexTests : IDisposable
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".avif" };

    private readonly string _dir = Directory.CreateTempSubdirectory("webpviewer-folder").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Create(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "");
        return path;
    }

    // An old date, so that the next change always gives the folder a different one.
    private void AgeFolder() => Directory.SetLastWriteTimeUtc(_dir, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private static string[] Names(FolderIndex index) => index.Files.Select(f => Path.GetFileName(f)).ToArray();

    [Fact]
    public async Task ListsOnlyTheImagesOfTheFolder_SortedByName()
    {
        var b = Create("b.png");
        Create("C.AVIF");
        Create("a.png");
        Create("notes.txt");
        Directory.CreateDirectory(Path.Combine(_dir, "sub.png"));

        var index = await FolderIndex.GetAsync(b, Extensions, null);

        Assert.Equal(["a.png", "b.png", "C.AVIF"], Names(index));
        Assert.Equal(b, index.Files[1]);
    }

    [Fact]
    public async Task UnchangedFolder_IsNotListedAgain()
    {
        var a = Create("a.png");
        var b = Create("b.png");

        var index = await FolderIndex.GetAsync(a, Extensions, null);

        Assert.Same(index, await FolderIndex.GetAsync(b, Extensions, index));
    }

    [Fact]
    public async Task AddedAndDeletedFiles_AreNoticed()
    {
        var a = Create("a.png");
        var b = Create("b.png");
        AgeFolder();
        var index = await FolderIndex.GetAsync(a, Extensions, null);

        Create("c.png");
        index = await FolderIndex.GetAsync(a, Extensions, index);
        Assert.Equal(["a.png", "b.png", "c.png"], Names(index));

        AgeFolder();
        index = await FolderIndex.GetAsync(a, Extensions, null);
        File.Delete(b);
        index = await FolderIndex.GetAsync(a, Extensions, index);
        Assert.Equal(["a.png", "c.png"], Names(index));
    }

    [Fact]
    public async Task AnotherFolder_IsListed()
    {
        var index = await FolderIndex.GetAsync(Create("a.png"), Extensions, null);
        var sub = Directory.CreateDirectory(Path.Combine(_dir, "sub")).FullName;
        var other = Path.Combine(sub, "z.png");
        File.WriteAllText(other, "");

        Assert.False(index.IsFor(other));
        index = await FolderIndex.GetAsync(other, Extensions, index);

        Assert.Equal([other], index.Files);
    }

    [Fact]
    public async Task MissingFolder_Fails()
        => await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => FolderIndex.GetAsync(Path.Combine(_dir, "gone", "a.png"), Extensions, null));
}
