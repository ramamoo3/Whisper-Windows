using System.Security.Cryptography;

namespace WhisperWindows.Setup;

internal static class InstallRecovery
{
    // v0.62 shipped a different .NET runtime from newer builds.
    private const string OldDac = "mscordaccore_amd64_amd64_10.0.1526.53008.dll";
    private const string OldHash = "3EB536B8BD054C0B4A19332D25FFC90787F307B0367BAE4DC222417D8107D247";

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static void Validate(string folder, string payload)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Cannot install through a linked folder.\n{folder}");
        foreach (var file in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if ((file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0 &&
                file.Name.StartsWith("mscordaccore_", StringComparison.OrdinalIgnoreCase) &&
                file.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                if (file.Name == OldDac && Digest(file.FullName) == OldHash) continue;
                var source = Path.Combine(payload, file.Name);
                if (File.Exists(source) && Digest(file.FullName) == Digest(source)) continue;
            }
            throw new IOException($"Setup found other files in this folder. Move it to a safe location and rerun Setup.\n\n{folder}\n\nFound {file.Name}");
        }
    }

    public static void Clean(string backup, string payload)
    {
        try
        {
            var files = Directory.GetFiles(backup);
            Validate(backup, payload);
            foreach (var file in files) File.Delete(file);
            Directory.Delete(backup, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Preserve unexpected or locked files without interrupting registration.
        }
    }
}
