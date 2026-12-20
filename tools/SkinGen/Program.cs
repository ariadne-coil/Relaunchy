// SPDX-License-Identifier: GPL-2.0-or-later
// Draws the skins and the program icon that come with Relaunchy, so that they can be changed without an image editor.
// Run it from the repository root: dotnet run --project tools/SkinGen
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SkinGen;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory(), skins = Path.Combine(root, "src", "Relaunchy", "skins");
        if (!Directory.Exists(Path.Combine(root, "src", "Relaunchy"))) throw new DirectoryNotFoundException("Run this from the repository root.");

        Quicksilver.Write(Path.Combine(skins, "Quicksilver"), 260, Palette.Silver, buttons: false);
        Quicksilver.Write(Path.Combine(skins, "Quicksilver Wide"), 460, Palette.Silver, buttons: true);
        Quicksilver.Write(Path.Combine(skins, "Quicksilver Dark"), 460, Palette.Graphite, buttons: true);
        ProgramIcon.Write(Path.Combine(root, "src", "Relaunchy", "Resources", "relaunchy.ico"));
    }

    public static BitmapSource Render(double width, double height, double scale, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) { dc.PushTransform(new ScaleTransform(scale, scale)); draw(dc); dc.Pop(); }
        var target = new RenderTargetBitmap((int)Math.Round(width * scale), (int)Math.Round(height * scale), 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    public static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static Color Rgb(string code) => (Color)ColorConverter.ConvertFromString(code);
    public static SolidColorBrush Solid(string code) => new(Rgb(code));
}

internal sealed record Palette(string Top, string Middle, string Bottom, string Shine, string Edge, string Side, string Text, string Field, string FieldText,
    string List, string ListText, string ListPath, string Selection, string SelectionText, string SelectionPath, string Button, double Shadow)
{
    public static readonly Palette Silver = new("#F4F4F4", "#E3E3E3", "#CFCFCF", "#FFFFFF", "#7A7A7A", "#B4B4B4", "#000000", "#FFFFFF", "#000000",
        "#FFFFFF", "#000000", "#6E6E6E", "#3875D7", "#FFFFFF", "#DCE8FB", "#6A6A6A", 0.42);

    public static readonly Palette Graphite = new("#4A4E55", "#3C4046", "#2E3136", "#6B7079", "#15171A", "#24272B", "#F2F2F2", "#1F2226", "#F5F5F5",
        "#26292E", "#F0F0F0", "#9AA1AB", "#3E6FB5", "#FFFFFF", "#D3E1F5", "#B9BEC6", 0.55);
}

/// <summary>Two brushed metal bars, one for the result and one for the input, floating on a soft shadow.</summary>
internal static class Quicksilver
{
    private const double Margin = 9, BarTop1 = 8, BarHeight1 = 39, BarTop2 = 56, BarHeight2 = 35, Height = 100;

    public static void Write(string folder, double width, Palette p, bool buttons)
    {
        Directory.CreateDirectory(folder);
        double bar = width - 2 * Margin - 1;
        for (int scale = 1; scale <= 3; scale++)
        {
            string suffix = scale == 1 ? "" : $"@{scale}x";
            var frame = Program.Render(width, Height, scale, dc =>
            {
                Bar(dc, new Rect(Margin, BarTop1, bar, BarHeight1), p, scale);
                Bar(dc, new Rect(Margin, BarTop2, bar, BarHeight2), p, scale);
            });
            File.WriteAllBytes(Path.Combine(folder, $"frame{suffix}.png"), Program.Png(frame));
            if (!buttons) continue;
            foreach (var (name, opacity) in new[] { ("", 0.6), ("_hover", 1.0) })
                File.WriteAllBytes(Path.Combine(folder, $"options{name}{suffix}.png"), Program.Png(Program.Render(14, 14, scale, dc => Sliders(dc, p, opacity))));
        }

        double field = width - 39, right = width - 20;
        // The wide skins have room for the button and the sign of a running scan at the right end.
        double output = buttons ? right - 56 - 42 : 184;
        string css = $$"""
            /* Quicksilver for Relaunchy. Drawn by tools/SkinGen. */

            #input {
                font: 14px "Segoe UI", Verdana, Arial;
                border: 1px solid #59{{p.Edge[1..]}};
                background-color: {{p.Field}};
                color: {{p.FieldText}};
                padding: 0px 3px;
                selection-background-color: {{p.Selection}};
                selection-color: {{p.SelectionText}};
                qproperty-alignment: "AlignLeft | AlignVCenter";
                qproperty-geometry: rect(19 61 {{field:0}} 25);
            }

            #output {
                font: 13px "Segoe UI", Verdana, Arial;
                color: {{p.Text}};
                qproperty-alignment: "{{(buttons ? "AlignLeft" : "AlignHCenter")}} | AlignVCenter";
                qproperty-geometry: rect(56 11 {{output:0}} 32);
            }

            #outputIcon {
                qproperty-geometry: rect(18 11 32 32);
            }

            #alternatives {
                font: 13px "Segoe UI", Verdana, Arial;
                border: 1px solid {{p.Side}};
                background-color: {{p.List}};
                color: {{p.ListText}};
                selection-background-color: {{p.Selection}};
                selection-color: {{p.SelectionText}};
                qproperty-geometry: rect(19 86 {{Math.Max(350, field):0}} 100);
            }

            #alternatives::item {
                padding: 2px;
            }

            #alternativesPath {
                font: 11px "Segoe UI", Verdana, Arial;
                color: {{p.ListPath}};
            }

            #alternativesPath:selected {
                color: {{p.SelectionPath}};
            }

            """;
        if (buttons) css += $$"""

            #opsButton {
                background-image: url(options.png);
                background-repeat: no-repeat;
                qproperty-geometry: rect({{right - 14:0}} 20 14 14);
            }

            #opsButton:hover {
                background-image: url(options_hover.png);
            }

            #workingAnimation {
                color: {{p.Button}};
                qproperty-geometry: rect({{right - 34:0}} 20 14 14);
            }

            """;
        File.WriteAllText(Path.Combine(folder, "style.qss"), css.ReplaceLineEndings("\r\n"));
        File.WriteAllText(Path.Combine(folder, "author.txt"), "Relaunchy contributors, after Launchy's QuickSilver2");
    }

