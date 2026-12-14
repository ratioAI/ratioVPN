using RatioConsole.Core.Input;
using RatioConsole.Core.Settings;

namespace RatioConsole.Tests.Settings;

public sealed class JsonFileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void JsonFileStore_RoundTrip()
    {
        var store = new JsonFileStore<ConsoleSettings>(Path.Combine(_dir, "settings.json"));
        var settings = new ConsoleSettings();
        settings.Input.Layout = ButtonLayout.Xbox;
        settings.Vpn.Country = "NL";
        store.Save(settings);

        var loaded = store.Load();
        Assert.Equal(ButtonLayout.Xbox, loaded.Input.Layout);
        Assert.Equal("NL", loaded.Vpn.Country);
        Assert.Null(store.LastProblem);
        Assert.Contains("\"xbox\"", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void JsonFileStore_MissingFileGivesDefaults()
    {
        var store = new JsonFileStore<ConsoleSettings>(Path.Combine(_dir, "fehlt.json"));
        var loaded = store.Load();
        Assert.Equal(15, loaded.Power.IdleMinutes);
        Assert.Equal("ipleak.net", new Uri(loaded.Browser.QuickTiles[0].Url).Host);
    }

    [Fact]
    public void JsonFileStore_CorruptFileFallsBackAndKeepsCopy()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ \"input\": { \"layout\": ");
        var store = new JsonFileStore<ConsoleSettings>(path);

        var loaded = store.Load();

        Assert.Equal(ButtonLayout.Nintendo, loaded.Input.Layout);
        Assert.NotNull(store.LastProblem);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void JsonFileStore_UnknownEnumValueFallsBack()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ \"input\": { \"layout\": \"gamecube\" } }");
        var loaded = new JsonFileStore<ConsoleSettings>(path).Load();
        Assert.Equal(ButtonLayout.Nintendo, loaded.Input.Layout);
    }

    [Fact]
    public void JsonFileStore_UnreadableFileFallsBackWithoutBadCopy()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ \"input\": { \"layout\": \"xbox\" } }");
        var store = new JsonFileStore<ConsoleSettings>(path);

        // Eine exklusiv geöffnete Datei steht für Virenscanner oder Sicherung, die sie gerade sperren.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var loaded = store.Load();
            Assert.Equal(ButtonLayout.Nintendo, loaded.Input.Layout);
        }

        Assert.NotNull(store.LastProblem);
        Assert.False(File.Exists(path + ".bad"));
    }

    [Fact]
    public void JsonFileStore_NullSectionGetsDefaults()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ \"system\": null, \"power\": null, \"vpn\": { \"country\": \"NL\" } }");

        var loaded = new JsonFileStore<ConsoleSettings>(path).Load();

        Assert.NotNull(loaded.System);
        Assert.Equal(15, loaded.Power.IdleMinutes);
        Assert.Equal("NL", loaded.Vpn.Country);
    }

    [Fact]
    public void JsonFileStore_SaveLeavesNoTempFile()
    {
        var path = Path.Combine(_dir, "settings.json");
        new JsonFileStore<ConsoleSettings>(path).Save(new ConsoleSettings());
        Assert.False(File.Exists(path + ".tmp"));
    }
}
