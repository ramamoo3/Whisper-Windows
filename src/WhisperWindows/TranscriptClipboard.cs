using System.Runtime.InteropServices;

namespace WhisperWindows;

internal static class TranscriptClipboard
{
    internal static bool HasWords(string text) => text.Any(char.IsLetterOrDigit);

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
