// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Relaunchy.Sdk;
using Relaunchy.UI;

namespace Relaunchy.Plugins;

/// <summary>Web sites with search terms ("google ► cats"), typed addresses and the bookmarks of the installed browsers.</summary>
internal sealed partial class WebyPlugin : Plugin
{
    private sealed record Site(string Name, string Query, string Suggest, bool IsDefault);

    private const string DefaultSearchLabel = "weby.default", WebSiteLabel = "weby.site";

    // Endings that are common file name extensions as well, such as .py or .sh, are left out on purpose.
    private const string TopLevelDomains = "com|net|org|edu|gov|mil|int|info|biz|io|dev|app|ai|gg|tv|me|xyz|online|site|tech|cloud|store|shop|blog|wiki|news|" +
        "ac|ar|at|au|be|bg|br|by|ca|ch|cl|cn|co|cz|de|dk|ee|es|eu|fi|fr|gr|hk|hr|hu|id|ie|il|in|is|it|jp|kr|kz|lt|lu|lv|mx|my|nl|no|nz|pe|ph|pk|pt|ro|rs|ru|sa|se|sg|si|sk|th|tr|tw|ua|uk|us|vn|za";

    [GeneratedRegex(@"^\s*((https?|ftp)://\S+|www\.\S+|localhost(:\d+)?(/\S*)?|([a-z0-9-]+\.)+(" + TopLevelDomains + @")(:\d+)?([/?#]\S*)?|(\d{1,3}\.){3}\d{1,3}(:\d+)?(/\S*)?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    private static readonly (string Name, string Query)[] DefaultSites =
    [
        ("Google", "https://www.google.com/search?q=%1"), ("Bing", "https://www.bing.com/search?q=%1"), ("DuckDuckGo", "https://duckduckgo.com/?q=%1"),
        ("Yahoo", "https://search.yahoo.com/search?p=%1"), ("Weather", "https://www.google.com/search?q=weather+%1"), ("Amazon", "https://www.amazon.com/s?k=%1"),
        ("YouTube", "https://www.youtube.com/results?search_query=%1"), ("Wikipedia", "https://en.wikipedia.org/wiki/Special:Search?search=%1"),
        ("Dictionary", "https://www.dictionary.com/browse/%1"), ("Thesaurus", "https://www.thesaurus.com/browse/%1"), ("Netflix", "https://www.netflix.com/search?q=%1"),
        ("Microsoft Learn", "https://learn.microsoft.com/en-us/search/?terms=%1"), ("GitHub", "https://github.com/search?q=%1"), ("E-Mail", "mailto:%1"),
        ("IMDB", "https://www.imdb.com/find/?q=%1"), ("Maps", "https://www.google.com/maps/search/%1"),
    ];

    private volatile List<Site> _sites = [];
    private Regex? _ownAddress;
    private HttpClient? _http;
    private RowEditor? _editor;
    private readonly Dictionary<string, CheckBox> _checks = [];

    public override string Id => "weby";
    public override string Name => "Weby";
    public override string Description => "Web sites, searches and bookmarks. Type a site's name, press Tab and enter what to look for.";

    private static readonly (string Key, string Text, bool Default)[] Switches =
    [
        ("weby/firefox", "Bookmarks of Firefox", true), ("weby/chrome", "Bookmarks of Chrome, Brave and Vivaldi", true), ("weby/edge", "Bookmarks of Edge", true),
        ("weby/ie", "The Favorites folder of Internet Explorer", true),
        ("weby/favicons", "Show the sites' own icons (downloads them from the sites above)", false),
    ];

    private bool IsOn(string key) => Host.Settings.GetBool(key, Switches.First(s => s.Key == key).Default);

    public override void Init()
    {
        if (!Host.Settings.GetBool("weby/configured") && Host.Settings.GetArray("weby/sites").Count == 0)
            Host.Settings.SetArray("weby/sites", DefaultSites.Select(s => new Dictionary<string, string> { ["name"] = s.Name, ["query"] = s.Query }));
        Host.Settings.Set("weby/configured", true);
        _sites = [.. Host.Settings.GetArray("weby/sites").Select(r => new Site(r.GetValueOrDefault("name", ""), r.GetValueOrDefault("query", ""),
            r.GetValueOrDefault("suggest", ""), r.GetValueOrDefault("default", "") is "true" or "1")).Where(s => s.Name.Length > 0 && s.Query.Length > 0)];

        _ownAddress = null;
        if (Host.Settings.GetString("weby/UrlRegExp") is { Length: > 0 } pattern)
            try { _ownAddress = new Regex(pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50)); }
            catch (ArgumentException e) { Host.Log($"weby/UrlRegExp is not a valid expression: {e.Message}"); }

        // Without a setting of its own this uses the proxy Windows is configured with.
        string proxy = Host.Settings.GetString("WebProxy/hostAddress");
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (proxy.Length > 0)
            try { handler.Proxy = new WebProxy(proxy, Host.Settings.GetInt("WebProxy/port", 8080)); }
            catch (Exception e) when (e is UriFormatException or ArgumentException) { Host.Log($"The proxy \"{proxy}\" is not valid: {e.Message}"); }
        _http?.Dispose();
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 Relaunchy");
    }

    // ---- catalog -----------------------------------------------------------------------------------------------

    public override IEnumerable<CatItem> GetCatalog(CancellationToken cancel)
    {
        bool icons = IsOn("weby/favicons");
        foreach (var site in _sites)
            yield return new CatItem("weby:" + site.Name, site.Name, Id, icons ? Favicon(site.Query, cancel) : "res:web") { Detail = site.Query.Replace("%1", "…") };

        foreach (var mark in Bookmarks.All(IsOn("weby/firefox"), IsOn("weby/chrome"), IsOn("weby/edge"), Host.Log))
        {
            if (cancel.IsCancellationRequested) yield break;
            // A bookmark with a keyword takes a search term in place of "%s", so it works like a site.
            yield return mark.Keyword.Length > 0 ? new CatItem("weby-keyword:" + mark.Url, mark.Keyword, Id, "res:web") { Detail = mark.Url.Replace("%s", "…") }
                : new CatItem(mark.Url, mark.Name, "", "res:web");
        }

        string favorites = Environment.GetFolderPath(Environment.SpecialFolder.Favorites);
        if (!IsOn("weby/ie") || !Directory.Exists(favorites)) yield break;
        foreach (var file in Directory.EnumerateFiles(favorites, "*.url", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 }))
            yield return new CatItem(file, Path.GetFileNameWithoutExtension(file), "", "res:web");
    }

