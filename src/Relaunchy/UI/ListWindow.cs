// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Relaunchy.Platform;

namespace Relaunchy.UI;

/// <summary>The drop-down with the suggestions. It never takes the focus, so typing always goes to the input line.</summary>
internal sealed class ListWindow : Window
{
    public SuggestionList List { get; } = new();

    public ListWindow()
    {
        Title = "Relaunchy suggestions";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        UseLayoutRounding = true;
        Content = List;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        WindowTools.MakeToolWindow(handle, neverActivate: true);
        HwndSource.FromHwnd(handle)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            const int MA_NOACTIVATE = 3;
            if (msg != Native.WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true;
            return MA_NOACTIVATE;
        });
    }
}
