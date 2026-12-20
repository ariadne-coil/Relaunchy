// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Relaunchy.Core;
using Relaunchy.Platform;

namespace Relaunchy.UI;

/// <summary>A column of settings, built in code.</summary>
internal sealed class Form : StackPanel
{
    private const double LabelWidth = 250;

    public T Add<T>(T element) where T : FrameworkElement
    {
        if (element.Margin == default) element.Margin = new Thickness(0, 4, 0, 4);
        Children.Add(element);
        return element;
    }

    public void Section(string title) => Children.Add(new TextBlock
    {
        Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, Children.Count == 0 ? 0 : 18, 0, 6),
    });

    public TextBlock Text(string text) => Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });

    public CheckBox Check(string text, bool value) =>
        Add(new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value, HorizontalAlignment = HorizontalAlignment.Left });

    /// <summary>A control with a label in front.</summary>
    public T Row<T>(string label, T control, string after = "") where T : FrameworkElement
    {
        var row = new DockPanel { LastChildFill = true };
        var text = new TextBlock { Text = label, Width = LabelWidth, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(text, Dock.Left);
        row.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control.Width is > 0) control.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetLabeledBy(control, text);
        if (after.Length > 0)
        {
            DockPanel.SetDock(control, Dock.Left);
            row.Children.Add(control);
            row.Children.Add(new TextBlock { Text = after, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Opacity = 0.75 });
        }
        else row.Children.Add(control);
        Add(row);
        return control;
    }

    /// <summary>A box for whole numbers. Read it with <see cref="Value"/>.</summary>
    public TextBox Number(string label, int value, int min, int max, string after = "")
    {
        var box = new TextBox { Text = value.ToString(CultureInfo.CurrentCulture), Width = 90, Tag = (min, max), MaxLength = 7 };
        box.PreviewTextInput += (_, e) => e.Handled = e.Text.Any(c => !char.IsAsciiDigit(c) && c != '-');
        box.LostKeyboardFocus += (_, _) => box.Text = Value(box, value).ToString(CultureInfo.CurrentCulture);
        box.PreviewKeyDown += (_, e) =>
        {
            int step = e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0;
            if (step == 0) return;
            box.Text = Math.Clamp(Value(box, value) + step, min, max).ToString(CultureInfo.CurrentCulture);
            e.Handled = true;
        };
        return Row(label, box, after);
    }

    public static int Value(TextBox box, int fallback)
    {
        var (min, max) = ((int, int))box.Tag;
        return Math.Clamp(int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int v) ? v : fallback, min, max);
    }

    public Slider Slide(string label, int value, int min, int max, int step, string unit)
    {
        var number = new TextBlock { Width = 50, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, SmallChange = step, LargeChange = step * 2, IsSnapToTickEnabled = true, Width = 220 };
        slider.ValueChanged += (_, _) => number.Text = $"{slider.Value:0}{unit}";
        slider.Value = value;
        number.Text = $"{slider.Value:0}{unit}";
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(slider);
        panel.Children.Add(number);
        Row(label, panel);
        AutomationProperties.SetName(slider, label);
        return slider;
    }

    public ComboBox Choice(string label, int selected, params string[] options)
    {
        var box = new ComboBox { Width = 270, ItemsSource = options, SelectedIndex = selected };
        return Row(label, box);
    }

    public static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), MinWidth = 84 };
        button.Click += (_, _) => click();
        return button;
    }

    public static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 4) };
        foreach (var b in buttons) panel.Children.Add(b);
        return panel;
    }
}

/// <param name="Header">Column title.</param>
/// <param name="Key">Name of the value in the ini file.</param>
/// <param name="Width">Share of the width, 0 for as wide as needed.</param>
/// <param name="IsCheck">A check box that is on in one row at most.</param>
internal sealed record RowColumn(string Header, string Key, double Width, bool IsCheck = false);

/// <summary>Edits a list of records, such as Weby's sites.</summary>
internal sealed class RowEditor : DockPanel
{
    private sealed class Row(IReadOnlyDictionary<string, string> values) : INotifyPropertyChanged
    {
        private readonly Dictionary<string, string> _values = new(values);
        public event PropertyChangedEventHandler? PropertyChanged;
        public string this[string key] { get => _values.GetValueOrDefault(key, ""); set { _values[key] = value; PropertyChanged?.Invoke(this, new(Binding.IndexerName)); } }
        public IReadOnlyDictionary<string, string> Values => _values;
    }

