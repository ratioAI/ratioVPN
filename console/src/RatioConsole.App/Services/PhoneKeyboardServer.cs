using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using RatioConsole.App.Shell;
using RatioConsole.App.Theme;
using RatioConsole.Core.Phone;

namespace RatioConsole.App.Services;

/// <summary>
/// Handy als Tastatur: ein kleiner HTTP-Server im Heimnetz. GET / liefert die Seite, POST /pair koppelt mit dem
/// Einmal-Code, POST /type und /key tippen ins aktive Feld. Ohne Kopplung, von außerhalb des Heimnetzes oder
/// zu schnell gibt es nur Fehlercodes.
/// </summary>
public sealed class PhoneKeyboardServer
{
    public const string CookieName = "rc_session";
    public const int DefaultPort = 47800;
    /// <summary>Darunter liegen Ports, die Windows-Dienste für sich beanspruchen.</summary>
    public const int MinPort = 1024;
    private const int ErrorAccessDenied = 5;
    private const string PageSecurityPolicy =
        "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'; base-uri 'none'";
    /// <summary>Langsame Absender dürfen die wenigen Verbindungen nicht blockieren.</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ConsoleContext _context;
    private readonly Dispatcher _dispatcher;
    private readonly PairingCode _pairing = new();
    private readonly PhoneRequestGuard _guard = new();
    private HttpListener? _listener;

    public PhoneKeyboardServer(ConsoleContext context, Dispatcher dispatcher)
    {
        _context = context;
        _dispatcher = dispatcher;
    }

    /// <summary>Ein Handy hat sich gekoppelt. Kommt auf dem UI-Thread.</summary>
    public event Action? Paired;

    public bool IsRunning => _listener?.IsListening == true;

    /// <summary>Port aus den Einstellungen; ein unbrauchbarer Wert fällt auf den Standard zurück.</summary>
    public int Port
    {
        get
        {
            int port = _context.Settings.System.PhoneKeyboardPort;
            return port is >= MinPort and <= IPEndPoint.MaxPort ? port : DefaultPort;
        }
    }

    /// <summary>Neuer Einmal-Code für die Kopplung; ein vorher gezeigter verfällt.</summary>
    public string BeginPairing() => _pairing.Renew();

    /// <summary>Der Code galt nur, solange er zu sehen war; danach soll ihn niemand mehr einlösen können.</summary>
    public void EndPairing() => _pairing.Revoke();

    /// <summary>Muss auf dem UI-Thread laufen, weil ein Fehler als Meldung erscheint.</summary>
    public bool Start()
    {
        if (IsRunning) return true;
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://+:{Port}/");
        try
        {
            listener.TimeoutManager.EntityBody = RequestTimeout;
            listener.TimeoutManager.HeaderWait = RequestTimeout;
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            listener.Close();
            ReportStartFailure(ex);
            return false;
        }
        _listener = listener;
        _ = AcceptLoopAsync(listener);
        _context.Log.Write($"Handy-Tastatur läuft auf Port {Port}");
        return true;
    }

    /// <summary>Schließt den Port; gekoppelte Handys müssen sich danach neu koppeln.</summary>
    public void Stop()
    {
        EndPairing();
        var listener = _listener;
        _listener = null;
        if (listener is null) return;
        listener.Close();
        _guard.RevokeAll();
        _context.Log.Write("Handy-Tastatur gestoppt");
    }

    private void ReportStartFailure(HttpListenerException ex)
    {
        _context.Log.Write($"Handy-Tastatur startet nicht auf Port {Port}: {ex.Message} ({ex.ErrorCode})");
        string text = ex.ErrorCode == ErrorAccessDenied ? "Handy-Tastatur braucht setup-console.ps1" : "Handy-Tastatur startet nicht";
        _context.Navigator.ShowToast(text, Icons.Warning, ToastKind.Warning);
    }

