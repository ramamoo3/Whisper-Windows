using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using WhisperWindows;

internal static class ScreenPrivacyChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var values=new Dictionary<string,uint?>
        {
            ["main"]=0, ["reader"]=1, ["recorder"]=17, ["closed"]=0, ["unknown"]=null,
            ["denied"]=0, ["mismatch"]=0, ["retry"]=0, ["changed"]=0
        };
        var writes=new List<(string,uint)>();
        bool supported=false,denyRestore=true;
        var session=new ScreenPrivacySession<string>(()=>supported,key=>values[key],(key,affinity)=>
        {
            writes.Add((key,affinity));
            if(key=="denied" || (key=="retry" && affinity==0 && denyRestore)) return false;
            if(key!="mismatch") values[key]=affinity;
            return true;
        });
        session.Opened("main");
        check(!session.Requested && !session.Warning && writes.Count==0,"screen privacy starts off without changes");
        session.Set(true);
        session.Opened("main");
        check(session.Unavailable && !session.Requested && session.Warning && writes.Count==0,
            "unsupported systems do not downgrade screen privacy");
        supported=true;
        session.Set(true);
        foreach(var key in new[]{"main","reader","recorder","closed","main"}) session.Opened(key);
        check(session.Requested && !session.Warning && writes.SequenceEqual([("main",17u),("reader",17u),("closed",17u)]),
            "apply once per window and preserve pre-existing exclusions");
        session.Closed("closed");
        session.Opened("unknown");
        check(session.Warning && writes.Count==3,"unknown affinity is left untouched and reported");
        session.Closed("unknown");
        session.Opened("denied");
        session.Opened("denied");
        check(session.Warning && writes.Count==4 && values["main"]==17,"partial failure preserves other windows without polling");
        session.Closed("denied");
        session.Opened("mismatch");
        check(session.Warning,"verify capture exclusion after Windows accepts the request");
        session.Closed("mismatch");
        check(!session.Warning,"a closed window no longer affects capture status");
        session.Opened("changed");
        values["changed"]=1;
        session.Opened("retry");
        session.Set(false);
        check(values["main"]==0 && values["reader"]==1 && values["recorder"]==17 && values["changed"]==1 &&
            writes.Count(w=>w.Item1=="closed")==1,"restore original affinity without touching closed windows or unrelated changes");
        check(!session.Requested && session.Warning && values["retry"]==17,"failure to restore capture is visible");
        denyRestore=false;
        session.Set(true);
        session.Opened("retry");
        session.Set(false);
        check(!session.Warning && values["retry"]==0,"user can retry restoration without losing the original setting");
    }

    // Separate native check. Creates hidden handles only and never requests
    // access to the desktop image, a capture API or another process's windows.
    internal static void Live()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var app=new App {ResourcesOnly=true,ShutdownMode=ShutdownMode.OnExplicitShutdown};
            try
            {
                app.InitializeComponent();
                if(!ScreenPrivacy.Supported()) throw new PlatformNotSupportedException("Screen privacy needs DWM and Windows 10 2004 or later.");
                var main=new MainWindow(true);
                app.MainWindow=main;
                static void Expect(Window window,uint expected)
                {
                    new WindowInteropHelper(window).EnsureHandle();
                    if(window.IsVisible || ScreenPrivacy.Read(window)!=expected)
                        throw new Exception($"Unexpected display affinity on {window.GetType().Name}, expected {expected}");
                }
                void Toggle(bool enabled,bool quick=false)
                {
                    var control=quick ? main.PrivacyQuick : main.ScreenPrivacyToggle;
                    control.SetCurrentValue(ToggleButton.IsCheckedProperty,enabled);
                    control.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    main.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Loaded);
                    if(main.ScreenPrivacyToggle.IsChecked!=enabled || main.PrivacyQuick.IsChecked!=enabled ||
                        main.ScreenPrivacyToggle.Tag!=null || !Equals(main.PrivacyQuick.ToolTip,main.ScreenPrivacyStatus.Text))
                        throw new Exception(main.ScreenPrivacyStatus.Text);
                }
                var reader=new ReadingWindow();
                var overlay=app.Windows.OfType<RecordingOverlay>().Single();
                Expect(main,0);
                Expect(reader,0);
                Toggle(true);
                Expect(main,17);
                Expect(reader,17);
                var recorder=new MeetingIndicator(()=>{});
                Expect(recorder,17);
                var captions=new CaptionWindow {Owner=recorder};
                Expect(captions,17);
                Expect(overlay,17);
                reader.Close();
                Toggle(false,true);
                foreach(var window in new Window[]{main,recorder,captions,overlay}) Expect(window,0);
                var next=new ReadingWindow();
                Expect(next,0);
                Toggle(true,true);
                foreach(var window in new Window[]{main,next,recorder,captions,overlay}) Expect(window,17);
                Toggle(false);
                foreach(var window in new Window[]{main,next,recorder,captions,overlay}) Expect(window,0);
                Console.WriteLine("PASS native screen privacy for hidden main, reader, recorder, caption and dictation windows across two toggles");
            }
            catch(Exception ex) { error=ex; }
            finally { app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(error!=null) throw new Exception("Native screen privacy failed",error);
    }
}
