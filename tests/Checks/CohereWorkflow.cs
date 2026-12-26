using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using WhisperWindows;

// A real WPF import. The only visible window is the app's processing indicator.
// All models and test output live in a new disposable directory.
internal static class CohereWorkflow
{
    internal static void Run()
    {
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
                var root=Directory.CreateTempSubdirectory("CohereWorkflow-");
                var bundle=MeetingBundle.Cohere;
                string nano=Path.Combine(root.FullName,bundle.Name);
                var copied=new List<string>();
                string? note=null;
                try
                {
                    var tiny=ModelFile.Speech.Single(f=>f.Name=="ggml-tiny.bin");
                    Directory.CreateDirectory(nano);
                    async Task Copy(ModelFile model,string folder,string? target=null)
                    {
                        var source=Path.Combine(folder,model.Name);
                        if(!await model.Valid(source,default)) throw new IOException("Missing fixture "+model.Name);
                        var dest=Path.Combine(target??root.FullName,model.Name);
                        copied.Add(dest);
                        File.Copy(source,dest);
                    }
                    foreach(var file in bundle.Files)
                        await Copy(file,Path.Combine(".local-build/w3",bundle.Name),nano);
                    await Copy(MeetingBundle.Vad,".local-build/w3");
                    await Copy(tiny,".local-build/pc-guide-models");
                    await Copy(ModelFile.Segmentation,"local-data/Models");
                    await Copy(ModelFile.FastVoices,"local-data/Models");
                    var settings=(MainWindow.UserSettings)Get("_settings")!;
                    settings.ModelFolder=settings.Folder=root.FullName;
                    settings.Speech=tiny.Name;
                    settings.Device="cpu";
                    settings.TourSeen=settings.Excerpts=true;
                    settings.IdleMinutes=5;
                    await (Task)Call("LoadModelAsync",null,null)!;
                    if(Get("_model") is not Whisper.net.WhisperFactory) throw new Exception(window.DeviceStatus.Text);
                    window.SettingsNavButton.IsChecked=true;
                    window.OpenSettingsGroup(window.GoMeetingPanel);
                    window.MeetingAsr.SelectedIndex=3;
                    window.CohereLanguage.SelectedValue="en";
                    window.VoiceMode.SelectedIndex=1;
                    if(!settings.CohereAsr || !settings.DetectSpeakers || settings.VoiceMode!=1)
                        throw new Exception("Meeting settings not applied");
                    var input=Path.GetFullPath(".local-build/1-two-speakers-en.wav");
                    byte[] before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input));
                    await (Task)Call("StartMeeting",input,false)!;
                    note=Directory.GetFiles(root.FullName,"Whisper Meeting *.md").SingleOrDefault();
                    var saved=note==null ? "" : await File.ReadAllTextAsync(note);
                    var rows=Notes.Review(saved);
                    if(rows.Count!=2 || rows[0].Label!="Speaker 1" || rows[1].Label!="Speaker 2" ||
                       !saved.Contains("pencil") || !saved.Contains("lodging") || !Notes.Recap(saved).Any() ||
                       SummarySpeech.Extract(saved).Length==0 || Get("_cohere") as string!=nano ||
                       !before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(input))))
                        throw new Exception("Import, speakers or excerpts failed. "+window.MeetingStatus.Text+" "+saved[..Math.Min(saved.Length,600)]);
                    if(Get("_state")!.ToString()!="Ready" || Get("_model")!=null || !(bool)Get("_sleeping")!)
                        throw new Exception("Import did not restore standby");
                    Console.WriteLine("PASS WPF Tiny to Cohere import, speaker labels, saved excerpts, recap, read-aloud text and standby");
                    var download=StoredModel.List(root.FullName,default).Single(x=>x.Id==bundle.Name);
                    if(!download.InUse(settings)) throw new Exception("Live download shown as inactive");
                    window.MeetingAsr.SelectedIndex=0;
                    await download.RemoveAsync(root.FullName,settings,default);
                    if(Directory.Exists(nano) || !File.Exists(note) || !File.Exists(Path.Combine(root.FullName,MeetingBundle.Vad.Name)))
                        throw new Exception("Inactive model removal affected the note or shared detector");
                    await (Task)Call("WakeSpeech",CancellationToken.None)!;
                    if(Get("_model") is not Whisper.net.WhisperFactory) throw new Exception("Dictation did not wake");
                    Console.WriteLine("PASS removal of a complete inactive Nano copy preserves the note, VAD and primary model");
                }
                catch(Exception ex) { error=ex; }
                finally
                {
                    try
                    {
                        Call("CloseIndicator",null,null);
                        (Get("_model") as IDisposable)?.Dispose();
                        if(note!=null) File.Delete(note);
                        foreach(var file in copied) if(File.Exists(file)) File.Delete(file);
                        if(Directory.Exists(nano)) Directory.Delete(nano);
                        root.Delete();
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
        if(error!=null) throw new Exception("Cohere import workflow failed",error);
    }
}
