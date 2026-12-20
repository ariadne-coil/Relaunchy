// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>The options dialog. Nothing changes before OK or Apply, except for what its own buttons do at once.</summary>
internal sealed partial class OptionsWindow : Window
{
    private readonly App _app;
    private readonly AppSettings _settings;
    private readonly List<Action> _save = [];
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };

    public OptionsWindow(App app)
    {
        (_app, _settings) = (app, app.Settings);
        Title = "Relaunchy options";
        (Width, Height, MinWidth, MinHeight) = (860, 680, 640, 460);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = Glyphs.Find("relaunchy");
        ThemeMode = ThemeMode.System;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var tabs = new TabControl { Margin = new Thickness(12, 12, 12, 0) };
        tabs.Items.Add(Page("General", General(), scroll: true));
        tabs.Items.Add(Page("Hotkeys", HotkeysPage(), scroll: true));
        tabs.Items.Add(Page("Skins", SkinsPage(), scroll: false));
        tabs.Items.Add(Page("Catalog", CatalogPage(), scroll: false));
        tabs.Items.Add(Page("Plugins", PluginsPage(), scroll: false));
        tabs.Items.Add(Page("About", About(), scroll: true));

        var ok = Form.Button("OK", () => { if (Save()) Close(); });
        var cancel = Form.Button("Cancel", Close);
        var apply = Form.Button("_Apply", () => Save());
        ok.IsDefault = true;
        cancel.IsCancel = true;
        var buttons = Form.Buttons(ok, cancel, apply);
        var bottom = new DockPanel { Margin = new Thickness(16, 6, 8, 12) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_status);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(tabs);
        Content = root;

        // WPF does this only while the focus is inside of the tabs.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Tab || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? tabs.Items.Count - 1 : 1;
            tabs.SelectedIndex = (tabs.SelectedIndex + step) % tabs.Items.Count;
            (tabs.SelectedItem as TabItem)?.Focus();
            e.Handled = true;
        };
        Loaded += (_, _) => (tabs.SelectedItem as TabItem)?.Focus();
    }

    private static TabItem Page(string title, FrameworkElement content, bool scroll)
    {
        content.Margin = new Thickness(16);
        return new TabItem { Header = title, Content = scroll ? new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } : content };
    }

    /// <summary>Remembers what to do with a control's value on OK.</summary>
    private void OnSave(Action action) => _save.Add(action);

    private void Bind(CheckBox box, Action<bool> set) => OnSave(() => set(box.IsChecked == true));
    private void Bind(TextBox box, int fallback, Action<int> set) => OnSave(() => set(Form.Value(box, fallback)));

    private bool Save()
    {
        try { foreach (var action in _save) action(); }
        catch (Exception e)
        {
            Log.Error("Could not apply the options", e);
            MessageBox.Show(this, e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        _app.Plugins.Refresh(_app);
        _app.ApplySettings();
        _app.Save();
        if (_rescanNeeded) { _rescanNeeded = false; _app.Builder.Start(); }
        _status.Text = "";
        if (_app.TakenHotkeys.Length == 0) return true;
        _status.Text = $"Another program already uses {string.Join(" and ", _app.TakenHotkeys.Select(h => h.ToDisplayString()))}. Please choose another hotkey.";
        return false;
    }

    private bool _rescanNeeded;

    // ---- general -----------------------------------------------------------------------------------------------

    private Form General()
    {
        var form = new Form();
        form.Section("Window");
        Bind(form.Check("Hide when another window gets the focus", _settings.HideOnLostFocus), v => _settings.HideOnLostFocus = v);
        Bind(form.Check("Always on top of other windows", _settings.AlwaysOnTop), v => _settings.AlwaysOnTop = v);
        Bind(form.Check("Always visible", _settings.AlwaysShow), v => _settings.AlwaysShow = v);
        Bind(form.Check("Show an icon in the notification area", _settings.ShowTrayIcon), v => _settings.ShowTrayIcon = v);
        var horizontal = form.Check("Centre horizontally", (_settings.AlwaysCenter & 1) != 0);
        var vertical = form.Check("Centre vertically", (_settings.AlwaysCenter & 2) != 0);
        OnSave(() => _settings.AlwaysCenter = (horizontal.IsChecked == true ? 1 : 0) | (vertical.IsChecked == true ? 2 : 0));
        Bind(form.Check("Open on the screen with the mouse pointer", _settings.FollowMouseScreen), v => _settings.FollowMouseScreen = v);
        Bind(form.Check("Only move the window with the mouse while Shift is held", _settings.DragNeedsShift), v => _settings.DragNeedsShift = v);

        form.Section("Look");
        var size = form.Slide("Size of the skin", _settings.SkinScale, 50, 300, 10, " %");
        OnSave(() => _settings.SkinScale = (int)size.Value);
        var opacity = form.Slide("Opacity", _settings.Opacity, 15, 100, 5, " %");
        OnSave(() => _settings.Opacity = (int)opacity.Value);
        Bind(form.Number("Fade in over", _settings.FadeIn, 0, 2000, "milliseconds"), _settings.FadeIn, v => _settings.FadeIn = v);
        Bind(form.Number("Fade out over", _settings.FadeOut, 0, 2000, "milliseconds"), _settings.FadeOut, v => _settings.FadeOut = v);

        form.Section("Suggestions");
        Bind(form.Number("Open the list after", _settings.AutoSuggestDelay, 0, 10000, "milliseconds"), _settings.AutoSuggestDelay, v => _settings.AutoSuggestDelay = v);
        Bind(form.Number("Rows visible at once", _settings.VisibleResults, 1, 40), _settings.VisibleResults, v => _settings.VisibleResults = v);
        Bind(form.Number("Number of suggestions", _settings.MaxResults, 1, 500), _settings.MaxResults, v => _settings.MaxResults = v);
        var style = form.Choice("Show in the list", (int)_settings.ListStyle, "Name and path, large icons", "Path, small icons", "Name, small icons");
        OnSave(() => _settings.ListStyle = (ListStyle)style.SelectedIndex);
        Bind(form.Check("Underline the letters that match", _settings.UnderlineMatches), v => _settings.UnderlineMatches = v);

        form.Section("History");
        Bind(form.Number("Remember this many launches", _settings.MaxHistory, 0, 500), _settings.MaxHistory, v => _settings.MaxHistory = v);
        form.Add(Form.Buttons(Form.Button("Clear history", () => { _app.ClearHistory(); _status.Text = "The history is empty now."; })));

        form.Section("Browsing files");
        Bind(form.Check("Show hidden files and folders", _settings.ShowHiddenFiles), v => _settings.ShowHiddenFiles = v);
        Bind(form.Check(@"Browse the network with \\server\share", _settings.BrowseNetwork), v => _settings.BrowseNetwork = v);

        form.Section("System");
        bool autostart = Autostart.IsEnabled;
        Bind(form.Check("Start Relaunchy when you sign in to Windows", autostart), v => { if (v != autostart) Autostart.IsEnabled = autostart = v; });
        Bind(form.Check("Portable mode: keep the settings in the program's folder", _app.Paths.IsPortable), v =>
        {
            if (v == _app.Paths.IsPortable) return;
            _app.Save();
            _app.SetPortable(v);
        });
        var host = form.Row("Proxy for Weby", new TextBox { Text = _settings.ProxyHost, Width = 220 }, "empty to use the one set in Windows");
        OnSave(() => _settings.ProxyHost = host.Text.Trim());
        Bind(form.Number("Port of the proxy", _settings.ProxyPort, 0, 65535), _settings.ProxyPort, v => _settings.ProxyPort = v);
        return form;
    }

    // ---- hotkeys -----------------------------------------------------------------------------------------------

    private Form HotkeysPage()
    {
        var form = new Form();
        form.Section("Everywhere in Windows");
        var first = form.Row("Open Relaunchy", new HotkeyBox(_app.Hotkeys, Hotkey.Parse(_settings.Hotkey)));
        var second = form.Row("A second key for the same", new HotkeyBox(_app.Hotkeys, Hotkey.Parse(_settings.Hotkey2)));
        var note = form.Text("");
        void Describe()
        {
            var keys = new[] { first.Value, second.Value };
            note.Text = keys.FirstOrDefault(k => k.BlocksTyping) is { IsValid: true } typing ? $"Careful: with {typing.ToDisplayString()} as hotkey you cannot use that key in any other program."
                : keys.FirstOrDefault(k => k.IsToggleKey && k.Modifiers == 0) is { IsValid: true } toggle
                    ? $"{toggle.ToDisplayString()} will open Relaunchy instead of switching its light on and off. Shift + {toggle.ToDisplayString()} still does that."
                    : "Click a box and press the keys you want. Backspace clears it.";
        }
        first.Changed += Describe;
        second.Changed += Describe;
        Describe();
        OnSave(() => { _settings.Hotkey = first.Value.ToString(); _settings.Hotkey2 = second.Value.ToString(); });
        Bind(form.Check("Leave the hotkeys alone while a game or video fills the screen", _settings.IgnoreHotkeyInFullScreen), v => _settings.IgnoreHotkeyInFullScreen = v);

        form.Section("While Relaunchy is open");
        Key("Options", _settings.OptionsKey, v => _settings.OptionsKey = v);
        Key("Rebuild the catalog", _settings.RescanKey, v => _settings.RescanKey = v);
        Key("Reload the skin", _settings.ReloadSkinKey, v => _settings.ReloadSkinKey = v);
        Key("Launch as administrator", _settings.RunAsAdminKey, v => _settings.RunAsAdminKey = v);
        void Key(string label, string value, Action<string> set)
        {
            var box = form.Row(label, new HotkeyBox(_app.Hotkeys, Hotkey.Parse(value)));
            OnSave(() => set(box.Value.ToString()));
        }

        form.Section("Keys that are always the same");
        foreach (var (keys, meaning) in new[]
        {
            ("Enter", "Launch"), ("Tab", "Add text or an action for the item, or complete a folder name"), ("Shift + Tab", "Go back one step"),
            ("Down, Up", "Open the list and move in it. With nothing typed it shows the history"), ("Shift + Delete", "Push the selected item down, or remove it from the history"), ("Esc", "Close"),
        }) form.Row(keys, new TextBlock { Text = meaning, TextWrapping = TextWrapping.Wrap });
        return form;
    }

    // ---- skins -------------------------------------------------------------------------------------------------

    private FrameworkElement SkinsPage()
    {
        var list = new ListBox { Width = 190, Margin = new Thickness(0, 0, 16, 0) };
        var title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold };
        var author = new TextBlock { Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) };
        var preview = new SkinPreview(_app.Icons);

        void Fill(string select)
        {
            list.ItemsSource = Skin.Names(_app.Paths.SkinDirectories);
            list.SelectedItem = list.Items.Cast<string>().FirstOrDefault(n => n.Equals(select, StringComparison.OrdinalIgnoreCase)) ?? list.Items.Cast<string>().FirstOrDefault();
            if (list.SelectedItem is not null) list.ScrollIntoView(list.SelectedItem);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not string name || Skin.Find(name, _app.Paths.SkinDirectories) is not { } folder) return;
            title.Text = name;
            try
            {
                var skin = Skin.Load(folder, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                author.Text = skin.Author;
                preview.Show(skin, _settings);
            }
            catch (Exception e) { Log.Error($"Preview of {name}", e); author.Text = $"This skin cannot be shown: {e.Message}"; preview.Clear(); }
        };
        Loaded += (_, _) => Fill(_settings.Skin);
        OnSave(() => { if (list.SelectedItem is string name) _settings.Skin = name; });

        var buttons = Form.Buttons(
            Form.Button("Install...", () =>
            {
                var dialog = new OpenFileDialog { Title = "Install a Launchy skin", Filter = "Skins (*.zip)|*.zip|All files|*.*" };
                if (dialog.ShowDialog(this) != true) return;
                try { Fill(Skin.Install(dialog.FileName, _app.Paths.UserSkins)); _status.Text = "The skin is installed. Choose OK to use it."; }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { MessageBox.Show(this, e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
            }),
            Form.Button("Open skins folder", () => { Directory.CreateDirectory(_app.Paths.UserSkins); _app.Run(_app.Paths.UserSkins); }));

        var right = new DockPanel();
        foreach (var top in new[] { title, author }) { DockPanel.SetDock(top, Dock.Top); right.Children.Add(top); }
        DockPanel.SetDock(buttons, Dock.Bottom);
        right.Children.Add(buttons);
        right.Children.Add(preview);
        var page = new DockPanel();
        DockPanel.SetDock(list, Dock.Left);
        page.Children.Add(list);
        page.Children.Add(right);
        return page;
    }

    // ---- about -------------------------------------------------------------------------------------------------

    private Form About()
    {
        var form = new Form();
        form.Add(new Image { Source = Glyphs.Find("relaunchy"), Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left });
        form.Section($"Relaunchy {App.Version}");
        form.Text("The open source keystroke launcher, in the spirit of Launchy 2.5 and made for today's Windows.");
        form.Text("Relaunchy is free software under the GNU General Public License, version 2 or later. It comes with no warranty. The behaviour follows Launchy by Josh Karlin, Simon Capewell and contributors, whose source was published under the same license.");
        form.Text($"Settings: {_app.Paths.DataDirectory}");
        form.Add(Form.Buttons(
            Form.Button("Open settings folder", () => _app.Run(_app.Paths.DataDirectory)),
            Form.Button("Open plugins folder", () => { Directory.CreateDirectory(_app.Paths.UserPlugins); _app.Run(_app.Paths.UserPlugins); }),
            Form.Button("Show log", () => { if (File.Exists(_app.Paths.LogFile)) _app.Run("notepad.exe", $"\"{_app.Paths.LogFile}\""); else _status.Text = "There is no log, because nothing has gone wrong so far."; })));
        return form;
    }
}
