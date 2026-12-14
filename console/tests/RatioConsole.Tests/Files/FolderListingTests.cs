using RatioConsole.Core.Files;

namespace RatioConsole.Tests.Files;

public sealed class FolderListingTests : IDisposable
{
    private static readonly string[] GameFiles = [".exe", ".lnk"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));

    public FolderListingTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Folder_FoldersFirstThenMatchingFiles()
    {
        Directory.CreateDirectory(Path.Combine(_root, "spiele"));
        Directory.CreateDirectory(Path.Combine(_root, "Emulatoren"));
        Touch("Zelda.EXE");
        Touch("Celeste.lnk");
        Touch("liesmich.txt");

        var content = FolderListing.List(_root, GameFiles);

        Assert.Equal(["Emulatoren", "spiele", "Celeste.lnk", "Zelda.EXE"], content.Items.Select(i => i.Name));
        Assert.Equal([FolderItemKind.Folder, FolderItemKind.Folder, FolderItemKind.File, FolderItemKind.File], content.Items.Select(i => i.Kind));
        Assert.Equal(Path.Combine(_root, "Celeste.lnk"), content.Items[2].Path);
        Assert.False(content.IsTruncated);
    }

    [Fact]
    public void Folder_SkipsLinkedFolders()
    {
        var target = Directory.CreateDirectory(Path.Combine(_root, "Ziel"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "Schleife"), target.FullName);

        var content = FolderListing.List(_root, GameFiles);

        Assert.Equal(["Ziel"], content.Items.Select(i => i.Name));
    }

    [Fact]
    public void Folder_SkipsHiddenEntries()
    {
        var hidden = Directory.CreateDirectory(Path.Combine(_root, ".versteckt"));
        hidden.Attributes |= FileAttributes.Hidden;
        Touch("Spiel.exe");

        var content = FolderListing.List(_root, GameFiles);

        Assert.Equal(["Spiel.exe"], content.Items.Select(i => i.Name));
    }

    [Fact]
    public void Folder_CapsLongFolders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Ordner"));
        for (int i = 0; i < FolderListing.MaxEntries + 5; i++) Touch($"spiel{i:D4}.exe");

        var content = FolderListing.List(_root, GameFiles);

        Assert.Equal(FolderListing.MaxEntries, content.Items.Count);
        Assert.Equal("Ordner", content.Items[0].Name);
        Assert.True(content.IsTruncated);
    }

    [Fact]
    public void Folder_MissingFolderThrows()
    {
        Assert.Throws<DirectoryNotFoundException>(() => FolderListing.List(Path.Combine(_root, "fehlt"), GameFiles));
    }

    [Fact]
    public void Folder_ParentStopsAtRoot()
    {
        var games = Path.Combine(_root, "Spiele");

        Assert.Equal(_root, FolderListing.ParentOf(games + Path.DirectorySeparatorChar));
        Assert.Equal(_root, FolderListing.ParentOf(games));
        Assert.Null(FolderListing.ParentOf(Path.GetPathRoot(_root)!));
    }

    private void Touch(string name) => File.WriteAllText(Path.Combine(_root, name), "");
}
