// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Windows.Interop;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>The icon in the notification area. It comes back by itself when Explorer restarts.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    private const int WM_TRAY = WM_APP + 200;

    private readonly HwndSource _window;
    private readonly uint _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private readonly IntPtr _icon;
    private string _tip = "";
    private bool _visible;

    public event Action? Clicked;
    public event Action? MenuRequested;
    public IntPtr WindowHandle => _window.Handle;

    public TrayIcon()
    {
        // TaskbarCreated is a broadcast, which message-only windows do not get. So this is an ordinary hidden window.
        _window = new HwndSource(new HwndSourceParameters("Relaunchy.Tray") { WindowStyle = unchecked((int)0x80000000), Width = 0, Height = 0 });
        _window.AddHook(OnMessage);
        PrivateExtractIconsW(Environment.ProcessPath!, 0, 32, 32, out _icon, out _, 1, 0);
    }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (value == _visible) return;
            _visible = value;
            var data = Data();
            Shell_NotifyIconW(value ? NIM_ADD : NIM_DELETE, ref data);
        }
    }

    public string ToolTip { set { _tip = value.Length > 127 ? value[..127] : value; if (_visible) { var data = Data(); Shell_NotifyIconW(NIM_MODIFY, ref data); } } }

    public void ShowMessage(string title, string text)
    {
        // Messages need an icon to come from, even when the user prefers to hide it.
        bool hide = !_visible;
        Visible = true;
        var data = Data();
        data.uFlags |= NIF_INFO;
        data.szInfoTitle = title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        Shell_NotifyIconW(NIM_MODIFY, ref data);
        if (hide) _ = Task.Delay(8000).ContinueWith(_ => _window.Dispatcher.BeginInvoke(() => Visible = false));
    }

    private NOTIFYICONDATAW Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _window.Handle,
        uID = 1,
        uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
        uCallbackMessage = WM_TRAY,
        hIcon = _icon,
        szTip = _tip,
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr OnMessage(IntPtr window, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAY)
        {
            handled = true;
            if ((int)lParam == WM_LBUTTONUP) Clicked?.Invoke();
            else if ((int)lParam == WM_RBUTTONUP) MenuRequested?.Invoke();
        }
        else if (msg == (int)_taskbarCreated && _visible) { _visible = false; Visible = true; }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Visible = false;
        _window.Dispose();
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
    }
}
