// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Text.Json;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>
/// The lines launched most recently, newest first, and for each search text the item the user picked for it.
/// </summary>
internal sealed class History(AppSettings settings)
{
    public const string Owner = "$history";

    private sealed record SavedItem(string Path, string Name, string Owner, string Icon, string Detail);
    private sealed record SavedSegment(string Text, string[] Labels, string Owner, SavedItem? Item);
    private sealed record SavedFile(List<List<SavedSegment>> Lines, Dictionary<string, string[]> Choices);

    private const int MaxChoices = 2000;
    private readonly List<InputList> _lines = [];
    private readonly Dictionary<string, string[]> _choices = [];
    private bool _dirty;

    public int Count => _lines.Count;
    public InputList this[int index] => _lines[index];

    public void Add(InputList line)
    {
        if (line.Count == 0 || line[0].TopResult is null) return;
        var copy = new InputList(line.Select(Copy));
        copy[0].Labels.Add(InputList.HistoryLabel);
        string text = copy.ToText();
        _lines.RemoveAll(l => l.ToText().Equals(text, StringComparison.OrdinalIgnoreCase));
        _lines.Insert(0, copy);
        if (_lines.Count > settings.MaxHistory) _lines.RemoveRange(settings.MaxHistory, _lines.Count - settings.MaxHistory);
        _dirty = true;
    }

    public void RemoveAt(int index) { _lines.RemoveAt(index); _dirty = true; }
    public void Clear() { _lines.Clear(); _choices.Clear(); _dirty = true; }

    /// <summary>The history as result items. Tag holds the index of the line.</summary>
    public List<CatItem> ToResults() => _lines.Select((line, i) =>
    {
        var top = line[0].TopResult!;
        // Show the whole line, so that "google ► cats" and "google ► dogs" can be told apart.
        return new CatItem(top.FullPath, line.Count > 1 ? line.ToText() : top.ShortName, Owner, top.Icon) { Detail = top.Detail, Tag = i };
    }).ToList();

    /// <summary>A copy of a line that is safe to edit.</summary>
    public InputList Recall(int index) => new(_lines[index].Select(Copy));

    private static InputData Copy(InputData source)
    {
        var copy = new InputData(source.Text) { Owner = source.Owner, TopResult = source.TopResult?.Clone() };
        copy.Labels.UnionWith(source.Labels);
        copy.Labels.Remove(InputList.AutoSuggestLabel);
        return copy;
    }

    // ---- chosen items ------------------------------------------------------------------------------------------

    /// <summary>Remembers which item was picked for a text, so that it comes first the next time.</summary>
    public void Remember(string search, CatItem item)
    {
        if (search.Length == 0) return;
        if (_choices.Count >= MaxChoices) _choices.Remove(_choices.Keys.First());
        _choices[search.ToLowerInvariant()] = [item.LowName, item.FullPath];
        _dirty = true;
    }

    public void Forget(string search, CatItem item)
    {
        if (_choices.TryGetValue(search.ToLowerInvariant(), out var c) && c[0] == item.LowName && c[1] == item.FullPath)
            _dirty |= _choices.Remove(search.ToLowerInvariant());
    }

    /// <summary>Moves the remembered item, if any, to the top.</summary>
    public void Promote(string search, List<CatItem> results)
    {
        if (!_choices.TryGetValue(search, out var choice)) return;
        int i = results.FindIndex(r => r.LowName == choice[0] && r.FullPath == choice[1]);
        if (i > 0) { var item = results[i]; results.RemoveAt(i); results.Insert(0, item); }
    }

    // ---- file --------------------------------------------------------------------------------------------------

    public void Load(string file)
    {
        try
        {
            if (!File.Exists(file) || JsonSerializer.Deserialize<SavedFile>(File.ReadAllBytes(file)) is not { } saved) return;
            foreach (var line in saved.Lines ?? [])
            {
                var list = new InputList(line.Select(s =>
                {
                    var segment = new InputData(s.Text) { Owner = s.Owner };
                    segment.Labels.UnionWith(s.Labels);
                    if (s.Item is { } i) segment.TopResult = new CatItem(i.Path, i.Name, i.Owner, i.Icon) { Detail = i.Detail };
                    return segment;
                }));
                if (list.Count > 0 && list[0].TopResult is not null) _lines.Add(list);
            }
            foreach (var (text, choice) in saved.Choices ?? []) if (choice.Length == 2) _choices[text] = choice;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Error("Could not read the history", e); }
    }

    public void Save(string file)
    {
        if (!_dirty) return;
        var lines = _lines.Select(l => l.Select(s => new SavedSegment(s.Text, [.. s.Labels], s.Owner,
            s.TopResult is { } t ? new SavedItem(t.FullPath, t.ShortName, t.Owner, t.Icon, t.Detail) : null)).ToList()).ToList();
        SafeFile.WriteAllBytes(file, JsonSerializer.SerializeToUtf8Bytes(new SavedFile(lines, _choices)));
        _dirty = false;
    }
}
