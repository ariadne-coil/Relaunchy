// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text;
using System.Text.RegularExpressions;

namespace Relaunchy.Skinning;

/// <summary>
/// A Qt style sheet, reduced to what Launchy skins use: type, #id, ::subcontrol and :state selectors, and the usual
/// cascade by specificity and order. Anything that does not parse is skipped, as browsers and Qt do.
/// </summary>
internal sealed partial class QssSheet
{
    private sealed record Selector(string Type, string Id, string Sub, string[] States)
    {
        public int Specificity => (Id.Length > 0 ? 10000 : 0) + States.Length * 100 + (Type.Length > 0 ? 1 : 0);
    }

    private sealed record Rule(Selector Selector, int Order, Dictionary<string, string> Declarations);

    private readonly List<Rule> _rules = [];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex Comments();
    [GeneratedRegex(@"^(?<type>\*|[\w-]+)?(\.[\w-]+)?(#(?<id>[\w-]+))?(\[[^\]]*\])?(::(?<sub>[\w-]+))?(?<states>(:!?[\w-]+)*)$")] private static partial Regex SelectorPattern();

    public static QssSheet Parse(string text)
    {
        var sheet = new QssSheet();
        text = Comments().Replace(text, " ");
        int pos = 0;
        while (text.IndexOf('{', pos) is >= 0 and var open)
        {
            int close = text.IndexOf('}', open);
            if (close < 0) close = text.Length;
            var declarations = ParseDeclarations(text[(open + 1)..close]);
            foreach (var part in text[pos..open].Split(','))
            {
                // Only the last part of "QWidget #input" can be told apart here, and it is the one that matters.
                string selector = Regex.Replace(part.Trim(), @"\s*>\s*", " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
                var m = SelectorPattern().Match(selector);
                if (!m.Success || selector.Length == 0) continue;
                string type = m.Groups["type"].Value;
                sheet._rules.Add(new Rule(new Selector(type == "*" ? "" : type, m.Groups["id"].Value, m.Groups["sub"].Value,
                    m.Groups["states"].Value.Split(':', StringSplitOptions.RemoveEmptyEntries)), sheet._rules.Count, declarations));
            }
            pos = Math.Min(close + 1, text.Length);
        }
        return sheet;
    }

    private static Dictionary<string, string> ParseDeclarations(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in Split(body, ';'))
        {
            int colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            string name = declaration[..colon].Trim().ToLowerInvariant(), value = declaration[(colon + 1)..].Trim();
            // Within one rule "background" resets what an earlier "background-color" said, and so on.
            if (name is "background" or "border" or "font")
                foreach (var longhand in result.Keys.Where(k => k.StartsWith(name + "-") && k != "border-radius" && k != "border-image").ToList()) result.Remove(longhand);
            result.Remove(name);
            result[name] = value;
        }
        return result;
    }

    /// <summary>Splits at a separator, except inside quotes and parentheses.</summary>
    internal static List<string> Split(string text, char separator)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        int depth = 0;
        char quote = '\0';
        foreach (char c in text)
        {
            if (quote != 0) { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (depth <= 0 && (c == separator || separator == ' ' && char.IsWhiteSpace(c)))
            {
                if (current.ToString().Trim() is { Length: > 0 } part) parts.Add(part);
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) parts.Add(last);
        return parts;
    }

    /// <summary>The declarations that apply to a widget, in the order in which they take effect.</summary>
    /// <param name="types">The widget's Qt class and its base classes.</param>
    /// <param name="id">The widget's object name.</param>
    /// <param name="sub">Sub-control such as "handle", or empty for the widget itself.</param>
    /// <param name="states">The states that are on.</param>
    public IReadOnlyList<KeyValuePair<string, string>> Match(string[] types, string id, string sub = "", params string[] states) =>
        _rules.Where(r => (r.Selector.Type.Length == 0 || types.Contains(r.Selector.Type)) && (r.Selector.Id.Length == 0 || r.Selector.Id == id) &&
                          (r.Selector.Id.Length > 0 || r.Selector.Type.Length > 0 || r.Selector.Sub.Length > 0) &&
                          r.Selector.Sub == sub && r.Selector.States.All(s => s[0] == '!' ? !states.Contains(s[1..]) : states.Contains(s)))
              .OrderBy(r => r.Selector.Specificity).ThenBy(r => r.Order)
              .SelectMany(r => r.Declarations).ToList();
}
