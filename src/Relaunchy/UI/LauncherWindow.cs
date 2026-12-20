// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Sdk;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>The window with the input line. It is created once and then only shown and hidden.</summary>
internal sealed class LauncherWindow : Window, ILauncherView
{
    private readonly AppSettings _settings;
    private readonly AppPaths _paths;
    private readonly IconService _icons;

    private readonly LauncherSurface _surface = new();
    private readonly TextBox _input;
    private readonly ListWindow _list = new();
    private readonly DispatcherTimer _dropTimer = new(DispatcherPriority.Input), _iconTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };

    private Skin _skin = null!;
    private double _skinPixels = 1;
    private CatItem? _outputItem;
    private bool _settingText, _fadingOut, _placing;
    private IntPtr _handle, _previousWindow;

    public LauncherController Controller { get; set; } = null!;

    /// <summary>The options dialog or a menu is open, so losing the focus must not hide the window.</summary>
    public bool Busy { get; set; }

    public event Action<LaunchAction>? ActionRequested;
    public event Action? Shown, Hidden;

    public LauncherWindow(AppSettings settings, AppPaths paths, IconService icons)
    {
        (_settings, _paths, _icons) = (settings, paths, icons);
        Title = "Relaunchy";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _input = _surface.Input;
        Content = _surface;
        RenderOptions.SetBitmapScalingMode(_list.List, BitmapScalingMode.HighQuality);

        _input.TextChanged += (_, _) => { if (!_settingText) Controller.OnTextChanged(); };
        _input.PreviewKeyDown += OnInputKey;
        _input.PreviewMouseLeftButtonDown += (_, _) => Controller.OnEscape();
        _surface.OptionsButton.Click += () => ActionRequested?.Invoke(LaunchAction.ShowOptions);
        _surface.CloseButton.Click += () => ActionRequested?.Invoke(LaunchAction.Exit);
        _list.List.RowClicked += index => Controller.OnRowClicked(index);
        _list.List.RowActivated += index => { Controller.OnRowClicked(index); Controller.OnEnter(); };
        _dropTimer.Tick += (_, _) => { _dropTimer.Stop(); if (IsVisible) Controller.OnDropTimer(); };
        _iconTimer.Tick += (_, _) => { _iconTimer.Stop(); _surface.OutputIcon.Source = null; };
        Deactivated += (_, _) => OnDeactivated();
        MouseLeftButtonDown += OnMouseDrag;
        BuildMenus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        WindowTools.MakeToolWindow(_handle, neverActivate: false);
        var list = new WindowInteropHelper(_list) { Owner = _handle };
        list.EnsureHandle();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Alt+F4 would destroy the window for good while the program keeps running.
        if (Application.Current is { } app && !app.Dispatcher.HasShutdownStarted) { e.Cancel = true; HideLauncher(restoreFocus: true); }
        base.OnClosing(e);
    }

    // ---- skin --------------------------------------------------------------------------------------------------

    public Skin CurrentSkin => _skin;

    /// <summary>Loads the skin and the display settings. Falls back to the standard skin when the chosen one is broken.</summary>
    public void ApplySkin(double? pixelsPerDip = null)
    {
        double magnify = _settings.SkinScale / 100.0;
        _skinPixels = pixelsPerDip ?? VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _skin = LoadSkin(_skinPixels * magnify);

        var transform = magnify == 1 ? Transform.Identity : new ScaleTransform(magnify, magnify);
        // Hinted text is the sharpest at its natural size, but looks uneven once it is magnified.
        var formatting = magnify == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal;
        _surface.LayoutTransform = transform;
        _list.List.LayoutTransform = transform;
        _list.List.LayoutScale = magnify;
        TextOptions.SetTextFormattingMode(this, formatting);
        TextOptions.SetTextFormattingMode(_list, formatting);

        var size = _skin.WindowSize;
        (Width, Height) = (size.Width * magnify, size.Height * magnify);
        _surface.Apply(_skin);
        _list.List.Configure(_skin, _icons, _settings.ListStyle, _settings.UnderlineMatches, _settings.VisibleResults);

        Topmost = _settings.AlwaysOnTop;
        _list.Topmost = _settings.AlwaysOnTop;
        if (!_fadingOut) SetOpacity(_settings.Opacity / 100.0);
        if (_outputItem is not null) RequestOutputIcon(_outputItem);
        if (IsVisible) Place();
    }

    private Skin LoadSkin(double pixels)
    {
        foreach (var name in new[] { _settings.Skin, AppSettings.DefaultSkin }.Concat(Skin.Names(_paths.SkinDirectories)))
        {
            if (Skin.Find(name, _paths.SkinDirectories) is not { } folder) { Log.Error($"Skin \"{name}\" not found"); continue; }
            try { return Skin.Load(folder, pixels); }
            catch (Exception e) { Log.Error($"Skin \"{name}\" could not be loaded", e); }
        }
        throw new InvalidOperationException("There is no usable skin. Please reinstall Relaunchy.");
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_skin is not null && newDpi.PixelsPerDip != _skinPixels) ApplySkin(newDpi.PixelsPerDip);
    }

    /// <summary>Does the slow parts of showing the window in advance, so that the first time is as quick as any other.</summary>
    public void Prepare()
    {
        new WindowInteropHelper(this).EnsureHandle();
        ApplySkin();
        _surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    // ---- showing and hiding ------------------------------------------------------------------------------------

    public bool IsShown => IsVisible && !_fadingOut;

    public void Toggle()
    {
        bool hasFocus = Native.GetForegroundWindow() == _handle;
        if (!IsShown || !hasFocus) ShowLauncher();
        else if (!_settings.AlwaysShow) HideLauncher(restoreFocus: true);
        else if (Native.IsWindowVisible(_previousWindow)) Native.SetForegroundWindow(_previousWindow);
    }

    public void ShowLauncher()
    {
        if (_handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
        bool wasVisible = IsVisible;
        var foreground = Native.GetForegroundWindow();
        if (foreground != _handle) _previousWindow = foreground;

        _fadingOut = false;
        BeginAnimation(OpacityProperty, null);
        double opacity = _settings.Opacity / 100.0;
        if (!wasVisible)
        {
            Place();
            Opacity = _settings.FadeIn > 0 ? 0 : opacity;
            Show();
            Place();
        }
        if (_settings.FadeIn > 0 && !wasVisible) BeginAnimation(OpacityProperty, new DoubleAnimation(0, opacity, TimeSpan.FromMilliseconds(_settings.FadeIn)));
        else SetOpacity(opacity);

        TakeFocus(retries: 5);
        _input.SelectAll();
        if (!wasVisible) Shown?.Invoke();
    }

    /// <summary>Another program can grab the focus in the same moment, so this checks again a little later.</summary>
    private void TakeFocus(int retries)
    {
        bool active = WindowTools.Activate(_handle);
        Activate();
        Keyboard.Focus(_input);
        if (active) return;
        if (retries == 0) { Log.Info("Windows did not give us the focus"); return; }
        _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(30); if (IsShown && !Busy) TakeFocus(retries - 1); });
    }

    public void HideLauncher() => HideLauncher(restoreFocus: false);

    private void HideLauncher(bool restoreFocus)
    {
        _dropTimer.Stop();
        HideList();
        if (!IsVisible || _fadingOut) return;
        SavePosition();
        if (restoreFocus && Native.GetForegroundWindow() == _handle && Native.IsWindowVisible(_previousWindow)) Native.SetForegroundWindow(_previousWindow);
        if (_settings.AlwaysShow) return;
        if (_settings.FadeOut == 0) { Hide(); Hidden?.Invoke(); return; }

        _fadingOut = true;
        var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(_settings.FadeOut));
        fade.Completed += (_, _) =>
        {
            if (!_fadingOut) return; // shown again in the meantime
            _fadingOut = false;
            Hide();
            Hidden?.Invoke();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    private void SetOpacity(double value)
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = value;
        _list.Opacity = value;
    }

    private void OnDeactivated()
    {
        if (Busy || _fadingOut) return;
        HideList();
        if (_settings.HideOnLostFocus && !_settings.AlwaysShow) HideLauncher(restoreFocus: false);
    }

    /// <summary>Puts the window where the settings want it, always fully on one screen.</summary>
    private void Place()
    {
        if (_placing) return;
        _placing = true;
        try
        {
            bool saved = _settings.PositionX != int.MinValue && _settings.PositionY != int.MinValue;
            Native.GetWindowRect(_handle, out var current);
            int left = saved && !IsVisible ? _settings.PositionX : current.Left, top = saved && !IsVisible ? _settings.PositionY : current.Top;
            var homeArea = saved || IsVisible ? ScreenArea.At(new Native.POINT { X = left + current.Width / 2, Y = top + current.Height / 2 }) : ScreenArea.AtMouse();
            var area = !IsVisible && _settings.FollowMouseScreen ? ScreenArea.AtMouse() : homeArea;

            double pixels = area.Scale * _settings.SkinScale / 100.0;
            int width = (int)Math.Round(_skin.WindowSize.Width * pixels), height = (int)Math.Round(_skin.WindowSize.Height * pixels);
            int x = saved || IsVisible ? left : area.Work.Left + (area.Work.Width - width) / 2;
            int y = saved || IsVisible ? top : area.Work.Top + (area.Work.Height - height) / 2;
            if (area.Handle != homeArea.Handle) { x += area.Work.Left - homeArea.Work.Left; y += area.Work.Top - homeArea.Work.Top; }
            if ((_settings.AlwaysCenter & 1) != 0) x = area.Work.Left + (area.Work.Width - width) / 2;
            if ((_settings.AlwaysCenter & 2) != 0) y = area.Work.Top + (area.Work.Height - height) / 2;
            x = Math.Clamp(x, area.Work.Left, Math.Max(area.Work.Left, area.Work.Right - width));
            y = Math.Clamp(y, area.Work.Top, Math.Max(area.Work.Top, area.Work.Bottom - height));
            WindowTools.Move(_handle, x, y);
            if (area.Scale != _skinPixels) ApplySkin(area.Scale);
        }
        finally { _placing = false; }
    }

    public void SavePosition()
    {
        if (!IsVisible || !Native.GetWindowRect(_handle, out var rect)) return;
        _settings.PositionX = rect.Left;
        _settings.PositionY = rect.Top;
    }

    public void ResetPosition()
    {
        _settings.Ini.Remove("Display/x");
        _settings.Ini.Remove("Display/y");
        _settings.AlwaysCenter = 3;
        if (IsVisible) Place();
    }

    // ---- ILauncherView -----------------------------------------------------------------------------------------

    public string Text => _input.Text;

    public void SetText(string text, int selectionStart, int selectionLength)
    {
        _settingText = true;
        try
        {
            if (_input.Text != text) _input.Text = text;
            int start = Math.Min(selectionStart, text.Length);
            _input.Select(start, Math.Min(selectionLength, text.Length - start));
        }
        finally { _settingText = false; }
    }

    public void ShowOutput(CatItem? item, string highlight)
    {
        if (item is null)
        {
            _outputItem = null;
            _iconTimer.Stop();
            _surface.OutputIcon.Source = null;
            _surface.SetOutput("", null);
            return;
        }
        string name = LauncherSurface.NameOf(item);
        _surface.SetOutput(name, _settings.UnderlineMatches ? highlight : null);
        if (!item.Equals(_outputItem))
            UIElementAutomationPeer.FromElement(_input)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.MostRecent, name, "result");
        _outputItem = item;
        RequestOutputIcon(item);
    }

    private void RequestOutputIcon(CatItem item)
    {
        int size = (int)Math.Round(_surface.IconSize * _skinPixels * _settings.SkinScale / 100.0);
        if (size <= 0) return;
        var icon = _icons.Get(item, size, _skin.OutputIconOnLight, image =>
        {
            if (!item.Equals(_outputItem)) return;
            _iconTimer.Stop();
            _surface.OutputIcon.Source = image;
        });
        if (icon is not null) { _iconTimer.Stop(); _surface.OutputIcon.Source = icon; }
        // Leaving the old icon for a moment looks calmer than a blank between every two letters.
        else if (!_iconTimer.IsEnabled) _iconTimer.Start();
    }

    public bool IsListVisible => _list.IsVisible;

    public void ShowList(IReadOnlyList<CatItem> items, int selected, string highlight)
    {
        if (!IsVisible || _fadingOut || items.Count == 0) return;
        _list.List.SetItems(items, selected, highlight);

        double magnify = _settings.SkinScale / 100.0, pixels = _skinPixels * magnify;
        var box = _skin.List.Geometry ?? new Rect(0, _skin.WindowSize.Height, _skin.WindowSize.Width, 100);
        _list.List.Measure(new Size(box.Width * magnify, double.PositiveInfinity));
        double height = _list.List.DesiredSize.Height;
        (_list.Width, _list.Height) = (box.Width * magnify, height);

        Native.GetWindowRect(_handle, out var main);
        var work = ScreenArea.At(new Native.POINT { X = (main.Left + main.Right) / 2, Y = (main.Top + main.Bottom) / 2 }).Work;
        int x = main.Left + (int)Math.Round(box.X * pixels), y = main.Top + (int)Math.Round(box.Y * pixels), h = (int)Math.Round(height * _skinPixels);
        if (y + h > work.Bottom)
        {
            // No room below: open upwards from the input line when there is more space there.
            int inputTop = main.Top + (int)Math.Round((_skin.Input.Geometry?.Y ?? 0) * pixels);
            y = inputTop > (work.Top + work.Bottom) / 2 ? Math.Max(work.Top, inputTop - h) : Math.Max(work.Top, work.Bottom - h);
        }
        var list = new WindowInteropHelper(_list).Handle;
        WindowTools.Move(list, x, y);
        if (!_list.IsVisible) { _list.Show(); WindowTools.Move(list, x, y); }
    }

    public void HideList()
    {
        _dropTimer.Stop();
        if (_list.IsVisible) _list.Hide();
    }

    public void StartDropTimer(int milliseconds)
    {
        _dropTimer.Stop();
        if (milliseconds < 0) return;
        _dropTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _dropTimer.Start();
    }

    public void Post(Action action) => Dispatcher.InvokeAsync(action, DispatcherPriority.Input);

    public bool IsScanning { set => _surface.Spinner.IsRunning = value; }

    // ---- input -------------------------------------------------------------------------------------------------

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        // While an input method is composing, Enter and the arrow keys belong to it.
        if (e.Key is Key.ImeProcessed or Key.DeadCharProcessed) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        bool shift = modifiers == ModifierKeys.Shift, plain = modifiers == ModifierKeys.None;

        var pressed = new Hotkey((KeyModifiers)(int)modifiers, KeyInterop.VirtualKeyFromKey(key));
        e.Handled = true;
        if (pressed == Hotkey.Parse(_settings.OptionsKey)) { ActionRequested?.Invoke(LaunchAction.ShowOptions); return; }
        if (pressed == Hotkey.Parse(_settings.RescanKey)) { ActionRequested?.Invoke(LaunchAction.RebuildCatalog); return; }
        if (pressed == Hotkey.Parse(_settings.ReloadSkinKey)) { ActionRequested?.Invoke(LaunchAction.ReloadSkin); return; }
        if (pressed == Hotkey.Parse(_settings.RunAsAdminKey)) { Controller.OnEnter(asAdministrator: true); return; }

        bool nothingSelected = _input.SelectionLength == 0;
        int page = _settings.VisibleResults;
        switch (key)
        {
            case Key.Tab when shift: Controller.OnBackTab(); break;
            case Key.Tab when plain: Controller.OnTab(); break;
            case Key.Back when shift: Controller.OnBackTab(); break;
            case Key.Enter: Controller.OnEnter(); break;
            case Key.Escape: if (!Controller.OnEscape()) HideLauncher(restoreFocus: true); break;
            case Key.Down: Controller.OnMove(1); break;
            case Key.Up: Controller.OnMove(-1); break;
            case Key.PageDown: Controller.OnMove(page); break;
            case Key.PageUp: Controller.OnMove(-page); break;
            case Key.Delete when shift && IsListVisible: Controller.OnDeleteItem(); break;
            case Key.Back when plain && nothingSelected && SeparatorAt(_input.CaretIndex - 3): Cut(_input.CaretIndex - 3); break;
            case Key.Delete when plain && nothingSelected && SeparatorAt(_input.CaretIndex): Cut(_input.CaretIndex); break;
            case Key.Left when plain && nothingSelected && SeparatorAt(_input.CaretIndex - 3): _input.CaretIndex -= 3; break;
            case Key.Right when plain && nothingSelected && SeparatorAt(_input.CaretIndex): _input.CaretIndex += 3; break;
            default: e.Handled = false; break;
        }
    }

    // The separator looks like one character to the user, so the keys treat it as one.
    private bool SeparatorAt(int index) => index >= 0 && string.CompareOrdinal(_input.Text, index, InputList.Separator, 0, 3) == 0;

    private void Cut(int index)
    {
        SetText(_input.Text.Remove(index, 3), index, 0);
        Controller.OnTextChanged();
    }

    private void OnMouseDrag(object sender, MouseButtonEventArgs e)
    {
        HideList();
        Keyboard.Focus(_input);
        if (e.ButtonState != MouseButtonState.Pressed || _settings.DragNeedsShift && Keyboard.Modifiers != ModifierKeys.Shift) return;
        DragMove();
        SavePosition();
        Keyboard.Focus(_input);
    }

    private void BuildMenus()
    {
        ContextMenu = new ContextMenu();
        _input.ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => { Menus.ApplyTheme(ContextMenu); Menus.ApplyTheme(_input.ContextMenu); };
        foreach (var (command, name) in new[] { (ApplicationCommands.Cut, "Cu_t"), (ApplicationCommands.Copy, "_Copy"), (ApplicationCommands.Paste, "_Paste") })
            _input.ContextMenu.Items.Add(new MenuItem { Command = command, Header = name });
        _input.ContextMenu.Items.Add(new Separator());
        foreach (var menu in new[] { ContextMenu, _input.ContextMenu })
        {
            Add(menu, "_Rebuild catalog", () => _settings.RescanKey, LaunchAction.RebuildCatalog);
            Add(menu, "Reload _skin", () => _settings.ReloadSkinKey, LaunchAction.ReloadSkin);
            Add(menu, "_Options...", () => _settings.OptionsKey, LaunchAction.ShowOptions);
            menu.Items.Add(new Separator());
            Add(menu, "E_xit", () => "", LaunchAction.Exit);
            menu.Opened += (_, _) => { HideList(); Busy = true; };
            menu.Closed += (_, _) => { Busy = false; if (!IsActive) OnDeactivated(); };
        }

        void Add(ContextMenu menu, string name, Func<string> key, LaunchAction action)
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => ActionRequested?.Invoke(action);
            menu.Opened += (_, _) => item.InputGestureText = Hotkey.Parse(key()).ToDisplayString();
            menu.Items.Add(item);
        }
    }
}
