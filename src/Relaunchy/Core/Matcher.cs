// SPDX-License-Identifier: GPL-2.0-or-later
// The ranking rules are those of Launchy's CatLess, Copyright (C) 2007-2010 Josh Karlin, Simon Capewell.
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>Fuzzy matching and ranking.</summary>
internal static class Matcher
{
    /// <summary>True when the characters of <paramref name="search"/> all occur in <paramref name="text"/>, in order.</summary>
    /// <remarks>Both have to be in lower case.</remarks>
    public static bool Matches(string text, string search)
    {
        if (search.Length == 0) return true;
        int found = 0;
        foreach (char c in text)
            if (c == search[found] && ++found == search.Length) return true;
        return false;
    }

    /// <summary>
    /// Orders two matches for a lower-case search text, best first: demoted items last, then exact names, names that
    /// contain the text in one piece, most launched, text nearest to the start, shortest name.
    /// </summary>
    public static int Compare(CatItem a, CatItem b, string search)
    {
        if (a.Usage < 0 != b.Usage < 0) return a.Usage < 0 ? 1 : -1;

        bool aEqual = a.LowName == search, bEqual = b.LowName == search;
        if (aEqual != bEqual) return aEqual ? -1 : 1;

        int aFind = a.LowName.IndexOf(search, StringComparison.Ordinal), bFind = b.LowName.IndexOf(search, StringComparison.Ordinal);
        if (search.Length == 1)
        {
            if (aFind == 0 != (bFind == 0)) return aFind == 0 ? -1 : 1;
            if (a.Usage != b.Usage) return b.Usage.CompareTo(a.Usage);
        }
        if (aFind < 0 != bFind < 0) return aFind < 0 ? 1 : -1;
        if (a.Usage != b.Usage) return b.Usage.CompareTo(a.Usage);
        if (aFind != bFind) return aFind.CompareTo(bFind);
        if (a.LowName.Length != b.LowName.Length) return a.LowName.Length.CompareTo(b.LowName.Length);
        int names = string.CompareOrdinal(a.LowName, b.LowName);
        return names != 0 ? names : string.CompareOrdinal(a.FullPath, b.FullPath);
    }

    /// <summary>Which characters of a name to underline. Prefers a run in one piece over scattered letters.</summary>
    public static bool[] Highlight(string name, string search)
    {
        var marks = new bool[name.Length];
        if (search.Length == 0) return marks;
        string low = name.ToLowerInvariant();
        if (low.Length != name.Length) return marks;
        search = search.ToLowerInvariant();
        int start = Math.Max(0, low.IndexOf(search, StringComparison.Ordinal));
        for (int i = start, found = 0; i < low.Length && found < search.Length; i++)
            if (low[i] == search[found]) { marks[i] = true; found++; }
        return marks;
    }
}
