using System;
using System.Windows.Media;
using RatioConsole.Core.Settings;

namespace RatioConsole.App.Controls;

/// <summary>Werte einer Auswahlzeile („◀ Wert ▶“): links/rechts ändern, A übernimmt bei Bedarf.</summary>
public interface ISettingChoice
{
    string ValueText { get; }

    /// <summary>Bild vor dem Wert, z. B. die Flagge eines Landes; null = keins.</summary>
    ImageSource? ValueImage { get; }

    /// <summary>Gewählt, aber noch nicht übernommen (A wendet an).</summary>
    bool IsPending { get; }

    bool CanStep(int direction);

    /// <returns>false am Ende der Liste.</returns>
    bool Step(int direction);

    /// <summary>Hinweis für A; null, wenn A hier nichts tut.</summary>
    string? ConfirmText { get; }

    bool Confirm();
}

/// <summary>
/// Auswahl über eine feste Liste. Normal gilt jeder Schritt sofort; mit <c>isDeferred</c> wird nur vorgemerkt und erst A
/// übernimmt, für Änderungen, die man nicht im Vorbeidrücken auslösen will (Bildschirmmodus).
/// </summary>
public sealed class SettingChoice<T> : ISettingChoice
{
    private const string ApplyText = "Anwenden";

    private readonly ChoiceList<T> _list;
    private readonly Func<T, string> _format;
    private readonly Action<T> _commit;
    private readonly bool _isDeferred;
    private int _committedIndex;

    public SettingChoice(ChoiceList<T> list, Func<T, string> format, Action<T> commit, bool isDeferred = false)
    {
        _list = list;
        _format = format;
        _commit = commit;
        _isDeferred = isDeferred;
        _committedIndex = list.Index;
    }

    public Func<T, ImageSource?>? Image { get; init; }

    public string ValueText => _format(_list.Current);
    public ImageSource? ValueImage => Image?.Invoke(_list.Current);
    public bool IsPending => _isDeferred && _list.Index != _committedIndex;
    public string? ConfirmText => IsPending ? ApplyText : null;

    public bool CanStep(int direction) => _list.CanMove(direction);

    public bool Step(int direction)
    {
        if (!_list.Move(direction)) return false;
        if (!_isDeferred) Commit();
        return true;
    }

    public bool Confirm()
    {
        if (!IsPending) return false;
        Commit();
        return true;
    }

    private void Commit()
    {
        _committedIndex = _list.Index;
        _commit(_list.Current);
    }
}
