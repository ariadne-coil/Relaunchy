// SPDX-License-Identifier: GPL-2.0-or-later
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Plugins;
using Relaunchy.Sdk;
using Relaunchy.Skinning;
using Relaunchy.UI;

namespace Relaunchy;

/// <summary>Creates all the parts, connects them and carries out what they ask for.</summary>
internal sealed class App : Application, ILauncherActions, IPluginHost
{
    private readonly CommandLine _command;
    private readonly SingleInstance _instance;
    private readonly Catalog _catalog = new();
    private readonly ProgramLauncher _launcher = new();
    private readonly DispatcherTimer _rescanTimer = new(DispatcherPriority.Background), _saveTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
    private History _history = null!;
    private LauncherWindow _window = null!;
    private LauncherController _controller = null!;
    private OptionsWindow? _options;
    private bool _ready;

    public AppPaths Paths { get; }
    public AppSettings Settings { get; }
    public PluginManager Plugins { get; }
    public CatalogBuilder Builder { get; }
    public IconService Icons { get; }
    public HotkeyManager Hotkeys { get; private set; } = null!;
    public TrayIcon Tray { get; private set; } = null!;
    public int CatalogCount => _catalog.Count;

    /// <summary>Hotkeys from the settings that another program owns.</summary>
    public Hotkey[] TakenHotkeys { get; private set; } = [];

    public static string Version => typeof(App).Assembly.GetName().Version!.ToString(3);

    public App(CommandLine command, SingleInstance instance)
    {
        (_command, _instance) = (command, instance);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Paths = new AppPaths(command.Profile, command.DataDirectory);
        Directory.CreateDirectory(Paths.DataDirectory);
        Log.Verbose = command.Verbose;
        Log.Open(Paths.LogFile);

        bool firstRun = !File.Exists(Paths.IniFile);
        Settings = new AppSettings(new IniFile(Paths.IniFile));
        if (firstRun) ImportLaunchy();
        Plugins = new PluginManager(Settings);
        Builder = new CatalogBuilder(Settings, _catalog, () => Plugins.Active);
        Icons = new IconService(Dispatcher, Glyphs.Find);
        _firstRun = firstRun;
    }

    private readonly bool _firstRun;
    private bool _imported;

    private void ImportLaunchy()
    {
        try { _imported = LaunchyImport.Import(LaunchyImport.DefaultFile, Settings, skin => Skin.Find(skin, Paths.SkinDirectories) is not null); }
        catch (Exception e) { Log.Error("Could not take over the settings of Launchy", e); }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var watch = Stopwatch.StartNew();
        DispatcherUnhandledException += OnUnhandledException;
        Log.Info($"Relaunchy {Version} on {Environment.OSVersion.Version}, settings in {Paths.DataDirectory}");

        bool haveCatalog = _catalog.Load(Paths.CatalogFile);
        _history = new History(Settings);
        _history.Load(Paths.HistoryFile);
        Plugins.Load([new CalcyPlugin(), new ControlyPlugin(), new GCalcPlugin(), new RunnerPlugin(), new VerbyPlugin(), new WebyPlugin()],
            [Path.Combine(Paths.ProgramDirectory, "plugins"), Paths.UserPlugins]);
        Plugins.Refresh(this);

        _window = new LauncherWindow(Settings, Paths, Icons);
        _controller = new LauncherController(Settings, _catalog, _history, Plugins, _window, this);
        _window.Controller = _controller;
        _window.ActionRequested += Perform;
        _window.Shown += Plugins.OnShow;
        _window.Hidden += () => { Plugins.OnHide(); SaveSoon(); };
        _window.Prepare();

        Builder.Progress += percent => Dispatcher.InvokeAsync(() => _window.IsScanning = percent < 100 && Builder.IsRunning);
        Builder.Finished += () => Dispatcher.InvokeAsync(OnCatalogReady);
        _rescanTimer.Tick += (_, _) => Builder.Start();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        _launcher.Failed += message => Notify(message);

        Tray = new TrayIcon();
        Tray.Clicked += () => _window.ShowLauncher();
        Tray.MenuRequested += ShowTrayMenu;

        Hotkeys = new HotkeyManager { ShouldIgnore = () => Settings.IgnoreHotkeyInFullScreen && WindowTools.IsFullScreenAppActive() };
        Hotkeys.Pressed += () => Dispatcher.InvokeAsync(() => _window.Toggle(), DispatcherPriority.Send);
        ApplySettings();
        _instance.Listen(OnCommand);
        _ready = true;

        if (_firstRun) Welcome();
        else if (TakenHotkeys.Length > 0) WarnAboutHotkeys();
        OnCommand(_command.Command);
        if (Settings.AlwaysShow) _window.ShowLauncher();

        // Logging on is busy enough. With a catalog from last time there is no hurry to scan.
        if (!haveCatalog) Builder.Start();
        else if (Settings.RescanMinutes > 0)
        {
            var first = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
            first.Tick += (_, _) => { first.Stop(); Builder.Start(); };
            first.Start();
        }
        Log.Info($"Started in {watch.ElapsedMilliseconds} ms with {_catalog.Count} items");
    }

