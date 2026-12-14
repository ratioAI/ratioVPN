using System.Windows.Controls;

namespace RatioConsole.App.Shell;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>Seitenwechsel, Blätter und kurze Meldungen.</summary>
public interface INavigator
{
    ConsolePage? CurrentPage { get; }
    ConsoleSheet? CurrentSheet { get; }

    void Navigate(ConsolePage page);

    /// <summary>Zur vorigen Seite; false auf dem Startbildschirm.</summary>
    bool Back();

    /// <summary>Zurück zum Startbildschirm, alle Seiten dazwischen werden verworfen.</summary>
    void GoHome();

    void ShowSheet(ConsoleSheet sheet);
    void CloseSheet();

    void ShowToast(string text, string? glyph = null, ToastKind kind = ToastKind.Info);

    /// <summary>Umgebungslicht: Bild der gewählten Kachel oder, ohne Bild, die Farben ihres erzeugten Covers.</summary>
    void SetAmbient(string? imagePath, string? seed);

    /// <summary>Fläche außerhalb der skalierten Bühne für HWND-Inhalte wie WebView2.</summary>
    Grid NativeLayer { get; }

    /// <summary>Faktor von Entwurfspixeln (1920×1080) zu Fensterpixeln.</summary>
    double StageScale { get; }

    /// <summary>Hinweise neu anzeigen (nach Wechsel der Tastenbelegung oder des Controllers).</summary>
    void RefreshHints();
}
