// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows.Interop;
using Microsoft.Win32;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

[Flags]
internal enum StartupCommand { None = 0, Show = 1, Options = 2, Rescan = 4, ResetPosition = 8, ResetSkin = 16, Exit = 32 }

/// <summary>Makes a second start hand its command to the running instance instead of fighting over the hotkey.</summary>
internal sealed class SingleInstance : IDisposable
{
    private const int WM_COMMAND_LINE = WM_APP + 100;
    private readonly string _name;
    private readonly Mutex _mutex;
    private HwndSource? _window;

    public bool IsFirst { get; }

    /// <param name="scope">Instances with different scopes, such as profiles, run side by side.</param>
    public SingleInstance(string scope)
    {
        _name = "Relaunchy.Instance" + (scope.Length > 0 ? "." + scope : "");
        _mutex = new Mutex(true, @"Local\" + _name, out bool created);
        IsFirst = created;
    }

    public void Listen(Action<StartupCommand> handler)
    {
        _window = new HwndSource(new HwndSourceParameters(_name) { ParentWindow = HWND_MESSAGE, WindowStyle = 0 });
        _window.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (msg == WM_COMMAND_LINE) { handled = true; handler((StartupCommand)(int)wParam); }
            return IntPtr.Zero;
        });
    }

    /// <summary>Passes a command to the running instance. It may still be starting, so this keeps trying for a while.</summary>
    public bool Send(StartupCommand command)
    {
        for (int i = 0; i < 30; i++)
        {
            IntPtr window = FindWindowExW(HWND_MESSAGE, IntPtr.Zero, null, _name);
            if (window != IntPtr.Zero)
            {
                GetWindowThreadProcessId(window, out int pid);
                AllowSetForegroundWindow(pid);
                return PostMessageW(window, WM_COMMAND_LINE, (IntPtr)(int)command, IntPtr.Zero);
            }
            Thread.Sleep(100);
        }
        return false;
    }

    public void Dispose()
    {
        _window?.Dispose();
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}

/// <summary>The "start with Windows" entry of the current user.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", ValueName = "Relaunchy";
    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
