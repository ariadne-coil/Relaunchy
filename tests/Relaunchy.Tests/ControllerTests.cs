// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using Relaunchy.Core;
using Relaunchy.Plugins;
using Relaunchy.Sdk;

namespace Relaunchy.Tests;

/// <summary>The launcher without its window: keys go in, what would be shown or launched comes out.</summary>
internal sealed class Desk : ILauncherView, ILauncherActions, IPluginHost, IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _posted = new();
    public AppSettings Settings { get; }
    public Catalog Catalog { get; } = new();
    public History History { get; }
    public PluginManager Plugins { get; }
    public LauncherController Controller { get; }
    public List<string> Log { get; } = [];
    public string Output { get; private set; } = "";
    public string[] List { get; private set; } = [];
    public int Selected { get; private set; }
    public int SelectionStart { get; private set; }

    public Desk(params Plugin[] plugins)
    {
        Settings = new AppSettings(new IniFile(Path.Combine(_temp.Path, "t.ini"))) { AutoSuggestDelay = 0 };
        History = new History(Settings);
        Plugins = new PluginManager(Settings);
        Plugins.Load(plugins, []);
        Plugins.Refresh(this);
        Controller = new LauncherController(Settings, Catalog, History, Plugins, this, this);
        Catalog.Replace(new[] { "Notepad", "Notepad++", "Paint", "Calculator" }.Select(n => new CatItem($@"C:\bin\{n}.lnk", n)).Concat(plugins.SelectMany(p => p.GetCatalog(CancellationToken.None))));
    }

    public void Type(string text)
    {
        foreach (char c in text) { Text += c; Controller.OnTextChanged(); }
    }
    public void Replace(string text) { Text = text; Controller.OnTextChanged(); }

    /// <summary>Runs what background work has queued until a condition holds.</summary>
    public void PumpUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < end) if (_posted.TryDequeue(out var action)) action(); else Thread.Sleep(5);
        Check.True(condition(), "the expected result arrived in time");
    }

    public string Text { get; private set; } = "";
    public void SetText(string text, int start, int length) { Text = text; SelectionStart = Math.Min(start, text.Length); }
    public void ShowOutput(CatItem? item, string highlight) => Output = item?.ShortName ?? "";
    public bool IsListVisible { get; private set; }
    public void ShowList(IReadOnlyList<CatItem> items, int selected, string highlight) { IsListVisible = true; List = [.. items.Select(i => i.ShortName)]; Selected = selected; }
    public void HideList() => IsListVisible = false;
    public void StartDropTimer(int milliseconds) { }
    public void HideLauncher() => Log.Add("hide");
    public void Post(Action action) => _posted.Enqueue(action);
    public void Launch(CatItem item, string arguments, bool asAdministrator) => Log.Add($"launch {item.ShortName} [{arguments}]{(asAdministrator ? " admin" : "")}");
    public void Perform(LaunchAction action) => Log.Add(action.ToString());

    IPluginSettings IPluginHost.Settings => Settings.Ini;
    public string DataDirectory => _temp.Path;
    public void Run(string file, string arguments = "", string verb = "") => Log.Add($"run {file}|{arguments}|{verb}");
    public void CopyToClipboard(string text) => Log.Add($"copy {text}");
    public void Notify(string message) => Log.Add($"notify {message}");
    void IPluginHost.Log(string message) { }
    public void Dispose() => _temp.Dispose();
}

internal static class ControllerTests
{
    [Test]
    private static void TypingAndEnterLaunches()
    {
        using var desk = new Desk();
        desk.Type("note");
        Check.Equal("Notepad", desk.Output);
        Check.Sequence(["Notepad", "Notepad++"], desk.List);
        desk.Controller.OnEnter();
        Check.Sequence(["launch Notepad []", "hide"], desk.Log);
        desk.Replace("xyz");
        Check.Equal("", desk.Output);
        desk.Controller.OnEnter();
        Check.Equal(2, desk.Log.Count); // nothing found, nothing launched
    }

    [Test]
    private static void TabAddsArguments()
    {
        using var desk = new Desk();
        desk.Type("pain");
        desk.Controller.OnTab();
        Check.Equal("Paint ► ", desk.Text);
        desk.Type("a.png");
        Check.Equal("Paint", desk.Output);
        desk.Controller.OnEnter(asAdministrator: true);
        Check.Equal("launch Paint [a.png] admin", desk.Log[0]);
    }

    [Test]
    private static void BackTabRemovesOneStep()
    {
        using var desk = new Desk();
        desk.Type("pain");
        desk.Controller.OnTab();
        desk.Type("x");
        desk.Controller.OnBackTab();
        Check.Equal("Paint ► ", desk.Text);
        desk.Controller.OnBackTab();
        Check.Equal("Paint", desk.Text);
        desk.Controller.OnBackTab();
        Check.Equal("", desk.Text);
    }

