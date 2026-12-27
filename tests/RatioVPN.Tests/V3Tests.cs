using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RatioVPN.Core;
using RatioVPN.Core.Diagnostics;
using RatioVPN.Core.L10n;
using RatioVPN.Core.Settings;
using RatioVPN.Core.Update;

delegate void Checker(string name, bool ok, string? detail = null);

/// <summary>Tests für Ratio VPN 3.0 (Updates, Sprache, Diagnose, Einstellungen, Projektregeln).</summary>
static class V3Tests
{
    const string Prefix = "https://github.com/ratioAI/ratioVPN/releases/download/";
    const string Api = "https://api.github.com/repos/ratioAI/ratioVPN/releases";

    public static void Run(Checker check)
    {
        void Check(string name, bool ok, string? detail = null) => check(name, ok, detail);
        var tmp = Path.Combine(Path.GetTempPath(), "ratiovpn-v3-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            Versions(Check);
            Manifest(Check);
            Signatures(Check);
            UpdateChecks(Check).GetAwaiter().GetResult();
            Downloads(Check, tmp).GetAwaiter().GetResult();
            Release(Check, tmp);
            Language(Check);
            Diagnostics(Check, tmp);
            Settings(Check, tmp);
            ProjectRules(Check);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    // ------------------------------------------------------------ Versionen
    static void Versions(Checker Check)
    {
        Console.WriteLine("3.0 – Versionsnummern:");
        string[] order = { "2.0.0", "3.0.0-alpha", "3.0.0-beta.1", "3.0.0-beta.2", "3.0.0-beta.10", "3.0.0-rc.1", "3.0.0", "3.0.1", "3.1.0", "10.0.0" };
        bool sorted = true;
        for (int i = 0; i < order.Length; i++)
            for (int j = 0; j < order.Length; j++)
                if (Math.Sign(SemVer.Parse(order[i]).CompareTo(SemVer.Parse(order[j]))) != Math.Sign(i.CompareTo(j))) sorted = false;
        Check("Reihenfolge inkl. Vorabversionen (beta.2 < beta.10 < fertig)", sorted);
        Check("v-Präfix und Build-Anhang werden ignoriert", SemVer.Parse("v3.0.0-beta.1+abc123") == SemVer.Parse("3.0.0-beta.1"));
        string[] bad = { "", "3", "3.0", "3.0.0.0", "3.0.x", "3.0.0-", "3.0.0-be ta", "-1.0.0", "3..0", "a.b.c", "3.0.0-beta..1" };
        Check("Ungültige Versionen werden abgelehnt", bad.All(b => !SemVer.TryParse(b, out _)), string.Join(",", bad.Where(b => SemVer.TryParse(b, out _))));
        Check("Textform bleibt erhalten", SemVer.Parse("3.0.0-beta.2").ToString() == "3.0.0-beta.2" && SemVer.Parse("v3.1.4").ToString() == "3.1.4");
        Check("Version der Core-Assembly ist 3.x", SemVer.Of(typeof(SemVer).Assembly).Major == 3, SemVer.Of(typeof(SemVer).Assembly).ToString());
    }

    // ------------------------------------------------------------ latest.json
    static void Manifest(Checker Check)
    {
        Console.WriteLine("3.0 – latest.json:");
        var m = new UpdateManifest(SemVer.Parse("3.0.1"), "RatioVPN-Setup-3.0.1.exe", new string('a', 64), "Fehler behoben: „Umlaute“", "Bug fixes", SemVer.Parse("3.0.0"));
        var back = UpdateManifest.Parse(m.ToUtf8());
        Check("Schreiben und Lesen ergibt dasselbe", back == m, back.ToString());
        Check("Hinweise je Sprache", m.Notes("de").StartsWith("Fehler") && m.Notes("en") == "Bug fixes" && m.Notes("fr") == "Bug fixes");
        bool Throws(string json) { try { UpdateManifest.Parse(Encoding.UTF8.GetBytes(json)); return false; } catch (FormatException) { return true; } }
        string J(string version = "3.0.1", string installer = "Setup.exe", string? sha = null, string min = "") =>
            JsonSerializer.Serialize(new Dictionary<string, string> { ["version"] = version, ["installer"] = installer, ["sha256"] = sha ?? new string('b', 64), ["minVersion"] = min });
        Check("Gültiges Minimum wird gelesen", !Throws(J()));
        Check("Installer mit Pfad wird abgelehnt", Throws(J(installer: "..\\..\\evil.exe")) && Throws(J(installer: "a/b.exe")) && Throws(J(installer: "C:evil.exe")));
        Check("Installer ohne .exe wird abgelehnt", Throws(J(installer: "setup.bat")) && Throws(J(installer: "setup")));
        Check("Falscher Hash-Aufbau wird abgelehnt", Throws(J(sha: "abc")) && Throws(J(sha: new string('z', 64))));
        Check("Ungültige Version / minVersion wird abgelehnt", Throws(J(version: "neu")) && Throws(J(min: "x")));
        Check("Kein JSON / kein Objekt / Feld fehlt wird abgelehnt", Throws("nix") && Throws("[1]") && Throws("{\"version\":\"3.0.1\"}"));
        Check("Hash wird klein geschrieben verglichen", UpdateManifest.Parse(Encoding.UTF8.GetBytes(J(sha: new string('A', 64)))).Sha256 == new string('a', 64));
    }

    // ------------------------------------------------------------ Signatur
    static void Signatures(Checker Check)
    {
        Console.WriteLine("3.0 – Signatur von latest.json (ECDSA P-256):");
        var (priv, pub) = UpdateSigner.GenerateKeyPair();
        var (_, otherPub) = UpdateSigner.GenerateKeyPair();
        var data = Encoding.UTF8.GetBytes("{\"version\":\"3.0.1\"}\n");
        var sig = UpdateSigner.Sign(data, priv);
        Check("Gültige Signatur wird angenommen", UpdateSigner.Verify(data, sig, pub));
        Check("Signatur mit Zeilenumbruch am Ende (Datei) wird angenommen", UpdateSigner.Verify(data, sig + "\r\n", pub));
        var changed = (byte[])data.Clone(); changed[12] ^= 1;
        Check("Ein geändertes Byte wird abgelehnt", !UpdateSigner.Verify(changed, sig, pub));
        Check("Falscher Schlüssel wird abgelehnt", !UpdateSigner.Verify(data, sig, otherPub));
        Check("Kaputte/leere Signatur oder Schlüssel: false statt Ausnahme",
            !UpdateSigner.Verify(data, "kein base64 !!", pub) && !UpdateSigner.Verify(data, "", pub) && !UpdateSigner.Verify(data, null, pub)
            && !UpdateSigner.Verify(data, sig, "") && !UpdateSigner.Verify(data, sig, "AAAA") && !UpdateSigner.Verify(data, Convert.ToBase64String(new byte[10]), pub));
        Check("Öffentlicher Schlüssel lässt sich aus dem privaten ableiten", UpdateSigner.PublicKeyOf(priv) == pub);
        using var rsa = RSA.Create(2048);
        Check("Fremder Schlüsseltyp (RSA) wird abgelehnt", !UpdateSigner.Verify(data, sig, Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())));
    }

    // ------------------------------------------------------------ Update-Prüfung
    sealed class FakeTransport : IUpdateTransport
    {
        public readonly Dictionary<string, (int Status, byte[] Body)> Pages = new();
        public readonly List<string> Requests = new();
        public Exception? Fail;
        public Task<TransportResponse> GetAsync(string url, int maxBytes, CancellationToken ct)
        {
            Requests.Add(url);
            if (Fail != null) throw Fail;
            if (!Pages.TryGetValue(url, out var p)) return Task.FromResult(new TransportResponse(404, Array.Empty<byte>()));
            if (p.Body.Length > maxBytes) throw new IOException("zu groß");
            return Task.FromResult(new TransportResponse(p.Status, p.Body));
        }
        public Task<int> DownloadAsync(string url, string targetPath, long maxBytes, IProgress<double>? progress, CancellationToken ct)
        {
            Requests.Add(url);
            if (Fail != null) throw Fail;
            if (!Pages.TryGetValue(url, out var p)) return Task.FromResult(404);
            if (p.Status == 200) File.WriteAllBytes(targetPath, p.Body);
            return Task.FromResult(p.Status);
        }
    }

    sealed record Rel(string Tag, bool Pre = false, bool Draft = false, string? Min = null, string? ManifestVersion = null,
        bool Tamper = false, bool NoSig = false, string? AssetBase = null, string? InstallerName = null);

    static (FakeTransport Http, string Pub, byte[] Installer) World(string priv, string pub, params Rel[] releases)
    {
        var http = new FakeTransport();
        var installer = Encoding.ASCII.GetBytes("MZ-Installer-" + string.Join("|", releases.Select(r => r.Tag)));
        var list = new List<object>();
        foreach (var r in releases)
        {
            var baseUrl = (r.AssetBase ?? Prefix) + r.Tag + "/";
            var version = SemVer.Parse(r.ManifestVersion ?? r.Tag);
            var name = r.InstallerName ?? $"RatioVPN-Setup-{version}.exe";
            var manifest = new UpdateManifest(version, name, Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant(),
                "Neu", "New", r.Min == null ? default : SemVer.Parse(r.Min)).ToUtf8();
            var sig = UpdateSigner.Sign(manifest, priv);
            if (r.Tamper) manifest = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace("\"Neu\"", "\"Böse\""));
            http.Pages[baseUrl + "latest.json"] = (200, manifest);
            http.Pages[baseUrl + name] = (200, installer);
            var assets = new List<object>
            {
                new { name = "latest.json", browser_download_url = baseUrl + "latest.json" },
                new { name, browser_download_url = baseUrl + name },
            };
            if (!r.NoSig)
            {
                http.Pages[baseUrl + "latest.json.sig"] = (200, Encoding.ASCII.GetBytes(sig + "\n"));
                assets.Add(new { name = "latest.json.sig", browser_download_url = baseUrl + "latest.json.sig" });
            }
            list.Add(new { tag_name = "v" + r.Tag, draft = r.Draft, prerelease = r.Pre, html_url = "https://github.com/ratioAI/ratioVPN/releases/tag/v" + r.Tag, assets });
        }
        http.Pages[Api + "?per_page=20"] = (200, JsonSerializer.SerializeToUtf8Bytes(list));
        var stable = releases.Where(r => !r.Pre && !r.Draft).Select((r, i) => (r, i)).FirstOrDefault();
        if (stable.r != null) http.Pages[Api + "/latest"] = (200, JsonSerializer.SerializeToUtf8Bytes(list[Array.IndexOf(releases, stable.r)]));
        return (http, pub, installer);
    }

