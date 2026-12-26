namespace WhisperWindows.Setup;

internal static class InstallRegistration
{
    internal static string StartupCommand(string executable) => $"\"{executable}\" --background";

    internal static string UninstallCommand(string script)
    {
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        return $"\"{shell}\" -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File \"{script}\"";
    }

    internal static string UninstallerDigest(string script)
    {
        if ((File.GetAttributes(script) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Cannot register a linked uninstaller.");
        using var file = File.OpenRead(script);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
    }
}
