using System.Security.Cryptography;
using System.Text.RegularExpressions;
using RatioVPN.Core;
using RatioVPN.Core.Update;

// Werkzeug für Releases von Ratio VPN. Aufruf: dotnet run --project tools/RatioVPN.ReleaseTool -- <Befehl>
//   keygen [--force]                 Schlüsselpaar erzeugen: öffentlicher Teil nach UpdateKey.cs, privater in eine Datei
//   set-support <https://ko-fi.com/…> Spendenlink in ProjectLinks.cs und README eintragen
//   check                            Sind Update-Schlüssel und Spendenlink eingetragen? (Release-Workflow)
//   print support|key                Eingetragenen Spendenlink bzw. öffentlichen Schlüssel ausgeben
//   manifest <Installer.exe> --version V [--changelog CHANGELOG.md] [--notes-de T] [--notes-en T] [--min V]
//                                    latest.json + latest.json.sig neben den Installer schreiben
//                                    (privater Schlüssel aus der Umgebungsvariable UPDATE_SIGNING_KEY)
//   verify <Ordner>                  latest.json, Signatur und Installer-Hash in einem Ordner prüfen
//   sign <Datei>                     <Datei>.sig schreiben, etwa für console-latest.json von Ratio Console
//                                    (privater Schlüssel aus UPDATE_SIGNING_KEY, gegengeprüft mit UpdateKey.cs)

const string KeyEnv = "UPDATE_SIGNING_KEY";
const string PrivateKeyFile = "update-signing-key.private.txt";
const string BadgeMarker = "<!-- SUPPORT-BADGE -->";

try
{
    return args.FirstOrDefault() switch
    {
        "keygen" => KeyGen(args.Contains("--force")),
        "set-support" => SetSupport(args.ElementAtOrDefault(1) ?? ""),
        "check" => CheckAll(),
        "print" => Print(args.ElementAtOrDefault(1) ?? ""),
        "manifest" => Manifest(args),
        "verify" => Verify(args.ElementAtOrDefault(1) ?? "."),
        "sign" => Sign(args.ElementAtOrDefault(1) ?? throw new ArgumentException("Pfad zur Datei fehlt.")),
        _ => Usage(),
    };
}
catch (Exception ex) when (ex is FormatException or CryptographicException or InvalidOperationException or IOException or ArgumentException)
{
    Console.Error.WriteLine("FEHLER: " + ex.Message);
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("Befehle: keygen [--force] | set-support <url> | check | print support|key | manifest <Installer.exe> --version V [--notes-de T] [--notes-en T] [--min V] | verify <Ordner> | sign <Datei>");
    return 2;
}

static string RepoRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "RatioVPN.sln"))) return d.FullName;
    throw new InvalidOperationException("RatioVPN.sln nicht gefunden – bitte im Ordner des Repos aufrufen.");
}

static string? Option(string[] args, string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

int KeyGen(bool force)
{
    var root = RepoRoot();
    var keyFile = Path.Combine(root, "src", "RatioVPN.Core", "Update", "UpdateKey.cs");
    var source = File.ReadAllText(keyFile);
    var rx = new Regex("public const string PublicKey = \"([^\"]*)\";");
    var m = rx.Match(source);
    if (!m.Success) throw new InvalidOperationException("UpdateKey.cs hat nicht die erwartete Form.");
    if (m.Groups[1].Value.Length > 0 && !force)
    {
        Console.Error.WriteLine("Es ist bereits ein öffentlicher Schlüssel eingetragen. Ein neuer Schlüssel bedeutet: bereits");
        Console.Error.WriteLine("installierte Apps nehmen künftige Updates nicht mehr an. Nur mit --force überschreiben.");
        return 1;
    }
    var privatePath = Path.Combine(root, PrivateKeyFile);
    if (File.Exists(privatePath) && !force)
    {
        Console.Error.WriteLine($"{PrivateKeyFile} existiert bereits. Erst sichern und löschen, oder --force.");
        return 1;
    }
    var (priv, pub) = UpdateSigner.GenerateKeyPair();
    File.WriteAllText(keyFile, rx.Replace(source, $"public const string PublicKey = \"{pub}\";"));
    File.WriteAllText(privatePath, priv + Environment.NewLine);
    Console.WriteLine("Öffentlicher Schlüssel eingetragen in src/RatioVPN.Core/Update/UpdateKey.cs – diese Änderung committen.");
    Console.WriteLine($"Privater Schlüssel liegt in {PrivateKeyFile} (steht in .gitignore, wird nie committet).");
    Console.WriteLine($"  1. Inhalt als GitHub-Secret {KeyEnv} anlegen (Settings → Secrets and variables → Actions).");
    Console.WriteLine("  2. Zusätzlich offline sichern (z. B. Passwort-Manager). Geht er verloren, kann niemand mehr Updates signieren.");
    Console.WriteLine("  3. Die Datei danach vom PC löschen.");
    return 0;
}

int SetSupport(string url)
{
    if (!ProjectLinks.IsSupportUrl(url)) throw new FormatException("Erwartet wird eine Adresse wie https://ko-fi.com/deinname");
    var root = RepoRoot();
    var links = Path.Combine(root, "src", "RatioVPN.Core", "ProjectLinks.cs");
    var source = File.ReadAllText(links);
    var rx = new Regex("public const string SupportUrl = [^;]+;");
    if (!rx.IsMatch(source)) throw new InvalidOperationException("ProjectLinks.cs hat nicht die erwartete Form.");
    File.WriteAllText(links, rx.Replace(source, $"public const string SupportUrl = \"{url}\";"));

    var readmePath = Path.Combine(root, "README.md");
    var readme = File.ReadAllText(readmePath);
    var badge = $"[![Ko-fi](https://img.shields.io/badge/Ko--fi-unterst%C3%BCtzen-FF5E5B?logo=kofi&logoColor=white)]({url})";
    var existing = new Regex(@"\[!\[Ko-fi\]\([^)]*\)\]\(https://ko-fi\.com/[^)]*\)");
    if (readme.Contains(BadgeMarker)) readme = readme.Replace(BadgeMarker, badge);
    else if (existing.IsMatch(readme)) readme = existing.Replace(readme, badge);
    else throw new InvalidOperationException("README.md enthält weder den Platzhalter noch ein Ko-fi-Abzeichen.");
    File.WriteAllText(readmePath, readme);
    Console.WriteLine("Spendenlink eingetragen in ProjectLinks.cs und README.md – diese Änderung committen.");
    return 0;
}

int CheckAll()
{
    int problems = 0;
    if (string.IsNullOrWhiteSpace(UpdateKey.PublicKey))
    {
        problems++;
        Console.Error.WriteLine("FEHLT: öffentlicher Update-Schlüssel. Einmalig „dotnet run --project tools/RatioVPN.ReleaseTool -- keygen“ ausführen und committen.");
    }
    // Der Spendenlink ist freiwillig: ohne ihn fehlen der Knopf unter „Über“, das README-Abzeichen und das Installer-Kästchen.
    if (!ProjectLinks.SupportConfigured)
        Console.WriteLine("HINWEIS: Kein Spendenlink eingetragen – das Release erscheint ohne. Nachtragen mit „dotnet run --project tools/RatioVPN.ReleaseTool -- set-support https://ko-fi.com/…“.");
    var key = Environment.GetEnvironmentVariable(KeyEnv);
    if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(UpdateKey.PublicKey) && UpdateSigner.PublicKeyOf(key) != UpdateKey.PublicKey)
    {
        problems++;
        Console.Error.WriteLine($"FALSCH: Das Secret {KeyEnv} passt nicht zum öffentlichen Schlüssel in UpdateKey.cs.");
    }
    Console.WriteLine(problems == 0 ? "Alles eingetragen." : $"{problems} Punkt(e) offen – siehe docs/RELEASE.md.");
    return problems == 0 ? 0 : 1;
}

