using WhisperWindows;
using System.Diagnostics;

internal static class StorageChecks
{
    private sealed class Reporter(Action<string> print):IProgress<string>
    {
        public void Report(string value)=>print(value);
    }
    internal static async Task Run()
    {
        var time=Stopwatch.StartNew();
        void Log(string s)=>Console.WriteLine($"{time.Elapsed.TotalSeconds:F1}s {s}");
        var progress=new Reporter(s=>{if(s.EndsWith(" 100%") || s.StartsWith("Checking")) Log(s);});
        var root=Path.GetFullPath(".local-build/storage-"+Guid.NewGuid().ToString("N"));
        var folder=Path.Combine(root,"Whisper Windows Models");
        var target=Path.Combine(root,"Second drive","Whisper Windows Models");
        var store=MainWindow.SummaryFolder(folder);
        var next=MainWindow.SummaryFolder(target);
        var tiny=ModelFile.Speech[^1];
        var bigger=ModelFile.Speech[^2];
        var small=LocalSummary.Downloads[0].Name;
        var large=LocalSummary.Downloads[1].Name;
        string? id=null,second=null;
        try
        {
            var cpu=SpeechDevice.Discover(true);
            var first=await tiny.Ensure(folder,progress,default);
            using(SpeechDevice.Load(first,cpu,SpeechDevice.Cpu.Id,default).Model) {}
            using var cancel=new CancellationTokenSource();
            try
            {
                await bigger.Ensure(folder,new Reporter(_=>cancel.Cancel()),cancel.Token);
                throw new Exception("Cancellation ignored");
            }
            catch(OperationCanceledException) {}
            if(!File.Exists(first)||Directory.EnumerateFiles(folder,"*.download").Any()) throw new Exception("Partial speech model");
            Log("Cancelled Base, Tiny preserved");
            var path=await bigger.Ensure(folder,progress,default);
            using(SpeechDevice.Load(path,cpu,SpeechDevice.Cpu.Id,default).Model) {}
            await ModelFile.PruneSpeech(folder,bigger,default);
            if(File.Exists(first)) throw new Exception("Tiny not pruned");
            Log("CPU load and Tiny to Base switch passed");
            id=await LocalSummary.InstallLlama(store,small,progress,default);
            using var stop=new CancellationTokenSource();
            try
            {
                await LocalSummary.InstallLlama(store,large,new Reporter(s=>{if(s.Contains("Qwen")) stop.Cancel();}),stop.Token);
                throw new Exception("Cancellation ignored");
            }
            catch(OperationCanceledException) {}
            if(!LocalSummary.Owned(store,id,small,true)||Directory.GetDirectories(store).Length!=1) throw new Exception("Interrupted switch");
            Log("Cancelled 4B, verified 2B retained");
            await MainWindow.Relocate(folder,target,[bigger],()=>true,default,store,id,small);
            if(File.Exists(path)||Directory.Exists(Path.Combine(store,id)) || !LocalSummary.Owned(next,id,small,true)) throw new Exception("Relocation failed");
            Log("Moved Base, runtime and 2B to custom folder");
            async Task CheckSummary(string savedId,string model)
            {
                var note=Path.Combine(root,"fixture.md");
                var transcript=Notes.Divider+"[00:00:00] Mic · Speaker 1: The design team tested three layouts for the new calendar. The team chose the weekly layout because it was easier to read on small screens.\n\n[00:00:15] PC · Speaker 2: We agreed to delay the calendar release until the new layout passes accessibility checks. The old layout is still available for existing users.";
                await File.WriteAllTextAsync(note,"# Meeting"+transcript);
                try
                {
                    Stopwatch? release=null;
                    var start=time.Elapsed;
                    await LocalSummary.Summarize(next,savedId,model,async ()=>{
                        await Notes.Summarize(note,model,default,Notes.Template.Meeting);
                        release=Stopwatch.StartNew();
                    },default);
                    Log($"{model} total {(time.Elapsed-start).TotalSeconds:F1}s, server exit {release!.ElapsedMilliseconds}ms");
                    var text=await File.ReadAllTextAsync(note);
                    if(!text.EndsWith(transcript) || Notes.PrivateClient.Value!=null) throw new Exception("Transcript or session changed");
                    Console.WriteLine(text.Split(Notes.Divider)[0]);
                }
                finally { File.Delete(note); }
            }
            await CheckSummary(id,small);
            second=await LocalSummary.InstallLlama(next,large,progress,default);
            if(!await LocalSummary.RemoveAsync(next,id,small)) throw new Exception("Old summary not removed");
            id=null;
            await CheckSummary(second,large);
            using var abort=new CancellationTokenSource();
            try
            {
                await LocalSummary.Summarize(next,second,large,async ()=>{
                    abort.Cancel();
                    await Task.Delay(5000,abort.Token);
                },abort.Token);
                throw new Exception("Server did not cancel");
            }
            catch(OperationCanceledException) { Log("Cancelled active summary and waited for server exit"); }
            if(Directory.GetFiles(target,"*.gguf",SearchOption.AllDirectories).Length!=1 ||
                Directory.GetFiles(target,"llama-server.exe",SearchOption.AllDirectories).Length!=1 ||
                Directory.GetFiles(target,"*.bin").Length!=1) throw new Exception("Unexpected leftovers");
            Log($"PASS 2B to 4B, one runtime, one speech model, one summary model. Total {Directory.GetFiles(target,"*",SearchOption.AllDirectories).Sum(f=>new FileInfo(f).Length)} bytes");
        }
        finally
        {
            foreach(var storage in new[]{store,next})
            {
                if(id!=null && LocalSummary.Owned(storage,id,small,true)) await LocalSummary.RemoveAsync(storage,id,small);
                if(second!=null && LocalSummary.Owned(storage,second,large,true)) await LocalSummary.RemoveAsync(storage,second,large);
            }
            foreach(var model in new[]{tiny,bigger})
            foreach(var location in new[]{folder,target})
            {
                var file=Path.Combine(location,model.Name);
                if(await model.Valid(file,default)) File.Delete(file);
            }
            foreach(var dir in new[]{store,next,folder,target,Path.GetDirectoryName(target)!,root})
                if(Directory.Exists(dir)) Directory.Delete(dir,false);
            Log("Temporary downloads removed");
        }
    }
}