    private async Task AcceptLoopAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext http;
            try
            {
                http = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // Stop() schließt den Listener und beendet so die Schleife; nur ein Fehler im laufenden Betrieb ist eine Meldung wert.
                if (listener.IsListening) _context.Log.Write($"Handy-Tastatur: Annahme fehlgeschlagen: {ex.Message}");
                return;
            }
            _ = HandleAsync(http);
        }
    }

    private async Task HandleAsync(HttpListenerContext http)
    {
        try
        {
            var reply = await RespondAsync(http.Request).ConfigureAwait(false);
            await WriteAsync(http.Response, reply).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            _context.Log.Write($"Handy-Tastatur: Anfrage abgebrochen: {ex.Message}");
        }
        finally
        {
            // Nach Close ohne Wirkung; nach einem Fehler trennt es die Verbindung, statt sie offen hängen zu lassen.
            http.Response.Abort();
        }
    }

    private async Task<Reply> RespondAsync(HttpListenerRequest request)
    {
        var remote = request.RemoteEndPoint?.Address;
        if (remote is null || !PhoneRequestGuard.IsHomeAddress(remote)) return new Reply(HttpStatusCode.Forbidden);
        if (!_guard.TryAcquire(remote)) return new Reply(HttpStatusCode.TooManyRequests);

        string path = request.Url?.AbsolutePath ?? "";
        if (request.HttpMethod == "GET") return path == "/" ? new Reply(HttpStatusCode.OK, Html: PhonePage.Html) : new Reply(HttpStatusCode.NotFound);
        if (request.HttpMethod != "POST") return new Reply(HttpStatusCode.MethodNotAllowed);

        var (status, json) = await ReadJsonBodyAsync(request).ConfigureAwait(false);
        if (status != HttpStatusCode.OK) return new Reply(status);
        return path switch
        {
            "/pair" => Pair(json, remote),
            "/type" => TypeText(request, json),
            "/key" => SendKey(request, json),
            _ => new Reply(HttpStatusCode.NotFound),
        };
    }

    /// <summary>Liest höchstens 8 KB, auch wenn der Absender keine oder eine falsche Länge angibt.</summary>
    private static async Task<(HttpStatusCode Status, string Json)> ReadJsonBodyAsync(HttpListenerRequest request)
    {
        if (!PhoneRequests.IsJsonContentType(request.ContentType)) return (HttpStatusCode.UnsupportedMediaType, "");
        if (!PhoneRequests.IsSameOrigin(request.Headers["Origin"], request.UserHostName)) return (HttpStatusCode.Forbidden, "");
        if (request.ContentLength64 > PhoneRequestGuard.MaxBodyBytes) return (HttpStatusCode.RequestEntityTooLarge, "");

        var buffer = new byte[PhoneRequestGuard.MaxBodyBytes + 1];
        int length = 0;
        while (length < buffer.Length)
        {
            int read = await request.InputStream.ReadAsync(buffer.AsMemory(length)).ConfigureAwait(false);
            if (read == 0) break;
            length += read;
        }
        if (length > PhoneRequestGuard.MaxBodyBytes) return (HttpStatusCode.RequestEntityTooLarge, "");
        try
        {
            return (HttpStatusCode.OK, StrictUtf8.GetString(buffer, 0, length));
        }
        catch (DecoderFallbackException)
        {
            return (HttpStatusCode.BadRequest, "");
        }
    }

    private Reply Pair(string json, IPAddress remote)
    {
        if (PhoneRequests.ReadCode(json) is not { } code) return new Reply(HttpStatusCode.BadRequest);
        if (!_pairing.TryRedeem(code))
        {
            _context.Log.Write($"Handy-Tastatur: falscher oder abgelaufener Code von {remote}");
            return new Reply(HttpStatusCode.Forbidden);
        }
        string token = _guard.CreateSession();
        _context.Log.Write($"Handy-Tastatur: {remote} gekoppelt");
        _dispatcher.BeginInvoke(() => Paired?.Invoke());
        int maxAge = (int)PhoneRequestGuard.SessionLifetime.TotalSeconds;
        return new Reply(HttpStatusCode.NoContent, Cookie: $"{CookieName}={token}; HttpOnly; SameSite=Strict; Path=/; Max-Age={maxAge}");
    }

    private Reply TypeText(HttpListenerRequest request, string json)
    {
        if (!HasSession(request)) return new Reply(HttpStatusCode.Forbidden);
        if (PhoneRequests.ReadText(json) is not { } text) return new Reply(HttpStatusCode.BadRequest);
        if (text.Length == 0) return new Reply(HttpStatusCode.NoContent);
        if (!PhoneRequestGuard.IsTextAllowed(text)) return new Reply(HttpStatusCode.RequestEntityTooLarge);
        _dispatcher.BeginInvoke(() => _context.ActiveTextTarget().InsertText(text));
        return new Reply(HttpStatusCode.NoContent);
    }

    private Reply SendKey(HttpListenerRequest request, string json)
    {
        if (!HasSession(request)) return new Reply(HttpStatusCode.Forbidden);
        if (PhoneRequests.ReadKey(json) is not { } key) return new Reply(HttpStatusCode.BadRequest);
        _dispatcher.BeginInvoke(() => _context.ActiveTextTarget().SendKey(key));
        return new Reply(HttpStatusCode.NoContent);
    }

    private bool HasSession(HttpListenerRequest request) => _guard.IsValidSession(request.Cookies[CookieName]?.Value);

    private static async Task WriteAsync(HttpListenerResponse response, Reply reply)
    {
        response.StatusCode = (int)reply.Status;
        response.AddHeader("Cache-Control", "no-store");
        response.AddHeader("X-Content-Type-Options", "nosniff");
        response.AddHeader("Referrer-Policy", "no-referrer");
        if (reply.Cookie is not null) response.AppendHeader("Set-Cookie", reply.Cookie);
        if (reply.Html is null)
        {
            response.Close();
            return;
        }
        var body = Encoding.UTF8.GetBytes(reply.Html);
        response.ContentType = "text/html; charset=utf-8";
        response.AddHeader("Content-Security-Policy", PageSecurityPolicy);
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body).ConfigureAwait(false);
        response.Close();
    }

    private sealed record Reply(HttpStatusCode Status, string? Html = null, string? Cookie = null);
}