    private string Favicon(string query, CancellationToken cancel)
    {
        if (!Uri.TryCreate(query.Replace("%1", ""), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return "res:web";
        string file = Path.Combine(Host.DataDirectory, "weby-icon-cache", string.Concat(uri.Host.Split(Path.GetInvalidFileNameChars())) + ".ico");
        try
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var data = _http!.GetByteArrayAsync($"{uri.Scheme}://{uri.Authority}/favicon.ico", cancel).GetAwaiter().GetResult();
                // Many sites answer with an error page instead of an icon. An empty file keeps from asking again every time.
                bool image = data is [0, 0, 1, 0, ..] or [0x89, (byte)'P', ..] or [(byte)'G', (byte)'I', (byte)'F', ..];
                File.WriteAllBytes(file, image ? data : []);
            }
            return new FileInfo(file).Length > 0 ? file : "res:web";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException) { return "res:web"; }
    }

    // ---- results -----------------------------------------------------------------------------------------------

    private bool LooksLikeAddress(string text)
    {
        if (_ownAddress is null) return Address().IsMatch(text);
        try { return _ownAddress.IsMatch(text); } catch (RegexMatchTimeoutException) { return false; }
    }

    public override void GetLabels(IReadOnlyList<InputData> input)
    {
        if (input.Count == 1 && LooksLikeAddress(input[0].Text)) input[0].Labels.Add(WebSiteLabel);
    }

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        string text = input[^1].Text.Trim();
        input[0].Labels.Remove(DefaultSearchLabel);
        if (text.Length == 0) return;

