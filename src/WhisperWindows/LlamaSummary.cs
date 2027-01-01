using System.Diagnostics;
using System.IO;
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
    internal const int ContextSize = 8192;
    internal const string Instruct = "Qwen3 4B Instruct 2507";
    private static ModelFile Qwen(string size,long bytes,string hash,string revision) =>
        new($"Qwen 3.5 {size}B","summary.gguf",bytes,hash,
            $"https://huggingface.co/unsloth/Qwen3.5-{size}B-GGUF/resolve/{revision}/Qwen3.5-{size}B-Q4_K_M.gguf");

    internal static readonly ModelFile[] Weights=[
        Qwen("2",1280835840,"aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223","f6d5376be1edb4d416d56da11e5397a961aca8ae"),
        Qwen("4",2740937888,"00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4","e87f176479d0855a907a41277aca2f8ee7a09523"),
        Qwen("9",5680522464,"03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8","3885219b6810b007914f3a7950a8d1b469d598a5"),
        new("LFM3 1.7B","summary.gguf",1099627808,"3793e1e6e2266919d6e015287221b41100175a98eddaba92e111aed3b05c93c4",
            "https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/resolve/cd0c74c575b5c416f3011b5b4c298077f26ca8c2/LFM3-1.7B-Q4_K_M.gguf"),
        new("Gemma 4 E2B","summary.gguf",3106738272,"740185b21d22ceb83a11c3aa62ad5842ef32c70f6096d756bbee85a1e4ec34b8",
            "https://huggingface.co/unsloth/gemma-4-E2B-it-GGUF/resolve/0314792d7f1f7e229411f620751375812bb9faf2/gemma-4-E2B-it-Q4_K_M.gguf"),
        new("LokalBot v4 4B","summary.gguf",2741241952,"678f3d49c92ece8cd9425bad9e30cd626d35149b00f5dc2b661cb78ad9346ab0",
            "https://huggingface.co/stevyhacker/Qwen3.5-4B-LokalBot-GGUF/resolve/436552beb3961a08da84e76b82c7f2d9db1ff025/Qwen3.5-4B-LokalBot-v4-Q4_K_M.gguf"),
        new("Granite 4.1 8B","summary.gguf",5347914400,"ed902ac9eb6adce5a90c6a08c8ea201b50e23fdc5976d1cd0362006afac5309e",
            "https://huggingface.co/ibm-granite/granite-4.1-8b-GGUF/resolve/865b82c2e7970d82e3731278c88c57ae7138359c/granite-4.1-8b-Q4_K_M.gguf"),
        new(Instruct,"summary.gguf",2497281120,"3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597",
            "https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf"),
        new("Gemma 4 E4B QAT Q4_0","summary.gguf",5154941280,"676c35070db6dbe52f93e9c864ee0fba4eddea94b9c875d9cb10daff453fbaee",
            "https://huggingface.co/google/gemma-4-E4B-it-qat-q4_0-gguf/resolve/4b4a2c1d584be7264f87aac328a1bc739ce81b6c/gemma-4-E4B_q4_0-it.gguf"),
        new("Gemma 4 12B QAT Q4_0","summary.gguf",6975879296,"93567e57a8fe10b23569b9d9ec38cd005deedf71e29477c421a4b83f418a538b",
            "https://huggingface.co/google/gemma-4-12B-it-qat-q4_0-gguf/resolve/29d097773436b69ff9feafd636ab4cf873786537/gemma-4-12b-it-qat-q4_0.gguf"),
        new("Qwen 3.5 9B Q6_K","summary.gguf",7458301152,"91898433cf5ce0a8f45516a4cc3e9343b6e01d052d01f684309098c66a326c59",
            "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/3885219b6810b007914f3a7950a8d1b469d598a5/Qwen3.5-9B-Q6_K.gguf"),
        new("Qwen 3.5 9B Q8_0","summary.gguf",9527502048,"809626574d0cb43d4becfa56169980da2bb448f2299270f7be443cb89d0a6ae4",
            "https://huggingface.co/unsloth/Qwen3.5-9B-GGUF/resolve/3885219b6810b007914f3a7950a8d1b469d598a5/Qwen3.5-9B-Q8_0.gguf"),
        new("Gemma 4 12B UD-Q4_K_XL","summary.gguf",7366423360,"90fd944d227e9d9b68e7e2c7d5b57b79d4c66ed521b0919fbbd932cf834f6f8e",
            "https://huggingface.co/unsloth/gemma-4-12b-it-GGUF/resolve/fc034cfff751157913579611efad8462ac1be606/gemma-4-12b-it-UD-Q4_K_XL.gguf")
    ];
    internal static readonly Notes.Choice[] Downloads=Weights.Select((w,i)=>new Notes.Choice(
        "llama.cpp · "+w.Label,w.Size,i switch {
            0=>"Small download. Can mix up topics in multi-part discussions. Verify claims.",
            1=>"Try for short, focused discussions (2–5 min). Check for missing topics in longer notes.",
            2=>"More detail in our 8-minute test, but inconsistent on shorter clips. Verify apparent agreement.",
            4=>"Good speed without a graphics card. Can miss topics or return excerpts for a short meeting.",
            5=>"Meeting-tuned model. Review causal claims and disagreements.",
            6=>"High memory use. May return excerpts instead of a full recap.",
            7=>"Try for meeting drafts. Check opinions, implied reasons and missing topics against the transcript.",
            8=>"Text-only QAT. On a 4 GB card some layers will run on CPU.",
            9=>"Text-only QAT. Prefer 8–12 GB graphics memory and at least 13 GB available RAM.",
            10 or 11 or 12=>"Higher precision or larger weights. Prefer 12–16 GB graphics memory.",
            _=>"CPU only. Try short clips. Longer replies may be incomplete."
        },Tier:i switch {3 or 5 or 6=>"Advanced / Legacy",2 or 9=>"Mid",>=10=>"Powerful",_=>"Light"})).ToArray();
    // Keep existing installations usable and eligible for verified cleanup.
    internal static IEnumerable<Notes.Choice> Offered(Notes.Choice? installed) =>
        Downloads.Where(choice=>choice.Tier!="Advanced / Legacy" || choice==installed);
    internal static Notes.Choice Recommended(double free,ulong gpu=0)
    {
        // Keep host RAM for CPU fallback even when the GPU could hold the file.
        foreach(var (index,minimum) in new (int,ulong)[]{
            // Without a large graphics card, reading speed matters most. Gemma 4
            // E2B reads about half as fast again as Qwen 3.5 4B on a laptop CPU.
            (11,14_000_000_000),(10,11_000_000_000),(2,5_500_000_000),(7,3_500_000_000),(4,0),(7,0)})
            if(gpu>=minimum && Downloads[index].Fits(free)) return Downloads[index];
        return Downloads[0];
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

    private static string BundledServer()
    {
        var bundled=Path.Combine(AppContext.BaseDirectory,"llama");
        CheckPath(bundled);
        foreach(var name in new[]{"llama-server.exe","llama-server-impl.dll","llama.dll","mtmd.dll","ggml.dll","ggml-base.dll"})
        {
            var file=Path.Combine(bundled,name);
            if(!File.Exists(file)) throw new IOException("Reinstall Whisper Windows to restore llama.cpp.");
        }
        // Include dynamically selected CPU and GPU backends in the link check.
        foreach(var file in Directory.EnumerateFiles(bundled)) CheckPath(file);
        return bundled;
    }

    internal static void ExtractServer(string path,CancellationToken token)
    {
        foreach(var file in Directory.EnumerateFiles(BundledServer()))
        {
            token.ThrowIfCancellationRequested();
            var name=Path.GetFileName(file);
            if(!IsLlamaRuntimeFile(name)) continue;
            CheckPath(file);
            File.Copy(file,Path.Combine(path,name));
        }
    }

    internal static async Task<string> InstallLlama(string root,string tag,IProgress<string> progress,CancellationToken token,string? backend=null)
    {
        var index=Array.FindIndex(Downloads,x=>x.Name==tag);
        if(index<0) throw new InvalidDataException("Choose a listed llama.cpp model.");
        if(!Downloads[index].Fits(Notes.FreeGB())) throw new IOException("Low available RAM. Close other apps or select a smaller model.");
        var id=Guid.NewGuid().ToString("N");
        string path=Store(root,id);
        Directory.CreateDirectory(path);
        try
        {
            ExtractServer(path,token);
            await Weights[index].Ensure(path,progress,token);
            progress.Report("Checking llama.cpp and the new model…");
            if(!Downloads[index].Fits(Notes.FreeGB())) throw new IOException("Low available RAM. Close other apps or choose a smaller model.");
            await RunLlama(path,tag,()=>Task.CompletedTask,token,new ServerOptions(backend));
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

    internal sealed class ServerLifetime : IAsyncDisposable
    {
        internal Process Child { get; }
        private readonly CancellationTokenRegistration cancellation;

        internal ServerLifetime(ProcessStartInfo info,CancellationToken token)
        {
            Child=Process.Start(info) ?? throw new IOException("Could not start llama.cpp.");
            cancellation=token.Register(()=>Stop(Child));
        }

        public async ValueTask DisposeAsync()
        {
            using var child=Child;
            await cancellation.DisposeAsync();
            Stop(child);
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    internal sealed record ServerOptions(string? Device=null,bool TestQ8=false,string? TestWeights=null,
        Action<Process,bool>? Started=null,Action<string>? Diagnostic=null);

    private static readonly SemaphoreSlim ServerSlot=new(1,1);

    internal static Task RunLlama(string path,string tag,Func<Task> action,CancellationToken token,ServerOptions? options=null)=>
        Host(options?.TestWeights??Path.Combine(path,"summary.gguf"),null,tag==Downloads[3].Name,
            (_,_,_)=>action(),token,options);

    internal static async Task Host(string model,string? projector,bool forceCpu,
        Func<HttpClient,string,bool,Task> action,CancellationToken token,ServerOptions? options)
    {
        await ServerSlot.WaitAsync(token);
        try { await RunWorker(model,projector,forceCpu,action,token,options); }
        finally { ServerSlot.Release(); }
    }

    // Model folders may contain older server copies and are user-selectable.
    // Only the current application supplies executable code and the working directory.
    internal static ProcessStartInfo ServerStartInfo(string model,string? projector)
    {
        var runtime=BundledServer();
        var info=new ProcessStartInfo(Path.Combine(runtime,"llama-server.exe"))
            {WorkingDirectory=runtime,UseShellExecute=false,CreateNoWindow=true};
        foreach(var name in info.Environment.Keys.Where(x=>
            x.StartsWith("LLAMA_",StringComparison.OrdinalIgnoreCase) ||
            x.StartsWith("HF_",StringComparison.OrdinalIgnoreCase) ||
            x.Equals("GGML_BACKEND_PATH",StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(name);
        AddFile("--model",model);
        if(projector!=null) AddFile("--mmproj",projector);
        return info;

        void AddFile(string option,string path)
        {
            var file=Path.GetFullPath(path);
            CheckPath(file);
            info.ArgumentList.Add(option);
            info.ArgumentList.Add(file);
        }
    }

    private static async Task RunWorker(string model,string? projector,bool forceCpu,
        Func<HttpClient,string,bool,Task> action,CancellationToken token,ServerOptions? options)
    {
        bool cpu=forceCpu || options?.Device=="none";
        for(int attempt=cpu?1:0;attempt<2;attempt++)
        {
            token.ThrowIfCancellationRequested();
            using var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            var port=((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var key=RandomNumberGenerator.GetHexString(32);
            var alias=RandomNumberGenerator.GetHexString(32);
            var info=ServerStartInfo(model,projector);
            info.Environment["LLAMA_API_KEY"]=key;
            foreach(var arg in new[]{"--host","127.0.0.1","--port",port.ToString(),
                "--alias",alias,"--offline","--no-webui","--no-slots","--parallel","1",
                "--ctx-size",ContextSize.ToString(System.Globalization.CultureInfo.InvariantCulture),"--cache-ram","0","--threads",Math.Clamp(Environment.ProcessorCount/2,1,8).ToString()})
                info.ArgumentList.Add(arg);
            if(projector==null)
            {
                info.ArgumentList.Add("--reasoning");
                info.ArgumentList.Add("off");
            }
            else if(attempt==1) info.ArgumentList.Add("--no-mmproj-offload");
            if(attempt==1 || options?.Device!=null)
            {
                info.ArgumentList.Add("--device");
                info.ArgumentList.Add(attempt==1?"none":options!.Device!);
            }
            if(options?.TestQ8==true)
                foreach(var flag in new[]{"-ctk","q8_0","-ctv","q8_0"}) info.ArgumentList.Add(flag);
            info.RedirectStandardError=options?.Diagnostic!=null;
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false})
                {BaseAddress=new Uri($"http://127.0.0.1:{port}/v1/"),Timeout=TimeSpan.FromMinutes(6)};
            client.DefaultRequestHeaders.Authorization=new("Bearer",key);
            await using var server=new ServerLifetime(info,token);
            var child=server.Child;
            using var job=KillOnCloseJob.TryAttach(child);
            if(options?.Diagnostic is {} diagnostic)
            {
                child.ErrorDataReceived+=(_,e)=>{ if(e.Data is string line) diagnostic(line); };
                child.BeginErrorReadLine();
            }
            options?.Started?.Invoke(child,attempt==1);
            var previous=Notes.PrivateClient.Value;
            var previousRetry=Notes.RetryOnCpu.Value;
            bool generating=false;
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
                Notes.RetryOnCpu.Value=attempt==0;
                generating=true;
                await action(client,alias,attempt==1);
                return;
            }
            catch(Exception ex) when(attempt==0 && !token.IsCancellationRequested &&
                (ex is Notes.BackendFailure || !generating && ex is HttpRequestException or OperationCanceledException or JsonException))
            {
                // The await-using scope drains the GPU worker before the CPU attempt.
                continue;
            }
            finally
            {
                Notes.RetryOnCpu.Value=previousRetry;
                Notes.PrivateClient.Value=previous;
            }
        }
        token.ThrowIfCancellationRequested();
        throw new IOException(projector==null ? "llama.cpp could not load the model. Try a smaller model or source excerpts." :
            "The meeting speech model could not load. Choose another under Meetings and imports in Settings.");
    }
}
