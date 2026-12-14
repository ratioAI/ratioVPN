using System.Globalization;
using System.Reflection;

namespace RatioConsole.Core.Updates;

/// <summary>Versionsnummer nach SemVer 2.0 (<c>0.2.0</c>, <c>0.3.0-beta.1</c>); ein Build-Anhang (<c>+4f2a9c1</c>) zählt nicht.</summary>
public readonly record struct ConsoleVersion : IComparable<ConsoleVersion>
{
    private const int MaxNumberDigits = 9;

    private readonly string? _prerelease;

    public ConsoleVersion(int major, int minor, int patch, string? prerelease = null)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        _prerelease = string.IsNullOrEmpty(prerelease) ? null : prerelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }

    /// <summary>Vorab-Kennung ohne Bindestrich, z. B. „beta.1“; leer bei einer fertigen Version.</summary>
    public string Prerelease => _prerelease ?? "";

    public bool IsPrerelease => _prerelease is not null;

    public static bool TryParse(string? text, out ConsoleVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var core = text.Trim();
        int plus = core.IndexOf('+');
        if (plus >= 0) core = core[..plus];
        string prerelease = "";
        int dash = core.IndexOf('-');
        if (dash >= 0)
        {
            prerelease = core[(dash + 1)..];
            core = core[..dash];
            if (!IsValidPrerelease(prerelease)) return false;
        }
        var parts = core.Split('.');
        if (parts.Length != 3) return false;
        if (!TryNumber(parts[0], out int major) || !TryNumber(parts[1], out int minor) || !TryNumber(parts[2], out int patch))
            return false;
        version = new ConsoleVersion(major, minor, patch, prerelease);
        return true;
    }

    public static ConsoleVersion Parse(string text) =>
        TryParse(text, out var version) ? version : throw new FormatException($"„{text}“ ist keine gültige Versionsnummer.");

    /// <summary>Version eines Programmteils; die Informationsversion kennt Vorab-Kennungen, die Assembly-Version nicht.</summary>
    public static ConsoleVersion Of(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (TryParse(informational, out var version)) return version;
        var plain = assembly.GetName().Version;
        return plain is null ? default : new ConsoleVersion(plain.Major, plain.Minor, Math.Max(0, plain.Build));
    }

    public int CompareTo(ConsoleVersion other)
    {
        int result = Major.CompareTo(other.Major);
        if (result == 0) result = Minor.CompareTo(other.Minor);
        if (result == 0) result = Patch.CompareTo(other.Patch);
        if (result != 0) return result;
        // Eine Vorabversion kommt vor der fertigen Version.
        if (IsPrerelease != other.IsPrerelease) return IsPrerelease ? -1 : 1;
        return ComparePrerelease(Prerelease, other.Prerelease);
    }

    public static bool operator <(ConsoleVersion left, ConsoleVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(ConsoleVersion left, ConsoleVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(ConsoleVersion left, ConsoleVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(ConsoleVersion left, ConsoleVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";

    private static bool TryNumber(string text, out int value)
    {
        value = 0;
        return text.Length is > 0 and <= MaxNumberDigits && text.All(char.IsAsciiDigit)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidPrerelease(string prerelease) =>
        prerelease.Length > 0
        && prerelease.Split('.').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));

    /// <summary>Teile nach Punkten: Zahlen als Zahlen, Zahlen vor Text, sonst Text nach Zeichencode, kürzere Liste zuerst.</summary>
    private static int ComparePrerelease(string left, string right)
    {
        var a = left.Split('.');
        var b = right.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            int result = ComparePart(a[i], b[i]);
            if (result != 0) return result;
        }
        return a.Length.CompareTo(b.Length);
    }

    private static int ComparePart(string left, string right)
    {
        bool isLeftNumber = left.All(char.IsAsciiDigit);
        bool isRightNumber = right.All(char.IsAsciiDigit);
        if (isLeftNumber != isRightNumber) return isLeftNumber ? -1 : 1;
        if (!isLeftNumber) return Math.Sign(string.CompareOrdinal(left, right));
        // Lange Zahlen ohne Überlauf vergleichen: erst die Länge ohne führende Nullen, dann die Ziffern.
        var x = left.TrimStart('0');
        var y = right.TrimStart('0');
        return x.Length != y.Length ? x.Length.CompareTo(y.Length) : Math.Sign(string.CompareOrdinal(x, y));
    }
}
