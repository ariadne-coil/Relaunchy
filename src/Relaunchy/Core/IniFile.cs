// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.IO;
using System.Text;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>
/// Settings storage in the ini dialect of Qt's QSettings, which is what Launchy uses. Keys are "Section/name" and
/// lists are stored as "key\1\field". Reading launchy.ini therefore needs no conversion step.
/// Thread safe: plugins read it from the catalog thread.
/// </summary>
internal sealed class IniFile : IPluginSettings
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();
    private bool _dirty;

    public string FileName { get; private set; }

    public IniFile(string fileName)
    {
        FileName = fileName;
        if (File.Exists(fileName)) Parse(File.ReadAllText(fileName));
    }

    // ---- values ------------------------------------------------------------------------------------------------

    public string GetString(string key, string fallback = "")
    {
        lock (_lock) return _values.TryGetValue(Normalize(key), out var raw) ? Decode(raw) : fallback;
    }

    public int GetInt(string key, int fallback = 0) =>
        int.TryParse(GetString(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

    public bool GetBool(string key, bool fallback = false) => GetString(key).ToLowerInvariant() switch
    {
        "true" or "1" => true,
        "false" or "0" => false,
        _ => fallback,
    };

    /// <summary>A comma separated list, as QSettings writes a QStringList.</summary>
    public string[] GetList(string key)
    {
        lock (_lock) return _values.TryGetValue(Normalize(key), out var raw) ? DecodeList(raw) : [];
    }

    public void Set(string key, string value) => SetRaw(key, Encode(value));
    public void Set(string key, int value) => SetRaw(key, value.ToString(CultureInfo.InvariantCulture));
    public void Set(string key, bool value) => SetRaw(key, value ? "true" : "false");
    public void SetList(string key, IEnumerable<string> values) => SetRaw(key, string.Join(", ", values.Select(Encode)));

    public bool Contains(string key) { lock (_lock) return _values.ContainsKey(Normalize(key)); }

    private void SetRaw(string key, string raw)
    {
        lock (_lock)
        {
            key = Normalize(key);
            if (_values.TryGetValue(key, out var old) && old == raw) return;
            _values[key] = raw;
            _dirty = true;
        }
    }

    /// <summary>Removes a value and everything below it.</summary>
    public void Remove(string key)
    {
        lock (_lock)
        {
            key = Normalize(key);
            foreach (var k in _values.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                                                      k.StartsWith(key + "/", StringComparison.OrdinalIgnoreCase)).ToList())
                _dirty |= _values.Remove(k);
        }
    }

    public IReadOnlyList<IReadOnlyDictionary<string, string>> GetArray(string key)
    {
        var rows = new List<IReadOnlyDictionary<string, string>>();
        lock (_lock)
        {
            int size = GetInt(key + "/size");
            for (int i = 1; i <= size; i++)
            {
                string prefix = Normalize($"{key}/{i}/");
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in _values)
                    if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) row[k[prefix.Length..]] = Decode(v);
                if (row.Count > 0) rows.Add(row);
            }
        }
        return rows;
    }

    public void SetArray(string key, IEnumerable<IReadOnlyDictionary<string, string>> rows)
    {
        lock (_lock)
        {
            Remove(key);
            int n = 0;
            foreach (var row in rows)
            {
                n++;
                foreach (var (field, value) in row) Set($"{key}/{n}/{field}", value);
            }
            Set(key + "/size", n);
        }
    }

    // ---- file --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes to a temporary file first, so that a crash or a full disk cannot leave a half-written settings file.
    /// </summary>
    public void Save()
    {
        string text;
        lock (_lock)
        {
            if (!_dirty && File.Exists(FileName)) return;
            text = Format();
            _dirty = false;
        }
        SafeFile.WriteAllText(FileName, text);
    }

    /// <summary>Continues with another file, which gets written the next time.</summary>
    public void MoveTo(string fileName) { lock (_lock) { FileName = fileName; _dirty = true; } }

    // QSettings uses backslashes for sub-groups inside a section; the first component is the section itself.
    private static string Normalize(string key) => key.Replace('\\', '/');

    private void Parse(string text)
    {
        string section = "";
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line.EndsWith(']'))
            {
                section = Uri.UnescapeDataString(line[1..^1]);
                if (section.Equals("General", StringComparison.OrdinalIgnoreCase)) section = "";
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = Normalize(Uri.UnescapeDataString(line[..eq].Trim()));
            _values[section.Length > 0 ? section + "/" + key : key] = line[(eq + 1)..].Trim();
        }
    }

    private string Format()
    {
        var text = new StringBuilder();
        var groups = _values.Select(p =>
            {
                int slash = p.Key.IndexOf('/');
                return (Section: slash < 0 ? "General" : p.Key[..slash], Key: slash < 0 ? p.Key : p.Key[(slash + 1)..], p.Value);
            })
            .GroupBy(x => x.Section, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key == "General" ? "" : g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            text.Append('[').Append(EscapeKey(group.Key)).Append("]\r\n");
            foreach (var (_, key, value) in group.OrderBy(x => x.Key, NaturalComparer.Instance))
                text.Append(EscapeKey(key).Replace('/', '\\')).Append('=').Append(value).Append("\r\n");
            text.Append("\r\n");
        }
        return text.ToString();
    }

    private static string EscapeKey(string key)
    {
        var sb = new StringBuilder();
        foreach (var c in key)
            if (c is '=' or '%' or '[' or ']' or ';' or '#' or '\\' || c < ' ') sb.Append(Uri.HexEscape(c));
            else sb.Append(c);
        return sb.ToString();
    }

    // ---- QSettings value encoding ------------------------------------------------------------------------------

    internal static string Encode(string value)
    {
        var sb = new StringBuilder();
        bool quote = value.Length == 0 || value[0] == ' ' || value[^1] == ' ' || value[0] == '@';
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); quote = true; break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case ';' or ',' or '=': sb.Append(c); quote = true; break;
                default: sb.Append(c); break;
            }
        }
        return quote ? $"\"{sb}\"" : sb.ToString();
    }

    private static string Decode(string raw) => string.Join(", ", DecodeList(raw));

    internal static string[] DecodeList(string raw)
    {
        if (raw is "" or "@Invalid()") return []; // what QSettings writes for an empty list
        var items = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false, wasQuoted = false;
        void Flush() { items.Add(wasQuoted ? sb.ToString() : sb.ToString().Trim()); sb.Clear(); wasQuoted = false; }

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '"') { quoted = !quoted; if (quoted) sb.Clear(); wasQuoted = true; }
            else if (c == '\\' && i + 1 < raw.Length)
            {
                c = raw[++i];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case '0': break; // a NUL, only found in binary @Variant values that are of no use here
                    case 'x':
                        int start = i + 1, end = start;
                        while (end < raw.Length && end - start < 4 && Uri.IsHexDigit(raw[end])) end++;
                        if (end > start) { sb.Append((char)Convert.ToInt32(raw[start..end], 16)); i = end - 1; }
                        break;
                    default: sb.Append(c); break;
                }
            }
            else if (c == ',' && !quoted) Flush();
            else if (!wasQuoted || quoted) sb.Append(c);
        }
        Flush();
        return items.Count == 1 && items[0].Length == 0 && !raw.Contains('"') ? [] : [.. items];
    }
}

/// <summary>Sorts "item2" before "item10".</summary>
internal sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? a, string? b) => string.Compare(a, b, CultureInfo.CurrentCulture,
        CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
}

internal static class SafeFile
{
    public static void WriteAllText(string file, string text) => WriteAllBytes(file, Encoding.UTF8.GetBytes(text));

    /// <summary>Replaces a file atomically.</summary>
    public static void WriteAllBytes(string file, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, file, overwrite: true);
    }
}
