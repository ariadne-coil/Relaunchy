// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using Relaunchy.Core;
using Relaunchy.Sdk;

namespace Relaunchy.Tests;

internal static class CoreTests
{
    [Test]
    private static void IniKeepsDifficultValues()
    {
        using var temp = new TempFolder();
        string file = Path.Combine(temp.Path, "a.ini");
        string[] values = ["plain", @"C:\Program Files\New folder\x", "a, b; c", "\"quoted\"", " spaces ", "ünï ► 日本語 🚀", "line\nbreak\ttab", "", "100%", "@Invalid()", "#1=2", "x\\"];
        var ini = new IniFile(file);
        for (int i = 0; i < values.Length; i++) ini.Set($"Group/v{i}", values[i]);
        ini.Set("top", "level");
        ini.SetList("Group/list", ["*.lnk", "a,b", "c d"]);
        ini.SetArray("weby/sites", [new Dictionary<string, string> { ["name"] = "Ö", ["query"] = "http://x/?a=1&b=%1" }, new Dictionary<string, string> { ["name"] = "two" }]);
        ini.Save();

        var read = new IniFile(file);
        for (int i = 0; i < values.Length; i++) Check.Equal(values[i], read.GetString($"Group/v{i}"));
        Check.Equal("level", read.GetString("top"));
        Check.Sequence(["*.lnk", "a,b", "c d"], read.GetList("Group/list"));
        var rows = read.GetArray("weby/sites");
        Check.Equal(2, rows.Count);
        Check.Equal("http://x/?a=1&b=%1", rows[0]["query"]);
        Check.Equal("two", rows[1]["name"]);
    }

    private const string LaunchyIni = """
        [%General]
        donateTime=@DateTime(\0\0\0\x10\0\0\0\0\0\0%\x8c\x8d\0\xce\x1c\xa6\0)
        version=250

        [GenOps]
        hotkey=134217760
        skin=Black Glass
        autoSuggestDelay=0
        numviewable=7
        alwayscenter=1
        opaqueness=90

        [directories]
        1\name=C:\\ProgramData\\Microsoft\\Windows\\Start Menu
        1\types=*.lnk, *.url
        1\indexDirs=false
        1\indexExes=true
        1\depth=100
        2\name=Utilities
        2\types=*.lnk
        2\depth=100
        3\name=D:\\T\xf6ols
        3\types=@Invalid()
        3\indexDirs=true
        3\indexExes=false
        3\depth=2
        size=3

        [weby]
        version=2.2
        sites\1\name=Google
        sites\1\query="http://www.google.com/search?source=launchy&q=%1"
        sites\1\default=true
        sites\2\name=Mine
        sites\2\query=http://intranet/find/%1
        sites\size=2

        [runner]
        cmds\1\name=cmd
        cmds\1\file=C:\\Windows\\System32\\cmd.exe
        cmds\1\args=/K $$
        cmds\size=1
        """;

    [Test]
    private static void LaunchySettingsAreImported()
    {
        using var temp = new TempFolder();
        string file = temp.File("launchy.ini", LaunchyIni);
        var settings = new AppSettings(new IniFile(Path.Combine(temp.Path, "new.ini")));
        Check.True(LaunchyImport.Import(file, settings, skin => skin == "Black Glass"));
        Check.Equal("Alt+Space", settings.Hotkey);
        Check.Equal("Black Glass", settings.Skin);
        Check.Equal(7, settings.VisibleResults);
        Check.Equal(1, settings.AlwaysCenter);
        Check.Equal(90, settings.Opacity);
        Check.Equal(2, settings.Directories.Count); // without the folder relative to Launchy's own
        Check.Equal(@"D:\Töols", settings.Directories[1].Path);
        Check.Equal(0, settings.Directories[1].Types.Length);
        Check.Equal(2, settings.Directories[1].Depth);
        Check.Sequence(["*.lnk", "*.url"], settings.Directories[0].Types);
        var sites = settings.Ini.GetArray("weby/sites");
        Check.Equal("https://www.google.com/search?q=%1", sites[0]["query"]);
        Check.Equal("true", sites[0]["default"]);
        Check.Equal("http://intranet/find/%1", sites[1]["query"]);
        Check.Equal("/K $$", settings.Ini.GetArray("runner/cmds")[0]["args"]);
        Check.True(settings.IndexStoreApps);
        Check.Equal(LaunchyIni, File.ReadAllText(file));
    }

    [Test]
    private static void DefaultsAreWhatWasAskedFor()
    {
        using var temp = new TempFolder();
        var settings = new AppSettings(new IniFile(Path.Combine(temp.Path, "none.ini")));
        Check.Equal("CapsLock", settings.Hotkey);
        Check.Equal("Quicksilver", settings.Skin);
        Check.True(settings.IndexStoreApps);
        Check.Equal(3, settings.Directories.Count);
    }

