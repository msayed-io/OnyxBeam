using System.Windows.Forms;

namespace OnyxBeam;

internal static class HotkeyService
{
    public static bool TryParse(string value, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        bool hasKey = false;
        foreach (string rawPart in value.Split('+'))
        {
            string raw = rawPart.Trim();
            if (raw.Length == 0) return false;
            string part = raw.ToLowerInvariant();
            if (part is "ctrl" or "control") modifiers |= Native.MOD_CONTROL;
            else if (part == "alt") modifiers |= Native.MOD_ALT;
            else if (part == "shift") modifiers |= Native.MOD_SHIFT;
            else if (part is "win" or "windows") modifiers |= Native.MOD_WIN;
            else
            {
                if (hasKey) return false;
                if (raw.Length == 1 && raw[0] is >= '0' and <= '9') virtualKey = (uint)(0x30 + raw[0] - '0');
                else if (raw.Length == 1 && char.ToUpperInvariant(raw[0]) is >= 'A' and <= 'Z') virtualKey = (uint)char.ToUpperInvariant(raw[0]);
                else if (Enum.TryParse(raw, true, out Keys parsed) && parsed != Keys.None)
                {
                    Keys code = parsed & Keys.KeyCode;
                    if (code == Keys.None) return false;
                    virtualKey = (uint)code;
                }
                else return false;
                hasKey = true;
            }
        }
        return modifiers != 0 && virtualKey != 0 && hasKey;
    }

    public static bool Register(IntPtr hwnd, int id, string combination)
    {
        if (!TryParse(combination, out uint mods, out uint key)) return false;
        return Native.RegisterHotKey(hwnd, id, mods | Native.MOD_NOREPEAT, key);
    }

    public static void Unregister(IntPtr hwnd, int id)
    {
        try { Native.UnregisterHotKey(hwnd, id); } catch { }
    }
}