    private static void Bar(DrawingContext dc, Rect r, Palette p, double scale)
    {
        double pixel = 1 / scale;
        // Two blurred edges on top of each other look like the light comes from above.
        for (double spread = 8; spread > 0; spread -= pixel)
        {
            double strength = 1 - spread / 8.5;
            var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * p.Shadow * 0.36 * strength * strength / Math.Sqrt(scale)), 0, 0, 0));
            dc.DrawRoundedRectangle(brush, null, Rect.Inflate(r, spread, spread), spread + 1, spread + 1);
        }

        var metal = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        metal.GradientStops.Add(new GradientStop(Program.Rgb(p.Top), 0));
        metal.GradientStops.Add(new GradientStop(Program.Rgb(p.Middle), 0.5));
        metal.GradientStops.Add(new GradientStop(Program.Rgb(p.Bottom), 1));
        dc.DrawRoundedRectangle(Program.Solid(p.Edge), null, r, 1.5, 1.5);
        dc.DrawRoundedRectangle(metal, null, new Rect(r.X, r.Y, r.Width - pixel, r.Height - Math.Max(1, pixel)), 1.2, 1.2);
        dc.DrawRectangle(Program.Solid(p.Shine), null, new Rect(r.X + 1, r.Y, r.Width - 2, 1));
        dc.DrawRectangle(Program.Solid(p.Side), null, new Rect(r.X + 1, r.Bottom - 2, r.Width - 2, 1));
    }

    private static void Sliders(DrawingContext dc, Palette p, double opacity)
    {
        var pen = new Pen(Program.Solid(p.Button), 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.PushOpacity(opacity);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 14, 14));
        foreach (var (y, knob) in new[] { (3.0, 9.5), (7.0, 4.5), (11.0, 8.0) })
        {
            dc.DrawLine(pen, new Point(1.5, y), new Point(12.5, y));
            dc.DrawEllipse(Program.Solid(p.Middle), pen, new Point(knob, y), 1.5, 1.5);
        }
        dc.Pop();
    }
}

/// <summary>A play symbol inside a turning arrow: launch, again.</summary>
internal static class ProgramIcon
{
    public static void Write(string file)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
        var images = sizes.Select(s => Program.Png(Program.Render(s, s, 1, dc => Draw(dc, s)))).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer = new BinaryWriter(File.Create(file), Encoding.ASCII);
        writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)(sizes[i] % 256)); writer.Write((byte)(sizes[i] % 256)); writer.Write((short)0);
            writer.Write((short)1); writer.Write((short)32); writer.Write(images[i].Length); writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) writer.Write(image);
    }

    private static void Draw(DrawingContext dc, double s)
    {
        bool small = s < 32;
        double margin = small ? 0 : s * 0.04, radius = s * 0.22;
        var back = new LinearGradientBrush(Program.Rgb("#4FB3E8"), Program.Rgb("#1C5FA8"), 90);
        dc.DrawRoundedRectangle(back, null, new Rect(margin, margin, s - 2 * margin, s - 2 * margin), radius, radius);

        double c = s / 2, r = s * 0.29, width = s * (small ? 0.105 : 0.08);
        Point At(double degrees, double distance) => new(c + distance * Math.Cos(degrees * Math.PI / 180), c + distance * Math.Sin(degrees * Math.PI / 180));
        const double start = -10, end = -80; // clockwise the long way around, leaving a gap at the upper right
        var arc = new StreamGeometry();
        using (var g = arc.Open()) { g.BeginFigure(At(start, r), false, false); g.ArcTo(At(end, r), new Size(r, r), 0, true, SweepDirection.Clockwise, true, false); }
        dc.DrawGeometry(null, new Pen(Brushes.White, width) { StartLineCap = PenLineCap.Round }, arc);

        double head = width * 1.55;
        Triangle(dc, At(end, r - head), At(end, r + head), new Point(At(end, r).X + head * 1.6, At(end, r).Y + head * 0.28));
        double t = s * (small ? 0.15 : 0.135);
        Triangle(dc, new Point(c - t * 0.72, c - t), new Point(c - t * 0.72, c + t), new Point(c + t * 1.15, c));
    }

    private static void Triangle(DrawingContext dc, Point a, Point b, Point c)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open()) { g.BeginFigure(a, true, true); g.LineTo(b, true, false); g.LineTo(c, true, false); }
        dc.DrawGeometry(Brushes.White, null, shape);
    }
}
