using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using WhisperWindows;

internal static class WaveTwo
{
    internal static void CheckCatalog(Action<bool,string> check)
    {
        var models=LocalSummary.Downloads;
        check(models.Length==13 && models.DistinctBy(m=>m.Name).Count()==13,"unique summary tags");
        foreach(var (asset,model) in LocalSummary.Weights.Zip(models))
        {
            check(asset.Size==model.Size && Regex.IsMatch(asset.Hash,"^[0-9a-f]{64}$") &&
                Regex.IsMatch(asset.Url!,@"/resolve/[a-f0-9]{40}/[^/]+\.gguf$") && !asset.Url!.Contains("mmproj") &&
                Notes.Known(model.Name)==model,"pinned text-only manifest "+asset.Label);
            if(model.Tier=="Advanced / Legacy")
                check(!LocalSummary.Offered(null).Contains(model) && LocalSummary.Offered(model).Contains(model),
                    "installed legacy access "+asset.Label);
        }
        check(LocalSummary.Recommended(12,6_000_000_000)==models[2] &&
            LocalSummary.Recommended(16,12_000_000_000)==models[10] &&
            LocalSummary.Recommended(20,16_000_000_000)==models[11] &&
            LocalSummary.Recommended(8,16_000_000_000)==models[7],"recommendations respect RAM and VRAM");
        check((SpeechDevice.Cpu with {Bytes=16_000_000_000}).Budget==0 &&
            new SpeechDevice("g","GPU",0,true,16_000_000_000,"Vulkan0",4_000_000_000).Budget==4_000_000_000,
            "device budget uses available dedicated bytes");
        var old=JsonSerializer.Deserialize<MainWindow.UserSettings>("{}")!;
        check(old.Language=="auto" && SpeechLanguage.Resolve(ModelFile.Speech[0].Name,old.Language)=="auto" &&
            SpeechLanguage.Resolve(ModelFile.Speech[0].Name,"HI")=="hi" &&
            ModelFile.Speech.Skip(1).Take(3).All(m=>SpeechLanguage.Resolve(m.Name,"it")=="en") &&
            ModelFile.Speech.Skip(4).All(m=>SpeechLanguage.Resolve(m.Name,"it")=="it"),"language migration and English-only overrides");
        old.Language="es";
        check(JsonSerializer.Deserialize<MainWindow.UserSettings>(JsonSerializer.Serialize(old))!.Language=="es","save language override");
        var backup=MainWindow.Portable.From(old);
        var migrated=new MainWindow.UserSettings();
        MainWindow.Portable.Read(backup.Export()).Apply(migrated);
        check(migrated.Language=="es","portable language setting");
        var legacy=System.Text.Json.Nodes.JsonNode.Parse(backup.Export())!.AsObject();
        legacy.Remove("Language");
        MainWindow.Portable.Read(legacy.ToJsonString()).Apply(migrated);
        check(migrated.Language=="es","older backups preserve current language");
        var multilingual=Notes.ParseReply("""
            {"topics":[{"text":"再確認","evidence_ids":["E1"]}],"decisions":[{"text":"enviar el informe","status":"agreed","owner_id":null,"deadline":null,"evidence_ids":["E2"]}],"action_items":[],"open_questions":[],"dissent":[],"key_numbers_and_entities":[]}
            """);
        var spans=Notes.Sections(Notes.Passages("[00:00:01] PC · Speaker 1: 再確認 tomorrow.\n[00:00:09] PC · Speaker 2: Acordamos enviar el informe."));
        var verified=Notes.ReadFacts(multilingual,spans.ToDictionary(p=>p.Id)).ToList();
        check(verified.Count==2 && verified.All(f=>f.Category=="topics") && verified[1].Text==spans[1].Speech,
            "retain code-switched evidence and downgrade unverified status to source wording");
        foreach(string prefix in new[]{"","<|channel>thought\n","<|channel>thought\n<channel|>\n"})
            check(Notes.ParseReply(prefix+"{\"ok\":true}").GetProperty("ok").GetBoolean(),"empty Gemma channel");
        try { Notes.ParseReply("<|channel>thought\nuntrusted<channel|>{}"); throw new Exception("Unexpected thought content"); }
        catch(JsonException) { check(true,"reject nonempty channel prefix"); }
    }

