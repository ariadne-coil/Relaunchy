// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Media;

namespace Relaunchy.Skinning;

/// <summary>The looks of one part of the window. Properties a skin does not set stay null.</summary>
internal sealed class SkinStyle
{
    public Rect? Geometry;
    public Brush? Background, Foreground, AlternateBackground, SelectionBackground, SelectionForeground, BorderBrush;
    public ImageSource? BackgroundImage, Image, BorderImage;
    public Thickness BorderImageSlices;
    public bool RepeatX, RepeatY;
    public Thickness BorderThickness, Padding, Margin;
    public double Radius;
    public double? Width, Height;
    public FontFamily? FontFamily;
    public double? FontSize;
    public FontWeight? FontWeight;
    public FontStyle? FontStyle;
    public HorizontalAlignment? Horizontal;
    public VerticalAlignment? Vertical;

    /// <param name="declarations">Property names and values; later ones win.</param>
    /// <param name="loadImage">Loads an image relative to the skin.</param>
    public static SkinStyle From(IEnumerable<KeyValuePair<string, string>> declarations, Func<string, ImageSource?> loadImage)
    {
        var s = new SkinStyle();
        bool borderNone = false;
        foreach (var (name, value) in declarations)
        {
            switch (name)
            {
                case "qproperty-geometry": s.Geometry = QssValue.Rectangle(value) ?? s.Geometry; break;
                case "qproperty-alignment" or "text-align": s.SetAlignment(value); break;
                case "color": s.Foreground = QssValue.Brush(value) ?? s.Foreground; break;
                case "background": s.BackgroundImage = null; s.Background = null; s.SetBackground(value, loadImage); break;
                case "background-color": s.Background = QssValue.Brush(value) ?? s.Background; break;
                case "background-image": s.BackgroundImage = QssValue.Url(value) is { } bg ? loadImage(bg) : null; break;
                case "background-repeat": s.SetRepeat(value); break;
                case "alternate-background-color": s.AlternateBackground = QssValue.Brush(value) ?? s.AlternateBackground; break;
                case "selection-color": s.SelectionForeground = QssValue.Brush(value) ?? s.SelectionForeground; break;
                case "selection-background-color": s.SelectionBackground = QssValue.Brush(value) ?? s.SelectionBackground; break;
                case "image": s.Image = QssValue.Url(value) is { } img ? loadImage(img) : null; break;
                case "border": borderNone = s.SetBorder(value); break;
                case "border-width": s.BorderThickness = QssValue.Sides(value) ?? s.BorderThickness; break;
                case "border-color": s.BorderBrush = QssValue.Brush(QssSheet.Split(value, ' ').FirstOrDefault() ?? "") ?? s.BorderBrush; break;
                case "border-style": borderNone = value.Trim() is "none"; break;
                case "border-top" or "border-right" or "border-bottom" or "border-left": s.SetBorderSide(name[7..], value); break;
                case "border-radius": s.Radius = QssValue.Length(QssSheet.Split(value, ' ').FirstOrDefault() ?? "") ?? s.Radius; break;
                case "border-image": s.SetBorderImage(value, loadImage); break;
                case "padding": s.Padding = QssValue.Sides(value) ?? s.Padding; break;
                case "padding-left": s.Padding.Left = QssValue.Length(value) ?? s.Padding.Left; break;
                case "padding-top": s.Padding.Top = QssValue.Length(value) ?? s.Padding.Top; break;
                case "padding-right": s.Padding.Right = QssValue.Length(value) ?? s.Padding.Right; break;
                case "padding-bottom": s.Padding.Bottom = QssValue.Length(value) ?? s.Padding.Bottom; break;
                case "margin": s.Margin = QssValue.Sides(value) ?? s.Margin; break;
                case "width" or "min-width": s.Width = QssValue.Length(value) ?? s.Width; break;
                case "height" or "min-height": s.Height = QssValue.Length(value) ?? s.Height; break;
                case "font": s.SetFont(value); break;
                case "font-family": s.FontFamily = QssValue.Family(value); break;
                case "font-size": s.FontSize = QssValue.Length(value) ?? s.FontSize; break;
                case "font-weight": s.FontWeight = QssValue.Weight(value) ?? s.FontWeight; break;
                case "font-style": s.FontStyle = value.Trim() is "italic" or "oblique" ? FontStyles.Italic : FontStyles.Normal; break;
            }
        }
        if (borderNone) s.BorderThickness = default;
        return s;
    }

