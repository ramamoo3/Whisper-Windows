using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace WhisperWindows;

internal static partial class LocalSummary
{
    internal const string Instruct = "Qwen3 4B Instruct 2507";
    private static ModelFile Qwen(string size,long bytes,string hash,string revision) =>
        new($"Qwen 3.5 {size}B","summary.gguf",bytes,hash,
            $"https://huggingface.co/unsloth/Qwen3.5-{size}B-GGUF/resolve/{revision}/Qwen3.5-{size}B-Q4_K_M.gguf");

    private sealed record CatalogEntry(
        ModelFile File,
        string Description,
        string Tier,
        bool Offered,
        RecommendationKind Recommendation = RecommendationKind.None)
    {
        internal Notes.Choice Choice => new("llama.cpp · " + File.Label, File.Size, Description, Tier: Tier);
    }

    private enum RecommendationKind { None, Light, Mid, HeavyGpu }

    private static readonly CatalogEntry[] Catalog = [
        new(Qwen("2",1280835840,"aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223","f6d5376be1edb4d416d56da11e5397a961aca8ae"),
            "Small download. Can mix up topics in multi-part discussions. Verify claims.", "Light", Offered: true, RecommendationKind.Light),
        new(Qwen("4",2740937888,"00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4","e87f176479d0855a907a41277aca2f8ee7a09523"),
            "Try for short, focused discussions (2–5 min). Check for missing topics in longer notes.", "Medium", Offered: true, RecommendationKind.Mid),
        new(Qwen("9",5680522464,"03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8","3885219b6810b007914f3a7950a8d1b469d598a5"),
            "More detail in our 8-minute test, but inconsistent on shorter clips. Verify apparent agreement.", "Heavy", Offered: true),
        new(new("LFM3 1.7B","summary.gguf",1099627808,"3793e1e6e2266919d6e015287221b41100175a98eddaba92e111aed3b05c93c4",
            "https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/cd0c74c575b5c416f3011b5b4c298077f26ca8c2/LFM3-1.7B-Q4_K_M.gguf"),
            "CPU only. Try short clips. Longer replies may be incomplete.", "CPU", Offered: false),
        new(new("Gemma 4 E2B","summary.gguf",3106738272,"740185b21d22ceb83a11c3aa62ad5842ef32c70f6096d756bbee85a1e4ec34b8",
            "https://huggingface.co/unsloth/gemma-4-E2B-it-GGUF/resolve/0314792d7f1f7e229411f620751375812bb9faf2/gemma-4-E2B-it-Q4_K_M.gguf"),
            "Fast drafts. Can miss topics or return excerpts for a short meeting.", "Medium", Offered: true),
        new(new("LokalBot v4 4B","summary.gguf",2741241952,"678f3d49c92ece8cd9425bad9e30cd626d35149b00f5dc2b661cb78ad9346ab0",
            "https://huggingface.co/stevyhacker/Qwen3.5-4B-LokalBot-GGUF/resolve/436552beb3961a08da84e76b82c7f2d9db1ff025/Qwen3.5-4B-LokalBot-v4-Q4_K_M.gguf"),
            "Community fine-tune (stevyhacker). Review causal claims and disagreements.", "Medium", Offered: true),
        new(new("Granite 4.1 8B","summary.gguf",5347914400,"ed902ac9eb6adce5a90c6a08c8ea201b50e23fdc5976d1cd0362006afac5309e",
            "https://huggingface.co/ibm-granite/granite-4.1-8b-GGUF/resolve/865b82c2e7970d82e3731278c88c57ae7138359c/granite-4.1-8b-Q4_K_M.gguf"),
            "High memory use. May return excerpts instead of a full recap.", "Heavy", Offered: false),
        new(new(Instruct,"summary.gguf",2497281120,"3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597",
            "https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf"),
            "Try for meeting drafts. Check opinions, implied reasons and missing topics against the transcript.", "Medium", Offered: true, RecommendationKind.HeavyGpu)
    ];

    private static readonly ModelFile[] Weights = Catalog.Select(e => e.File).ToArray();
    internal static readonly Notes.Choice[] Downloads = Catalog.Select(e => e.Choice).ToArray();
    // Keep existing installations usable and eligible for verified cleanup.
    internal static IEnumerable<Notes.Choice> Offered(Notes.Choice? installed) =>
        Catalog.Where(e => e.Offered || e.Choice == installed).Select(e => e.Choice);
    internal static Notes.Choice Recommended(double free, ulong gpu = 0)
    {
        var kind = free >= 8 && gpu >= 4_000_000_000 ? RecommendationKind.HeavyGpu
            : free >= 7 ? RecommendationKind.Mid : RecommendationKind.Light;
        return Catalog.First(e => e.Recommendation == kind).Choice;
    }
    internal static bool IsLlama(string? tag)=>Downloads.Any(x=>x.Name==tag);

