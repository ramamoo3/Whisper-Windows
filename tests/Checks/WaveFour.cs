using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using WhisperWindows;

internal static class WaveFour
{
    internal static readonly string Weights=Path.GetFullPath(".local-build/wave4a-weights");
    internal const string Vad=".local-build/w3/silero_vad.onnx";
    internal const string Clip=".local-build/1-two-speakers-en.wav";

    internal static async Task Checks(string sandbox,Action<bool,string> check)
    {
        var files=MeetingBundle.Qwen.Files;
        check(files is [{Role:"model",Size:2165035232},{Role:"mmproj",Size:641774016}] &&
            files[0].Name.Contains("Q8_0") && files[1].Name.Contains("BF16") &&
            files.All(f=>f.Url!.EndsWith("/3b2c29585c2180452ccb14d3b6b58127f352400d/"+f.Name) &&
                Regex.IsMatch(f.Hash,"^[a-f0-9]{64}$")),"Qwen ASR pins both roles, precision, size and revision");
        var root=Directory.CreateDirectory(Path.Combine(sandbox,"qwen")).FullName;
        var seed=Directory.CreateDirectory(Path.Combine(root,"input")).FullName;
        var bundle=new MeetingBundle(MeetingBundle.Qwen.Name,files.Select(f=>{
            byte[] bytes=System.Text.Encoding.UTF8.GetBytes(f.Role!);
            File.WriteAllBytes(Path.Combine(seed,f.Name),bytes);
            return f with {Size=bytes.Length,Hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))};
        }).ToArray());
        string path=await bundle.Install(root,null,default,seed);
        await bundle.Verify(path,default);
        string projector=Path.Combine(path,files[1].Name);
        File.Delete(projector);
        foreach(string? damage in new string?[]{null,"broken"})
        {
            if(damage!=null) File.WriteAllText(projector,damage);
            try { await bundle.Install(root,new Progress<string>(),default); throw new Exception("Invalid projector accepted"); }
            catch(IOException ex) { check(ex.Message.Contains(files[1].Name) && ex.Message.Contains("Whisper"),
                damage==null?"missing projector recovery advice":"corrupt projector recovery advice"); }
        }
        Directory.Move(path,path+".backup");
        await bundle.Install(root,null,default,seed);
        string destination=Path.Combine(root,"moved");
        await MainWindow.Relocate(root,destination,[],()=>true,default,bundle:bundle);
        var moved=Path.Combine(destination,bundle.Name);
        check(await bundle.Valid(moved,default) && !Directory.Exists(path) &&
            File.ReadAllText(Path.Combine(path+".backup",files[1].Name))=="broken","Qwen recovery and relocation protect changed originals");
        await bundle.Prune(moved);
        check(!Directory.Exists(moved),"prune both Qwen files");
        var runtime=Path.Combine(AppContext.BaseDirectory,"llama");
        var model=Path.Combine(seed,files[0].Name);
        var audioProjector=Path.Combine(seed,files[1].Name);
        bool Packaged(ProcessStartInfo info)=>info.WorkingDirectory==runtime &&
            info.FileName==Path.Combine(runtime,"llama-server.exe") && !info.UseShellExecute && info.CreateNoWindow;
        var asr=LocalSummary.ServerStartInfo(model,audioProjector);
        check(new[]{"llama-server.exe","llama-server-impl.dll","mtmd.dll"}.All(f=>File.Exists(Path.Combine(runtime,f))),
            "private runtime includes audio support");
        check(Packaged(asr) && !File.Exists(Path.Combine(seed,"llama-server.exe")),
            "ASR reuses the packaged runtime without copying files into the model folder");
        // Simulate the inventory left in a model folder by an older installation.
        var summaryModel=Path.Combine(seed,"summary.gguf");
        File.WriteAllText(summaryModel,"weights");
        foreach(var name in new[]{"llama-server.exe","llama-server-impl.dll","mtmd.dll"})
            File.WriteAllText(Path.Combine(seed,name),"legacy");
        var summary=LocalSummary.ServerStartInfo(summaryModel,null);
        asr=LocalSummary.ServerStartInfo(model,audioProjector);
        check(Packaged(summary) && summary.ArgumentList.SequenceEqual(new[]{"--model",summaryModel}),
            "summary upgrades run only the packaged server while keeping the original model");
        check(Packaged(asr) && asr.ArgumentList.SequenceEqual(new[]{"--model",model,"--mmproj",audioProjector}) &&
            File.ReadAllText(Path.Combine(seed,"llama-server.exe"))=="legacy",
            "Qwen ignores legacy runtime files and keeps both original model paths");
        check(!asr.Environment.Keys.Any(k=>k.StartsWith("LLAMA_",StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("HF_",StringComparison.OrdinalIgnoreCase) || k.Equals("GGML_BACKEND_PATH",StringComparison.OrdinalIgnoreCase)),
            "inherited server, network and backend overrides stay out of the packaged runtime");
        var settings=new MainWindow.UserSettings{Parakeet=true};
        check(!settings.QwenAsr,"existing Parakeet choice survives migration");
        MainWindow.Portable.Read(MainWindow.Portable.From(new(){QwenAsr=true}).Export()).Apply(settings);
        check(settings.QwenAsr && !settings.Parakeet,"Qwen portable settings exclude Parakeet");

        static (string Text,string? Language) Parse(string content,string? reasoning_content=null,string finish_reason="stop")=>
            Qwen3AsrRecognizer.Parse(JsonSerializer.SerializeToElement(new {choices=new[]{new {finish_reason,message=new {content,reasoning_content}}}}));
        check(Parse("你好 team","language Chinese")==("你好 team","Chinese") &&
            Parse("language Hindi<asr_text>नमस्ते team")==("नमस्ते team","Hindi") &&
            Parse("<think>private</think>merci","ignored")==("merci",null),"clean multilingual content and language metadata");
        foreach(var pair in new[]{("<|im_end|>","stop"),("truncated","length")})
        {
            try { Parse(pair.Item1,null,pair.Item2); throw new Exception("Invalid transcript accepted"); }
            catch(InvalidDataException) { check(true,"reject ASR control markers or truncation "+pair.Item2); }
        }
        check(Parse("go now go now go now go now",null,"length").Text=="go now" &&
            Parse("very very good").Text=="very very good" && Parse("你好你好你好你好你好你好").Text=="你好","trim only repetitive tails");
        check(Qwen3AsrRecognizer.Budget(1)==64 && Qwen3AsrRecognizer.Budget(160000)==132 &&
            Qwen3AsrRecognizer.Budget(400000)==232,"duration-bounded decoder");
        var wav=Qwen3AsrRecognizer.Wave([1,-1]);
        check(wav.Length==48 && BitConverter.ToInt32(wav,24)==16000 && BitConverter.ToInt16(wav,22)==1 &&
            BitConverter.ToInt16(wav,34)==16,"16 kHz mono PCM WAV");
        static JsonElement Messages(string code)=>JsonSerializer.SerializeToElement(
            Qwen3AsrRecognizer.Request([1],"alias",code)).GetProperty("messages");
        check(Messages("auto").GetArrayLength()==1 && Messages("es")[1].GetProperty("content").GetString()=="language Spanish<asr_text>",
            "auto and explicit language routing");
        using var client=new HttpClient();
        using var decoder=new Qwen3AsrRecognizer(client,"alias","auto",true);
        check((await decoder.Decode(new float[16000],default)).Count==0,"silence bypasses ASR HTTP");
        var chunk=new SpeechChunk(16000,new float[64000],true,80000);
        List<SpeakerAnalysis.Turn> turns=[new(1,2.8,"Speaker 1"),new(3.2,5,"Speaker 2")];
        var slices=Meeting.SpeakerSlices([chunk],turns).ToArray();
        check(slices is [{Start:16000,Next:48000,Overlap:true},{Start:48000,Next:80000,Overlap:false}] &&
            slices.All(x=>x.Audio.Length==32000) && slices.Select(x=>Meeting.Attribute(new(0,2,"speech",[]),turns,x.Offset)
            .Single().Label).SequenceEqual([" · Speaker 1"," · Speaker 2"]),"exact coarse spans on speaker gap");
        check(Meeting.SpeakerSlices([chunk],[new(1,4,"Speaker 1"),new(2,5,"Speaker 2")]).Single()==chunk &&
            Meeting.SharedWords(Meeting.OverlapText([new(0,4,"a shared phrase",[])],3,4),"shared phrase continues")==2,
            "retain mixed spans and deduplicate coarse boundary");

        var note="# Meeting"+Notes.Divider+"[00:00:01] File · Speaker 1: test test\n[00:00:03] File · Speaker 1: hello\n";
        var draft="## Attendees\n\nFile · Speaker 1, File · Speaker 10\n\n- Owner: File · Speaker 1 [E1 00:00:01 File · Speaker 1]";
        note=Notes.WithDraft(note,draft);
        var row=Notes.Review(note)[0];
        string changed=Notes.Relabel(note,row,"Rae",true);
        check(Notes.Review(changed).All(r=>r.Label=="Rae") && changed.Contains("File · Rae, File · Speaker 10") &&
            changed.Contains("Owner: File · Rae [E1 00:00:01 File · Rae]") &&
            !Notes.WithDraft(changed,"new").Contains("Owner:"),"speaker rename refreshes intact draft fields and checksum");
        check(Notes.Relabel(note.Replace("Owner:","Edited:"),row,"Rae",true).Contains("Edited: File · Speaker 1") &&
            Notes.CorrectTurn(note,row,5,"test","text").Contains("test text"),"preserve edited draft and correct only selected occurrence");
        var meeting=Path.Combine(root,"Whisper Meeting 2026-12-12 17-12-12 "+Guid.NewGuid().ToString("N")+".md");
        File.WriteAllText(meeting,note);
        var dictation=new MainWindow.Dictation(DateTime.Now,"test",Guid.NewGuid());
        await dictation.WriteAsync(root,default);
        check(MainWindow.LibraryEntries(root,[],"test",false,default).Single().Path==meeting &&
            MainWindow.LibraryEntries(root,[],"test",true,default).Single().Path==Path.Combine(root,dictation.FileName),
            "same search isolates saved meetings and dictations");
    }

    internal static async Task Handoff(string server,string audio,string voice,Func<Task> release,Func<Task> restore,
        Func<Whisper.net.WhisperFactory?> model)
    {
        using var host=Process.GetCurrentProcess();
        var memory=new List<long>();
        var progress=new Progress<string>();
        for(int cycle=1;cycle<=5;cycle++)
        {
            var workers=new List<Process>();
            bool retry=false;
            string file=Path.Combine(Weights,$"handoff-{cycle}.md");
            File.WriteAllText(file,"# Meeting"+Notes.Divider);
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var token=timeout.Token;
            void Started(Process p,bool cpu)
            {
                if(model()!=null || workers.Any(w=>!w.HasExited)) throw new Exception("Stage overlap");
                workers.Add(Process.GetProcessById(p.Id));
                if(cpu) retry=true;
            }
            try
            {
                await release();
                using(var meeting=new Meeting(audio))
                {
                    var speakers=await Task.Run(()=>meeting.AnalyzeSpeakers(voice,progress,token,0,token,false));
                    if(speakers.Unavailable) throw new Exception("Speaker analysis failed");
                    if(cycle==1)
                    {
                        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token);
                        try
                        {
                            await Task.Run(()=>meeting.RunQwen(Weights,"auto",new("Vulkan0",Started:Started),
                                Vad,speakers,file,progress,cancel.Token,null,0,_=>cancel.Cancel()));
                            throw new Exception("Missed cancellation");
                        }
                        catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
                        if(workers.Count!=1 || !workers[0].HasExited || File.ReadAllText(file)!="# Meeting"+Notes.Divider)
                            throw new Exception("Cancelled ASR modified transcript or kept worker");
                        await restore();
                        using(var ready=SpeechLanguage.Builder(model()!,"auto").Build()) { }
                        await release();
                    }
                    var options=new LocalSummary.ServerOptions(cycle==2?"Vulkan999":"Vulkan0",Started:Started);
                    await Task.Run(()=>meeting.RunQwen(Weights,cycle==3?"en":"auto",options,
                        Vad,speakers,file,progress,token,new TextRules(new(){{"pencil","stylus"}}),0));
                    if(cycle==2 && !retry) throw new Exception("Expected CPU retry");
                    if(workers.Any(p=>!p.HasExited)) throw new Exception("ASR still running");
                }
                var transcript=File.ReadAllText(file);
                if(!transcript.Contains("stylus",StringComparison.OrdinalIgnoreCase) || transcript.Contains("<asr_text>"))
                    throw new Exception("Recognition or correction failed");
                var tag=LocalSummary.Downloads[4].Name;
                bool prose=false;
                await LocalSummary.RunLlama(server,tag,async ()=>prose=await Notes.Summarize(file,tag,token,Notes.Template.Meeting),
                    token,new("Vulkan0",Started:Started));
                if(!File.ReadAllText(file).EndsWith(transcript[transcript.IndexOf(Notes.Divider,StringComparison.Ordinal)..],StringComparison.Ordinal))
                    throw new Exception("Summary modified transcript");
                Console.WriteLine($"Cycle {cycle} workers={workers.Count} retry={retry} prose={prose}");
            }
            finally
            {
                await restore();
                if(workers.Any(p=>!p.HasExited)) throw new Exception("Worker still running");
                foreach(var p in workers) p.Dispose();
            }
            using(var processor=SpeechLanguage.Builder(model()!,"auto").Build()) { }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            host.Refresh();
            memory.Add(host.PrivateMemorySize64/1048576);
            Console.WriteLine($"Dictation restored privateMiB={memory[^1]} handles={host.HandleCount}");
        }
        if(memory[^1]>memory[1]+128) throw new Exception("Persistent memory growth");
        Console.WriteLine("PASS five Qwen to summary handoffs, cancellation, CPU fallback and dictation restore");
    }

    internal static async Task Benchmark(string _,string device)
    {
        bool parakeet=device=="parakeet";
        string path=Path.Combine(Weights,device+".md");
        File.WriteAllText(path,Notes.Divider);
        using var meeting=new Meeting(Path.GetFullPath(".local-build/w3/cpu-parakeet.wav"));
        var turns=new List<SpeakerAnalysis.Turn>();
        for(int i=0;i<8;i++)
        {
            turns.Add(new(16*i,16*i+7,"Speaker 1"));
            turns.Add(new(16*i+9,16*i+16,"Speaker 2"));
        }
        var speakers=new Meeting.Speakers(["File"],[turns],false);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token=timeout.Token;
        var languages=new HashSet<string>();
        using var host=Process.GetCurrentProcess();
        var workers=new System.Collections.Concurrent.ConcurrentBag<Process>();
        using var meter=new Process {StartInfo=new("nvidia-smi.exe","-i 0 --query-gpu=memory.used --format=csv,noheader,nounits -lms 200")
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true}};
        int initial=-1,peak=-1;
        bool cpu=parakeet;
        long rss=0;
        meter.OutputDataReceived+=(_,e)=>{
            if(int.TryParse(e.Data,out int mb)) { if(initial<0) initial=mb; peak=Math.Max(peak,mb); }
        };
        var options=new LocalSummary.ServerOptions(device,Started:(p,c)=>{
            cpu=c;
            workers.Add(Process.GetProcessById(p.Id));
        });
        try
        {
            meter.Start();
            meter.BeginOutputReadLine();
            await Task.Delay(600,token);
            var watch=Stopwatch.StartNew();
            var run=Task.Run(()=>parakeet ?
                meeting.RunRecognition(()=>new ParakeetSpeech(".local-build/w3/Parakeet-v3-q4"),Vad,speakers,path,new Progress<string>(),token,null,0):
                meeting.RunQwen(Weights,"auto",options,Vad,speakers,path,new Progress<string>(),token,null,0,l=>languages.Add(l)));
            while(!run.IsCompleted)
            {
                host.Refresh();
                long sample=host.WorkingSet64;
                foreach(var p in workers)
                {
                    try { p.Refresh(); if(!p.HasExited) sample+=p.WorkingSet64; }
                    catch(InvalidOperationException) { }
                }
                rss=Math.Max(rss,sample);
                await Task.WhenAny(run,Task.Delay(100));
            }
            await run;
            watch.Stop();
            var lines=File.ReadAllLines(path).Where(s=>s.StartsWith("[")).ToArray();
            var actual=WaveThree.Words(string.Join(" ",lines.Select(s=>s.Split(": ").Last())));
            var expected=WaveThree.Words(string.Join(" ",Enumerable.Repeat(WaveThree.First+" "+WaveThree.Second,8)));
            int errors=WaveThree.Errors(expected,actual);
            var aligned=Enumerable.Range(0,16).Count(i=>lines.Any(line=>
                line.Contains($"Speaker {i%2+1}:") && Math.Abs(TimeSpan.Parse(line[1..9]).TotalSeconds-i*8)<=2 &&
                line.Contains(i%2==0?"pencil":"lodging",StringComparison.OrdinalIgnoreCase)));
            Console.WriteLine($"{device} cpu={cpu} {watch.Elapsed.TotalSeconds:F2}s RTF={watch.Elapsed.TotalSeconds/128:F3} RSS={rss/1048576} MiB GPU={initial}->{peak} "+
                $"WER={errors}/{expected.Length} ({100d*errors/expected.Length:F2}%) aligned={aligned}/16 language={string.Join(",",languages)} workers={workers.Count}");
            if(workers.Any(p=>!p.HasExited) || actual.Length==0) throw new Exception("Benchmark failed");
        }
        finally
        {
            if(!meter.HasExited) { meter.Kill(); await meter.WaitForExitAsync(); }
            foreach(var p in workers) p.Dispose();
        }
    }
}
