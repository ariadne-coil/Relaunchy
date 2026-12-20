// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Relaunchy.Skinning;

/// <summary>Converts style sheet values to WPF ones. Every method returns null for what it cannot read.</summary>
internal static partial class QssValue
{
    [GeneratedRegex(@"-?\d*\.?\d+%?")] private static partial Regex Numbers();
    [GeneratedRegex(@"url\(\s*[""']?(.*?)[""']?\s*\)", RegexOptions.IgnoreCase)] private static partial Regex UrlPattern();

    public static double? Number(string text) =>
        double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    /// <summary>A length in pixels at 96 DPI.</summary>
    public static double? Length(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (text.EndsWith("px")) return Number(text[..^2]);
        if (text.EndsWith("pt")) return Number(text[..^2]) * 96 / 72;
        return Number(text);
    }

    public static string? Url(string text) => UrlPattern().Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    public static Color? Color(string text)
    {
        text = text.Trim().ToLowerInvariant();
        if (text.Length == 0) return null;
        if (text == "transparent") return Colors.Transparent;
        if (text[0] == '#')
        {
            var hex = text[1..];
            if (!hex.All(Uri.IsHexDigit)) return null;
            if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 6) hex = "ff" + hex; // eight digits are alpha first, in Qt as in WPF
            if (hex.Length != 8) return null;
            uint v = uint.Parse(hex, NumberStyles.HexNumber);
            return System.Windows.Media.Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        if (text.StartsWith("rgb") || text.StartsWith("hsv") || text.StartsWith("hsl"))
        {
            var n = Numbers().Matches(text).Select(m => (Value: Number(m.Value) ?? 0, Percent: m.Value.EndsWith('%'))).ToArray();
            if (n.Length < 3) return null;
            byte Channel(int i) => (byte)Math.Clamp(Math.Round(n[i].Percent ? n[i].Value * 2.55 : n[i].Value), 0, 255);
            byte alpha = n.Length > 3 ? Channel(3) : (byte)255;
            return text[0] == 'r' ? System.Windows.Media.Color.FromArgb(alpha, Channel(0), Channel(1), Channel(2)) : FromHue(n[0].Value, Channel(1) / 255.0, Channel(2) / 255.0, alpha, text.StartsWith("hsl"));
        }
        var known = typeof(Colors).GetProperties().FirstOrDefault(p => p.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
        return (Color?)known?.GetValue(null);
    }

    private static Color FromHue(double h, double s, double v, byte alpha, bool lightness)
    {
        if (lightness) { double b = v + s * Math.Min(v, 1 - v); s = b == 0 ? 0 : 2 * (1 - v / b); v = b; }
        double F(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return System.Windows.Media.Color.FromArgb(alpha, (byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }

    /// <summary>A colour or a gradient.</summary>
    public static Brush? Brush(string text)
    {
        text = text.Trim();
        Brush? brush = null;
        if (text.StartsWith("qlineargradient", StringComparison.OrdinalIgnoreCase) || text.StartsWith("qradialgradient", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("qconicalgradient", StringComparison.OrdinalIgnoreCase))
        {
            int open = text.IndexOf('('), close = text.LastIndexOf(')');
            if (open < 0 || close < open) return null;
            var values = new Dictionary<string, double>();
            var stops = new GradientStopCollection();
            var spread = GradientSpreadMethod.Pad;
            foreach (var part in QssSheet.Split(text[(open + 1)..close], ','))
            {
                int colon = part.IndexOf(':');
                if (colon < 0) continue;
                string name = part[..colon].Trim().ToLowerInvariant(), value = part[(colon + 1)..].Trim();
                if (name == "stop")
                {
                    int space = value.IndexOf(' ');
                    if (space > 0 && Number(value[..space]) is { } offset && Color(value[space..]) is { } color) stops.Add(new GradientStop(color, offset));
                }
                else if (name == "spread") spread = value switch { "repeat" => GradientSpreadMethod.Repeat, "reflect" => GradientSpreadMethod.Reflect, _ => spread };
                else if (Number(value) is { } number) values[name] = number;
            }
            if (stops.Count == 0) return null;
            double V(string name, double fallback) => values.GetValueOrDefault(name, fallback);
            brush = text[1] is 'l' or 'L' ? new LinearGradientBrush(stops, new Point(V("x1", 0), V("y1", 0)), new Point(V("x2", 0), V("y2", 1))) { SpreadMethod = spread }
                : text[1] is 'r' or 'R' ? new RadialGradientBrush(stops) { Center = new Point(V("cx", .5), V("cy", .5)), GradientOrigin = new Point(V("fx", .5), V("fy", .5)), RadiusX = V("radius", .5), RadiusY = V("radius", .5), SpreadMethod = spread }
                : new SolidColorBrush(stops[0].Color); // WPF has no conical gradients
        }
        else if (Color(text) is { } color) brush = new SolidColorBrush(color);
        brush?.Freeze();
        return brush;
    }

    /// <summary>"rect(x y w h)", with or without commas, or four plain numbers as in misc.txt.</summary>
    public static Rect? Rectangle(string text)
    {
        var n = Numbers().Matches(text).Select(m => Number(m.Value) ?? 0).ToArray();
        return n.Length == 4 ? new Rect(n[0], n[1], Math.Max(0, n[2]), Math.Max(0, n[3])) : null;
    }

    /// <summary>One to four lengths in the order top, right, bottom, left.</summary>
    public static Thickness? Sides(string text)
    {
        var n = QssSheet.Split(text, ' ').Select(Length).ToArray();
        if (n.Length is 0 or > 4 || n.Any(v => v is null)) return null;
        double top = n[0]!.Value, right = n.Length > 1 ? n[1]!.Value : top, bottom = n.Length > 2 ? n[2]!.Value : top, left = n.Length > 3 ? n[3]!.Value : right;
        return new Thickness(left, top, right, bottom);
    }

    /// <summary>A font family list. "Sans" is the X11 name for the standard font and does not exist on Windows.</summary>
    public static FontFamily? Family(string text)
    {
        var names = QssSheet.Split(text, ',').Select(n => n.Trim().Trim('"', '\'').Trim()).Where(n => n.Length > 0 && !n.Equals("Sans", StringComparison.OrdinalIgnoreCase)).ToList();
        return new FontFamily(string.Join(", ", names.Append("Segoe UI")));
    }

    public static FontWeight? Weight(string text) => text.Trim().ToLowerInvariant() switch
    {
        "normal" => FontWeights.Normal,
        "bold" => FontWeights.Bold,
        // Style sheets count to 900, the older misc.txt to 99.
        var t when Number(t) is { } n => n >= 100 ? FontWeight.FromOpenTypeWeight((int)Math.Clamp(n, 1, 999)) : n >= 75 ? FontWeights.Bold : n >= 63 ? FontWeights.SemiBold : n < 50 ? FontWeights.Light : FontWeights.Normal,
        _ => null,
    };
}
