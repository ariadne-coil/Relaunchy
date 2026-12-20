// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using Relaunchy.Core;
using Relaunchy.Sdk;
using Relaunchy.Skinning;

namespace Relaunchy.UI;

/// <summary>Everything a skin describes except the list: frame, output line, icon, input line, buttons and spinner.</summary>
internal sealed class LauncherSurface : Canvas
{
    private readonly StyledBox _frame = new(), _outputBox = new(), _inputBox = new();
    private readonly TextBlock _output = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    public TextBox Input { get; }
    public Image OutputIcon { get; } = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    public SkinButton OptionsButton { get; } = new() { ToolTip = "Relaunchy options" };
    public SkinButton CloseButton { get; } = new() { ToolTip = "Close Relaunchy" };
    public SpinnerElement Spinner { get; } = new();

    public LauncherSurface()
    {
        // A bare text box: the skin draws everything around it.
        Input = new TextBox // without a style, or the theme of the options dialog changes its size in the preview
        {
            Style = null, BorderThickness = default, Background = Brushes.Transparent, MaxLines = 1, AcceptsTab = false, Padding = default, SelectionOpacity = 1,
            Template = (ControlTemplate)XamlReader.Parse("""
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
                    <ScrollViewer x:Name="PART_ContentHost" Background="Transparent" Focusable="False" Padding="0"
                                  HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden" VerticalContentAlignment="{TemplateBinding VerticalContentAlignment}"/>
                </ControlTemplate>
                """),
        };
        AutomationProperties.SetName(Input, "Type the name of a program");
        _outputBox.Child = _output;
        _inputBox.Child = Input;
        foreach (var e in new UIElement[] { _frame, _outputBox, _inputBox, OutputIcon, Spinner, OptionsButton, CloseButton }) Children.Add(e);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    /// <summary>The edge length of the output icon before any scaling.</summary>
    public double IconSize => Math.Max(OutputIcon.Width, OutputIcon.Height);

    public void Apply(Skin skin)
    {
        (Width, Height) = (skin.WindowSize.Width, skin.WindowSize.Height);
        // The window's own geometry only gives its size; a position would shift the picture inside of it.
        skin.Window.Geometry = new Rect(skin.WindowSize);
        _frame.Configure(skin.Window, skin.Frame);

        _outputBox.Configure(skin.Output);
        _output.FontFamily = skin.Output.Typeface.FontFamily;
        (_output.FontSize, _output.FontWeight, _output.FontStyle) = (skin.Output.FontSize ?? 12, skin.Output.Typeface.Weight, skin.Output.Typeface.Style);
        _output.Foreground = skin.Output.Foreground ?? Brushes.Black;
        _output.TextAlignment = Align(skin.Output);
        // A label with only a horizontal alignment puts its text at the top in Qt.
        _output.VerticalAlignment = skin.Output.Vertical ?? (skin.Output.Horizontal is null ? VerticalAlignment.Center : VerticalAlignment.Top);

        _inputBox.Configure(skin.Input);
        Input.FontFamily = skin.Input.Typeface.FontFamily;
        (Input.FontSize, Input.FontWeight, Input.FontStyle) = (skin.Input.FontSize ?? 12, skin.Input.Typeface.Weight, skin.Input.Typeface.Style);
        Input.Foreground = Input.CaretBrush = skin.Input.Foreground ?? Brushes.Black;
        Input.TextAlignment = Align(skin.Input);
        Input.VerticalContentAlignment = skin.Input.Vertical ?? VerticalAlignment.Center;
        Input.SelectionBrush = skin.Input.SelectionBackground ?? SystemColors.HighlightBrush;
        Input.SelectionTextBrush = skin.Input.SelectionForeground ?? SystemColors.HighlightTextBrush;

        var icon = skin.OutputIcon.Geometry ?? default;
        SetLeft(OutputIcon, icon.X);
        SetTop(OutputIcon, icon.Y);
        (OutputIcon.Width, OutputIcon.Height) = (icon.Width, icon.Height);
        OptionsButton.Configure(skin.OptionsButton);
        CloseButton.Configure(skin.CloseButton);
        Spinner.Configure(skin.SpinnerBox, skin.Spinner, _output.Foreground);

        static TextAlignment Align(SkinStyle s) => s.Horizontal switch
        {
            HorizontalAlignment.Center => TextAlignment.Center, HorizontalAlignment.Right => TextAlignment.Right, _ => TextAlignment.Left,
        };
    }

    public void SetOutput(string text, string? underline)
    {
        _output.Inlines.Clear();
        if (underline is null) { _output.Inlines.Add(new Run(text)); return; }
        var marks = Matcher.Highlight(text, underline);
        for (int i = 0, start = 0; i < text.Length; start = i)
        {
            while (i < text.Length && marks[i] == marks[start]) i++;
            var run = new Run(text[start..i]);
            if (marks[start]) run.TextDecorations = TextDecorations.Underline;
            _output.Inlines.Add(run);
        }
    }

    public static string NameOf(CatItem item) => item.ShortName.Length > 0 ? item.ShortName : item.DisplayPath;
}
