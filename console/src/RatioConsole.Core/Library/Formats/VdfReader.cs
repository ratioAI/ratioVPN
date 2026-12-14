using System.Text;

namespace RatioConsole.Core.Library.Formats;

/// <summary>Ein Block einer Valve-KeyValues-Datei. Schlüssel ohne Rücksicht auf Groß-/Kleinschreibung, der erste gewinnt.</summary>
public sealed class VdfNode
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VdfNode> _children = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Values => _values;
    public IReadOnlyDictionary<string, VdfNode> Children => _children;

    public string? Value(string key) => _values.GetValueOrDefault(key);

    public VdfNode? Child(string key) => _children.GetValueOrDefault(key);

    internal void Add(string key, string value) => _values.TryAdd(key, value);

    internal void Add(string key, VdfNode child) => _children.TryAdd(key, child);
}

/// <summary>
/// Liest Valve-KeyValues-Text (libraryfolders.vdf, appmanifest_*.acf). Fehler melden Zeile und Spalte, damit
/// ein kaputtes Manifest im Protokoll auffindbar ist.
/// </summary>
public sealed class VdfReader
{
    /// <summary>Tiefer verschachtelt ist keine Steam-Datei; die Grenze schützt vor einem Stapelüberlauf.</summary>
    private const int MaxDepth = 64;

    private readonly string _text;
    private int _position;
    private int _line = 1;
    private int _column = 1;

    private VdfReader(string text) => _text = text;

    public static VdfNode Parse(string text)
    {
        var reader = new VdfReader(text);
        var root = new VdfNode();
        reader.ReadBlock(root, depth: 0);
        return root;
    }

    private bool AtEnd => _position >= _text.Length;
    private char Current => _text[_position];

    private void ReadBlock(VdfNode node, int depth)
    {
        if (depth > MaxDepth) throw Error("zu tief verschachtelt");
        bool isRoot = depth == 0;
        while (true)
        {
            SkipWhitespaceAndComments();
            if (AtEnd)
            {
                if (isRoot) return;
                throw Error("„}“ fehlt am Dateiende");
            }
            if (Current == '}')
            {
                if (isRoot) throw Error("„}“ ohne passendes „{“");
                Advance();
                return;
            }
            ReadEntry(node, depth);
        }
    }

    private void ReadEntry(VdfNode node, int depth)
    {
        if (Current == '{') throw Error("Schlüssel fehlt vor „{“");
        var key = ReadToken();
        SkipWhitespaceAndComments();
        if (AtEnd || Current == '}') throw Error($"Wert für „{key}“ fehlt");
        if (Current != '{')
        {
            node.Add(key, ReadToken());
            return;
        }
        Advance();
        var child = new VdfNode();
        ReadBlock(child, depth + 1);
        node.Add(key, child);
    }

    private string ReadToken() => Current == '"' ? ReadQuoted() : ReadUnquoted();

    private string ReadQuoted()
    {
        int startLine = _line, startColumn = _column;
        Advance();
        var builder = new StringBuilder();
        while (!AtEnd && Current != '"')
        {
            if (Current == '\\' && _position + 1 < _text.Length)
            {
                Advance();
                builder.Append(Unescape(Current));
            }
            else
            {
                builder.Append(Current);
            }
            Advance();
        }
        if (AtEnd) throw new FormatException($"VDF: Anführungszeichen ab Zeile {startLine}, Spalte {startColumn} wird nicht geschlossen.");
        Advance();
        return builder.ToString();
    }

    /// <summary>Unbekannte Folgen bleiben stehen, damit ein einfacher Pfad wie C:\Games heil bleibt.</summary>
    private static string Unescape(char escaped) => escaped switch
    {
        '\\' => "\\",
        '"' => "\"",
        'n' => "\n",
        't' => "\t",
        _ => "\\" + escaped,
    };

    private string ReadUnquoted()
    {
        int start = _position;
        while (!AtEnd && !char.IsWhiteSpace(Current) && Current is not ('"' or '{' or '}'))
            Advance();
        return _text[start.._position];
    }

    private void SkipWhitespaceAndComments()
    {
        while (!AtEnd)
        {
            if (char.IsWhiteSpace(Current))
            {
                Advance();
            }
            else if (Current == '/' && _position + 1 < _text.Length && _text[_position + 1] == '/')
            {
                while (!AtEnd && Current != '\n') Advance();
            }
            else
            {
                return;
            }
        }
    }

    private void Advance()
    {
        if (Current == '\n')
        {
            _line++;
            _column = 1;
        }
        else
        {
            _column++;
        }
        _position++;
    }

    private FormatException Error(string message) => new($"VDF: {message} (Zeile {_line}, Spalte {_column}).");
}
