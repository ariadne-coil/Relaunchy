// SPDX-License-Identifier: GPL-2.0-or-later
namespace Relaunchy.Sdk;

/// <summary>One launchable thing in the catalog or in the result list.</summary>
public sealed class CatItem : IEquatable<CatItem>
{
    /// <summary>What gets launched: a file path, a URL, a shell: name, or a plugin-defined string.</summary>
    public string FullPath { get; }

    /// <summary>The name the user types and sees.</summary>
    public string ShortName { get; }

    /// <summary><see cref="ShortName"/> in lower case. Matching runs against this.</summary>
    public string LowName { get; }

    /// <summary>
    /// Where the icon comes from. Empty means "use the shell icon of <see cref="FullPath"/>". Otherwise a path to an
    /// image, .ico, .exe or .lnk file, "file,index", or "res:name" for one of the built-in vector icons.
    /// </summary>
    public string Icon { get; set; } = "";

    /// <summary>Text for the second line of the suggestion list. Empty means "show <see cref="FullPath"/>".</summary>
    public string Detail { get; set; } = "";

    /// <summary>Id of the plugin that launches this item. Empty for items Relaunchy launches itself.</summary>
    public string Owner { get; set; } = "";

    /// <summary>Times launched. Negative means the user pushed the item down with Shift+Delete.</summary>
    public int Usage { get; set; }

    /// <summary>Free for the owning plugin. Not saved with the catalog.</summary>
    public object? Tag { get; set; }

    public CatItem(string fullPath, string shortName, string owner = "", string icon = "")
    {
        FullPath = fullPath;
        ShortName = shortName;
        LowName = shortName.ToLowerInvariant();
        Owner = owner;
        Icon = icon;
    }

    /// <summary>The second line shown in the suggestion list.</summary>
    public string DisplayPath => Detail.Length > 0 ? Detail : FullPath;

    public CatItem Clone() => new(FullPath, ShortName, Owner, Icon) { Detail = Detail, Usage = Usage, Tag = Tag };

    public bool Equals(CatItem? other) =>
        other is not null && FullPath == other.FullPath && ShortName == other.ShortName;

    public override bool Equals(object? obj) => Equals(obj as CatItem);
    public override int GetHashCode() => HashCode.Combine(FullPath, ShortName);
    public override string ToString() => $"{ShortName} [{FullPath}]";
}
