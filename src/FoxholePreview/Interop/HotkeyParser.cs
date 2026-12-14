using System.Windows.Input;

namespace FoxholePreview.Interop;

/// <summary>Parses/formats gestures like "Ctrl+Alt+3" or "Ctrl+Shift+F2".</summary>
public static class HotkeyParser
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;

    private static readonly Dictionary<string, uint> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PgUp"] = 0x21, ["PageUp"] = 0x21,
        ["PgDn"] = 0x22, ["PageDown"] = 0x22,
        ["End"] = 0x23,
        ["Home"] = 0x24,
        ["Left"] = 0x25,
        ["Up"] = 0x26,
        ["Right"] = 0x27,
        ["Down"] = 0x28,
        ["Ins"] = 0x2D, ["Insert"] = 0x2D,
        ["Del"] = 0x2E, ["Delete"] = 0x2E,
        ["Space"] = 0x20,
        ["Tab"] = 0x09,
        ["Enter"] = 0x0D, ["Return"] = 0x0D,
        ["Esc"] = 0x1B, ["Escape"] = 0x1B,
        ["Back"] = 0x08, ["Backspace"] = 0x08,
        ["`"] = 0xC0,
        ["-"] = 0xBD,
        ["="] = 0xBB,
        ["["] = 0xDB,
        ["]"] = 0xDD,
        [";"] = 0xBA,
        ["'"] = 0xDE,
        [","] = 0xBC,
        ["."] = 0xBE,
        ["/"] = 0xBF,
        ["\\"] = 0xDC,
    };

    /// <summary>"Ctrl+Alt+3" -> (MOD_CONTROL|MOD_ALT, '3').</summary>
    public static bool TryParse(string? gesture, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;

        if (string.IsNullOrWhiteSpace(gesture)) return false;

        foreach (var raw in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string part = raw;

            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_CONTROL;
                continue;
            }

            if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_ALT;
                continue;
            }

            if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_SHIFT;
                continue;
            }

            if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                modifiers |= MOD_WIN;
                continue;
            }

            uint parsed = 0;

            if (part.Length == 1)
            {
                char c = char.ToUpperInvariant(part[0]);
                if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') parsed = c;
            }
            else if ((part[0] == 'F' || part[0] == 'f') &&
                     int.TryParse(part[1..], out int fn) && fn >= 1 && fn <= 24)
            {
                parsed = (uint)(0x70 + fn - 1);
            }
            else if (Names.TryGetValue(part, out uint named))
            {
                parsed = named;
            }

            if (parsed == 0) continue;

            if (key != 0) return false; // more than one main key
            key = parsed;
        }

        if (key == 0) return false;
        if ((modifiers & (MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_WIN)) == 0) return false;

        modifiers |= MOD_NOREPEAT;
        return true;
    }

    public static bool IsValidCombo(ModifierKeys modifiers, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
            return false;

        return (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) != 0;
    }

    public static string Format(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>(4);

        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");

        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    public static string Describe(uint modifiers, uint key)
    {
        var parts = new List<string>(4);

        if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) parts.Add("Win");

        parts.Add(VkName(key));
        return string.Join("+", parts);
    }

    public static string KeyName(Key key) => key switch
    {
        Key.D0 => "0",
        Key.D1 => "1",
        Key.D2 => "2",
        Key.D3 => "3",
        Key.D4 => "4",
        Key.D5 => "5",
        Key.D6 => "6",
        Key.D7 => "7",
        Key.D8 => "8",
        Key.D9 => "9",
        Key.NumPad0 => "Num0",
        Key.NumPad1 => "Num1",
        Key.NumPad2 => "Num2",
        Key.NumPad3 => "Num3",
        Key.NumPad4 => "Num4",
        Key.NumPad5 => "Num5",
        Key.NumPad6 => "Num6",
        Key.NumPad7 => "Num7",
        Key.NumPad8 => "Num8",
        Key.NumPad9 => "Num9",
        Key.PageUp => "PgUp",
        Key.PageDown => "PgDn",
        Key.Insert => "Ins",
        Key.Delete => "Del",
        Key.Escape => "Esc",
        Key.Back => "Back",
        Key.Space => "Space",
        Key.OemTilde => "`",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.OemBackslash => "\\",
        _ => key.ToString(),
    };

    private static string VkName(uint vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1),
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Ins",
        0x2E => "Del",
        0x20 => "Space",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x08 => "Back",
        0xC0 => "`",
        0xBD => "-",
        0xBB => "=",
        0xDB => "[",
        0xDD => "]",
        0xBA => ";",
        0xDE => "'",
        0xBC => ",",
        0xBE => ".",
        0xBF => "/",
        0xDC => "\\",
        _ => "0x" + vk.ToString("X2"),
    };
}

