using System.IO;
using System.Text;

namespace WhisperWindows;

internal static class AppLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string _logPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Whisper Windows", "logs", "app.log");

    internal static string LogPath => _logPath;

    internal static void Configure(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory)) return;
        lock (Gate)
            _logPath = Path.Combine(dataDirectory, "logs", "app.log");
    }

    internal static void Write(string category, Exception? ex, string? message = null)
    {
        try
        {
            var line = FormatEntry(DateTimeOffset.Now, category, ex, message);
            lock (Gate)
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var info = new FileInfo(_logPath);
                if (info.Exists && info.Length >= MaxBytes)
                {
                    var old = _logPath + ".old";
                    File.Move(_logPath, old, overwrite: true);
                }
                File.AppendAllText(_logPath, line, Encoding.UTF8);
            }
        }
        catch (Exception) { }
    }

    internal static string FormatEntry(DateTimeOffset timestamp, string category, Exception? ex, string? message = null)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz")).Append("] [").Append(category).Append(']');
        if (!string.IsNullOrWhiteSpace(message))
            sb.Append(' ').Append(Redact(message));
        if (ex is not null)
        {
            sb.Append(' ').Append(ex.GetType().FullName).Append(": ").Append(Redact(ex.Message));
            if (!string.IsNullOrWhiteSpace(ex.StackTrace))
                sb.AppendLine().Append(Redact(ex.StackTrace));
        }
        sb.AppendLine();
        return sb.ToString();
    }

    internal static string Redact(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
