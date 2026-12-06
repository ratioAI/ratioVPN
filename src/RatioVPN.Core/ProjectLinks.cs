namespace RatioVPN.Core;

/// <summary>Alle Adressen des Projekts an einer Stelle (App, Installer und Werkzeuge lesen sie von hier).</summary>
public static class ProjectLinks
{
    public const string Owner = "ratioAI";
    public const string Repo = "ratioVPN";
    public const string RepoUrl = "https://github.com/" + Owner + "/" + Repo;
    public const string ReleasesUrl = RepoUrl + "/releases";
    public const string IssuesUrl = RepoUrl + "/issues";
    public const string ApiReleases = "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases";
    /// <summary>Nur Dateien unterhalb dieser Adresse werden als Update geladen.</summary>
    public const string DownloadPrefix = RepoUrl + "/releases/download/";

    /// <summary>Platzhalter, solange die Spendenseite noch nicht eingetragen ist.</summary>
    public const string SupportPlaceholder = "[KOFI_URL]";

    /// <summary>
    /// Adresse der Spendenseite. Erscheint an genau drei Stellen: Einstellungen → Über, README-Abzeichen,
    /// letzte Seite des Installers. Vor dem ersten Release eintragen (siehe docs/RELEASE.md).
    /// </summary>
    public const string SupportUrl = SupportPlaceholder;

    public static bool SupportConfigured => IsSupportUrl(SupportUrl);

    public static bool IsSupportUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && u.Host.Equals("ko-fi.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.Length > 1;
}
