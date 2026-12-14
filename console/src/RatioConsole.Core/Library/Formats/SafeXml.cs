using System.Xml;
using System.Xml.Linq;

namespace RatioConsole.Core.Library.Formats;

/// <summary>XML aus fremden Dateien ohne DTD, damit keine Entitäten nachgeladen oder aufgebläht werden.</summary>
public static class SafeXml
{
    public static XDocument Parse(string text)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(text), settings);
        return XDocument.Load(reader);
    }

    /// <summary>Erstes Element mit diesem Namen, egal in welchem Namensraum; Store-Manifeste wechseln ihn je nach Version.</summary>
    public static XElement? FirstElement(XDocument document, string localName) =>
        document.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
}
