// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>Draws a skin style and places its child inside the style's border and padding.</summary>
internal class StyledBox : Decorator
{
    private SkinStyle _style = new();
    private ImageSource? _picture;

    public void Configure(SkinStyle style, ImageSource? picture = null)
    {
        (_style, _picture) = (style, picture);
        if (style.Geometry is { } g)
        {
            Canvas.SetLeft(this, g.X);
            Canvas.SetTop(this, g.Y);
            (Width, Height) = (g.Width, g.Height);
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        _style.Draw(dc, new Rect(RenderSize));
        if (_picture is not null) dc.DrawImage(_picture, new Rect(0, 0, _picture.Width, _picture.Height));
    }

    protected override Size MeasureOverride(Size available)
    {
        Child?.Measure(SkinStyle.Deflate(new Rect(available.Width < 1e6 ? available : new Size(0, 0)), _style.ContentInset).Size);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(SkinStyle.Deflate(new Rect(size), _style.ContentInset));
        return size;
    }
}

/// <summary>A button whose looks come entirely from the skin.</summary>
internal sealed class SkinButton : FrameworkElement
{
    private SkinStyle[] _styles = [];

    public event Action? Click;

    public void Configure(SkinStyle[] styles)
    {
        _styles = styles;
        var box = styles.FirstOrDefault()?.Geometry;
        Visibility = box is null or { Width: 0 } or { Height: 0 } ? Visibility.Collapsed : Visibility.Visible;
        if (box is { } g)
        {
            Canvas.SetLeft(this, g.X);
            Canvas.SetTop(this, g.Y);
            (Width, Height) = (g.Width, g.Height);
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        // Something has to be drawn everywhere for the whole area to react to the mouse.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_styles.Length == 3) _styles[IsMouseCaptured ? 2 : IsMouseOver ? 1 : 0].Draw(dc, new Rect(RenderSize));
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { CaptureMouse(); InvalidateVisual(); e.Handled = true; }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool hit = IsMouseCaptured && new Rect(RenderSize).Contains(e.GetPosition(this));
        ReleaseMouseCapture();
        InvalidateVisual();
        e.Handled = true;
        if (hit) Click?.Invoke();
    }
}

/// <summary>Shows that a scan is running: the skin's animation, or a turning arc when it has a place but no images.</summary>
internal sealed class SpinnerElement : FrameworkElement
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private Spinner? _spinner;
    private Brush _brush = Brushes.Gray;
    private int _step;

    public SpinnerElement()
    {
        _timer.Tick += (_, _) => { _step++; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => Update();
        IsHitTestVisible = false;
    }

    private bool _running;
    public bool IsRunning { get => _running; set { _running = value; Update(); InvalidateVisual(); } }

    // The timer only runs while somebody can see it, so a hidden launcher uses no processor time at all.
    private void Update() => _timer.IsEnabled = _running && IsVisible;

    public void Configure(SkinStyle style, Spinner? spinner, Brush fallbackColor)
    {
        (_spinner, _brush) = (spinner, style.Foreground ?? fallbackColor);
        _timer.Interval = spinner?.Delay ?? TimeSpan.FromMilliseconds(60);
        var g = style.Geometry ?? default;
        Visibility = g.Width > 0 && g.Height > 0 ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(this, g.X);
        Canvas.SetTop(this, g.Y);
        (Width, Height) = (g.Width, g.Height);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_running) return;
        if (_spinner is { } s) { dc.DrawImage(s.Frames[_step % s.Frames.Length], SuggestionList.Fit(s.Frames[0], new Rect(RenderSize))); return; }
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 1.5, angle = _step * 0.45;
        if (r <= 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        Point At(double a) => new(center.X + r * Math.Cos(a), center.Y + r * Math.Sin(a));
        var arc = new StreamGeometry();
        using (var g = arc.Open()) { g.BeginFigure(At(angle), false, false); g.ArcTo(At(angle + 4.2), new Size(r, r), 0, true, SweepDirection.Clockwise, true, false); }
        dc.DrawGeometry(null, new Pen(_brush, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }
}