    public void SetAlignment(string value)
    {
        // Like Qt, this replaces both directions at once.
        string v = value.ToLowerInvariant();
        Horizontal = v.Contains("hcenter") || v.Contains("aligncenter") || v.Trim() == "center" ? HorizontalAlignment.Center
            : v.Contains("right") ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Vertical = v.Contains("vcenter") || v.Contains("aligncenter") ? VerticalAlignment.Center
            : v.Contains("bottom") ? VerticalAlignment.Bottom : v.Contains("top") ? VerticalAlignment.Top : null;
    }

    /// <summary>The "font" shorthand: style, weight and size in any order, then the families.</summary>
    private void SetFont(string value)
    {
        var parts = QssSheet.Split(value, ' ');
        int i = 0;
        for (; i < parts.Count; i++)
        {
            string p = parts[i].ToLowerInvariant();
            if (p is "italic" or "oblique") FontStyle = FontStyles.Italic;
            else if ((p.EndsWith("px") || p.EndsWith("pt")) && QssValue.Length(p) is { } size) FontSize = size;
            else if (QssValue.Weight(p) is { } weight) FontWeight = weight;
            else break;
        }
        if (i < parts.Count) FontFamily = QssValue.Family(string.Join(' ', parts.Skip(i)));
    }

    private void SetBackground(string value, Func<string, ImageSource?> loadImage)
    {
        foreach (var part in QssSheet.Split(value, ' '))
        {
            if (QssValue.Url(part) is { } url) BackgroundImage = loadImage(url);
            else if (part.Contains("repeat")) SetRepeat(part);
            else if (QssValue.Brush(part) is { } brush) Background = brush;
        }
    }

    private void SetRepeat(string value)
    {
        value = value.Trim();
        RepeatX = value is "repeat" or "repeat-x" or "repeat-xy";
        RepeatY = value is "repeat" or "repeat-y" or "repeat-xy";
    }

    private bool SetBorder(string value)
    {
        var parts = QssSheet.Split(value, ' ');
        if (parts.Contains("none")) { BorderThickness = default; return true; }
        foreach (var part in parts)
            if (QssValue.Length(part) is { } width) BorderThickness = new Thickness(width);
            else if (QssValue.Brush(part) is { } brush) BorderBrush = brush;
        return false;
    }

    private void SetBorderSide(string side, string value)
    {
        var one = new SkinStyle();
        one.SetBorder(value);
        BorderBrush = one.BorderBrush ?? BorderBrush;
        double width = one.BorderThickness.Left;
        switch (side)
        {
            case "top": BorderThickness.Top = width; break;
            case "right": BorderThickness.Right = width; break;
            case "bottom": BorderThickness.Bottom = width; break;
            case "left": BorderThickness.Left = width; break;
        }
    }

