global using System.IO;
global using System.Net.Http;
using WhisperWindows;
using Whisper.net;
using Whisper.net.LibraryLoader;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

if(args is ["--preview-audio"]) { await PreviewChecks.Live(Check); return; }
if(args is ["--memo-replay"]) { await NoteSharingChecks.Replay(Check); return; }
if(args is ["--local-voices"]) { VoiceChecks.Live(); return; }
if(args is ["--quick-test"]) { await SpeechProbeChecks.Live(); return; }
if(args is ["--screen-privacy"]) { ScreenPrivacyChecks.Live(); return; }
if(args is ["--gpu-startup"]) { await SpeechStartupChecks.Live(Check); return; }
if(args is ["--gpu-standby"]) { SleepChecks.Live(Path.GetFullPath("local-data/Models"),gpu:true); return; }
if(args is ["--standby-model",var standbyFolder]) { SleepChecks.Live(Path.GetFullPath(standbyFolder)); return; }
if(args is ["--cohere"]) { await CohereChecks.Live(Check); return; }
if(args is ["--compare-asr"]) { await CohereChecks.Live(Check,true); return; }
if(args is ["--cohere-workflow"]) { CohereWorkflow.Run(); return; }
if(args is ["--tiny"]) { await TinyChecks.Live(Check); return; }
if(args is ["--tour-setup"]) { TourSetup.Run(); return; }
if(args is ["--reliability"])
{
    // List every failure instead of stopping at the first.
    int failed=0;
    await ReliabilityChecks.Run((ok,name)=>{ Console.WriteLine((ok ? "PASS " : "FAIL ")+name); if(!ok) failed++; });
    Environment.ExitCode=failed;
    return;
}
if(args is ["--long-recording"]) { await LongRecordingChecks.Run(Check); return; }
if(args is ["--resampler"]) { ResamplerChecks.Run(Check); return; }
if(args is ["--audio-files"]) { AudioFileChecks.Run(Check); return; }
if(args is ["--speaker-regression"]) { await DiarizationUpgrade.PodcastRegression(Check); return; }
if(args is ["--speaker-ci"]) { await DiarizationUpgrade.ReleaseAudio(Check); return; }
if(args is ["--dictation-clips",var clipAudio,var clipCuts,var clipEngine])
{
    await LongCallChecks.Clips(Path.GetFullPath(clipAudio),Path.GetFullPath(clipCuts),clipEngine);
    return;
}
if(args is ["--long-call",var recording,var speakerMode,var asrEngine])
{
    await LongCallChecks.Run(Path.GetFullPath(recording),speakerMode,asrEngine);
    return;
}
if(args is ["--pc-speed"]) { await PcGuideChecks.Live(); return; }
if(args is ["--pc-plan"]) { PcGuideChecks.Apply(); return; }
if(args is ["--pc-quick-ui"]) { PcGuideChecks.Apply(true); return; }
if(args is ["--wave4-assets"])
{
    var progress=new Progress<string>(Console.WriteLine);
    foreach(var asset in MeetingBundle.Qwen.Files) await asset.Ensure(WaveFour.Weights,progress,default);
    await MeetingBundle.Qwen.Verify(WaveFour.Weights,default);
    Console.WriteLine("PASS verified Qwen model and audio projector");
    return;
}

if(args is ["--wave4",var serverPath,var asrDevice])
{
    await WaveFour.Benchmark(Path.GetFullPath(serverPath),asrDevice);
    return;
}

if(args is ["--wave3", "whisper" or "parakeet"])
{
    await WaveThree.Benchmark(args[1]=="parakeet");
    return;
}

if(args is ["--wave3-assets"])
{
    var root=Path.GetFullPath(".local-build/w3");
    IProgress<string> progress=new Progress<string>(Console.WriteLine);
    await MeetingBundle.Vad.Ensure(root,progress,default);
    await MeetingBundle.Parakeet.Install(root,progress,default);
    Console.WriteLine("PASS verified meeting model files");
    return;
}

if(args is ["--vad-gate"])
{
    WaveThree.LiveVad(Check);
    await WaveThree.VerifyAssets(Check);
    return;
}

if(args is ["--avx2-gate"])
{
    if(!System.Runtime.Intrinsics.X86.Avx2.IsSupported || !Environment.Is64BitProcess)
        throw new PlatformNotSupportedException("Requires x64 AVX2");
    var fixture=new ModelFile("Two speakers","1-two-speakers-en.wav",512044,
        "f1c877dc01595e28be7147bf2fe38e5268147a868bf3fdb5c37b97f5940e21f3");
    Check(await fixture.Valid(".local-build/"+fixture.Name,default) &&
        await ModelFile.Segmentation.Valid("local-data/Models/"+ModelFile.Segmentation.Name,default),"AVX2 fixture and segmentation digests");
    foreach(var voice in new[]{ModelFile.FastVoices,ModelFile.Voices})
    {
        Check(await voice.Valid("local-data/Models/"+voice.Name,default),"speaker model digest "+voice.Label);
        using var detector=new SpeakerAnalysis("local-data/Models/"+voice.Name,"local-data/Models/"+ModelFile.Segmentation.Name);
        using var wav=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var turns=detector.Analyze(wav,0,_=>{},default,voice==ModelFile.Voices);
        Console.WriteLine($"AVX2 {voice.Name} "+string.Join(" ",turns.Select(t=>$"{t.Start:F2}-{t.End:F2} {t.Label}")));
        var labels=new[]{2,5,10,13}.Select(t=>SpeakerAnalysis.Match(turns,t,t+.3)).ToArray();
        if(labels.Any(l=>!l.StartsWith("Speaker ")) || labels[0]!=labels[1] || labels[2]!=labels[3] || labels[0]==labels[2])
            throw new Exception("Two-speaker regression");
        DiarizationUpgrade.QuietFixture(detector,voice==ModelFile.Voices,Check);
    }
    return;
}

if(args is ["--wave2",var directory,var index,var weights,var device,var cache,..])
{
    await WaveTwo.Compare(Path.GetFullPath(directory),int.Parse(index),Path.GetFullPath(weights),device,cache=="q8_0",args.ElementAtOrDefault(6),
        args.Length>7?Enum.Parse<Notes.Template>(args[7],true):Notes.Template.Meeting);
    return;
}

if(args is ["--shared-parakeet",_] or ["--idle-model",_] or ["--handoff" or "--handoff-parakeet" or "--handoff-qwen",_,_,_])
{
    var thread=new Thread(()=>IdleCheck.Run(Path.GetFullPath(args[1]),args.Length==4?Path.GetFullPath(args[2]):null,args.Length==4?Path.GetFullPath(args[3]):null,args[0]=="--handoff-parakeet",args[0]=="--handoff-qwen",args[0]=="--shared-parakeet"));
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    return;
}

if(args is ["--summary-child"]) { await Task.Delay(TimeSpan.FromSeconds(30)); return; }

if(args is ["--live-llm"] or ["--live-llm",_])
{
    await SummaryChecks.Live(Path.GetFullPath(args.Length==2 ? args[1] : Environment.GetEnvironmentVariable("WHISPER_SUMMARY_FOLDER")
        ?? throw new ArgumentException("Supply an installed LocalSummaries/GUID directory or set WHISPER_SUMMARY_FOLDER.")));
    return;
}

if(args is ["--caption-perf",var backend])
{
    var ccPath=backend=="tiny" ? await ModelFile.Speech[3].Ensure(Path.GetFullPath(".local-build/caption-test"),new Progress<string>(),default) : "local-data/Models/"+ModelFile.Speech[0].Name;
    var engineResult=SpeechDevice.Load(ccPath,SpeechDevice.Discover(backend!="auto"),backend=="auto"?"auto":"cpu",default);
    using var ccModel=engineResult.Model;
    using var ccProcessor=MainWindow.CreateCaptionProcessor(ccModel);
    using var ccWave=new WaveFileReader(".local-build/3-two-speakers-en.wav");
    using var currentProcess=System.Diagnostics.Process.GetCurrentProcess();
    Console.WriteLine(engineResult.Active.Name+" "+engineResult.Active.Backend);
    var ring=new CaptionAudio(ccWave.WaveFormat);
    var chunk=new byte[ccWave.WaveFormat.AverageBytesPerSecond*3];
    for(int cycle=0;cycle<(backend=="auto"?20:4);cycle++)
    {
        if(ccWave.Length-ccWave.Position<chunk.Length) ccWave.Position=0;
        ccWave.ReadExactly(chunk);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        for(int pos=0;pos<chunk.Length;pos+=chunk.Length/30)
            ring.Push(chunk.AsSpan(pos,chunk.Length/30).ToArray(),chunk.Length/30);
        var mixed=new float[48000];
        int n=ring.Mix(mixed);
        var elapsed=watch.Elapsed.TotalMilliseconds;
        var words="";
        await foreach(var seg in ccProcessor.ProcessAsync(mixed,default)) words+=seg.Text;
        currentProcess.Refresh();
        Console.WriteLine($"chunk {cycle} {n} samples mix {elapsed:F2}ms total {watch.Elapsed.TotalMilliseconds:F0}ms words {words.Length} chars working set {currentProcess.WorkingSet64/1048576} MiB handles {currentProcess.HandleCount}");
    }
    return;
}

