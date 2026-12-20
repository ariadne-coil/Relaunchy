// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text;
using Relaunchy.Plugins;

namespace Relaunchy.Tests;

internal static class PluginTests
{
    private static string Calculate(string text, bool comma = false) => Calculator.Evaluate(text, comma) is { } v ? Calculator.Format(v, 10, comma) : "none";

    [Test]
    private static void CalculatorCalculates()
    {
        foreach (var (text, result) in new[]
        {
            ("2+2", "4"), ("2+3*4", "14"), ("(2+3)*4", "20"), ("0.1+0.2", "0.3"), ("10/4", "2.5"), ("7%4", "3"), ("2^10", "1024"), ("2^3^2", "512"), ("-2^2", "-4"), ("2^-1", "0.5"),
            ("2 - -3", "5"), ("1,000*2", "2000"), ("sqrt(16)+1", "5"), ("pi", "3.1415926536"), ("0xFF", "255"), ("1e3+1", "1001"), ("2*e", "5.4365636569"), ("1/3", "0.3333333333"),
            ("1.005*1000", "1005"), ("5/0", "∞"), ("1e20*10", "1E+21"), ("log(1000)", "3"), ("9999999*9999999", "99999980000001"),
        }) Check.Equal(result, Calculate(text), text);
        foreach (var text in new[] { "5", "abc", "2+", "(2+3", "7-zip", "1..2+1", "", "e", "c++", "2 3", "foo(3)", new string('(', 5000) + "1", "0/0" }) Check.Equal("none", Calculate(text), text);
        Check.Equal("2,5", Calculate("1,25*2", comma: true));
        Check.Equal("2468", Calculate("1.234*2", comma: true));
    }

