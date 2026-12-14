using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using RatioConsole.Core.Updates;

namespace RatioConsole.Tests.Updates;

public sealed class UpdateInstallerTests : IDisposable
{
    private const string ZipName = "RatioConsole-win-x64.zip";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ratioconsole-tests-" + Guid.NewGuid().ToString("N"));

    public UpdateInstallerTests()
    {
        WriteFiles(InstallDir, new()
        {
            ["RatioConsole.exe"] = "alt",
            ["RatioConsole.Watchdog.exe"] = "alt",
            [Path.Combine("de", "PresentationCore.resources.dll")] = "alt",
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string InstallDir => Path.Combine(_root, "Programs", "RatioConsole");
    private string UpdatesDir => Path.Combine(_root, "updates");

    private static ConsoleVersion V(string text) => ConsoleVersion.Parse(text);

    private static void WriteFiles(string directory, Dictionary<string, string> files)
    {
        foreach (var (name, content) in files)
        {
            var path = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    /// <summary>Baut ein Paket wie build.bat (Dateien direkt im Zip) und legt es wie die Konsole nach dem Download ab.</summary>
    private StagedUpdate Stage(string version, params string[] names)
    {
        var source = Path.Combine(_root, "paket-" + version);
        WriteFiles(source, names.ToDictionary(name => name, _ => "neu " + version));
        var zip = Path.Combine(_root, $"{version}.zip");
        ZipFile.CreateFromDirectory(source, zip);
        var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
        var manifest = Encoding.UTF8.GetBytes($$"""{ "version": "{{version}}", "zip": "{{ZipName}}", "sha256": "{{sha}}" }""");
        return StagedUpdate.Stage(UpdatesDir, manifest, zip);
    }

    private StagedUpdate StageComplete(string version) =>
        Stage(version, "RatioConsole.exe", "RatioConsole.Watchdog.exe", "RatioConsole.Core.dll");

    private string Installed(string name) => File.ReadAllText(Path.Combine(InstallDir, name));

    [Fact]
    public void Staged_FindsNewestPendingVersion()
    {
        StageComplete("0.2.0");
        StageComplete("0.3.0");
        Directory.CreateDirectory(Path.Combine(UpdatesDir, "0.4.0.download"));
        Directory.CreateDirectory(Path.Combine(UpdatesDir, "0.5.0"));

        Assert.Equal(V("0.3.0"), StagedUpdate.TryGetPending(UpdatesDir, V("0.1.0"))?.Manifest.Version);
        Assert.Null(StagedUpdate.TryGetPending(UpdatesDir, V("0.3.0")));
        Assert.Null(StagedUpdate.TryGetPending(Path.Combine(_root, "fehlt"), V("0.1.0")));
    }

    [Fact]
    public void Install_SwapsFilesAndKeepsOldVersion()
    {
        var staged = StageComplete("0.2.0");

        var result = UpdateInstaller.Apply(staged, InstallDir);

        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.Equal("neu 0.2.0", Installed("RatioConsole.exe"));
        Assert.Equal("neu 0.2.0", Installed("RatioConsole.Core.dll"));
        Assert.False(Directory.Exists(Path.Combine(InstallDir, "de")));
        Assert.Equal("alt", File.ReadAllText(Path.Combine(InstallDir + ".old", "RatioConsole.Watchdog.exe")));
        Assert.False(Directory.Exists(InstallDir + ".new"));
        Assert.Null(StagedUpdate.TryGetPending(UpdatesDir, V("0.1.0")));
    }

    [Fact]
    public void Install_RejectsHashMismatchAndKeepsOldVersion()
    {
        var staged = StageComplete("0.2.0");
        File.AppendAllText(staged.ZipPath, "angehängt");

        var result = UpdateInstaller.Apply(staged, InstallDir);

        Assert.Equal(InstallOutcome.Discarded, result.Outcome);
        Assert.Equal("alt", Installed("RatioConsole.exe"));
        Assert.Null(StagedUpdate.TryGetPending(UpdatesDir, V("0.1.0")));
    }

    [Fact]
    public void Install_RejectsPackageWithoutWatchdog()
    {
        var staged = Stage("0.2.0", "RatioConsole.exe");

        var result = UpdateInstaller.Apply(staged, InstallDir);

        Assert.Equal(InstallOutcome.Discarded, result.Outcome);
        Assert.Equal("alt", Installed("RatioConsole.Watchdog.exe"));
        Assert.False(Directory.Exists(InstallDir + ".new"));
    }

    [Fact]
    public void Install_RollsBackWhenSwapFails()
    {
        var staged = StageComplete("0.2.0");
        int moves = 0;
        void FailOnFifthMove(string from, string to)
        {
            // Drei Einträge gehen nach .old, der zweite neue scheitert wie an einer gesperrten Datei.
            if (++moves == 5) throw new IOException("gesperrt");
            UpdateInstaller.MoveEntry(from, to);
        }

        var result = UpdateInstaller.Apply(staged, InstallDir, FailOnFifthMove);

        Assert.Equal(InstallOutcome.Postponed, result.Outcome);
        Assert.Equal("alt", Installed("RatioConsole.exe"));
        Assert.Equal("alt", Installed(Path.Combine("de", "PresentationCore.resources.dll")));
        Assert.False(File.Exists(Path.Combine(InstallDir, "RatioConsole.Core.dll")));
        Assert.False(Directory.Exists(InstallDir + ".new"));
        Assert.NotNull(StagedUpdate.TryGetPending(UpdatesDir, V("0.1.0")));
    }

    [Fact]
    public void Install_RollbackContinuesPastStuckEntry()
    {
        var staged = StageComplete("0.2.0");
        int moves = 0;
        void FailForwardAndFirstMoveBack(string from, string to)
        {
            // Der zweite neue Eintrag ist gesperrt, und der erste lässt sich auch nicht mehr zurückschieben.
            if (++moves is 5 or 6) throw new IOException("gesperrt");
            UpdateInstaller.MoveEntry(from, to);
        }

        var result = UpdateInstaller.Apply(staged, InstallDir, FailForwardAndFirstMoveBack);

        Assert.Equal(InstallOutcome.RollbackIncomplete, result.Outcome);
        // Der zweite Durchgang lief trotzdem: was nicht im Weg steht, ist wieder im Programmordner.
        Assert.Equal("alt", Installed(Path.Combine("de", "PresentationCore.resources.dll")));
        Assert.True(Directory.Exists(InstallDir + ".old"));
        Assert.True(Directory.Exists(InstallDir + ".new"));
        Assert.NotNull(UpdateInstaller.CleanUp(InstallDir));
        Assert.True(Directory.Exists(InstallDir + ".old"));
        Assert.Equal(InstallOutcome.RollbackIncomplete, UpdateInstaller.Apply(staged, InstallDir).Outcome);
        Assert.True(Directory.Exists(InstallDir + ".old"));
    }

    [Fact]
    public void Install_KeepsOldVersionUntilConfirmed()
    {
        UpdateInstaller.Apply(StageComplete("0.2.0"), InstallDir);

        Assert.True(UpdateInstaller.IsUnconfirmed(InstallDir));
        Assert.Null(UpdateInstaller.CleanUp(InstallDir));
        Assert.True(Directory.Exists(InstallDir + ".old"));

        Assert.Null(UpdateInstaller.Confirm(InstallDir));
        Assert.False(UpdateInstaller.IsUnconfirmed(InstallDir));
        Assert.Null(UpdateInstaller.CleanUp(InstallDir));
        Assert.False(Directory.Exists(InstallDir + ".old"));
        Assert.Equal("neu 0.2.0", Installed("RatioConsole.exe"));
    }

    [Fact]
    public void RollBack_RestoresOldVersionOfUnconfirmedUpdate()
    {
        UpdateInstaller.Apply(StageComplete("0.2.0"), InstallDir);

        var result = UpdateInstaller.RollBack(InstallDir);

        Assert.Equal(InstallOutcome.RolledBack, result.Outcome);
        Assert.Equal("alt", Installed("RatioConsole.exe"));
        Assert.Equal("alt", Installed(Path.Combine("de", "PresentationCore.resources.dll")));
        Assert.False(File.Exists(Path.Combine(InstallDir, "RatioConsole.Core.dll")));
        Assert.False(UpdateInstaller.IsUnconfirmed(InstallDir));
        Assert.Null(UpdateInstaller.CleanUp(InstallDir));
        Assert.False(Directory.Exists(InstallDir + ".old"));
        Assert.False(Directory.Exists(InstallDir + ".new"));
    }

    [Fact]
    public void RollBack_WithoutOldVersionChangesNothing()
    {
        var result = UpdateInstaller.RollBack(InstallDir);

        Assert.Equal(InstallOutcome.Postponed, result.Outcome);
        Assert.Equal("alt", Installed("RatioConsole.exe"));
    }

    [Fact]
    public void Install_DropsSetupScriptsFromPackage()
    {
        var staged = Stage("0.2.0", "RatioConsole.exe", "RatioConsole.Watchdog.exe", "setup-console.ps1", "undo-console.ps1", "Autologon64.exe");

        var result = UpdateInstaller.Apply(staged, InstallDir);

        Assert.Equal(InstallOutcome.Installed, result.Outcome);
        Assert.False(File.Exists(Path.Combine(InstallDir, "setup-console.ps1")));
        Assert.False(File.Exists(Path.Combine(InstallDir, "undo-console.ps1")));
        Assert.False(File.Exists(Path.Combine(InstallDir, "Autologon64.exe")));
    }

    [Fact]
    public void Install_CleanUpRemovesOldFolders()
    {
        WriteFiles(InstallDir + ".old", new() { ["RatioConsole.exe"] = "älter" });
        WriteFiles(InstallDir + ".new", new() { ["RatioConsole.exe"] = "halb" });

        Assert.Null(UpdateInstaller.CleanUp(InstallDir));
        Assert.False(Directory.Exists(InstallDir + ".old"));
        Assert.False(Directory.Exists(InstallDir + ".new"));
        Assert.Equal("alt", Installed("RatioConsole.exe"));
    }
}
