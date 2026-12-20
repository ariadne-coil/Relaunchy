// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>The input line split at the separators that Tab inserts.</summary>
internal sealed class InputList : IReadOnlyList<InputData>
{
    public const string Separator = " \u25BA ";

    /// <summary>Label of a segment that is a file system path.</summary>
    public const string FileLabel = "$file";
    /// <summary>Label of a line recalled from the history.</summary>
    public const string HistoryLabel = "$history";
    /// <summary>Label of a segment whose text was filled in from the suggestion list.</summary>
    public const string AutoSuggestLabel = "$autosuggest";

    private readonly List<InputData> _segments = [];

    public InputList() { }
    public InputList(IEnumerable<InputData> segments) => _segments.AddRange(segments);

    public int Count => _segments.Count;
    public InputData this[int index] => _segments[index];
    public InputData Last => _segments[^1];
    public IEnumerator<InputData> GetEnumerator() => _segments.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Updates the list to match the text. Segments that did not change keep their labels and their chosen result;
    /// everything from the first difference on starts afresh.
    /// </summary>
    public void Parse(string text)
    {
        if (text.Length == 0) { _segments.Clear(); return; }

        var parts = text.Split(Separator);
        int same = 0;
        while (same < parts.Length && same < _segments.Count && _segments[same].Text == parts[same])
            _segments[same++].Labels.Remove(HistoryLabel);
        _segments.RemoveRange(same, _segments.Count - same);
        for (int i = same; i < parts.Length; i++) _segments.Add(new InputData(parts[i]));
    }

    /// <summary>The text of the line, optionally without the last segment but with the separator before it.</summary>
    public string ToText(bool omitLast = false) =>
        string.Join(Separator, _segments.Select((s, i) => omitLast && i == _segments.Count - 1 ? "" : s.Text));
}
