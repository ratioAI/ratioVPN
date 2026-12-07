using System.Linq;
using System.Windows.Input;
using RatioVPN.Core.Countries;
using RatioVPN.Core.L10n;

namespace RatioVPN.App;

/// <summary>Vorschlagskarte „Passt gerade zu dir“ (Cockpit und Länder-Tipps).</summary>
public sealed class SuggestionItem
{
    private const int MaxWhy = 160;

    public Suggestion Model { get; }
    public string Title => Model.Title;
    public string Visits { get; }
    public string Why { get; }
    public string ApplyLabel { get; }
    public ICommand ApplyCommand { get; }
    public ICommand LaterCommand { get; }
    public ICommand NeverCommand { get; }

    public SuggestionItem(Suggestion model, TipSuggester suggester)
    {
        Model = model;
        Visits = L.T("suggest.visits", model.ProgramName, model.Domain);
        var why = CountryTips.All.FirstOrDefault(t => t.Id == model.TipId)?.LocalWhy ?? "";
        Why = why.Length <= MaxWhy ? why : why[..MaxWhy].TrimEnd() + "…";
        ApplyLabel = TipSuggester.ActionLabel(model);
        ApplyCommand = new RelayCommand(_ => suggester.Apply(model));
        LaterCommand = new RelayCommand(_ => suggester.Later(model.TipId));
        NeverCommand = new RelayCommand(_ => suggester.Dismiss(model.TipId));
    }
}
