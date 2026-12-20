// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Sdk;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>
/// The list of suggestions. It draws its rows directly: only the few visible ones cost anything, however long the
/// list is, and the layout follows Launchy's to the pixel instead of a control template.
/// </summary>
internal sealed class SuggestionList : FrameworkElement
{
    private const double IconSize = 32, SmallIconSize = 16;

    private IReadOnlyList<CatItem> _items = [];
    private string _highlight = "";
    private int _selected = -1, _first, _visibleRows = 5;
    private Skin? _skin;
    private ListStyle _style;
    private bool _underline;
    private IconService? _icons;
    private double _dragOffset = double.NaN;
    private int _wheel;

    public event Action<int>? RowClicked;
    public event Action<int>? RowActivated;

    public double RowHeight { get; private set; } = 32;

    /// <summary>Extra magnification of the whole skin, so that icons load in the size they are shown in.</summary>
    public double LayoutScale { get; set; } = 1;

    public void Configure(Skin skin, IconService icons, ListStyle style, bool underline, int visibleRows)
    {
        (_skin, _icons, _style, _underline, _visibleRows) = (skin, icons, style, underline, visibleRows);
        double name = Math.Ceiling(Text("Ag", skin.List, Brushes.Black).Height), path = Math.Ceiling(Text("Ag", skin.Path, Brushes.Black).Height);
        double padding = skin.Item.Padding.Top + skin.Item.Padding.Bottom;
        RowHeight = Math.Round((style == ListStyle.NameAndPath ? Math.Max(IconSize, name + path) : Math.Max(SmallIconSize + 2, name)) + padding);
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetItems(IReadOnlyList<CatItem> items, int selected, string highlight)
    {
        if (!ReferenceEquals(items, _items)) _first = 0;
        (_items, _selected, _highlight) = (items, selected, highlight);
        ScrollIntoView(selected);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private int Rows => Math.Min(_visibleRows, _items.Count);
    private bool HasScrollBar => _items.Count > Rows;
    private int LastFirst => Math.Max(0, _items.Count - Rows);

    /// <summary>Moves by the least amount that makes a row visible.</summary>
    private void ScrollIntoView(int index)
    {
        if (index >= 0)
        {
            if (index < _first) _first = index;
            else if (index >= _first + Rows) _first = index - Rows + 1;
        }
        _first = Math.Clamp(_first, 0, LastFirst);
    }

    protected override Size MeasureOverride(Size available)
    {
        var inset = _skin?.List.BorderThickness ?? default;
        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width, Rows * RowHeight + inset.Top + inset.Bottom);
    }

    // ---- drawing -----------------------------------------------------------------------------------------------

    private Rect RowsArea
    {
        get
        {
            var area = SkinStyle.Deflate(new Rect(RenderSize), _skin!.List.BorderThickness);
            return new Rect(area.X, area.Y, Math.Max(0, area.Width - (HasScrollBar ? _skin.ScrollBar.Width : 0)), area.Height);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_skin is not { } skin) return;
        skin.List.Draw(dc, new Rect(RenderSize));
        double inner = Math.Max(0, skin.List.Radius - skin.List.BorderThickness.Left);
        dc.PushClip(new RectangleGeometry(SkinStyle.Deflate(new Rect(RenderSize), skin.List.BorderThickness), inner, inner));
        var area = RowsArea;
        for (int i = 0; i < Rows && _first + i < _items.Count; i++)
            DrawRow(dc, _first + i, new Rect(area.X, area.Y + i * RowHeight, area.Width, RowHeight));
        if (HasScrollBar) DrawScrollBar(dc);
        dc.Pop();
    }

    private void DrawRow(DrawingContext dc, int index, Rect row)
    {
        var skin = _skin!;
        var item = _items[index];
        bool selected = index == _selected;
        if (selected) skin.SelectedItem.Draw(dc, row);
        else if (index % 2 == 1 && skin.List.AlternateBackground is { } alternate) dc.DrawRectangle(alternate, null, row);
        else if (skin.Item.Background is not null || skin.Item.BackgroundImage is not null) skin.Item.Draw(dc, row);

        var brush = selected ? skin.SelectedItem.Foreground! : skin.Item.Foreground ?? skin.List.Foreground!;
        double left = row.X + skin.List.Padding.Left + skin.Item.Padding.Left, right = row.Right - skin.List.Padding.Right - skin.Item.Padding.Right - 4;
        double middle = (row.Y + skin.Item.Padding.Top + row.Bottom - skin.Item.Padding.Bottom) / 2;
        string name = item.ShortName.Length > 0 ? item.ShortName : item.DisplayPath;

        if (_style == ListStyle.NameAndPath)
        {
            DrawIcon(dc, item, selected, new Rect(left, middle - IconSize / 2, IconSize, IconSize));
            var first = Text(name, skin.List, brush, right - left - 38);
            Underline(first, name);
            string path = item.ShortName.Length > 0 ? item.DisplayPath : "";
            var second = Text(ElideStart(path, skin.Path, right - left - 50), skin.Path, selected ? skin.SelectedPathBrush : skin.Path.Foreground!, right - left - 50);
            double y = middle - (first.Height + second.Height) / 2;
            dc.DrawText(first, new Point(left + 38, y));
            dc.DrawText(second, new Point(left + 50, y + first.Height));
        }
        else
        {
            DrawIcon(dc, item, selected, new Rect(left + 2, middle - SmallIconSize / 2, SmallIconSize, SmallIconSize));
            double x = left + SmallIconSize + 7;
            var line = Text(_style == ListStyle.PathOnly ? ElideStart(item.DisplayPath, skin.List, right - x) : name, skin.List, brush, right - x);
            if (_style == ListStyle.NameOnly) Underline(line, name);
            dc.DrawText(line, new Point(x, middle - line.Height / 2));
        }
    }

    private void DrawIcon(DrawingContext dc, CatItem item, bool selected, Rect box)
    {
        int size = (int)Math.Round(box.Width * VisualTreeHelper.GetDpi(this).PixelsPerDip * LayoutScale);
        // Icons arrive later. By then the list may show something else, so this draws everything anew.
        if (_icons!.Get(item, size, selected ? _skin!.SelectionOnLight : _skin!.ListOnLight, _ => InvalidateVisual()) is { } icon) dc.DrawImage(icon, Fit(icon, box));
    }

    internal static Rect Fit(ImageSource image, Rect box)
    {
        double scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        double w = image.Width * scale, h = image.Height * scale;
        return new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    private FormattedText Text(string text, SkinStyle style, Brush brush, double maxWidth = double.PositiveInfinity)
    {
        var result = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, style.Typeface, style.FontSize ?? 12, brush, null,
            TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        if (!double.IsInfinity(maxWidth)) result.MaxTextWidth = Math.Max(1, maxWidth);
        return result;
    }

    private void Underline(FormattedText text, string name)
    {
        if (!_underline) return;
        var marks = Matcher.Highlight(name, _highlight);
        for (int i = 0; i < marks.Length; i++) if (marks[i]) text.SetTextDecorations(TextDecorations.Underline, i, 1);
    }

    /// <summary>Shortens a path from the front, because its end is what tells two paths apart.</summary>
    private string ElideStart(string path, SkinStyle style, double width)
    {
        double Measure(string s) => Text(s, style, Brushes.Black).WidthIncludingTrailingWhitespace;
        if (!path.Contains('\\') || path.StartsWith("shell:") || Measure(path) <= width) return path;
        int low = 0, high = path.Length; // the fewest characters to drop is in (low, high]
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (Measure("…" + path[middle..]) <= width) high = middle; else low = middle;
        }
        return "…" + path[high..];
    }

    // ---- scroll bar --------------------------------------------------------------------------------------------

    private Rect BarArea
    {
        get { var rows = RowsArea; return new Rect(rows.Right, rows.Y, _skin!.ScrollBar.Width, rows.Height); }
    }

    private Rect HandleArea
    {
        get
        {
            var bar = BarArea;
            var style = _skin!.ScrollBar;
            double length = Math.Max(0, bar.Height - style.UpHeight - style.DownHeight);
            double size = Math.Max(Math.Min(16, length), length * Rows / Math.Max(1, _items.Count));
            return new Rect(bar.X, bar.Y + style.UpHeight + (LastFirst == 0 ? 0 : (length - size) * _first / LastFirst), bar.Width, size);
        }
    }

    private void DrawScrollBar(DrawingContext dc)
    {
        Rect bar = BarArea, handle = HandleArea;
        var style = _skin!.ScrollBar;
        style.Track.Draw(dc, bar);
        if (style.UpHeight > 0) style.Up.Draw(dc, new Rect(bar.X, bar.Y, bar.Width, style.UpHeight));
        if (style.DownHeight > 0) style.Down.Draw(dc, new Rect(bar.X, bar.Bottom - style.DownHeight, bar.Width, style.DownHeight));
        if (style.Handle.Background is not null || style.Handle.BackgroundImage is not null || style.Handle.BorderImage is not null) style.Handle.Draw(dc, handle);
        else
        {
            var brush = new SolidColorBrush(_skin.ListOnLight ? Color.FromArgb(90, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255));
            dc.DrawRoundedRectangle(brush, null, new Rect(handle.X + 3, handle.Y + 2, Math.Max(1, handle.Width - 5), Math.Max(1, handle.Height - 4)), 2.5, 2.5);
        }
    }

    private void ScrollTo(int first)
    {
        _first = Math.Clamp(first, 0, LastFirst);
        InvalidateVisual();
    }

    // ---- mouse -------------------------------------------------------------------------------------------------

    private int RowAt(Point p)
    {
        var area = RowsArea;
        int index = _first + (int)((p.Y - area.Y) / RowHeight);
        return area.Contains(p) && index < _items.Count ? index : -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_skin is null) return;
        var p = e.GetPosition(this);
        if (HasScrollBar && BarArea.Contains(p))
        {
            Rect handle = HandleArea, bar = BarArea;
            if (handle.Contains(p)) { _dragOffset = p.Y - handle.Y; CaptureMouse(); }
            else if (p.Y < bar.Y + _skin.ScrollBar.UpHeight) ScrollTo(_first - 1);
            else if (p.Y > bar.Bottom - _skin.ScrollBar.DownHeight) ScrollTo(_first + 1);
            else ScrollTo(_first + (p.Y < handle.Y ? -Rows : Rows));
        }
        else if (RowAt(p) is >= 0 and var row)
        {
            if (e.ClickCount == 2) RowActivated?.Invoke(row); else RowClicked?.Invoke(row);
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (double.IsNaN(_dragOffset) || _skin is null) return;
        var bar = BarArea;
        double range = bar.Height - _skin.ScrollBar.UpHeight - _skin.ScrollBar.DownHeight - HandleArea.Height;
        if (range > 0) ScrollTo((int)Math.Round((e.GetPosition(this).Y - _dragOffset - bar.Y - _skin.ScrollBar.UpHeight) / range * LastFirst));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _dragOffset = double.NaN; ReleaseMouseCapture(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Touchpads send many small steps. Add them up until they make a row.
        _wheel += e.Delta;
        int rows = _wheel / 40;
        _wheel -= rows * 40;
        if (rows != 0) ScrollTo(_first - rows);
        e.Handled = true;
    }
}
