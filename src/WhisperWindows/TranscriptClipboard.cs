using System.Runtime.InteropServices;

namespace WhisperWindows;

internal static class TranscriptClipboard
{
    private const uint CfText = 1;
    private const uint CfOemText = 7;
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;
    private const long MaxSnapshotBytes = 8 * 1024 * 1024;

    private static readonly PrivacyFormats Privacy = new(
        RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"),
        RegisterClipboardFormatW("CanIncludeInClipboardHistory"),
        RegisterClipboardFormatW("CanUploadToCloudClipboard"));
    private static readonly HashSet<uint> RestorableFormats = BuildRestorableFormats();

    internal readonly record struct PrivacyFormats(uint ExcludeMonitor,uint History,uint Cloud)
    {
        internal bool Available=>ExcludeMonitor!=0 || History!=0 && Cloud!=0;
        internal bool IsMarker(uint format)=>format==ExcludeMonitor || format==History || format==Cloud;

        // Windows recognizes either the combined opt-out or both zero DWORDs.
        // Write them before the payload so a failed marker cannot expose text.
        internal void Apply(Action<uint,byte[]> write)
        {
            var zero=new byte[sizeof(uint)];
            if(ExcludeMonitor!=0) write(ExcludeMonitor,zero);
            if(History!=0) write(History,zero);
            if(Cloud!=0) write(Cloud,zero);
        }
    }

    private static HashSet<uint> BuildRestorableFormats()
    {
        var set = new HashSet<uint> { CfText, CfOemText, CfUnicodeText };
        foreach (var name in new[] { "HTML Format", "Rich Text Format", "UniformResourceLocatorW", "CSV" })
        {
            uint id = RegisterClipboardFormatW(name);
            if (id != 0) set.Add(id);
        }
        return set;
    }

    internal sealed record Snapshot(List<(uint Format, byte[] Data)> Items, bool WasEmpty, bool HadUnsupported)
    {
        internal bool CanRestore => !HadUnsupported && (WasEmpty ? Items.Count==0 : Items.Count>0);
    }

    internal static uint SequenceNumber => GetClipboardSequenceNumber();

    internal static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

    // EmptyClipboard assigns ownership to the HWND passed to OpenClipboard.
    // A null owner can clear the old text and then fail to publish the new one.
    // The main window has a handle even when launched directly into the tray.
    private static bool OpenForWrite()
    {
        var app=System.Windows.Application.Current;
        if(app==null || !app.CheckAccess() || app.MainWindow is not { } window) return false;
        return OpenWithOwner(new System.Windows.Interop.WindowInteropHelper(window).Handle,OpenClipboard);
    }

    internal static bool OpenWithOwner(nint owner,Func<nint,bool> open)=>owner!=0 && open(owner);

    // Non-blocking single-attempt Win32 write so CopyAsync's async retry backoff
    // does not stack on top of WPF Clipboard.SetText's synchronous Thread.Sleep loop.
    // Sets Windows history and cloud-sync exclusion formats by default.
    internal static void SetTextDirect(string text) => SetText(text, excludeFromHistory: true);

    internal static uint SetText(string text, bool excludeFromHistory)
    {
        if (excludeFromHistory && !Privacy.Available)
            throw new ExternalException("Windows clipboard privacy options are unavailable.");
        if(text.Contains('\0')) throw new ExternalException("Cannot copy text containing a null character.");
        int byteCount = checked((text.Length + 1) * sizeof(char));
        byte[] utf16 = new byte[byteCount];
        Buffer.BlockCopy(text.ToCharArray(), 0, utf16, 0, text.Length * sizeof(char));
        if (!OpenForWrite())
            throw new ExternalException("Clipboard unavailable or busy.");
        try
        {
            if (!EmptyClipboard())
                throw new ExternalException("Could not clear clipboard.", Marshal.GetHRForLastWin32Error());
            if (excludeFromHistory) Privacy.Apply(SetBytes);
            SetBytes(CfUnicodeText, utf16);
            // A later write by another application must not become our restore token.
            return GetClipboardSequenceNumber();
        }
        finally { CloseClipboard(); }
    }

