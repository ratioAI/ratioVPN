namespace RatioConsole.Core.Browser;

/// <summary>Ein Tab; ohne Url zeigt er die Startansicht mit Suchfeld und Schnellkacheln.</summary>
/// <param name="IsTv">TV-Oberfläche (z. B. youtube.com/tv): kein Zeiger, das Steuerkreuz sendet Pfeiltasten.</param>
public sealed record BrowserTab(int Id, string? Url, string Title, bool IsTv)
{
    public const string BlankTitle = "Neuer Tab";

    public bool IsBlank => Url is null;
}

/// <summary>Bis zu acht Tabs, einer davon aktiv. Es bleibt immer mindestens ein Tab, notfalls ein leerer.</summary>
public sealed class TabList
{
    public const int MaxTabs = 8;

    private readonly List<BrowserTab> _tabs = [];
    private int _lastId;

    public TabList() => _tabs.Add(NewTab(null, false));

    public IReadOnlyList<BrowserTab> Tabs => _tabs;
    public int ActiveIndex { get; private set; }
    public BrowserTab Active => _tabs[ActiveIndex];
    public bool IsFull => _tabs.Count >= MaxTabs;

    /// <summary>Hängt einen Tab an und wählt ihn.</summary>
    /// <returns>Den neuen Tab oder null, wenn schon acht offen sind.</returns>
    public BrowserTab? Add(string? url = null, bool isTv = false)
    {
        if (IsFull) return null;
        var tab = NewTab(url, isTv);
        _tabs.Add(tab);
        ActiveIndex = _tabs.Count - 1;
        return tab;
    }

    public bool Select(int id)
    {
        int index = IndexOf(id);
        if (index < 0) return false;
        ActiveIndex = index;
        return true;
    }

    /// <summary>Der rechte Nachbar wird aktiv, am Ende der linke; der letzte Tab wird durch einen leeren ersetzt.</summary>
    public void Close(int id)
    {
        int index = IndexOf(id);
        if (index < 0) return;
        _tabs.RemoveAt(index);
        if (_tabs.Count == 0) _tabs.Add(NewTab(null, false));
        if (index < ActiveIndex) ActiveIndex--;
        ActiveIndex = Math.Min(ActiveIndex, _tabs.Count - 1);
    }

    public void Update(int id, string? url, string title)
    {
        int index = IndexOf(id);
        if (index >= 0) _tabs[index] = _tabs[index] with { Url = url, Title = title };
    }

    /// <summary>Wechselt die Oberfläche eines Tabs, z. B. wenn YouTube TV in einem offenen Tab startet.</summary>
    public void SetTv(int id, bool isTv)
    {
        int index = IndexOf(id);
        if (index >= 0) _tabs[index] = _tabs[index] with { IsTv = isTv };
    }

    public BrowserTab? Find(int id)
    {
        int index = IndexOf(id);
        return index < 0 ? null : _tabs[index];
    }

    /// <summary>Ein TV-Tab auf demselben Host; die Streaming-Kachel wechselt dorthin, statt einen zweiten zu öffnen.</summary>
    public BrowserTab? FindTv(string url)
    {
        if (HostOf(url) is not { } host) return null;
        return _tabs.FirstOrDefault(t => t.IsTv && t.Url is not null && string.Equals(HostOf(t.Url), host, StringComparison.OrdinalIgnoreCase));
    }

    private int IndexOf(int id) => _tabs.FindIndex(t => t.Id == id);

    private static string? HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : null;

    private BrowserTab NewTab(string? url, bool isTv) => new(++_lastId, url, url is null ? BrowserTab.BlankTitle : TitleFor(url), isTv);

    /// <summary>Bis die Seite ihren Titel meldet, steht der Hostname im Tab; Adressen ohne Host (about:blank) bleiben ganz.</summary>
    public static string TitleFor(string url) => HostOf(url) ?? url;
}
