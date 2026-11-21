using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace WhisperWindows;

internal enum PasteOutcome { NoTarget, Blocked, Sent }

internal sealed record PasteTarget(IntPtr Window, IntPtr FocusWindow, int[]? ElementId)
{
    public static IntPtr ForegroundWindow => GetForegroundWindow();

    public static Task<PasteTarget?> CaptureAsync(IntPtr window)
    {
        var focus = GetFocusWindow(window, out _);
        return Task.Run(() => Read(window, focus));
    }

    public static async Task<PasteOutcome> TryPasteAsync(Task<PasteTarget?>? pending, CancellationToken token, string transcript)
    {
        if (pending is null) return PasteOutcome.NoTarget;
        try
        {
            var target = await pending.WaitAsync(TimeSpan.FromMilliseconds(350), token);
            if (target is null || target.Window != ForegroundWindow) return PasteOutcome.NoTarget;

            var wait = Stopwatch.StartNew();
            while (ModifiersDown() && wait.ElapsedMilliseconds < 900) await Task.Delay(20, token);
            if (ModifiersDown()) return PasteOutcome.Blocked;

            var current = await Task.Run(() => Read(target.Window, target.FocusWindow), token)
                .WaitAsync(TimeSpan.FromMilliseconds(450), token);
            if (current is null || current.Window != ForegroundWindow) return PasteOutcome.NoTarget;
            if (target.ElementId is not null &&
                (current.ElementId is null || !target.ElementId.AsSpan().SequenceEqual(current.ElementId)))
                return PasteOutcome.NoTarget;
            if (GetFocusWindow(target.Window, out _) != target.FocusWindow) return PasteOutcome.NoTarget;

            // Never paste an unrelated clipboard item if another app replaced it while we waited.
            try
            {
                if (!string.Equals(System.Windows.Clipboard.GetText(), transcript, StringComparison.Ordinal))
                    return PasteOutcome.Blocked;
            }
            catch (COMException) { return PasteOutcome.Blocked; }

            token.ThrowIfCancellationRequested();
            if (ModifiersDown() || ForegroundWindow != target.Window) return PasteOutcome.Blocked;
            Input[] keys = [Key(0xA2), Key(0x56), Key(0x56, true), Key(0xA2, true)];
            var sent = SendInput((uint)keys.Length, keys, Marshal.SizeOf<Input>());
            if (sent > 0 && sent < keys.Length)
            {
                Input[] release = [Key(0x56, true), Key(0xA2, true)];
                SendInput((uint)release.Length, release, Marshal.SizeOf<Input>());
            }
            return sent == keys.Length ? PasteOutcome.Sent : PasteOutcome.Blocked;
        }
        catch (TimeoutException) { return PasteOutcome.NoTarget; }
    }

    private static PasteTarget? Read(IntPtr window, IntPtr expectedFocus)
    {
        if (window == IntPtr.Zero || window != ForegroundWindow) return null;
        var focus = GetFocusWindow(window, out var hasCaret);
        if (focus != expectedFocus) return null;
        try
        {
            var focused = AutomationElement.FocusedElement;
            var element = focused;
            for (var depth = 0; depth < 12 && element is not null; depth++, element = TreeWalker.RawViewWalker.GetParent(element))
            {
                var properties = element.Current;
                if (properties.IsPassword || !properties.IsEnabled) return null;
                if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                    return ((ValuePattern)value).Current.IsReadOnly ? null : Matched();

                if (properties.ControlType == ControlType.Edit)
                {
                    if (element.TryGetCurrentPattern(TextPattern.Pattern, out var editText) &&
                        ((TextPattern)editText).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true)
                        return null;
                    return Matched();
                }

                if ((properties.ControlType == ControlType.Document || element == focused) &&
                    element.TryGetCurrentPattern(TextPattern.Pattern, out var text))
                {
                    var readOnly = ((TextPattern)text).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
                    if (readOnly is false) return Matched();
                    if (readOnly is true && element == focused) return null;
                }
                if (properties.ControlType == ControlType.Window || properties.ControlType == ControlType.Document) break;
            }

            // Use the native caret when accessibility providers do not describe a classic editor.
            return hasCaret ? Matched() : null;

            PasteTarget? Matched()
            {
                if (window != ForegroundWindow || focus != GetFocusWindow(window, out _)) return null;
                return new PasteTarget(window, focus, focused?.GetRuntimeId());
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static IntPtr GetFocusWindow(IntPtr window, out bool hasCaret)
    {
        hasCaret = false;
        var thread = GetWindowThreadProcessId(window, IntPtr.Zero);
        if (thread == 0) return IntPtr.Zero;
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || (info.Flags & 0x001E) != 0) return IntPtr.Zero;
        hasCaret = info.Focus != IntPtr.Zero && info.Focus == info.Caret;
        return info.Focus;
    }

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private static bool ModifiersDown() => IsDown(0x11) || IsDown(0x10) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C);

    private static Input Key(ushort vk, bool up = false) => new()
    {
        Type = 1, Data = new InputData { Keyboard = new KeyboardInput { VirtualKey = vk, Flags = up ? 2u : 0u } }
    };

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr processId);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }
}