    private static string[] Ranked(string search, params CatItem[] items)
    {
        var catalog = new Catalog();
        catalog.Replace(items);
        return [.. catalog.Search(search, 100).Select(i => i.ShortName)];
    }

    [Test]
    private static void RankingFollowsLaunchy()
    {
        CatItem I(string name, int usage = 0) => new("C:\\" + name, name) { Usage = usage };
        Check.Sequence(["Word", "WordPad", "Password"], Ranked("word", I("Password"), I("WordPad"), I("Word")));
        Check.Sequence(["Firefox"], Ranked("ffx", I("Firefox"), I("Outlook")));
        Check.Sequence(["Notepad++", "Notepad"], Ranked("note", I("Notepad"), I("Notepad++", usage: 3)));
        Check.Sequence(["Notepad", "Notepad++"], Ranked("notepad", I("Notepad"), I("Notepad++", usage: 3))); // an exact name wins
        Check.Sequence(["Paint", "A Paint"], Ranked("paint", I("A Paint", usage: -1), I("Paint")));
        Check.Sequence(Array.Empty<string>(), Ranked("", I("Paint")));
    }

    [Test]
    private static void HighlightPrefersOnePiece()
    {
        string Marks(string name, string search) => string.Concat(Matcher.Highlight(name, search).Select(m => m ? '^' : '.'));
        Check.Equal("....^^^.", Marks("a o Note", "not"));
        Check.Equal("^..^...", Marks("Firefox", "fe"));
        Check.Equal(".......", Marks("Firefox", ""));
    }

    [Test]
    private static void CatalogSurvivesSavingAndRescan()
    {
        using var temp = new TempFolder();
        string file = Path.Combine(temp.Path, "catalog.bin");
        var catalog = new Catalog();
        var item = new CatItem(@"C:\a.lnk", "Äpfel", "own", "res:web") { Detail = "d" };
        catalog.Replace([item, new CatItem(@"C:\b.lnk", "B")]);
        catalog.IncrementUsage(item);
        catalog.IncrementUsage(item);
        catalog.Save(file);

        var loaded = new Catalog();
        Check.True(loaded.Load(file));
        Check.Equal(2, loaded.Count);
        var found = loaded.Search("äpfel", 5).Single();
        Check.Equal(2, found.Usage);
        Check.Equal("own|res:web|d", $"{found.Owner}|{found.Icon}|{found.Detail}");
        loaded.Replace([new CatItem(@"C:\a.lnk", "Äpfel")]);
        Check.Equal(2, loaded.Search("äpfel", 5).Single().Usage);

        File.WriteAllBytes(file, [1, 2, 3]);
        Check.False(new Catalog().Load(file));
    }

    [Test]
    private static void HotkeysParse()
    {
        foreach (var text in new[] { "CapsLock", "Ctrl+Alt+Shift+Win+F12", "Alt+Space", "Ctrl+,", "Win+Numpad5", "Ctrl+;", "Pause", "Key251" })
            Check.Equal(text, Hotkey.Parse(text).ToString());
        Check.Equal("Ctrl+K", Hotkey.Parse(" control + k ").ToString());
        Check.False(Hotkey.Parse("Ctrl+").IsValid);
        Check.False(Hotkey.Parse("Hyper+K").IsValid);
        Check.False(Hotkey.Parse("").IsValid);
        Check.True(Hotkey.Parse("CapsLock").IsToggleKey);
        Check.True(Hotkey.Parse("A").BlocksTyping && Hotkey.Parse("Shift+7").BlocksTyping && Hotkey.Parse("Space").BlocksTyping);
        Check.False(Hotkey.Parse("CapsLock").BlocksTyping || Hotkey.Parse("Ctrl+A").BlocksTyping || Hotkey.Parse("F12").BlocksTyping || Hotkey.Parse("Pause").BlocksTyping);
        Check.Equal("CapsLock", Hotkey.FromQt(16777252).ToString());
        Check.Equal("Alt+Space", Hotkey.FromQt(134217760).ToString());
        Check.Equal("Ctrl+Shift+F1", Hotkey.FromQt(0x04000000 | 0x02000000 | 0x01000030).ToString());
    }

    [Test]
    private static void InputKeepsWhatDidNotChange()
    {
        var input = new InputList();
        input.Parse("google");
        input[0].Labels.Add("x");
        input[0].TopResult = new CatItem("a", "Google");
        input.Parse("google ► cat");
        Check.True(input[0].HasLabel("x") && input[0].TopResult is not null);
        Check.Equal("google ► ", input.ToText(omitLast: true));
        input.Parse("googl ► cat");
        Check.False(input[0].HasLabel("x"));
        input.Parse("");
        Check.Equal(0, input.Count);
    }