    [Test]
    private static void CalcyCopies()
    {
        using var desk = new Desk(new CalcyPlugin());
        desk.Settings.Ini.Set("calcy/useCommaForDecimal", false);
        desk.Plugins.Active[0].Init();
        desk.Type("1.5*3");
        Check.Equal("4.5", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal("copy 4.5", desk.Log[0]);
    }

    [Test]
    private static void RunnerFillsIn()
    {
        using var desk = new Desk(new RunnerPlugin());
        desk.Type("cmd");
        desk.Controller.OnTab();
        desk.Type("ipconfig /all");
        Check.Equal("ipconfig /all", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal(@"run %SystemRoot%\System32\cmd.exe|/K ipconfig /all|", desk.Log[0]);
    }

    [Test]
    private static void VerbyOffersActions()
    {
        using var desk = new Desk(new VerbyPlugin());
        desk.Type("notepad");
        desk.Controller.OnTab();
        Check.Equal("", desk.List[0]);
        Check.True(desk.List.Contains("Run as administrator"));
        desk.Type("admin");
        Check.Equal("admin", desk.List[0]); // plain text stays an argument for the program
        desk.Controller.OnMove(1);
        desk.Controller.OnMove(1);
        Check.Equal("Run as administrator", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal(@"run C:\bin\Notepad.lnk||runas", desk.Log[0]);

        desk.Replace("notepad");
        desk.Controller.OnTab();
        desk.Type("some file.txt");
        desk.Controller.OnEnter();
        Check.Equal("launch Notepad [some file.txt]", desk.Log[^2]);
    }

    [Test]
    private static void VerbyKnowsStoreApps()
    {
        using var desk = new Desk(new VerbyPlugin());
        desk.Catalog.Replace([new(@"shell:AppsFolder\Vendor.App_0123456789abc!Main", "Some App")]);
        desk.Type("some");
        desk.Controller.OnTab();
        Check.Sequence(["", "App settings", "Run as administrator", "Copy app ID to clipboard", "Open installation folder"], desk.List);
        desk.Controller.OnMove(1);
        Check.Equal("Some App ► App settings", desk.Text);
        desk.Controller.OnEnter();
        Check.Equal("run ms-settings:appsfeatures-app?Vendor.App_0123456789abc||", desk.Log[0]);
    }

    [Test]
    private static void ControlyControls()
    {
        using var desk = new Desk(new ControlyPlugin());
        desk.Type("relaunchy");
        desk.Controller.OnTab();
        Check.Sequence(["Options", "Rebuild Catalog", "Exit"], desk.List);
        desk.Type("reb");
        desk.Controller.OnEnter();
        Check.Equal("RebuildCatalog", desk.Log[0]);
    }

    [Test]
    private static void WebySearches()
    {
        Check.Equal("https://x/?q=a%20b%26c", WebyPlugin.Fill("https://x/?q=%1", ["a b&c"]));
        Check.Equal("https://x/one/two%20three", WebyPlugin.Fill("https://x/%1/%2", ["one", "two", "three"]));
        Check.Equal("https://x/%252/b", WebyPlugin.Fill("https://x/%1/%2", ["%2", "b"]));
        Check.Equal("https://x.com", WebyPlugin.Fill("https://x.com/find?q=%1", []));
        Check.Equal("mailto:me@x.com", WebyPlugin.Fill("mailto:%1", ["me@x.com"]));
        Check.Equal("https://x/a%20b", WebyPlugin.Fill("https://x/a%20b", ["ignored"]));

        using var desk = new Desk(new WebyPlugin());
        desk.Type("google");
        desk.Controller.OnTab();
        desk.Type("red cats");
        Check.Equal("red cats", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal("run https://www.google.com/search?q=red%20cats||", desk.Log[0]);
        desk.Replace("google");
        desk.Controller.OnEnter();
        Check.Equal("run https://www.google.com||", desk.Log[^2]);
    }

    [Test]
    private static void WebyKnowsAddresses()
    {
        using var desk = new Desk(new WebyPlugin());
        foreach (var (text, url) in new[]
        {
            ("example.com", "https://example.com"), ("www.x.yz", "https://www.x.yz"), ("http://a/b", "http://a/b"), ("localhost:8080/x", "http://localhost:8080/x"),
            ("192.168.0.1", "http://192.168.0.1"), ("news.bbc.co.uk/a?b=c", "https://news.bbc.co.uk/a?b=c"),
        })
        {
            desk.Replace(text);
            Check.Equal(text, desk.Output);
            desk.Controller.OnEnter();
            Check.Equal($"run {url}||", desk.Log[^2]);
        }
        foreach (var text in new[] { "setup.exe", "test.py", "readme.txt", "notepad", "v1.2", "a.b c.com" }) { desk.Replace(text); Check.Equal("", desk.Output.Replace("Notepad", ""), text); }
    }

    [Test]
    private static void WebyDefaultSearch()
    {
        using var desk = new Desk(new WebyPlugin());
        desk.Type("zzz nothing");
        Check.Equal("", desk.Output); // no site is the default one until the user says so
        desk.Settings.Ini.SetArray("weby/sites", [new Dictionary<string, string> { ["name"] = "Find", ["query"] = "https://f/%1", ["default"] = "true" }]);
        desk.Plugins.Active[0].Init();
        desk.Replace("zzz nothin");
        Check.Equal("Find", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal("run https://f/zzz%20nothin||", desk.Log[0]);
        desk.Replace("pain");
        Check.Equal("Paint", desk.Output);
    }

    [Test]
    private static void ChromiumBookmarksAreRead()
    {
        var marks = Bookmarks.ReadChromium(Encoding.UTF8.GetBytes("""
            {"roots":{"bookmark_bar":{"children":[{"name":"A","type":"url","url":"https://a/"},{"name":"F","type":"folder","children":[{"name":"B","type":"url","url":"http://b/"}]},
            {"name":"js","type":"url","url":"javascript:alert(1)"}]},"other":{"children":[]},"sync_transaction_version":"1"}}
            """));
        Check.Sequence(["A https://a/", "B http://b/"], marks.Select(m => $"{m.Name} {m.Url}"));
    }
}