    private void Welcome()
    {
        Settings.Ini.Set("version", Version);
        Save();
        string key = Hotkey.Parse(Settings.Hotkey).ToDisplayString();
        if (TakenHotkeys.Length > 0) WarnAboutHotkeys();
        else Tray.ShowMessage("Relaunchy is ready", $"Press {key} to open it." + (_imported ? " The settings of your Launchy were taken over." : ""));
        _window.ShowLauncher();
    }

    private void WarnAboutHotkeys() => Tray.ShowMessage("Hotkey not available",
        $"Another program already uses {string.Join(" and ", TakenHotkeys.Select(h => h.ToDisplayString()))}. Click the Relaunchy icon here and choose another key in the options.");

    private void OnCatalogReady()
    {
        _window.IsScanning = Builder.IsRunning;
        Log.Info($"The catalog has {_catalog.Count} items");
        _controller.Refresh();
        var items = _catalog;
        string file = Paths.CatalogFile;
        Task.Run(() => SaveCatalog(items, file));
    }

    private static readonly Lock CatalogFileLock = new();
    private static void SaveCatalog(Catalog catalog, string file)
    {
        try { lock (CatalogFileLock) catalog.Save(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Could not save the catalog", e); }
    }

    // ---- settings ----------------------------------------------------------------------------------------------

    /// <summary>Puts changed settings into effect.</summary>
    public void ApplySettings()
    {
        _window.ApplySkin();
        Hotkey[] wanted = [Hotkey.Parse(Settings.Hotkey), Hotkey.Parse(Settings.Hotkey2)];
        TakenHotkeys = Hotkeys.Set(Settings.IgnoreHotkeyInFullScreen, wanted);
        string key = wanted[0].ToDisplayString();
        Tray.ToolTip = key.Length > 0 ? $"Relaunchy (press {key})" : "Relaunchy";
        // Without any working hotkey the icon is the only way in.
        Tray.Visible = Settings.ShowTrayIcon || TakenHotkeys.Length > 0 || !wanted.Any(h => h.IsValid);
        _rescanTimer.Stop();
        _rescanTimer.Interval = TimeSpan.FromMinutes(Math.Max(1, Settings.RescanMinutes));
        _rescanTimer.IsEnabled = Settings.RescanMinutes > 0;
        Icons.Clear();
        if (_ready) { if (Settings.AlwaysShow) _window.ShowLauncher(); _controller.Refresh(); }
    }

    private void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    public void Save()
    {
        try { Settings.Ini.Save(); _history.Save(Paths.HistoryFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Could not save the settings", e); }
        Catalog catalog = _catalog;
        string file = Paths.CatalogFile;
        if (catalog.Count > 0) Task.Run(() => SaveCatalog(catalog, file));
    }

    /// <summary>Moves the settings to the program folder or back.</summary>
    public void SetPortable(bool portable)
    {
        Paths.SetPortable(portable);
        Settings.Ini.MoveTo(Paths.IniFile);
        Log.Open(Paths.LogFile);
    }

    public void ClearHistory() { _history.Clear(); Save(); _controller.Clear(); }

    // ---- commands ----------------------------------------------------------------------------------------------

    private void OnCommand(StartupCommand command)
    {
        if (command.HasFlag(StartupCommand.Exit)) { Shutdown(); return; }
        if (command.HasFlag(StartupCommand.ResetSkin)) { Settings.Skin = AppSettings.DefaultSkin; Settings.SkinScale = 100; Settings.Opacity = 100; _window.ApplySkin(); }
        if (command.HasFlag(StartupCommand.ResetPosition)) _window.ResetPosition();
        if (command.HasFlag(StartupCommand.Rescan)) Builder.Start();
        if (command.HasFlag(StartupCommand.Show)) _window.ShowLauncher();
        if (command.HasFlag(StartupCommand.Options)) ShowOptions();
    }

    public void Launch(CatItem item, string arguments, bool asAdministrator) => _launcher.Run(item.FullPath, arguments, asAdministrator ? "runas" : "");

    public void Perform(LaunchAction action) => Dispatcher.InvokeAsync(() =>
    {
        switch (action)
        {
            case LaunchAction.ShowOptions: ShowOptions(); break;
            case LaunchAction.RebuildCatalog: Builder.Start(); break;
            case LaunchAction.ReloadSkin: _window.ApplySkin(); _controller.Refresh(); break;
            case LaunchAction.Exit: Shutdown(); break;
        }
    });

    private void ShowOptions()
    {
        _window.HideLauncher();
        if (_options is null)
        {
            _options = new OptionsWindow(this);
            _options.Closed += (_, _) => { _options = null; _window.Busy = false; };
            _options.Show();
        }
        if (_options.WindowState == WindowState.Minimized) _options.WindowState = WindowState.Normal;
        WindowTools.Activate(new System.Windows.Interop.WindowInteropHelper(_options).Handle);
        _options.Activate();
    }

    private void ShowTrayMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        void Add(string text, Action action) { var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add("_Show Relaunchy", () => _window.ShowLauncher());
        Add("_Rebuild catalog", Builder.Start);
        Add("_Options...", ShowOptions);
        menu.Items.Add(new Separator());
        Add("E_xit", Shutdown);
        // Only a menu of the program in front closes when the user clicks elsewhere.
        Native.SetForegroundWindow(Tray.WindowHandle);
        Menus.ApplyTheme(menu);
        menu.IsOpen = true;
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unexpected error", e.Exception);
        // Before everything is set up there is nothing to keep running. Later on, carrying on beats disappearing.
        if (_ready) { e.Handled = true; return; }
        MessageBox.Show($"Relaunchy could not start.\n\n{e.Exception.Message}\n\nDetails are in\n{Paths.LogFile}", "Relaunchy", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(1);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { base.OnSessionEnding(e); SaveNow(); }

    protected override void OnExit(ExitEventArgs e)
    {
        Hotkeys?.Dispose();
        Tray?.Dispose();
        if (_ready) SaveNow();
        Log.Info("Bye");
        base.OnExit(e);
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        _window.SavePosition();
        try { Settings.Ini.Save(); _history.Save(Paths.HistoryFile); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Could not save the settings", e); }
        if (_catalog.Count > 0) SaveCatalog(_catalog, Paths.CatalogFile);
    }

    // ---- IPluginHost -------------------------------------------------------------------------------------------

    IPluginSettings IPluginHost.Settings => Settings.Ini;
    public string DataDirectory => Paths.DataDirectory;
    public void Run(string file, string arguments = "", string verb = "") => _launcher.Run(file, arguments, verb);
    public void Notify(string message) => Dispatcher.InvokeAsync(() => Tray.ShowMessage("Relaunchy", message));
    void IPluginHost.Log(string message) => Log.Info(message);

    public void CopyToClipboard(string text) => Dispatcher.InvokeAsync(async () =>
    {
        // Another program may have the clipboard open for a moment.
        for (int attempt = 0; ; attempt++)
        {
            try { Clipboard.SetDataObject(text, copy: true); return; }
            catch (COMException e) when (attempt < 10) { Log.Info($"Clipboard busy: {e.Message}"); }
            catch (COMException e) { Log.Error("Could not copy to the clipboard", e); return; }
            await Task.Delay(50);
        }
    });
}
