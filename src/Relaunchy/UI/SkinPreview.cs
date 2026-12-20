// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Sdk;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>Shows what a skin looks like, using the same controls as the launcher itself.</summary>
internal sealed class SkinPreview : Border
{
    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System), Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly CatItem[] Samples =
    [
        new(Windows + @"\regedit.exe", "Registry Editor"), new(Windows + @"\explorer.exe", "File Explorer"), new(System32 + @"\cmd.exe", "Command Prompt"),
        new(System32 + @"\mmc.exe", "Management Console"), new(System32 + @"\charmap.exe", "Character Map"), new(System32 + @"\taskmgr.exe", "Task Manager"),
    ];

    private readonly IconService _icons;
    private readonly Viewbox _box = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };

    public SkinPreview(IconService icons)
    {
        _icons = icons;
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(16);
        ClipToBounds = true;
        // Something like a desktop, because many skins are translucent.
        Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x86, 0xA8), Color.FromRgb(0xA9, 0xC3, 0xD0), 60);
        Child = _box;
        IsHitTestVisible = false;
        Focusable = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Preview of the skin");
    }

    public void Clear() => _box.Child = null;

    public void Show(Skin skin, AppSettings settings)
    {
        var item = Samples[0];
        var surface = new LauncherSurface { Focusable = false };
        surface.Apply(skin);
        surface.Input.Text = "reg";
        surface.Input.Focusable = false;
        surface.SetOutput(item.ShortName, settings.UnderlineMatches ? "reg" : null);
        double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        surface.OutputIcon.Source = _icons.Get(item, (int)Math.Round(surface.IconSize * pixels), skin.OutputIconOnLight, image => surface.OutputIcon.Source = image);

        var list = new SuggestionList();
        list.Configure(skin, _icons, settings.ListStyle, settings.UnderlineMatches, 4);
        list.SetItems(Samples, 0, "reg");
        var place = skin.List.Geometry ?? new Rect(0, skin.WindowSize.Height, skin.WindowSize.Width, 100);
        list.Width = place.Width;
        list.Measure(new Size(place.Width, double.PositiveInfinity));
        Canvas.SetLeft(list, place.X);
        Canvas.SetTop(list, place.Y);

        var all = new Canvas
        {
            Width = Math.Max(skin.WindowSize.Width, place.Right), Height = Math.Max(skin.WindowSize.Height, place.Y + list.DesiredSize.Height),
        };
        all.Children.Add(surface);
        all.Children.Add(list);
        _box.Child = all;
    }
}
