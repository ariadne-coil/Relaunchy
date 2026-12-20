// SPDX-License-Identifier: GPL-2.0-or-later
// The behaviour follows LaunchyWidget in Launchy's main.cpp, Copyright (C) 2007-2010 Josh Karlin, Simon Capewell.
using System.IO;
using Relaunchy.Platform;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>What the controller needs from the window. Tests implement it without any UI.</summary>
internal interface ILauncherView
{
    string Text { get; }
    /// <summary>Replaces the input without reporting it back as typing.</summary>
    void SetText(string text, int selectionStart, int selectionLength);
    void ShowOutput(CatItem? item, string highlight);
    bool IsListVisible { get; }
    void ShowList(IReadOnlyList<CatItem> items, int selected, string highlight);
    void HideList();
    /// <summary>Calls <see cref="LauncherController.OnDropTimer"/> later; a negative delay cancels that.</summary>
    void StartDropTimer(int milliseconds);
    void HideLauncher();
    /// <summary>Runs an action on the UI thread, now or later.</summary>
    void Post(Action action);
}

/// <summary>What the controller asks the application to do.</summary>
internal interface ILauncherActions
{
    void Launch(CatItem item, string arguments, bool asAdministrator);
    void Perform(LaunchAction action);
}

/// <summary>Turns keys and text into results and launches. Everything runs on the UI thread.</summary>
internal sealed class LauncherController(AppSettings settings, Catalog catalog, History history, PluginManager plugins,
    ILauncherView view, ILauncherActions actions)
{
    /// <summary>How long a keystroke waits for the disk before its results are delivered later instead.</summary>
    private const int SyncWaitMilliseconds = 40;

    private InputList _input = [];
    private List<CatItem> _results = [];
    private string _highlight = "";
    private string _previousText = "";
    private int _selected;
    private bool _navigated;
    private CancellationTokenSource _cancel = new();
    private int _pendingSearches;
    private Action? _afterSearch;

    public IReadOnlyList<CatItem> Results => _results;
    public InputList Input => _input;
    public int Selected => _selected;
    private bool IsHistoryList => _results.Count > 0 && _results[0].Owner == History.Owner;

    // ---- events from the window --------------------------------------------------------------------------------

    /// <summary>The user changed the text.</summary>
    public void OnTextChanged()
    {
        string text = view.Text;
        // Typing a backslash after part of a folder name completes the name: "C:\prog\" becomes "C:\Program Files\".
        if (text.Length == _previousText.Length + 1 && text[^1] is '\\' or '/' && text.StartsWith(_previousText, StringComparison.Ordinal) &&
            _pendingSearches == 0 && _input.Count > 0 && _input.Last.HasLabel(InputList.FileLabel) && _results.Count > 0 &&
            _results[0].Owner == FileSearch.Owner && !_previousText.EndsWith('\\') && Directory.Exists(_results[0].FullPath))
        {
            CompletePath(_results[0].FullPath);
        }
        Process();
    }

    public void OnTab()
    {
        if (_input.Count == 0 || _results.Count == 0) return;
        ChooseSelected();
        var item = _results[0];
        if (IsHistoryList) { view.SetText(_input.ToText() + InputList.Separator, int.MaxValue, 0); Process(); return; }

        bool isFile = item.Owner == FileSearch.Owner;
        string folder = isFile ? (Directory.Exists(item.FullPath) ? item.FullPath : "") : FolderBehind(item);
        if (folder.Length > 0) CompletePath(folder);
        else if (isFile && !_input.Last.Text.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase))
            view.SetText(_input.ToText(omitLast: true) + item.FullPath, int.MaxValue, 0);
        else
        {
            _input.Last.TopResult = item;
            if (!isFile) _input.Last.Text = item.ShortName;
            view.SetText(_input.ToText() + InputList.Separator, int.MaxValue, 0);
        }
        Process();
    }

    /// <summary>Shift+Tab removes the last segment, folder or word.</summary>
    public void OnBackTab()
    {
        string text = view.Text;
        int cut = text.LastIndexOf(InputList.Separator, StringComparison.Ordinal);
        if (cut >= 0 && cut + InputList.Separator.Length < text.Length) cut += InputList.Separator.Length;
        else if (cut < 0)
        {
            var trimmed = text.TrimEnd('\\', ' ');
            cut = trimmed.LastIndexOf('\\') + 1;
            if (cut == 0) cut = trimmed.LastIndexOf(' ') + 1;
        }
        view.SetText(text[..cut], int.MaxValue, 0);
        Process();
    }

    public void OnEnter(bool asAdministrator = false)
    {
        if (_pendingSearches > 0)
        {
            // The results are still on their way from the disk. Launching the stale ones would start the wrong thing.
            _afterSearch = () => OnEnter(asAdministrator);
            return;
        }
        ChooseSelected();
        view.HideList();
        if (_input.Count == 0 || _input[0].TopResult is not { } item || _results.Count == 0 && _input.Count < 2) return;

        // Launch while the window still has the focus. Windows lets a program hand the focus on only as long as it has it.
        Launch(_input, item, asAdministrator);
        view.HideLauncher();
    }

    /// <returns>True when the list was closed, false when there is nothing left to close but the window.</returns>
    public bool OnEscape()
    {
        _afterSearch = null;
        if (!view.IsListVisible) return false;
        view.HideList();
        return true;
    }

    /// <summary>Moves the selection. The first press opens the list, with the history when nothing is typed.</summary>
    public void OnMove(int delta)
    {
        if (!view.IsListVisible)
        {
            if (delta < 0) return;
            if (view.Text.Length == 0) { _results = history.ToResults(); _highlight = ""; }
            if (_results.Count == 0) return;
            _navigated = true;
            Select(0);
            return;
        }
        int target = Math.Clamp(_selected + delta, 0, _results.Count - 1);
        if (_navigated && target == _selected) return;
        _navigated = true;
        Select(target);
    }

    /// <summary>The user clicked a row.</summary>
    public void OnRowClicked(int index)
    {
        if (index < 0 || index >= _results.Count) return;
        _navigated = true;
        Select(index);
    }

    /// <summary>Shift+Delete forgets a history line or pushes a result down.</summary>
    public void OnDeleteItem()
    {
        if (!view.IsListVisible || _selected >= _results.Count) return;
        var item = _results[_selected];
        if (item.Owner == History.Owner)
        {
            history.RemoveAt((int)item.Tag!);
            _results = history.ToResults();
            if (_results.Count == 0) { Clear(); return; }
            Select(Math.Min(_selected, _results.Count - 1));
            return;
        }
        catalog.Demote(item);
        history.Forget(_input.Count > 0 ? _input.Last.Text : "", item);
        int keep = _selected;
        Process();
        if (view.IsListVisible && _results.Count > 0) Select(Math.Min(keep, _results.Count - 1));
    }

    /// <summary>The delay after the last keystroke is over.</summary>
    public void OnDropTimer()
    {
        if (_results.Count > 0 && view.Text.Length > 0 && !view.IsListVisible) view.ShowList(_results, _selected, _highlight);
    }

    /// <summary>The catalog or the settings changed: search again with what is in the input line.</summary>
    public void Refresh()
    {
        if (view.Text.Length > 0 && !_navigated && !(_input.Count > 0 && _input[0].HasLabel(InputList.HistoryLabel))) Process(openList: false);
    }

    /// <summary>Empties the input line and the output.</summary>
    public void Clear()
    {
        view.SetText("", 0, 0);
        Process();
    }

    // ---- searching ---------------------------------------------------------------------------------------------

    private void Process(bool openList = true)
    {
        string text = view.Text;
        _previousText = text;
        _afterSearch = null;
        _navigated = false;
        _input.Parse(text);
        Search();
        UpdateOutput();

        if (text.Length == 0) { view.StartDropTimer(-1); view.HideList(); }
        else if (!view.IsListVisible && openList)
        {
            if (settings.AutoSuggestDelay == 0) OnDropTimer();
            else view.StartDropTimer(settings.AutoSuggestDelay);
        }
    }

    private void Search()
    {
        _cancel.Cancel();
        _cancel.Dispose();
        _cancel = new CancellationTokenSource();
        _pendingSearches = 0;
        _results = [];
        _highlight = "";
        _selected = 0;
        if (_input.Count == 0) return;

        string text = _input.Last.Text, search = text.ToLowerInvariant();
        _highlight = text;
        if (_input.Count == 1) _results = catalog.Search(search, settings.MaxResults);
        if (_results.Count > 0) _input.Last.TopResult = _results[0];

        plugins.GetLabels(_input);
        plugins.GetResults(_input, _results);
        Sort(search);

        var cancel = _cancel.Token;
        foreach (var task in plugins.GetResultsAsync(_input, cancel)) _ = AddWhenReady(task, cancel);
        if (FileSearch.LooksLikePath(text)) SearchFiles(text, cancel);
    }

    private void Sort(string search)
    {
        _results.Sort((a, b) => Matcher.Compare(a, b, search));
        history.Promote(search, _results);
    }

    private async Task AddWhenReady(Task<IReadOnlyList<CatItem>> task, CancellationToken cancel)
    {
        IReadOnlyList<CatItem> items;
        try { items = await task.ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) { Log.Error("A plugin's background search failed", e); return; }
        view.Post(() =>
        {
            if (cancel.IsCancellationRequested || items.Count == 0 || _navigated) return;
            // These arrive late, so they go below what the user is already looking at.
            foreach (var item in items) if (!_results.Any(r => r.LowName == item.LowName)) _results.Add(item);
            UpdateOutput();
            if (view.IsListVisible) view.ShowList(_results, _selected, _highlight);
        });
    }

    private void SearchFiles(string text, CancellationToken cancel)
    {
        bool hidden = settings.ShowHiddenFiles, network = settings.BrowseNetwork;
        var task = Task.Run(() => FileSearch.Search(text, hidden, network, cancel), cancel);
        bool done = false;
        try { done = task.Wait(SyncWaitMilliseconds); }
        catch (AggregateException e) { Log.Info($"Browsing {text} failed: {e.InnerException?.Message}"); return; }
        if (done) { ApplyFiles(task.Result); return; }

        _pendingSearches++;
        _ = task.ContinueWith(t => view.Post(() =>
        {
            if (cancel.IsCancellationRequested) { _ = t.Exception; return; }
            _pendingSearches--;
            if (t.IsCompletedSuccessfully) { ApplyFiles(t.Result); UpdateOutput(); OnDropTimer(); }
            else Log.Info($"Browsing {text} failed: {t.Exception?.InnerException?.Message}");
            if (_pendingSearches == 0 && _afterSearch is { } next) { _afterSearch = null; next(); }
        }), TaskScheduler.Default);
    }

    private void ApplyFiles(FileSearchResult found)
    {
        if (found.IsPath) _input.Last.Labels.Add(InputList.FileLabel);
        if (found.Items.Count == 0) return;
        _results.InsertRange(0, found.Items);
        _highlight = found.SearchText;
    }

    private void UpdateOutput()
    {
        if (_results.Count == 0)
        {
            // While arguments are typed, keep showing what they are for.
            view.ShowOutput(_input.Count > 1 ? _input[0].TopResult : null, "");
            view.HideList();
            return;
        }
        if (!IsHistoryList) _input.Last.TopResult = _results[0];
        view.ShowOutput(_results[0], _highlight);
        if (view.IsListVisible) view.ShowList(_results, _selected, _highlight);
    }

    // ---- selecting ---------------------------------------------------------------------------------------------

    private void Select(int index)
    {
        _selected = index;
        var item = _results[index];
        view.StartDropTimer(-1);
        view.ShowList(_results, index, _highlight);
        view.ShowOutput(item, _highlight);

        if (item.Owner == History.Owner)
        {
            // Walking through the history recalls each line into the input.
            _input = history.Recall((int)item.Tag!);
            view.SetText(_input.ToText(), 0, int.MaxValue);
            _previousText = view.Text;
        }
        else if (_input.Count > 1 && (_input.Last.HasLabel(InputList.AutoSuggestLabel) || _input.Last.Text.Length == 0))
        {
            // In an empty segment, such as right after Tab, the selected name is filled in.
            _input.Last.Text = item.ShortName;
            _input.Last.Labels.Add(InputList.AutoSuggestLabel);
            _input.Last.TopResult = item;
            string root = _input.ToText(omitLast: true);
            view.SetText(root + item.ShortName, root.Length, item.ShortName.Length);
            _previousText = view.Text;
        }
    }

    /// <summary>Makes the selected row the top result and remembers it for this search text.</summary>
    private void ChooseSelected()
    {
        if (!_navigated || _selected >= _results.Count || IsHistoryList) return;
        var item = _results[_selected];
        if (!_input.Last.HasLabel(InputList.AutoSuggestLabel) && item.Owner != FileSearch.Owner) history.Remember(_input.Last.Text, item);
        _results.RemoveAt(_selected);
        _results.Insert(0, item);
        _selected = 0;
        _navigated = false;
        _input.Last.TopResult = item;
    }

    private void CompletePath(string folder)
    {
        if (!folder.EndsWith('\\')) folder += "\\";
        view.SetText(_input.ToText(omitLast: true) + folder, int.MaxValue, 0);
    }

    /// <summary>For an item that is a folder or a shortcut to one: that folder, so that Tab can browse into it.</summary>
    private static string FolderBehind(CatItem item)
    {
        if (item.Owner.Length > 0 || item.FullPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return "";
        if (Directory.Exists(item.FullPath)) return item.FullPath;
        string target = ShellFolders.ResolveLink(item.FullPath);
        return target.Length > 0 && Directory.Exists(target) ? target : "";
    }

    private void Launch(InputList line, CatItem item, bool asAdministrator)
    {
        string arguments = string.Join(' ', line.Skip(1).Select(s => s.Text)).Trim();
        var action = plugins.Launch(line, item);
        if (action == LaunchAction.LaunchItem) actions.Launch(item, arguments, asAdministrator);
        else if (action != LaunchAction.Handled) actions.Perform(action);
        catalog.IncrementUsage(item);
        history.Add(line);
    }
}
