namespace RatioVPN.Core.Countries;

/// <summary>Ländercodes (ISO 3166-1 alpha-2) mit deutschem Namen und Flagge.</summary>
public static class CountryNames
{
    private const string Table =
        "AD Andorra|AE Vereinigte Arabische Emirate|AF Afghanistan|AG Antigua und Barbuda|AI Anguilla|AL Albanien|AM Armenien|" +
        "AO Angola|AQ Antarktis|AR Argentinien|AS Amerikanisch-Samoa|AT Österreich|AU Australien|AW Aruba|AX Åland|AZ Aserbaidschan|" +
        "BA Bosnien und Herzegowina|BB Barbados|BD Bangladesch|BE Belgien|BF Burkina Faso|BG Bulgarien|BH Bahrain|BI Burundi|BJ Benin|" +
        "BL Saint-Barthélemy|BM Bermuda|BN Brunei|BO Bolivien|BQ Bonaire|BR Brasilien|BS Bahamas|BT Bhutan|BW Botswana|BY Belarus|" +
        "BZ Belize|CA Kanada|CD Kongo (Dem. Rep.)|CF Zentralafrikanische Republik|CG Kongo|CH Schweiz|CI Elfenbeinküste|CK Cookinseln|" +
        "CL Chile|CM Kamerun|CN China|CO Kolumbien|CR Costa Rica|CU Kuba|CV Kap Verde|CW Curaçao|CY Zypern|CZ Tschechien|DE Deutschland|" +
        "DJ Dschibuti|DK Dänemark|DM Dominica|DO Dominikanische Republik|DZ Algerien|EC Ecuador|EE Estland|EG Ägypten|ER Eritrea|" +
        "ES Spanien|ET Äthiopien|FI Finnland|FJ Fidschi|FK Falklandinseln|FM Mikronesien|FO Färöer|FR Frankreich|GA Gabun|" +
        "GB Vereinigtes Königreich|GD Grenada|GE Georgien|GF Französisch-Guayana|GG Guernsey|GH Ghana|GI Gibraltar|GL Grönland|" +
        "GM Gambia|GN Guinea|GP Guadeloupe|GQ Äquatorialguinea|GR Griechenland|GT Guatemala|GU Guam|GW Guinea-Bissau|GY Guyana|" +
        "HK Hongkong|HN Honduras|HR Kroatien|HT Haiti|HU Ungarn|ID Indonesien|IE Irland|IL Israel|IM Isle of Man|IN Indien|IQ Irak|" +
        "IR Iran|IS Island|IT Italien|JE Jersey|JM Jamaika|JO Jordanien|JP Japan|KE Kenia|KG Kirgisistan|KH Kambodscha|KI Kiribati|" +
        "KM Komoren|KN St. Kitts und Nevis|KP Nordkorea|KR Südkorea|KW Kuwait|KY Kaimaninseln|KZ Kasachstan|LA Laos|LB Libanon|" +
        "LC St. Lucia|LI Liechtenstein|LK Sri Lanka|LR Liberia|LS Lesotho|LT Litauen|LU Luxemburg|LV Lettland|LY Libyen|MA Marokko|" +
        "MC Monaco|MD Moldau|ME Montenegro|MF Saint-Martin|MG Madagaskar|MH Marshallinseln|MK Nordmazedonien|ML Mali|MM Myanmar|" +
        "MN Mongolei|MO Macau|MP Nördliche Marianen|MQ Martinique|MR Mauretanien|MS Montserrat|MT Malta|MU Mauritius|MV Malediven|" +
        "MW Malawi|MX Mexiko|MY Malaysia|MZ Mosambik|NA Namibia|NC Neukaledonien|NE Niger|NG Nigeria|NI Nicaragua|NL Niederlande|" +
        "NO Norwegen|NP Nepal|NR Nauru|NZ Neuseeland|OM Oman|PA Panama|PE Peru|PF Französisch-Polynesien|PG Papua-Neuguinea|" +
        "PH Philippinen|PK Pakistan|PL Polen|PM Saint-Pierre und Miquelon|PR Puerto Rico|PS Palästina|PT Portugal|PW Palau|" +
        "PY Paraguay|QA Katar|RE Réunion|RO Rumänien|RS Serbien|RU Russland|RW Ruanda|SA Saudi-Arabien|SB Salomonen|SC Seychellen|" +
        "SD Sudan|SE Schweden|SG Singapur|SI Slowenien|SK Slowakei|SL Sierra Leone|SM San Marino|SN Senegal|SO Somalia|SR Suriname|" +
        "SS Südsudan|ST São Tomé und Príncipe|SV El Salvador|SX Sint Maarten|SY Syrien|SZ Eswatini|TC Turks- und Caicosinseln|" +
        "TD Tschad|TG Togo|TH Thailand|TJ Tadschikistan|TL Osttimor|TM Turkmenistan|TN Tunesien|TO Tonga|TR Türkei|" +
        "TT Trinidad und Tobago|TV Tuvalu|TW Taiwan|TZ Tansania|UA Ukraine|UG Uganda|US Vereinigte Staaten|UY Uruguay|UZ Usbekistan|" +
        "VA Vatikanstadt|VC St. Vincent und die Grenadinen|VE Venezuela|VG Britische Jungferninseln|VI Amerikanische Jungferninseln|" +
        "VN Vietnam|VU Vanuatu|WS Samoa|XK Kosovo|YE Jemen|YT Mayotte|ZA Südafrika|ZM Sambia|ZW Simbabwe";

    private static readonly Dictionary<string, string> Names = Table.Split('|')
        .ToDictionary(e => e[..2], e => e[3..], StringComparer.OrdinalIgnoreCase);

    /// <summary>Alle bekannten Codes, nach deutschem Namen sortiert.</summary>
    public static IReadOnlyList<string> All { get; } = Names.OrderBy(kv => kv.Value, StringComparer.CurrentCulture).Select(kv => kv.Key).ToList();

    public static bool IsValid(string? code) => code is { Length: 2 } && Names.ContainsKey(code);

    /// <summary>Normalisierter Code (Großbuchstaben) oder "" bei unbekanntem Code.</summary>
    public static string Normalize(string? code) => IsValid(code) ? code!.ToUpperInvariant() : "";

    /// <summary>Deutscher Name; unbekannter Code → der Code selbst.</summary>
    public static string Name(string code) => Names.TryGetValue(code, out var n) ? n : code;

    /// <summary>Flagge als Emoji (zwei Regional-Indicator-Zeichen), "" bei ungültigem Code.</summary>
    public static string Flag(string code)
    {
        if (!IsValid(code)) return "";
        var c = code.ToUpperInvariant();
        return char.ConvertFromUtf32(0x1F1E6 + (c[0] - 'A')) + char.ConvertFromUtf32(0x1F1E6 + (c[1] - 'A'));
    }

    /// <summary>„🇮🇳 Indien“</summary>
    public static string Label(string code) => IsValid(code) ? $"{Flag(code)} {Name(code)}" : "Land unbekannt";
}
