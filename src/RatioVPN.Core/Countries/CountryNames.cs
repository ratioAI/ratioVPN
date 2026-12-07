using RatioVPN.Core.L10n;

namespace RatioVPN.Core.Countries;

/// <summary>Ländercodes (ISO 3166-1 alpha-2) mit deutschem und englischem Namen und Flagge.</summary>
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

    private const string TableEn =
        "AD Andorra|AE United Arab Emirates|AF Afghanistan|AG Antigua and Barbuda|AI Anguilla|AL Albania|AM Armenia|AO Angola|" +
        "AQ Antarctica|AR Argentina|AS American Samoa|AT Austria|AU Australia|AW Aruba|AX Åland Islands|AZ Azerbaijan|" +
        "BA Bosnia and Herzegovina|BB Barbados|BD Bangladesh|BE Belgium|BF Burkina Faso|BG Bulgaria|BH Bahrain|BI Burundi|" +
        "BJ Benin|BL Saint Barthélemy|BM Bermuda|BN Brunei|BO Bolivia|BQ Bonaire|BR Brazil|BS Bahamas|BT Bhutan|BW Botswana|" +
        "BY Belarus|BZ Belize|CA Canada|CD Congo (Dem. Rep.)|CF Central African Republic|CG Congo|CH Switzerland|" +
        "CI Côte d’Ivoire|CK Cook Islands|CL Chile|CM Cameroon|CN China|CO Colombia|CR Costa Rica|CU Cuba|CV Cape Verde|" +
        "CW Curaçao|CY Cyprus|CZ Czechia|DE Germany|DJ Djibouti|DK Denmark|DM Dominica|DO Dominican Republic|DZ Algeria|" +
        "EC Ecuador|EE Estonia|EG Egypt|ER Eritrea|ES Spain|ET Ethiopia|FI Finland|FJ Fiji|FK Falkland Islands|FM Micronesia|" +
        "FO Faroe Islands|FR France|GA Gabon|GB United Kingdom|GD Grenada|GE Georgia|GF French Guiana|GG Guernsey|GH Ghana|" +
        "GI Gibraltar|GL Greenland|GM Gambia|GN Guinea|GP Guadeloupe|GQ Equatorial Guinea|GR Greece|GT Guatemala|GU Guam|" +
        "GW Guinea-Bissau|GY Guyana|HK Hong Kong|HN Honduras|HR Croatia|HT Haiti|HU Hungary|ID Indonesia|IE Ireland|IL Israel|" +
        "IM Isle of Man|IN India|IQ Iraq|IR Iran|IS Iceland|IT Italy|JE Jersey|JM Jamaica|JO Jordan|JP Japan|KE Kenya|" +
        "KG Kyrgyzstan|KH Cambodia|KI Kiribati|KM Comoros|KN St. Kitts and Nevis|KP North Korea|KR South Korea|KW Kuwait|" +
        "KY Cayman Islands|KZ Kazakhstan|LA Laos|LB Lebanon|LC St. Lucia|LI Liechtenstein|LK Sri Lanka|LR Liberia|LS Lesotho|" +
        "LT Lithuania|LU Luxembourg|LV Latvia|LY Libya|MA Morocco|MC Monaco|MD Moldova|ME Montenegro|MF Saint Martin|" +
        "MG Madagascar|MH Marshall Islands|MK North Macedonia|ML Mali|MM Myanmar|MN Mongolia|MO Macao|" +
        "MP Northern Mariana Islands|MQ Martinique|MR Mauritania|MS Montserrat|MT Malta|MU Mauritius|MV Maldives|MW Malawi|" +
        "MX Mexico|MY Malaysia|MZ Mozambique|NA Namibia|NC New Caledonia|NE Niger|NG Nigeria|NI Nicaragua|NL Netherlands|" +
        "NO Norway|NP Nepal|NR Nauru|NZ New Zealand|OM Oman|PA Panama|PE Peru|PF French Polynesia|PG Papua New Guinea|" +
        "PH Philippines|PK Pakistan|PL Poland|PM Saint Pierre and Miquelon|PR Puerto Rico|PS Palestine|PT Portugal|PW Palau|" +
        "PY Paraguay|QA Qatar|RE Réunion|RO Romania|RS Serbia|RU Russia|RW Rwanda|SA Saudi Arabia|SB Solomon Islands|" +
        "SC Seychelles|SD Sudan|SE Sweden|SG Singapore|SI Slovenia|SK Slovakia|SL Sierra Leone|SM San Marino|SN Senegal|" +
        "SO Somalia|SR Suriname|SS South Sudan|ST São Tomé and Príncipe|SV El Salvador|SX Sint Maarten|SY Syria|SZ Eswatini|" +
        "TC Turks and Caicos Islands|TD Chad|TG Togo|TH Thailand|TJ Tajikistan|TL Timor-Leste|TM Turkmenistan|TN Tunisia|" +
        "TO Tonga|TR Türkiye|TT Trinidad and Tobago|TV Tuvalu|TW Taiwan|TZ Tanzania|UA Ukraine|UG Uganda|US United States|" +
        "UY Uruguay|UZ Uzbekistan|VA Vatican City|VC St. Vincent and the Grenadines|VE Venezuela|VG British Virgin Islands|" +
        "VI U.S. Virgin Islands|VN Vietnam|VU Vanuatu|WS Samoa|XK Kosovo|YE Yemen|YT Mayotte|ZA South Africa|ZM Zambia|" +
        "ZW Zimbabwe";

    private static readonly Dictionary<string, string> Names = Parse(Table);
    private static readonly Dictionary<string, string> NamesEn = Parse(TableEn);
    private static readonly Lazy<IReadOnlyList<string>> SortedDe = new(() => Sorted(Names));
    private static readonly Lazy<IReadOnlyList<string>> SortedEn = new(() => Sorted(NamesEn));

    private static Dictionary<string, string> Parse(string table) => table.Split('|')
        .ToDictionary(e => e[..2], e => e[3..], StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<string> Sorted(Dictionary<string, string> names) =>
        names.OrderBy(kv => kv.Value, StringComparer.CurrentCulture).Select(kv => kv.Key).ToList();

    private static Dictionary<string, string> Current => L.Language == L.German ? Names : NamesEn;

    /// <summary>Alle bekannten Codes, nach dem Namen in der aktiven Sprache sortiert.</summary>
    public static IReadOnlyList<string> All => L.Language == L.German ? SortedDe.Value : SortedEn.Value;

    /// <summary>Codes einer Sprachtabelle ("de" oder "en") – für den Abgleich im Test.</summary>
    public static IReadOnlyCollection<string> Codes(string language) => (language == L.German ? Names : NamesEn).Keys;

    public static bool IsValid(string? code) => code is { Length: 2 } && Names.ContainsKey(code);

    /// <summary>Normalisierter Code (Großbuchstaben) oder "" bei unbekanntem Code.</summary>
    public static string Normalize(string? code) => IsValid(code) ? code!.ToUpperInvariant() : "";

    /// <summary>Name in der aktiven Sprache; unbekannter Code → der Code selbst.</summary>
    public static string Name(string code) => Current.TryGetValue(code, out var n) ? n : Names.TryGetValue(code, out var d) ? d : code;

    /// <summary>Flagge als Emoji (zwei Regional-Indicator-Zeichen), "" bei ungültigem Code.</summary>
    public static string Flag(string code)
    {
        if (!IsValid(code)) return "";
        var c = code.ToUpperInvariant();
        return char.ConvertFromUtf32(0x1F1E6 + (c[0] - 'A')) + char.ConvertFromUtf32(0x1F1E6 + (c[1] - 'A'));
    }

    /// <summary>„🇮🇳 Indien“</summary>
    public static string Label(string code) => IsValid(code) ? $"{Flag(code)} {Name(code)}" : L.T("country.unknown");
}
