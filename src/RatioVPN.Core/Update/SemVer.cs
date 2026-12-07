using System.Globalization;
using System.Reflection;

namespace RatioVPN.Core.Update;

/// <summary>Versionsnummer nach SemVer 2.0 (z. B. 3.0.0, 3.0.0-beta.2). Build-Anhänge (+abc) werden ignoriert.</summary>
public readonly record struct SemVer : IComparable<SemVer>
{
    private readonly string? _pre;
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    /// <summary>Vorab-Kennung ohne Bindestrich (z. B. "beta.2"), sonst leer.</summary>
    public string Pre => _pre ?? "";

    public SemVer(int major, int minor, int patch, string? pre = null)
    {
        Major = major; Minor = minor; Patch = patch;
        _pre = string.IsNullOrEmpty(pre) ? null : pre;
    }

    public bool IsPrerelease => Pre.Length > 0;

    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string pre = "";
        int dash = s.IndexOf('-');
        if (dash >= 0) { pre = s[(dash + 1)..]; s = s[..dash]; if (pre.Length == 0) return false; }
        var parts = s.Split('.');
        if (parts.Length != 3) return false;
        var n = new int[3];
        for (int i = 0; i < 3; i++)
            if (parts[i].Length == 0 || parts[i].Length > 9 || !parts[i].All(char.IsAsciiDigit)
                || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return false;
        foreach (var id in pre.Length == 0 ? Array.Empty<string>() : pre.Split('.'))
            if (id.Length == 0 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return false;
        version = new SemVer(n[0], n[1], n[2], pre);
        return true;
    }

    public static SemVer Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"'{text}' ist keine gültige Versionsnummer.");

    /// <summary>Version einer Assembly: Informationsversion (kennt -beta.N), sonst die Assembly-Version.</summary>
    public static SemVer Of(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (TryParse(info, out var v)) return v;
        var a = assembly.GetName().Version;
        return a == null ? default : new SemVer(a.Major, a.Minor, Math.Max(0, a.Build));
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // Eine Vorabversion ist kleiner als die fertige Version
        if (Pre.Length == 0 && other.Pre.Length == 0) return 0;
        if (Pre.Length == 0) return 1;
        if (other.Pre.Length == 0) return -1;
        var a = Pre.Split('.');
        var b = other.Pre.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool an = a[i].All(char.IsAsciiDigit), bn = b[i].All(char.IsAsciiDigit);
            if (an && bn)
            {
                // Zahlen als Zahlen vergleichen (auch sehr lange): erst Länge ohne führende Nullen, dann Text
                string x = a[i].TrimStart('0'), y = b[i].TrimStart('0');
                c = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
            }
            else if (an != bn) c = an ? -1 : 1;
            else c = string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c < 0 ? -1 : 1;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;

    public override string ToString() => Pre.Length == 0 ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Pre}";
}