    internal static async Task CopyLlama(string source,string target,string id,string tag,CancellationToken token)
    {
        if(!IsLlama(tag) || !Owned(source,id,tag,true))
            throw new IOException("The private summary folder changed. Check the files before moving models.");
        var from=Store(source,id);
        var to=Store(target,id);
        if(Directory.Exists(to)) throw new IOException("A summary folder already exists at the destination.");
        var written=new List<string>();
        Directory.CreateDirectory(to);
        try
        {
            foreach(var file in Inventory(from))
            {
                token.ThrowIfCancellationRequested();
                if(Path.GetFileName(file.File)!=file.File) throw new IOException("Unexpected summary subfolder.");
                var output=Path.Combine(to,file.File);
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using(var input=File.OpenRead(Path.Combine(from,file.File)))
                await using(var copy=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                {
                    written.Add(output);
                    byte[] buffer=new byte[131072];
                    int n;
                    while((n=await input.ReadAsync(buffer,token))>0)
                    {
                        hash.AppendData(buffer,0,n);
                        await copy.WriteAsync(buffer.AsMemory(0,n),token);
                    }
                }
                using var verify=File.OpenRead(output);
                var digest=await SHA256.HashDataAsync(verify,token);
                if(!hash.GetHashAndReset().SequenceEqual(digest))
                    throw new IOException("Could not verify the summary model copy.");
            }
            token.ThrowIfCancellationRequested();
            if(!Owned(source,id,tag,true) || Directory.EnumerateFileSystemEntries(to).Count()!=written.Count)
                throw new IOException("Model files changed during the move.");
            Record(target,id,tag);
        }
        catch
        {
            foreach(var file in written)
                try { File.Delete(file); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            try { if(Directory.Exists(to) && !Directory.EnumerateFileSystemEntries(to).Any()) Directory.Delete(to); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    internal static async Task<string> InstallLlama(string root,string tag,IProgress<string> progress,CancellationToken token)
    {
        var index=Array.FindIndex(Downloads,x=>x.Name==tag);
        if(index<0) throw new InvalidDataException("Choose a listed llama.cpp model.");
        if(!Downloads[index].Fits(Notes.FreeGB())) throw new IOException("Low available RAM. Close other apps or select a smaller model.");
        var id=Guid.NewGuid().ToString("N");
        string path=Store(root,id);
        Directory.CreateDirectory(path);
        try
        {
            var bundled=Path.Combine(AppContext.BaseDirectory,"llama");
            if(!File.Exists(Path.Combine(bundled,"llama-server.exe")))
                throw new IOException("Reinstall Whisper Windows to restore llama.cpp.");
            CheckPath(bundled);
            foreach(var file in Directory.EnumerateFiles(bundled))
            {
                token.ThrowIfCancellationRequested();
                var name=Path.GetFileName(file);
                if(!IsLlamaRuntimeFile(name)) continue;
                CheckPath(file);
                File.Copy(file,Path.Combine(path,name));
            }
            if(!File.Exists(Path.Combine(path,"llama-server.exe"))) throw new IOException("Missing llama.cpp server.");
            await Weights[index].Ensure(path,progress,token);
            progress.Report("Checking llama.cpp and the new model…");
            if(!Downloads[index].Fits(Notes.FreeGB())) throw new IOException("Low available RAM. Close other apps or choose a smaller model.");
            await RunLlama(path,tag,()=>Task.CompletedTask,token);
            token.ThrowIfCancellationRequested();
            Record(root,id,tag);
            return id;
        }
        catch
        {
            for(int attempt=0;attempt<5;attempt++)
            {
                try { Discard(path); break; }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                {
                    if(attempt<4) await Task.Delay(300);
                }
            }
            throw;
        }
    }

    private static void Stop(Process child)
    {
        try { if(!child.HasExited) child.Kill(entireProcessTree:true); }
        catch(InvalidOperationException) { }
        catch(System.ComponentModel.Win32Exception) { }
    }

    internal sealed class KillOnCloseJob : SafeHandleZeroOrMinusOneIsInvalid
    {
        public KillOnCloseJob() : base(true) { }
        protected override bool ReleaseHandle() => CloseHandle(handle);

        internal static KillOnCloseJob? TryAttach(Process child)
        {
            KillOnCloseJob? job = null;
            try
            {
                job = CreateJobObjectW(IntPtr.Zero, null);
                if (job.IsInvalid) { job.Dispose(); return null; }
                var info = new JobObjectExtendedLimitInformation
                {
                    BasicLimitInformation = new JobObjectBasicLimitInformation { LimitFlags = 0x00002000 } // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                };
                int length = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
                if (!SetInformationJobObject(job, 9, ref info, (uint)length) ||
                    !AssignProcessToJobObject(job, child.Handle))
                {
                    job.Dispose();
                    return null;
                }
                return job;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                job?.Dispose();
                return null;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern KillOnCloseJob CreateJobObjectW(IntPtr attributes, string? name);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(KillOnCloseJob job, int infoClass, ref JobObjectExtendedLimitInformation info, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(KillOnCloseJob job, IntPtr process);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static bool IsLlamaRuntimeFile(string name) =>
        !(name.EndsWith("-impl.dll",StringComparison.OrdinalIgnoreCase) && !name.Equals("llama-server-impl.dll",StringComparison.OrdinalIgnoreCase)) &&
        (name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || name=="llama-server.exe" || name.StartsWith("LICENSE"));

    private static async Task RunLlama(string path,string tag,Func<Task> action,CancellationToken token)
    {
        for(int attempt=Downloads.Single(x=>x.Name==tag).Tier=="CPU"?2:0;attempt<3;attempt++)
        {
            token.ThrowIfCancellationRequested();
            using var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            var port=((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var key=RandomNumberGenerator.GetHexString(32);
            var alias=RandomNumberGenerator.GetHexString(32);
            var info=new ProcessStartInfo(Path.Combine(path,"llama-server.exe"))
                {WorkingDirectory=path,UseShellExecute=false,CreateNoWindow=true};
            foreach(var name in info.Environment.Keys.Where(x=>
                x.StartsWith("LLAMA_",StringComparison.OrdinalIgnoreCase) ||
                x.StartsWith("HF_",StringComparison.OrdinalIgnoreCase)).ToArray())
                info.Environment.Remove(name);
            info.Environment["LLAMA_API_KEY"]=key;
            foreach(var arg in new[]{"--model",Path.Combine(path,"summary.gguf"),"--host","127.0.0.1","--port",port.ToString(),
                "--alias",alias,"--offline","--no-webui","--no-slots","--parallel","1",
                "--ctx-size","8192","--cache-ram","256","--reasoning","off","--threads",Math.Clamp(Environment.ProcessorCount/2,1,8).ToString()})
                info.ArgumentList.Add(arg);
            if(attempt==0)
            {
                foreach(var arg in new[]{"--flash-attn","on","--cache-type-k","q8_0","--cache-type-v","q8_0"})
                    info.ArgumentList.Add(arg);
            }
            else if(attempt==2)
            {
                info.ArgumentList.Add("--device");
                info.ArgumentList.Add("none");
            }
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})
                {BaseAddress=new Uri($"http://127.0.0.1:{port}/v1/"),Timeout=TimeSpan.FromMinutes(6)};
            client.DefaultRequestHeaders.Authorization=new("Bearer",key);
            using var child=Process.Start(info) ?? throw new IOException("Could not start llama.cpp.");
            using var job=KillOnCloseJob.TryAttach(child);
            using var cancel=token.Register(()=>Stop(child));
            var previous=Notes.PrivateClient.Value;
            try
            {
                using var startup=CancellationTokenSource.CreateLinkedTokenSource(token);
                startup.CancelAfter(TimeSpan.FromMinutes(2));
                bool ready=false;
                try
                {
                    while(!child.HasExited)
                    {
                        try
                        {
                            using var response=await client.GetAsync("models",startup.Token);
                            if(response.IsSuccessStatusCode)
                            {
                                using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(startup.Token));
                                if(json.RootElement.TryGetProperty("data",out var data) && data.ValueKind==JsonValueKind.Array &&
                                    data.EnumerateArray().Any(m=>m.TryGetProperty("id",out var idProp) && idProp.GetString()==alias))
                                { ready=true;break; }
                            }
                        }
                        catch(HttpRequestException) {}
                        catch(JsonException) {}
                        await Task.Delay(250,startup.Token);
                    }
                }
                catch(OperationCanceledException) when(!token.IsCancellationRequested) { }
                if(!ready || child.HasExited) continue;
                Notes.PrivateClient.Value=client;
                await action();
                return;
            }
            finally
            {
                Notes.PrivateClient.Value=previous;
                await cancel.DisposeAsync();
                Stop(child);
                try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                catch(TimeoutException) { }
            }
        }
        token.ThrowIfCancellationRequested();
        throw new IOException("llama.cpp could not load the model. Try a smaller model or source excerpts.");
    }
}
