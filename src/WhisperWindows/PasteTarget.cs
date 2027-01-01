using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace WhisperWindows;

internal enum PasteOutcome { NoTarget, Blocked, Partial, Sent }

internal sealed record PasteTarget(IntPtr Window, IntPtr FocusWindow, int[]? ElementId)
{
    public System.Drawing.Point? CaretHint { get; init; }
    public System.Drawing.Rectangle? WindowBounds { get; init; }

    private static readonly bool CurrentElevated = CheckProcessElevated(GetCurrentProcess());
    public static IntPtr ForegroundWindow => GetForegroundWindow();

    public static Task<PasteTarget?> CaptureAsync(IntPtr window)
    {
        var (valid, focus, _) = GetFocusWindow(window);
        if (!valid) return Task.FromResult<PasteTarget?>(null);
        return Task.Run(() => Read(window, focus, includeCaretHint: true));
    }

    internal bool SameField(PasteTarget? current) =>
        current!=null && Window==current.Window && FocusWindow==current.FocusWindow &&
        (ElementId==null ? current.ElementId==null :
            current.ElementId!=null && ElementId.AsSpan().SequenceEqual(current.ElementId));

    private async Task<bool> StillFocusedAsync(CancellationToken token)
    {
        if (ModifiersDown() || Window!=ForegroundWindow) return false;
        // A browser can move between two inputs without changing the HWND.
        // Validate the accessible element again after any wait between chunks.
        PasteTarget? current;
        try
        {
            current=await Task.Run(()=>Read(Window,FocusWindow), token)
                .WaitAsync(TimeSpan.FromMilliseconds(450), token);
        }
        catch(TimeoutException) { return false; }
        if (!SameField(current)) return false;
        var (validFocus,liveFocus,_)=GetFocusWindow(Window);
        return validFocus && liveFocus==FocusWindow && Window==ForegroundWindow && !ModifiersDown();
    }