        if (input.Count == 1)
        {
            if (input[0].HasLabel(WebSiteLabel)) results.Insert(0, new CatItem("weby-address:" + text, text, Id, "res:web") { Detail = "Open this web address", Usage = int.MaxValue });
            else if (results.Count == 0 && !Core.FileSearch.LooksLikePath(text) && _sites.FirstOrDefault(s => s.IsDefault) is { } site)
            {
                input[0].Labels.Add(DefaultSearchLabel);
                results.Add(new CatItem("weby:" + site.Name, site.Name, Id, "res:web") { Detail = $"Search for \"{text}\"" });
            }
        }
        else if (input[0].TopResult is { Owner: "weby" } owner)
            results.Insert(0, new CatItem("weby-term:" + text, input[^1].Text, Id, owner.Icon) { Detail = $"Open {owner.ShortName} with this text", Usage = int.MaxValue });
    }

    /// <summary>Asks the site for suggestions, when it has an address for that. Waits a little for the typing to pause.</summary>
    public override Task<IReadOnlyList<CatItem>>? GetResultsAsync(IReadOnlyList<InputData> input, CancellationToken cancel)
    {
        if (input.Count < 2 || input[0].TopResult is not { Owner: "weby" } owner || input[^1].Text.Trim() is not { Length: > 0 } text) return null;
        if (_sites.FirstOrDefault(s => s.Name == owner.ShortName) is not { Suggest.Length: > 0 } site) return null;
        return Task.Run<IReadOnlyList<CatItem>>(async () =>
        {
            await Task.Delay(150, cancel);
            using var json = JsonDocument.Parse(await _http!.GetStringAsync(site.Suggest.Replace("%1", Uri.EscapeDataString(text)), cancel));
            // ["cat", ["cats", "cat pictures", ...], ...], the format every search engine offers to browsers
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() < 2) return [];
            return [.. json.RootElement[1].EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Take(10)
                .Select(s => new CatItem("weby-term:" + s.GetString(), s.GetString()!, "weby", owner.Icon) { Detail = $"Suggested by {site.Name}" })];
        }, cancel);
    }

    // ---- launching ---------------------------------------------------------------------------------------------

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        bool isDefault = input.Count == 1 && input[0].HasLabel(DefaultSearchLabel);
        // A suggestion that was picked from the list counts, not the few letters that were typed to get it.
        var terms = input.Skip(isDefault ? 0 : 1).Select(s => !isDefault && s.TopResult is { } t && t.FullPath.StartsWith("weby-term:") ? t.ShortName : s.Text)
            .Select(t => t.Trim()).Where(t => t.Length > 0).ToList();

        if (item.FullPath.StartsWith("weby-address:")) Host.Run(WithScheme(item.ShortName.Trim()));
        else if (item.FullPath.StartsWith("weby-keyword:")) Host.Run(Fill(item.FullPath["weby-keyword:".Length..].Replace("%s", "%1"), terms));
        else if (_sites.FirstOrDefault(s => s.Name == item.ShortName) is { } site) Host.Run(Fill(site.Query, terms));
        else Host.Notify($"The site \"{item.ShortName}\" is not set up any more.");
        return LaunchAction.Handled;
    }

    private static string WithScheme(string address) =>
        address.Contains("://") ? address : (Regex.IsMatch(address, @"^(localhost|[\d.]+)([:/]|$)", RegexOptions.IgnoreCase) ? "http://" : "https://") + address;

    /// <summary>Puts the terms in place of %1, %2 and so on. The highest one takes everything that is left.</summary>
    internal static string Fill(string query, IReadOnlyList<string> terms)
    {
        int places = 0;
        while (query.Contains("%" + (places + 1)) && places < 9) places++;
        if (places == 0) return query;
        if (terms.Count == 0)
        {
            // Nothing to search for: open the site's front page.
            var root = Regex.Match(query, "^[a-z]+://[^/?#]*", RegexOptions.IgnoreCase);
            return root.Success ? root.Value : query[..query.IndexOf("%1", StringComparison.Ordinal)];
        }
        bool mail = query.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        return Regex.Replace(query, "%([1-9])", match =>
        {
            int index = match.Groups[1].Value[0] - '1';
            if (index >= places) return match.Value;
            string term = index == places - 1 ? string.Join(' ', terms.Skip(index)) : index < terms.Count ? terms[index] : "";
            return mail ? Uri.EscapeDataString(term).Replace("%40", "@") : Uri.EscapeDataString(term);
        });
    }

    // ---- options -----------------------------------------------------------------------------------------------

    public override FrameworkElement CreateOptions()
    {
        var form = new Form();
        _editor = new RowEditor(Host.Settings.GetArray("weby/sites"),
            [new("Name", "name", 1), new("Address, with %1 for the text", "query", 2.6), new("Address for suggestions (optional)", "suggest", 1.5), new("Default", "default", 0, IsCheck: true)]);
        form.Add(_editor);
        form.Text("The default site is searched when nothing else matches what you type.");
        foreach (var (key, text, _) in Switches) _checks[key] = form.Check(text, IsOn(key));
        return form;
    }

    public override void SaveOptions()
    {
        Host.Settings.SetArray("weby/sites", _editor!.Rows.Where(r => r["name"].Trim().Length > 0));
        foreach (var (key, check) in _checks) Host.Settings.Set(key, check.IsChecked == true);
    }
}
