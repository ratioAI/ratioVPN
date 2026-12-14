using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using RatioConsole.App.Controls;
using RatioConsole.App.Services;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Library;

namespace RatioConsole.App.Pages.Settings;

/// <summary>Bibliothek: Quellen an/aus, neu scannen, Spiel hinzufügen, SteamGridDB-Schlüssel und Pfade.</summary>
public sealed class LibrarySection : SettingsSection
{
    /// <summary>SteamGridDB-Schlüssel sind 32 Hex-Zeichen; die Grenze lässt Luft und hält Unsinn aus secrets.json fern.</summary>
    private const int MaxKeyLength = 128;
    private const string ExecutableExtension = ".exe";
    private const string SteamGridDbInfo = "Für Cover, die kein Launcher mitbringt. Den Schlüssel gibt es kostenlos bei steamgriddb.com unter Einstellungen → API.";
    private const string RatioLauncherInfo = "Voller Pfad zur Programmdatei des Ratio Launchers.";
    private const string MediaFolderInfo = "Ordner mit Filmen und Musik für mpv oder den Jellyfin Media Player.";

    private bool _isScanning;
    private bool _hasPendingScan;
    private bool _shouldAnnounce;

    public LibrarySection(ConsoleContext context) : base(context)
    {
    }

    public override string Title => "Bibliothek";
    public override string Glyph => Icons.Library;

    public override IEnumerable<SettingRow> BuildRows()
    {
        var library = Context.Settings.Library;
        foreach (var source in Enum.GetValues<GameSource>())
        {
            yield return SettingRow.Toggle($"source:{source}", SourceLabel(source), () => library.IsEnabled(source), on => SetSource(source, on));
        }
        yield return SettingRow.Action("rescan", "Neu scannen", _isScanning ? "Läuft …" : null, "Scannen", () => _ = RescanAsync(announce: true));
        if (Context.ShowAddGame is { } showAddGame) yield return SettingRow.Action("add", "Spiel hinzufügen", null, "Öffnen", showAddGame);
        if (Context.PromptText is not { } prompt) yield break;
        yield return SteamGridDbRow(prompt);
        yield return PathRow("ratiolauncher", "Ratio Launcher", library.RatioLauncherPath, isExecutable: true,
            path => library.RatioLauncherPath = path, prompt).WithInfo(RatioLauncherInfo);
        yield return PathRow("media", "Medienordner", library.MediaFolder, isExecutable: false,
            path => library.MediaFolder = path, prompt).WithInfo(MediaFolderInfo);
    }

    private static string SourceLabel(GameSource source) => source switch
    {
        GameSource.Extra => "Weitere Programme",
        GameSource.Manual => "Eigene Einträge",
        _ => GameMeta.SourceName(source),
    };

    private SettingRow SteamGridDbRow(Action<TextPromptRequest> prompt)
    {
        string value = string.IsNullOrEmpty(Context.Secrets.SteamGridDbKey) ? "–" : "gesetzt";
        // Der gespeicherte Schlüssel wird nie vorbelegt, damit er nicht groß auf dem Beamer steht.
        var request = new TextPromptRequest("SteamGridDB-Schlüssel", "", IsPassword: true, SetSteamGridDbKey);
        return SettingRow.Action("steamgriddb", "SteamGridDB-Schlüssel", value, "Ändern", () => prompt(request)).WithInfo(SteamGridDbInfo);
    }

    private SettingRow PathRow(string key, string label, string? path, bool isExecutable, Action<string?> save, Action<TextPromptRequest> prompt)
    {
        var request = new TextPromptRequest(label, path ?? "", IsPassword: false, text => SetPath(text, isExecutable, save));
        return SettingRow.Action(key, label, ShortPath(path), "Ändern", () => prompt(request));
    }

    private static string ShortPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "–";
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private void SetSource(GameSource source, bool isOn)
    {
        var disabled = Context.Settings.Library.DisabledSources;
        disabled.Remove(source);
        if (!isOn) disabled.Add(source);
        Context.SaveSettings();
        _ = RescanAsync(announce: false);
    }

    private void SetSteamGridDbKey(string? text)
    {
        if (text is null) return;
        var key = text.Trim();
        if (key.Length == 0)
        {
            AskToClearSteamGridDbKey();
            return;
        }
        if (key.Length > MaxKeyLength || !key.All(char.IsAsciiLetterOrDigit))
        {
            ShowError("Schlüssel ungültig", Icons.Lock);
            return;
        }
        StoreSteamGridDbKey(key);
    }

    /// <summary>Das Feld ist nie vorbelegt; ein leeres „Fertig“ ist eher ein Versehen und löscht deshalb erst nach Rückfrage.</summary>
    private void AskToClearSteamGridDbKey()
    {
        if (string.IsNullOrEmpty(Context.Secrets.SteamGridDbKey)) return;
        var navigator = Context.Navigator;
        navigator.ShowSheet(new ConfirmSheet(Context, "SteamGridDB-Schlüssel löschen?",
            onYes: () =>
            {
                navigator.CloseSheet();
                StoreSteamGridDbKey(null);
            },
            onNo: navigator.CloseSheet));
    }

    private void StoreSteamGridDbKey(string? key)
    {
        Context.Secrets.SteamGridDbKey = key;
        Context.SaveSecrets();
        RaiseRowsChanged();
    }

    /// <summary>Leer löscht den Pfad. Anführungszeichen vom Kopieren aus dem Explorer fallen weg.</summary>
    private void SetPath(string? text, bool isExecutable, Action<string?> save)
    {
        if (text is null) return;
        var path = text.Trim().Trim('"');
        if (path.Length > 0 && !IsUsablePath(path, isExecutable))
        {
            ShowError("Pfad ungültig", Icons.Folder);
            return;
        }
        save(path.Length == 0 ? null : path);
        Context.SaveSettings();
        RaiseRowsChanged();
        _ = RescanAsync(announce: false);
    }

    private static bool IsUsablePath(string path, bool isExecutable) =>
        Path.IsPathFullyQualified(path)
        && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
        && (!isExecutable || path.EndsWith(ExecutableExtension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Kommt während eines Scans eine Änderung, läuft danach noch einer, damit er die neuen Einstellungen sieht.</summary>
    private async Task RescanAsync(bool announce)
    {
        _hasPendingScan = true;
        _shouldAnnounce |= announce;
        if (_isScanning) return;
        _isScanning = true;
        RaiseRowsChanged();
        try
        {
            while (_hasPendingScan)
            {
                _hasPendingScan = false;
                await Context.Library.RescanAsync();
            }
            if (_shouldAnnounce) Context.Navigator.ShowToast("Bibliothek aktualisiert", Icons.Library, ToastKind.Success);
        }
        catch (Exception ex)
        {
            // Jeder Scanner kann anders scheitern (Registry, Dateien, Netz für Cover); die Einstellungen sollen davon nur melden.
            Context.Log.Write($"Bibliothek nicht gescannt: {ex}");
            ShowError("Scan fehlgeschlagen", Icons.Library);
        }
        finally
        {
            _isScanning = false;
            _shouldAnnounce = false;
            _hasPendingScan = false;
            RaiseRowsChanged();
        }
    }
}
