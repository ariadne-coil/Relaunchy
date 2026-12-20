// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Relaunchy.Sdk;
using Relaunchy.UI;

namespace Relaunchy.Plugins;

/// <summary>Calculates what is typed, such as "(3+4)*2.5" or "sqrt(2)^3". Enter copies the result.</summary>
internal sealed class CalcyPlugin : Plugin
{
    private CheckBox? _comma, _copy;
    private TextBox? _rounding;
    private bool _useComma, _copyResult;
    private int _digits;

    public override string Id => "calcy";
    public override string Name => "Calcy";
    public override string Description => "A calculator. Type a calculation and see the result at once.";

    public override void Init()
    {
        _useComma = Host.Settings.GetBool("calcy/useCommaForDecimal", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",");
        _copyResult = Host.Settings.GetBool("calcy/copyToClipboard", true);
        _digits = Math.Clamp(Host.Settings.GetInt("calcy/outputRounding", 10), 0, 15);
    }

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count != 1 || Calculator.Evaluate(input[0].Text, _useComma) is not { } value) return;
        string text = Calculator.Format(value, _digits, _useComma);
        results.Insert(0, new CatItem(text + ".calcy", text, Id, "res:calcy")
        {
            Detail = _copyResult ? $"{input[0].Text.Trim()}  ·  press Enter to copy" : input[0].Text.Trim(),
            Usage = int.MaxValue,
        });
    }

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        if (_copyResult) Host.CopyToClipboard(item.ShortName);
        return LaunchAction.Handled;
    }

    public override FrameworkElement CreateOptions()
    {
        var form = new Form();
        _comma = form.Check("Use a comma as decimal separator (1.234,5)", _useComma);
        _copy = form.Check("Copy the result to the clipboard when you press Enter", _copyResult);
        _rounding = form.Number("Round to this many decimal places:", _digits, 0, 15);
        return form;
    }

    public override void SaveOptions()
    {
        Host.Settings.Set("calcy/useCommaForDecimal", _comma!.IsChecked == true);
        Host.Settings.Set("calcy/copyToClipboard", _copy!.IsChecked == true);
        Host.Settings.Set("calcy/outputRounding", Form.Value(_rounding!, 10));
    }
}

/// <summary>A small expression parser: + - * / % ^, parentheses, constants and the usual functions.</summary>
internal sealed class Calculator
{
    private const int MaxDepth = 200;

