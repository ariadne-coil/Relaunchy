// SPDX-License-Identifier: GPL-2.0-or-later
namespace Relaunchy.Sdk;

/// <summary>
/// One segment of what the user typed. Tab starts a new segment, so "google ► kittens" is two of these.
/// </summary>
public sealed class InputData(string text)
{
    /// <summary>The text of this segment.</summary>
    public string Text { get; set; } = text;

    /// <summary>Labels plugins attach in GetLabels so that they recognise the segment later.</summary>
    public HashSet<string> Labels { get; } = [];

    /// <summary>The best match for this segment.</summary>
    public CatItem? TopResult { get; set; }

    /// <summary>When set, this plugin launches the query no matter who owns <see cref="TopResult"/>.</summary>
    public string Owner { get; set; } = "";

    public bool HasLabel(string label) => Labels.Contains(label);
}
