global using System.IO;
global using System.Net.Http;
using WhisperWindows;
using Whisper.net;
using Whisper.net.LibraryLoader;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

if(args.Length>=2 && args[0]=="--review-note")
{
    var raw=(await File.ReadAllTextAsync(args[1])).Replace("\r\n","\n").Split(Notes.Divider)[1];
    var clean=Notes.ReadableTranscript(raw);
    var output=Path.GetFullPath(".local-build/echo-review.md");
    await File.WriteAllTextAsync(output,"# Recording\n"+Notes.Divider+"\n"+clean);
    if(args.Length==3)
    {
        bool replay=args[2]=="--replay";
        using var client=new HttpClient(replay ? new CapturedResponses() : new CpuFixtureHandler())
            {BaseAddress=new Uri($"http://127.0.0.1:{(replay?1:int.Parse(args[2]))}/api/"),Timeout=TimeSpan.FromMinutes(6)};
        Notes.PrivateClient.Value=client;
        await Notes.Summarize(output,Environment.GetEnvironmentVariable("WHISPER_TEST_TAG") ?? "qwen3.5:4b",default);
    }
    else await Notes.Summarize(output,"",default,Notes.Template.Automatic,true);
    Console.WriteLine($"Filtered mic turns {Notes.WithoutEcho(raw).Count(r=>r.Source=="Mic")} remaining.");
    return;
}

if(args is ["serve"])
{
    await LocalServerFixture.Serve();
    return;
}

if(args is ["--animations"])
{
    var thread=new Thread(AnimationChecks.Run);
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    return;
}

if(args is ["--layout",var theme])
{
    var thread=new Thread(()=>Layout.CheckScreens(theme));
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    return;
}

if (args is ["--voice-matrix",var length])
{
    foreach(var model in new[]{"local-data/Models/"+ModelFile.Voices.Name}.Concat(Directory.GetFiles(".local-build","*voxceleb*.onnx")))
    {
        using var detector=new SpeakerAnalysis(model,"local-data/Models/"+ModelFile.Segmentation.Name);
        foreach(int id in new[]{1,2,3})
        {
            using var wav=new AudioFileReader($".local-build/{id}-two-speakers-en.wav");
            var input=new float[wav.Length/4];
            wav.Read(input,0,input.Length);
            int repeat=id==2 && length!="0" ? int.Parse(length) : 0;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var output=detector.Analyze(new RepeatClip(input,repeat),0,_=>{},default);
            Console.WriteLine($"{Path.GetFileName(model)} clip{id} {timer.Elapsed.TotalSeconds:F2}s "+string.Join(" ",output.GroupBy(t=>t.Label).Select(g=>$"{g.Key}={g.Sum(t=>t.End-t.Start):F1}")));
            if(id==3) {
                using var other=new AudioFileReader(".local-build/2-two-speakers-en.wav");
                var shortClip=new float[other.Length/4];
                other.Read(shortClip,0,shortClip.Length);
                var automatic=detector.Analyze(new RepeatClip(shortClip,0),0,_=>{},default);
                Console.WriteLine("clip2 short "+string.Join(" ",automatic.Select(t=>$"{t.Start:F1}={t.Label.Replace("Speaker ","")}")));
                break;
            }
        }
    }
    return;
}
if (args is ["--voices",var wave,var duration,var number,..])
{
    using var clipReader = new AudioFileReader(wave);
    if (clipReader.WaveFormat.SampleRate!=16000 || clipReader.WaveFormat.Channels!=1) throw new InvalidDataException();
    var clip = new float[clipReader.Length/4];
    clipReader.Read(clip,0,clip.Length);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    using var sd = new SpeakerAnalysis("local-data/Models/"+(args.Contains("fast")?ModelFile.FastVoices.Name:ModelFile.Voices.Name),"local-data/Models/"+ModelFile.Segmentation.Name);
    var turns=sd.Analyze(new RepeatClip(clip,int.Parse(duration)),int.Parse(number),_=>{},default,args.Contains("detailed"));
    Console.WriteLine($"{wave} {(duration=="0" ? clip.Length/16000d : int.Parse(duration))}s {sw.Elapsed} peak {System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/1048576} MiB {turns.Select(x=>x.Label).Distinct().Count()} labels {turns.Count} turns");
    foreach(var g in turns.GroupBy(t=>t.Label)) Console.WriteLine($"{g.Key} {g.Sum(t=>t.End-t.Start):F1}s");
    foreach(var t in turns.Take(18)) Console.WriteLine($"{t.Start:F2}-{t.End:F2} {t.Label}");
    return;
}

