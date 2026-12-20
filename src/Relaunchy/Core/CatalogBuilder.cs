// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.IO.Enumeration;
using Relaunchy.Platform;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>Scans the configured folders, the Store apps and the plugins on a background thread.</summary>
internal sealed class CatalogBuilder(AppSettings settings, Catalog catalog, Func<IReadOnlyList<Plugin>> plugins)
{
    private static readonly string[] Executables = [".exe", ".com", ".bat", ".cmd"];
    private readonly Lock _lock = new();
    private bool _running, _again;

    /// <summary>Progress from 0 to 100. Raised on the scanning thread.</summary>
    public event Action<int>? Progress;

    /// <summary>The catalog was replaced. Raised on the scanning thread.</summary>
    public event Action? Finished;

    public bool IsRunning { get { lock (_lock) return _running; } }

    /// <summary>Starts a scan. When one is running already, another follows it to pick up changed settings.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_running) { _again = true; return; }
            _running = true;
        }
        // The shell's folder enumeration needs an STA thread.
        var thread = new Thread(Run) { IsBackground = true, Name = "Catalog", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Run()
    {
        while (true)
        {
            try { catalog.Replace(Scan(CancellationToken.None, p => Progress?.Invoke(p))); }
            catch (Exception e) { Log.Error("Catalog scan failed, keeping the old catalog", e); }
            lock (_lock)
            {
                if (_again) { _again = false; continue; }
                _running = false;
            }
            Finished?.Invoke();
            return;
        }
    }

    /// <summary>Collects all items. One source failing does not lose the others.</summary>
    internal List<CatItem> Scan(CancellationToken cancel, Action<int> progress)
    {
        var items = new List<CatItem>();
        var sources = new List<(string Name, Func<IEnumerable<CatItem>> Get)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in settings.Directories) sources.Add((dir.Path, () => ScanDirectory(dir, seen, cancel)));
        if (settings.IndexStoreApps || settings.IndexDesktopApps) sources.Add(("apps folder", () => ScanApps(cancel)));
        foreach (var plugin in plugins()) sources.Add((plugin.Name, () => plugin.GetCatalog(cancel)));

        progress(0);
        for (int i = 0; i < sources.Count; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int before = items.Count;
            try { foreach (var item in sources[i].Get()) if (item.ShortName.Length > 0) items.Add(item); }
            catch (Exception e) { Log.Error($"Scanning {sources[i].Name} failed", e); }
            Log.Info($"Scanned {sources[i].Name}: {items.Count - before} items in {watch.ElapsedMilliseconds} ms");
            progress(100 * (i + 1) / sources.Count);
        }
        return WithoutTwins(items);
    }

    /// <summary>
    /// Many programs leave the same shortcut in several places, such as the Start menu, its Startup folder and among the
    /// pinned ones. One of them is enough. Only shortcuts that share their name are looked into, which keeps this quick.
    /// </summary>
    internal static List<CatItem> WithoutTwins(List<CatItem> items)
    {
        var twins = new HashSet<CatItem>(ReferenceEqualityComparer.Instance);
        string[] startup = [Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)];
        bool InStartup(CatItem i) => startup.Any(s => s.Length > 0 && i.FullPath.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase));
        var groups = items.Where(i => i.Owner.Length == 0 && i.FullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)).GroupBy(i => i.ShortName, StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (group.Skip(1).FirstOrDefault() is null) continue;
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in group.OrderBy(InStartup))
            {
                var link = Platform.ShellFolders.ReadLink(item.FullPath);
                if (link.Target.Length == 0) continue;
                // Programs often start with other arguments together with Windows, which nobody wants by hand.
                bool twin = InStartup(item) ? kept.Contains(link.Target) : !kept.Add($"{link.Target}|{link.Arguments}");
                kept.Add(link.Target);
                if (twin) twins.Add(item);
            }
        }
        return twins.Count == 0 ? items : [.. items.Where(i => !twins.Contains(i))];
    }

    private IEnumerable<CatItem> ScanApps(CancellationToken cancel)
    {
        var apps = ShellFolders.GetApps(cancel);
        foreach (var app in apps)
        {
            if (!(app.IsPackaged ? settings.IndexStoreApps : settings.IndexDesktopApps)) continue;
            yield return new CatItem(ShellFolders.AppsPrefix + app.AppId, app.Name)
            {
                Detail = app.IsPackaged ? $"Microsoft Store app · {FamilyName(app.Family)}" : "",
            };
        }
        static string FamilyName(string family) => family.LastIndexOf('_') is > 0 and var i ? family[..i] : family;
    }

    internal static IEnumerable<CatItem> ScanDirectory(CatalogDirectory directory, HashSet<string> seen, CancellationToken cancel)
    {
        string root = Environment.ExpandEnvironmentVariables(directory.Path.Trim());
        if (!Path.IsPathFullyQualified(root)) root = Path.Combine(AppContext.BaseDirectory, root);
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root)) yield break;

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var pending = new Stack<(string Path, int Depth)>([(root, directory.Depth)]);
        while (pending.TryPop(out var current) && !cancel.IsCancellationRequested)
        {
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(current.Path).GetFileSystemInfos(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }

            foreach (var entry in entries)
            {
                if (entry.Name.StartsWith('.')) continue;
                if (entry is DirectoryInfo dir)
                {
                    if (current.Depth > 0 && Follow(dir, visited)) pending.Push((dir.FullName, current.Depth - 1));
                    if (directory.IncludeDirectories && seen.Add(dir.FullName)) yield return new CatItem(dir.FullName, dir.Name);
                }
                else if (Wanted(entry, directory) && seen.Add(entry.FullName))
                    yield return new CatItem(entry.FullName, Path.GetFileNameWithoutExtension(entry.Name));
            }
        }
    }

    private static bool Wanted(FileSystemInfo file, CatalogDirectory directory)
    {
        if (file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
        if (directory.IncludeExecutables && Executables.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)) return true;
        foreach (var type in directory.Types)
            if (type.Trim() is { Length: > 0 } t && (t is "*.*" || FileSystemName.MatchesSimpleExpression(t, file.Name))) return true;
        return false;
    }

    /// <summary>Junctions and symbolic links may form loops, so each of their targets is entered once only.</summary>
    private static bool Follow(DirectoryInfo dir, HashSet<string> visited)
    {
        if ((dir.Attributes & FileAttributes.ReparsePoint) == 0) return true;
        try { return visited.Add(dir.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? dir.FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