    [Test]
    private static void FileSearchBrowses()
    {
        using var temp = new TempFolder();
        temp.File(@"Alpha Folder\one.txt");
        temp.File(@"Beta\two.txt");
        temp.File("alphabet.txt");
        File.SetAttributes(temp.File("alpha hidden.txt"), FileAttributes.Hidden);
        FileSearchResult Find(string text, bool hidden = false) => FileSearch.Search(temp.Path + text, hidden, false, CancellationToken.None);
        Check.Sequence(["Alpha Folder", "alphabet.txt"], Find(@"\alpha").Items.Select(i => i.ShortName));
        Check.Equal(3, Find(@"\alpha", hidden: true).Items.Count);
        Check.Sequence(["two.txt"], Find(@"\Beta\tw").Items.Select(i => i.ShortName));
        Check.Equal(0, Find(@"\missing\x").Items.Count);
        Check.True(FileSearch.LooksLikePath(@"C:\") && FileSearch.LooksLikePath("~") && FileSearch.LooksLikePath(@"\\server"));
        Check.False(FileSearch.LooksLikePath("notepad") || FileSearch.LooksLikePath("https://a.b/c") || FileSearch.LooksLikePath("10/2"));
        Check.True(FileSearch.Search("\\", false, false, CancellationToken.None).Items.Any(i => i.FullPath.StartsWith('C')));
    }

    [Test]
    private static void ScanningRespectsTheSettings()
    {
        using var temp = new TempFolder();
        foreach (var f in new[] { "a.lnk", "b.exe", "c.txt", "desktop.ini", @"sub\d.lnk", @"sub\deep\e.lnk", @".hidden\f.lnk" }) temp.File(f);
        string[] Scan(string[] types, bool dirs, bool exes, int depth) =>
            [.. CatalogBuilder.ScanDirectory(new CatalogDirectory(temp.Path, types, dirs, exes, depth), new(StringComparer.OrdinalIgnoreCase), CancellationToken.None).Select(i => i.ShortName).Order()];
        Check.Sequence(["a", "d", "e"], Scan(["*.lnk"], false, false, 100));
        Check.Sequence(["a", "b", "d"], Scan(["*.lnk"], false, true, 1));
        Check.Sequence(["a", "sub"], Scan(["*.lnk"], true, false, 0));
        Check.Sequence(["a", "b", "c"], Scan(["*.*"], false, false, 0));
        Check.Sequence(Array.Empty<string>(), [.. CatalogBuilder.ScanDirectory(new CatalogDirectory(temp.Path + "x", ["*"], true, true, 1), [], CancellationToken.None).Select(i => i.ShortName)]);
    }

    [Test]
    private static void ScanningSurvivesLoops()
    {
        using var temp = new TempFolder();
        temp.File(@"sub\a.lnk");
        var info = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{temp.Path}\\sub\\loop\" \"{temp.Path}\"") { CreateNoWindow = true, RedirectStandardOutput = true };
        System.Diagnostics.Process.Start(info)!.WaitForExit();
        Check.True(Directory.Exists(Path.Combine(temp.Path, "sub", "loop")));
        var items = CatalogBuilder.ScanDirectory(new CatalogDirectory(temp.Path, ["*.lnk"], false, false, 100), new(StringComparer.OrdinalIgnoreCase), CancellationToken.None).ToList();
        Check.Equal(1, items.Count);
        Directory.Delete(Path.Combine(temp.Path, "sub", "loop"));
    }

    [Test]
    private static void TheSameShortcutAppearsOnce()
    {
        using var temp = new TempFolder();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        CatItem Link(string file, string target, string arguments = "")
        {
            string path = Path.Combine(temp.Path, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = target;
            link.Arguments = arguments;
            link.Save();
            return new CatItem(path, Path.GetFileNameWithoutExtension(path));
        }
        string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe"), cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        CatItem[] all = [Link(@"1\A.lnk", notepad), Link(@"2\a.lnk", notepad), Link(@"3\A.lnk", notepad, "x"), Link(@"4\A.lnk", cmd), Link(@"1\B.lnk", notepad), new(@"C:\A.txt", "A")];
        var left = CatalogBuilder.WithoutTwins([.. all]);
        Check.Sequence([all[0], all[2], all[3], all[4], all[5]], left);
    }

    [Test]
    private static void CommandLineIsUnderstood()
    {
        var c = CommandLine.Parse(["/show", "--profile", "work", "-log", "/data", @"C:\x"]);
        Check.Equal(Platform.StartupCommand.Show, c.Command);
        Check.Equal("work", c.Profile);
        Check.Equal(@"C:\x", c.DataDirectory);
        Check.True(c.Verbose && !c.Help);
        Check.True(CommandLine.Parse(["/what"]).Help);
    }
}
