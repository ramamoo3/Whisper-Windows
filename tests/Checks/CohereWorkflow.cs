using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using WhisperWindows;

// Real WPF dictation, imports and model switches with verified local weights.
// Every model is a hard link inside a new disposable folder, so a switch that
// prunes a download only removes the link and never the original.
internal static class CohereWorkflow
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern bool CreateHardLinkW(string name,string existing,nint security);

    internal static void Run()
    {
        string installed=Environment.GetEnvironmentVariable("WHISPER_TEST_MODELS")??throw new IOException("Set WHISPER_TEST_MODELS.");
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var app=new App {ResourcesOnly=true,ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.InitializeComponent();
            var window=new MainWindow(true);
            var frame=new DispatcherFrame();
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            object? Get(string name)=>typeof(MainWindow).GetField(name,flags)!.GetValue(window);
            object? Call(string name,params object?[] args)=>typeof(MainWindow).GetMethod(name,flags)!.Invoke(window,args);
            window.Dispatcher.InvokeAsync(async ()=>
            {
                string root=Path.GetFullPath(Path.Combine(".local-build","Workflow-"+Guid.NewGuid().ToString("N")));
                Directory.CreateDirectory(root);
                try
                {
                    void Link(string folder,string name,string? sub=null)
                    {
                        string from=Path.GetFullPath(Path.Combine(folder,sub??"",name)),to=Path.Combine(root,sub??"",name);
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        if(!CreateHardLinkW(to,from,0)) throw new IOException("Missing fixture "+from);
                    }
                    foreach(var file in new[]{ModelFile.TheWhisper,ModelFile.Speech[0],MeetingBundle.Vad,ModelFile.Segmentation}) Link(installed,file.Name);
                    Link("local-data/Models",ModelFile.FastVoices.Name);
                    foreach(var bundle in new[]{MeetingBundle.Cohere,MeetingBundle.CohereLarge})
                        foreach(var file in bundle.Files) Link(installed,file.Name,bundle.Name);

                    var settings=(MainWindow.UserSettings)Get("_settings")!;
                    settings.ModelFolder=settings.Folder=root;
                    settings.Speech=ModelFile.TheWhisper.Name;
                    settings.Device="auto";
                    settings.TourSeen=settings.Excerpts=true;
                    settings.IdleMinutes=5;
                    var input=Path.GetFullPath(".local-build/1-two-speakers-en.wav");
                    string Words(string text)=>string.Join(" ",WaveThree.Words(text));

                    async Task Import(string name,bool keepsModel)
                    {
                        foreach(var old in Directory.GetFiles(root,"Whisper Meeting *.md")) File.Delete(old);
                        var clock=Stopwatch.StartNew();
                        byte[] before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input));
                        await (Task)Call("StartMeeting",input,false)!;
                        var note=Directory.GetFiles(root,"Whisper Meeting *.md").SingleOrDefault();
                        var saved=note==null ? "" : await File.ReadAllTextAsync(note);
                        var rows=Notes.Review(saved);
                        if(rows.Count!=2 || rows[0].Label!="Speaker 1" || rows[1].Label!="Speaker 2" ||
                           !saved.Contains("pencil") || !saved.Contains("lodging") || !Notes.Recap(saved).Any() ||
                           SummarySpeech.Extract(saved).Length==0 ||
                           !before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input))))
                            throw new Exception(name+" import failed. "+window.MeetingStatus.Text+" "+saved[..Math.Min(saved.Length,600)]);
                        if(Get("_state")!.ToString()!="Ready" || (Get("_model")!=null)!=keepsModel)
                            throw new Exception(name+" import left the dictation model in the wrong state");
                        Console.WriteLine($"PASS {name} import in {clock.Elapsed.TotalSeconds:F1}s, two labeled speakers, excerpts and recap");
                    }

                    await (Task)Call("LoadModelAsync",null,null)!;
                    if(Get("_model") is not Whisper.net.WhisperFactory || Get("_state")!.ToString()!="Ready") throw new Exception(window.DeviceStatus.Text);
                    if(!File.Exists(Path.Combine(root,ModelFile.Speech[0].Name))) throw new Exception("Starting the app removed another Whisper download");
                    Console.WriteLine("PASS TheWhisper loads. "+window.DeviceStatus.Text);

                    window.SettingsNavButton.IsChecked=true;
                    window.OpenSettingsGroup(window.GoSpeechPanel);
                    window.VoiceMode.SelectedIndex=1;
                    await Import("TheWhisper, shared",true);
                    window.MeetingAsr.SelectedItem=MeetingChoice.Find(MeetingBundle.Cohere.Name);
                    window.CohereLanguage.SelectedValue="en";
                    await Import("Cohere Nano",false);
                    window.MeetingAsr.SelectedItem=MeetingChoice.Find(MeetingBundle.CohereLarge.Name);
                    await Import("Cohere Transcribe 2, detected language",false);
                    settings.Language="en";
                    await Import("Cohere Transcribe 2, English",false);

                    // Nano for dictation. Its language is fixed when it loads.
                    window.MeetingAsr.SelectedIndex=0;
                    await (Task)Call("LoadModelAsync",SpeechChoice.Find(MeetingBundle.Cohere.Name),null)!;
                    if(Get("_model") is not CohereSpeech nano || settings.Speech!=MeetingBundle.Cohere.Name ||
                        window.LanguagePicker.Items.Count!=14 || window.LanguagePicker.SelectedValue as string!="en" || !window.LanguagePicker.IsEnabled)
                        throw new Exception("Nano dictation did not load. "+window.ModelDetail.Text);
                    string vad=Path.Combine(root,MeetingBundle.Vad.Name);
                    var expected=Words(WaveThree.First+" "+WaveThree.Second);
                    using(var source=File.OpenRead(input))
                        if(Words(await nano.Dictate(source,vad,default))!=expected) throw new Exception("Nano dictation missed words");
                    using(var wav=new NAudio.Wave.AudioFileReader(input))
                    {
                        // Longer than one 20 second pass, including joins inside speech.
                        var clip=new float[16*SpeechChunk.Rate];
                        if(wav.Read(clip,0,clip.Length)!=clip.Length) throw new IOException("Truncated speech sample");
                        using var repeated=new MemoryStream(Qwen3AsrRecognizer.Wave([..clip,..clip,..clip]));
                        var words=WaveThree.Words(await nano.Dictate(repeated,vad,default));
                        int edits=WaveThree.Errors(WaveThree.Words(string.Join(" ",expected,expected,expected)),words);
                        if(edits>3) throw new Exception($"Long Nano dictation has {edits} word edits: {string.Join(" ",words)}");
                    }
                    Console.WriteLine("PASS Nano dictates short and long recordings");
                    await Import("Nano, shared",true);
                    Call("SetCohereLanguage","fr");
                    if(window.LanguagePicker.SelectedValue as string!="fr" || settings.Language!="en" || Get("_model")!=null || !(bool)Get("_sleeping")!)
                        throw new Exception("A new Nano language must reload the model and leave the Whisper language alone");
                    settings.CohereLanguage="en";
                    await (Task)Call("WakeSpeech",CancellationToken.None)!;
                    if(Get("_model") is not CohereSpeech) throw new Exception("Nano did not wake");
                    Console.WriteLine("PASS a new Nano language takes effect on the next use");

                    // Switching between Whisper models replaces the earlier download.
                    await (Task)Call("LoadModelAsync",SpeechChoice.Find(ModelFile.TheWhisper.Name),null)!;
                    if(!File.Exists(Path.Combine(root,ModelFile.TheWhisper.Name)) || File.Exists(Path.Combine(root,ModelFile.Speech[0].Name)) ||
                        !Directory.Exists(Path.Combine(root,MeetingBundle.Cohere.Name))) throw new Exception("Unexpected download removed or kept");
                    Console.WriteLine("PASS an explicit Whisper switch replaces only the earlier Whisper download");
                }
                catch(Exception ex) { error=ex; }
                finally
                {
                    try
                    {
                        Call("CloseIndicator",null,null);
                        (Get("_model") as IDisposable)?.Dispose();
                        Directory.Delete(root,true);
                    }
                    catch(Exception ex) { error??=ex; }
                    frame.Continue=false;
                }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null) throw new Exception("Speech model workflow failed",error);
    }
}
