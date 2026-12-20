// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Relaunchy.Platform;
using Relaunchy.Skinning;

namespace Relaunchy.Tests;

internal static class SkinTests
{
    private static string BundledSkins => Path.Combine(AppContext.BaseDirectory, "skins");

    /// <summary>More skins to try, such as those of Launchy itself, which are not part of this repository.</summary>
    public static IEnumerable<string> AllSkins() => new[] { BundledSkins, Environment.GetEnvironmentVariable("RELAUNCHY_TEST_SKINS") ?? "" }
        .Where(Directory.Exists).SelectMany(Directory.GetDirectories);

    [Test]
    private static void EverySkinLoads()
    {
        int count = 0;
        foreach (var folder in AllSkins())
            foreach (double scale in new[] { 1, 1.5, 2, 3 })
            {
                var skin = Skin.Load(folder, scale);
                string name = $"{skin.Name} at {scale}";
                Check.True(skin.WindowSize is { Width: > 100, Height: > 30 }, name + " has a size");
                Check.True(skin.Input.Geometry is { Width: > 50, Height: > 8 }, name + " has an input line");
                Check.True(skin.Output.Geometry is { Width: > 50 }, name + " has an output line");
                Check.True(skin.List.Geometry is { Width: > 50 }, name + " has a list");
                Check.True(skin.List.Foreground is not null && skin.SelectedItem.Foreground is not null, name + " has colours");
                count++;
            }
        Check.True(count >= 12);
    }

    [Test]
    private static void HighDpiPicturesKeepTheSize()
    {
        foreach (double scale in new[] { 1, 1.25, 2, 3 })
        {
            var skin = Skin.Load(Path.Combine(BundledSkins, "Quicksilver"), scale);
            Check.Equal(new Size(260, 100), new Size(Math.Round(skin.WindowSize.Width), Math.Round(skin.WindowSize.Height)));
            Check.Equal(scale > 2 ? 780 : scale > 1 ? 520 : 260, ((BitmapSource)skin.Frame!).PixelWidth);
        }
    }

    [Test]
    private static void StyleSheetsFollowQt()
    {
        using var temp = new TempFolder();
        temp.File(@"S\style.qss", """
            /* comment { with braces } */
            QWidget { color: #112233; }
            #input { font: bold 10pt "Courier New", Arial; background-color: rgba(255, 0, 0, 50%); border: 2px solid rgb(1,2,3); border-radius: 4px; padding: 1px 2px 3px 4px;
                     qproperty-alignment: 'AlignRight | AlignBottom'; qproperty-geometry: rect(1, 2, 300, 40); }
            #output { qproperty-geometry: rect(5 6 200 20); background: qlineargradient(x1:0, y1:0, x2:0, y2:1, stop:0 white, stop: 1 black); color: hsv(120, 255, 255) }
            #alternatives { background-color: #fff; color: black; qproperty-geometry: rect(0 50 300 100); }
            #alternatives::item:selected, #nothing { background-color: navy; color: yellow; }
            #launchy { qproperty-geometry: rect(0 0 400 60); }
            #broken { color: ; nonsense }
            """);
        var skin = Skin.Load(Path.Combine(temp.Path, "S"), 1);
        Check.Equal(new Size(400, 60), skin.WindowSize);
        Check.Equal(new Rect(1, 2, 300, 40), skin.Input.Geometry!.Value);
        Check.Equal("#7FFF0000", skin.Input.Background!.ToString());
        Check.Equal("#FF112233", skin.Input.Foreground!.ToString());
        Check.Equal(FontWeights.Bold, skin.Input.FontWeight!.Value);
        Check.Equal(10 * 96 / 72.0, skin.Input.FontSize!.Value);
        Check.Equal(new Thickness(4, 1, 2, 3), skin.Input.Padding);
        Check.Equal(new Thickness(2), skin.Input.BorderThickness);
        Check.Equal(4.0, skin.Input.Radius);
        Check.Equal(HorizontalAlignment.Right, skin.Input.Horizontal!.Value);
        Check.Equal(VerticalAlignment.Bottom, skin.Input.Vertical!.Value);
        Check.True(skin.Output.Background is LinearGradientBrush);
        Check.Equal("#FF00FF00", skin.Output.Foreground!.ToString());
        Check.Equal("#FF000080", skin.SelectedItem.Background!.ToString());
        Check.Equal("#FFFFFF00", skin.SelectedItem.Foreground!.ToString());
        Check.True(skin.ListOnLight && !skin.SelectionOnLight);
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
        return stream.ToArray();
    }

    [Test]
    private static void SkinsInstallSafely()
    {
        using var temp = new TempFolder();
        string file = Path.Combine(temp.Path, "Nice.zip"), skins = Path.Combine(temp.Path, "skins");
        File.WriteAllBytes(file, Zip(("Pack/My Skin/style.qss", "#input{}"), ("Pack/My Skin/sub/a.png", "x"), ("Pack/My Skin/../../../evil.txt", "x"), ("other/b.txt", "x")));
        Check.Equal("My Skin", Skin.Install(file, skins));
        Check.True(File.Exists(Path.Combine(skins, "My Skin", "sub", "a.png")));
        Check.Equal(2, Directory.GetFiles(skins, "*", SearchOption.AllDirectories).Length);
        Check.False(File.Exists(Path.Combine(temp.Path, "evil.txt")));
        File.WriteAllBytes(file, Zip(("style.qss", "")));
        Check.Equal("Nice", Skin.Install(file, skins));
        Check.Sequence(["My Skin", "Nice"], Skin.Names([skins]));
        File.WriteAllBytes(file, Zip(("readme.txt", "")));
        try { Skin.Install(file, skins); throw new CheckFailed("a zip without a style was accepted"); } catch (InvalidDataException) { }
        Check.True(Skin.Find(@"..\skins\Nice", [skins]) is null);
    }

    private static BitmapSource Dot(Color color, double part)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawEllipse(new SolidColorBrush(color), null, new Point(16, 16), 16 * part, 16 * part);
        var target = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    private static Color Middle(BitmapSource image) { var p = new byte[4]; image.CopyPixels(new Int32Rect(16, 16, 1, 1), p, 4, 0); return Color.FromArgb(p[3], p[2], p[1], p[0]); }

    [Test]
    private static void InvisibleIconsGetInverted()
    {
        Check.Equal(Colors.Black, Middle(IconContrast.Adapt(Dot(Colors.White, 0.7), onLight: true)));
        Check.Equal(Colors.White, Middle(IconContrast.Adapt(Dot(Colors.White, 0.7), onLight: false)));
        Check.Equal(Colors.White, Middle(IconContrast.Adapt(Dot(Colors.Black, 0.7), onLight: false)));
        Check.Equal(Colors.Red, Middle(IconContrast.Adapt(Dot(Colors.Red, 0.7), onLight: true)));
    }

    [Test]
    private static void StoreAppsAreFoundWithIcons()
    {
        var apps = ShellFolders.GetApps().Where(a => a.IsPackaged).ToList();
        Check.True(apps.Count > 3, $"{apps.Count} Store apps found");
        foreach (var app in apps) Check.True(ShellIcons.FromShell(ShellFolders.AppsPrefix + app.AppId, 48) is { PixelWidth: > 0 }, $"{app.Name} has an icon");
    }
}