    [Test]
    private static void PickedItemComesFirstNextTime()
    {
        using var desk = new Desk();
        desk.Type("note");
        desk.Controller.OnMove(1);
        Check.Equal(1, desk.Selected);
        desk.Controller.OnEnter();
        Check.Equal("launch Notepad++ []", desk.Log[0]);
        desk.Replace("note");
        Check.Equal("Notepad++", desk.Output);
        desk.Replace("notep");
        Check.Equal("Notepad++", desk.Output); // launched more often
    }

    [Test]
    private static void HistoryIsWalked()
    {
        using var desk = new Desk();
        desk.Type("pain"); desk.Controller.OnTab(); desk.Type("1"); desk.Controller.OnEnter();
        desk.Replace("calcu"); desk.Controller.OnEnter();
        desk.Replace("");
        desk.Controller.OnMove(1);
        Check.Sequence(["Calculator", "Paint ► 1"], desk.List);
        Check.Equal("calcu", desk.Text);
        desk.Controller.OnMove(1);
        Check.Equal("Paint ► 1", desk.Text);
        desk.Controller.OnEnter();
        Check.Equal("launch Paint [1]", desk.Log[^2]);
        Check.Equal(2, desk.History.Count);

        desk.Replace("");
        desk.Controller.OnMove(1);
        desk.Controller.OnDeleteItem();
        Check.Equal(1, desk.History.Count);

        using var temp = new TempFolder();
        string file = Path.Combine(temp.Path, "h.json");
        desk.History.Save(file);
        var loaded = new History(desk.Settings);
        loaded.Load(file);
        Check.Equal(1, loaded.Count);
    }

    [Test]
    private static void DeletePushesDown()
    {
        using var desk = new Desk();
        desk.Type("note");
        desk.Controller.OnDeleteItem();
        Check.Sequence(["Notepad++", "Notepad"], desk.List);
    }

    [Test]
    private static void PathsComplete()
    {
        using var desk = new Desk(new VerbyPlugin());
        using var temp = new TempFolder();
        temp.File(@"Some Folder\inner.txt");
        desk.Replace(temp.Path + @"\so");
        desk.PumpUntil(() => desk.Output == "Some Folder");
        desk.Controller.OnTab();
        Check.Equal(temp.Path + @"\Some Folder\", desk.Text);
        desk.Type("in");
        desk.PumpUntil(() => desk.Output == "inner.txt");
        desk.Controller.OnTab();
        Check.Equal(temp.Path + @"\Some Folder\inner.txt", desk.Text);
        desk.Controller.OnTab();
        Check.Equal(temp.Path + @"\Some Folder\inner.txt ► ", desk.Text);
        Check.True(desk.List.Contains("Open containing folder"));
        desk.Controller.OnBackTab();
        desk.Replace(temp.Path + @"\so");
        desk.PumpUntil(() => desk.Output == "Some Folder");
        desk.Type(@"\");
        Check.Equal(temp.Path + @"\Some Folder\", desk.Text); // a backslash completes as well
    }

    private sealed class BrokenPlugin : Plugin
    {
        public override string Id => "broken";
        public override string Name => "Broken";
        public override void GetLabels(IReadOnlyList<InputData> input) => throw new InvalidOperationException();
        public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results) => throw new InvalidOperationException();
        public override Task<IReadOnlyList<CatItem>> GetResultsAsync(IReadOnlyList<InputData> input, CancellationToken cancel) =>
            Task.FromException<IReadOnlyList<CatItem>>(new InvalidOperationException());
    }

    [Test]
    private static void BrokenPluginDoesNoHarm()
    {
        using var desk = new Desk(new BrokenPlugin());
        desk.Type("paint");
        Check.Equal("Paint", desk.Output);
    }

    private sealed class SlowPlugin : Plugin
    {
        public override string Id => "slow";
        public override string Name => "Slow";
        public override async Task<IReadOnlyList<CatItem>> GetResultsAsync(IReadOnlyList<InputData> input, CancellationToken cancel)
        {
            string text = input[0].Text;
            await Task.Delay(30, CancellationToken.None);
            return [new CatItem("slow:" + text, "slow " + text, Id)];
        }
    }

    [Test]
    private static void LateResultsOfOldTextAreDropped()
    {
        using var desk = new Desk(new SlowPlugin());
        desk.Type("pai");
        desk.PumpUntil(() => desk.List.Contains("slow pai"));
        Check.Sequence(["Paint", "slow pai"], desk.List);
    }
}
