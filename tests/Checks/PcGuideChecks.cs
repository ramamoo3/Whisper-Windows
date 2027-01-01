using WhisperWindows;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

internal static class PcGuideChecks
{
    internal static void Checks(Action<bool,string> check)
    {
        var cpu=SpeechDevice.Cpu;
        var gpu=new SpeechDevice("gpu","GPU",0,true,16000000000,"Vulkan0",9000000000);
        var shared=gpu with {Dedicated=false};
        PcPlan Balanced(SpeechDevice device,LanguageGroup language=LanguageGroup.Mixed,double ram=16,bool avx=true)=>
            PcPlan.Choose(device,ram,8,avx,language,Priority.Balanced);
        check(Balanced(cpu,ram:3) is {Summary:null,Voice:1} tiny && tiny.Speech.Name=="ggml-base.bin","low RAM keeps multilingual coverage and avoids LLM");
        check(Balanced(gpu).Speech.Whisper==ModelFile.TheWhisper &&
            Balanced(shared).Speech.Name=="ggml-base.bin" && Balanced(gpu with { Available=1000000000 }).Speech.Name=="ggml-base.bin",
            "VRAM pressure and integrated graphics do not count as available dedicated memory");
        check(Balanced(cpu,LanguageGroup.English).Speech.Bundle==MeetingBundle.Cohere &&
            Balanced(gpu,LanguageGroup.English).Speech.Bundle==MeetingBundle.Cohere &&
            Balanced(cpu,LanguageGroup.European).Speech.Bundle==MeetingBundle.Parakeet &&
            Balanced(cpu,LanguageGroup.English,avx:false).Speech.Name=="ggml-base.bin" &&
            Balanced(cpu,LanguageGroup.European,avx:false).Speech.Name=="ggml-base.bin",
            "English uses Nano, other European speech uses Parakeet, and both need AVX2");
        PcPlan Small(LanguageGroup language,string? code,int threads=4,double ram=2.5)=>
            PcPlan.Choose(cpu,ram,threads,true,language,Priority.Balanced,code:code);
        check(Small(LanguageGroup.English,"en").Speech.Bundle==MeetingBundle.Cohere && Small(LanguageGroup.European,"fr").Speech.Bundle==MeetingBundle.Cohere &&
            Small(LanguageGroup.Mixed,"ja").Speech.Bundle==MeetingBundle.Cohere && Small(LanguageGroup.European,"european").Speech.Name=="ggml-base.bin" &&
            Small(LanguageGroup.English,"en",threads:2).Speech.Name=="ggml-base.bin" && Small(LanguageGroup.English,"en",ram:1.5).Speech.Name=="ggml-base.bin" &&
            Small(LanguageGroup.English,"en",ram:double.NaN).Speech.Name=="ggml-base.bin" && Small(LanguageGroup.English,"en") is {Summary:null,Voice:1},
            "small PCs get Nano for its 14 languages and Base otherwise");
        check(PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,code:"ja").Speech.Bundle==MeetingBundle.Cohere &&
            PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,code:"auto").Speech.Whisper==ModelFile.TheWhisper,
            "a named Nano language gets Nano and a mix gets a multilingual model");
        check(PcPlan.Choose(cpu,16,8,true,LanguageGroup.English,Priority.Meetings).Summary==LocalSummary.Downloads[4] &&
            PcPlan.Choose(cpu,6.5,4,true,LanguageGroup.English,Priority.Meetings).Summary==LocalSummary.Downloads[7] &&
            PcPlan.Choose(cpu,5,4,true,LanguageGroup.English,Priority.Meetings).Summary==LocalSummary.Downloads[0] &&
            PcPlan.Choose(shared,16,8,true,LanguageGroup.English,Priority.Meetings).Summary==LocalSummary.Downloads[4],
            "PCs without a dedicated graphics card are offered Gemma 4 E2B when it fits");
        check(Balanced(cpu,LanguageGroup.English).SpeechReason=="Fewest mistakes in our English test. Runs on CPU.","the tour explains only the speech model");
        check(PcPlan.Group("es")==LanguageGroup.European && PcPlan.Group("hi")==LanguageGroup.Mixed &&
            PcPlan.Group("auto")==LanguageGroup.Mixed && PcPlan.Group("en")==LanguageGroup.English,"language routing");
        foreach(var priority in Enum.GetValues<Priority>())
        {
            var wide=PcPlan.Choose(gpu,20,16,true,LanguageGroup.Mixed,priority);
            check(wide.Speech.Whisper!=null && !SpeechLanguage.EnglishOnly(wide.Speech.Name) &&
                (wide.Summary==null || wide.Summary.Fits(20) && LocalSummary.Offered(null).Contains(wide.Summary)),
                "mixed speech and supported summary for "+priority);
        }
        var slow=PcPlan.Choose(cpu,16,8,true,LanguageGroup.English,Priority.Balanced,"ggml-base.en.bin",.92);
        var fast=PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,"ggml-base.bin",.12);
        var slowLarge=PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,ModelFile.TheWhisper.Name,.92);
        var slowNano=PcPlan.Choose(cpu,16,8,true,LanguageGroup.English,Priority.Balanced,MeetingBundle.Cohere.Name,.92);
        check(slow.Speech.Name=="ggml-base.en.bin" && slow.Reason.Contains("test again") && fast.Speech.Name=="ggml-base.bin" &&
            slowLarge.Speech.Name=="ggml-base.bin" && slowNano.Speech.Bundle==MeetingBundle.Parakeet,"real timings influence recommendations");
        check(PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,ModelFile.Speech[1].Name,.1).Speech.Whisper==ModelFile.TheWhisper,
            "a fast model that is no longer offered gives way to a listed one");
        var compact=PcPlan.Choose(gpu,32,16,true,LanguageGroup.English,Priority.Compact);
        check(compact.Speech.Name=="ggml-base.bin" && compact.ModelBytes==147951465+29596979+5992913+2204103 &&
            compact.Summary==null,"compact budget includes voice detection, segmentation and speaker weights");
        var normal=Balanced(gpu);
        check(normal.Summary!=null && normal.FitStorage(2_000_000_000).Summary==null &&
            normal.FitStorage(700_000_000).Speech.Name=="ggml-base.bin" &&
            normal.FitStorage(650_000_000).Blocker!=null &&
            normal.FitStorage(2_000_000_000,installedSummary:normal.Summary)==normal,
            "free disk budget includes working space and reuses existing weights");
        check(Balanced(cpu).Summary==null && PcPlan.Choose(cpu,16,8,true,LanguageGroup.Mixed,Priority.Meetings).Summary!=null,
            "CPU defaults to fast local excerpts with opt-in AI summaries");
        check(Balanced(cpu,avx:false).Blocker?.Contains("AVX2")==true &&
            Balanced(cpu,ram:.9).Blocker?.Contains("RAM")==true && Balanced(cpu,ram:2).Blocker==null,
            "PC guide flags unsupported runtime or critically low memory before review");
        var tinySlow=PcPlan.Choose(gpu,16,8,true,LanguageGroup.Mixed,Priority.Balanced,"ggml-tiny.bin",1.1);
        check(tinySlow.Speech.Name=="ggml-tiny.bin" && tinySlow.Reason.Contains("test again"),
            "a slow Tiny benchmark does not promote a heavier Whisper model");

        var french=Balanced(gpu,LanguageGroup.European);
        check(french.Language(LanguageGroup.European," FR ")=="fr" &&
            french.Language(LanguageGroup.European,"ja")=="auto" && french.Language(LanguageGroup.English,"ja")=="en" &&
            Balanced(cpu,LanguageGroup.European).Language(LanguageGroup.European,"fr")=="auto",
            "preserve a compatible language override but never promise a language lock on Parakeet");
        bool covered=true;
        foreach(var priority in Enum.GetValues<Priority>())
        foreach(var language in Enum.GetValues<LanguageGroup>())
        foreach(var installed in SpeechChoice.All.Concat(SpeechChoice.Retired))
        foreach(var speed in new[]{.1,.9})
        foreach(var device in new[]{cpu,gpu})
        {
            var model=PcPlan.Choose(device,16,8,true,language,priority,installed.Name,speed).Speech;
            if(model.Bundle==MeetingBundle.Cohere ? language!=LanguageGroup.English : model.Bundle==MeetingBundle.Tiny ? language!=LanguageGroup.English :
                model.Whisper==null ? language==LanguageGroup.Mixed :
                SpeechLanguage.EnglishOnly(model.Name) && language!=LanguageGroup.English) covered=false;
        }
        check(covered,"all priorities preserve requested language coverage across active models and timing results");
        PcPlan Detailed(ulong available)=>PcPlan.Choose(gpu with {Available=available},24,16,true,LanguageGroup.Mixed,Priority.Meetings);
        check(Detailed(14_000_000_000).Summary==LocalSummary.Downloads[11] &&
            Detailed(6_000_000_000).Summary==LocalSummary.Downloads[7] &&
            Detailed(3_000_000_000).Summary==LocalSummary.Downloads[0] && Detailed(2_000_000_000).Summary==null,
            "GPU recommendations preserve tier minimums plus at least 1 GB of headroom beyond the file");

        var tinyDisk=normal.FitStorage(700_000_000,installedSummary:normal.Summary);
        check(tinyDisk is {Blocker:null,Summary:null} && tinyDisk.Speech.Name=="ggml-base.bin" &&
            tinyDisk.RequiredBytes(null,normal.Summary)<=700_000_000 &&
            normal.FitStorage(730_000_000).Speech.Name=="ggml-base.bin",
            "partial reuse does not mask space needed by replacement speech weights");
        check(normal.FitStorage(550_000_000,normal.Speech.Name,normal.Summary)==normal &&
            normal.FitStorage(550_000_000,installedSummary:normal.Summary).Blocker!=null &&
            normal.FitStorage(0,normal.Speech.Name,normal.Summary).Blocker!=null,
            "even cached weights require working space and infeasible setups do not proceed");
        var timing=new SpeechTiming(10,24,1,"clip");
        var comparison=timing.Compare("CPU",timing with {Repeat=.5},"GPU");
        check(timing.Cost==.1 && timing.Describe("CPU",1,null).Contains("reload") && comparison?.Contains("GPU")==true &&
            timing.Compare("CPU",timing with {Sample="other"},"GPU")==null && timing.Compare("CPU",timing,"CPU")==null,
            "repeat speed excludes reload and first pass, comparisons require the same clip and a different engine");
    }

    internal static void Apply(bool quick=false)
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var app=new App {ResourcesOnly=true};
            app.InitializeComponent();
