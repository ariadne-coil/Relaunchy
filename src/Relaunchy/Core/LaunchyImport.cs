// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;

namespace Relaunchy.Core;

/// <summary>Takes over the settings of a Launchy 2.x installation. Launchy's own files are only read.</summary>
internal static class LaunchyImport
{
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Launchy", "launchy.ini");

    private static readonly string[] General =
    [
        "alwaysshow", "alwaystop", "decoratetext", "hideiflostfocus", "alwayscenter", "dragmode", "showHiddenFiles", "showNetwork", "condensedView",
        "autoSuggestDelay", "updatetimer", "numviewable", "numresults", "maxitemsinhistory", "opaqueness", "fadein", "fadeout",
    ];

    /// <returns>False when the file is not a Launchy configuration.</returns>
    public static bool Import(string file, AppSettings target, Func<string, bool> skinExists)
    {
        if (!File.Exists(file)) return false;
        var source = new IniFile(file);
        if (!source.Contains("version") && !source.Contains("GenOps/skin")) return false;

        // The tray icon setting stays behind: with a hotkey that somebody else owns, the icon is the only way in.
        foreach (var key in General)
            if (source.Contains("GenOps/" + key)) target.Ini.Set("GenOps/" + key, source.GetString("GenOps/" + key));

        if (Hotkey.FromQt(source.GetInt("GenOps/hotkey")) is { IsValid: true } hotkey) target.Hotkey = hotkey.ToString();

        // "Default" is what Launchy starts with and says nothing about what the user likes.
        string skin = source.GetString("GenOps/skin");
        if (skin.Length > 0 && skin != "Default" && skinExists(skin)) target.Skin = skin;

        var directories = new List<CatalogDirectory>();
        foreach (var dir in new AppSettings(source).Directories)
        {
            // Launchy's "Utilities" folder is relative to its own program folder.
            if (!Path.IsPathFullyQualified(Environment.ExpandEnvironmentVariables(dir.Path))) continue;
            directories.Add(dir);
        }
        if (source.Contains("directories/size") && directories.Count > 0) target.Directories = directories;

        if (source.GetArray("runner/cmds") is { Count: > 0 } commands) target.Ini.SetArray("runner/cmds", commands);
        if (source.GetArray("weby/sites") is { Count: > 0 } sites)
            target.Ini.SetArray("weby/sites", sites.Select(Modernize));
        foreach (var key in new[] { "useCommaForDecimal", "outputRounding", "copyToClipboard" })
            if (source.Contains("calcy/" + key)) target.Ini.Set("calcy/" + key, source.GetString("calcy/" + key));
        if (source.GetString("WebProxy/hostAddress") is { Length: > 0 } proxy)
        {
            target.ProxyHost = proxy;
            target.ProxyPort = source.GetInt("WebProxy/port");
        }
        return true;
    }

    /// <summary>Replaces the search addresses Launchy shipped with, where the site has moved. Own ones are kept.</summary>
    private static IReadOnlyDictionary<string, string> Modernize(IReadOnlyDictionary<string, string> site)
    {
        string old = site.GetValueOrDefault("query", "");
        string? current = old.Split("://") is [_, var address] ? address switch
        {
            "www.google.com/search?source=launchy&q=%1" => "https://www.google.com/search?q=%1",
            "www.bing.com/search?q=%1" => "https://www.bing.com/search?q=%1",
            "search.yahoo.com/search?p=%1" => "https://search.yahoo.com/search?p=%1",
            "www.weather.com/weather/local/%1" => "https://www.google.com/search?q=weather+%1",
            "www.amazon.com/gp/search?keywords=%1&index=blended" => "https://www.amazon.com/s?k=%1",
            "www.youtube.com/results?search_query=%1" => "https://www.youtube.com/results?search_query=%1",
            "en.wikipedia.org/wiki/Special:Search?search=%1&fulltext=Search" => "https://en.wikipedia.org/wiki/Special:Search?search=%1",
            "dictionary.reference.com/browse/%1" => "https://www.dictionary.com/browse/%1",
            "thesaurus.reference.com/browse/%1" => "https://www.thesaurus.com/browse/%1",
            "www.netflix.com/Search?v1=%1" => "https://www.netflix.com/search?q=%1",
            "search.msdn.microsoft.com/search/default.aspx?siteId=0&tab=0&query=%1" => "https://learn.microsoft.com/en-us/search/?terms=%1",
            "www.imdb.com/find?s=all&q=%1" => "https://www.imdb.com/find/?q=%1",
            "maps.google.com/maps?f=q&hl=en&geocode=&q=%1&ie=UTF8&z=12&iwloc=addr&om=1" => "https://www.google.com/maps/search/%1",
            _ => null,
        } : null;
        return current is null ? site : new Dictionary<string, string>(site) { ["query"] = current };
    }
}
