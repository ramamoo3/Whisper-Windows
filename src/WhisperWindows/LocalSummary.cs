using System.IO;
using System.Text.Json;

namespace WhisperWindows;

internal static partial class LocalSummary
{
    internal static void CheckPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\"))
            throw new IOException("Choose a local drive.");
        for (string? item=Path.GetFullPath(path);item!=null;item=Path.GetDirectoryName(item))
            if ((File.Exists(item)||Directory.Exists(item)) && File.GetAttributes(item).HasFlag(FileAttributes.ReparsePoint))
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
    internal record Asset(string File,long Size,long Modified);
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
            else if (path!=marker) yield return path;
        }
    }
    private static Asset[] Inventory(string path) => Files(path,Path.Combine(path,Marker)).Order().Select(file=>
    {
        var info=new FileInfo(file);
        return new Asset(Path.GetRelativePath(path,file),info.Length,info.LastWriteTimeUtc.Ticks);
    }).ToArray();

    internal static void Record(string root,string id,string tag)
    {
        var path=Store(root,id);
        using var file=File.Open(Path.Combine(path,Marker),FileMode.CreateNew);
        JsonSerializer.Serialize(file,new Receipt(tag,Inventory(path)));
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
            return receipt?.Tag==tag && (!checkFiles || Inventory(path).SequenceEqual(receipt.Files));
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
        // Windows may retain the runtime DLLs briefly after the child exits.
        for(int i=0;i<5;i++)
        {
            if(await Task.Run(()=>Remove(root,id,tag))) return true;
            if(!Owned(root,id,tag,true)) return false;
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