if(args is ["--compare-podcast",var podcastInput,var outDir,var which])
{
    var lines=File.ReadAllLines(podcastInput);
    int first=Array.IndexOf(lines,"Transcript")+1;
    if(first<2) throw new InvalidDataException();
    var body=new List<string>();
    for(int i=first;i<lines.Length;i++)
    {
        var line=lines[i].Trim();
        if(line=="") continue;
        if(System.Text.RegularExpressions.Regex.IsMatch(line,@"^\[\d\d:\d\d:\d\d\] ")) body.Add(line+": ");
        else body[^1]+=line;
    }

    var root=Path.GetFullPath(".local-build/compare-private");
    Directory.CreateDirectory(outDir);
    foreach(int k in which.Split(',').Select(int.Parse))
    {
        var model=LocalSummary.Downloads[k].Name;
        Console.WriteLine($"Starting {k} {model}");

        string? id=null;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var token=timeout.Token;
        try
        {
            id=await LocalSummary.InstallLlama(root,model,new Progress<string>(),token);
            foreach(int minutes in new[]{2,5,int.MaxValue})
            {
                var clipLabel=minutes==int.MaxValue ? "full" : $"{minutes}m";
                var subset=body.Where(l=>TimeSpan.Parse(l[1..9]).TotalMinutes<minutes).ToArray();
                var source=Notes.Divider+"\n"+string.Join("\n\n",subset)+"\n";
                var comparisonFile=Path.Combine(outDir,$"{k}-{clipLabel}.md");
                using(var writer=new StreamWriter(new FileStream(comparisonFile,FileMode.CreateNew,FileAccess.Write)))
                    await writer.WriteAsync("# Podcast"+source);
                var sw=System.Diagnostics.Stopwatch.StartNew();
                long peak=0; double cpu=0;
                var work=Task.Run(()=>LocalSummary.Summarize(root,id,model,()=>Notes.Summarize(comparisonFile,model,token,Notes.Template.Podcast),token));
                while(!work.IsCompleted)
                {
                    foreach(var proc in System.Diagnostics.Process.GetProcessesByName("llama-server"))
                    using(proc)
                    {
                        try
                        {
                            if(proc.MainModule?.FileName.StartsWith(root,StringComparison.OrdinalIgnoreCase)==true)
                            { peak=Math.Max(peak,proc.PeakWorkingSet64); cpu=Math.Max(cpu,proc.TotalProcessorTime.TotalSeconds); }
                        }
                        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException) {}
                    }
                    await Task.WhenAny(work,Task.Delay(150));
                }
                string? failure=null;
                try { await work; } catch(Exception ex) when(!token.IsCancellationRequested) { failure=ex.Message; }
                sw.Stop();
                var output=await File.ReadAllTextAsync(comparisonFile);
                if(!output.EndsWith(source)) throw new Exception("Changed transcript");
                var report=$"{clipLabel} {k} {model} {sw.Elapsed.TotalSeconds:F2}s · {peak/1048576} MiB peak working set · {cpu:F2} CPU seconds · {subset.Length} turns · summary {output.Contains("## Summary")} {failure}";
                Console.WriteLine(report);
                File.AppendAllText(Path.Combine(outDir,"times.txt"),report+"\n");
            }
        }
        catch(Exception ex) {Console.WriteLine(ex.Message);}
        finally { if(id!=null && !await LocalSummary.RemoveAsync(root,id,model)) throw new Exception("Cleanup failed"); }
    }
    return;
}

if(args is ["--release-live"])
{
    using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(6));
    var current=await AppRelease.Latest(limit.Token);
    Console.WriteLine($"Official {current.Tag}, {current.Bytes} bytes");
    var path=Path.GetFullPath($".local-build/WhisperUpdate-{Guid.NewGuid():N}.exe");
    try
    {
        await current.Download(path,new Progress<int>(),limit.Token);
        Console.WriteLine("PASS live installer download and digest, no execution");
    }
    finally { File.Delete(path); }
    return;
}
if(args is ["--update-ui"]) { UpdateChecks.Ui(); return; }

if(args is ["--storage-live"]) { await StorageChecks.Run(); return; }

if(args is ["--llama-smoke"] or ["--cpu-smoke"] or ["--medium-smoke"] or ["--model-smoke",_])
{
    var root=Path.GetFullPath(".local-build/llama-check");
    var model=LocalSummary.Downloads[args[0] switch {"--model-smoke"=>int.Parse(args[1]),"--cpu-smoke"=>3,"--medium-smoke"=>1,_=>0}].Name;
    var id=await LocalSummary.InstallLlama(root,model,new Progress<string>(s=>{if(s.EndsWith(" 100%")) Console.WriteLine(s);}),default);
    var smokeFile=Path.Combine(root,Guid.NewGuid()+".md");
    try
    {
        var source=Notes.Divider+"[00:00:00] Mic · Speaker 1: The design team tested three layouts for the new calendar. The team chose the weekly layout because it was easier to read on small screens.\n\n[00:00:15] PC · Speaker 2: We agreed to delay the calendar release until the new layout passes accessibility checks. The old layout is still available for existing users.";
        await File.WriteAllTextAsync(smokeFile,"# Meeting"+source);
        await LocalSummary.Summarize(root,id,model,()=>Notes.Summarize(smokeFile,model,default,Notes.Template.Meeting),default);
        var smokeResult=await File.ReadAllTextAsync(smokeFile);
        Console.WriteLine(smokeResult);
        if(!smokeResult.Contains("## Summary") || !smokeResult.Split(Notes.Divider)[0].Contains("delay the calendar release") || !smokeResult.EndsWith(source) || Notes.PrivateClient.Value!=null)
            throw new Exception("Summary or transcript check failed");
    }
    finally
    {
        File.Delete(smokeFile);
        if(!await LocalSummary.RemoveAsync(root,id,model)) throw new Exception("Private cleanup failed");
    }
    return;
}

