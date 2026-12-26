using System.Reflection;
using System.Windows.Threading;
using WhisperWindows;

internal static class StandbyChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(!MainWindow.InViewport(-60,60,300) && !MainWindow.InViewport(300,60,300) &&
            !MainWindow.InViewport(100,0,300) && !MainWindow.InViewport(0,60,0),
            "offscreen and unmeasured previews do not request animation frames");
        check(MainWindow.InViewport(-59,60,300) && MainWindow.InViewport(299,60,300) &&
            MainWindow.InViewport(-10,600,300), "partially visible recording previews remain active");
        check(!MainWindow.AnimateActivity(false,true,true,true) &&
            !MainWindow.AnimateActivity(true,false,true,true) && !MainWindow.AnimateActivity(true,true,false,false),
            "reduced motion, idle or no visible artwork pauses rendering and PC level metering");
        check(MainWindow.AnimateActivity(true,true,false,true) && MainWindow.AnimateActivity(true,true,true,false),
            "visible floating recorder or title artwork can run independently");
    }

    // Drive the real WPF scheduler without opening a window, microphone or model.
    internal static void Hidden(MainWindow page)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=typeof(MainWindow);
        var state=type.GetField("_state",flags)!;
        var initial=state.GetValue(page);
        var refresh=type.GetMethod("RefreshAnimationState",flags)!;
        var timer=(DispatcherTimer)type.GetField("_animationClock",flags)!.GetValue(page)!;
        var floating=type.GetField("_floating",flags)!;
        var recorder=new MeetingIndicator(()=>{});
        int initialTheme=page.AnimationChoice.SelectedIndex;
        try
        {
            if(page.IsVisible || timer.IsEnabled) throw new Exception("Unexpected startup rendering");
            page.AnimationChoice.SelectedIndex=(int)FeedbackTheme.Aurora;
            floating.SetValue(page,recorder);
            foreach(string name in new[]{"Recording","Meeting","Processing","Ready"})
            {
                state.SetValue(page,Enum.Parse(state.FieldType,name));
                refresh.Invoke(page,null);
                type.GetMethod("PreviewIndicator",flags)!.Invoke(page,[false]);
                if(timer.IsEnabled) throw new Exception("Hidden feedback timer in "+name);
            }
            Console.WriteLine("PASS hidden window and recorder stop feedback across capture, processing and idle");
        }
        finally
        {
            floating.SetValue(page,null);
            recorder.Finish();
            state.SetValue(page,initial);
            page.AnimationChoice.SelectedIndex=initialTheme;
            refresh.Invoke(page,null);
        }
    }
}
