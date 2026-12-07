namespace RatioVPN.Core.Settings;

public static class FirstRun
{
    /// <summary>Ersteinrichtung nur für neue Nutzer: noch nie abgeschlossen und noch keine Verbindung vorhanden.</summary>
    public static bool ShouldShow(AppSettings s) => !s.Ui.FirstRunDone && s.Tunnels.Count == 0;
}
