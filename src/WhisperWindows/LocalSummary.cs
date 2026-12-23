using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WhisperWindows;

internal static partial class LocalSummary
{
    private const uint CloudTagMask = 0xFFFF0FFF;
    private const uint CloudTagValue = 0x9000001A; // IO_REPARSE_TAG_CLOUD .. IO_REPARSE_TAG_CLOUD_F
    private const uint OneDriveTag = 0x80000021;   // IO_REPARSE_TAG_ONEDRIVE

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Win32FindData
    {
        public uint FileAttributes;
        public uint CreationTimeLow, CreationTimeHigh;
        public uint LastAccessTimeLow, LastAccessTimeHigh;
        public uint LastWriteTimeLow, LastWriteTimeHigh;
        public uint FileSizeHigh, FileSizeLow;
        public uint Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateFileName;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr FindFirstFileW(string fileName, out Win32FindData data);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool FindClose(IntPtr handle);

    private static bool IsDisallowedReparsePoint(string item, bool allowCloud)
    {
        if (!allowCloud) return true;
        var probe = Path.TrimEndingDirectorySeparator(item);
        if (probe.Length <= 2) return true;
        var handle = FindFirstFileW(probe, out var data);
        if (handle == new IntPtr(-1)) return true;
        try
        {
            uint tag = data.Reserved0;
            bool isCloud = (tag & CloudTagMask) == CloudTagValue || tag == OneDriveTag;
            return !isCloud;
        }
        finally { FindClose(handle); }
    }

    internal static void CheckPath(string path, bool allowCloud = false)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new IOException("Choose a local drive.");
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { throw new IOException("Choose a valid local folder."); }
        if (full.Length < 3 || !char.IsAsciiLetter(full[0]) || full[1] != ':' || full[2] != '\\')
            throw new IOException("Choose a local drive.");
        if (new DriveInfo(full[..3]).DriveType == DriveType.Network)
            throw new IOException("Choose a local drive.");
        for (string? item = full; item != null; item = Path.GetDirectoryName(item))
            if ((File.Exists(item) || Directory.Exists(item)) &&
                File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint) &&
                IsDisallowedReparsePoint(item, allowCloud))
                throw new IOException("Choose a folder without symbolic links or junctions.");
    }

    private static string Store(string root,string id)
    {
        if (!Guid.TryParseExact(id,"N",out _)) throw new InvalidDataException("Invalid private folder.");
        var path=Path.Combine(root,id);
        CheckPath(path);
        return path;
    }

    // Only clean the exact inventory created in a fresh private folder.
    internal record Asset(string File,long Size,long Modified,string? Sha256=null);
    internal record Receipt(string Tag,Asset[] Files);
    private const string Marker="whisper-owned.json";
    private static IEnumerable<string> Files(string folder,string marker)
    {
        foreach(var path in Directory.EnumerateFileSystemEntries(folder))
        {
            CheckPath(path);
            if (Directory.Exists(path))
            {
                foreach (var child in Files(path,marker)) yield return child;
            }
            else if (!string.Equals(path,marker,StringComparison.OrdinalIgnoreCase)) yield return path;
        }
    }

    private static bool IsExecutableBinary(string path) =>
        path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase);

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static Asset[] Inventory(string path,bool hashBinaries=true) => Files(path,Path.Combine(path,Marker))
        .Order(StringComparer.OrdinalIgnoreCase).Select(file=>
    {
        var info=new FileInfo(file);
        string? digest = hashBinaries && IsExecutableBinary(file) ? HashFile(file) : null;
        return new Asset(Path.GetRelativePath(path,file),info.Length,info.LastWriteTimeUtc.Ticks,digest);
    }).ToArray();

    internal static void Record(string root,string id,string tag)
    {
        var path=Store(root,id);
        using var file=File.Open(Path.Combine(path,Marker),FileMode.CreateNew);
        JsonSerializer.Serialize(file,new Receipt(tag,Inventory(path,hashBinaries:true)));
    }

    internal static bool Owned(string root,string? id,string? tag,bool checkFiles=false)
    {
        if(id==null || tag==null || !IsLlama(tag)) return false;
        try
        {
            var path=Store(root,id);
            var file=Path.Combine(path,Marker);
            CheckPath(file);
            var receipt=JsonSerializer.Deserialize<Receipt>(File.ReadAllText(file));
            if(receipt?.Tag!=tag || receipt.Files==null) return false;
            if(!checkFiles) return true;
            bool hasHashes=receipt.Files.Any(f=>f.Sha256!=null);
            var expected=receipt.Files.OrderBy(f=>f.File,StringComparer.OrdinalIgnoreCase).ToArray();
            return Inventory(path,hashBinaries:hasHashes).SequenceEqual(expected);
        }
        catch(Exception) { return false; }
    }

    internal static bool Remove(string root,string id,string tag)
    {
        if(!Owned(root,id,tag,true)) return false;
        try { Discard(Store(root,id)); return true; }
        catch(IOException) { return false; }
        catch(UnauthorizedAccessException) { return false; }
    }

    internal static async Task<bool> RemoveAsync(string root,string id,string tag)
    {
        if(!await Task.Run(()=>Owned(root,id,tag,true))) return false;
        // Windows may retain the runtime DLLs briefly after the child exits.
        for(int i=0;i<5;i++)
        {
            try { Discard(Store(root,id)); return true; }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            if(!await Task.Run(()=>Owned(root,id,tag,false))) return false;
            await Task.Delay(300);
        }
        return false;
    }

    // Used only on unpublished, freshly created staging directories or a
    // verified inventory. Never traverse links or follow receipt file paths.
    private static void Discard(string folder)
    {
        CheckPath(folder);
        foreach(var path in Directory.EnumerateFileSystemEntries(folder))
        {
            CheckPath(path);
            if(Directory.Exists(path)) Discard(path);
            else File.Delete(path);
        }
        Directory.Delete(folder);
    }

    internal static async Task Summarize(string root,string id,string tag,Func<Task> action,CancellationToken token,ServerOptions? options=null)
    {
        if(!Owned(root,id,tag,true)) throw new IOException("The private model changed. Download it again in Settings.");
        if(!Notes.Known(tag)!.Fits(Notes.FreeGB())) throw new IOException("Low available memory. Try a smaller model.");
        await RunLlama(Store(root,id),tag,action,token,options);
    }
}