int Print(string what)
{
    switch (what)
    {
        case "support": Console.WriteLine(ProjectLinks.SupportConfigured ? ProjectLinks.SupportUrl : ""); return 0;
        case "key": Console.WriteLine(UpdateKey.PublicKey); return 0;
        default: return Usage();
    }
}

int Manifest(string[] args)
{
    var installer = args.ElementAtOrDefault(1) ?? throw new ArgumentException("Pfad zum Installer fehlt.");
    var version = SemVer.Parse(Option(args, "--version") ?? throw new ArgumentException("--version fehlt."));
    var min = Option(args, "--min") is { Length: > 0 } minText ? SemVer.Parse(minText) : default;
    var key = Environment.GetEnvironmentVariable(KeyEnv);
    if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException($"Die Umgebungsvariable {KeyEnv} (privater Schlüssel) ist nicht gesetzt.");
    string notesDe = Option(args, "--notes-de") ?? "", notesEn = Option(args, "--notes-en") ?? "";
    if (Option(args, "--changelog") is { } changelog)
    {
        var notes = ChangelogNotes.Extract(File.ReadAllText(changelog), version);
        if (notesDe.Length == 0) notesDe = notes.De;
        if (notesEn.Length == 0) notesEn = notes.En;
    }
    var manifest = ReleaseBuilder.Write(installer, version, notesDe, notesEn, min, key, UpdateKey.PublicKey);
    Console.WriteLine($"latest.json und latest.json.sig geschrieben: Version {manifest.Version}, {manifest.Installer}, SHA-256 {manifest.Sha256}");
    return 0;
}

int Sign(string path)
{
    var key = Environment.GetEnvironmentVariable(KeyEnv);
    if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException($"Die Umgebungsvariable {KeyEnv} (privater Schlüssel) ist nicht gesetzt.");
    var bytes = File.ReadAllBytes(path);
    var signature = UpdateSigner.Sign(bytes, key);
    // Eine Signatur, die keine installierte App annimmt, soll gar nicht erst entstehen.
    if (!UpdateSigner.Verify(bytes, signature, UpdateKey.PublicKey)) throw new CryptographicException("Der private Schlüssel passt nicht zum öffentlichen Schlüssel in UpdateKey.cs.");
    File.WriteAllText(path + ".sig", signature + "\n");
    Console.WriteLine($"{Path.GetFileName(path)}.sig geschrieben");
    return 0;
}

int Verify(string directory)
{
    var bytes = File.ReadAllBytes(Path.Combine(directory, UpdateManifest.FileName));
    var signature = File.ReadAllText(Path.Combine(directory, UpdateManifest.SignatureFileName));
    if (!UpdateSigner.Verify(bytes, signature, UpdateKey.PublicKey)) throw new CryptographicException("Signatur von latest.json ist ungültig (oder kein öffentlicher Schlüssel eingetragen).");
    var manifest = UpdateManifest.Parse(bytes);
    using var fs = File.OpenRead(Path.Combine(directory, manifest.Installer));
    var hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    if (hash != manifest.Sha256) throw new CryptographicException("Der Installer passt nicht zum SHA-256 in latest.json.");
    Console.WriteLine($"In Ordnung: Version {manifest.Version}, {manifest.Installer}");
    return 0;
}
