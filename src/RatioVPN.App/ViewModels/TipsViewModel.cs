using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RatioVPN.Core.Countries;

namespace RatioVPN.App;

/// <summary>Ein Land in einem Tipp: hervorgehoben, wenn es dafür eine Verbindung gibt.</summary>
public sealed class TipCountry : ObservableObject
{
    public string Code { get; }
    public string Label { get; }
    private bool _available;
    public bool Available { get => _available; set { if (Set(ref _available, value)) Raise(nameof(ToolTip)); } }
    public string ToolTip => Available
        ? $"Programm über {CountryNames.Name(Code)} schicken …"
        : $"Kein Server in {CountryNames.Name(Code)} – beim Anbieter eine WireGuard-Datei für {CountryNames.Name(Code)} erzeugen und unter „Verbindungen“ importieren.";
    public TipCountry(string code) { Code = code; Label = CountryNames.Label(code); }
}

public sealed record TipSource(string Url, string Host);

public sealed class TipItem
{
    public CountryTip Tip { get; }
    public string Title => Tip.Title;
    public string Why => Tip.Why;
    public string Caution => Tip.Caution ?? "";
    public string CheckedText => Tip.Checked == default ? "" : $"geprüft am {Tip.Checked:dd.MM.yyyy}";
    public IReadOnlyList<TipCountry> Countries { get; }
    public IReadOnlyList<TipSource> Sources { get; }

    public TipItem(CountryTip tip)
    {
        Tip = tip;
        Countries = tip.Countries.Select(c => new TipCountry(c)).ToList();
        Sources = tip.Sources
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .Select(u => new TipSource(u, new Uri(u).Host.Replace("www.", "")))
            .ToList();
    }
}

public sealed record TipSection(string Category, IReadOnlyList<TipItem> Tips);

/// <summary>Seite „Länder-Tipps“: wofür welches Land nützlich ist, mit Knopf zum Umstellen eines Programms.</summary>
public sealed class TipsViewModel : ObservableObject
{
    private readonly MainViewModel _vm;
    public ObservableCollection<TipSection> Sections { get; } = new();

    public TipsViewModel(MainViewModel vm)
    {
        _vm = vm;
        var tips = CountryTips.All.Select(t => new TipItem(t)).ToList();
        foreach (var cat in CountryTips.Categories)
        {
            var inCat = tips.Where(t => t.Tip.Category == cat).ToList();
            if (inCat.Count > 0) Sections.Add(new TipSection(cat, inCat));
        }
    }

    /// <summary>Länder mit eigener Verbindung hervorheben (gemerktes oder von Hand gesetztes Land genügt).</summary>
    public void Refresh()
    {
        var book = _vm.AutoPilot.Countries;
        var have = _vm.Controller.Tunnels.Select(t => book.EffectiveCountry(t.Id)).Where(c => c.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Sections.SelectMany(s => s.Tips).SelectMany(t => t.Countries))
            c.Available = have.Contains(c.Code);
    }

    /// <summary>Programme für die Auswahl „über Land schicken“: offene und solche mit Regel.</summary>
    public IReadOnlyList<ProgramItem> Programs => _vm.Programs.ToList();

    /// <summary>Programm über das Land schicken und zur Programmliste wechseln.</summary>
    public void Send(ProgramItem program, string country)
    {
        _vm.Controller.AssignProgramCountry(program.ExePath, program.Name, country);
        try { _vm.Countries.Step(); } catch (Exception ex) { App.Log("Länderwahl: " + ex); }
        _vm.RefreshOptions();
        _vm.RefreshPrograms();
        _vm.CurrentPage = Page.Programs;
    }

    /// <summary>Quelle im Standardbrowser öffnen (nur https).</summary>
    public static void Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { }
    }
}
