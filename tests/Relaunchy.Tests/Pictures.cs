// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Skinning;
using Relaunchy.UI;

namespace Relaunchy.Tests;

/// <summary>Draws all skins into picture files without showing a window: Relaunchy.Tests.exe --pictures folder [scale]</summary>
internal static class Pictures
{
    public static void Draw(IEnumerable<string> skins, string folder, double scale)
    {
        Directory.CreateDirectory(folder);
        var icons = new IconService(Dispatcher.CurrentDispatcher, Glyphs.Find);
        var settings = new AppSettings(new IniFile(Path.Combine(folder, "none.ini"))) { UnderlineMatches = true };
        foreach (var path in skins)
        {
            var preview = new SkinPreview(icons) { LayoutTransform = new ScaleTransform(scale, scale) };
            preview.Show(Skin.Load(path, scale), settings);
            var host = new System.Windows.Controls.Border { Child = preview };
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            // Icons load in the background.
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            host.UpdateLayout();
            var target = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth), (int)Math.Ceiling(host.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            target.Render(host);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(target) } };
            using var file = File.Create(Path.Combine(folder, Path.GetFileName(path) + ".png"));
            encoder.Save(file);
        }
    }
}