if(args.Length>=2 && args[0]=="--review-note")
{
    var raw=(await File.ReadAllTextAsync(args[1])).Replace("\r\n","\n").Split(Notes.Divider)[1];
    var clean=Notes.ReadableTranscript(raw);
    var output=Path.GetFullPath(".local-build/echo-review.md");
    await File.WriteAllTextAsync(output,"# Recording\n"+Notes.Divider+"\n"+clean);
    await Notes.Summarize(output,"",default,Notes.Template.Automatic,true);
    Console.WriteLine($"Filtered PC turns {Notes.WithoutEcho(raw).Count(r=>r.Source=="PC")} remaining.");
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

if (args is ["--recorder"])
{
    MeetingBookmarks.Checks(Check);
    RecorderSizeChecks.Run(Check);
    return;
}

if (args is ["--bar-list"])
{
    BarListChecks.Run(Check);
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

static void Check(bool ok,string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

WaveTwo.CheckCatalog(Check);
await UpdateChecks.Run(Check);
UninstallChecks.Run(Check);
var releaseJson="""
{"tag_name":"v0.63","prerelease":false,"draft":false,"assets":[{"name":"Whisper-Windows-Setup.exe","size":3,"digest":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad","browser_download_url":"https://github.com/ramamoo3/Whisper-Windows/releases/download/v0.63/Whisper-Windows-Setup.exe"}]}
""";
var release=AppRelease.Parse(releaseJson);
Check(release.NewerThan("0.63.0-preview.4+deadbeef") && release.NewerThan("0.62.0") &&
    !release.NewerThan("0.63.0+hash") && !release.NewerThan("0.64.0-preview.1"),"stable update ordering, prevent downgrade");
foreach(var invalid in new[]{releaseJson.Replace("github.com","invalid.example"),releaseJson.Replace("false","true"),releaseJson.Replace("sha256","unknown")})
{
    bool refused=false;
    try { AppRelease.Parse(invalid); } catch(InvalidDataException) { refused=true; }
    Check(refused,"reject untrusted or invalid release");
}
foreach(var data in new[]{"abc","ab","abcd","xyz"})
{
    bool valid=true;
    try { await release.CopyVerified(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(data)),Stream.Null,new Progress<int>(),default); }
    catch(InvalidDataException) { valid=false; }
    Check(valid==(data=="abc"),"check release length and SHA-256");
}
foreach(var (w,h,scale) in new[]{(1920,1080,1d),(1920,1080,1.5),(1920,1080,2d),(2560,1440,1.25),(3840,2160,2d)})
{
    var size=MainWindow.InitialSize(w/scale,h/scale-48);
    Check(size.Width<=w/scale && size.Height<=h/scale-48 && size.Width>=860,$"window fits {w} at {scale:P0}");
}
Check(SpokenText.Apply("• 1. Milk 2. Egg 3. Bacon 4. Bread",true,true,false)=="1. Milk\r\n2. Egg\r\n3. Bacon\r\n4. Bread","numbered list with stray bullet");
Check(SpokenText.Apply("Start a list. 1. Milk 2. Egg 3. Bacon 4. Bread. End list.",true,true,false).StartsWith("1. Milk\r\n2. Egg\r\n"),"numbered list after spoken list start");
Check(SpokenText.Apply("I paid 1.25 and 2.50",true,false,false)=="I paid 1.25 and 2.50","decimal safety");
const string grocery="Create a list: 1 Milk, 2 Eggs, 3 Bread, 4 Buns, 6 Bacon.";
Check(SpokenText.Apply(grocery,true,true,false)=="1. Milk\r\n2. Eggs\r\n3. Bread\r\n4. Buns\r\n6. Bacon.","explicit list preserves skipped number");
Check(SpokenText.Apply(grocery,false,false,false)==grocery &&
    SpokenText.Apply("Buy 1 milk, 2 eggs.",true,false,false)=="Buy 1 milk, 2 eggs.","ordinary quantities and disabled lists");
Check(SpokenText.Apply("Make a list, one milk, two eggs, three bread, end list.",true,false,false)=="1. milk\r\n2. eggs\r\n3. bread","spoken numeric list");
Check(SpokenText.Apply("Create a list: 2 apples, 4 bananas.",true,false,false)=="• 2 apples, 4 bananas.","keep grocery quantities");
Check(SpokenText.Apply("Create a list: first milk, second eggs.",true,false,false)=="1. milk\r\n2. eggs.","explicit ordinal list");
Check(SpokenText.Apply("Create a list of possible dates.",true,false,false)=="Create a list of possible dates.","preserve literal instruction");
var sampleTurn="# Meeting\n\n## Transcript\n\n[00:00:00] PC · Speaker 1: Aye ush called Aye ush.\n";
var selectedTurn=Notes.Review(sampleTurn).Single();
TranscriptEditChecks.Run();
Check(Notes.CorrectTurn(sampleTurn,selectedTurn,15,"Aye ush","Ayush").EndsWith("Aye ush called Ayush.\n"),"reader changes exact highlighted occurrence");
bool staleRejected=false;
try { Notes.CorrectTurn(sampleTurn.Replace("called","emailed"),selectedTurn,15,"Aye ush","Ayush"); } catch(IOException) { staleRejected=true; }
Check(staleRejected,"reader rejects stale correction");
Check(!MainWindow.AtCutoff(0,TimeSpan.FromDays(3)) && !MainWindow.AtCutoff(30,TimeSpan.FromSeconds(1799))
    && MainWindow.AtCutoff(30,TimeSpan.FromMinutes(30)) && MainWindow.AtCutoff(60,TimeSpan.FromMinutes(61)),"auto-cutoff disabled, exact and delayed ticks");
Check(Notes.Repeats("Incremental upgrades offer better value than buying a high-end system.",
    "Incremental upgrades provide better value than buying a top-tier system immediately.") &&
    !Notes.Repeats("Ship the final order on May 5","Ship the final order on May 6") &&
    !Notes.Repeats("The team supports local offline mode.","The team doesn't support local offline mode."),"duplicate claims, distinct dates, and n't contradictions");
Check(Notes.Supported("The team won't ship on Friday.","We won't ship on Friday because testing continues."),"retain accurate negative claims");
foreach(var badPath in new[]{"//server/share","/\\server/share","\\\\server\\share"})
{
    bool blockedPath=false;
    try { LocalSummary.CheckPath(badPath); } catch(IOException) { blockedPath=true; }
    Check(blockedPath,"reject UNC path variant "+badPath);
}
var boundedAd=Notes.FilterAds([new("","","The previous item."),new("","","Click the link to our sponsor."),new("","","Buy the sample."),new("","","Go to sample.com"),new("","","We are back.")]);
Check(boundedAd.Count==2 && boundedAd[^1].Speech=="We are back.","bounded sponsor removal");
Check(Notes.EvidenceFor("Premium subscription is recommended for safety and to support creators, while adblock piracy remains a contentious choice.",
    "I pay for Premium. It's worth paying for. Adblock piracy is a separate discussion. I recommend it too. For safety on the internet.")==null,"keep unrelated recommendations separate");
var caps=new CaptionHistory();
await PreviewChecks.Run(Check);
for(int sec=0;sec<7200;sec+=3) caps.Add(TimeSpan.FromSeconds(sec),"caption "+sec);
Check(caps.ToString().Split(Environment.NewLine).Length==60 && !caps.ToString().Contains("caption 0"),"three-minute captions after two hours");
var audioRing=new CaptionAudio(new WaveFormat(16000,16,1));
audioRing.Push(new byte[320000],320000);
Check(audioRing.Mix(new float[96000])==96000 && audioRing.Mix(new float[96000])==0,"audio bounded to six seconds and drained");
Check(CaptionHistory.Position(new(0,0,1920,1040),new(0,900,354,72),500,164,1).Left>=354 &&
    CaptionHistory.Position(new(0,0,1920,1040),new(1566,900,354,72),500,164,1).Right<=1566,"CC placement on both sides");
Check(SpokenText.Apply("scratch that, new line",false,false,false)=="scratch that, new line","voice commands opt in");
Check(SpokenText.Apply("start a list, milk, next item, bread, end list.",true,false,false)=="• milk\r\n• bread","bullet list");
Check(SpokenText.Apply("first, apples, second, milk",true,false,false)=="1. apples\r\n2. milk","ordinal list");
Check(SpokenText.Apply("first person, third time",true,false,false)=="first person, third time","avoid non-sequential lists");
Check(SpokenText.Apply("hello comma friend full stop new paragraph ready question mark",false,true,false)=="Hello, friend.\r\n\r\nReady?","spoken punctuation");
Check(SpokenText.Apply("sam at example dot com at 3 p.m.",false,true,false)=="sam@example.com at 3 PM.","email and time");
Check(SpokenText.Apply("Look at example dot com at 3 p.m. today",false,true,false)=="Look at example.com at 3 PM today","avoid prose email rewrite and stray mid-sentence period");
Check(SpokenText.Apply("Are you ready question mark?",false,true,false)=="Are you ready?","avoid duplicate terminal question mark");
Check(SpokenText.Apply("100,000, actually 200,000",false,false,true)=="200,000","comma-grouped number correction");
Check(SpokenText.Apply("hello new line blue delete last word green",false,true,true)=="Hello\r\nGreen","delete last word preserves newline");
Check(SpokenText.Apply("Send it. Wrong phrase. Strike that, bring 2, actually 3 copies",false,false,true)=="Send it. bring 3 copies","spoken edits");
Check(SpokenText.Apply("try blue delete last word green",false,false,true)=="try green","word undo");
Check(MicSignal.Silent(2000,0,false) && !MicSignal.Silent(3000,1800,false) &&
    !MicSignal.Silent(7999,0,true) && MicSignal.Silent(8000,0,true) && !MicSignal.Silent(31000,2000,true),"silent mic thresholds");
Check(BarPlacement.Position(new(0,0,1920,1040),310,72,1,null)==new System.Drawing.Point(805,948) &&
    BarPlacement.Position(new(-1920,0,1920,1080),310,72,1,new("screen",2,-1))==new System.Drawing.Point(-310,0),"bar placement and clamping");
var usage=new UsageDay(new DateOnly(2026,1,1)).Add("We're here today",TimeSpan.FromSeconds(4)).Add(null,TimeSpan.FromSeconds(10));
Check(usage is {Words:3,Dictations:1,Meetings:1,Seconds:4,MeetingSeconds:10},"activity counters");
var spellingRules=new TextRules(new(){{"aye","A"},{"aye ush","Ayush"},{"Ayush","Another"}});
Check(spellingRules.Correct("AYE ush, aye. player")=="Ayush, A. player","longest spelling, whole words, single pass");
Check(TextRules.Suggest(["Call Ayush today", "Invite Ayush and Alex","Ask Alex"],new(){{"alix","Alex"}}).SequenceEqual(["Ayush"]),"only suggest repeated, unlearned names");
Check(TextRules.Suggest(["Call Ayush and Ayush"],new()).Length==0,"no single-dictation suggestions");
const string rawWords="Um, I, I booked Tuesday, I mean Wednesday.";
Check(TextRules.Cleanup(rawWords,0)==rawWords && TextRules.Cleanup(rawWords,1)=="I, I booked Tuesday, I mean Wednesday." &&
    TextRules.Cleanup(rawWords,2)=="I, I booked Wednesday." && TextRules.Cleanup(rawWords,3)=="I booked Wednesday.","shared cleanup levels");
Check(TextRules.Cleanup("No, no. 10 10. Very very.",3)=="No, no. 10 10. Very very.","preserve numbers, emphasis and negation");
const string calendar="I have a meeting on Wednesday, sorry no, Friday, Friday, Friday, Friday at 4 PM.";
foreach(int level in new[]{0,1,2,3})
    Check(TextRules.Cleanup(calendar,level)==(level<2 ? calendar : "I have a meeting on Friday at 4 PM."),
        "calendar correction at level "+level);
Check(Notes.Clean("Tuesday — sorry, no, THURSDAY, Thursday at noon.")=="THURSDAY at noon." &&
    Notes.Clean("Meet in July sorry August August.")=="Meet in August.","calendar correction punctuation");
foreach(string keep in new[]{"Friday, sorry, no tickets left.","Wednesday, Friday, Friday.","Friday, no, June.",
    "Friday, sorry no, 4 PM.","Friday, sorry no,\nMonday.","Sorry, no, no. Very, very busy."})
    Check(Notes.Clean(keep)==keep,"preserve unrelated words and boundaries "+keep);
var initial=new MainWindow.UserSettings {Folder="secret",ManagedId="owner",CleanupLevel=2,AutoCutoffMinutes=45,SmartEdit=true,Spellings=new(){{"aye ush","Ayush"}},ActivityDays=[usage]};
Check(initial.IdleMinutes==5 && !initial.FollowCursor && !initial.CompactIndicator,"new profiles release speech memory after five minutes");
initial.IdleMinutes=5;
initial.FollowCursor=initial.CompactIndicator=true;
var backup=MainWindow.Portable.From(initial).Export();
var restored=new MainWindow.UserSettings {Folder="existing"};
MainWindow.Portable.Read(backup).Apply(restored);
Check(restored.IdleMinutes==5 && restored.CompactIndicator && restored.FollowCursor,"restore idle and indicator preferences");
var nanoBackup=MainWindow.Portable.From(new MainWindow.UserSettings{CohereAsr=true,CohereLanguage="fr"}).Export();
var nanoSettings=new MainWindow.UserSettings{QwenAsr=true,Parakeet=true};
MainWindow.Portable.Read(nanoBackup).Apply(nanoSettings);
Check(nanoSettings.CohereAsr && !nanoSettings.QwenAsr && !nanoSettings.Parakeet && nanoSettings.CohereLanguage=="fr",
    "restore a separate Cohere meeting engine with its own language");
var oldMeeting=System.Text.Json.Nodes.JsonNode.Parse(backup)!.AsObject();
oldMeeting.Remove("MeetingSpeech");
oldMeeting.Remove("CohereAsr");
oldMeeting.Remove("CohereLanguage");
oldMeeting["Parakeet"]=true;
MainWindow.Portable.Read(oldMeeting.ToJsonString()).Apply(nanoSettings);
Check(nanoSettings.Parakeet && !nanoSettings.CohereAsr && nanoSettings.CohereLanguage=="fr",
    "older meeting preferences replace Nano and preserve its language for later");
oldMeeting["CohereLanguage"]="auto";
try { MainWindow.Portable.Read(oldMeeting.ToJsonString()); throw new Exception("Accepted invalid Cohere language"); }
catch(InvalidDataException) { Check(true,"reject unsupported automatic language selection for Cohere"); }
restored.MigrateIndicatorOptions();
Check(restored.OverlayPosition=="Cursor" && restored.OverlayStyle=="Frosted" && restored.IndicatorTheme=="TheOG" &&
    !restored.CompactIndicator && !restored.FollowCursor,"migrate legacy settings once into independent indicator controls");
var monitorArea=new System.Drawing.Rectangle(-1920,0,1920,1040);
foreach(var pointer in new[]{new System.Drawing.Point(-1,1039),new System.Drawing.Point(-1920,0)})
{
    var placement=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,monitorArea,184,68,1,pointer);
    var bounds=new System.Drawing.Rectangle(placement,new System.Drawing.Size(184,68));
    Check(monitorArea.Contains(bounds) && !bounds.Contains(pointer),"pointer overlay stays visible and clears cursor");
}
Check(!backup.Contains("secret") && !backup.Contains("owner") && !backup.Contains("ActivityDays") &&
    restored.SmartEdit && restored.AutoCutoffMinutes==45 && restored.CleanupLevel==2 && restored.Spellings["aye ush"]=="Ayush" && restored.Folder=="existing","portable preferences");
foreach(string bad in new[]{backup.Replace("\"Version\": 1","\"Version\": 9"),backup.Replace("\"Cleanup\": 2","\"Cleanup\": 4"),
    backup.Replace("aye ush","x\\ny"),"{\"ModelFolder\":\"oops\","+backup[1..]})
{
    bool rejected=false;
    try { MainWindow.Portable.Read(bad); } catch(Exception e) when(e is InvalidDataException or System.Text.Json.JsonException) { rejected=true; }
    Check(rejected,"reject malformed settings");
}
Check(LocalSummary.Offered(null).Count()==10 && LocalSummary.Downloads.Any(d=>d.Name.Contains("Gemma 4 E2B")),"tested model list");
Check(MainWindow.CaptureSources(0)==(true,true) && MainWindow.CaptureSources(1)==(true,true)
    && MainWindow.CaptureSources(2)==(false,true) && Enumerable.Range(3,3).All(x=>MainWindow.CaptureSources(x)==(true,false))
    && MainWindow.CaptureSources(6)==(true,true),"automatic audio routing for all note styles");
var sandbox=Path.GetFullPath(Path.Combine(".local-build",Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(sandbox);
try
{
    await WaveThree.Checks(sandbox,Check);
    await WaveFour.Checks(sandbox,Check);
    var savedNote=Path.Combine(sandbox,"Whisper Meeting 2026-12-12 17-12-12 "+Guid.NewGuid().ToString("N")+".md");
    NoteSharingChecks.Run(savedNote,Check);
    File.WriteAllText(savedNote,"test");
    var selectedNote=new MainWindow.Entry(savedNote,"Meeting",true);
    Check(MainWindow.CanRemove(sandbox,selectedNote) && !MainWindow.CanRemove(Path.Combine(sandbox,"other"),selectedNote),"only listed notes in the active folder are eligible");
    var unrelated=Path.Combine(sandbox,"Whisper Meeting personal.md");
    File.WriteAllText(unrelated,"unrelated");
    Check(!MainWindow.CanRemove(sandbox,selectedNote with {Path=unrelated}),"unrelated Markdown protected");
    foreach(var old in LocalSummary.Downloads.Where(m=>m.Name.Contains("Granite") || m.Name.Contains("LFM3")))
        Check(!LocalSummary.Offered(null).Contains(old) && LocalSummary.Offered(old).Contains(old) &&
            Notes.Known(old.Name)==old,"preserve installed legacy model "+old.Name);
    Check(LocalSummary.Recommended(12,8_000_000_000).Name.EndsWith("9B") &&
        LocalSummary.Recommended(8,4_000_000_000).Name.EndsWith("Instruct 2507") &&
        LocalSummary.Offered(null).Contains(LocalSummary.Recommended(3)), "current download recommendations");
    string tag=LocalSummary.Downloads[0].Name;
    Check(LocalSummary.Recommended(6).Name.EndsWith("Qwen 3.5 2B") && LocalSummary.Recommended(10).Name.EndsWith("Gemma 4 E2B") &&
        LocalSummary.Downloads.Any(m=>m.Name.EndsWith("9B")) && !LocalSummary.Recommended(3).Fits(3) &&
        LocalSummary.Downloads.All(m=>Notes.Known(m.Name)==m && !LocalSummary.IsLlama("qwen3.5:4b")),"llama.cpp tiers and allowlist");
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
    var sourceRoot=MainWindow.SummaryFolder(from);
    var testId=Guid.NewGuid().ToString("N");
    Directory.CreateDirectory(Path.Combine(sourceRoot,testId));
    File.WriteAllText(Path.Combine(sourceRoot,testId,"summary.gguf"),"test");
    LocalSummary.Record(sourceRoot,testId,tag);
    try { await MainWindow.Relocate(from,to,[],()=>false,default,sourceRoot,testId,tag); throw new Exception("Ignored failed settings save"); }
    catch(IOException) { Check(LocalSummary.Owned(sourceRoot,testId,tag,true) && !Directory.Exists(Path.Combine(MainWindow.SummaryFolder(to),testId)),"summary move rolls back on save failure"); }
    Check(await LocalSummary.RemoveAsync(sourceRoot,testId,tag),"rolled back model can still be removed");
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
    // Verify SHA-256 binary integrity in whisper-owned.json catches same-length/same-mtime tampering
    var binId=Guid.NewGuid().ToString("N");
    var binStore=Path.Combine(sandbox,binId);
    Directory.CreateDirectory(binStore);
    var dllPath=Path.Combine(binStore,"test.dll");
    File.WriteAllText(dllPath,"AAAA");
    var mtime=File.GetLastWriteTimeUtc(dllPath);
    LocalSummary.Record(sandbox,binId,tag);
    Check(LocalSummary.Owned(sandbox,binId,tag,true),"recorded binary hash verifies cleanly");
    File.WriteAllText(dllPath,"BBBB");
    File.SetLastWriteTimeUtc(dllPath,mtime);
    Check(!LocalSummary.Owned(sandbox,binId,tag,true),"same-size same-mtime binary tampering rejected");
    File.WriteAllText(dllPath,"AAAA");
    File.SetLastWriteTimeUtc(dllPath,mtime);
    Check(LocalSummary.Remove(sandbox,binId,tag),"restored binary cleans up");
    Check(File.Exists(Path.Combine(personal,"model")),"100 private cleanup cycles preserve neighboring library and changed stores");
}
finally {Directory.Delete(sandbox,true);}

List<SpeakerAnalysis.Turn> ranges=[new(0,2,"Speaker 1"),new(1.6,3,"Speaker 2"),new(3,5,"Speaker 1")];
Check(SpeakerAnalysis.MatchWord(ranges,1,1.65)=="Speaker 1" && SpeakerAnalysis.MatchWord(ranges,1.6,2)=="overlap",
    "resolve edge overlap only with a clear central voice");
DiarizationUpgrade.Checks(Check);
MeetingBookmarks.Checks(Check);
RecorderSizeChecks.Run(Check);
SnippetChecks.Run(Check);
SummarySpeechChecks.Run(Check);
ExportChecks.Run(Check);
PcGuideChecks.Checks(Check);
SpeechProbeChecks.Run(Check);
ResamplerChecks.Run(Check);
AudioFileChecks.Run(Check);
ScreenPrivacyChecks.Run(Check);
SpeechStartupChecks.Run(Check);
SleepChecks.Run(Check);
DefaultsChecks.Run(Check);
StandbyChecks.Run(Check);
CohereChecks.Run(Check);
TinyChecks.Run(Check);
ModelStorageChecks.Run(Check);
FollowUpChecks.Run(Check);
WorkflowChecks.Run(Check);
await ReliabilityChecks.Run(Check);
Check(SpeakerAnalysis.Match(ranges,0,1)=="Speaker 1" && SpeakerAnalysis.Match(ranges,1.6,1.9)=="overlap","speaker and simultaneous voices");
Check(SpeakerAnalysis.Match(ranges,2.6,3.2)=="unknown" && SpeakerAnalysis.Match(ranges,7,8)=="unknown","ambiguous and unsupported times stay unknown");
List<SpeakerAnalysis.Turn> pauseRanges=[new(0,1,"Speaker 1"),new(0.1,1.1,"Speaker 2"),new(2.05,2.5,"Speaker 3")];
Check(SpeakerAnalysis.InPause(pauseRanges,2.0,0,3)=="Speaker 3","InPause picks closer turn instead of aborting on earlier distant pair");
// Verify 6-channel surround downmix preserves Center channel (channel 2)
var surroundFmt=WaveFormat.CreateIeeeFloatWaveFormat(16000,6);
var surroundBytes=new byte[6*4*160];
for(int f=0;f<160;f++) BitConverter.TryWriteBytes(surroundBytes.AsSpan((f*6+2)*4,4),0.6f);
using(var rawSurround=new RawSourceWaveStream(surroundBytes,0,surroundBytes.Length,surroundFmt))
{
    var monoOut=new float[160];
    int got=Meeting.Mono(rawSurround.ToSampleProvider(),surroundFmt).Read(monoOut,0,monoOut.Length);
    Check(got==160 && monoOut.Average()>0.09f,"downmix preserves surround center channel");
}
var reviewNote="# Meeting\r\n## Transcript\r\n[00:00:00] PC · Speaker 1: Hello.\r\n[00:00:02] Mic · Speaker 1: Hi.\r\n[00:00:03] PC · Speaker 1: Me again.\r\n";
var firstTurn=Notes.Review(reviewNote).First();
var updatedNote=Notes.Relabel(reviewNote,firstTurn,"Lee",true);
Check(updatedNote==reviewNote.Replace("PC · Speaker 1","PC · Lee"),"rename only on the chosen source, preserve CRLF");
Check(Notes.Relabel(reviewNote,firstTurn,"Speaker 2",false).Contains("PC · Speaker 1: Me again."),"single-turn reassignment");
Check(Notes.Passages(updatedNote.Split("## Transcript")[1])[0].Speech=="Hello.","manual names excluded from summary input");
try { Notes.Relabel(reviewNote,firstTurn,"Bad\nlabel",false); throw new Exception(); }
catch(ArgumentException) { Check(true,"prevent label injection"); }
await ClipboardPrivacyChecks.Run(Check);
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
Check(string.Join("\n",Notes.Passages(echo).Select(x=>x.Speech)) == "Here is a short example.\nHere is a different example.\nHere is a short example.",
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
Check(compact.Contains("[00:00:00] Mic") && !compact.Contains("[00:00:00] PC") && !compact.Contains("[00:00:03] PC") && compact.Contains("What about the warranty?") && compact.Contains("not approve") && compact.Contains("[00:01:10] Mic"),"new notes drop split playback echo and keep novel, negated and later mic comments");
var headphoneReply="[00:00:00] PC · Speaker 1: Yes, that sounds good.\n[00:00:02] Mic · Speaker 1: Yes, that sounds good.\n";
Check(Notes.WithoutEcho(headphoneReply).Any(t=>t.Source=="Mic"),"preserve short headphone agreement without acoustic dominance");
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
Check(Notes.EvidenceFor("The pilot is limited to avoid production failures.",
    "The pilot is limited to twelve participants. Production failures came up later.")==null,
    "related words do not establish motive");
Check(Notes.EvidenceFor("Teams buy computers like those from repair shops.",
    "Teams buy computers. They compare it to visiting repair shops.")==null,
    "avoid turning comparisons into suppliers");
Check(Notes.EvidenceFor("Tablets are a subset of computers.",
    "Tablets and computers have different purposes.")==null,"avoid invented classification");
Check(Notes.EvidenceFor("The pilot is limited to avoid production failures.",
    "The pilot is limited to avoid production failures in the autumn.")!=null,"retain explicit reason");
Check(Notes.EvidenceFor("The project budget was 900 dollars.","The project budget was 90 dollars.")==null,"evidence verifier blocks invented amounts");
Check(Notes.EvidenceFor("The team agreed to ship on Tuesday.","The team discussed plans to ship on Tuesday.")==null,"evidence verifier blocks invented agreement");
Check(Notes.EvidenceFor("The team reviewed the project schedule.","The team reviewed the project schedule yesterday.")!=null,"evidence verifier accepts supported claim");
Check(Notes.Resolve(Notes.Template.Automatic,"Listen to this podcast.")==Notes.Template.Podcast,"automatic template");
Check(Notes.FilterAds(Notes.Passages("Opening.\nThis episode is brought\nto you by Example.\nVisit example.com today.\nNext topic.")).Count==2,"bounded sponsor exclusion");
Check(Notes.FilterAds(Notes.Passages("This episode is sponsored by Example.\nNext topic.")).Count==2,"keep content after ambiguous ad start");
var note = "# Meeting\nMy notes: budget approved.\n"+Notes.Divider+"[00:00:01] Mic: Hello.";
var draft = Notes.WithDraft(note,"First draft");
var revised = Notes.WithDraft(draft,"New draft");
Check(revised.Contains("budget approved") && revised.EndsWith(note[note.IndexOf(Notes.Divider)..])
    && !revised.Contains("First draft") && revised.Contains("New draft"),"regenerate without losing notes or duplicating unchanged draft");
Check(Notes.WithDraft(draft.Replace("First draft","My corrections"),"Revision").Contains("My corrections"),
    "edited summary survives regeneration");
var pilotTasks=Notes.FollowUps(Notes.Passages("I will send the test plan on Wednesday.\nCorrection, I will send the test plan on Thursday.\nCould Sam prepare a budget estimate? No one has taken that task yet.\nPriya will review the sync logs by Friday."),Notes.Template.Meeting);
Check(pilotTasks.Contains("Thursday") && pilotTasks.Contains("Friday") && !pilotTasks.Contains("Sam") &&
    !pilotTasks.Contains("Wednesday"),"retain corrected deadlines and omit unassigned suggestions");
var many = Enumerable.Range(1,4000).Select(id=>new Notes.Passage("","",$"Original line {id}.")).ToList();
var sequence=Notes.Sections(many);
Check(sequence.Count>1 && sequence[^1].Speech.EndsWith("Original line 4000."),"keep late topics");
var folder = Path.GetFullPath(".local-build/checks");
Directory.CreateDirectory(folder);
var file = Path.Combine(folder,"test.md");
var longBody=Notes.Divider+string.Join("\n",Enumerable.Range(0,100).Select(i=>
    $"[00:{i/60:00}:{i%60:00}] File · Speaker 1: The team evaluated ticket {i} for an upcoming demonstration and compared different schedules."));
var probe=new TruncatedReply();
using(var client=new HttpClient(probe){BaseAddress=new Uri("http://localhost/")})
{
    Notes.PrivateClient.Value=client;
    try
    {
        await File.WriteAllTextAsync(file,"# Draft"+longBody);
        await Notes.Summarize(file,LocalSummary.Downloads[0].Name,default,Notes.Template.Meeting);
        var examined=await File.ReadAllTextAsync(file);
        Check(probe.Calls>2 && probe.Calls<30 && probe.EndSeen && examined.EndsWith(longBody,StringComparison.Ordinal)
            && examined.Contains("## Source excerpts"),"bounded retry and transcript preservation after truncated replies");
    }
    finally { Notes.PrivateClient.Value=null; }
}
await SummaryChecks.Run(folder,Check);
var recent = new MainWindow.Dictation(new DateTime(2026,12,11,10,23,45),"Sample dictation",Guid.NewGuid());
var savedPath = Path.Combine(folder,recent.FileName);
try
{
    Check(MainWindow.LibraryEntries(folder,[recent],"Sample",true,default).Any(e=>e.Session==recent && e.Kind=="Quick dictation")
        && !MainWindow.LibraryEntries(folder,[recent],"Sample",false,default).Any(e=>e.Session==recent),
        "search session dictations without showing them in meetings");
    await recent.WriteAsync(folder,default);
    Check(MainWindow.LibraryEntries(folder,[recent with {Saved=true}],"Sample",true,default)
        .Single(e=>e.Path==savedPath).Session==null,"saved dictation appears once in History");
    Check(MainWindow.LibraryEntries(folder,[],"Sample",true,default).Any(e=>e.Path==savedPath),
        "saved dictation is searchable after the session ends");
    Check(recent.FileName.StartsWith("Whisper Dictation 2026-12-11 10-23-45 ") &&
        await File.ReadAllTextAsync(savedPath) == recent.Transcript, "save recent text with its original timestamp");
    try { await (recent with { Transcript = "Changed" }).WriteAsync(folder,default); }
    catch (IOException) { }
    Check(await File.ReadAllTextAsync(savedPath) == recent.Transcript &&
        !Directory.EnumerateFiles(folder,recent.FileName+".*.tmp").Any(),"duplicate save cannot overwrite a note or leave temporary files");
    await File.WriteAllTextAsync(file,"# Mixed\n## Transcript\r\n[00:00:01] Mic: We decided to use the smaller model on laptops for faster startup.\r\n");
    await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
    Check((await File.ReadAllTextAsync(file)).Contains("## Source excerpts"),"mixed line endings summarize without crashing");
}
finally { if(File.Exists(savedPath)) File.Delete(savedPath); }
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
broken.Dispose();
Check(broken.CloseError is IOException { InnerException: InvalidOperationException },"device disposal error recorded without throwing");
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"both tracks deleted after device disposal error");
var silenceAudio = new float[16000 * 3];
for (int i = 16000; i < 16000 * 2; i++) silenceAudio[i] = 0.25f;
var (trimmedAudio, trimOffset) = Meeting.TrimSilence(silenceAudio, silenceAudio.Length);
Check(trimOffset == 16000 - 3200 && trimmedAudio.Length == 16000 + 6400, "trim silence keeps safety padding and leading offset");
Check(Meeting.TrimSilence(new float[8000], 8000).Samples.Length == 0, "all silence trims to empty array");
var splitAudio = new float[16000 * 30];
Array.Fill(splitAudio, 0.25f);
Array.Clear(splitAudio, 16000 * 24, 16000 * 2);
int quietSplit = Meeting.FindQuietSplit(splitAudio, splitAudio.Length);
Check(quietSplit >= 16000 * 24 && quietSplit <= 16000 * 26, "quiet split selects silent window before chunk cap");
var cacheNote = new MainWindow.Dictation(new DateTime(2026,12,12,9,0,0),"Initial alpha keyword note",Guid.NewGuid());
var cachePath = Path.Combine(folder,cacheNote.FileName);
try
{
    await cacheNote.WriteAsync(folder,default);
    Check(MainWindow.LibraryEntries(folder,[],"alpha",true,default).Any(e=>e.Path==cachePath),"search cache indexes initial note");
    await File.WriteAllTextAsync(cachePath,"Updated beta longer keyword note");
    Check(!MainWindow.LibraryEntries(folder,[],"alpha",true,default).Any(e=>e.Path==cachePath)
        && MainWindow.LibraryEntries(folder,[],"beta",true,default).Any(e=>e.Path==cachePath),"search cache invalidates modified note");
    File.Delete(cachePath);
    Check(!MainWindow.LibraryEntries(folder,[],"beta",true,default).Any(e=>e.Path==cachePath),"search cache evicts deleted note");
}
finally { if(File.Exists(cachePath)) File.Delete(cachePath); }
const string stubTranscript = "# Meeting\n## Transcript\n" +
    "[00:00:01] Mic: The engineering team measured major storage savings after trimming redundant runtime packages.\n" +
    "[00:00:15] PC: Flash attention lowered inference latency across local graphics cards during long summaries.\n" +
    "[00:00:30] Mic: Incremental search caching eliminated repeated disk reads across notes directories.\n";
const string sentence1Reply = "Storage savings improved once engineering trimmed redundant runtime packages. || measured major storage savings after trimming redundant";
const string point1Reply = "Flash attention cuts summary latency across graphics cards. || lowered inference latency across local graphics cards";
const string point2Reply = "Incremental search caching avoids repeated disk reads. || search caching eliminated repeated disk reads";
var singlePass = new StubSummaryHandler((_,_) => new()
{
    ["sentence1"] = sentence1Reply,
    ["point1"] = point1Reply,
    ["point2"] = point2Reply,
    ["point3"] = ""
});
using(var client = new HttpClient(singlePass){BaseAddress=new Uri("http://localhost/")})
{
    Notes.PrivateClient.Value = client;
    try
    {
        await File.WriteAllTextAsync(file,stubTranscript);
        await Notes.Summarize(file,LocalSummary.Downloads[0].Name,default,Notes.Template.Meeting);
        var summarized = await File.ReadAllTextAsync(file);
        Check(singlePass.Calls==1 && summarized.Contains("Storage savings improved") && summarized.Contains("Flash attention cuts"),
            "single-pass grounded synthesis avoids second LLM pass when verified");
    }
    finally { Notes.PrivateClient.Value=null; }
}
var selectiveRepair = new StubSummaryHandler((call,keys) => call==1
    ? new()
    {
        ["sentence1"] = "Unsupported invented claim without grounding.",
        ["point1"] = point1Reply,
        ["point2"] = point2Reply,
        ["point3"] = ""
    }
    : keys.ToDictionary(k=>k,k=>k=="sentence1" ? sentence1Reply : ""));
using(var client = new HttpClient(selectiveRepair){BaseAddress=new Uri("http://localhost/")})
{
    Notes.PrivateClient.Value = client;
    try
    {
        await File.WriteAllTextAsync(file,stubTranscript);
        await Notes.Summarize(file,LocalSummary.Downloads[0].Name,default,Notes.Template.Meeting);
        var repaired = await File.ReadAllTextAsync(file);
        Check(selectiveRepair.Calls==2 && selectiveRepair.Schemas[1].Contains("sentence1")
            && !selectiveRepair.Schemas[1].Contains("point1") && !selectiveRepair.Schemas[1].Contains("point2")
            && repaired.Contains("Storage savings improved") && repaired.Contains("Flash attention cuts")
            && !repaired.Contains("## Source excerpts"),
            "selective repair retries only unverified summary keys");
    }
    finally { Notes.PrivateClient.Value=null; }
}
Check(MainWindow.ParseOverlayStyle(null)==OverlayStyle.Studio && MainWindow.ParseOverlayStyle("Bad")==OverlayStyle.Studio
    && MainWindow.ParseOverlayStyle("Frosted")==OverlayStyle.Frosted && MainWindow.ParseOverlayStyle("Studio")==OverlayStyle.Studio
    && MainWindow.ParseOverlayStyle("Halo")==OverlayStyle.Halo
    && MainWindow.ParseOverlayStyle("Island")==OverlayStyle.Island && MainWindow.ParseOverlayStyle("Classic")==OverlayStyle.Classic
    && MainWindow.ParseOverlayStyle("Helix")==OverlayStyle.Helix && MainWindow.ParseOverlayStyle("Stream")==OverlayStyle.Stream,
    "overlay style parsing and safe default");
Check(MainWindow.ParseOverlayPosition(null)==OverlayPosition.Caret && MainWindow.ParseOverlayPosition("Bad")==OverlayPosition.Caret
    && MainWindow.ParseOverlayPosition("Cursor")==OverlayPosition.Cursor && MainWindow.ParseOverlayPosition("BottomCenter")==OverlayPosition.BottomCenter,
    "overlay position parsing and safe default");
var mainScreen=new System.Drawing.Rectangle(0,0,1920,1040);
var leftScreen=new System.Drawing.Rectangle(-1920,0,1920,1040);
var bc=RecordingOverlay.ComputeAnchor(OverlayPosition.BottomCenter,mainScreen,158,40,1.0,new(400,300));
Check(bc.X==(1920-158)/2 && bc.Y>950,"overlay BottomCenter anchors to bottom center of work area");
var cur=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,mainScreen,174,46,1.0,new(500,300));
Check(cur.X==500-87 && cur.Y==322,"overlay Cursor centers below mouse pointer");
var curFlip=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,mainScreen,174,46,1.0,new(500,1025));
Check(curFlip.Y==1025-46-16,"overlay Cursor flips above pointer near bottom edge");
var curLeft=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,leftScreen,174,46,1.0,new(-1910,200));
Check(curLeft.X==-1920 && curLeft.Y==222,"overlay Cursor clamps safely on negative multi-monitor coordinates");
var car=RecordingOverlay.ComputeAnchor(OverlayPosition.Caret,mainScreen,92,34,1.0,new(600,400));
Check(car.X==600-46 && car.Y==414,"overlay Caret anchors cleanly beneath active text caret");
var prefBase=new MainWindow.UserSettings{OverlayStyle="Stream",OverlayPosition="Cursor",IndicatorTheme="TheOG",ProcessingTheme="Psychedelic"};
var prefJson=MainWindow.Portable.From(prefBase).Export();
var prefRead=MainWindow.Portable.Read(prefJson);
Check(prefRead.OverlayStyle=="Stream" && prefRead.OverlayPosition=="Cursor" && prefRead.IndicatorTheme=="TheOG" && prefRead.ProcessingTheme=="Psychedelic","portable preferences roundtrip overlay style, position, indicator theme, and processing theme");
var sizeJson=MainWindow.Portable.From(new MainWindow.UserSettings{BarSize=150}).Export();
var sized=new MainWindow.UserSettings();
MainWindow.Portable.Read(sizeJson).Apply(sized);
var noSize=System.Text.Json.Nodes.JsonNode.Parse(sizeJson)!.AsObject();
noSize.Remove("BarSize");
MainWindow.Portable.Read(noSize.ToJsonString()).Apply(sized);
Check(sized.BarSize==150 && new MainWindow.UserSettings().BarSize==100,"bar size is restored, and older backups without one keep it");
foreach(var badSize in new[]{0,85,500})
{
    noSize["BarSize"]=badSize;
    try { MainWindow.Portable.Read(noSize.ToJsonString()); throw new Exception($"Accepted bar size {badSize}"); }
    catch(InvalidDataException) { }
}
Check(MainWindow.ParseBarSize(0)==80 && MainWindow.ParseBarSize(114)==110 && MainWindow.ParseBarSize(int.MaxValue)==200,"unusable bar sizes are corrected");
PagePasteChecks.Run(Check);
var helixJson=MainWindow.Portable.From(new MainWindow.UserSettings{OverlayStyle="Helix"}).Export();
Check(MainWindow.Portable.Read(helixJson).OverlayStyle=="Helix","portable preferences roundtrip Helix overlay style");
var matchJson=MainWindow.Portable.From(new MainWindow.UserSettings{IndicatorTheme="Match",ProcessingTheme="Match"}).Export();
var matchRead=MainWindow.Portable.Read(matchJson);
Check(matchRead.IndicatorTheme=="Match" && matchRead.ProcessingTheme=="Match","portable preferences allow Match indicator and processing themes");
var badIndJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
badIndJson["IndicatorTheme"]="InvalidTheme";
try { MainWindow.Portable.Read(badIndJson.ToJsonString()); throw new Exception("Accepted invalid indicator theme"); }
catch(InvalidDataException) { Check(true,"portable preferences reject invalid indicator theme"); }
var badProcJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
badProcJson["ProcessingTheme"]="InvalidTheme";
try { MainWindow.Portable.Read(badProcJson.ToJsonString()); throw new Exception("Accepted invalid processing theme"); }
catch(InvalidDataException) { Check(true,"portable preferences reject invalid processing theme"); }
var legacyPrefJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
legacyPrefJson.Remove("OverlayStyle");
legacyPrefJson.Remove("OverlayPosition");
legacyPrefJson.Remove("ProcessingTheme");
var legacyRead=MainWindow.Portable.Read(legacyPrefJson.ToJsonString());
Check(legacyRead.OverlayStyle==null && legacyRead.OverlayPosition==null && legacyRead.ProcessingTheme==null,"portable preferences accept legacy backups missing overlay fields");
var appliedLegacy=new MainWindow.UserSettings{ProcessingTheme="Cyberpunk"};
legacyRead.Apply(appliedLegacy);
Check(appliedLegacy.ProcessingTheme=="Cyberpunk","legacy backup preserves existing ProcessingTheme");
var appliedProc=new MainWindow.UserSettings();
prefRead.Apply(appliedProc);
Check(appliedProc.ProcessingTheme=="Psychedelic","portable preferences apply ProcessingTheme");
var badPrefJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
badPrefJson["OverlayStyle"]="NonExistent";
try { MainWindow.Portable.Read(badPrefJson.ToJsonString()); throw new Exception("Accepted invalid overlay style"); }
catch(InvalidDataException) { Check(true,"portable preferences reject invalid overlay style"); }
foreach(var badValue in new[]{"frosted","0"})
{
    var caseJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
    caseJson["OverlayStyle"]=badValue;
    try { MainWindow.Portable.Read(caseJson.ToJsonString()); throw new Exception($"Accepted {badValue}"); }
    catch(InvalidDataException) { Check(true,$"portable preferences reject {badValue} overlay style"); }
}
var nullPrefJson=System.Text.Json.Nodes.JsonNode.Parse(prefJson)!.AsObject();
nullPrefJson["OverlayStyle"]=null;
nullPrefJson["OverlayPosition"]=null;
nullPrefJson["ProcessingTheme"]=null;
var nullPrefRead=MainWindow.Portable.Read(nullPrefJson.ToJsonString());
Check(nullPrefRead.OverlayStyle==null && nullPrefRead.OverlayPosition==null && nullPrefRead.ProcessingTheme==null,"portable preferences treat explicit null overlay fields as keep-current");
var scaledCur=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,mainScreen,(int)Math.Round(174*1.5),(int)Math.Round(46*1.5),1.5,new(500,300));
Check(scaledCur.Y==300+(int)Math.Round(22*1.5),"overlay Cursor scales vertical offset at 150% DPI");
var topClamp=RecordingOverlay.ComputeAnchor(OverlayPosition.Caret,mainScreen,92,34,1.25,new(500,5));
Check(topClamp.Y>=mainScreen.Top && topClamp.Y<=5+(int)Math.Round(14*1.25),"overlay Caret clamps cleanly near top edge");
var nullFallback=RecordingOverlay.ComputeAnchor(OverlayPosition.Cursor,mainScreen,158,40,1.0,null);
Check(nullFallback==bc,"overlay null target falls back to BottomCenter");
// Batch 1 checks: AppLog redaction, DirectType unicode inputs, settings recovery, DirectType backup, Job Object.
var profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
var logEntry=AppLog.FormatEntry(new DateTimeOffset(2026,12,19,8,0,0,TimeSpan.Zero),"Test",new IOException($"Failed at {profile}\\secret.txt"),"Note");
Check(!logEntry.Contains(profile,StringComparison.OrdinalIgnoreCase) && logEntry.Contains("%USERPROFILE%\\secret.txt") && logEntry.Contains("[Test]"),"AppLog redacts user profile path");
var unicodeInputs=PasteTarget.BuildUnicodeInputs("HiA");
Check(unicodeInputs.Length==6
    && unicodeInputs[0].Data.Keyboard.ScanCode=='H' && unicodeInputs[0].Data.Keyboard.Flags==0x0004
    && unicodeInputs[1].Data.Keyboard.Flags==0x0006
    && unicodeInputs[4].Data.Keyboard.ScanCode=='A'
    && PasteTarget.BuildUnicodeInputs("Hi\r\n\tA").Length==0,"direct typing only emits Unicode, never Enter or Tab");
