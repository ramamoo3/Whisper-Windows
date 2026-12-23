using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;

namespace WhisperWindows;

[Flags]
internal enum ShortcutModifiers : uint
{
    Alt = 1,
    Control = 2,
    Shift = 4,
    Windows = 8
}

internal readonly record struct DictationShortcut(int Key, ShortcutModifiers Modifiers)
{
    public const int DefaultKey = 0xBE; // VK_OEM_PERIOD
    public const int MeetingKey = 0xBC; // VK_OEM_COMMA
    public static DictationShortcut Default => new(DefaultKey, DefaultModifiers);
    public static DictationShortcut MeetingDefault => new(MeetingKey, DefaultModifiers);
    public const ShortcutModifiers DefaultModifiers = ShortcutModifiers.Control | ShortcutModifiers.Windows;
    public const uint NoRepeat = 0x4000;

    public bool IsValid => IsTriggerKey(Key) && IsValidModifiers(Modifiers);

    public static bool IsTriggerKey(int key) => key is
        >= 0x30 and <= 0x39 or // Digits
        >= 0x41 and <= 0x5A or // Letters
        >= 0x60 and <= 0x6F or // Number pad
        >= 0x70 and <= 0x7A or // F1–F11, F12 is reserved
        >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2; // Layout-dependent punctuation

    private static bool IsValidModifiers(ShortcutModifiers modifiers) =>
        ((uint)modifiers & ~0xFu) == 0 &&
        (modifiers & (ShortcutModifiers.Control | ShortcutModifiers.Alt | ShortcutModifiers.Windows)) != 0;

    public static ShortcutModifiers HeldModifiers()
    {
        ShortcutModifiers result = 0;
        if (PasteTarget.IsDown(0x11)) result |= ShortcutModifiers.Control;
        if (PasteTarget.IsDown(0x12)) result |= ShortcutModifiers.Alt;
        if (PasteTarget.IsDown(0x10)) result |= ShortcutModifiers.Shift;
        if (PasteTarget.IsDown(0x5B) || PasteTarget.IsDown(0x5C)) result |= ShortcutModifiers.Windows;
        return result;
    }

    public bool IsHeld() => PasteTarget.IsDown(Key) && (HeldModifiers() & Modifiers) == Modifiers;

    internal static string KeyLabel(ShortcutModifiers modifiers, string key = "…")
    {
        var parts = new List<string>(5);
        if (modifiers.HasFlag(ShortcutModifiers.Windows)) parts.Add("Win");
        if (modifiers.HasFlag(ShortcutModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ShortcutModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
        parts.Add(key);
        return string.Join(" + ", parts);
    }

    public string Display() => KeyLabel(Modifiers,GetKeyLabel(Key));

    internal static string GetKeyLabel(int key)
    {
        if (key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)key).ToString();
        if (key is >= 0x70 and <= 0x7A) return $"F{key - 0x6F}";
        if (key is >= 0x60 and <= 0x69) return $"Num {key - 0x60}";
        uint ch = MapVirtualKey((uint)key, 2) & 0xFFFF;
        if (ch is >= 0x21 and <= 0x7E) return ((char)ch).ToString();
        var scan = MapVirtualKey((uint)key, 4);
        if (scan != 0)
        {
            var name = new StringBuilder(64);
            var flags = (int)((scan & 0xff) << 16) | (scan > 0xff ? 1 << 24 : 0);
            if (GetKeyNameText(flags, name, name.Capacity) > 0) return name.ToString();
        }
        return key == DefaultKey ? "." : key == MeetingKey ? "," : KeyInterop.KeyFromVirtualKey(key).ToString();
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW", ExactSpelling = true)]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetKeyNameText(int flags, StringBuilder text, int size);
}
