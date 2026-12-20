// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;

namespace Relaunchy.Sdk;

/// <summary>What Relaunchy should do after a plugin's Launch returns.</summary>
public enum LaunchAction
{
    /// <summary>The plugin did the work.</summary>
    Handled,
    /// <summary>Launch the first segment's item normally, passing the other segments as arguments.</summary>
    LaunchItem,
    ShowOptions,
    RebuildCatalog,
    ReloadSkin,
    Exit,
}

/// <summary>Services Relaunchy offers to plugins.</summary>
public interface IPluginHost
{
    /// <summary>Settings stored in relaunchy.ini. Use keys like "myplugin/colour".</summary>
    IPluginSettings Settings { get; }

    /// <summary>The per-user folder holding the settings, for caches and the like.</summary>
    string DataDirectory { get; }

    /// <summary>Starts a program, document or URL without blocking the launcher.</summary>
    /// <param name="file">Path, URL or shell: name.</param>
    /// <param name="arguments">Command line arguments.</param>
    /// <param name="verb">Shell verb such as "runas" or "properties". Empty for the default one.</param>
    void Run(string file, string arguments = "", string verb = "");

    void CopyToClipboard(string text);

    /// <summary>Shows a short notification.</summary>
    void Notify(string message);

    void Log(string message);
}

/// <summary>Typed access to the ini file.</summary>
public interface IPluginSettings
{
    string GetString(string key, string fallback = "");
    int GetInt(string key, int fallback = 0);
    bool GetBool(string key, bool fallback = false);
    void Set(string key, string value);
    void Set(string key, int value);
    void Set(string key, bool value);

    /// <summary>Reads a list of records, stored as "key\1\field=...", "key\size=n".</summary>
    IReadOnlyList<IReadOnlyDictionary<string, string>> GetArray(string key);
    void SetArray(string key, IEnumerable<IReadOnlyDictionary<string, string>> rows);
    void Remove(string key);
}

/// <summary>
/// Base class for plugins. Put the compiled DLL in the "plugins" folder; every public, non-abstract
/// subclass with a parameterless constructor is loaded.
/// </summary>
/// <remarks>
/// GetCatalog runs on a background thread. GetLabels and GetResults run on the UI thread for every keystroke, so
/// they must be quick; use GetResultsAsync for anything that touches the network.
/// </remarks>
public abstract class Plugin
{
    protected IPluginHost Host { get; private set; } = null!;

    /// <summary>Short unique lower-case id, such as "calcy".</summary>
    public abstract string Id { get; }
    public abstract string Name { get; }
    public virtual string Description => "";

    public void Attach(IPluginHost host)
    {
        Host = host;
        Init();
    }

    /// <summary>Called once at start-up and again after the plugin's options were changed.</summary>
    public virtual void Init() { }

    /// <summary>Items to add to the catalog. Called on every scan, on a background thread.</summary>
    public virtual IEnumerable<CatItem> GetCatalog(CancellationToken cancel) => [];

    /// <summary>Attach labels to the input before results are collected.</summary>
    public virtual void GetLabels(IReadOnlyList<InputData> input) { }

    /// <summary>Add results that depend on what is being typed.</summary>
    public virtual void GetResults(IReadOnlyList<InputData> input, List<CatItem> results) { }

    /// <summary>Results that take time. Return null when there is nothing to look up.</summary>
    public virtual Task<IReadOnlyList<CatItem>>? GetResultsAsync(IReadOnlyList<InputData> input, CancellationToken cancel) => null;

    /// <summary>Launch an item this plugin owns. <paramref name="item"/> is the first segment's item.</summary>
    public virtual LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item) => LaunchAction.LaunchItem;

    /// <summary>A control for the Options dialog, or null when the plugin has no options.</summary>
    public virtual FrameworkElement? CreateOptions() => null;

    /// <summary>The Options dialog was confirmed: read the values back from the control and store them.</summary>
    public virtual void SaveOptions() { }

    public virtual void OnShow() { }
    public virtual void OnHide() { }
}