var dtJson=MainWindow.Portable.From(new MainWindow.UserSettings{DirectType=true}).Export();
Check(MainWindow.Portable.Read(dtJson).DirectType==true,"portable preferences roundtrip DirectType");
var dtLegacy=System.Text.Json.Nodes.JsonNode.Parse(dtJson)!.AsObject();
dtLegacy.Remove("DirectType");
var dtKeep=new MainWindow.UserSettings{DirectType=true};
MainWindow.Portable.Read(dtLegacy.ToJsonString()).Apply(dtKeep);
Check(dtKeep.DirectType,"legacy backup missing DirectType preserves existing setting");
var settingsDir=Path.Combine(Path.GetTempPath(),"ww-settings-test-"+Guid.NewGuid().ToString("N"));
try
{
    var seed=new MainWindow.UserSettings{CleanupLevel=3,DirectType=true,Spellings=new(){{"aye ush","Ayush"}}};
    Check(MainWindow.WriteSettingsBytes(settingsDir,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(seed)),"WriteSettingsBytes succeeds");
    Check(File.Exists(Path.Combine(settingsDir,"settings.lastgood.json")),"WriteSettingsBytes maintains settings.lastgood.json");
    Check(MainWindow.IsSettingsPath(settingsDir,Path.Combine(settingsDir,"Settings.LastGood.JSON")) &&
        MainWindow.IsSettingsPath(settingsDir,Path.Combine(settingsDir,"settings.json")) &&
        !MainWindow.IsSettingsPath(settingsDir,Path.Combine(settingsDir,"export.json")),"prevent overwriting settings or recovery file during export");
    using(var busyBackup=File.Open(Path.Combine(settingsDir,"settings.lastgood.json"),FileMode.Open,FileAccess.Read,FileShare.None))
    {
        Check(MainWindow.WriteSettingsBytes(settingsDir,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new MainWindow.UserSettings{CleanupLevel=2})) &&
            MainWindow.LoadSettingsFrom(settingsDir,out _).CleanupLevel==2,"locked recovery copy cannot undo a committed live settings change");
    }
    File.WriteAllText(Path.Combine(settingsDir,"settings.json"),"{broken json");
    var rec=MainWindow.LoadSettingsFrom(settingsDir,out var recNotice);
    Check(rec.CleanupLevel==3 && rec.DirectType && rec.Spellings.GetValueOrDefault("aye ush")=="Ayush"
        && recNotice!=null && File.Exists(Path.Combine(settingsDir,"settings.json.corrupt.bak")),
        "corrupt settings.json backs up and recovers from settings.lastgood.json with notice");
    File.Delete(Path.Combine(settingsDir,"settings.lastgood.json"));
    var defRec=MainWindow.LoadSettingsFrom(settingsDir,out var defNotice);
    Check(defRec.CleanupLevel==1 && defNotice!=null && defNotice.Contains("corrupt.bak"),
        "corrupt settings.json without lastgood loads defaults with notice");
}
finally
{
    try { if(Directory.Exists(settingsDir)) Directory.Delete(settingsDir,recursive:true); } catch(IOException) { }
}
using(var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe","/c ping -n 20 127.0.0.1 >nul"){UseShellExecute=false,CreateNoWindow=true})!)
{
    var job=LocalSummary.KillOnCloseJob.TryAttach(child);
    try
    {
        Check(job!=null && !child.HasExited,"KillOnCloseJob attaches to child process");
    }
    finally { job?.Dispose(); }
    Check(child.WaitForExit(3000),"KillOnCloseJob terminates child process on handle close");
}
// Batch 2 checks: pinned revisions, resumable HTTP Range download, 16 kHz capture + sidecar recovery, Whisper prompt, diagnostics.
Check(ModelFile.Speech.All(m=>m.DownloadUrl.Contains(ModelFile.WhisperRevision) && !m.DownloadUrl.Contains("/resolve/main/"))
    && !ModelFile.Segmentation.DownloadUrl.Contains("/resolve/main/"),"Whisper and segmentation model URLs are pinned to commit SHAs");
var wPrompt=TextRules.BuildWhisperPrompt(new Dictionary<string,string>{{"aye ush","Ayush"},{"ayush2","Ayush"},{"k","Kubernetes"}});
Check(wPrompt=="Ayush, Kubernetes" && TextRules.BuildWhisperPrompt(new Dictionary<string,string>())==null,"BuildWhisperPrompt deduplicates terms and returns null when empty");
var longDict=Enumerable.Range(0,40).ToDictionary(i=>$"k{i}",i=>$"LongTechnicalName{i:00}");
var longPrompt=TextRules.BuildWhisperPrompt(longDict)!;
Check(longPrompt.Length<=200 && !longPrompt.EndsWith(","),"BuildWhisperPrompt caps length cleanly at item boundary");
var payload=System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("WhisperResume123",200)));
var payloadHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
var dlDir=Path.Combine(Path.GetTempPath(),"ww-resume-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dlDir);
try
{
    var partPath=Path.Combine(dlDir,"model.bin.part");
    int call=0;
    using var stubClient=new HttpClient(new RangeStubHandler((req,_)=>{
        call++;
        if(call==1)
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(payload[..700])};
        if(call==2 && req.Headers.Range?.Ranges.FirstOrDefault()?.From==700)
        {
            var resp=new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent){Content=new ByteArrayContent(payload[700..])};
            resp.Content.Headers.ContentRange=new System.Net.Http.Headers.ContentRangeHeaderValue(700,payload.Length-1,payload.Length);
            return resp;
        }
        return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest);
    }));
    bool dropped=false;
    try { await ModelFile.DownloadResumableAsync(stubClient,"https://example.invalid/m",partPath,payload.Length,payloadHash,"Test",new Progress<string>(),default); }
    catch(IOException) { dropped=true; }
    Check(dropped && File.Exists(partPath) && new FileInfo(partPath).Length==700,"short download keeps .part file for resume");
    await ModelFile.DownloadResumableAsync(stubClient,"https://example.invalid/m",partPath,payload.Length,payloadHash,"Test",new Progress<string>(),default);
    Check(call==2 && File.ReadAllBytes(partPath).SequenceEqual(payload),"HTTP Range 206 resumes .part file and verifies SHA-256");

    // Server returning 200 OK instead of 206 must restart cleanly without appending.
    File.WriteAllBytes(partPath,payload[..300]);
    using var fullClient=new HttpClient(new RangeStubHandler((_,_)=>new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(payload)}));
    await ModelFile.DownloadResumableAsync(fullClient,"https://example.invalid/m",partPath,payload.Length,payloadHash,"Test",new Progress<string>(),default);
    Check(File.ReadAllBytes(partPath).SequenceEqual(payload),"HTTP 200 fallback truncates and replaces .part cleanly");

    // Corrupt completed download deletes .part and throws.
    var badBytes=(byte[])payload.Clone();
    badBytes[^1]^=0xFF;
    File.Delete(partPath);
    using var badClient=new HttpClient(new RangeStubHandler((_,_)=>new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(badBytes)}));
    bool hashFailed=false;
    try { await ModelFile.DownloadResumableAsync(badClient,"https://example.invalid/m",partPath,payload.Length,payloadHash,"Test",new Progress<string>(),default); }
    catch(InvalidDataException) { hashFailed=true; }
    Check(hashFailed && !File.Exists(partPath),"corrupt completed download deletes .part and fails integrity check");

    // 416 Range Not Satisfiable retries cleanly from byte 0.
    File.WriteAllBytes(partPath,payload[..500]);
    int r416=0;
    using var r416Client=new HttpClient(new RangeStubHandler((req,_)=>{
        r416++;
        return r416==1
            ? new HttpResponseMessage(System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
            : new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(payload)};
    }));
    await ModelFile.DownloadResumableAsync(r416Client,"https://example.invalid/m",partPath,payload.Length,payloadHash,"Test",new Progress<string>(),default);
    Check(r416==2 && File.ReadAllBytes(partPath).SequenceEqual(payload),"HTTP 416 resets .part and retries from zero");
}
finally { try { Directory.Delete(dlDir,true); } catch(IOException) { } }
var recDir=Path.Combine(Path.GetTempPath(),"ww-rec-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(recDir);
try
{
    var stereo48=WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
    var oneSec=new byte[48000*2*4];
    for(int f=0;f<48000;f++)
    {
        float s=0.4f*MathF.Sin(2f*MathF.PI*440f*f/48000f);
        Buffer.BlockCopy(BitConverter.GetBytes(s),0,oneSec,f*8,4);
        Buffer.BlockCopy(BitConverter.GetBytes(s),0,oneSec,f*8+4,4);
    }
    using(var m=new Meeting(recDir,null,()=>new Fake(stereo48,oneSec),template:2,voiceMode:1))
    {
        m.PreserveAudio();
        await m.Stop();
    }
    var sessions=Meeting.FindRecoverableSessions(recDir);
    Check(sessions.Length==1 && sessions[0].Template==2 && sessions[0].VoiceMode==1 && sessions[0].Tracks.Length==1 && sessions[0].Tracks[0].Label=="PC",
        "meeting writes sidecar metadata and discovers recoverable session");
    long pcmLen=new FileInfo(sessions[0].Tracks[0].PcmPath).Length;
    Check(Math.Abs(pcmLen-32000)<=8,$"48kHz stereo float32 resamples to 16kHz mono int16 (~12x smaller: {pcmLen} bytes vs {oneSec.Length})");
    using(var recovered=new Meeting(sessions[0]))
    {
        Check(recovered.Elapsed.TotalSeconds is >=0.95 and <=1.05,"recovered meeting reports accurate duration from sidecar");
    }
    Check(Meeting.FindRecoverableSessions(recDir).Length==0,"disposing recovered meeting cleans up both .pcm and .meta.json");
    using(var memo=new Meeting(recDir,new Fake(stereo48,oneSec),null,(int)Notes.Template.Personal,3,memo:true))
    {
        memo.PreserveAudio();
        var comments=new MeetingAnnotations();
        comments.Add(TimeSpan.FromMilliseconds(300),"Private reminder");
        comments.Mark(TimeSpan.FromMilliseconds(900));
        await memo.SaveAnnotations(comments.Snapshot());
        Check(Meeting.FindRecoverableSessions(recDir).Single().Annotations?.Length==2,"submitted notes and bookmarks checkpoint during capture");
        comments.Undo();
        _=memo.SaveAnnotations(comments.Snapshot());
        await memo.Stop();
    }
    var memoSession=Meeting.FindRecoverableSessions(recDir).Single();
    Check(memoSession.Memo && memoSession.Tracks is [{Label:"Mic"}] && memoSession.VoiceMode==3 &&
        memoSession.Template==(int)Notes.Template.Personal,"mic-only voice memo keeps recovery metadata");
    using(var restoredMemo=new Meeting(memoSession))
        Check(restoredMemo.RecoveredNotes.Contains("Private reminder") && !restoredMemo.RecoveredNotes.Contains("Bookmark"),
            "recovery waits for the latest undo, then restores only submitted comments");
    Check(Directory.GetFiles(recDir).Length==0,"recovered voice memo leaves no annotation sidecars");
    Check(!MeetingAnnotations.Recover([new(TimeSpan.Zero,"ok\n## Transcript\n<!-- whisper-draft 123 -->")]).Contains(Notes.Divider),
        "tampered recovery text cannot inject a transcript section");

    using(var m2=new Meeting(recDir,null,()=>new Fake(stereo48,oneSec)))
    {
        m2.PreserveAudio();
        await m2.Stop();
    }
    var s2=Meeting.FindRecoverableSessions(recDir);
    Check(s2.Length==1,"second recoverable session created");
    using(var later=new Meeting(recDir,null,()=>new Fake(stereo48,oneSec)))
    {
        later.PreserveAudio();
        await later.Stop();
    }
    var remaining=Meeting.FindRecoverableSessions(recDir,new HashSet<string>{s2[0].SessionId});
    Check(remaining.Length==1 && remaining[0].SessionId!=s2[0].SessionId,"deferring one recording still offers the next recovery");
    Meeting.DiscardRecovery(remaining.Single());
    Check(Meeting.FindRecoverableSessions(recDir).Single().SessionId==s2[0].SessionId,"deferred recording remains for next launch");
    Meeting.DiscardRecovery(s2[0]);
    Check(Meeting.FindRecoverableSessions(recDir).Length==0,"DiscardRecovery removes both .pcm and .meta.json");
}
finally { try { Directory.Delete(recDir,true); } catch(IOException) { } }
var diagLog=Path.Combine(Path.GetTempPath(),"ww-diag-"+Guid.NewGuid().ToString("N")+".log");
try
{
    File.WriteAllText(diagLog,$"error at {profile}\\file.txt");
    var diag=MainWindow.BuildDiagnosticsReport("0.63.3","ggml-tiny.en.bin","CPU","None","Helix","Caret","Default","Match",true,diagLog);
    Check(diag.Contains("Whisper Windows: 0.63.3") && diag.Contains("DirectType: True")
        && diag.Contains("%USERPROFILE%\\file.txt") && !diag.Contains(profile,StringComparison.OrdinalIgnoreCase),
        "BuildDiagnosticsReport includes metadata and redacted log tail");
}
finally { try { if(File.Exists(diagLog)) File.Delete(diagLog); } catch(IOException) { } }
// Repetition-loop collapse regression checks (v0.64.1).
{
    const string loopSentence = "I think there is a little bit of problem with some sort of transcription.";
    var eightSegs = Enumerable.Repeat(" " + loopSentence, 8).ToArray();
    Check(TextRules.CollapseRepeatedSegments(eightSegs) == loopSentence,
        "CollapseRepeatedSegments collapses 8 repeated Whisper segments to one");
    var eightInline = string.Join(" ", Enumerable.Repeat(loopSentence, 8));
    Check(TextRules.CollapseRepeatedSentences(eightInline) == loopSentence,
        "CollapseRepeatedSentences collapses 8 repeated sentences inside one segment");
    Check(TextRules.CollapseRepeatedSentences("I think we should ship this now. I think we should ship this now. Thanks everyone.")
        == "I think we should ship this now. Thanks everyone.",
        "CollapseRepeatedSentences collapses 2x 6+ word loop while preserving following sentence");
    Check(TextRules.CollapseRepeatedSentences("Wait a minute. Wait a minute. Wait a minute. Done.")
        == "Wait a minute. Done.",
        "CollapseRepeatedSentences collapses 3x 3-word loop while preserving following sentence");
    Check(TextRules.CollapseRepeatedSegments([" " + loopSentence, " " + loopSentence, " Done."])
        == loopSentence + " Done.",
        "CollapseRepeatedSegments keeps trailing non-duplicate segment spacing");
    foreach (var keep in new[]
    {
        "No, no.",
        "Yes. Yes. Yes.",
        "Thank you. Thank you.",
        "I'm sorry. I'm sorry. I'm sorry.",
        "Wait a minute. Wait a minute.",
        "10 10",
        "10. 10. 10.",
        "I think we need milk. I also think we need eggs."
    })
    {
        Check(TextRules.CollapseRepeatedSentences(keep) == keep,
            $"CollapseRepeatedSentences preserves natural speech: {keep}");
    }
    var k14 = TextRules.NormalizeRepeatKey(loopSentence);
    Check(!TextRules.IsRepeatedLoop(k14, 1) && TextRules.IsRepeatedLoop(k14, 2),
        "IsRepeatedLoop allows first occurrence and suppresses 2nd+ 14-word repeat");
    var k2 = TextRules.NormalizeRepeatKey("Thank you.");
    Check(!TextRules.IsRepeatedLoop(k2, 3),
        "IsRepeatedLoop never suppresses 2-word phrases");
}
if(args.Length==0)
{
    try { if(File.Exists(file)) File.Delete(file); if(Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
    catch(IOException) { }
}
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
    using(var imported=new Meeting(full,speakerLimit:2))
    {
        File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
        var turns=imported.AnalyzeSpeakers("local-data/Models/"+ModelFile.FastVoices.Name,new Progress<string>(),default,default,false);
        var loaded=SpeechDevice.Load("local-data/Models/"+ModelFile.Speech[0].Name,SpeechDevice.Discover(),SpeechDevice.Auto.Id,default);
        using var engine=loaded.Model;
        Console.WriteLine(loaded.Active.Name+" "+loaded.Active.Backend);
        using var asr=new WhisperSpeech(engine,"auto",turns.Turns[0]!=null);
        bool failed=await imported.Recognize(asr,".local-build/w3/silero_vad.onnx",turns,file,new Progress<string>(),default,null,0);
        Check(!failed,"speaker model available during import");
    }
    var transcript=File.ReadAllText(file);
    Console.WriteLine(transcript);
    Console.WriteLine(timer.Elapsed);
    Check(Notes.Review(transcript).All(x=>x.Source=="File") && Notes.Review(transcript).Select(x=>x.Label).Where(x=>x.StartsWith("Speaker ")).Distinct().Count()==2,"imported two speakers");
    await Notes.Summarize(file,"",default,Notes.Template.Podcast,true);
    Check(File.ReadAllText(file).Contains("## Source excerpts") && File.ReadAllText(file).EndsWith(transcript[transcript.IndexOf(Notes.Divider)..]),"no inference needed for source excerpts");
    Check(hash.SequenceEqual(AudioDigest(full)),"source audio unchanged");
    return;
}
if (args is ["--podcast",var testWave])
{
    using var sourceAudio=new WaveFileReader(testWave);
    var raw=new byte[sourceAudio.Length];
    sourceAudio.ReadExactly(raw);
    RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
    File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
    using var replay=new Meeting(folder,null,()=>new Fake(sourceAudio.WaveFormat,raw),speakerLimit:2);
    await replay.Stop();
    var timer=System.Diagnostics.Stopwatch.StartNew();
    var turns=replay.AnalyzeSpeakers("local-data/Models/"+ModelFile.Voices.Name,new Progress<string>(),default,default,false);
    using var testFactory=WhisperFactory.FromPath("local-data/Models/"+ModelFile.Speech[0].Name);
    using var asr=new WhisperSpeech(testFactory,"auto",turns.Turns[0]!=null);
    var failed=await replay.Recognize(asr,".local-build/w3/silero_vad.onnx",turns,file,new Progress<string>(),default,null,0);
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
File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
using (var session = new Meeting(folder,new Fake(mic.WaveFormat,delayed),()=>new Fake(pc.WaveFormat,stereo)))
{
    await session.Stop();
    var turns=session.AnalyzeSpeakers(args[1],new Progress<string>(),default,default,false);
    using var factory=WhisperFactory.FromPath(args[0]);
    using var asr=new WhisperSpeech(factory,SpeechLanguage.Resolve(args[0],"auto"),turns.Turns[0]!=null);
    await session.Recognize(asr,".local-build/w3/silero_vad.onnx",turns,file,new Progress<string>(),default,null,0);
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

sealed class RangeStubHandler(Func<HttpRequestMessage,CancellationToken,HttpResponseMessage> handler) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken) =>
        Task.FromResult(handler(request,cancellationToken));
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

sealed class TruncatedReply : HttpMessageHandler
{
    internal int Calls;
    internal bool EndSeen;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        if(request.RequestUri!.AbsolutePath=="/tokenize")
            return SummaryChecks.Tokens(100);
        Calls++;
        EndSeen|=(await request.Content!.ReadAsStringAsync(token)).Contains("ticket 99");
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content=new StringContent("""{"choices":[{"finish_reason":"length"}]}""",System.Text.Encoding.UTF8,"application/json")
        };
    }
}

sealed class StubSummaryHandler(Func<int,string[],Dictionary<string,string>> respond) : HttpMessageHandler
{
    internal int Calls;
    internal List<string[]> Schemas = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        Calls++;
        using var doc = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
        var keys = doc.RootElement.GetProperty("response_format").GetProperty("json_schema")
            .GetProperty("schema").GetProperty("required").EnumerateArray().Select(e=>e.GetString()!).ToArray();
        Schemas.Add(keys);
        var content = System.Text.Json.JsonSerializer.Serialize(respond(Calls,keys));
        var body = System.Text.Json.JsonSerializer.Serialize(new {
            choices = new[] { new { finish_reason = "stop", message = new { content } } }
        });
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(body,System.Text.Encoding.UTF8,"application/json")
        };
    }
}