if (args is ["--indicator-preview"])
{
    Exception? failure = null;
    var worker = new Thread(() =>
    {
        try
        {
            var indicator = new MeetingIndicator(()=>{});
            indicator.SetTime("00:05:12");
            var visual = (System.Windows.FrameworkElement)indicator.Content;
            visual.Measure(new System.Windows.Size(indicator.Width,indicator.Height));
            visual.Arrange(new System.Windows.Rect(0,0,indicator.Width,indicator.Height));
            visual.UpdateLayout();
            foreach (int dpi in new[]{96,144,192})
            {
                int w = (int)indicator.Width*dpi/96, h = (int)indicator.Height*dpi/96;
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,dpi,dpi,System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(visual);
                var pixels = new byte[w*h*4];
                image.CopyPixels(pixels,w*4,0);
                int Alpha(int x,int y) => pixels[4*(y*w+x)+3];
                Check(Alpha(0,0)==0 && Alpha(w-1,0)==0 && Alpha(0,h-1)==0 && Alpha(w-1,h-1)==0 &&
                    Alpha(9*dpi/96,9*dpi/96)<32 && Alpha(w/2,h/2)==255, $"transparent rounded corners at {dpi} dpi");
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                Directory.CreateDirectory(".local-build");
                using var stream = File.Create($".local-build/indicator-final-{dpi}.png");
                encoder.Save(stream);
            }
            indicator.Finish();
        }
        catch (Exception ex) { failure = ex; }
    });
    worker.SetApartmentState(ApartmentState.STA);
    worker.Start();
    worker.Join();
    if (failure != null) throw failure;
    return;
}

if (args is ["--benchmark" or "--once", var meetingPath, .. var tags] && tags.Length > 0)
{
    // Use the same app pipeline and model lifetime as a normal summary.
    // Never regenerate in place on the user's meeting or feed the previous draft back in.
    var original = (await File.ReadAllTextAsync(meetingPath)).Replace("\r\n","\n");
    int start = original.IndexOf(Notes.Divider,StringComparison.Ordinal);
    if (start < 0) throw new InvalidDataException("Select a Whisper Windows meeting Markdown file.");
    var transcript = original[start..];
    if (transcript.Length <= Notes.Divider.Length) throw new InvalidDataException("Empty meeting.");
    var models = tags.Distinct(StringComparer.Ordinal).ToArray();
    var directory = Path.GetFullPath(Path.Combine(".local-build","comparison",Guid.NewGuid().ToString("N")));
    Directory.CreateDirectory(directory);
    Console.WriteLine(directory);
    var report = Path.Combine(directory,"timings.jsonl");
    for (int pass=0; pass<(args[0]=="--once" ? 1 : 3); pass++)
    {
        for (int offset=0; offset<models.Length; offset++)
        {
            int index = (offset+pass)%models.Length;
            var tag = models[index];
            var fileName = $"model-{index+1}-run-{pass+1}.md";
            var path = Path.Combine(directory,fileName);
            await File.WriteAllTextAsync(path,"# Comparison\n"+transcript);
            string? error = null;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await Notes.Summarize(path,tag,default);
                timer.Stop();
                if (!(await File.ReadAllTextAsync(path)).EndsWith(transcript,StringComparison.Ordinal))
                    error = "Transcript changed";
            }
            catch (Exception ex) { timer.Stop(); error = ex.Message; }
            var benchmarkRow = System.Text.Json.JsonSerializer.Serialize(new {
                model=tag, run=pass+1, seconds=timer.Elapsed.TotalSeconds, fileName, error
            });
            Console.WriteLine(benchmarkRow);
            await File.AppendAllTextAsync(report,benchmarkRow+"\n");
        }
    }
    return;
}

