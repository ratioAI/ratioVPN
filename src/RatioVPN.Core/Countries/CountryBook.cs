using RatioVPN.Core.Settings;

namespace RatioVPN.Core.Countries;

/// <summary>
/// Land je Verbindung: von Hand gesetzt (gilt immer) oder erkannt. Ein erkanntes Land gilt für die Länderwahl erst,
/// wenn es in dieser Sitzung bestätigt wurde – ein Anbieter kann Server verlegen, dann wäre das gemerkte Land falsch.
/// </summary>
public sealed class CountryBook
{
    private readonly Func<AppSettings> _settings;
    private readonly HashSet<string> _confirmed = new();
    private readonly object _lock = new();

    public CountryBook(Func<AppSettings> settings) => _settings = settings;

    private TunnelEntry? Entry(string tunnelId) => _settings().Tunnels.FirstOrDefault(t => t.Id == tunnelId);

    /// <summary>Override, sonst erkanntes Land, sonst "".</summary>
    public string EffectiveCountry(string tunnelId)
    {
        var e = Entry(tunnelId);
        if (e == null) return "";
        return e.CountryOverride.Length > 0 ? e.CountryOverride : e.DetectedCountry;
    }

    /// <summary>Override gesetzt oder Erkennung in dieser Sitzung bestätigt.</summary>
    public bool IsConfirmed(string tunnelId)
    {
        var e = Entry(tunnelId);
        if (e == null) return false;
        if (e.CountryOverride.Length > 0) return true;
        lock (_lock) return _confirmed.Contains(tunnelId);
    }

    /// <summary>Darf für eine Länderwahl dieses Landes genutzt werden.</summary>
    public bool IsUsable(string tunnelId, string country) =>
        country.Length > 0 && IsConfirmed(tunnelId) && string.Equals(EffectiveCountry(tunnelId), country, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ergebnis einer Prüfung übernehmen. true, wenn sich ein bekanntes Land in ein anderes bekanntes geändert hat.</summary>
    public bool Confirm(string tunnelId, string detected, DateTime at)
    {
        var e = Entry(tunnelId);
        if (e == null) return false;
        detected = CountryNames.Normalize(detected);
        bool changed = e.DetectedCountry.Length > 0 && detected.Length > 0 && e.DetectedCountry != detected;
        e.DetectedCountry = detected;
        e.DetectedCountryAt = at;
        lock (_lock) _confirmed.Add(tunnelId);
        return changed;
    }

    /// <summary>Von Hand gesetztes und erkanntes Land widersprechen sich.</summary>
    public bool HasConflict(string tunnelId)
    {
        var e = Entry(tunnelId);
        return e != null && e.CountryOverride.Length > 0 && e.DetectedCountry.Length > 0 && e.CountryOverride != e.DetectedCountry;
    }
}
