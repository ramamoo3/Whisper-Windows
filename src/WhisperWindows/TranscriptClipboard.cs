using System.Runtime.InteropServices;

namespace WhisperWindows;

internal static class TranscriptClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    internal static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

    // Non-blocking single-attempt Win32 write so CopyAsync's async retry backoff
    // does not stack on top of WPF Clipboard.SetText's synchronous Thread.Sleep loop.
    internal static void SetTextDirect(string text)
    {
        if (!OpenClipboard(IntPtr.Zero))
            throw new ExternalException("Clipboard is currently busy.", Marshal.GetHRForLastWin32Error());
        try
        {
            if (!EmptyClipboard())
                throw new ExternalException("Could not clear clipboard.", Marshal.GetHRForLastWin32Error());
            int byteCount = checked((text.Length + 1) * sizeof(char));
            IntPtr hGlobal = GlobalAlloc(GmemMoveable, (nuint)byteCount);
            if (hGlobal == IntPtr.Zero) throw new OutOfMemoryException();
            IntPtr ptr = GlobalLock(hGlobal);
            if (ptr == IntPtr.Zero)
            {
                GlobalFree(hGlobal);
                throw new ExternalException("Could not lock clipboard buffer.");
            }
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                Marshal.WriteInt16(ptr, text.Length * sizeof(char), 0);
            }
            finally { GlobalUnlock(hGlobal); }
            if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
            {
                GlobalFree(hGlobal);
                throw new ExternalException("Could not write clipboard text.", Marshal.GetHRForLastWin32Error());
            }
        }
        finally { CloseClipboard(); }
    }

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