    private static readonly Dictionary<string, Func<double, double>> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sqrt"] = Math.Sqrt, ["abs"] = Math.Abs, ["exp"] = Math.Exp, ["ln"] = Math.Log, ["log"] = Math.Log10, ["log2"] = Math.Log2,
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan, ["asin"] = Math.Asin, ["acos"] = Math.Acos, ["atan"] = Math.Atan,
        ["round"] = x => Math.Round(x, MidpointRounding.AwayFromZero), ["floor"] = Math.Floor, ["ceil"] = Math.Ceiling,
        ["deg"] = x => x * 180 / Math.PI, ["rad"] = x => x * Math.PI / 180,
    };

    private readonly string _text;
    private readonly char _decimal, _group;
    private int _pos, _depth;
    private bool _calculated;

    private Calculator(string text, bool comma) { _text = text; (_decimal, _group) = comma ? (',', '.') : ('.', ','); }

    /// <returns>Null when the text is not a complete calculation. A lone number is not one either.</returns>
    public static double? Evaluate(string text, bool commaForDecimal)
    {
        if (text.Length is 0 or > 1000 || !text.Any(char.IsAsciiDigit) && !text.Contains("pi", StringComparison.OrdinalIgnoreCase)) return null;
        var parser = new Calculator(text, commaForDecimal);
        if (parser.Sum() is not { } value) return null;
        parser.SkipSpaces();
        return parser._pos == text.Length && parser._calculated && !double.IsNaN(value) ? value : null;
    }

    public static string Format(double value, int digits, bool commaForDecimal)
    {
        if (double.IsInfinity(value)) return value > 0 ? "∞" : "-∞";
        string text = Math.Abs(value) is >= 1e15 or > 0 and < 1e-9 ? value.ToString("G15", CultureInfo.InvariantCulture)
            // The way over decimal rounds 1.005 the way people expect.
            : Math.Round((decimal)value, digits, MidpointRounding.AwayFromZero).ToString("0.###############", CultureInfo.InvariantCulture);
        return commaForDecimal ? text.Replace('.', ',') : text;
    }

    private void SkipSpaces() { while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++; }

    private bool Accept(params ReadOnlySpan<char> symbols)
    {
        SkipSpaces();
        if (_pos >= _text.Length || !symbols.Contains(_text[_pos])) return false;
        _pos++;
        return true;
    }

    private double? Sum()
    {
        if (++_depth > MaxDepth) return null;
        double? left = Product();
        while (left is not null)
        {
            int sign = Accept('+') ? 1 : Accept('-', '−') ? -1 : 0;
            if (sign == 0) break;
            left += sign * Product();
            _calculated = true;
        }
        _depth--;
        return left;
    }

    private double? Product()
    {
        double? left = Signed();
        while (left is not null)
        {
            if (Accept('*', '×')) left *= Signed();
            else if (Accept('/', '÷')) left /= Signed();
            else if (Accept('%')) left %= Signed();
            else break;
            _calculated = true;
        }
        return left;
    }

    private double? Signed()
    {
        bool negative = false;
        while (true) { if (Accept('-', '−')) negative = !negative; else if (!Accept('+')) break; }
        double? value = Power();
        return negative ? -value : value;
    }

    private double? Power()
    {
        if (Atom() is not { } value) return null;
        if (!Accept('^')) return value;
        _calculated = true;
        if (++_depth > MaxDepth) return null;
        double? exponent = Signed(); // so that 2^3^2 is 2^(3^2), and 2^-1 works
        _depth--;
        return exponent is { } e ? Math.Pow(value, e) : null;
    }

    private double? Atom()
    {
        SkipSpaces();
        if (_pos >= _text.Length) return null;
        if (Accept('(')) return Sum() is { } inner && Accept(')') ? inner : null;

        int start = _pos;
        if (char.IsAsciiLetter(_text[_pos]))
        {
            while (_pos < _text.Length && char.IsAsciiLetterOrDigit(_text[_pos])) _pos++;
            string name = _text[start.._pos].ToLowerInvariant();
            if (name is "pi" or "e") { _calculated = true; return name == "pi" ? Math.PI : Math.E; }
            if (!Functions.TryGetValue(name, out var function) || !Accept('(') || Sum() is not { } argument || !Accept(')')) return null;
            _calculated = true;
            return function(argument);
        }

        if (_text.AsSpan(_pos).StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            _pos += 2;
            start = _pos;
            while (_pos < _text.Length && char.IsAsciiHexDigit(_text[_pos])) _pos++;
            _calculated = true;
            return _pos > start && ulong.TryParse(_text[start.._pos], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong hex) ? hex : null;
        }

        while (_pos < _text.Length && (char.IsAsciiDigit(_text[_pos]) || _text[_pos] == _decimal || _text[_pos] == _group)) _pos++;
        string number = _text[start.._pos].Replace(_group.ToString(), "").Replace(_decimal, '.');
        // 1e6 is a number, while the e in "2*e" is the constant.
        if (_pos + 1 < _text.Length && _text[_pos] is 'e' or 'E')
        {
            int end = _pos + 1;
            if (end < _text.Length && _text[end] is '+' or '-') end++;
            int digits = end;
            while (end < _text.Length && char.IsAsciiDigit(_text[end])) end++;
            if (end > digits) { number += _text[_pos..end]; _pos = end; _calculated = true; }
        }
        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
    }
}
