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

    // Read the installed package list as data. Never run the previous script.
    // Walk the directory ourselves so a manifest cannot direct cleanup elsewhere.
    public static void CheckUpgrade(string folder)
    {
        const string script="Uninstall-WhisperWindows.ps1";
        var manifest=Path.Combine(folder,script);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0 ||
           !File.Exists(manifest) || (File.GetAttributes(manifest)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Cannot verify the previous installation. Move the app folder to a safe location first.");
        var paths=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase){script};
        bool started=false,finished=false;
        foreach(var line in File.ReadLines(manifest))
        {
            if(!started) { started=line=="$packageList = @'"; continue; }
            if(line=="'@") { finished=true; break; }
            paths.Add(line);
        }
        if(!finished || !paths.Contains("WhisperWindows.exe"))
            throw new IOException("The previous app file list is incomplete. Keep a backup before reinstalling.");
        void Walk(string dir)
        {
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Move linked files or folders out of the app directory before updating.");
                if(item is DirectoryInfo sub) Walk(sub.FullName);
                else if(!paths.Contains(Path.GetRelativePath(folder,item.FullName)))
                    throw new IOException($"Move this extra file outside the app directory before updating:\n{item.FullName}");
            }
        }
        Walk(folder);
    }

    public static void CleanUpgrade(string backup)
    {
        try
        {
            CheckUpgrade(backup);
            // Never recursively delete the old install. Remove only checked files.
            var files=Directory.GetFiles(backup,"*",SearchOption.AllDirectories);
            var directories=Directory.GetDirectories(backup,"*",SearchOption.AllDirectories);
            CheckUpgrade(backup);
            foreach(var file in files) File.Delete(file);
            Array.Sort(directories,(a,b)=>b.Length.CompareTo(a.Length));
            foreach(var dir in directories) Directory.Delete(dir,false);
            Directory.Delete(backup,false);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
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
