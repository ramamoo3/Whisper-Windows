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
            check(recording<300 && height<=56 && warned>recording && bar.Width==recording,
                $"floating bar wraps its recording controls and warnings ({recording}x{height}, {warned} with a warning)");

            bar.Processing("Finding speakers","4%");
            double first=bar.Width;
            bar.Processing("Finding speakers","100%");
            double wide=bar.Width;
            bar.Processing("Finding speakers","5%");
            check(wide<230 && wide>=first && bar.Width==wide && bar.Height==height && bar.Ring.Visibility==Visibility.Visible &&
                bar.StageIcon.Visibility!=Visibility.Visible,$"progress fits in a smaller bar that keeps still ({first} to {wide})");
            bar.Processing("Transcribing","Recording stopped");
            check(bar.Ring.Visibility!=Visibility.Visible && bar.StageIcon.Visibility==Visibility.Visible,"progress without a percentage shows an icon");
            bar.Saved(Path.GetFullPath("example.md"),"Summary saved");
            bar.OfferNote(()=>{});
            check(bar.Width<310 && bar.Detail.Visibility!=Visibility.Visible && bar.OpenNote.Visibility==Visibility.Visible,
                $"saved bar shows the result and its two actions ({bar.Width})");
        }
        finally { bar.Finish(); }

        var screen=System.Windows.Forms.Screen.PrimaryScreen!;
        var area=screen.WorkingArea;
        foreach(var (name,at) in new (string,BarPlacement?)[]{("centered",null),("right edge",new(screen.DeviceName,1,.5)),
            ("left edge",new(screen.DeviceName,0,1)),("top",new(screen.DeviceName,.5,0))})
        {
            bar=new MeetingIndicator(()=>{});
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
                bar.Processing("Transcribing","45%");
                var small=Where();
                check(Anchored(before) && Anchored(open) && row && closed.Equals(before) && Anchored(small) &&
                    small.Right-small.Left<before.Right-before.Left && Math.Abs(small.Top-before.Top)<=1,$"floating bar stays put when it resizes, {name}");
            }
            finally { bar.Finish(); }
        }
    }
}
