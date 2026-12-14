using System.Reflection;

namespace RatioConsole.Core.Phone;

/// <summary>Die Seite, die das Handy nach dem Scannen des QR-Codes öffnet; liegt als Ressource in der DLL.</summary>
public static class PhonePage
{
    public const string ResourceName = "RatioConsole.Core.Phone.PhonePage.html";

    private static readonly Lazy<string> Content = new(Load);

    public static string Html => Content.Value;

    private static string Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Ressource {ResourceName} fehlt im Build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
