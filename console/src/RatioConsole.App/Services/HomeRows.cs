using System;
using System.Collections.Generic;
using System.Windows.Media;
using RatioConsole.App.Controls;

namespace RatioConsole.App.Services;

/// <summary>Eine Kachel auf dem Startbildschirm und was sie in der Hauptfläche zeigt.</summary>
public sealed class HomeTileModel
{
    /// <summary>Eindeutig über alle Reihen, damit der Fokus nach einem Neuaufbau an derselben Kachel bleibt.</summary>
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required Action Activate { get; init; }
    /// <summary>Zeile unter dem Titel in der Hauptfläche, z. B. „Steam · 42 h · gestern“.</summary>
    public string? Meta { get; init; }
    public string? ImagePath { get; init; }
    /// <summary>Symbol-Kachel (System, Suche) statt Cover.</summary>
    public string? Glyph { get; init; }
    /// <summary>Schriftzug auf Markenfarbe (Streaming).</summary>
    public Brush? BrandBrush { get; init; }
    public string? Badge { get; init; }
    public TileShape Shape { get; init; } = TileShape.Portrait;
    /// <summary>X öffnet dazu ein Kontextblatt; null = keine Optionen.</summary>
    public Action? ShowOptions { get; init; }
    /// <summary>Text am A-Hinweis.</summary>
    public string ActionText { get; init; } = "Öffnen";
}

public sealed record HomeRowModel(string Key, string Title, IReadOnlyList<HomeTileModel> Tiles);

/// <summary>Liefert Reihen für den Startbildschirm. Kleinere Order steht weiter oben.</summary>
public interface IHomeRowSource
{
    int Order { get; }

    IEnumerable<HomeRowModel> Build();

    /// <summary>Die Reihen sollten neu gebaut werden. Kann aus einem Hintergrund-Thread kommen.</summary>
    event Action? Changed;
}
