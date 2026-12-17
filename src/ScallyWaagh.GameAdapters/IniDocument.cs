using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ScallyWaagh.Core;

namespace ScallyWaagh.GameAdapters;

/// <summary>
/// Line-preserving INI editor. Only existing keys are changed; every other byte (comments, ordering, spacing,
/// encoding, BOM and line endings) is kept, so unrelated settings are never touched.
/// </summary>
public sealed class IniDocument
{
    readonly List<string> _lines;
    readonly Encoding _encoding;
    readonly string _newline;
    readonly bool _trailingNewline;

    IniDocument(List<string> lines, Encoding encoding, string newline, bool trailingNewline)
    {
        _lines = lines; _encoding = encoding; _newline = newline; _trailingNewline = trailingNewline;
    }

    public static IniDocument Parse(byte[] bytes)
    {
        Encoding enc;
        int skip = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) { enc = new UTF8Encoding(true); skip = 3; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) { enc = new UnicodeEncoding(false, true); skip = 2; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) { enc = new UnicodeEncoding(true, true); skip = 2; }
        else enc = new UTF8Encoding(false);
        var text = enc.GetString(bytes, skip, bytes.Length - skip);
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var trailing = text.EndsWith('\n');
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (trailing) lines.RemoveAt(lines.Count - 1);
        return new IniDocument(lines, enc, newline, trailing);
    }

    public byte[] ToBytes()
    {
        var text = string.Join(_newline, _lines) + (_trailingNewline ? _newline : "");
        var preamble = _encoding.GetPreamble();
        return [.. preamble, .. _encoding.GetBytes(text)];
    }

    public bool HasSection(string section) => FindSection(section) >= 0;

    int FindSection(string section) =>
        _lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));

    int FindKey(string section, string key)
    {
        int start = FindSection(section);
        if (start < 0) return -1;
        for (int i = start + 1; i < _lines.Count; i++)
        {
            var t = _lines[i].TrimStart();
            if (t.StartsWith('[')) break;
            int eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    public string? Get(string section, string key)
    {
        int i = FindKey(section, key);
        if (i < 0) return null;
        var line = _lines[i];
        return line[(line.IndexOf('=') + 1)..].Trim();
    }

    /// <summary>Changes an existing key. Throws if the key does not exist: we never invent keys.</summary>
    public void Set(string section, string key, string value)
    {
        int i = FindKey(section, key);
        if (i < 0) throw new AdapterFormatException($"Key {key} not found in [{section}]");
        var line = _lines[i];
        int eq = line.IndexOf('=');
        var after = line[(eq + 1)..];
        var lead = after[..(after.Length - after.TrimStart().Length)];
        _lines[i] = line[..(eq + 1)] + lead + value;
    }

    static Regex TupleRegex(string entry) => new($@"\(""{Regex.Escape(entry)}"",\s*([^)]*?)\s*\)", RegexOptions.CultureInvariant);

    /// <summary>Reads an entry of an Unreal property list such as mIntValues = (("sg.ShadowQuality", 0),...).</summary>
    public string? GetTuple(string section, string listKey, string entry)
    {
        var list = Get(section, listKey);
        if (list is null) return null;
        var m = TupleRegex(entry).Match(list);
        return m.Success ? m.Groups[1].Value : null;
    }

    public void SetTuple(string section, string listKey, string entry, string value)
    {
        int i = FindKey(section, listKey);
        if (i < 0) throw new AdapterFormatException($"List {listKey} not found in [{section}]");
        var rx = TupleRegex(entry);
        if (!rx.IsMatch(_lines[i])) throw new AdapterFormatException($"Entry {entry} not found in {listKey}");
        _lines[i] = rx.Replace(_lines[i], m =>
        {
            var g = m.Groups[1];
            int at = g.Index - m.Index;
            return m.Value[..at] + value + m.Value[(at + g.Length)..];
        }, 1);
    }

    public static string F6(double v) => v.ToString("F6", CultureInfo.InvariantCulture);

    public static string? NormalizeFloat(string? s) =>
        s is not null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? F6(d) : s;
}