    private sealed class CheckConverter : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, CultureInfo culture) => value is "true" or "1";
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => value is true ? "true" : "false";
    }

    private readonly ObservableCollection<Row> _rows;
    private readonly DataGrid _grid;
    private readonly RowColumn[] _columns;

    public RowEditor(IEnumerable<IReadOnlyDictionary<string, string>> rows, RowColumn[] columns)
    {
        _columns = columns;
        _rows = new(rows.Select(r => new Row(r)));
        _grid = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserResizeRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = _rows,
            SelectionMode = DataGridSelectionMode.Single, Height = 230, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, CanUserSortColumns = false,
        };
        foreach (var column in columns)
        {
            var width = column.Width > 0 ? new DataGridLength(column.Width, DataGridLengthUnitType.Star) : DataGridLength.Auto;
            _grid.Columns.Add(column.IsCheck ? CheckColumn(column, width)
                : new DataGridTextColumn { Header = column.Header, Binding = new Binding($"[{column.Key}]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = width });
        }
        var buttons = Form.Buttons(Form.Button("Add", Add), Form.Button("Remove", Remove), Form.Button("Move up", () => Move(-1)), Form.Button("Move down", () => Move(1)));
        SetDock(buttons, Dock.Bottom);
        Children.Add(buttons);
        Children.Add(_grid);
    }

    private DataGridTemplateColumn CheckColumn(RowColumn column, DataGridLength width)
    {
        // A template column reacts to the first click, unlike DataGridCheckBoxColumn.
        var box = new FrameworkElementFactory(typeof(CheckBox));
        box.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        box.SetValue(AutomationProperties.NameProperty, column.Header);
        box.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding($"[{column.Key}]") { Converter = new CheckConverter(), UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Mode = BindingMode.TwoWay });
        box.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is not CheckBox { IsChecked: true, DataContext: Row chosen }) return;
            foreach (var row in _rows) if (row != chosen) row[column.Key] = "false";
        }));
        return new DataGridTemplateColumn { Header = column.Header, Width = width, CellTemplate = new DataTemplate { VisualTree = box } };
    }

    /// <summary>The records as they are now, including a cell that is still being edited.</summary>
    public IEnumerable<IReadOnlyDictionary<string, string>> Rows
    {
        get { _grid.CommitEdit(DataGridEditingUnit.Row, true); return _rows.Select(r => r.Values); }
    }

    private void Add()
    {
        var row = new Row(_columns.ToDictionary(c => c.Key, _ => ""));
        _rows.Add(row);
        _grid.SelectedItem = row;
        _grid.ScrollIntoView(row);
        _grid.CurrentCell = new DataGridCellInfo(row, _grid.Columns[0]);
        _grid.Focus();
        _grid.BeginEdit();
    }

    private void Remove()
    {
        int index = _grid.SelectedIndex;
        if (index < 0) return;
        _rows.RemoveAt(index);
        _grid.SelectedIndex = Math.Min(index, _rows.Count - 1);
    }

    private void Move(int by)
    {
        int index = _grid.SelectedIndex, target = index + by;
        if (index < 0 || target < 0 || target >= _rows.Count) return;
        _rows.Move(index, target);
        _grid.SelectedIndex = target;
    }
}

/// <summary>Shows a key combination and takes the next one that is pressed while it has the focus.</summary>
internal sealed class HotkeyBox : TextBox
{
    private readonly HotkeyManager _manager;
    private Hotkey _value;

    public event Action? Changed;

    public HotkeyBox(HotkeyManager manager, Hotkey value)
    {
        _manager = manager;
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Width = 220;
        Cursor = Cursors.Hand;
        Value = value;
        ToolTip = "Click here and press the keys. Backspace clears the box.";
        SetResourceReference(StyleProperty, typeof(TextBox)); // the theme's style is meant for TextBox itself only
        PreviewMouseLeftButtonUp += (_, _) => Begin();
        PreviewKeyDown += OnKey;
        PreviewKeyUp += (_, e) => { if (_armed && e.Key is Key.Enter or Key.Space) Begin(); _armed = false; };
        LostKeyboardFocus += (_, _) => End();
        Unloaded += (_, _) => End();
    }

    // Having the focus is not enough to start, or the Tab key could not leave the box any more.
    private bool _capturing, _armed;

    private void Begin()
    {
        if (_capturing || !IsKeyboardFocused) return;
        _capturing = true;
        Text = "Press the keys...";
        _manager.Capture = OnCaptured;
    }

    private void End()
    {
        if (!_capturing) return;
        _capturing = false;
        _manager.Capture = null;
        Value = _value;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_capturing && e.Key == Key.Escape) { End(); e.Handled = true; } // keeps what was there
        else if (e.Key is Key.Enter or Key.Space) { _armed = true; e.Handled = true; }
        else if (e.Key is Key.Back or Key.Delete) { Value = default; Changed?.Invoke(); e.Handled = true; }
    }

    public Hotkey Value { get => _value; set { _value = value; Text = value.IsValid ? value.ToDisplayString() : "(none)"; } }

    // Called on the hotkey thread for every key that is not a modifier. It must not wait for anything.
    private void OnCaptured(Hotkey pressed) => Dispatcher.InvokeAsync(() =>
    {
        if (!_capturing) return;
        End();
        Value = pressed is { Modifiers: KeyModifiers.None, Key: 0x08 or 0x2E } ? default : pressed;
        Changed?.Invoke();
    });
}