    private void SetBorderImage(string value, Func<string, ImageSource?> loadImage)
    {
        BorderImage = QssValue.Url(value) is { } url ? loadImage(url) : null;
        var numbers = string.Join(' ', QssSheet.Split(value, ' ').Where(p => QssValue.Length(p) is not null));
        BorderImageSlices = QssValue.Sides(numbers) ?? default;
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    /// <summary>Draws the background, images and border into a rectangle.</summary>
    public void Draw(DrawingContext dc, Rect rect)
    {
        rect = Deflate(rect, Margin);
        if (rect.Width <= 0 || rect.Height <= 0) return;

        var inner = Deflate(rect, BorderThickness);
        double innerRadius = Math.Max(0, Radius - BorderThickness.Left);
        bool border = BorderBrush is not null && BorderThickness != default;
        if (Background is not null) dc.DrawRoundedRectangle(Background, null, border ? inner : rect, border ? innerRadius : Radius, border ? innerRadius : Radius);

        if (BackgroundImage is { } bg)
        {
            var brush = new ImageBrush(bg) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
            // Qt repeats a background unless told otherwise. One that is at least as large as the widget looks the same.
            brush.TileMode = TileMode.Tile;
            brush.ViewportUnits = BrushMappingMode.Absolute;
            brush.Viewport = new Rect(inner.TopLeft, new Size(bg.Width, bg.Height));
            brush.Freeze();
            dc.DrawRoundedRectangle(brush, null, inner, innerRadius, innerRadius);
        }
        if (BorderImage is { } image) DrawSliced(dc, image, BorderImageSlices, rect);
        if (border)
        {
            if (Radius > 0 && BorderThickness.Left == BorderThickness.Right && BorderThickness.Top == BorderThickness.Bottom && BorderThickness.Left == BorderThickness.Top)
            {
                double half = BorderThickness.Left / 2, r = Math.Max(0, Radius - half);
                dc.DrawRoundedRectangle(null, new Pen(BorderBrush, BorderThickness.Left), new Rect(rect.X + half, rect.Y + half, Math.Max(0, rect.Width - 2 * half), Math.Max(0, rect.Height - 2 * half)), r, r);
            }
            else dc.DrawGeometry(BorderBrush, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(rect), new RectangleGeometry(inner)));
        }
        if (Image is { } centred)
        {
            // Like Qt: shown at its own size in the middle, scaled down only when there is too little room.
            double scale = Math.Min(1, Math.Min(inner.Width / centred.Width, inner.Height / centred.Height));
            double w = centred.Width * scale, h = centred.Height * scale;
            dc.DrawImage(centred, new Rect(inner.X + (inner.Width - w) / 2, inner.Y + (inner.Height - h) / 2, w, h));
        }
    }

    private static void DrawSliced(DrawingContext dc, ImageSource image, Thickness s, Rect rect)
    {
        double w = image.Width, h = image.Height;
        double[] sx = [0, s.Left, w - s.Right, w], sy = [0, s.Top, h - s.Bottom, h];
        double[] dx = [rect.Left, rect.Left + s.Left, rect.Right - s.Right, rect.Right], dy = [rect.Top, rect.Top + s.Top, rect.Bottom - s.Bottom, rect.Bottom];
        for (int x = 0; x < 3; x++)
            for (int y = 0; y < 3; y++)
            {
                double sw = sx[x + 1] - sx[x], sh = sy[y + 1] - sy[y], dw = dx[x + 1] - dx[x], dh = dy[y + 1] - dy[y];
                if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) continue;
                dc.DrawRectangle(new ImageBrush(image) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(sx[x], sy[y], sw, sh), Stretch = Stretch.Fill }, null, new Rect(dx[x], dy[y], dw, dh));
            }
    }

    public static Rect Deflate(Rect r, Thickness t) =>
        new(r.X + t.Left, r.Y + t.Top, Math.Max(0, r.Width - t.Left - t.Right), Math.Max(0, r.Height - t.Top - t.Bottom));

    /// <summary>The box inside border and padding.</summary>
    public Thickness ContentInset => new(
        Margin.Left + BorderThickness.Left + Padding.Left, Margin.Top + BorderThickness.Top + Padding.Top,
        Margin.Right + BorderThickness.Right + Padding.Right, Margin.Bottom + BorderThickness.Bottom + Padding.Bottom);

    public Typeface Typeface => new(FontFamily ?? new FontFamily("Segoe UI"), FontStyle ?? FontStyles.Normal, FontWeight ?? FontWeights.Normal, FontStretches.Normal);
}
