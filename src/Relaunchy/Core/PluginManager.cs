// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>Loads plugins and keeps one that throws from affecting anything else.</summary>
internal sealed class PluginManager(AppSettings settings)
{
    private readonly List<Plugin> _all = [];
    private readonly HashSet<string> _attached = [];
    private volatile Plugin[] _active = [];

    /// <summary>Every plugin found, including those that are switched off.</summary>
    public IReadOnlyList<Plugin> All => _all;
    public IReadOnlyList<Plugin> Active => _active;

    public void Load(IEnumerable<Plugin> builtIn, IEnumerable<string> directories)
    {
        _all.AddRange(builtIn);
        foreach (var dir in directories.Where(Directory.Exists))
            foreach (var dll in Directory.EnumerateFiles(dir, "*.dll", SearchOption.AllDirectories).Order())
                LoadFile(dll);
    }

    private void LoadFile(string dll)
    {
        try
        {
            AssemblyName.GetAssemblyName(dll); // throws for native DLLs such as Launchy's own plugins
            foreach (var type in new PluginLoadContext(dll).LoadFromAssemblyPath(dll).GetExportedTypes())
            {
                if (type.IsAbstract || !typeof(Plugin).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) is null) continue;
                var plugin = (Plugin)Activator.CreateInstance(type)!;
                if (_all.Any(p => p.Id == plugin.Id)) Log.Error($"{dll}: there is a plugin called \"{plugin.Id}\" already");
                else _all.Add(plugin);
            }
        }
        catch (BadImageFormatException) { Log.Info($"{dll} is not a .NET assembly"); }
        catch (Exception e) { Log.Error($"Could not load plugin {dll}", e); }
    }

    /// <summary>Applies the on/off settings. Newly enabled plugins get initialised.</summary>
    public void Refresh(IPluginHost host)
    {
        var active = new List<Plugin>();
        foreach (var plugin in _all.Where(p => settings.IsPluginEnabled(p.Id)))
            if (_attached.Contains(plugin.Id) || Guard(plugin, "Init", () => { plugin.Attach(host); _attached.Add(plugin.Id); })) active.Add(plugin);
        _active = [.. active];
    }

    public void GetLabels(InputList input) { foreach (var p in _active) Guard(p, "GetLabels", () => p.GetLabels(input)); }
    public void GetResults(InputList input, List<CatItem> results) { foreach (var p in _active) Guard(p, "GetResults", () => p.GetResults(input, results)); }
    public void OnShow() { foreach (var p in _active) Guard(p, "OnShow", p.OnShow); }
    public void OnHide() { foreach (var p in _active) Guard(p, "OnHide", p.OnHide); }

    public List<Task<IReadOnlyList<CatItem>>> GetResultsAsync(InputList input, CancellationToken cancel)
    {
        var tasks = new List<Task<IReadOnlyList<CatItem>>>();
        foreach (var p in _active) Guard(p, "GetResultsAsync", () => { if (p.GetResultsAsync(input, cancel) is { } task) tasks.Add(task); });
        return tasks;
    }

    public LaunchAction Launch(InputList input, CatItem item)
    {
        string owner = input[0].Owner.Length > 0 ? input[0].Owner : item.Owner;
        if (_active.FirstOrDefault(p => p.Id == owner) is not { } plugin) return LaunchAction.LaunchItem;
        var action = LaunchAction.Handled;
        Guard(plugin, "Launch", () => action = plugin.Launch(input, item));
        return action;
    }

    private static bool Guard(Plugin plugin, string what, Action action)
    {
        try { action(); return true; }
        catch (Exception e) { Log.Error($"Plugin {plugin.Id}: {what} failed", e); return false; }
    }

    /// <summary>Lets a plugin bring its own libraries while sharing the SDK and WPF with the launcher.</summary>
    private sealed class PluginLoadContext(string dll) : AssemblyLoadContext(Path.GetFileNameWithoutExtension(dll))
    {
        private readonly AssemblyDependencyResolver _resolver = new(dll);

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(Plugin).Assembly.GetName().Name) return typeof(Plugin).Assembly;
            return _resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
        }
    }
}
