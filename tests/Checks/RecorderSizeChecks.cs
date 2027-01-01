using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WhisperWindows;

// The floating meeting bar wraps its content. It must stay where the user put it
// while its width and height change.
static class RecorderSizeChecks
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window,out Bounds bounds);

    internal static void Run(Action<bool,string> check)
    {
        Exception? failure=null;
        var results=new List<(bool Passed,string Name)>();
        var worker=new Thread(()=>
        {
            try { Exercise((passed,name)=>results.Add((passed,name))); }
            catch(Exception ex) { failure=ex; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        if(failure!=null) throw new Exception("Floating bar size",failure);
        foreach(var (passed,name) in results) check(passed,name);
    }

    private static readonly double[] Sizes=[MainWindow.SmallestBar/100d,1,MainWindow.LargestBar/100d];

    // Plays the real dictation bar, as Show on screen does, and measures its window.
    private static void Dictation(Action<bool,string> check)
    {
        var area=System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        foreach(var style in new[]{OverlayStyle.Studio,OverlayStyle.Frosted})
        {
            var bar=new RecordingOverlay{StylePreset=style}; // As the app does before showing it.
            try
            {
                Bounds Settled(double size)
                {
                    bar.BarScale=size;
                    bar.PreviewLive(style,OverlayPosition.BottomCenter);
                    // The bar grows into place. Wait until it has kept still, however busy the PC is.
                    var window=new WindowInteropHelper(bar).Handle;
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
                    Bounds now=default;
                    int still=0,ticks=0;
                    timer.Tick+=(_,_)=>{
                        GetWindowRect(window,out var next);
                        still=next.Equals(now) ? still+1 : 0;
                        now=next;
                        if(++ticks>=6 && still>=3 || ticks>=36) { timer.Stop(); frame.Continue=false; }
                    };
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    return now;
                }
                var (width,height,_)=RecordingOverlay.DimensionsFor(style);
                var normal=Settled(1);
                double dpi=(normal.Right-normal.Left)/width;
                bool all=true;
                string measured=$"{normal.Right-normal.Left}x{normal.Bottom-normal.Top}";
                foreach(var size in Sizes)
                {
                    var now=Settled(size);
                    measured+=$", {size*100}%: {now.Right-now.Left}x{now.Bottom-now.Top} at {now.Left},{now.Top}";
                    all&=Math.Abs(now.Right-now.Left-width*size*dpi)<=1 && Math.Abs(now.Bottom-now.Top-height*size*dpi)<=1 &&
                        Math.Abs(now.Left+now.Right-area.Left-area.Right)<=2 && now.Bottom<area.Bottom && now.Top>area.Top;
                }
                // Dragging the slider resizes the bar that is already playing.
                bool playing=bar.Sampling;
                bar.BarScale=1;
                GetWindowRect(new WindowInteropHelper(bar).Handle,out var live);
                check(all && dpi>=1 && playing && live.Equals(normal),$"dictation bar follows the size setting, {style} ({measured}, playing {playing}, live {live.Right-live.Left}x{live.Bottom-live.Top})");
            }
            finally { bar.Close(); }
        }
    }

    private static void Exercise(Action<bool,string> check)
    {
        var bar=new MeetingIndicator(()=>{});
        try
        {
            bar.SetTime("00:12:03");
            double recording=bar.Width,height=bar.Height;
            bar.Warn("PC audio lost");
            double warned=bar.Width;
            bar.Warn(null);
            check(recording<320 && height<=58 && warned>recording && bar.Width==recording,
                $"floating bar wraps its recording controls and warnings ({recording}x{height}, {warned} with a warning)");

            bar.Processing("Finding speakers","4%");
            double first=bar.Width;
            bar.Processing("Finding speakers","100%");
            double wide=bar.Width;
            bar.Processing("Finding speakers","5%");
            check(wide<250 && wide>=first && bar.Width==wide && bar.Height==height && bar.Ring.Visibility==Visibility.Visible &&
                bar.StageIcon.Visibility!=Visibility.Visible,$"progress fits in a smaller bar that keeps still ({first} to {wide})");
            bar.Processing("Transcribing","Recording stopped");
            check(bar.Ring.Visibility!=Visibility.Visible && bar.StageIcon.Visibility==Visibility.Visible,"progress without a percentage shows an icon");
            bar.Saved(Path.GetFullPath("example.md"),"Summary saved");
            bar.OfferNote(()=>{});
            check(bar.Width<330 && bar.Detail.Visibility!=Visibility.Visible && bar.OpenNote.Visibility==Visibility.Visible,
                $"saved bar shows the result and its two actions ({bar.Width})");
        }
        finally { bar.Finish(); }

        foreach(var size in Sizes)
        {
            bar=new MeetingIndicator(()=>{}) {BarScale=size};
            try
            {
                bar.SetTime("00:12:03");
                bar.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
                double width=bar.Width,height=bar.Height;
                bar.BarScale=1;
                check(Math.Abs(width-bar.Width*size)<=size+1 && Math.Abs(height-bar.Height*size)<=size+1,
                    $"recording bar at {size*100}% keeps its shape ({width}x{height})");
            }
            finally { bar.Finish(); }
        }
        Dictation(check);

        var screen=System.Windows.Forms.Screen.PrimaryScreen!;
        var area=screen.WorkingArea;
        foreach(var size in Sizes)
        foreach(var (name,at) in new (string,BarPlacement?)[]{("centered",null),("right edge",new(screen.DeviceName,1,.5)),
            ("left edge",new(screen.DeviceName,0,1)),("top",new(screen.DeviceName,.5,0))})
        {
            bar=new MeetingIndicator(()=>{}) {BarScale=size};
            try
            {
                Bounds Where()
                {
                    GetWindowRect(new WindowInteropHelper(bar).Handle,out var now);
                    return now;
                }
                bar.Place(at);
                var before=Where();
                bool Anchored(Bounds now)=>(at==null || at.X==.5 ? Math.Abs(now.Left+now.Right-before.Left-before.Right)<=2 :
                    at.X==1 ? now.Right==area.Right : now.Left==area.Left) && now.Left>=area.Left && now.Right<=area.Right &&
                    now.Top>=area.Top && now.Bottom<=area.Bottom;
                bar.NoteButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var open=Where();
                bool upward=at is not {Y:0};
                bool row=upward ? Math.Abs(open.Bottom-before.Bottom)<=1 && open.Top<before.Top : Math.Abs(open.Top-before.Top)<=1 && open.Bottom>before.Bottom;
                bar.NoteButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                var closed=Where();
                bar.BarScale=size==1 ? 1.5 : 1;
                var resized=Where();
                bar.BarScale=size;
                check(Anchored(resized) && !resized.Equals(before) && Where().Equals(before),$"moving the slider keeps the bar in place, {name} at {size*100}%");
                bar.Processing("Transcribing","45%");
                var small=Where();
                check(Anchored(before) && Anchored(open) && row && closed.Equals(before) && Anchored(small) &&
                    small.Right-small.Left<before.Right-before.Left && Math.Abs(small.Top-before.Top)<=1,$"floating bar stays put when it resizes, {name} at {size*100}%");
            }
            finally { bar.Finish(); }
        }
    }
}
