// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Relaunchy.UI;

/// <summary>
/// The program's own icons, such as "res:web". They are drawn from the symbol font that comes with Windows, on a
/// coloured tile so that they stand out on light and dark skins alike.
/// </summary>
internal static class Glyphs
{
    private static readonly Dictionary<string, (char Symbol, string Color)> Known = new()
    {
        ["calcy"] = ('', "#3E7BB8"), ["gcalc"] = ('', "#3C8D5A"), ["runner"] = ('', "#3A3F47"), ["web"] = ('', "#2E7FA8"),
        ["admin"] = ('', "#B8862B"), ["user"] = ('', "#6A5FA8"), ["folder"] = ('', "#C08A2E"), ["copy"] = ('', "#4E7D8C"),
        ["properties"] = ('', "#4A6FA5"), ["settings"] = ('', "#5C6670"), ["rebuild"] = ('', "#3C8D5A"), ["exit"] = ('', "#B14A4A"),
    };

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new();

    public static ImageSource? Find(string name) => Cache.GetOrAdd(name, Create);

    private static ImageSource? Create(string name)
    {
        if (name == "relaunchy")
        {
            var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Relaunchy;component/Resources/relaunchy.ico")).Stream;
            return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth);
        }
        if (!Known.TryGetValue(name, out var glyph)) return null;

        var font = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var symbol = new FormattedText(glyph.Symbol.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 19, Brushes.White, 1).BuildGeometry(default);
        var bounds = symbol.Bounds;
        symbol = symbol.Clone();
        symbol.Transform = new TranslateTransform(16 - bounds.X - bounds.Width / 2, 16 - bounds.Y - bounds.Height / 2);

        var color = (Color)ColorConverter.ConvertFromString(glyph.Color);
        var tile = new LinearGradientBrush(Color.Multiply(color, 1.25f), color, 90);
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
            dc.DrawRoundedRectangle(tile, null, new Rect(1, 1, 30, 30), 6, 6);
            dc.DrawGeometry(Brushes.White, null, symbol);
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}