    // Optional live regression. Logs numeric metrics and known fixture checks only.
    internal static async Task Compare(string path,int index,string weights,string device,bool q8,string? source,Notes.Template template=Notes.Template.Meeting)
    {
        var model=LocalSummary.Downloads[index];
        if(!await LocalSummary.Weights[index].Valid(weights,default)) throw new IOException("Unexpected GGUF digest");
        var text=source==null ? SummaryChecks.Fixture : await File.ReadAllTextAsync(source);
        string divider=text.Contains("\r\n## Transcript\r\n") ? "\r\n## Transcript\r\n" : Notes.Divider;
        int start=text.IndexOf(divider,StringComparison.Ordinal);
        if(start<0) throw new InvalidDataException("Expected a meeting Markdown file with a Transcript section.");
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".md");
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(source==null?8:18));
        var token=timeout.Token;
        var counters=new Notes.Verification();
        Notes.Counters.Value=counters;
        long peak=0;
        int attempts=0;
        bool cpu=false;
        bool exited=true;
        using var host=Process.GetCurrentProcess();
        using var meter=new Process {StartInfo=new("nvidia-smi.exe","-i 0 --query-gpu=memory.used --format=csv,noheader,nounits -lms 200")
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true}};
        bool measuring=false;
        int initial=-1,vram=-1;
        meter.OutputDataReceived+=(_,e)=>{
            if(int.TryParse(e.Data,out int mb)) { if(initial<0) initial=mb; vram=Math.Max(vram,mb); }
        };
        var workers=new System.Collections.Concurrent.ConcurrentBag<Process>();
        var options=new LocalSummary.ServerOptions(device,q8,weights,(child,isCpu)=>{
            cpu=isCpu;
            attempts++;
            workers.Add(Process.GetProcessById(child.Id));
        },line=>{
            if(line.Contains("offloaded") || line.Contains("type_k =") || line.Contains("type_v =") ||
                line.Contains("KV buffer size") || line.Contains("failed to load model"))
                Console.WriteLine(line);
        });
        try
        {
            await File.WriteAllTextAsync(file,text,token);
            var quick=Stopwatch.StartNew();
            await Notes.Summarize(file,"",token,template,true);
            string early=await File.ReadAllTextAsync(file,token);
            if(!early.EndsWith(text[start..],StringComparison.Ordinal) || !early.Contains("## Source excerpts"))
                throw new Exception("Excerpt generation lost the transcript.");
            Console.WriteLine($"Source excerpts in {quick.Elapsed.TotalMilliseconds:F0}ms");
            try { measuring=meter.Start(); }
            catch(System.ComponentModel.Win32Exception) { /* NVIDIA telemetry is optional. */ }
            if(measuring)
            {
                meter.BeginOutputReadLine();
                await Task.Delay(500,token);
            }
            bool generated=false;
            var watch=Stopwatch.StartNew();
            var run=LocalSummary.RunLlama(path,model.Name,async ()=>
                generated=await Notes.Summarize(file,model.Name,token,template,false,new Progress<string>(p=>Console.WriteLine($"{watch.Elapsed.TotalSeconds:F1}s {p}"))),token,options);
            while(!run.IsCompleted)
            {
                host.Refresh();
                long bytes=host.WorkingSet64;
                foreach(var worker in workers.ToArray())
                {
                    try { worker.Refresh(); if(!worker.HasExited) bytes+=worker.WorkingSet64; }
                    catch(InvalidOperationException) { }
                }
                peak=Math.Max(peak,bytes);
                await Task.WhenAny(run,Task.Delay(100));
            }
            try { await run; }
            catch
            {
                Console.WriteLine($"Stopped after {counters.Requests} requests. Accepted {counters.Accepted}, rejected {counters.Rejected}, truncated {counters.Truncated}, fallback {counters.Fallback}.");
                throw;
            }
            watch.Stop();
            var saved=await File.ReadAllTextAsync(file);
            var draft=saved.Replace("\r\n","\n").Split(Notes.Divider)[0];
            var actions=draft.Split("## Action items").Last();
            var hits=new[]{draft.Contains("**reversed**"),draft.Contains("**Dissent**"),
                actions.Contains("Owner: PC · River Jones"),actions.Contains("Owner: Unassigned"),
                actions.Contains("Friday"),draft.Contains("security review",StringComparison.OrdinalIgnoreCase)};
            exited=workers.All(p=>p.HasExited);
            Console.WriteLine($"{model.Name} {(cpu?"cpu":device)} {(q8?"q8_0":"f16")} {Path.GetFileName(source)??"synthetic"} "+
                $"elapsed={watch.Elapsed.TotalSeconds:F2}s rssMiB={peak/1048576} gpuMiB={initial}->{vram} mapsAccepted={counters.Accepted} "+
                $"mapsRejected={counters.Rejected} calls={counters.Requests} lengthStops={counters.Truncated} "+
                $"prompt={counters.PromptTokens} generatedTokens={counters.CompletionTokens} generated={generated} attempts={attempts} exited={exited} "+
                (source==null?$"recall={hits.Count(v=>v)}/6 flags={string.Join(",",hits)}":""));
            if(source==null) Console.WriteLine(Notes.ForDisplay(draft));
            else if(template is Notes.Template.Lecture or Notes.Template.Podcast)
            {
                var recap=Notes.Recap(saved);
                var quotes=Regex.Matches(recap,"“([^”]+)”").Select(m=>m.Groups[1].Value).ToList();
                var spoken=string.Join(" ",Notes.Passages(text[(start+divider.Length)..]).Select(p=>p.Speech));
                Console.WriteLine($"quoted={quotes.Count} exact={quotes.Count(q=>spoken.Contains(q))} "+
                    $"promotion={Regex.IsMatch(recap,@"(?i)\b(sponsor|promo code|visit the link|link below|link down below|description)\b")} "+
                    $"times={string.Join(",",Regex.Matches(draft,@"E\d+ (\d\d:\d\d:\d\d)").Select(m=>m.Groups[1].Value))}");
            }
            else Console.WriteLine($"draftChars={draft.Length} references={Regex.Matches(draft,@"E\d+ \d\d:\d\d:\d\d").Count} "+
                $"promotion={Regex.IsMatch(draft,@"(?i)\b(sponsor|promo code|visit the link|link below)\b")}");
            if(!generated || !exited || !saved.EndsWith(text[start..],StringComparison.Ordinal))
                throw new Exception("Live generation or transcript preservation failed.");
            if(source!=null && template==Notes.Template.Meeting)
            {
                var turns=Notes.Sections(Notes.Passages(text[(start+divider.Length)..])).ToDictionary(p=>p.Id);
                var references=Regex.Matches(draft,@"\b(E\d+) (\d\d:\d\d:\d\d)\b").ToList();
                int aligned=references.Count(r=>turns.TryGetValue(r.Groups[1].Value,out var turn) &&
                    turn.Time==r.Groups[2].Value);
                if(aligned==0 || aligned!=references.Count)
                    throw new Exception("Draft contains missing or mismatched source references.");
                Console.WriteLine($"PASS {aligned} timed references match source turns, transcript intact and worker exited");
            }
            if(source==null && !hits.All(x=>x)) throw new Exception("Missing meeting evidence in generated draft.");
        }
        finally
        {
            if(measuring && !meter.HasExited)
            {
                meter.Kill();
                await meter.WaitForExitAsync();
            }
            foreach(var p in workers) p.Dispose();
            Notes.Counters.Value=null;
            File.Delete(file);
        }
    }
}
