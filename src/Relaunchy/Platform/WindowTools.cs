// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>A monitor's usable area in physical pixels, and its scale (1.5 for 150 %).</summary>
internal readonly record struct ScreenArea(IntPtr Handle, RECT Work, double Scale)
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    public static ScreenArea AtMouse() { GetCursorPos(out var pt); return At(pt); }
    public static ScreenArea At(POINT pt) => Of(MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST));

    private static ScreenArea Of(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(monitor, ref info);
        uint dpi = GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 ? x : 96;
        return new ScreenArea(monitor, info.rcWork, dpi / 96.0);
    }
}

internal static class WindowTools
{
    /// <summary>
    /// Gives a window the keyboard focus even when another program is in front. Windows only allows that to the
    /// process that received the last input, and a key seen by a keyboard hook does not count as such.
    /// </summary>
    public static unsafe bool Activate(IntPtr window)
    {
        if (GetForegroundWindow() == window) return true;
        // An empty mouse event, which nobody sees, makes this process the one with the last input.
        var input = new INPUT { type = 0 };
        SendInput(1, &input, sizeof(INPUT));
        SetForegroundWindow(window);
        if (GetForegroundWindow() == window) return true;

        // Otherwise share the input state of the window in front for a moment.
        uint other = GetWindowThreadProcessId(GetForegroundWindow(), out _), own = GetCurrentThreadId();
        bool attached = other != 0 && other != own && AttachThreadInput(own, other, true);
        BringWindowToTop(window);
        SetForegroundWindow(window);
        if (attached) AttachThreadInput(own, other, false);
        return GetForegroundWindow() == window;
    }

    /// <summary>Keeps a window out of the task bar and Alt+Tab, and optionally from ever taking the focus.</summary>
    public static void MakeToolWindow(IntPtr window, bool neverActivate)
    {
        uint style = (uint)GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
        style = (style | (uint)WS_EX_TOOLWINDOW | (neverActivate ? (uint)WS_EX_NOACTIVATE : 0)) & ~(uint)WS_EX_APPWINDOW;
        SetWindowLongPtr(window, GWL_EXSTYLE, (IntPtr)style);
    }

    public static void Move(IntPtr window, int x, int y) => SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    /// <summary>True when a game, video or presentation fills the screen.</summary>
    public static bool IsFullScreenAppActive()
    {
        const int QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
        if (SHQueryUserNotificationState(out int state) == 0 && state is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE) return true;

        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || !GetWindowRect(window, out var rect)) return false;
        var name = new StringBuilder(64);
        GetClassNameW(window, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false; // the desktop itself
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromWindow(window, 2), ref info)) return false;
        var m = info.rcMonitor;
        return rect.Left <= m.Left && rect.Top <= m.Top && rect.Right >= m.Right && rect.Bottom >= m.Bottom;
    }
}
