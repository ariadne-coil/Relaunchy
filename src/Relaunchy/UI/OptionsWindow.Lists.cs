// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using Relaunchy.Core;
using Relaunchy.Sdk;

namespace Relaunchy.UI;

internal sealed partial class OptionsWindow
{
    // ---- catalog -----------------------------------------------------------------------------------------------

    private sealed class Folder(CatalogDirectory d)
    {
        public string Path = d.Path, Types = string.Join(", ", d.Types);
        public bool Directories = d.IncludeDirectories, Executables = d.IncludeExecutables;
        public int Depth = d.Depth;
        public CatalogDirectory ToDirectory() => new(Path.Trim(), [.. Types.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)], Directories, Executables, Depth);
        public override string ToString() => Path;
    }

    private static bool Same(CatalogDirectory a, CatalogDirectory b) => a with { Types = b.Types } == b && a.Types.SequenceEqual(b.Types);

    private FrameworkElement CatalogPage()
    {
        var form = new Form();
        form.Section("Programs to include");
        bool hadStore = _settings.IndexStoreApps, hadDesktop = _settings.IndexDesktopApps;
        Bind(form.Check("All installed Microsoft Store apps", hadStore), v => { _rescanNeeded |= v != _settings.IndexStoreApps; _settings.IndexStoreApps = v; });
        Bind(form.Check("Desktop programs from the Start menu's list of all apps (most are in the folders below already)", hadDesktop),
            v => { _rescanNeeded |= v != _settings.IndexDesktopApps; _settings.IndexDesktopApps = v; });

        form.Section("Folders to scan");
        var before = _settings.Directories;
        var folders = new ObservableCollection<Folder>(before.Select(d => new Folder(d)));
        var list = new ListBox { ItemsSource = folders, Height = 150 };
        form.Add(list);

        var details = new Form();
        var path = details.Row("Folder", new TextBox());
        var types = details.Row("File types, such as *.lnk, *.pdf", new TextBox());
        var executables = details.Check("Include programs (.exe, .com, .bat, .cmd)", false);
        var directories = details.Check("Include the names of folders", false);
        var depth = details.Number("Levels of subfolders to scan", 100, 0, 1000);
        bool filling = false;

        void ShowSelected()
        {
            details.IsEnabled = list.SelectedItem is Folder;
            if (list.SelectedItem is not Folder f) return;
            filling = true;
            (path.Text, types.Text, depth.Text) = (f.Path, f.Types, f.Depth.ToString());
            (executables.IsChecked, directories.IsChecked) = (f.Executables, f.Directories);
            filling = false;
        }
        void Read()
        {
            if (filling || list.SelectedItem is not Folder f) return;
            (f.Types, f.Depth) = (types.Text, Form.Value(depth, f.Depth));
            (f.Executables, f.Directories) = (executables.IsChecked == true, directories.IsChecked == true);
            if (f.Path == path.Text) return;
            f.Path = path.Text;
            list.Items.Refresh();
        }
        list.SelectionChanged += (_, _) => ShowSelected();
        foreach (var box in new[] { path, types, depth }) box.TextChanged += (_, _) => Read();
        foreach (var box in new[] { executables, directories }) box.Click += (_, _) => Read();

        void Add(string folder)
        {
            var added = new Folder(new CatalogDirectory(folder, ["*.lnk"], false, true, 100));
            folders.Add(added);
            list.SelectedItem = added;
        }
        form.Add(Form.Buttons(
            Form.Button("Add folder...", () => { var dialog = new OpenFolderDialog { Title = "Add a folder to the catalog", Multiselect = true }; if (dialog.ShowDialog(this) == true) foreach (var f in dialog.FolderNames) Add(f); }),
            Form.Button("Remove", () => { if (list.SelectedItem is not Folder f) return; int i = folders.IndexOf(f); folders.RemoveAt(i); list.SelectedIndex = Math.Min(i, folders.Count - 1); }),
            Form.Button("Standard folders", () => { foreach (var d in AppSettings.DefaultDirectories()) if (!folders.Any(f => f.Path.Equals(d.Path, StringComparison.OrdinalIgnoreCase))) folders.Add(new Folder(d)); })));
        form.Add(details);
        list.SelectedIndex = folders.Count > 0 ? 0 : -1;
        ShowSelected();
        OnSave(() =>
        {
            var now = folders.Where(f => f.Path.Trim().Length > 0).Select(f => f.ToDirectory()).ToList();
            if (now.Count == before.Count && now.Zip(before).All(p => Same(p.First, p.Second))) return;
            _settings.Directories = before = now;
            _rescanNeeded = true;
        });

        form.Section("Updating");
        Bind(form.Number("Scan again every", _settings.RescanMinutes, 0, 1440, "minutes, 0 for never"), _settings.RescanMinutes, v => _settings.RescanMinutes = v);

        var progress = new ProgressBar { Visibility = Visibility.Hidden, Height = 6, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(progress, "Progress of the scan");
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 150, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
        void ShowCount() => count.Text = $"{_app.CatalogCount} items";
        ShowCount();
        void OnProgress(int percent) => Dispatcher.InvokeAsync(() => { progress.Visibility = Visibility.Visible; progress.Value = percent; });
        void OnFinished() => Dispatcher.InvokeAsync(() => { progress.Visibility = Visibility.Hidden; ShowCount(); });
        _app.Builder.Progress += OnProgress;
        _app.Builder.Finished += OnFinished;
        Closed += (_, _) => { _app.Builder.Progress -= OnProgress; _app.Builder.Finished -= OnFinished; };
        var rescan = Form.Button("Rescan now", () => { _rescanNeeded = true; Save(); });

        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(rescan, Dock.Right);
        DockPanel.SetDock(count, Dock.Right);
        foreach (var e in new UIElement[] { rescan, count, progress }) bottom.Children.Add(e);
        var page = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        page.Children.Add(bottom);
        page.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 12, 0) });
        return page;
    }

    // ---- plugins -----------------------------------------------------------------------------------------------

    private FrameworkElement PluginsPage()
    {
        var list = new ListBox { Width = 190, Margin = new Thickness(0, 0, 16, 0) };
        var detail = new ContentControl { IsTabStop = false };
        var pages = new Dictionary<Plugin, FrameworkElement>();
        foreach (var plugin in _app.Plugins.All)
        {
            bool enabled = _settings.IsPluginEnabled(plugin.Id);
            var check = new CheckBox { IsChecked = enabled, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetName(check, $"Use {plugin.Name}");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(check);
            row.Children.Add(new TextBlock { Text = plugin.Name, VerticalAlignment = VerticalAlignment.Center });
            var item = new ListBoxItem { Content = row, Tag = plugin };
            AutomationProperties.SetName(item, plugin.Name);
            list.Items.Add(item);
            OnSave(() =>
            {
                bool now = check.IsChecked == true;
                if (now == enabled) return;
                _settings.SetPluginEnabled(plugin.Id, enabled = now);
                _rescanNeeded = true;
            });
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: Plugin plugin }) return;
            if (!pages.TryGetValue(plugin, out var page)) pages[plugin] = page = PluginPage(plugin);
            detail.Content = page;
        };
        list.SelectedIndex = list.Items.Count > 0 ? 0 : -1;

        var root = new DockPanel();
        DockPanel.SetDock(list, Dock.Left);
        root.Children.Add(list);
        root.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return root;
    }

    private Form PluginPage(Plugin plugin)
    {
        var form = new Form();
        form.Section(plugin.Name);
        form.Text(plugin.Description);
        if (!_app.Plugins.Active.Contains(plugin)) { form.Text("This plugin is switched off. Its options appear here once it is on and you have chosen Apply."); return form; }
        try
        {
            if (plugin.CreateOptions() is not { } options) return form;
            form.Add(options);
            OnSave(() => { plugin.SaveOptions(); plugin.Init(); _rescanNeeded = true; });
        }
        catch (Exception e) { Log.Error($"Options of {plugin.Id}", e); form.Text($"The options of this plugin cannot be shown: {e.Message}"); }
        return form;
    }
}