    static async Task UpdateChecks(Checker Check)
    {
        Console.WriteLine("3.0 – Update-Prüfung über GitHub Releases:");
        var (priv, pub) = UpdateSigner.GenerateKeyPair();
        async Task<(UpdateCheck R, FakeTransport Http)> Run(string current, bool beta, params Rel[] rels)
        {
            var w = World(priv, pub, rels);
            return (await new UpdateService(w.Http, SemVer.Parse(current), pub).CheckAsync(beta), w.Http);
        }

        var r = await Run("3.0.0", false, new Rel("3.0.1"));
        Check("Neuere Version wird angeboten", r.R.Status == UpdateStatus.Available && r.R.Offer!.Manifest.Version == SemVer.Parse("3.0.1")
            && r.R.Offer.InstallerUrl == Prefix + "3.0.1/RatioVPN-Setup-3.0.1.exe", r.R.ToString());
        Check("Die Prüfung lädt den Installer nicht", r.Http.Requests.All(u => !u.EndsWith(".exe")), string.Join(" ", r.Http.Requests));

        r = await Run("3.0.1", false, new Rel("3.0.1"));
        Check("Gleiche Version: aktuell, latest.json wird gar nicht erst geladen", r.R.Status == UpdateStatus.UpToDate && r.Http.Requests.Count == 1);
        r = await Run("3.1.0", false, new Rel("3.0.1"));
        Check("Ältere Version im Release: kein Angebot (kein Zurückstufen)", r.R.Status == UpdateStatus.UpToDate);

        r = await Run("3.0.0", false, new Rel("3.2.0", Min: "3.1.0"));
        Check("Unter minVersion: nur Hinweis zum manuellen Laden", r.R.Status == UpdateStatus.NeedsManual && r.R.Offer!.PageUrl.EndsWith("/tag/v3.2.0"), r.R.ToString());
        r = await Run("3.1.0", false, new Rel("3.2.0", Min: "3.1.0"));
        Check("Genau minVersion: Update möglich", r.R.Status == UpdateStatus.Available);

        r = await Run("3.0.0", false, new Rel("3.1.0-beta.1", Pre: true), new Rel("3.0.0"));
        Check("Beta aus: Vorabversion wird nicht angeboten", r.R.Status == UpdateStatus.UpToDate && r.Http.Requests[0] == Api + "/latest", r.R.ToString());
        r = await Run("3.0.0", true, new Rel("3.1.0-beta.1", Pre: true), new Rel("3.0.0"));
        Check("Beta an: Vorabversion wird angeboten", r.R.Status == UpdateStatus.Available && r.R.Offer!.Manifest.Version.ToString() == "3.1.0-beta.1", r.R.ToString());
        r = await Run("3.0.0-beta.1", true, new Rel("3.0.0-beta.1", Pre: true), new Rel("3.0.0-beta.2", Pre: true));
        Check("Beta an: beta.1 → beta.2 (höchste Version gewinnt, nicht die Reihenfolge)", r.R.Status == UpdateStatus.Available && r.R.Offer!.Manifest.Version.ToString() == "3.0.0-beta.2");
        r = await Run("3.0.0-beta.2", true, new Rel("3.0.0"), new Rel("3.0.0-beta.2", Pre: true));
        Check("Beta an: fertige Version löst die Beta ab", r.R.Status == UpdateStatus.Available && r.R.Offer!.Manifest.Version.ToString() == "3.0.0");
        r = await Run("3.0.0", true, new Rel("3.5.0", Draft: true), new Rel("3.0.0"));
        Check("Entwürfe werden übergangen", r.R.Status == UpdateStatus.UpToDate);

        r = await Run("3.0.0", false, new Rel("3.0.1", Tamper: true));
        Check("Manipuliertes latest.json wird abgelehnt", r.R is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.BadSignature } && r.R.Offer == null, r.R.ToString());
        var (otherPriv, _) = UpdateSigner.GenerateKeyPair();
        var w2 = World(otherPriv, pub, new Rel("3.0.1"));
        var c2 = await new UpdateService(w2.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
        Check("Mit fremdem Schlüssel signiert wird abgelehnt", c2 is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.BadSignature });
        r = await Run("3.0.0", false, new Rel("3.0.1", NoSig: true));
        Check("Fehlende Signaturdatei wird abgelehnt", r.R is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.MissingFiles });
        r = await Run("3.0.0", false, new Rel("3.0.5", ManifestVersion: "3.0.1"));
        Check("Altes signiertes latest.json unter neuem Tag wird abgelehnt", r.R is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.VersionMismatch }, r.R.ToString());
        r = await Run("3.0.0", false, new Rel("3.0.1", AssetBase: "https://evil.example/ratioAI/ratioVPN/releases/download/"));
        Check("Download-Adresse außerhalb des Repos wird abgelehnt", r.R is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.ForeignUrl }
            && r.Http.Requests.Count == 1, r.R + " " + string.Join(" ", r.Http.Requests));
        r = await Run("3.0.0", false, new Rel("3.0.1", AssetBase: "https://github.com/ratioAI/ratioVPN/releases/download/../../../evil/x/releases/download/"));
        Check("Adresse mit „..“ wird abgelehnt", r.R is { Status: UpdateStatus.Rejected, Problem: UpdateProblem.ForeignUrl });

        var w = World(priv, pub, new Rel("3.0.1"));
        w.Http.Fail = new HttpRequestException("kein Netz");
        var c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
        Check("Offline: still nicht verfügbar, keine Ausnahme", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.Offline });
        w.Http.Fail = new TaskCanceledException("Zeitüberschreitung");
        c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
        Check("Zeitüberschreitung: still nicht verfügbar", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.Offline });
        foreach (int code in new[] { 403, 429 })
        {
            w = World(priv, pub, new Rel("3.0.1"));
            w.Http.Pages[Api + "/latest"] = (code, Array.Empty<byte>());
            c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
            Check($"GitHub-Ratenlimit ({code}): still nicht verfügbar", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.RateLimited });
        }
        w = World(priv, pub);
        c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
        Check("Noch kein Release (404): still nicht verfügbar", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.NoRelease });
        w.Http.Pages[Api + "/latest"] = (200, Encoding.UTF8.GetBytes("<html>Wartung</html>"));
        c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub).CheckAsync(false);
        Check("Unlesbare Antwort: still nicht verfügbar", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.BadResponse });
        w = World(priv, pub, new Rel("3.0.1"));
        c = await new UpdateService(w.Http, SemVer.Parse("3.0.0"), "").CheckAsync(false);
        Check("Ohne eingebauten Schlüssel: nicht eingerichtet, keine Anfrage ins Netz", c is { Status: UpdateStatus.Unavailable, Problem: UpdateProblem.NotConfigured } && w.Http.Requests.Count == 0);
        Check("Auslieferungszustand: solange kein Schlüssel eingetragen ist, ist die Prüfung aus",
            UpdateKey.PublicKey.Length > 0 || !new UpdateService(w.Http, SemVer.Parse("3.0.0")).Configured);
        Check("Adressen zeigen auf das eigene Repo", ProjectLinks.ApiReleases == Api && ProjectLinks.DownloadPrefix == Prefix);
    }

    // ------------------------------------------------------------ Download
    static async Task Downloads(Checker Check, string tmp)
    {
        Console.WriteLine("3.0 – Installer laden und prüfen:");
        var (priv, pub) = UpdateSigner.GenerateKeyPair();
        var w = World(priv, pub, new Rel("3.0.1"));
        var svc = new UpdateService(w.Http, SemVer.Parse("3.0.0"), pub);
        var offer = (await svc.CheckAsync(false)).Offer!;
        var dir = Path.Combine(tmp, "dl");
        var unsigned = SignerInfo.Unsigned;

        var d = await svc.DownloadAsync(offer, dir, _ => unsigned, unsigned);
        Check("Richtiger Hash: Installer liegt bereit", d.Ok && File.ReadAllBytes(d.InstallerPath!).SequenceEqual(w.Installer)
            && Path.GetDirectoryName(d.InstallerPath) == dir, d.ToString());
        Check("Keine .part-Datei bleibt liegen", Directory.GetFiles(dir, "*.part").Length == 0);

        w.Http.Pages[offer.InstallerUrl] = (200, Encoding.ASCII.GetBytes("MZ-geändert"));
        File.Delete(d.InstallerPath!);
        d = await svc.DownloadAsync(offer, dir, _ => unsigned, unsigned);
        Check("Geänderter Installer wird abgelehnt und gelöscht", d is { Ok: false, Problem: UpdateProblem.BadHash } && Directory.GetFiles(dir).Length == 0, d.ToString());

        w.Http.Pages[offer.InstallerUrl] = (200, w.Installer);
        var ours = new SignerInfo(true, true, "CN=SignPath Foundation, O=SignPath Foundation");
        d = await svc.DownloadAsync(offer, dir, _ => unsigned, ours);
        Check("Laufende exe signiert, Installer unsigniert: abgelehnt und gelöscht", d is { Ok: false, Problem: UpdateProblem.BadInstallerSignature } && Directory.GetFiles(dir).Length == 0);
        d = await svc.DownloadAsync(offer, dir, _ => new SignerInfo(true, true, "CN=Jemand Anderes"), ours);
        Check("Anderer Herausgeber: abgelehnt", d is { Ok: false, Problem: UpdateProblem.BadInstallerSignature });
        d = await svc.DownloadAsync(offer, dir, _ => ours with { Valid = false }, ours);
        Check("Ungültige Signatur des Installers: abgelehnt", d is { Ok: false, Problem: UpdateProblem.BadInstallerSignature });
        d = await svc.DownloadAsync(offer, dir, _ => throw new InvalidOperationException("Prüfung kaputt"), ours);
        Check("Fehler in der Signaturprüfung zählt als unsigniert", d is { Ok: false, Problem: UpdateProblem.BadInstallerSignature });
        d = await svc.DownloadAsync(offer, dir, _ => ours, ours);
        Check("Gleicher Herausgeber, gültig: angenommen", d.Ok);

        w.Http.Pages[offer.InstallerUrl] = (503, Array.Empty<byte>());
        d = await svc.DownloadAsync(offer, dir, _ => unsigned, unsigned);
        Check("Serverfehler beim Laden: Fehlschlag ohne Ausnahme", d is { Ok: false, Problem: UpdateProblem.DownloadFailed });
        w.Http.Fail = new HttpRequestException("Verbindung weg");
        d = await svc.DownloadAsync(offer, dir, _ => unsigned, unsigned);
        Check("Verbindungsabbruch beim Laden: Fehlschlag ohne Ausnahme", d is { Ok: false, Problem: UpdateProblem.DownloadFailed });
        w.Http.Fail = null;
        var foreign = offer with { InstallerUrl = "https://evil.example/Setup.exe" };
        int before = w.Http.Requests.Count;
        d = await svc.DownloadAsync(foreign, dir, _ => unsigned, unsigned);
        Check("Fremde Adresse im Angebot: nichts wird geladen", d is { Ok: false, Problem: UpdateProblem.ForeignUrl } && w.Http.Requests.Count == before);

        Check("Regel: unsignierte laufende exe verlangt keine Installer-Signatur", SignaturePolicy.Accepts(unsigned, unsigned) && SignaturePolicy.Accepts(ours with { Valid = false }, unsigned));
    }

    // ------------------------------------------------------------ Release bauen
    static void Release(Checker Check, string tmp)
    {
        Console.WriteLine("3.0 – Release-Dateien (ReleaseTool):");
        var (priv, pub) = UpdateSigner.GenerateKeyPair();
        var dir = Path.Combine(tmp, "rel");
        Directory.CreateDirectory(dir);
        var installer = Path.Combine(dir, "RatioVPN-Setup-3.0.0-beta.1.exe");
        File.WriteAllBytes(installer, RandomNumberGenerator.GetBytes(5000));
        var m = ReleaseBuilder.Write(installer, SemVer.Parse("3.0.0-beta.1"), "Erste Beta", "First beta", default, priv, pub);
        var bytes = File.ReadAllBytes(Path.Combine(dir, "latest.json"));
        var sig = File.ReadAllText(Path.Combine(dir, "latest.json.sig"));
        Check("latest.json ist lesbar und nennt Installer und Hash", UpdateManifest.Parse(bytes) == m
            && m.Sha256 == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(installer))).ToLowerInvariant());
        Check("latest.json.sig passt zu den Bytes auf der Platte", UpdateSigner.Verify(bytes, sig, pub));
        var (_, otherPub) = UpdateSigner.GenerateKeyPair();
        bool Fails<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } }
        Check("Privater Schlüssel passt nicht zur App: Abbruch", Fails<CryptographicException>(() => ReleaseBuilder.Write(installer, SemVer.Parse("3.0.0"), "", "", default, priv, otherPub)));
        Check("Kein öffentlicher Schlüssel eingetragen: Abbruch", Fails<InvalidOperationException>(() => ReleaseBuilder.Write(installer, SemVer.Parse("3.0.0"), "", "", default, priv, "")));
        const string log = "# Changelog\n\n## [3.0.1] – 2027-01-10\n\n- Fehler behoben\n\nEN: Bug fixed\n\n## [3.0.0] – 2026-12-20\n\n### Neu\n- Installer\n- Updates\n\nEN: Installer and updates\nEN: English UI\n\n## [2.0.0]\n- Alt\n";
        var n = ChangelogNotes.Extract(log, SemVer.Parse("3.0.0"));
        Check("Hinweise aus dem Changelog: Abschnitt der Version, Deutsch und Englisch getrennt", n.De == "- Installer\n- Updates" && n.En == "Installer and updates\nEnglish UI", n.De + "|" + n.En);
        Check("Beta nutzt den Abschnitt der fertigen Version; unbekannte Version ergibt leere Hinweise",
            ChangelogNotes.Extract(log, SemVer.Parse("3.0.0-beta.2")).En == "Installer and updates\nEnglish UI" && ChangelogNotes.Extract(log, SemVer.Parse("9.9.9")) == ("", ""));
        var withDetails = ChangelogNotes.Extract("## [1.0.0]\n### Neu\n- Neu\n\nEN: New\n\n### Details\n- Intern\n", SemVer.Parse("1.0.0"));
        Check("Hinweise enden vor „### Details“, andere Unterüberschriften zählen weiter", withDetails == ("- Neu", "New"), withDetails.De + "|" + withDetails.En);
        Check("Lange Hinweise werden gekürzt", ChangelogNotes.Extract("## [1.0.0]\n- " + new string('x', 2000), SemVer.Parse("1.0.0")).De.Length == 700);
        var realLog = File.ReadAllText(Path.Combine(RepoRoot(), "CHANGELOG.md"));
        var real = ChangelogNotes.Extract(realLog, SemVer.Of(typeof(SemVer).Assembly));
        Check("CHANGELOG.md hat für die aktuelle Version deutsche und englische Hinweise", real.De.Length > 20 && real.En.Length > 20, real.De + "|" + real.En);
        // Die App zeigt die Hinweise als Klartext; gekürzt oder mit Markdown-Zeichen sähen sie kaputt aus.
        Check("Hinweise der aktuellen Version passen ungekürzt und ohne Backticks in die App",
            !real.De.EndsWith('…') && !real.En.EndsWith('…') && !real.De.Contains('`') && !real.En.Contains('`'), real.De + "|" + real.En);
        var bad = Path.Combine(dir, "Ratio VPN Setup.exe");
        File.WriteAllBytes(bad, new byte[10]);
        Check("Installer-Name mit Leerzeichen: Abbruch", Fails<FormatException>(() => ReleaseBuilder.Write(bad, SemVer.Parse("3.0.0"), "", "", default, priv, pub)));
    }

    // ------------------------------------------------------------ Sprache
    static void Language(Checker Check)
    {
        Console.WriteLine("3.0 – Deutsch und Englisch:");
        var de = L.Table("de");
        var en = L.Table("en");
        var missingEn = de.Keys.Except(en.Keys).ToList();
        var missingDe = en.Keys.Except(de.Keys).ToList();
        Check($"Jeder Schlüssel existiert in beiden Sprachen ({de.Count})", de.Count > 150 && missingEn.Count == 0 && missingDe.Count == 0,
            "fehlt en: " + string.Join(",", missingEn.Take(8)) + " fehlt de: " + string.Join(",", missingDe.Take(8)));
        var empty = de.Concat(en).Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
        Check("Kein Text ist leer", empty.Count == 0, string.Join(",", empty));
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{(\d+)[^}]*\}").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
        var holes = de.Keys.Intersect(en.Keys).Where(k => Holes(de[k]) != Holes(en[k])).ToList();
        Check("Platzhalter stimmen in beiden Sprachen überein", holes.Count == 0, string.Join(",", holes));
        var same = de.Keys.Intersect(en.Keys).Where(k => de[k] == en[k] && de[k].Any(c => "äöüßÄÖÜ".Contains(c))).ToList();
        Check("Kein deutscher Text steht unübersetzt in der englischen Tabelle", same.Count == 0, string.Join(",", same));
        var brand = de.Concat(en).Where(kv => Regex.IsMatch(kv.Value, @"Ratio[ -]?WireGuard|WireGuard[ -]?VPN von Ratio", RegexOptions.IgnoreCase)).ToList();
        Check("„WireGuard“ nie als Teil des Produktnamens", brand.Count == 0);

        Check("Sprachwahl: Einstellung gewinnt, sonst Windows (de-* → Deutsch, alles andere Englisch)",
            L.Pick("en", "de-DE") == "en" && L.Pick("de", "en-US") == "de" && L.Pick("", "de-AT") == "de" && L.Pick(null, "fr-FR") == "en"
            && L.Pick("xx", "en-GB") == "en" && L.Pick("", null) == "en");
        var codesDe = RatioVPN.Core.Countries.CountryNames.Codes("de");
        var codesEn = RatioVPN.Core.Countries.CountryNames.Codes("en");
        Check($"Ländernamen: dieselben Codes in beiden Sprachen ({codesDe.Count})", codesDe.Count > 200 && codesDe.OrderBy(c => c).SequenceEqual(codesEn.OrderBy(c => c)),
            string.Join(",", codesDe.Except(codesEn).Concat(codesEn.Except(codesDe)).Take(8)));
        var tipsNoEn = RatioVPN.Core.Countries.CountryTips.All.Where(t => string.IsNullOrWhiteSpace(t.TitleEn) || string.IsNullOrWhiteSpace(t.WhyEn)
            || (t.Caution != null) != !string.IsNullOrWhiteSpace(t.CautionEn)).Select(t => t.Id).ToList();
        Check("Jeder Länder-Tipp hat eine englische Fassung (Warnhinweis genau dann, wenn der deutsche einen hat)", tipsNoEn.Count == 0, string.Join(",", tipsNoEn));

        var old = L.Language;
        try
        {
            L.Language = "en";
            var enText = L.T("status.protected");
            var tipEn = RatioVPN.Core.Countries.CountryTips.All[0];
            Check("Länder auf Englisch: Name, Tipp und Kategorie", RatioVPN.Core.Countries.CountryNames.Name("DE") == "Germany"
                && RatioVPN.Core.Countries.CountryNames.Label("") == "Country unknown" && tipEn.LocalTitle == tipEn.TitleEn && tipEn.LocalTitle != tipEn.Title
                && RatioVPN.Core.Countries.CountryTips.CategoryLabel("Reisen") == "Travel");
            L.Language = "de";
            Check("Länder auf Deutsch: Name, Tipp und Kategorie", RatioVPN.Core.Countries.CountryNames.Name("DE") == "Deutschland"
                && tipEn.LocalTitle == tipEn.Title && RatioVPN.Core.Countries.CountryTips.CategoryLabel("Reisen") == "Reisen");
            Check("Texte wechseln mit der Sprache", enText == "Protected" && L.T("status.protected") == "Geschützt", enText);
            Check("Platzhalter werden gefüllt", L.T("autopilot.tunnelDown", "DE-1") == "Verbindung DE-1 antwortet nicht mehr");
            Check("Unbekannter Schlüssel: der Schlüssel selbst statt Absturz", L.T("gibt.es.nicht") == "gibt.es.nicht");
            L.Language = "fr";
            Check("Unbekannte Sprache fällt auf Englisch", L.Language == "en");
        }
        finally { L.Language = old; }

        // Benutzte Schlüssel: L.T("…") im Code, {l:T …} in XAML; zusammengesetzte Schlüssel über „l10n-prefix: …“
        var root = RepoRoot();
        var used = new HashSet<string>();
        var prefixes = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"\bL\.T\(\s*""([A-Za-z0-9_.]+)""")) used.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, @"\{l:T\s+([A-Za-z0-9_.]+)\s*\}")) used.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, @"l10n-key:\s*([A-Za-z0-9_.]+)")) used.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, @"l10n-prefix:\s*([A-Za-z0-9_.]+)")) prefixes.Add(m.Groups[1].Value);
        }
        var unknown = used.Where(k => !de.ContainsKey(k)).OrderBy(k => k).ToList();
        Check($"Jeder im Code benutzte Schlüssel existiert ({used.Count})", used.Count > 150 && unknown.Count == 0, string.Join(",", unknown.Take(12)));
        var unusedKeys = de.Keys.Where(k => !used.Contains(k) && !prefixes.Any(k.StartsWith)).OrderBy(k => k).ToList();
        Check("Kein Text liegt unbenutzt in den Tabellen", unusedKeys.Count == 0, string.Join(",", unusedKeys.Take(12)));
    }

    // ------------------------------------------------------------ Diagnose
    static void Diagnostics(Checker Check, string tmp)
    {
        Console.WriteLine("3.0 – Diagnose-Export und Absturzprotokoll:");
        var data = Path.Combine(tmp, "data");
        Directory.CreateDirectory(data);
        const string key = "yAnz5TF+lXXJte14tji3zlMNq+hd2rYUIgJBgB3fBmk=";
        const string hook = "https://discord.com/api/webhooks/123456/AbCdEf-geheim_Token";
        File.WriteAllText(Path.Combine(data, "fehler.log"), $"[2026-12-01 10:00:00] Automatik: Verbindung DE-1 antwortet nicht mehr\n[2026-12-01 10:00:01] Webhook {hook} schlug fehl\n[2026-12-01 10:00:02] PrivateKey = {key}\n");
        File.WriteAllText(Path.Combine(data, "absturz.log"), "Absturz\n");
        File.WriteAllText(Path.Combine(data, "settings.json"), "{\"Tunnels\":[{\"ProtectedConfig\":\"GEHEIM\"}]}");
        File.WriteAllText(Path.Combine(data, "settings.v2.json"), "{}");
        File.WriteAllText(Path.Combine(data, "settings.log"), "sollte nie existieren");
        File.WriteAllText(Path.Combine(data, "de-1.conf"), "[Interface]\nPrivateKey = " + key);
        File.WriteAllText(Path.Combine(data, "statistik.jsonl"), "{}");
        Directory.CreateDirectory(Path.Combine(data, "unter"));
        File.WriteAllText(Path.Combine(data, "unter", "tief.log"), "nicht enthalten");

        var zipPath = Path.Combine(tmp, "diagnose.zip");
        var info = new DiagnosticsInfo("3.0.0", "Windows 10.0.19045", "de", 3, 2, 1, 2, true, true, $"Fehler mit {hook}");
        var names = DiagnosticsExport.Create(zipPath, data, info, new DateTime(2026, 12, 6, 12, 0, 0));
        using var zip = ZipFile.OpenRead(zipPath);
        var entries = zip.Entries.Select(e => e.FullName).OrderBy(n => n).ToList();
        Check("Enthält info.txt und die Protokolle – sonst nichts", entries.SequenceEqual(new[] { "absturz.log", "fehler.log", "info.txt" }) && names.Count == 3, string.Join(",", entries));
        string Read(string n) { using var r = new StreamReader(zip.GetEntry(n)!.Open()); return r.ReadToEnd(); }
        var all = string.Join("\n", entries.Select(Read));
        Check("Keine Einstellungen, keine .conf, kein Schlüssel", !all.Contains("GEHEIM") && !all.Contains(key) && !all.Contains("[Interface]"));
        Check("Webhook-Adresse ist geschwärzt (auch in info.txt)", !all.Contains("geheim_Token") && !all.Contains("123456") && all.Contains(DiagnosticsExport.RedactedWebhook));
        Check("Schlüsselartige Zeichenkette ist geschwärzt, der Rest der Zeile bleibt", Read("fehler.log").Contains("PrivateKey = " + DiagnosticsExport.RedactedKey) && Read("fehler.log").Contains("DE-1 antwortet nicht mehr"));
        var infoText = Read("info.txt");
        Check("info.txt nennt Version, Windows und Sprache", infoText.Contains("Version: 3.0.0") && infoText.Contains("Windows: Windows 10.0.19045") && infoText.Contains("Sprache: de") && infoText.Contains("2026-12-06"));
        Check("Normale Texte bleiben beim Schwärzen unverändert", DiagnosticsExport.Redact("C:\\Program Files\\Ratio VPN\\RatioVPN.exe → 185.159.157.1") == "C:\\Program Files\\Ratio VPN\\RatioVPN.exe → 185.159.157.1");

        File.WriteAllText(Path.Combine(data, "gross.log"), "erste Zeile\n" + string.Concat(Enumerable.Repeat("0123456789abcdef0123456789abcde\n", 80_000)) + "letzte Zeile\n");
        var zip2 = Path.Combine(tmp, "diagnose2.zip");
        DiagnosticsExport.Create(zip2, data, info);
        using (var z = ZipFile.OpenRead(zip2))
        {
            using var rr = new StreamReader(z.GetEntry("gross.log")!.Open());
            var big = rr.ReadToEnd();
            Check("Große Protokolle: nur das Ende (höchstens ~2 MB)", big.Length < 2_100_000 && big.Contains("letzte Zeile") && !big.Contains("erste Zeile") && big.StartsWith("[…gekürzt…]"));
        }
        var empty = Path.Combine(tmp, "leer.zip");
        var blocked = Path.Combine(tmp, "gesperrt.zip");
        Directory.CreateDirectory(blocked);   // Ziel ist ein Ordner → das Verschieben am Ende schlägt fehl
        try { DiagnosticsExport.Create(blocked, data, info); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Check("Fehlgeschlagener Export lässt keine .tmp-Datei zurück", !File.Exists(blocked + ".tmp"));
        Check("Fehlender Datenordner: Zip nur mit info.txt, kein Absturz", DiagnosticsExport.Create(empty, Path.Combine(tmp, "gibtsnicht"), info).SequenceEqual(new[] { "info.txt" }));

        var crashDir = Path.Combine(tmp, "crash");
        CrashReport.Append(crashDir, "3.0.0-beta.1", "Windows 10.0.22631", "Oberfläche", $"System.NullReferenceException: bumm\n   bei X.Y()\nWebhook {hook}");
        CrashReport.Append(crashDir, "3.0.0-beta.1", "Windows 10.0.22631", "Hintergrund", "zweiter");
        var crash = File.ReadAllText(Path.Combine(crashDir, CrashReport.FileName));
        Check("Absturzprotokoll nennt Version und Windows-Version, hängt an und schwärzt", crash.Contains("Ratio VPN 3.0.0-beta.1 · Windows 10.0.22631 · Oberfläche")
            && crash.Contains("NullReferenceException") && crash.Contains("zweiter") && !crash.Contains("geheim_Token"));
        CrashReport.Append(Path.Combine(tmp, "diagnose.zip", "geht-nicht"), "3", "w", "q", "d");
        Check("Absturzprotokoll wirft nie selbst", true);

        // Stapel wie im echten Absturz vom 21.12.2026 (Fenster aus dem Infobereich geöffnet)
        var fontStack = "   at MS.Internal.Text.TextInterface.FontList.get_Item(UInt32 A_0)\n   at System.Windows.Controls.TextBlock.MeasureOverride(Size constraint)";
        var fontFailure = new InvalidOperationException("außen", new StackedException(new FileNotFoundException("Unable to find the specified file."), fontStack));
        Check("Fehlende Schriftdatei beim Zeichnen wird erkannt, auch als innere Ausnahme", CrashReport.IsFontFileMissing(fontFailure));
        Check("Andere fehlende Datei gilt nicht als Schriftfehler",
            !CrashReport.IsFontFileMissing(new StackedException(new FileNotFoundException("x"), "   at RatioVPN.Core.Settings.SettingsStore.Load()")));
        Check("Anderer Fehler im Schriftcode gilt nicht als fehlende Schrift",
            !CrashReport.IsFontFileMissing(new StackedException(new NullReferenceException(), fontStack)));
    }

    /// <summary>Ausnahme mit vorgegebenem Stapel, so wie WPF ihn beim Zeichnen liefert.</summary>
    sealed class StackedException(Exception inner, string stack) : Exception(inner.Message, inner)
    {
        public override string StackTrace => stack;
    }

    // ------------------------------------------------------------ Einstellungen
    static void Settings(Checker Check, string tmp)
    {
        Console.WriteLine("3.0 – Einstellungen von 2.0 bleiben erhalten:");
        var dir = Path.Combine(tmp, "settings");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        // So speichert 2.0.0 (ohne die Felder von 3.0)
        const string v2 = """
        {
          "AutoPilot": { "Enabled": false, "TitlePattern": "Minecraft", "DiscordWebhookUrl": "https://discord.com/api/webhooks/1/x", "FailAfterSeconds": 40 },
          "AutoRules": [ { "Name": "Spiel", "ExeNames": "javaw.exe", "TitlePattern": "Minecraft", "Mode": 0, "Enabled": true } ],
          "Ui": { "NotifyImportant": false },
          "WindowRules": [ { "Pid": 4711, "StartTimeTicks": 99, "ExePath": "C:\\j\\javaw.exe", "Title": "MC", "TunnelId": "abc12345", "Auto": true } ],
          "Tunnels": [ { "Id": "abc12345", "Name": "DE-1", "ProtectedConfig": "eA==", "Enabled": false, "LastPublicIp": "1.2.3.4", "LastPublicIpAt": "2026-11-30T10:00:00" } ],
          "Rules": [ { "ExePath": "C:\\x\\discord.exe", "DisplayName": "Discord", "TunnelId": "abc12345" } ],
          "KillSwitch": false, "StartMinimized": true, "MinimizeToTray": false
        }
        """;
        File.WriteAllText(path, v2);
        File.WriteAllText(Path.Combine(dir, "settings.v2.json"), """{ "AutoRules": [ { "Name": "Spiel" } ], "Ui": { "NotifyImportant": false } }""");
        var store = new SettingsStore(path);
        var s = store.Load();
        bool kept = !s.AutoPilot.Enabled && s.AutoPilot.FailAfterSeconds == 40 && s.AutoPilot.DiscordWebhookUrl.EndsWith("/1/x")
                    && s.AutoRules is { Count: 1 } && s.AutoRules[0].Name == "Spiel" && s.AutoRules[0].ExeNames == "javaw.exe"
                    && !s.Ui.NotifyImportant && s.WindowRules is [{ Pid: 4711, Auto: true }]
                    && s.Tunnels is [{ Id: "abc12345", Name: "DE-1", Enabled: false, LastPublicIp: "1.2.3.4" }]
                    && s.Rules is [{ DisplayName: "Discord", TunnelId: "abc12345" }]
                    && !s.KillSwitch && s.StartMinimized && !s.MinimizeToTray;
        Check("settings.json von 2.0 lädt vollständig", kept);
        Check("Neue Felder bekommen Standardwerte (Sprache wie Windows, Updates an, Beta aus)", s.Ui.Language == "" && s.Ui.CheckUpdates && !s.Ui.BetaUpdates && !s.Ui.FirstRunDone);
        Check("Bestehende Nutzer (mit Verbindungen) sehen keine Ersteinrichtung", !FirstRun.ShouldShow(s));
        s.Ui.Language = "en"; s.Ui.BetaUpdates = true; s.Ui.CheckUpdates = false; s.Ui.FirstRunDone = true;
        store.Save(s);
        var again = new SettingsStore(path).Load();
        Check("Neue Felder überstehen Speichern und Laden", again.Ui is { Language: "en", BetaUpdates: true, CheckUpdates: false, FirstRunDone: true, NotifyImportant: false }
            && again.Tunnels.Count == 1 && again.Rules.Count == 1 && again.AutoRules!.Count == 1);
        // 2.0 lässt beim Speichern unbekannte Felder weg; 3.0 holt Ui dann aus settings.v2.json zurück
        var doc = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path))!;
        doc.Remove("AutoRules"); doc.Remove("Ui");
        File.WriteAllText(path, JsonSerializer.Serialize(doc));
        var restored = new SettingsStore(path).Load();
        Check("Nach einem Zwischenstart einer alten Version kommen die 3.0-Einstellungen aus settings.v2.json zurück", restored.Ui is { Language: "en", BetaUpdates: true, FirstRunDone: true });

        var fresh = new SettingsStore(Path.Combine(dir, "neu", "settings.json")).Load();
        Check("Neuer Nutzer ohne Verbindungen sieht die Ersteinrichtung – bis sie erledigt ist", FirstRun.ShouldShow(fresh) && !FirstRun.ShouldShow(new AppSettings { Ui = { FirstRunDone = true } }));
    }

    // ------------------------------------------------------------ Projektregeln
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RatioVPN.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("RatioVPN.sln nicht gefunden");
    }

    static void ProjectRules(Checker Check)
    {
        Console.WriteLine("3.0 – Projektregeln (Spendenlink, Version, Lizenzen):");
        var root = RepoRoot();
        string Rel(string f) => Path.GetRelativePath(root, f).Replace('\\', '/');
        var kofi = new Regex(@"ko-?fi|SupportUrl|SupportCommand|SupportConfigured", RegexOptions.IgnoreCase);
        var srcHits = Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml") || f.EndsWith(".json")) && !Rel(f).Contains("/obj/") && !Rel(f).Contains("/bin/"))
            .Where(f => kofi.IsMatch(File.ReadAllText(f))).Select(Rel).OrderBy(x => x).ToList();
        var allowed = new[] { "src/RatioVPN.App/Pages/SettingsPage.xaml", "src/RatioVPN.App/ViewModels/MainViewModel.cs", "src/RatioVPN.Core/ProjectLinks.cs" };
        Check("In der App kommt der Spendenlink nur unter Einstellungen → Über vor", srcHits.SequenceEqual(allowed), string.Join(", ", srcHits));
        var settingsXaml = File.ReadAllText(Path.Combine(root, "src/RatioVPN.App/Pages/SettingsPage.xaml"));
        Check("Genau ein Knopf zum Unterstützen", Regex.Matches(settingsXaml, "SupportCommand").Count == 1);
        var iss = File.ReadAllText(Path.Combine(root, "installer/RatioVPN.iss"));
        var kofiRun = iss.Split('\n').Where(l => l.Contains("{#SupportUrl}")).ToList();
        Check("Installer: genau ein Kästchen auf der letzten Seite, standardmäßig aus", kofiRun.Count == 1 && kofiRun[0].Contains("postinstall") && kofiRun[0].Contains("unchecked") && kofiRun[0].Contains("shellexec"), string.Join("|", kofiRun));
        var driverLines = iss.Split('\n').Where(l => l.StartsWith("Source: \"{#SourceDir}\\WinDivert64.sys\"")).ToList();
        Check("Installer: gleicher WinDivert-Treiber bleibt liegen, ein gesperrter wird beim Neustart ersetzt", driverLines.Count == 1
            && driverLines[0].Contains("replacesameversion") && driverLines[0].Contains("restartreplace") && !driverLines[0].Contains("ignoreversion")
            && iss.Contains("Excludes: \"\\WinDivert64.sys\""), string.Join("|", driverLines));
        Check("Installer: hält vor dem Kopieren erst die App, dann den Treiber an",
            Regex.IsMatch(iss, @"function PrepareToInstall.*\s*begin\s*StopApp;\s*StopDriver;"));
        var readme = File.ReadAllText(Path.Combine(root, "README.md"));
        int badges = Regex.Matches(readme, @"\]\(https://ko-fi\.com/").Count;
        Check("README: genau ein Abzeichen (oder der Platzhalter, solange der Link fehlt)",
            ProjectLinks.SupportConfigured ? badges == 1 && readme.Contains(ProjectLinks.SupportUrl) : badges == 0 && readme.Contains("<!-- SUPPORT-BADGE -->"));
        Check("Platzhalter gilt nicht als eingetragener Link", !ProjectLinks.IsSupportUrl(ProjectLinks.SupportPlaceholder) && !ProjectLinks.IsSupportUrl("http://ko-fi.com/x")
            && !ProjectLinks.IsSupportUrl("https://ko-fi.com/") && !ProjectLinks.IsSupportUrl("https://evil.example/ko-fi.com/x") && ProjectLinks.IsSupportUrl("https://ko-fi.com/beispiel"));

        var release = File.ReadAllText(Path.Combine(root, ".github/workflows/release.yml"));
        var ci = File.ReadAllText(Path.Combine(root, ".github/workflows/ci.yml"));
        Check("Release-Workflow: keine typografischen Anführungszeichen (PowerShell liest sie als Zeichenkettenende)", !Regex.IsMatch(release, "[\u201C\u201D\u201E]"));
        var keyLines = release.Split('\n').Where(l => l.Contains("secrets.UPDATE_SIGNING_KEY")).ToList();
        Check("Release-Workflow: Update-Schlüssel nur in einzelnen Schritten, nicht für den ganzen Job", keyLines.Count == 2 && keyLines.All(l => l.StartsWith("          ")), string.Join("|", keyLines));
        Check("Veröffentlichte App entpackt keine Bibliotheken nach %TEMP%", !release.Contains("IncludeNativeLibrariesForSelfExtract") && !ci.Contains("IncludeNativeLibrariesForSelfExtract"));
        var shell = File.ReadAllText(Path.Combine(root, "src/RatioVPN.App/ViewModels/MainViewModel.Shell.cs"));
        Check("Update-Installer landet nicht im Temp-Ordner des Nutzers", !shell.Contains("GetTempPath") && shell.Contains("UpdateFolder.Create"));
        var appCs = File.ReadAllText(Path.Combine(root, "src/RatioVPN.App/App.xaml.cs"));
        Check("Installer wird direkt vor dem Start noch einmal geprüft", appCs.Contains("UpdateService.OpenVerified"));

        var mainXaml = File.ReadAllText(Path.Combine(root, "src/RatioVPN.App/MainWindow.xaml"));
        Check("Willkommensseite verdeckt die Hinweisleiste nicht", !Regex.IsMatch(mainXaml, "Grid.Row=\"1\" Grid.RowSpan=\"3\"[^>]*>\\s*<!--|Grid.RowSpan=\"3\"[^>]*ShowWelcome") && !mainXaml.Contains("Grid.Row=\"1\" Grid.RowSpan=\"3\""));
        Check("Update-Knopf ist schon während der Rückfrage gesperrt", Regex.IsMatch(shell, @"_updateBusy = true;\s*CommandManager\.InvalidateRequerySuggested\(\);\s*try\s*\{\s*var answer = MessageBox"));
        var svc = File.ReadAllText(Path.Combine(root, "src/RatioVPN.Core/Update/UpdateService.cs"));
        Check("Download bricht ab, wenn länger nichts ankommt", svc.Contains("DownloadIdleTimeout"));
        foreach (var lang in new[] { "de", "en" })
            Check($"Diagnose-Hinweis ({lang}) nennt Server-Adressen und Verbindungsnamen", L.Table(lang)["diagnostics.done"].Contains("IP") );

        var vdir = Path.Combine(Path.GetTempPath(), "rvpn-verify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(vdir);
        try
        {
            var vf = Path.Combine(vdir, "setup.exe");
            File.WriteAllBytes(vf, new byte[] { 1, 2, 3, 4 });
            var good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[] { 1, 2, 3, 4 })).ToLowerInvariant();
            using (var ok = RatioVPN.Core.Update.UpdateService.OpenVerified(vf, good))
                Check("OpenVerified: passende Prüfsumme liefert die geöffnete Datei", ok != null);
            File.WriteAllBytes(vf, new byte[] { 1, 2, 3, 5 });
            using (var bad = RatioVPN.Core.Update.UpdateService.OpenVerified(vf, good))
                Check("OpenVerified: nachträglich geänderte Datei wird abgelehnt", bad == null);
            using (var missing = RatioVPN.Core.Update.UpdateService.OpenVerified(Path.Combine(vdir, "fehlt.exe"), good))
                Check("OpenVerified: fehlende Datei wird abgelehnt", missing == null);
        }
        finally { Directory.Delete(vdir, true); }

        var versions = new[] { "src/RatioVPN.App/RatioVPN.App.csproj", "src/RatioVPN.Core/RatioVPN.Core.csproj" }
            .Select(f => Regex.Match(File.ReadAllText(Path.Combine(root, f)), @"<Version>([^<]+)</Version>").Groups[1].Value).ToList();
        Check("App und Core tragen dieselbe gültige Version", versions.Distinct().Count() == 1 && SemVer.TryParse(versions[0], out _),
            string.Join(",", versions));
        Check("Lizenztexte liegen bei (MIT und WinDivert LGPL v3)", File.Exists(Path.Combine(root, "LICENSE"))
            && File.Exists(Path.Combine(root, "lib/WinDivert/LICENSE.txt"))
            && File.ReadAllText(Path.Combine(root, "lib/WinDivert/LICENSE.txt")).Contains("GNU LESSER GENERAL PUBLIC LICENSE"));
        var flagDir = Path.Combine(root, "src/RatioVPN.App/Assets/Flags");
        var noFlag = RatioVPN.Core.Countries.CountryNames.Codes(L.German)
            .Where(c => !File.Exists(Path.Combine(flagDir, c.ToLowerInvariant() + ".png"))).OrderBy(c => c).ToList();
        Check("Jedes Land hat eine Flagge", noFlag.Count == 0, string.Join(",", noFlag));
        Check("Flaggen-Lizenz (flag-icons, MIT) liegt bei", File.Exists(Path.Combine(flagDir, "LICENSE.txt"))
            && File.ReadAllText(Path.Combine(flagDir, "LICENSE.txt")).Contains("The MIT License")
            && File.ReadAllText(Path.Combine(root, "src/RatioVPN.App/RatioVPN.App.csproj")).Contains("LICENSE-flag-icons.txt"));
        var telemetry = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Rel(f).Contains("/obj/") && !Rel(f).Contains("/bin/"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"https?://[A-Za-z0-9.-]+").Select(m => m.Value)).Distinct()
            .Where(u => !new[] { "https://github.com", "https://api.github.com", "https://discord.com", "https://www.cloudflare.com", "https://ko-fi.com", "http://schemas.microsoft.com" }.Contains(u)).ToList();
        Check("Die App kennt keine Adressen außer GitHub, Discord-Webhook, IP-Prüfung und Spendenseite", telemetry.Count == 0, string.Join(", ", telemetry));
    }
}