static void Check(bool ok,string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

Check(MainWindow.CaptureSources(0)==(true,true) && MainWindow.CaptureSources(1)==(true,true)
    && MainWindow.CaptureSources(2)==(false,true) && Enumerable.Range(3,3).All(x=>MainWindow.CaptureSources(x)==(true,false))
    && MainWindow.CaptureSources(6)==(true,true),"automatic audio routing for all note styles");
var sandbox=Path.GetFullPath(Path.Combine(".local-build",Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(sandbox);
try
{
    var savedNote=Path.Combine(sandbox,"Whisper Meeting 2026-12-12 17-12-12 "+Guid.NewGuid().ToString("N")+".md");
    File.WriteAllText(savedNote,"test");
    var selectedNote=new MainWindow.Entry(savedNote,"Meeting",true);
    Check(MainWindow.CanRemove(sandbox,selectedNote) && !MainWindow.CanRemove(Path.Combine(sandbox,"other"),selectedNote),"only listed notes in the active folder are eligible");
    var unrelated=Path.Combine(sandbox,"Whisper Meeting personal.md");
    File.WriteAllText(unrelated,"unrelated");
    Check(!MainWindow.CanRemove(sandbox,selectedNote with {Path=unrelated}),"unrelated Markdown protected");
    string tag=Notes.Catalog[0].Name;
    var from=Path.Combine(sandbox,"From");
    var to=Path.Combine(sandbox,"To Folder");
    Directory.CreateDirectory(from);
    var dummy=new ModelFile("fake","test.bin",3,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("abc"u8)));
    var original=Path.Combine(from,dummy.Name);
    var moved=Path.Combine(to,dummy.Name);
    File.WriteAllText(original,"abc");
    try { await MainWindow.Relocate(from,to,[dummy],()=>false,default); throw new Exception(); }
    catch(IOException) { Check(File.Exists(original)&&!File.Exists(moved),"failed model folder save rolls back"); }
    File.WriteAllText(moved,"personal");
    try { await MainWindow.Relocate(from,to,[dummy],()=>true,default); throw new Exception(); }
    catch(IOException) { Check(File.Exists(original)&&File.ReadAllText(moved)=="personal","existing files preserved"); }
    File.Delete(moved);
    await MainWindow.Relocate(from,to,[dummy],()=>true,default);
    Check(!File.Exists(original)&&await dummy.Valid(moved,default),"verified model relocation");
    var personal=Path.Combine(sandbox,"personal");
    Directory.CreateDirectory(personal);
    File.WriteAllText(Path.Combine(personal,"model"),"personal");
    var info=LocalSummary.PrivateStart(Path.Combine(sandbox,"fake.exe"),to,40555);
    Check(info.Environment["OLLAMA_MODELS"]==to && info.Environment["OLLAMA_HOST"]=="127.0.0.1:40555"
          && info.Environment["OLLAMA_NO_CLOUD"]=="1" && info.CreateNoWindow,"private server isolation");
    Check(!LocalSummary.Remove(sandbox,"../personal",tag) && !LocalSummary.Remove(sandbox,"personal",tag),"non-private cleanup refused");
    for(int cycle=0;cycle<100;cycle++)
    {
        var id=Guid.NewGuid().ToString("N");
        var store=Path.Combine(sandbox,id);
        Directory.CreateDirectory(store);
        var blob=Path.Combine(store,"blob");
        File.WriteAllText(blob,"fake");
        LocalSummary.Record(sandbox,id,tag);
        if(LocalSummary.Remove(sandbox,id,"arbitrary")) throw new Exception("unlisted tag removed");
        var other=Path.Combine(store,"my-model");
        File.WriteAllText(other,"other");
        if(LocalSummary.Remove(sandbox,id,tag) || !File.Exists(other)) throw new Exception("changed folder removed");
        File.Delete(other);
        if(!LocalSummary.Remove(sandbox,id,tag)||Directory.Exists(store)) throw new Exception("leftover private store");
    }
    Check(File.Exists(Path.Combine(personal,"model")),"100 private cleanup cycles preserve neighboring library and changed stores");
    var fakeExe=Path.Combine(AppContext.BaseDirectory,"Checks.exe");
    var childFolder=Path.Combine(sandbox,"Server");
    Directory.CreateDirectory(childFolder);
    for(int i=0;i<3;i++)
    {
        await LocalSummary.Run(fakeExe,childFolder,async client=>
        {
            await LocalSummary.Pull(client,tag,new Progress<string>(),default);
            if(!await Notes.IsLocalChat(tag,default)) throw new Exception("Missing private chat");
        },default);
        if(Notes.PrivateClient.Value!=null) throw new Exception("Private client escaped scope");
        using var released=File.Open(Path.Combine(childFolder,"lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
    }
    Check(true,"private process discovery, pull, chat validation and exit across three sessions");
    using(var cancel=new CancellationTokenSource())
    {
        try
        {
            await LocalSummary.Run(fakeExe,childFolder,async client=>
            {
                cancel.Cancel();
                await LocalSummary.Pull(client,tag,new Progress<string>(),cancel.Token);
            },cancel.Token);
            throw new Exception("Cancellation ignored");
        }
        catch(OperationCanceledException)
        {
            using var released=File.Open(Path.Combine(childFolder,"lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Check(Notes.PrivateClient.Value==null,"cancelled server releases store and client");
        }
    }
    using var http=new HttpClient(new PullMock()) {BaseAddress=new Uri("http://127.0.0.1:43210/api/")};
    await LocalSummary.Pull(http,tag,new Progress<string>(),default);
    try {await LocalSummary.Pull(http,tag,new Progress<string>(),default);throw new Exception();}
    catch(IOException) {Check(true,"pull stream requires success before committing");}
    try {await LocalSummary.Pull(http,"bad/tag",new Progress<string>(),default);throw new Exception();}
    catch(InvalidDataException) {Check(true,"pull restricted to catalog");}
}
finally {Directory.Delete(sandbox,true);}

Check(new Notes.Choice("gemma:latest",1).Matches("gemma") && !new Notes.Choice("gemma:2b",1).Matches("gemma"),"resolve default model tag without selecting a different model");
Check(OllamaStartup.ShouldStart(true,false,"qwen3.5:4b") &&
      !OllamaStartup.ShouldStart(false,false,"qwen3.5:4b") &&
      !OllamaStartup.ShouldStart(true,true,"qwen3.5:4b") &&
      !OllamaStartup.ShouldStart(true,false,null),"only auto-start for enabled AI summaries with a saved model");
var ollamaInfo=OllamaStartup.StartInfo(Path.GetFullPath("fake/ollama.exe"));
Check(ollamaInfo.Environment["OLLAMA_HOST"]=="127.0.0.1:11434" &&
    ollamaInfo.Environment["OLLAMA_MODELS"]==Environment.GetEnvironmentVariable("OLLAMA_MODELS") &&
    ollamaInfo.CreateNoWindow && !ollamaInfo.UseShellExecute && ollamaInfo.Arguments=="serve","local-only hidden launch inherits model location");
int probes=0,launches=0;
Task<List<Notes.Choice>> Offline(CancellationToken _) => throw new System.Net.Http.HttpRequestException("offline",
    new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused));
var restored=await OllamaStartup.Connect(t=>++probes<4 ? Offline(t) : Task.FromResult(new List<Notes.Choice>{new("qwen3.5:4b",1)}),
    ()=>launches++,default,0);
Check(launches==1 && probes==4 && restored.Single().Name=="qwen3.5:4b","launch once and wait for local models");
await OllamaStartup.Connect(_=>Task.FromResult(new List<Notes.Choice>()),()=>launches++,default,0);
Check(launches==1,"reuse a running server even if its list is empty");
try { await OllamaStartup.Connect(Offline,null,default,0); throw new Exception(); }
catch(System.Net.Http.HttpRequestException) {Check(launches==1,"offline manual mode never launches");}
try { await OllamaStartup.Connect(_=>throw new System.Net.Http.HttpRequestException("invalid response"),()=>launches++,default,0); throw new Exception(); }
catch(System.Net.Http.HttpRequestException) {Check(launches==1,"no launch when another service responds");}
try { await OllamaStartup.Connect(Offline,()=>launches++,default,0); throw new Exception(); }
catch(TimeoutException) {Check(launches==2,"bounded retries without repeated starts");}
try { await OllamaStartup.Connect(Offline,()=>launches++,new CancellationToken(true),0); throw new Exception(); }
catch(OperationCanceledException) {Check(launches==2,"shutdown prevents launch");}

List<SpeakerAnalysis.Turn> ranges=[new(0,2,"Speaker 1"),new(1.6,3,"Speaker 2"),new(3,5,"Speaker 1")];
Check(SpeakerAnalysis.Match(ranges,0,1)=="Speaker 1" && SpeakerAnalysis.Match(ranges,1.6,1.9)=="overlap","speaker and simultaneous voices");
Check(SpeakerAnalysis.Match(ranges,2.6,3.2)=="unknown" && SpeakerAnalysis.Match(ranges,7,8)=="unknown","ambiguous and unsupported times stay unknown");
var reviewNote="# Meeting\r\n## Transcript\r\n[00:00:00] PC · Speaker 1: Hello.\r\n[00:00:02] Mic · Speaker 1: Hi.\r\n[00:00:03] PC · Speaker 1: Me again.\r\n";
var firstTurn=Notes.Review(reviewNote).First();
var updatedNote=Notes.Relabel(reviewNote,firstTurn,"Lee",true);
Check(updatedNote==reviewNote.Replace("PC · Speaker 1","PC · Lee"),"rename only on the chosen source, preserve CRLF");
Check(Notes.Relabel(reviewNote,firstTurn,"Speaker 2",false).Contains("PC · Speaker 1: Me again."),"single-turn reassignment");
Check(Notes.Passages(updatedNote.Split("## Transcript")[1])[0].Speech=="Hello.","manual names excluded from summary input");
try { Notes.Relabel(reviewNote,firstTurn,"Bad\nlabel",false); throw new Exception(); }
catch(ArgumentException) { Check(true,"prevent label injection"); }
Check(!TranscriptClipboard.HasWords(".") && !TranscriptClipboard.HasWords(" …?! ") &&
    !TranscriptClipboard.HasWords(Notes.Clean("Umm.")), "reject punctuation-only dictation before copying");
Check(TranscriptClipboard.HasWords("7") && TranscriptClipboard.HasWords("I."), "keep short words and numbers");
var busy = new System.Runtime.InteropServices.COMException("Simulated clipboard contention");
int writes = 0, reads = 0;
string clipboard = "";
Check(await TranscriptClipboard.CopyAsync("Report due Friday.", value => {
    if (++writes < 3) throw busy;
    clipboard = value;
}, () => ++reads < 2 ? throw busy : clipboard, default) && writes == 3 && reads == 2,
    "retry busy reads without repeating a successful write");
writes = 0;
Check(!await TranscriptClipboard.CopyAsync("Report", _ => writes++, () => ".", default) && writes == 1,
    "do not claim success or overwrite a replacement");
Check(!await TranscriptClipboard.CopyAsync("Report", _ => {}, () => "", default), "detect a silent copy failure");
Check(!await TranscriptClipboard.CopyAsync("Report", _ => throw busy, () => "Report", default),
    "permanently busy clipboard returns failure");
Check(!await TranscriptClipboard.MatchesAsync("Report", () => "New item", default),
    "detect replacement during paste target validation");

Check(new[]{"qwen3.5:4b","granite4.1:8b","qwen3.5:9b","granite4.1:3b","lfm3:1.7b","granite3.3:2b","gemma3:1b"}
    .All(tag=>Notes.Catalog.Count(c=>c.Name==tag)==1),"summary model catalog tags");
Check(Notes.Suggest(16,8_000_000_000).Name=="granite4.1:8b" && Notes.Suggest(7,8_000_000_000).Name=="granite4.1:3b"
    && Notes.Catalog.Select(c=>c.Tier).Distinct().SequenceEqual(["Entry-level","Mid-range","High-end"]),"tiered summary recommendations respect available RAM");
Check(Notes.Known("gemma4:e2b")!=null && !Notes.Catalog.Any(m=>m.Name=="gemma4:e2b") && Notes.Known("other")==null,"retired tags remain recognized without allowing new downloads");
Check(Notes.Suggest(16).Name=="qwen3.5:4b" && Notes.Suggest(6).Name=="granite3.3:2b" &&
    Notes.Suggest(4.5).Name=="gemma3:1b" && !Notes.Suggest(2).Fits(2),"rank suggestions by available memory");
var integrated = new SpeechDevice("i","Integrated",0,false,16000000000,"Vulkan0");
var dedicated = new SpeechDevice("d","Dedicated",1,true,8000000000,"Vulkan1");
SpeechDevice[] hybrid = [SpeechDevice.Auto, integrated, dedicated, SpeechDevice.Cpu];
Check(SpeechDevice.Candidates(hybrid,"auto").SequenceEqual([dedicated,integrated,SpeechDevice.Cpu]),
    "dedicated GPU ahead of integrated even when integrated is device zero");
Check(SpeechDevice.Candidates(hybrid,"i").First() == integrated,"manual integrated GPU override");
Check(SpeechDevice.Candidates(hybrid,"cpu").Single() == SpeechDevice.Cpu,"manual CPU override");
Check(SpeechDevice.Candidates([integrated],"missing").First() == integrated,"missing saved GPU");
Check(SpeechDevice.Candidates([],"auto").Single() == SpeechDevice.Cpu,"no GPU available");
var legacy = new MainWindow.UserSettings { TriggerVirtualKey = 0x78 };
legacy.UpgradeShortcuts();
Check(legacy.Shortcut == DictationShortcut.Default && legacy.MeetingShortcut == DictationShortcut.MeetingDefault,
    "upgrade old F9 default to separate period and comma shortcuts");
legacy.TriggerVirtualKey = 0x78;
legacy.UpgradeShortcuts();
Check(legacy.Shortcut.Key == 0x78,"explicit F9 choice survives later launches");
var custom = new MainWindow.UserSettings { TriggerVirtualKey = 0x47, TriggerModifiers = ShortcutModifiers.Alt };
custom.UpgradeShortcuts();
Check(custom.Shortcut == new DictationShortcut(0x47,ShortcutModifiers.Alt),"preserve custom shortcuts");

Check(Notes.Clean("Um, let's meet Tuesday, I mean Wednesday.") == "let's meet Wednesday.","correction");
Check(Notes.Clean("The museum has aluminum.") == "The museum has aluminum.","word boundaries");
var echo = """
[00:00:04] PC · Speaker 5: Here is a short
[00:00:05] Mic · Speaker 2: Here is a short example.
[00:00:06] PC · Speaker 1: example.
[00:00:07] Mic · Speaker 3: Here is a different example.
[00:01:30] Mic · unknown: Here is a short example.
""";
Check(string.Join("\n",Notes.Passages(echo).Select(x=>x.Speech)) == "Here is a short\nexample.\nHere is a different example.\nHere is a short example.",
    "strip unreliable labels, remove split-track echo, preserve different and later speech");
var echoCase="""
[00:00:00] Mic · Speaker 1: We use the example to compare these two choices.
[00:00:00] PC · Speaker 1: We use the example to compare these
[00:00:03] PC · Speaker 1: two choices.
[00:00:03] Mic · Speaker 2: What about the warranty?
[00:00:05] Mic · Speaker 2: I will not approve this plan.
[00:00:05] PC · Speaker 1: I will approve this plan.
[00:01:10] Mic · Speaker 1: We use the example to compare these two choices.
""";
var compact=Notes.ReadableTranscript(echoCase);
Check(!compact.Contains("[00:00:00] Mic") && compact.Contains("What about the warranty?") && compact.Contains("not approve") && compact.Contains("[00:01:10] Mic"),"new notes drop split playback echo and keep novel, negated and later mic comments");
Check(Notes.Resolve(Notes.Template.Automatic,"Many viewers had concerns about our test.")==Notes.Template.Podcast,"detect presentation context");
Check(Notes.FollowUps(Notes.Passages("I'll look up this."),Notes.Template.Meeting)=="","vague recognition fragment isn't a commitment");
Check(Notes.Passages("[00:00:01] PC · Speaker 1: A full\n[00:00:03] PC · Speaker 1: sentence.\n[00:00:05] PC · Speaker 2: Yes.")[0].Speech=="A full sentence.",
    "rejoin fragmented speech without crossing speaker changes");
var passages = Notes.Passages("[00:00:00] PC · Speaker 1: This is David.\n[00:00:02] Mic: We discussed Taylor.\n[00:00:07] PC: I will send the report Friday.");
var highlights=Notes.FollowUps(passages,Notes.Template.Meeting);
Check(highlights.Contains("[00:00:07] PC") && highlights.Contains("report Friday"),"commitment quoted with timestamp");
Check(!highlights.Contains("Taylor") && !highlights.Contains("Speaker 1"),"exclude mentions and inferred identities");
Check(Notes.FollowUps(passages,Notes.Template.Podcast)=="","no task boilerplate on podcasts");
Check(Notes.FollowUps(Notes.Passages("I will send the report Friday.\nActually, cancel that.\nWe could try it.\nIf time allows I will deliver it."),Notes.Template.Meeting)=="","reject corrected and hypothetical tasks");
Check(Notes.FollowUps(Notes.Passages("We decided to keep the design.\nI will send it Friday.\nActually, scratch that. I will send it Monday."),Notes.Template.Meeting) is var corrected && corrected.Contains("Decisions") && corrected.Contains("Monday") && !corrected.Contains("Friday"),"retain unrelated decisions during corrections");
Check(Notes.FollowUps(Notes.Passages("We agreed to use the new design."),Notes.Template.Meeting).Contains("Decisions"),"explicit decision");
Check(!Notes.Supported("Project Mercury costs 700 dollars.","Project Mercury costs 70 dollars."),"reject invented amounts");
Check(!Notes.Supported("The cloud chamber was invented by John.","The cloud chamber was invented by Charles. The new one was designed by John."),"reject crossed attributions");
Check(!Notes.Supported("The committee approved the budget.","The committee reviewed the budget."),"reject unsupported approval");
Check(Notes.Supported("The team reviewed the project schedule.","The team reviewed the project schedule yesterday."),"retain supported claim");
Check(Notes.FollowUps(Notes.Passages("I will deliver it Friday. Actually, I will deliver it Monday."),Notes.Template.Meeting) is var oneLine && !oneLine.Contains("Friday") && oneLine.Contains("Monday"),"same-line correction");
Check(Notes.EvidenceFor("The tool solved the episode ordering problems.","The tool checks episode numbers and ordering problems.")==null,"a proposed solution is not proof of completion");
Check(Notes.EvidenceFor("Atlas handles image compression using adaptive filtering.","Atlas starts the project. Another tool handles image compression using adaptive filtering.")==null,"do not merge distinct product capabilities");
Check(Notes.LocalProof("The team reviewed the project schedule.","The team reviewed the project schedule yesterday.").Contains("yesterday"),"recover local proof if the model omits the separator");
Check(Notes.LocalProof("The project cost 500 dollars.","The project cost 50 dollars.")=="","local evidence fallback rejects changed amounts");
Check(Notes.VerifiedSentence("The team reviewed the project schedule.","reviewed the project schedule","The team reviewed the project schedule yesterday."),"accept grounded paraphrase with matching evidence");
Check(!Notes.VerifiedSentence("The team reviewed the project schedule.","approved the project schedule","The team reviewed the project schedule yesterday."),"reject invented evidence");
Check(Notes.EvidenceFor("The project budget was 900 dollars.","The project budget was 90 dollars.")==null,"evidence verifier blocks invented amounts");
Check(Notes.EvidenceFor("The team agreed to ship on Tuesday.","The team discussed plans to ship on Tuesday.")==null,"evidence verifier blocks invented agreement");
Check(Notes.EvidenceFor("The team reviewed the project schedule.","The team reviewed the project schedule yesterday.")!=null,"evidence verifier accepts supported claim");
Check(Notes.Resolve(Notes.Template.Automatic,"Listen to this podcast.")==Notes.Template.Podcast,"automatic template");
Check(Notes.FilterAds(Notes.Passages("Opening.\nThis episode is brought\nto you by Example.\nVisit example.com today.\nNext topic.")).Count==2,"bounded sponsor exclusion");
Check(Notes.FilterAds(Notes.Passages("This episode is sponsored by Example.\nNext topic.")).Count==2,"keep content after ambiguous ad start");
if (args is ["--summary",var modelName])
{
    var samplePath = Path.GetFullPath(".local-build/checks/summary-sample.md");
    var sample = await File.ReadAllTextAsync(samplePath);
    var divider = sample.Contains("\r\n## Transcript\r\n") ? "\r\n## Transcript\r\n" : Notes.Divider;
    var body = sample[sample.IndexOf(divider,StringComparison.Ordinal)..];
    await Notes.Summarize(samplePath,modelName,default);
    var updatedSample = await File.ReadAllTextAsync(samplePath);
    Check(updatedSample.EndsWith(body,StringComparison.Ordinal),"verbatim transcript retained");
    Console.WriteLine(updatedSample[..updatedSample.IndexOf(divider,StringComparison.Ordinal)]);
    return;
}
var note = "# Meeting\nMy notes: budget approved.\n"+Notes.Divider+"[00:00:01] Mic: Hello.";
var draft = Notes.WithDraft(note,"First draft");
var revised = Notes.WithDraft(draft,"New draft");
Check(revised.Contains("budget approved") && revised.EndsWith(note[note.IndexOf(Notes.Divider)..])
    && !revised.Contains("First draft") && revised.Contains("New draft"),"regenerate without losing notes or duplicating unchanged draft");
Check(Notes.WithDraft(draft.Replace("First draft","My corrections"),"Revision").Contains("My corrections"),
    "edited summary survives regeneration");
var many = Enumerable.Range(1,4000).Select(id=>new Notes.Passage("","",$"Original line {id}.")).ToList();
var sequence=Notes.Sections(many);
Check(sequence.Count>1 && sequence[^1].Speech.EndsWith("Original line 4000."),"keep late topics");
var folder = Path.GetFullPath(".local-build/checks");
Directory.CreateDirectory(folder);
var file = Path.Combine(folder,"test.md");
var recent = new MainWindow.Dictation(new DateTime(2026,12,11,10,23,45),"Sample dictation",Guid.NewGuid());
var savedPath = Path.Combine(folder,recent.FileName);
try
{
    Check(MainWindow.LibraryEntries(folder,[recent],"Sample",2,default).Any(e=>e.Session==recent && e.Kind=="Quick dictation")
        && !MainWindow.LibraryEntries(folder,[recent],"Sample",1,default).Any(e=>e.Session==recent),
        "search session dictations without showing them in meetings");
    await recent.WriteAsync(folder,default);
    Check(MainWindow.LibraryEntries(folder,[recent with {Saved=true}],"Sample",2,default)
        .Single(e=>e.Path==savedPath).Session==null,"saved dictation appears once in Library");
    Check(MainWindow.LibraryEntries(folder,[],"Sample",0,default).Any(e=>e.Path==savedPath),
        "saved dictation is searchable after the session ends");
    Check(recent.FileName.StartsWith("Whisper Dictation 2026-12-11 10-23-45 ") &&
        await File.ReadAllTextAsync(savedPath) == recent.Transcript, "save recent text with its original timestamp");
    try { await (recent with { Transcript = "Changed" }).WriteAsync(folder,default); }
    catch (IOException) { }
    Check(await File.ReadAllTextAsync(savedPath) == recent.Transcript &&
        !Directory.EnumerateFiles(folder,recent.FileName+".*.tmp").Any(),"duplicate save cannot overwrite a note or leave temporary files");
}
finally { File.Delete(savedPath); }
using (var onlyPC = new Meeting(folder,(IWaveIn?)null,()=>new Fake(new WaveFormat(16000,16,1),new byte[3200])))
{
    await onlyPC.Stop();
    Check(Directory.EnumerateFiles(folder,"*.pcm").Count()==1,"PC-only capture uses one track without microphone");
}
try
{
    using var neither = new Meeting(folder,(IWaveIn?)null,null);
    throw new Exception("Missing source validation");
}
catch (ArgumentException) { Check(true,"reject recording with no sources"); }
for(int i=0;i<100;i++)
{
    using var session = new Meeting(folder,new Fake(new WaveFormat(16000,16,1),new byte[3200]),null);
    await session.Stop();
}
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"100 capture cycles cleaned up");
var broken = new Meeting(folder, new Fake(new WaveFormat(16000,16,1),new byte[1600],true),
    () => new Fake(new WaveFormat(16000,16,1),new byte[1600]));
await broken.Stop();
Check(Directory.EnumerateFiles(folder,"*.pcm").Count() == 2,"both tracks present until processing ends");
try
{
    broken.Dispose();
    throw new Exception("Expected simulated device failure");
}
catch (IOException ex) when (ex.InnerException is InvalidOperationException) { }
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"both tracks deleted after device disposal error");
if (args is ["--import",var inputPath])
{
    var full=Path.GetFullPath(inputPath);
    static byte[] AudioDigest(string path)
    {
        using var fileStream=File.OpenRead(path);
        return System.Security.Cryptography.SHA256.HashData(fileStream);
    }
    var hash=AudioDigest(full);
    var timer=System.Diagnostics.Stopwatch.StartNew();
    var loaded=SpeechDevice.Load("local-data/Models/"+ModelFile.Speech[0].Name,SpeechDevice.Discover(),SpeechDevice.Auto.Id,default);
    using var engine=loaded.Model;
    Console.WriteLine(loaded.Active.Name+" "+loaded.Active.Backend);
    using(var imported=new Meeting(full))
    {
        File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
        bool failed=await imported.Transcribe(engine,"local-data/Models/"+ModelFile.FastVoices.Name,file,new Progress<string>(),default,2);
        Check(!failed,"speaker model available during import");
    }
    var transcript=File.ReadAllText(file);
    Console.WriteLine(transcript);
    Console.WriteLine(timer.Elapsed);
    Check(Notes.Review(transcript).All(x=>x.Source=="File") && Notes.Review(transcript).Select(x=>x.Label).Where(x=>x.StartsWith("Speaker ")).Distinct().Count()==2,"imported two speakers");
    await Notes.Summarize(file,"",default,Notes.Template.Podcast,true);
    Check(File.ReadAllText(file).Contains("## Source excerpts") && File.ReadAllText(file).EndsWith(transcript[transcript.IndexOf(Notes.Divider)..]),"no Ollama needed for source excerpts");
    Check(hash.SequenceEqual(AudioDigest(full)),"source audio unchanged");
    return;
}
if (args is ["--podcast",var testWave])
{
    using var sourceAudio=new WaveFileReader(testWave);
    var raw=new byte[sourceAudio.Length];
    sourceAudio.ReadExactly(raw);
    RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
    using var testFactory=WhisperFactory.FromPath("local-data/Models/"+ModelFile.Speech[0].Name);
    File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
    using var replay=new Meeting(folder,null,()=>new Fake(sourceAudio.WaveFormat,raw));
    await replay.Stop();
    var timer=System.Diagnostics.Stopwatch.StartNew();
    var failed=await replay.Transcribe(testFactory,"local-data/Models/"+ModelFile.Voices.Name,file,new Progress<string>(),default,2);
    var podcastNote=File.ReadAllText(file);
    Console.WriteLine(podcastNote);
    Console.WriteLine(timer.Elapsed);
    Check(!failed && Notes.Review(podcastNote).Where(r=>r.Label.StartsWith("Speaker ")).Select(r=>r.Label).Distinct().Count()==2,"two voices in PC-only transcript");
    return;
}
if (args.Length < 3) return;
Check(await ModelFile.Speech.Single(m=>m.Name==Path.GetFileName(args[0])).Valid(args[0],default),"Whisper checksum");
Check(await ModelFile.Voices.Valid(args[1],default),"speaker checksum");
using var audio = new AudioFileReader(args[2]);
var mic = new WdlResamplingSampleProvider(audio,16000).ToWaveProvider16();
byte[] Read(IWaveProvider wave)
{
    var data = new byte[wave.WaveFormat.AverageBytesPerSecond*15];
    return data[..wave.Read(data,0,data.Length)];
}
var bytes = Read(mic);
// Repeat after the old three-minute cutoff, with silence in between.
var delayed = new byte[7*28*32000+bytes.Length];
bytes.CopyTo(delayed,0);
bytes.CopyTo(delayed,delayed.Length-bytes.Length);
audio.Position=0;
var pc = new WdlResamplingSampleProvider(audio,48000).ToStereo().ToWaveProvider();
var stereo = Read(pc);
RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
using var factory = WhisperFactory.FromPath(args[0]);
File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
using (var session = new Meeting(folder,new Fake(mic.WaveFormat,delayed),()=>new Fake(pc.WaveFormat,stereo)))
{
    await session.Stop();
    await session.Transcribe(factory,args[1],file,new Progress<string>(),default);
}
var result = File.ReadAllText(file);
Console.WriteLine(result);
Check(result.Contains("[00:03:16] Mic · Speaker 1"), "same voice after 196 seconds");
Check(result.Contains("Mic · Speaker 1") && result.Contains("PC · Speaker 1") && result.Contains("Friday"),"dual audio transcription and voice extraction");
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"audio released");
await Notes.CompactRecording(file,default);
var cleaned=await File.ReadAllTextAsync(file);
Check(cleaned.Contains("Friday") && cleaned.Contains("[00:03:16] Mic"),"retain delayed speech after echo filtering");
await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
var excerpts=await File.ReadAllTextAsync(file);
Check(excerpts.Contains("## Source excerpts") && excerpts.EndsWith(cleaned[cleaned.IndexOf(Notes.Divider)..]),"offline draft keeps timed transcript");
result=cleaned;
if (args.Length > 3)
{
    await Notes.Summarize(file,args[3],default);
    var summary = File.ReadAllText(file);
    Console.WriteLine(summary);
    Check(summary.Split("## Action items")[1].Split(Notes.Divider)[0].Contains("Friday"),"deadline in action items");
    Check(summary.Contains("## Summary") && summary.EndsWith(result[result.IndexOf(Notes.Divider)..]),"local summary and preserved transcript");
}

sealed class Fake(WaveFormat format,byte[] data,bool failOnDispose=false) : IWaveIn
{
    public WaveFormat WaveFormat {get;set;} = format;
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    public void StartRecording() => DataAvailable?.Invoke(this,new WaveInEventArgs(data,data.Length));
    public void StopRecording() => RecordingStopped?.Invoke(this,new StoppedEventArgs());
    public void Dispose() { if (failOnDispose) throw new InvalidOperationException("Simulated device error"); }
}

sealed class RepeatClip(float[] clip,int seconds) : ISampleProvider
{
    public WaveFormat WaveFormat => WaveFormat.CreateIeeeFloatWaveFormat(16000,1);
    int position;
    public int Read(float[] buffer,int offset,int count)
    {
        int n=Math.Min(count,(seconds==0 ? clip.Length : seconds*16000)-position);
        for(int i=0;i<n;i++) buffer[offset+i]=clip[position++%clip.Length];
        return n;
    }
}


sealed class PullMock : HttpMessageHandler
{
    int requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        if(request.RequestUri?.AbsolutePath!="/api/pull" || request.Method!=HttpMethod.Post) throw new Exception("Unexpected call");
        string body="{\"status\":\"pulling\",\"total\":100,\"completed\":50}\n";
        if(requests++==0) body+="{\"status\":\"success\"}\n";
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
    }
}

sealed class CpuFixtureHandler : DelegatingHandler
{
    public CpuFixtureHandler() : base(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}) {}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        if(request.RequestUri!.AbsolutePath.EndsWith("/generate"))
        {
            var payload=System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
            payload["options"]!["num_gpu"]=0;
            payload["options"]!["num_thread"]=6;
            request.Content=new StringContent(payload.ToJsonString(),System.Text.Encoding.UTF8,"application/json");
        }
        var response=await base.SendAsync(request,token);
        if(request.RequestUri.AbsolutePath.EndsWith("/generate"))
        {
            var answer=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            Console.WriteLine(answer.RootElement.GetProperty("response").GetString());
        }
        return response;
    }
}

sealed class CapturedResponses : HttpMessageHandler
{
    readonly System.Text.Json.JsonElement[] answers=System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement[]>(File.ReadAllText(".local-build/replay.json"))!;
    int index;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        string content=request.RequestUri!.AbsolutePath switch
        {
            "/api/tags"=>"""{"models":[{"name":"qwen3.5:4b","size":3324175492}]}""",
            "/api/show"=>"""{"model_info":{"general.architecture":"fixture"},"capabilities":["completion"]}""",
            "/api/generate"=>System.Text.Json.JsonSerializer.Serialize(new {response=answers[index++].GetRawText()}),
            _=>throw new InvalidOperationException()
        };
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(content)});
    }
}
