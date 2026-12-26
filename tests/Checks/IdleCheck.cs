using System.Reflection;
using System.Diagnostics;
using System.Windows.Threading;
using Whisper.net;
using WhisperWindows;

// Exercise the real native factory without registering hotkeys, opening capture
// devices, changing preferences or downloading a model.
internal static class IdleCheck
{
    internal static void Run(string path,string? server=null,string? audio=null,bool parakeet=false,bool qwen=false,bool shared=false)
    {
        var app=new App {ResourcesOnly=true};
        app.InitializeComponent();
        var window=new MainWindow(true);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        FieldInfo Field(string name)=>typeof(MainWindow).GetField(name,flags)!;
        object? Call(string name,params object[] args)=>typeof(MainWindow).GetMethod(name,flags)!.Invoke(window,args);
        var settings=(MainWindow.UserSettings)Field("_settings").GetValue(window)!;
        var selected=shared ? null : ModelFile.Speech.Single(m=>m.Name==Path.GetFileName(path));
        settings.Speech=selected?.Name??MeetingBundle.Parakeet.Name;
        settings.ModelFolder=shared ? path : Path.GetDirectoryName(path);
        settings.Device=SpeechDevice.Cpu.Id;
        var devices=SpeechDevice.Discover(true);
        window.DevicePicker.ItemsSource=devices;
        var timer=(DispatcherTimer)Field("_idleTimer").GetValue(window)!;
        var factory=Field("_model");
        var frame=new DispatcherFrame();
        Exception? failure=null;
        window.Dispatcher.InvokeAsync(async ()=>{
            try
            {
                if(shared)
                {
                    await MeetingBundle.Parakeet.Verify(Path.Combine(path,MeetingBundle.Parakeet.Name),default);
                    string vad=Path.Combine(path,MeetingBundle.Vad.Name);
                    if(!await MeetingBundle.Vad.Valid(vad,default)) throw new IOException("Missing Silero");
                    await (Task)Call("LoadModelAsync",SpeechChoice.Find(settings.Speech),settings.Device)!;
                    if(factory.GetValue(window) is not ParakeetSpeech engine || window.LanguagePicker.IsEnabled ||
                        window.MeetingAsr.SelectedIndex!=0) throw new Exception("Shared model not active "+window.ModelDetail.Text);
                    var watch=Stopwatch.StartNew();
                    using var source=new NAudio.Wave.AudioFileReader(WaveFour.Clip);
                    var samples=new float[6*16000];
                    source.Read(samples,0,samples.Length);
                    using var clip=new MemoryStream(Qwen3AsrRecognizer.Wave(samples));
                    string shortText=await engine.Dictate(clip,vad,default);
                    Console.WriteLine($"Short dictation {watch.ElapsedMilliseconds} ms · {shortText}");
                    watch.Restart();
                    var caption=await engine.Decode(samples,default);
                    if(!shortText.Contains("pencil",StringComparison.OrdinalIgnoreCase) || caption.Count==0)
                        throw new Exception("Short dictation or caption failed");
                    Console.WriteLine($"Caption {watch.ElapsedMilliseconds} ms · {caption[0].Text}");
                    using var recording=File.OpenRead(Path.Combine(path,"cpu-parakeet.wav"));
                    var longText=await engine.Dictate(recording,vad,default);
                    if(WaveThree.Words(longText).Count(w=>w=="pencil")!=8) throw new Exception("Long dictation failed");
                    using var meeting=new Meeting(Path.GetFullPath(WaveFour.Clip));
                    string note=Path.Combine(path,"shared-"+Guid.NewGuid()+".md");
                    try
                    {
                        await meeting.Recognize(engine,vad,new Meeting.Speakers(["File"],[null],false),note,
                            new Progress<string>(),default,null,0);
                        if(!File.ReadAllText(note).Contains("lodging") || engine.Disposed || factory.GetValue(window)!=engine)
                            throw new Exception("Meeting did not share the active engine");
                    }
                    finally { File.Delete(note); }
                    window.IdleTimeout.SelectedIndex=1;
                    Call("ReleaseIdleModel");
                    await (Task)Call("WakeSpeech",CancellationToken.None)!;
                    if(!engine.Disposed || factory.GetValue(window) is not ParakeetSpeech awake || awake==engine)
                        throw new Exception("Parakeet idle reload failed");
                    Console.WriteLine("PASS one Parakeet engine for short and long dictation, caption audio, meeting and idle reload");
                    return;
                }
                if(!await selected!.Valid(path,default)) throw new IOException("Invalid test model.");
                factory.SetValue(window,SpeechDevice.Load(path,devices,settings.Device,default).Model);
                Call("ResetIdleTimer");
                if(!timer.IsEnabled || timer.Interval!=TimeSpan.FromMinutes(5)) throw new Exception("Default idle release is not armed.");
                window.IdleTimeout.SelectedIndex=0;
                if(timer.IsEnabled) throw new Exception("Always ready should stop the idle timer.");
                Call("ReleaseIdleModel");
                if(factory.GetValue(window)==null) throw new Exception("Always ready unloaded the model.");
                window.IdleTimeout.SelectedIndex=1;
                if(!timer.IsEnabled || timer.Interval!=TimeSpan.FromMinutes(1)) throw new Exception("Idle timer not armed.");
                Call("ReleaseIdleModel");
                if(factory.GetValue(window)!=null || timer.IsEnabled) throw new Exception("Idle release failed.");
                await (Task)Call("WakeSpeech",CancellationToken.None)!;
                var loaded=(WhisperFactory)factory.GetValue(window)!;
                Call("UpdateLanguage");
                foreach(string code in new[]{"es","auto"})
                {
                    window.LanguagePicker.SelectedValue=code;
                    if(!Equals(window.LanguagePicker.SelectedValue,code) || window.LanguagePicker.Text!=SpeechLanguage.Label(code))
                        throw new Exception("Missing Whisper language or display name for "+code);
                }
                using(var processor=SpeechLanguage.Builder(loaded,"auto").Build()) { }
                Console.WriteLine("PASS default idle release, always ready, timer rearmed, model disposed, factory reloaded and processor created (CPU)");
                if(server==null) return;
                window.IdleTimeout.SelectedIndex=0;
                var tag=LocalSummary.Downloads[4].Name;
                var memory=new List<long>();
                using var host=Process.GetCurrentProcess();
                var progress=new Progress<string>();
                if(qwen)
                {
                    await WaveFour.Handoff(server,audio!,Path.Combine(settings.ModelFolder!,ModelFile.Voices.Name),
                        ()=> (Task)Call("ReleaseSpeech")!,()=> (Task)Call("RestoreSpeech")!,()=>factory.GetValue(window) as WhisperFactory);
                    return;
                }
                for(int i=0;i<10;i++)
                {
                    ParakeetSpeech? active=null;
                    var children=new List<Process>();
                    using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    try
                    {
                        using(var meeting=new Meeting(audio!))
                        {
                            await (Task)Call("ReleaseSpeech")!;
                            if(factory.GetValue(window)!=null) throw new Exception("ASR resident during diarization");
                            var voice=Path.Combine(settings.ModelFolder!,ModelFile.Voices.Name);
                            var turns=await Task.Run(()=>meeting.AnalyzeSpeakers(voice,progress,cancel.Token,0,default,false));
                            if(turns.Unavailable) throw new Exception("Diarization failed");
                            if(!parakeet) await (Task)Call("WakeSpeech",cancel.Token)!;
                            if(parakeet || i==0)
                            {
                                string file=Path.GetTempFileName();
                                try
                                {
                                    var ready=(WhisperFactory?)factory.GetValue(window);
                                    await Task.Run(()=>meeting.RunRecognition(
                                        ()=>parakeet ? active=new ParakeetSpeech(".local-build/w3/Parakeet-v3-q4") :
                                            new WhisperSpeech(ready!,"auto",turns.Turns[0]!=null),
                                        ".local-build/w3/silero_vad.onnx",turns,file,progress,cancel.Token,null,0));
                                    if(new FileInfo(file).Length==0) throw new Exception("Empty live transcript");
                                }
                                finally { File.Delete(file); }
                            }
                            if(!parakeet)
                            {
                                using var probe=MainWindow.CreateCaptionProcessor((WhisperFactory)factory.GetValue(window)!,"es");
                            }
                        }
                        await (Task)Call("ReleaseSpeech")!;
                        var options=new LocalSummary.ServerOptions(i==0?"Vulkan0":"none",Started:(child,cpu)=>{
                            if(parakeet && active?.Disposed!=true || factory.GetValue(window)!=null || children.Any(p=>!p.HasExited))
                                throw new Exception("Stage overlap");
                            children.Add(Process.GetProcessById(child.Id));
                        });
                        await LocalSummary.RunLlama(server,tag,()=>{
                            if(i==0 && children.Count==1) throw new Notes.BackendFailure(new HttpRequestException("Simulated GPU OOM"));
                            if(i%2==1) cancel.Cancel();
                            cancel.Token.ThrowIfCancellationRequested();
                            if(i==2) throw new InvalidDataException("Simulated inference error");
                            return Task.CompletedTask;
                        },cancel.Token,options);
                    }
                    catch(OperationCanceledException) when(i%2==1 && cancel.IsCancellationRequested) { }
                    catch(InvalidDataException) when(i==2) { }
                    finally
                    {
                        await (Task)Call("RestoreSpeech")!;
                        if(children.Count!=(i==0?2:1) || children.Any(p=>!p.HasExited)) throw new Exception("Worker cleanup or retry failed");
                        foreach(var child in children) child.Dispose();
                    }
                    using(var processor=SpeechLanguage.Builder((WhisperFactory)factory.GetValue(window)!,"auto").Build()) { }
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    host.Refresh();
                    memory.Add(host.PrivateMemorySize64/1048576);
                    Console.WriteLine($"Cycle {i+1}: restored, workers exited, private MiB={memory[^1]}, handles={host.HandleCount}");
                }
                // Sample once more with dictation still loaded after transient
                // native and managed work from the last cycle has settled.
                await Task.Delay(TimeSpan.FromSeconds(5));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                host.Refresh();
                long settled=host.PrivateMemorySize64/1048576;
                Console.WriteLine($"Settled with Whisper loaded: private MiB={settled}, handles={host.HandleCount}");
                if(memory.Zip(memory.Skip(1)).All(p=>p.Second>p.First) || memory[^1]>memory[2]+128 || settled>memory[2]+128)
                    throw new Exception("Persistent growth after stage handoffs");
                Console.WriteLine("PASS ten handoffs, cancellation, failure, CPU retry and restored processor");
            }
            catch(Exception ex) { failure=ex; }
            finally
            {
                (factory.GetValue(window) as IDisposable)?.Dispose();
                frame.Continue=false;
            }
        });
        Dispatcher.PushFrame(frame);
        if(failure!=null) throw failure;
    }
}
