using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace WhisperWindows;

internal enum PasteOutcome { NoTarget, Blocked, Sent }

internal sealed record PasteTarget(IntPtr Window, IntPtr FocusWindow, int[]? ElementId)
{
    private static readonly bool CurrentElevated = CheckProcessElevated(GetCurrentProcess());
    public static IntPtr ForegroundWindow => GetForegroundWindow();

    public static Task<PasteTarget?> CaptureAsync(IntPtr window)
    {
        var (valid, focus, _) = GetFocusWindow(window);
        if (!valid) return Task.FromResult<PasteTarget?>(null);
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
            if ((target.ElementId is not null || current.ElementId is not null) &&
                (target.ElementId is null || current.ElementId is null || !target.ElementId.AsSpan().SequenceEqual(current.ElementId)))
                return PasteOutcome.NoTarget;
            var (validFocus, liveFocus, _) = GetFocusWindow(target.Window);
            if (!validFocus || liveFocus != target.FocusWindow) return PasteOutcome.NoTarget;

            // Never paste an unrelated clipboard item if another app replaced it while we waited.
            if (!await TranscriptClipboard.MatchesAsync(transcript, System.Windows.Clipboard.GetText, token))
                return PasteOutcome.Blocked;

            token.ThrowIfCancellationRequested();
            if (ModifiersDown() || ForegroundWindow != target.Window) return PasteOutcome.Blocked;
            // UIPI silently drops SendInput to elevated windows while still returning keys.Length.
            if (!CurrentElevated && IsWindowElevated(target.Window)) return PasteOutcome.Blocked;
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
        var (valid, focus, hasCaret) = GetFocusWindow(window);
        if (!valid || focus != expectedFocus) return null;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null)
            {
                var focusedProps = focused.Current;
                if (focusedProps.IsPassword || !focusedProps.IsEnabled) return null;
                if (focusedProps.ControlType == ControlType.Button ||
                    focusedProps.ControlType == ControlType.MenuItem ||
                    focusedProps.ControlType == ControlType.Hyperlink ||
                    focusedProps.ControlType == ControlType.CheckBox ||
                    focusedProps.ControlType == ControlType.RadioButton)
                    return null;
            }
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
                var (stillValid, currentFocus, _) = GetFocusWindow(window);
                if (!stillValid || window != ForegroundWindow || focus != currentFocus) return null;
                var runtimeId = focused?.GetRuntimeId();
                if (!hasCaret && runtimeId is null) return null;
                return new PasteTarget(window, focus, runtimeId);
            }
        }
        catch (Exception ex) when (ex is COMException or ElementNotAvailableException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (bool Valid, IntPtr Focus, bool HasCaret) GetFocusWindow(IntPtr window)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        if (thread == 0) return (false, IntPtr.Zero, false);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || (info.Flags & 0x001E) != 0) return (false, IntPtr.Zero, false);
        bool hasCaret = info.Focus != IntPtr.Zero && info.Focus == info.Caret;
        return (true, info.Focus, hasCaret);
    }

    private static bool IsWindowElevated(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint pid);
        if (pid == 0) return false;
        const uint ProcessQueryLimitedInformation = 0x1000;
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return true; // Access denied typically indicates higher integrity / protected process.
        try { return CheckProcessElevated(process); }
        finally { CloseHandle(process); }
    }

    private static bool CheckProcessElevated(IntPtr process)
    {
        const uint TokenQuery = 0x0008;
        const uint TokenElevationClass = 20;
        if (!OpenProcessToken(process, TokenQuery, out var token)) return false;
        try
        {
            return GetTokenInformation(token, TokenElevationClass, out uint elevated, sizeof(uint), out _) && elevated != 0;
        }
        finally { CloseHandle(token); }
    }

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    private static bool ModifiersDown() => IsDown(0x11) || IsDown(0x10) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C);

    private static Input Key(ushort vk, bool up = false) => new()
    {
        Type = 1,
        Data = new InputData
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = vk,
                ScanCode = (ushort)MapVirtualKeyW(vk, 0),
                Flags = up ? 2u : 0u
            }
        }
    };

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr GetForegroundWindow();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern short GetAsyncKeyState(int key);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern IntPtr GetCurrentProcess();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool CloseHandle(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", ExactSpelling = true)] private static extern bool GetTokenInformation(IntPtr token, uint infoClass, out uint info, uint length, out uint returned);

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
