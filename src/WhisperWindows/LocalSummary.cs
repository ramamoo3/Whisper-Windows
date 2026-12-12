using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;

namespace WhisperWindows;

// A private runtime and a distinct store per selection. Never issue a pull or
// delete to the user's server, even when an installed executable is reused.
internal static class LocalSummary
{
    internal static readonly ModelFile Bundle = new("Ollama for Windows","ollama-windows-amd64.zip",1770695005,
        "8c07d3b7cdc20d8d5a5e129b44f2001e1bd55a06623c448ddcfa91673103f0a8",
        "https://github.com/ollama/ollama/releases/download/v0.40.22/ollama-windows-amd64.zip?download=1");
    internal const string Runtime="runtime-v0.40.22";
    internal static string? Executable(string root)
    {
        var local=Path.Combine(root,Runtime,"ollama.exe");
        return File.Exists(local) && Owned(root,Runtime,Runtime) ? local : OllamaStartup.Find();
    }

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
        if (id!=Runtime && !Guid.TryParseExact(id,"N",out _)) throw new InvalidDataException("Invalid private folder.");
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
        if(id==null || tag==null || (id==Runtime ? tag!=Runtime : Notes.Known(tag)==null)) return false;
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

    private static async Task<string> Prepare(string root,IProgress<string> progress,CancellationToken token)
    {
        if(Executable(root) is string exe) return exe;
        var path=Store(root,Runtime);
        if(Directory.Exists(path)) throw new IOException("The private Ollama installation needs repair.");
        var temp=Store(root,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var archive=await Bundle.Ensure(temp,progress,token);
            progress.Report("Unpacking Ollama…");
            await ZipFile.ExtractToDirectoryAsync(archive,temp,token);
            File.Delete(archive);
            token.ThrowIfCancellationRequested();
            if(!File.Exists(Path.Combine(temp,"ollama.exe"))) throw new InvalidDataException("Missing Ollama executable.");
            Record(root,Path.GetFileName(temp),Runtime);
            Directory.Move(temp,path);
            return Path.Combine(path,"ollama.exe");
        }
        finally { if(Directory.Exists(temp)) Discard(temp); }
    }

    internal static ProcessStartInfo PrivateStart(string exe,string folder,int port)
    {
        var info=OllamaStartup.StartInfo(exe);
        info.Environment["OLLAMA_HOST"]="127.0.0.1:"+port;
        info.Environment["OLLAMA_MODELS"]=folder;
        info.Environment["OLLAMA_NOPRUNE"]="1";
        // Keep the model loaded between chunks. The child exits after one meeting.
        info.Environment["OLLAMA_KEEP_ALIVE"]="5m";
        info.Environment["OLLAMA_MAX_LOADED_MODELS"]="1";
        return info;
    }

    internal static async Task Run(string exe,string folder,Func<HttpClient,Task> action,CancellationToken token)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})
        {BaseAddress=new Uri($"http://127.0.0.1:{port}/api/"),Timeout=TimeSpan.FromMinutes(4)};
        token.ThrowIfCancellationRequested();
        using var child=Process.Start(PrivateStart(exe,folder,port)) ?? throw new IOException("Ollama failed to start.");
        var previous=Notes.PrivateClient.Value;
        Notes.PrivateClient.Value=client;
        try
        {
            using var startup=CancellationTokenSource.CreateLinkedTokenSource(token);
            startup.CancelAfter(TimeSpan.FromSeconds(25));
            while(true)
            {
                if(child.HasExited) throw new IOException("Private Ollama stopped during startup.");
                try { await Notes.Installed(startup.Token); break; }
                catch(HttpRequestException ex) when(OllamaStartup.Refused(ex)) { await Task.Delay(200,startup.Token); }
            }
            if(child.HasExited) throw new IOException("Private Ollama is unavailable.");
            await action(client);
        }
        finally
        {
            Notes.PrivateClient.Value=previous;
            try { if(!child.HasExited) child.Kill(entireProcessTree:true); }
            catch(InvalidOperationException) { }
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    internal static async Task Pull(HttpClient client,string tag,IProgress<string> progress,CancellationToken token)
    {
        if(!Notes.Catalog.Any(c=>c.Name==tag)) throw new InvalidDataException("Choose a model from the list.");
        using var request=new HttpRequestMessage(HttpMethod.Post,"pull"){Content=JsonContent.Create(new {model=tag,stream=true})};
        using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        using var lines=new StreamReader(await response.Content.ReadAsStreamAsync(token));
        string? last=null;
        while(await lines.ReadLineAsync(token) is string line)
        {
            using var doc=JsonDocument.Parse(line);
            var item=doc.RootElement;
            if(item.TryGetProperty("error",out var error)) throw new IOException(error.GetString());
            var status=item.GetProperty("status").GetString();
            if(status=="success") return;
            var message=item.TryGetProperty("total",out var total) && total.GetInt64()>0 && item.TryGetProperty("completed",out var done)
                ? $"{tag} · {done.GetInt64()*100/total.GetInt64()}%" : status;
            if(message!=null && last!=message) progress.Report(last=message);
        }
        throw new IOException("Download interrupted. Try again.");
    }

    internal static async Task<string> Download(string root,string tag,IProgress<string> progress,CancellationToken token)
    {
        if(!Notes.Catalog.Any(c=>c.Name==tag)) throw new InvalidDataException("Unknown model.");
        CheckPath(root);
        bool newRuntime=Executable(root)==null;
        var exe=await Prepare(root,progress,token);
        if(exe==Path.Combine(root,Runtime,"ollama.exe") && !Owned(root,Runtime,Runtime,true))
            throw new IOException("Private Ollama installation changed. Check the runtime folder.");
        var id=Guid.NewGuid().ToString("N");
        var path=Store(root,id);
        Directory.CreateDirectory(path);
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromHours(2));
            await Run(exe,path,async client=>
            {
                await Pull(client,tag,progress,timeout.Token);
                if(!await Notes.IsLocalChat(tag,timeout.Token)) throw new InvalidDataException("A local chat model is required.");
            },timeout.Token);
            token.ThrowIfCancellationRequested();
            Record(root,id,tag);
            return id;
        }
        catch
        {
            Discard(path);
            if(newRuntime) Remove(root,Runtime,Runtime);
            throw;
        }
    }

    internal static async Task Summarize(string root,string id,string tag,Func<Task> action,CancellationToken token)
    {
        if(!Owned(root,id,tag) || Executable(root) is not string exe)
            throw new IOException("Download the local summary model again in Settings.");
        if(exe==Path.Combine(root,Runtime,"ollama.exe") && !Owned(root,Runtime,Runtime,true))
            throw new IOException("Private Ollama installation changed. Check the runtime folder.");
        await Run(exe,Store(root,id),_=>action(),token);
    }
}
