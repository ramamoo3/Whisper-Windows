using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using WhisperWindows;

// A first run from the tour to a transcript, with verified local Nano weights.
// The weights are hard links in a new disposable folder.
internal static class TourSetup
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
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.InvokeAsync(async ()=>
            {
                try { foreach(bool finish in new[]{true,false}) await FirstRun(installed,finish); }
                catch(Exception ex) { error=ex; }
                finally { frame.Continue=false; }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null) throw error;
    }

    private static async Task FirstRun(string installed,bool finish)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        string root=Path.GetFullPath(Path.Combine(".local-build","Tour-"+Guid.NewGuid().ToString("N")));
        var window=new MainWindow(true);
        object? Get(string name)=>typeof(MainWindow).GetField(name,flags)!.GetValue(window);
        void Click(System.Windows.Controls.Button button)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        try
        {
            foreach(var (sub,file) in MeetingBundle.Cohere.Files.Select(f=>(MeetingBundle.Cohere.Name,f)).Append(("",MeetingBundle.Vad)))
            {
                string from=Path.GetFullPath(Path.Combine(installed,sub,file.Name)),to=Path.Combine(root,sub,file.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if(!CreateHardLinkW(to,from,0)) throw new IOException("Missing fixture "+from);
            }
            var settings=(MainWindow.UserSettings)Get("_settings")!;
            settings.ModelFolder=settings.Folder=root;
            window.OpenTour();
            window.TourLanguages.SelectedValue="en";
            if(!window.TourPick.Text.Contains("Nano · already on this PC")) throw new Exception("Unexpected pick "+window.TourPick.Text);
            if(finish)
            {
                window.TourLanguages.SelectedValue="de";
                for(int i=0;i<MainWindow.ReadyStep;i++) Click(window.TourNext);
                if(!window.TourNotice.Text.Contains("German")) throw new Exception("Review "+window.TourNotice.Text);
                Click(window.TourNext);
                await (Task)Get("_setupTask")!;
            }
            else Click(window.SkipTour);
            if(Get("_modelTask") is not Task load) throw new Exception("Setup failed "+window.TourNotice.Text);
            await load;
            string language=finish ? "de" : "en";
            if(settings.Speech!=MeetingBundle.Cohere.Name || settings.CohereLanguage!=language || settings.Language!=language ||
                settings is not {TourSeen:true,Excerpts:true,CleanupLevel:1,MeetingSpeech:null,Summary:null,VoiceMode:0} ||
                window.Tour.Visibility==Visibility.Visible || Get("_model") is not ISpeechRecognizer recognizer)
                throw new Exception($"Setup saved {settings.Speech} {settings.CohereLanguage} {settings.Language}. {window.DeviceStatus.Text}");
            if(!finish)
            {
                await (Task)typeof(MainWindow).GetMethod("TimeSample",flags)!.Invoke(window,[Path.GetFullPath(".local-build/2-two-speakers-en.wav")])!;
                if(!window.SpeedAdvice.Text.Contains("File test")) throw new Exception(window.SpeedAdvice.Text);
            }
            Console.WriteLine($"PASS first run, {(finish ? "finished in German" : "skipped in English")}, ready with Nano and source excerpts");
        }
        finally
        {
            (Get("_model") as IDisposable)?.Dispose();
            window.Close();
            if(Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
