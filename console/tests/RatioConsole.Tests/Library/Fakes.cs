using System.Text.RegularExpressions;
using RatioConsole.Core.Library;

namespace RatioConsole.Tests.Library;

/// <summary>Liest Beispieldateien aus Samples/, die der Build neben die Test-DLL kopiert.</summary>
internal static class Samples
{
    public static string Read(string relativePath) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", relativePath));
}

/// <summary>
/// Dateisystem im Speicher mit Windows-Pfaden. Groß-/Kleinschreibung und Trenner sind egal wie unter Windows,
/// damit die Scanner unter Linux genauso laufen wie am Konsolen-PC.
/// </summary>
internal sealed class FakeFileSystem : IFileSystemReader
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);

    public FakeFileSystem AddFile(string path, string content = "")
    {
        var normalized = WindowsPath.Normalize(path);
        _files[normalized] = content;
        if (WindowsPath.GetDirectoryName(normalized) is { } parent) AddDirectory(parent);
        return this;
    }

    public FakeFileSystem AddSample(string path, string samplePath) => AddFile(path, Samples.Read(samplePath));

    public FakeFileSystem AddDirectory(string path)
    {
        for (string? dir = WindowsPath.Normalize(path); dir is not null; dir = WindowsPath.GetDirectoryName(dir))
            _directories.Add(dir);
        return this;
    }

    public bool FileExists(string path) => _files.ContainsKey(WindowsPath.Normalize(path));

    public bool DirectoryExists(string path) => _directories.Contains(WindowsPath.Normalize(path));

    public string ReadAllText(string path) =>
        _files.TryGetValue(WindowsPath.Normalize(path), out var content) ? content : throw new FileNotFoundException(path);

    public IEnumerable<string> EnumerateFiles(string directory, string searchPattern)
    {
        var pattern = WildcardToRegex(searchPattern);
        return ChildrenOf(_files.Keys, directory).Where(f => pattern.IsMatch(WindowsPath.GetFileName(f)));
    }

    public IEnumerable<string> EnumerateDirectories(string directory) => ChildrenOf(_directories, directory);

    private static IEnumerable<string> ChildrenOf(IEnumerable<string> paths, string directory)
    {
        var parent = WindowsPath.Normalize(directory);
        return paths
            .Where(p => string.Equals(WindowsPath.GetDirectoryName(p), parent, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Regex WildcardToRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
}

/// <summary>Registry als Wörterbuch; Elternschlüssel entstehen beim Anlegen eines Unterschlüssels mit.</summary>
internal sealed class FakeRegistry : IRegistryReader
{
    private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public FakeRegistry AddKey(RegistryRoot root, string keyPath, params (string Name, string Value)[] values)
    {
        var key = FullPath(root, keyPath);
        for (string? current = key; current is not null; current = Parent(current))
            _keys.TryAdd(current, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        foreach (var (name, value) in values) _keys[key][name] = value;
        return this;
    }

    public string? GetString(RegistryRoot root, string keyPath, string valueName) =>
        _keys.TryGetValue(FullPath(root, keyPath), out var values) && values.TryGetValue(valueName, out var value) ? value : null;

    public IReadOnlyList<string> GetSubKeyNames(RegistryRoot root, string keyPath)
    {
        var parent = FullPath(root, keyPath);
        return _keys.Keys
            .Where(k => string.Equals(Parent(k), parent, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[(parent.Length + 1)..])
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string FullPath(RegistryRoot root, string keyPath) => $"{root}\\{keyPath.Trim('\\')}";

    private static string? Parent(string key)
    {
        int index = key.LastIndexOf('\\');
        return index < 0 ? null : key[..index];
    }
}

/// <summary>Feste Liste installierter Store-Pakete.</summary>
internal sealed class FakePackageSource : IPackageSource
{
    private readonly InstalledPackage[] _packages;

    public FakePackageSource(params InstalledPackage[] packages) => _packages = packages;

    public IReadOnlyList<InstalledPackage> GetPackages() => _packages;
}

internal static class TestFolders
{
    public static readonly SystemFolders Windows = new(
        ProgramData: @"C:\ProgramData",
        ProgramFiles: @"C:\Program Files",
        ProgramFilesX86: @"C:\Program Files (x86)",
        LocalAppData: @"C:\Users\Konsole\AppData\Local",
        RoamingAppData: @"C:\Users\Konsole\AppData\Roaming",
        UserProfile: @"C:\Users\Konsole",
        Desktop: @"C:\Users\Konsole\Desktop",
        WindowsDirectory: @"C:\Windows");
}

internal static class ScannerExtensions
{
    public static List<GameEntry> ScanAll(this ILibraryScanner scanner, out List<ScanProblem> problems)
    {
        problems = [];
        return scanner.Scan(problems).ToList();
    }

    public static GameEntry Find(this IEnumerable<GameEntry> games, string id) => Assert.Single(games, g => g.Id == id);
}