#pragma warning disable WPF0001
            app.ThemeMode=ThemeMode.Light;
#pragma warning restore WPF0001
            var window=new MainWindow(true);
            var frame=new DispatcherFrame();
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            object? Field(string name)=>typeof(MainWindow).GetField(name,flags)!.GetValue(window);
            static void Click(System.Windows.Controls.Button button)
            {
                if(!button.IsEnabled) throw new Exception($"Disabled {button.Name}");
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            window.Dispatcher.InvokeAsync(async ()=>
            {
                var root=Directory.CreateTempSubdirectory("PcGuide-");
                var model=ModelFile.Speech[4];
                string copy=Path.Combine(root.FullName,model.Name);
                try
                {
                    File.Copy(Path.Combine(".local-build/pc-guide-models",model.Name),copy);
                    var settings=(MainWindow.UserSettings)Field("_settings")!;
                    settings.ModelFolder=root.FullName;
                    settings.Device="cpu";
                    settings.Speech=model.Name;
                    settings.Folder=root.FullName;
                    settings.CohereAsr=true;
                    settings.TourSeen=true;
                    window.SettingsNavButton.IsChecked=true;
                    Click(window.GoSpeechPanel);
                    window.HardwareGuide.IsExpanded=true;
                    window.PlanLanguage.SelectedIndex=0;
                    window.PlanGoal.SelectedIndex=3;
                    Click(window.ReviewPlan);
                    if(window.TourModel.SelectedItem is not SpeechChoice {Name:"ggml-base.bin"} ||
                        window.TourSummary.SelectedIndex!=1) throw new Exception("Unexpected models");
                    Click(window.TourNext);
                    await (Task)Field("_setupTask")!;
                    if(Field("_modelTask") is not Task load) throw new Exception("Setup failed "+window.TourNotice.Text);
                    await load;
                    if(!settings.Excerpts || settings.VoiceMode!=1 || settings.Parakeet || settings.QwenAsr || settings.CohereAsr ||
                        window.Tour.Visibility==Visibility.Visible || Field("_model") is not Whisper.net.WhisperFactory)
                        throw new Exception("Model apply failed "+window.DeviceStatus.Text);
                    await (Task)typeof(MainWindow).GetMethod("TimeSample",flags)!.Invoke(window,[Path.GetFullPath(WaveFour.Clip)])!;
                    if(!window.SpeedAdvice.Text.Contains("File test") || !window.SpeedAdvice.Text.Contains("Repeat") ||
                        !window.SpeedAdvice.Text.Contains("First pass") || !window.ReviewPlan.IsEnabled)
                        throw new Exception(window.SpeedAdvice.Text);
                    Console.WriteLine("PASS offline recommendation, review, apply and native file timing. "+window.SpeedAdvice.Text);
                    if(quick)
                    {
                        Click(window.QuickTest);
                        if(window.TestSpeed.IsEnabled || !window.QuickTest.IsEnabled || !Equals(window.QuickTest.Content,"Cancel test"))
                            throw new Exception("Quick check cancellation state");
                        await (Task)Field("_processing")!;
                        if(!window.SpeedAdvice.Text.Contains("21 words") || !window.TestSpeed.IsEnabled ||
                            !window.ReviewPlan.IsEnabled || window.SpeedAdvice.Text.Contains("Same clip") ||
                            !Equals(window.QuickTest.Content,"Quick test")) throw new Exception(window.SpeedAdvice.Text);
                        Console.WriteLine("PASS one-click English benchmark in PC guide. "+window.SpeedAdvice.Text);
                        var body=(FrameworkElement)window.Content;
                        ((System.Windows.Controls.Grid)body).Background=System.Windows.Media.Brushes.White;
                        var size=new Size(968,720);
                        body.Measure(size);
                        body.Arrange(new Rect(size));
                        body.UpdateLayout();
                        window.SettingsPage.ScrollToVerticalOffset(window.HardwareGuide.TranslatePoint(new Point(),window.SettingsPage).Y+window.SettingsPage.VerticalOffset-10);
                        body.UpdateLayout();
                        var image=new System.Windows.Media.Imaging.RenderTargetBitmap(968,720,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                        image.Render(body);
                        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                        using var file=File.Create(".local-build/p3-hardware.png");
                        png.Save(file);
                        Click(window.QuickTest);
                        Click(window.QuickTest);
                        await (Task)Field("_processing")!;
                        if(window.SpeedAdvice.Text!="Test cancelled." || !window.QuickTest.IsEnabled || !window.TestSpeed.IsEnabled)
                            throw new Exception("PC guide did not reset after cancellation");
                        Console.WriteLine("PASS quick test cancellation and recovery");
                    }
                }
                catch(Exception ex) { error=ex; }
                finally
                {
                    (Field("_model") as IDisposable)?.Dispose();
                    File.Delete(copy);
                    root.Delete();
                    frame.Continue=false;
                }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null) throw error;
    }

    internal static async Task Live()
    {
        var sample=Path.GetFullPath(".local-build/1-two-speakers-en.wav");
        SpeechTiming? previous=null;
        foreach(var model in ModelFile.Speech.Skip(4))
        {
            var path=Path.GetFullPath(Path.Combine(".local-build/pc-guide-models",model.Name));
            if(!await model.Valid(path,default)) throw new Exception("Invalid "+model.Name);
            using var factory=SpeechDevice.Load(path,SpeechDevice.Discover(true),"cpu",default).Model;
            var timing=await MainWindow.SampleSpeed(factory,sample,"auto",default);
            var comparison=timing.Compare(model.Name,previous,ModelFile.Speech[4].Name);
            Console.WriteLine(timing.Describe(model.Name,0,comparison));
            if(!double.IsFinite(timing.Cost) || timing.Cost<=0 || timing.First<=0 || timing.Seconds is <2 or >12 ||
                previous!=null && comparison==null) throw new Exception("Invalid sample or missing comparison");
            previous=timing;
            await Draft(factory,sample,model.Name);
        }
        using var parakeet=new ParakeetSpeech(Path.GetFullPath(".local-build/w3/Parakeet-v3-q4"));
        var cpu=await MainWindow.SampleSpeed(parakeet,sample,"auto",default);
        string? compared=cpu.Compare("Parakeet CPU",previous,ModelFile.Speech[5].Name);
        if(compared==null) throw new Exception("Mismatched sample across engines");
        Console.WriteLine(cpu.Describe("Parakeet CPU",0,compared));
        using var cancel=new CancellationTokenSource();
        try
        {
            await MainWindow.SampleSpeed(parakeet,sample,"auto",cancel.Token,cancel.Cancel);
            throw new Exception("Repeat pass should have been cancelled");
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested)
        {
            Console.WriteLine("PASS cancellation between passes");
        }
        await Draft(parakeet,sample,"Parakeet");
    }

    private static async Task Draft(IDisposable model,string sample,string name)
    {
        using var wav=new NAudio.Wave.WaveFileReader(sample);
        var ring=new CaptionAudio(wav.WaveFormat);
        var bytes=new byte[6*wav.WaveFormat.AverageBytesPerSecond];
        wav.ReadExactly(bytes);
        ring.Push(bytes,bytes.Length);
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var lines=new List<string>();
        try
        {
            await MainWindow.RunDraft(model,ring,"en",null,s=>{
                lines.Add(s);
                cancel.Cancel();
                return Task.CompletedTask;
            },TimeSpan.FromMilliseconds(30),cancel.Token);
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
        if(lines.Count!=1 || !lines[0].Contains("pencil",StringComparison.OrdinalIgnoreCase))
            throw new Exception($"{name} preview: {string.Join(" / ",lines)}");
        Console.WriteLine($"PASS {name} preview first phrase and cancel");
    }
}