    public static async Task<PasteOutcome> TryPasteAsync(Task<PasteTarget?>? pending, CancellationToken token, string transcript, uint writeSequence)
    {
        if (pending is null || writeSequence==0) return PasteOutcome.NoTarget;
        try
        {
            var target = await pending.WaitAsync(TimeSpan.FromMilliseconds(350), token);
            if (target is null || target.Window != ForegroundWindow) return PasteOutcome.NoTarget;

            var wait = Stopwatch.StartNew();
            while (ModifiersDown() && wait.ElapsedMilliseconds < 900) await Task.Delay(20, token);
            if (ModifiersDown()) return PasteOutcome.Blocked;

            // Never paste an unrelated clipboard item if another app replaced it while we waited.
            if (TranscriptClipboard.SequenceNumber!=writeSequence ||
                !await TranscriptClipboard.MatchesAsync(transcript, System.Windows.Clipboard.GetText, token))
                return PasteOutcome.Blocked;

            if (!await target.StillFocusedAsync(token)) return PasteOutcome.NoTarget;
            token.ThrowIfCancellationRequested();
            // UIPI silently drops SendInput to elevated windows while still returning keys.Length.
            if (!CurrentElevated && IsWindowElevated(target.Window)) return PasteOutcome.Blocked;
            Input[] keys = [Key(0xA2), Key(0x56), Key(0x56, true), Key(0xA2, true)];
            if (TranscriptClipboard.SequenceNumber!=writeSequence) return PasteOutcome.Blocked;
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

    // Types text directly with KEYEVENTF_UNICODE so the clipboard is never touched.
    public static async Task<PasteOutcome> TryTypeDirectAsync(Task<PasteTarget?>? pending, CancellationToken token, string text)
    {
        if (pending is null || string.IsNullOrEmpty(text)) return PasteOutcome.NoTarget;
        try
        {
            var target = await pending.WaitAsync(TimeSpan.FromMilliseconds(350), token);
            if (target is null || target.Window != ForegroundWindow) return PasteOutcome.NoTarget;

            var wait = Stopwatch.StartNew();
            while (ModifiersDown() && wait.ElapsedMilliseconds < 900) await Task.Delay(20, token);
            if (ModifiersDown()) return PasteOutcome.Blocked;

            if (!CurrentElevated && IsWindowElevated(target.Window)) return PasteOutcome.Blocked;
            int stride = Marshal.SizeOf<Input>();
            return await TypeChunksAsync(text,token,target.StillFocusedAsync,
                inputs=>SendInput((uint)inputs.Length,inputs,stride));
        }
        catch (TimeoutException) { return PasteOutcome.NoTarget; }
    }

    // A line break must never become an Enter key that submits a form.
    // Both ordinary dictation and snippets can contain multiple lines.
    internal static bool CanTypeDirect(string text)=>text.Length!=0 && !text.Any(char.IsControl);

    internal static async Task<PasteOutcome> TypeChunksAsync(string text,CancellationToken token,
        Func<CancellationToken,Task<bool>> focused,Func<Input[],uint> send)
    {
        if (!CanTypeDirect(text)) return PasteOutcome.Blocked;
        const int chunkSize=64;
        for (int offset=0;offset<text.Length;)
        {
            token.ThrowIfCancellationRequested();
            int count=Math.Min(chunkSize,text.Length-offset);
            if(offset+count<text.Length && char.IsSurrogatePair(text,offset+count-1)) count--;
            var inputs=BuildUnicodeInputs(text.Substring(offset,count));
            if(!await focused(token)) return offset==0 ? PasteOutcome.NoTarget : PasteOutcome.Partial;
            token.ThrowIfCancellationRequested();
            uint sent=send(inputs);
            if(sent!=inputs.Length) return offset==0 && sent==0 ? PasteOutcome.Blocked : PasteOutcome.Partial;
            offset+=count;
            if(offset<text.Length) await Task.Delay(12,token);
        }
        return PasteOutcome.Sent;
    }

    internal static Input[] BuildUnicodeInputs(string text)
    {
        if(!CanTypeDirect(text)) return [];
        var inputs=new Input[text.Length*2];
        for(int i=0;i<text.Length;i++)
        {
            inputs[i*2]=UnicodeKey(text[i],false);
            inputs[i*2+1]=UnicodeKey(text[i],true);
        }
        return inputs;
    }

    // Some apps, such as WhatsApp, draw a web page inside their own window. The page's
    // elements stay in a separate top-level window that names the window it draws into,
    // and Windows reports only the outer app as focused.
    private static AutomationElement? FocusedElement(IntPtr focus)
    {
        var page = PageDrawnIn(focus);
        var root = page == IntPtr.Zero ? null : AutomationElement.FromHandle(page);
        // A web page describes its elements only once something asks. Until then it reports
        // nothing, or one blank pane.
        for (int attempt = 0; ; attempt++)
        {
            var found = root is null ? AutomationElement.FocusedElement : root.FindFirst(TreeScope.Descendants, HasFocus);
            bool blank = found is null ? root is not null
                : found.Current.ControlType == ControlType.Pane && found.Current.FrameworkId == "Chrome";
            if (!blank || attempt == 5) return found;
            Thread.Sleep(40);
        }
    }

    private static readonly PropertyCondition HasFocus = new(AutomationElement.HasKeyboardFocusProperty, true);

    internal static IntPtr PageDrawnIn(IntPtr focus)
    {
        if (focus == IntPtr.Zero) return IntPtr.Zero;
        var page = IntPtr.Zero;
        // The window order can change during the search, so limit it.
        for (int i = 0; i < 256; i++)
        {
            page = FindWindowExW(IntPtr.Zero, page, "Chrome_WidgetWin_1", null);
            if (page == IntPtr.Zero || GetPropW(page, "CrossProcessParentHWND") == focus) return page;
        }
        return IntPtr.Zero;
    }

    private static PasteTarget? Read(IntPtr window, IntPtr expectedFocus, bool includeCaretHint = false)
    {
        if (window == IntPtr.Zero || window != ForegroundWindow) return null;
        var (valid, focus, hasCaret) = GetFocusWindow(window);
        if (!valid || focus != expectedFocus) return null;
        try
        {
            var focused = FocusedElement(focus);
            System.Drawing.Point? hint = null;
            System.Drawing.Rectangle? winBounds = null;
            if (includeCaretHint && focused is not null && window == ForegroundWindow)
                (hint, winBounds) = ReadElementBottom(window, focused);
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
                return new PasteTarget(window, focus, runtimeId) { CaretHint = hint, WindowBounds = winBounds };
            }
        }
        catch (Exception ex) when (ex is COMException or ElementNotAvailableException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool TryGetCaretScreenPoint(out System.Drawing.Point point, out IntPtr window)
    {
        point = default;
        window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        var thread = GetWindowThreadProcessId(window, out _);
        if (thread == 0) return false;
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || (info.Flags & 0x001E) != 0 ||
            info.Focus == IntPtr.Zero || info.Caret == IntPtr.Zero || info.Focus != info.Caret ||
            info.Bottom <= info.Top)
            return false;

        var pt = new NativePoint(info.Left, info.Bottom);
        // Adopt the caret window's DPI awareness context so DPI-unaware/system-aware apps
        // convert client coordinates into the same physical pixel space as PerMonitorV2.
        IntPtr prevContext = IntPtr.Zero;
        bool switched = false;
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
            {
                var caretContext = GetWindowDpiAwarenessContext(info.Caret);
                if (caretContext != IntPtr.Zero)
                {
                    prevContext = SetThreadDpiAwarenessContext(caretContext);
                    switched = prevContext != IntPtr.Zero;
                }
            }
            if (!ClientToScreen(info.Caret, ref pt)) return false;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
                _ = LogicalToPhysicalPointForPerMonitorDPI(info.Caret, ref pt);
        }
        finally
        {
            if (switched) _ = SetThreadDpiAwarenessContext(prevContext);
        }

        var candidate = new System.Drawing.Point(pt.X, pt.Y);
        if (!GetWindowRect(window, out var winRect) ||
            candidate.X < winRect.Left - 24 || candidate.X > winRect.Right + 24 ||
            candidate.Y < winRect.Top - 24 || candidate.Y > winRect.Bottom + 40)
            return false;
        if (MonitorFromPoint(pt, 0) != IntPtr.Zero) // MONITOR_DEFAULTTONULL: zero-alloc hit test.
        {
            point = candidate;
            return true;
        }
        return false;
    }

    public static bool TryGetWindowBounds(IntPtr window, out System.Drawing.Rectangle bounds)
    {
        bounds = default;
        if (window == IntPtr.Zero || !GetWindowRect(window, out var r)) return false;
        bounds = new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    private static (System.Drawing.Point? Point, System.Drawing.Rectangle? WindowBounds) ReadElementBottom(IntPtr expectedWindow, AutomationElement focused)
    {
        try
        {
            var props = focused.Current;
            if (props.IsOffscreen || !props.IsEnabled || props.IsPassword) return (null, null);
            if (expectedWindow != GetForegroundWindow()) return (null, null);
            var rect = props.BoundingRectangle;
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0 ||
                !double.IsFinite(rect.Left) || !double.IsFinite(rect.Top) ||
                !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height))
                return (null, null);
            if (!TryGetWindowBounds(expectedWindow, out var winBounds)) return (null, null);
            // Skip full-window canvases/documents so the pill doesn't hug the bottom taskbar edge.
            if (rect.Height > winBounds.Height * 0.85) return (null, null);
            int x = (int)Math.Round(rect.Left + Math.Min(rect.Width / 2, 140));
            int y = (int)Math.Round(rect.Bottom);
            var candidate = new System.Drawing.Point(x, y);
            if (candidate.X < winBounds.Left - 20 || candidate.X > winBounds.Right + 20 ||
                candidate.Y < winBounds.Top - 20 || candidate.Y > winBounds.Bottom + 40) return (null, null);
            if (MonitorFromPoint(new NativePoint(candidate.X, candidate.Y), 0) != IntPtr.Zero)
                return (candidate, winBounds);
            return (null, null);
        }
        catch (Exception ex) when (ex is COMException or ElementNotAvailableException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            return (null, null);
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

    private static Input UnicodeKey(char ch, bool up) => new()
    {
        Type = 1,
        Data = new InputData
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = 0,
                ScanCode = ch,
                Flags = up ? 0x0006u : 0x0004u // KEYEVENTF_UNICODE | (KEYEVENTF_KEYUP)
            }
        }
    };

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr GetForegroundWindow();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string? title);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern IntPtr GetPropW(IntPtr window, string name);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetWindowRect(IntPtr window, out NativeWindowRect rect);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr window, ref NativePoint point);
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
    private struct NativePoint(int x, int y)
    {
        public int X = x, Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeWindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    internal struct Input { public uint Type; public InputData Data; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }
}
