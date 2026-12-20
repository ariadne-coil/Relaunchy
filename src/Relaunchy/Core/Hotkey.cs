// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text;
using Relaunchy.Platform;

namespace Relaunchy.Core;

[Flags]
internal enum KeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 } // the values RegisterHotKey uses

/// <summary>A key with modifiers, written like "Ctrl+Shift+K" or "CapsLock".</summary>
internal readonly record struct Hotkey(KeyModifiers Modifiers, int Key)
{
    public const int CapsLock = 0x14, NumLock = 0x90, ScrollLock = 0x91;

    private static readonly Dictionary<string, int> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = 0x08, ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Pause"] = 0x13, ["CapsLock"] = CapsLock, ["Esc"] = 0x1B,
        ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26,
        ["Right"] = 0x27, ["Down"] = 0x28, ["PrintScreen"] = 0x2C, ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Menu"] = 0x5D,
        ["NumpadMultiply"] = 0x6A, ["NumpadAdd"] = 0x6B, ["NumpadSubtract"] = 0x6D, ["NumpadDecimal"] = 0x6E, ["NumpadDivide"] = 0x6F,
        ["NumLock"] = NumLock, ["ScrollLock"] = ScrollLock, ["BrowserBack"] = 0xA6, ["BrowserForward"] = 0xA7, ["BrowserSearch"] = 0xAA,
        ["BrowserHome"] = 0xAC, ["VolumeMute"] = 0xAD, ["MediaPlayPause"] = 0xB3, ["LaunchMail"] = 0xB4, ["LaunchMedia"] = 0xB5,
        ["LaunchApp1"] = 0xB6, ["LaunchApp2"] = 0xB7,
        [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE, ["<"] = 0xE2,
    };

    public bool IsValid => Key > 0 && !IsModifierKey(Key);

    /// <summary>Keys that also switch a light. They need a keyboard hook to keep them from doing both.</summary>
    public bool IsToggleKey => Key is CapsLock or NumLock or ScrollLock;

    /// <summary>A lone key that people also type with would make that key useless everywhere else.</summary>
    public bool BlocksTyping => (Modifiers & ~KeyModifiers.Shift) == 0 &&
        (Key is 0x08 or 0x09 or 0x0D or 0x1B or 0x20 or >= 0x21 and <= 0x28 or 0x2E or >= 0x30 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xE2);

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    public static Hotkey Parse(string text)
    {
        var modifiers = KeyModifiers.None;
        text = text.Trim();
        while (text.IndexOf('+') is > 0 and var plus && plus < text.Length - 1)
        {
            switch (text[..plus].Trim().ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= KeyModifiers.Ctrl; break;
                case "alt": modifiers |= KeyModifiers.Alt; break;
                case "shift": modifiers |= KeyModifiers.Shift; break;
                case "win" or "meta": modifiers |= KeyModifiers.Win; break;
                default: return default;
            }
            text = text[(plus + 1)..].Trim();
        }
        return new Hotkey(modifiers, KeyFromName(text));
    }

    private static int KeyFromName(string name)
    {
        if (Names.TryGetValue(name, out int vk)) return vk;
        if (name.Length == 1 && char.ToUpperInvariant(name[0]) is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name[1..], out int f) && f is >= 1 and <= 24) return 0x70 + f - 1;
        if (name.StartsWith("Numpad", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[6..], out int n) && n is >= 0 and <= 9) return 0x60 + n;
        if (name.StartsWith("Key", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[3..], out int raw) && raw is > 0 and < 255) return raw;
        return 0;
    }

    public override string ToString()
    {
        if (Key == 0) return "";
        var text = new StringBuilder();
        if (Modifiers.HasFlag(KeyModifiers.Ctrl)) text.Append("Ctrl+");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) text.Append("Alt+");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) text.Append("Shift+");
        if (Modifiers.HasFlag(KeyModifiers.Win)) text.Append("Win+");
        int key = Key;
        string? name = Names.FirstOrDefault(p => p.Value == key).Key;
        name ??= key switch
        {
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
            >= 0x70 and <= 0x87 => $"F{key - 0x70 + 1}",
            >= 0x60 and <= 0x69 => $"Numpad{key - 0x60}",
            _ => $"Key{key}",
        };
        return text.Append(name).ToString();
    }

    /// <summary>The same, but with the names people know the keys by.</summary>
    public string ToDisplayString() => ToString().Replace("CapsLock", "Caps Lock").Replace("NumLock", "Num Lock").Replace("ScrollLock", "Scroll Lock")
        .Replace("PageUp", "Page Up").Replace("PageDown", "Page Down").Replace("PrintScreen", "Print Screen").Replace("+", " + ");

    /// <summary>Converts the number Launchy stores: a Qt::Key combined with Qt::KeyboardModifiers.</summary>
    public static Hotkey FromQt(int code)
    {
        var modifiers = KeyModifiers.None;
        if ((code & 0x02000000) != 0) modifiers |= KeyModifiers.Shift;
        if ((code & 0x04000000) != 0) modifiers |= KeyModifiers.Ctrl;
        if ((code & 0x08000000) != 0) modifiers |= KeyModifiers.Alt;
        if ((code & 0x10000000) != 0) modifiers |= KeyModifiers.Win;
        int key = code & 0x01FFFFFF;
        int vk = key switch
        {
            0x01000000 => 0x1B, 0x01000001 => 0x09, 0x01000003 => 0x08, 0x01000004 => 0x0D, 0x01000005 => 0x0D, 0x01000006 => 0x2D, 0x01000007 => 0x2E,
            0x01000008 => 0x13, 0x01000009 => 0x2C, 0x01000010 => 0x24, 0x01000011 => 0x23, 0x01000012 => 0x25, 0x01000013 => 0x26, 0x01000014 => 0x27,
            0x01000015 => 0x28, 0x01000016 => 0x21, 0x01000017 => 0x22, 0x01000024 => CapsLock, 0x01000025 => NumLock, 0x01000026 => ScrollLock,
            >= 0x01000030 and <= 0x01000047 => 0x70 + key - 0x01000030,
            0x01000055 => 0x5D,
            0x20 or >= '0' and <= '9' or >= 'A' and <= 'Z' => key,
            > 0x20 and < 0x7F => Names.GetValueOrDefault(((char)key).ToString()),
            _ => 0,
        };
        return new Hotkey(modifiers, vk);
    }

    /// <summary>The modifiers held down right now.</summary>
    public static KeyModifiers CurrentModifiers()
    {
        static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        var modifiers = KeyModifiers.None;
        if (Down(0x11)) modifiers |= KeyModifiers.Ctrl;
        if (Down(0x12)) modifiers |= KeyModifiers.Alt;
        if (Down(0x10)) modifiers |= KeyModifiers.Shift;
        if (Down(0x5B) || Down(0x5C)) modifiers |= KeyModifiers.Win;
        return modifiers;
    }
}
