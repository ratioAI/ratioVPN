using System.Diagnostics.CodeAnalysis;

namespace RatioConsole.Core.Library;

/// <summary>
/// Pfadfunktionen, die immer mit Windows-Regeln arbeiten. System.IO.Path folgt dem Betriebssystem, die Scanner
/// lesen aber Windows-Pfade und sollen unter Linux in den Tests genauso rechnen wie am Konsolen-PC.
/// </summary>
public static class WindowsPath
{
    public const char Separator = '\\';

    private const string UncPrefix = @"\\";
    private static readonly char[] Separators = ['\\', '/'];
    private static readonly char[] InvalidNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>Schrägstriche werden Backslashes, doppelte Trenner fallen weg, der letzte Trenner auch (außer bei „C:\“).</summary>
    public static string Normalize(string path)
    {
        var unified = path.Replace('/', Separator);
        bool isUnc = unified.StartsWith(UncPrefix, StringComparison.Ordinal);
        var parts = unified.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        var joined = string.Join(Separator, parts);
        if (isUnc) return UncPrefix + joined;
        if (IsDrive(joined)) return joined + Separator;
        return unified.StartsWith(Separator) ? Separator + joined : joined;
    }

    public static string Combine(string first, params string[] more)
    {
        var result = first.TrimEnd(Separators);
        foreach (var part in more)
            result += Separator + part.Trim(Separators);
        return Normalize(result);
    }

    /// <summary>Übergeordneter Ordner; null bei einem Laufwerk oder einer Freigabe (\\server\freigabe).</summary>
    public static string? GetDirectoryName(string path)
    {
        var normalized = Normalize(path);
        if (IsRoot(normalized)) return null;
        int index = normalized.LastIndexOf(Separator);
        if (index <= 0) return null;
        var parent = normalized[..index];
        return IsDrive(parent) ? parent + Separator : parent;
    }

    public static string GetFileName(string path)
    {
        int index = path.LastIndexOfAny(Separators);
        return index < 0 ? path : path[(index + 1)..];
    }

    /// <summary>Endung mit Punkt („.exe“) oder leer.</summary>
    public static string GetExtension(string path)
    {
        var name = GetFileName(path);
        int dot = name.LastIndexOf('.');
        return dot < 0 ? "" : name[dot..];
    }

    public static string GetFileNameWithoutExtension(string path)
    {
        var name = GetFileName(path);
        int dot = name.LastIndexOf('.');
        return dot < 0 ? name : name[..dot];
    }

    public static bool IsRooted(string path) =>
        path.StartsWith(UncPrefix, StringComparison.Ordinal) ||
        (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && Separators.Contains(path[2]));

    /// <summary>
    /// Liegt die Datei in diesem Ordner oder darunter? Verglichen wird an Ordnergrenzen, damit C:\Games\Foo nicht
    /// auch C:\Games\FooBar erfasst.
    /// </summary>
    public static bool IsUnder(string path, string directory)
    {
        var dir = Normalize(directory);
        var prefix = dir.EndsWith(Separator) ? dir : dir + Separator;
        return Normalize(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSameOrUnder(string path, string directory) =>
        string.Equals(Normalize(path), Normalize(directory), StringComparison.OrdinalIgnoreCase) || IsUnder(path, directory);

    /// <summary>
    /// Macht aus einem Kernel-Pfad (\Device\HarddiskVolume3\Spiele\x.exe) einen Laufwerkspfad. Die Zuordnung Gerät →
    /// Laufwerk („\Device\HarddiskVolume3“ → „C:“) liefert Windows; null, wenn kein Laufwerk passt.
    /// </summary>
    public static string? FromDevicePath(string devicePath, IReadOnlyDictionary<string, string> drivesByDevice)
    {
        foreach (var (device, drive) in drivesByDevice)
        {
            bool isOnDevice = devicePath.Length > device.Length && devicePath[device.Length] == Separator &&
                devicePath.StartsWith(device, StringComparison.OrdinalIgnoreCase);
            if (isOnDevice) return Normalize(drive + devicePath[device.Length..]);
        }
        return null;
    }

    /// <summary>Ein einzelner Ordner- oder Dateiname ohne Trenner und ohne „..“, damit Daten von außen nicht aus dem Ordner führen.</summary>
    public static bool IsPlainName([NotNullWhen(true)] string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.IndexOfAny(InvalidNameChars) < 0 &&
        !name.Any(char.IsControl) &&
        name.Trim('.').Length > 0;

    private static bool IsDrive(string path) => path.Length == 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';

    private static bool IsRoot(string normalized)
    {
        if (normalized.Length == 3 && IsDrive(normalized[..2])) return true;
        if (!normalized.StartsWith(UncPrefix, StringComparison.Ordinal)) return false;
        return normalized.Count(c => c == Separator) <= 3;
    }
}
