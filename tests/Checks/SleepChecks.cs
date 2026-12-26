using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using WhisperWindows;

internal static class SleepChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var fresh=new MainWindow.UserSettings();
        check(fresh.IdleMinutes==5 && JsonSerializer.Deserialize<MainWindow.UserSettings>("{}")!.IdleMinutes==0,
            "new profiles release after five minutes and legacy profiles without an idle field retain always ready");
        var folder=Directory.CreateTempSubdirectory("SleepSettings-");
        string path=Path.Combine(folder.FullName,"settings.json");
        try
        {
            MainWindow.UserSettings Read()=>MainWindow.LoadSettingsFrom(folder.FullName,out _);
            check(Read().IdleMinutes==5,"fresh settings start with idle release enabled");
            foreach(int minutes in MainWindow.IdleChoices)
            {
                File.WriteAllText(path,JsonSerializer.Serialize(new MainWindow.UserSettings {IdleMinutes=minutes}));
                if(Read().IdleMinutes!=minutes) throw new Exception("Changed idle preference");
            }
            File.WriteAllText(path,"{\"IdleMinutes\":-10}");
            check(Read().IdleMinutes==5,"existing idle settings round-trip and invalid durations reset to five minutes");
        }
        finally { File.Delete(path); folder.Delete(); }

        var backup=MainWindow.Portable.From(fresh);
        var json=System.Text.Json.Nodes.JsonNode.Parse(backup.Export())!.AsObject();
        json.Remove("IdleMinutes");
        var current=new MainWindow.UserSettings {IdleMinutes=15};
        MainWindow.Portable.Read(json.ToJsonString()).Apply(current);
        check(current.IdleMinutes==15,"an older portable backup does not replace the current idle preference");
        MainWindow.Portable.Read((backup with {IdleMinutes=0}).Export()).Apply(current);
        check(current.IdleMinutes==0,"an explicit always-ready setting survives backup and restore");
        try { MainWindow.Portable.Read((backup with {IdleMinutes=-1}).Export()); throw new Exception("Invalid timeout accepted"); }
        catch(InvalidDataException) { check(true,"reject invalid portable idle choices"); }
    }

    // Exercise the production setup action on a window with an isolated data
    // folder. A missing selection must never trigger a background download.
    internal static async Task MissingOnStartup(MainWindow window,MainWindow.UserSettings settings)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var dir=Directory.CreateTempSubdirectory("MissingSpeech-");
        var previous=(settings.Speech,settings.ModelFolder);
        try
        {
            settings.ModelFolder=dir.FullName;
            foreach(bool tray in new[]{true,false})
            {
                settings.Speech=tray ? MeetingBundle.Parakeet.Name : ModelFile.Speech[^1].Name;
                window.HomeNavButton.IsChecked=true;
                var prepare=typeof(MainWindow).GetMethod("PrepareModelAsync",flags)!;
                await (Task)prepare.Invoke(window,[null,null,tray])!;
                if(window.RecordButtonText.Text!="Choose model" || !window.RecordSurface.IsEnabled ||
                    !window.ModelDetail.Text.Contains("Download & use") || Directory.EnumerateFileSystemEntries(dir.FullName).Any())
                    throw new Exception("Missing speech at startup did not offer explicit setup");
                window.RecordSurface.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                if(window.SpeechPanel.Visibility!=System.Windows.Visibility.Visible || !window.SwitchModel.IsEnabled ||
                    window.SwitchModel.Content as string!="Download & use" ||
                    (window.SpeechPicker.SelectedItem as SpeechChoice)?.Name!=settings.Speech)
                    throw new Exception("Missing speech recovery action did not open the correct model");
            }
            Console.WriteLine("PASS tray and visible startup request an explicit speech download without creating files");
        }
        finally
        {
            (settings.Speech,settings.ModelFolder)=previous;
            dir.Delete();
        }
    }

    // Run a hidden, resource-only WPF harness. Do not invoke real tray startup
    // cleanup, capture audio, register hotkeys or inspect a user's recovery data.
    internal static void Live(string source,bool gpu=false)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            var app=new App {ResourcesOnly=true};
            app.InitializeComponent();
            var window=new MainWindow(true);
            var frame=new DispatcherFrame();
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            object? Field(string name)=>typeof(MainWindow).GetField(name,flags)!.GetValue(window);
            Task Call(string name,params object?[] args)=>(Task)typeof(MainWindow).GetMethod(name,flags)!.Invoke(window,args)!;
            var settings=(MainWindow.UserSettings)Field("_settings")!;
            var timer=(DispatcherTimer)Field("_idleTimer")!;
            void Expect(bool asleep)
            {
                if(((bool)Field("_sleeping")!)!=asleep || (Field("_model")==null)!=asleep ||
                    Field("_state")!.ToString()!="Ready" || !window.RecordSurface.IsEnabled)
                    throw new Exception("Unexpected standby state. "+window.DeviceStatus.Text);
            }
            using var process=Process.GetCurrentProcess();
            long PrivateMiB() { process.Refresh(); return process.PrivateMemorySize64/1048576; }
            window.Dispatcher.InvokeAsync(async ()=>
            {
                var dir=Directory.CreateTempSubdirectory("Standby-");
                var model=gpu ? ModelFile.Speech[0] : ModelFile.Speech.Single(m=>m.Name=="ggml-tiny.bin");
                var other=ModelFile.Speech.Single(m=>m.Name=="ggml-base.bin");
                string local=Path.Combine(dir.FullName,model.Name);
                string broken=Path.Combine(dir.FullName,other.Name);
                try
                {
                    File.Copy(Path.Combine(source,model.Name),local);
                    if(gpu && !await model.Valid(local,default)) throw new Exception("Verified Turbo weights required");
                    File.WriteAllText(broken,"Invalid model");
                    settings.ModelFolder=dir.FullName;
                    settings.Device=gpu ? "auto" : "cpu";
                    settings.Speech=model.Name;
                    settings.TourSeen=true;
                    await Call("PrepareModelAsync",null,null,true);
                    Expect(true);
                    if(timer.IsEnabled) throw new Exception("Timer armed on standby");
                    long initial=PrivateMiB();
                    if(gpu)
                    {
                        // Keep each phase visible long enough to sample Windows
                        // GPU Process Memory for this PID from a separate process.
                        Console.WriteLine($"standby pid={Environment.ProcessId} private={initial}MiB");
                        await Task.Delay(3500);
                        await Call("WakeSpeech",CancellationToken.None);
                        Expect(false);
                        if(Field("_activeSpeech") is not SpeechDevice {Index:>=0} device)
                            throw new Exception("GPU unavailable. "+window.DeviceStatus.Text);
                        Console.WriteLine($"loaded {device.Name} private={PrivateMiB()}MiB");
                        using(var audio=new NAudio.Wave.AudioFileReader(".local-build/1-two-speakers-en.wav"))
                        using(var engine=new WhisperSpeech((Whisper.net.WhisperFactory)Field("_model")!,"en",true))
                        {
                            var samples=new float[16000*16];
                            if(audio.Read(samples,0,samples.Length)!=samples.Length) throw new Exception("Truncated speech sample");
                            SpeechChunks.Normalize(samples);
                            var spoken=await engine.Decode(samples,default);
                            var words=WaveThree.Words(string.Join(" ",spoken.Select(x=>x.Text)));
                            if(!words.SequenceEqual(WaveThree.Words(WaveThree.First+" "+WaveThree.Second)))
                                throw new Exception("GPU transcript mismatch");
                        }
                        Console.WriteLine($"decoded private={PrivateMiB()}MiB");
                        await Task.Delay(4000);
                        typeof(MainWindow).GetMethod("ReleaseIdleModel",flags)!.Invoke(window,null);
                        await (Task)Field("_releasing")!;
                        Expect(true);
                        Console.WriteLine($"released private={PrivateMiB()}MiB");
                        await Task.Delay(5000);
                        Console.WriteLine("PASS GPU cold standby, wake, 33 word transcript and idle release");
                        return;
                    }
                    await Call("LoadModelAsync",SpeechChoice.Find(other.Name),settings.Device);
                    Expect(true);
                    if(settings.Speech!=model.Name) throw new Exception("Failed switch changed model");
                    await Call("Configure",null,null,null,true,false);
                    Expect(true);
                    await Call("RestoreAfterMeeting");
                    Expect(true);
                    await Call("WakeSpeech",CancellationToken.None);
                    Expect(false);
                    long loaded=PrivateMiB();
                    await Call("ReleaseSpeech");
                    await Call("RestoreAfterMeeting");
                    Expect(true);
                    Console.WriteLine($"Private memory MiB · before wake {initial}, loaded {loaded}, after release {PrivateMiB()}");
                    window.IdleTimeout.SelectedIndex=0;
                    await (Task)Field("_modelTask")!;
                    Expect(false);
                    await Call("ReleaseSpeech");
                    await Call("RestoreAfterMeeting");
                    Expect(false);
                    await Call("ReleaseSpeech");
                    await Call("PrepareModelAsync",null,null,true);
                    Expect(false);
                    if(timer.IsEnabled) throw new Exception("Timer armed in always-ready mode");
                    window.IdleTimeout.SelectedIndex=1;
                    await Call("ReleaseSpeech");
                    File.WriteAllText(local,"Changed while sleeping");
                    window.IdleTimeout.SelectedIndex=0;
                    await (Task)Field("_modelTask")!;
                    if(Field("_state")!.ToString()!="SetupError" || !window.RecordSurface.IsEnabled ||
                        Field("_model")!=null || (bool)Field("_sleeping")!)
                        throw new Exception("Changed model did not offer setup retry");
                    File.Copy(Path.Combine(source,model.Name),local,overwrite:true);
                    await Call("LoadModelAsync",null,null);
                    Expect(false);
                    Console.WriteLine("PASS cold tray start, failed switch, setup, lazy wake, post-summary standby, always-ready recovery and retry after changed weights");
                }
                catch(Exception ex) { failure=ex; }
                finally
                {
                    timer.Stop();
                    (Field("_model") as IDisposable)?.Dispose();
                    File.Delete(broken);
                    File.Delete(local);
                    dir.Delete();
                    frame.Continue=false;
                }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(failure!=null) throw new Exception("Sleep and recovery tests failed",failure);
    }
}
