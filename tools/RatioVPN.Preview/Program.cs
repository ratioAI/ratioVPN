using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RatioVPN.App;

namespace RatioVPN.Preview;

/// <summary>
/// Rendert das Hauptfenster mit Demo-Daten seitenweise als PNG.
/// Aufruf: RatioVPN.Preview.exe &lt;Ausgabeordner&gt; [--size=1180x760] [--lang=de|en] [--probleme] [Seite …]
/// Seiten: Cockpit, Programs, Automatik, Tunnels, Stats, Settings sowie About (Einstellungen → Über) und
/// Welcome (Ersteinrichtung).
/// --probleme: zusätzlich Regeln mit ungültigem und zu aufwendigem Muster und ein Start-Problem (Hinweisleiste).
/// Startet NIE die echte App (kein App.Run, kein Mutex, kein Treiber, keine echten Einstellungen).
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--sleep") { Thread.Sleep(120_000); return 0; }
        // Die Vorschau schreibt NIE in die echte %APPDATA%\RatioVPNehler.log.
        App.App.LogOverride = _ => { };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Console.Error.WriteLine(e.ExceptionObject);

        var outDir = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith("--")) ?? "preview");
        Directory.CreateDirectory(outDir);
        int width = 1180, height = 760;
        var size = args.FirstOrDefault(a => a.StartsWith("--size="));
        if (size != null)
        {
            var parts = size["--size=".Length..].Split('x');
            width = int.Parse(parts[0]);
            height = int.Parse(parts[1]);
        }
        bool problems = args.Contains("--probleme");
        var lang = args.FirstOrDefault(a => a.StartsWith("--lang="))?["--lang=".Length..] ?? RatioVPN.Core.L10n.L.German;
        RatioVPN.Core.L10n.L.Language = lang;
        var names = args.Skip(1).Where(a => !a.StartsWith("--")).ToList();
        if (names.Count == 0) names = Enum.GetNames<Page>().Concat(new[] { "About", "Welcome" }).ToList();

        // Eine Seite pro Prozess: ohne Application.Run lässt sich das Fenster nur einmal sauber laden und zeichnen.
        if (names.Count > 1)
        {
            foreach (var p in names)
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                psi.ArgumentList.Add(outDir);
                if (size != null) psi.ArgumentList.Add(size);
                if (problems) psi.ArgumentList.Add("--probleme");
                psi.ArgumentList.Add("--lang=" + lang);
                psi.ArgumentList.Add(p);
                using var child = System.Diagnostics.Process.Start(psi)!;
                child.WaitForExit(60_000);
            }
            return 0;
        }

        var app = new App.App();
        app.InitializeComponent(); // nur Ressourcen (Stile, Farben) – OnStartup läuft ohne Run() nicht

        using var demo = new DemoData();
        if (problems)
        {
            demo.Controller.Settings.AutoRules!.Add(new RatioVPN.Core.Settings.AutoRuleEntry
                { Name = "Discord", ExeNames = "discord.exe", TitlePattern = "Discord (Test", Mode = RatioVPN.Core.Settings.AutoRuleMode.Shared });
            demo.Controller.Settings.AutoRules!.Add(new RatioVPN.Core.Settings.AutoRuleEntry
                { Name = "Alle Fenster", TitlePattern = @"^(\w+\s?)*$", Mode = RatioVPN.Core.Settings.AutoRuleMode.Separate });
        }
        var vm = new MainViewModel(demo.Controller, demo.Options);
        demo.ConfirmCountries(vm.AutoPilot);
        if (problems) vm.StartupBanner = "Verbindung „wg-DE-999“ konnte nicht geladen werden: Schlüssel gehört zu einem anderen Windows-Konto.";
        demo.SendDemoQueries();
        vm.RunAutoPilot();
        vm.RefreshPrograms();
        vm.RefreshFast();

        // Je Seite ein frisches Fenster: ein unsichtbares Fenster liefert sonst beim zweiten Bild teils alte Zeichnungen.
        foreach (var name in names)
        {
            bool about = name.Equals("About", StringComparison.OrdinalIgnoreCase);
            bool welcome = name.Equals("Welcome", StringComparison.OrdinalIgnoreCase);
            var page = about || welcome ? Page.Settings : Enum.Parse<Page>(name, true);
            vm.CurrentPage = page;
            vm.ShowWelcome = welcome;
            demo.Decorate(vm);
            var win = new MainWindow(vm, useBackdrop: false)
            {
                Width = width,
                Height = height,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -30000,
                Top = -30000,
                ShowInTaskbar = false,
                ShowActivated = false,
            };
            win.Show();
            Pump();
            if (about)
            {
                // Abschnitt „Über“ steht am Ende der Einstellungen
                foreach (var sv in FindAll<System.Windows.Controls.ScrollViewer>(win).Where(v => v.IsVisible && v.ScrollableHeight > 0)) sv.ScrollToEnd();
                Pump();
            }
            var file = Path.Combine(outDir, $"{name.ToLowerInvariant()}-{width}x{height}{(lang == RatioVPN.Core.L10n.L.German ? "" : "-" + lang)}{(problems ? "-probleme" : "")}.png");
            Save(win, file);
            var h1 = Find<System.Windows.Controls.TextBlock>(win, t => t.FontSize == 24);
            Console.WriteLine($"{file}  [{h1?.Text}]");
            win.Hide(); // Schließen würde das (nie gestartete) Anwendungsobjekt beenden
        }
        vm.Stop();
        return 0;
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject =>
        FindAll<T>(root).FirstOrDefault(match);

    private static System.Collections.Generic.IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in FindAll<T>(c)) yield return d;
        }
    }

    /// <summary>Lässt Layout, Bindungen und Rendern laufen (ohne Application.Run).</summary>
    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Save(Window win, string path)
    {
        win.UpdateLayout();
        var root = (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
        root.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
