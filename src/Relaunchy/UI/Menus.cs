// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Relaunchy.UI;

internal static class Menus
{
    private static readonly Dictionary<string, ResourceDictionary> Themes = [];

    /// <summary>
    /// Makes a menu look like the other menus of Windows 11. To be called right before it opens: loading the theme takes
    /// time that the start of the program can do without, and the user may switch between light and dark.
    /// </summary>
    public static void ApplyTheme(ContextMenu menu)
    {
        string name = SystemParameters.HighContrast ? "Fluent.HC" : IsDark() ? "Fluent.Dark" : "Fluent.Light";
        if (!Themes.TryGetValue(name, out var theme))
            Themes[name] = theme = new ResourceDictionary { Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/{name}.xaml") };
        if (menu.Resources.MergedDictionaries.Contains(theme)) return;
        menu.Resources.MergedDictionaries.Clear();
        menu.Resources.MergedDictionaries.Add(theme);
    }

    private static bool IsDark() => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