    internal static Snapshot? CaptureSnapshot()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                if (attempt == 2) return null;
                Thread.Sleep(25);
                continue;
            }
            try
            {
                var items = new List<(uint Format, byte[] Data)>();
                long totalBytes = 0;
                bool hadAny = false;
                bool hadUnsupported = false;
                uint format = 0;
                while ((format = EnumClipboardFormats(format)) != 0)
                {
                    hadAny = true;
                    // Restore always adds fresh opt-outs, regardless of the source app.
                    if (Privacy.IsMarker(format))
                        continue;
                    if (!RestorableFormats.Contains(format))
                    {
                        // Standard synthesized text formats accompany CF_UNICODETEXT; ignore locale.
                        if (format != 16) hadUnsupported = true;
                        continue;
                    }
                    IntPtr handle = GetClipboardData(format);
                    if (handle == IntPtr.Zero) { hadUnsupported = true; continue; }
                    nuint size = GlobalSize(handle);
                    if (size == 0 || (long)size > MaxSnapshotBytes || totalBytes + (long)size > MaxSnapshotBytes)
                    {
                        hadUnsupported = true;
                        continue;
                    }
                    IntPtr ptr = GlobalLock(handle);
                    if (ptr == IntPtr.Zero) { hadUnsupported = true; continue; }
                    try
                    {
                        var bytes = new byte[(int)size];
                        Marshal.Copy(ptr, bytes, 0, bytes.Length);
                        items.Add((format, bytes));
                        totalBytes += bytes.Length;
                    }
                    finally { GlobalUnlock(handle); }
                }
                return new Snapshot(items, WasEmpty: !hadAny, HadUnsupported: hadUnsupported);
            }
            finally { CloseClipboard(); }
        }
        return null;
    }

    // Restores the pre-dictation clipboard only if no other app modified it since our write.
    internal static bool RestoreSnapshot(Snapshot? snapshot, uint expectedSequence)
    {
        if (snapshot is null || !snapshot.CanRestore || expectedSequence==0) return false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetClipboardSequenceNumber() != expectedSequence) return false;
            if (!OpenForWrite())
            {
                if (attempt == 2) return false;
                Thread.Sleep(25);
                continue;
            }
            try
            {
                return RestoreLocked(snapshot, expectedSequence, GetClipboardSequenceNumber(), Privacy, EmptyClipboard, SetBytes);
            }
            catch (ExternalException) { return false; }
            finally { CloseClipboard(); }
        }
        return false;
    }

    // Restoring is a new clipboard write, even if the old item was excluded
    // from history. Never resubmit a recap or another app's text to sync.
    internal static bool RestoreLocked(Snapshot snapshot,uint expectedSequence,uint currentSequence,
        PrivacyFormats privacy,Func<bool> clear,Action<uint,byte[]> write)
    {
        if(expectedSequence==0 || currentSequence!=expectedSequence || !snapshot.CanRestore ||
            !snapshot.WasEmpty && !privacy.Available || !clear()) return false;
        if(snapshot.WasEmpty) return true;
        privacy.Apply(write);
        foreach(var (format,data) in snapshot.Items)
            if(!privacy.IsMarker(format)) write(format,data);
        return true;
    }

    private static void SetBytes(uint format, byte[] bytes)
    {
        IntPtr hGlobal = GlobalAlloc(GmemMoveable, (nuint)bytes.Length);
        if (hGlobal == IntPtr.Zero) throw new OutOfMemoryException();
        IntPtr ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            throw new ExternalException("Could not lock clipboard buffer.");
        }
        try
        {
            if (bytes.Length!=0)
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
        }
        finally { GlobalUnlock(hGlobal); }
        if (SetClipboardData(format, hGlobal) == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            throw new ExternalException("Could not write clipboard data.", Marshal.GetHRForLastWin32Error());
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterClipboardFormatW(string formatName);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetClipboardSequenceNumber();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint EnumClipboardFormats(uint format);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetClipboardData(uint format);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool EmptyClipboard();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool CloseClipboard();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nuint GlobalSize(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalLock(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool GlobalUnlock(IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalFree(IntPtr handle);

    // Retry a busy clipboard, but never write again after a successful write.
    // If another app replaces the text, keep the newer clipboard item intact.
    internal static async Task<bool> CopyAsync(string text, Action<string> write,
        Func<string> read, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { write(text); }
            catch (ExternalException)
            {
                if (attempt == 3) return false;
                await Task.Delay(40 << attempt, token);
                continue;
            }
            await Task.Delay(50, token);
            return await MatchesAsync(text, read, token);
        }
        return false;
    }

    internal static async Task<bool> MatchesAsync(string text, Func<string> read, CancellationToken token)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return string.Equals(read(), text, StringComparison.Ordinal); }
            catch (ExternalException)
            {
                if (attempt == 3) return false;
                await Task.Delay(40 << attempt, token);
            }
        }
        return false;
    }
}
