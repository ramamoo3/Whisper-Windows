using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace WhisperWindows;

internal sealed record BarPlacement(string Monitor,double X,double Y)
{
    internal static System.Drawing.Point Position(System.Drawing.Rectangle area,int width,int height,double scale,BarPlacement? saved)
    {
        int dx=Math.Max(0,area.Width-width),dy=Math.Max(0,area.Height-height);
        int left=saved==null ? dx/2 : (int)Math.Round(dx*Math.Clamp(saved.X,0,1));
        int top=saved==null ? Math.Max(0,dy-(int)Math.Round(20*scale)) : (int)Math.Round(dy*Math.Clamp(saved.Y,0,1));
        return new(area.Left+left,area.Top+top);
    }
}

public partial class MeetingIndicator : Window
{
    private readonly Action _stop;
    private bool _finished;
    private bool _processing;
    private string? _savedFolder;

    internal void Processing(string stage,string detail)
    {
        _processing=true;
        CaptionButton.Visibility=Stop.Visibility=Halo.Visibility=RedDot.Visibility=Visibility.Collapsed;
        StageIcon.Visibility=MeetingArt.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Stage.Text=stage;
        Clock.Text=detail;
        Clock.FontSize=12;
        Title=stage+" · "+detail;
    }

    internal void Saved(string path,string result)
    {
        Processing(result,"Meeting · Library");
        MeetingArt.Visibility=Visibility.Collapsed;
        LightHost.Width=28;
        StageIcon.Text="\uE73E";
        StageIcon.Visibility=OpenSaved.Visibility=Visibility.Visible;
        _savedFolder=System.IO.Path.GetDirectoryName(path);
        OpenSaved.ToolTip=_savedFolder;
    }

    private void OpenSaved_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            if(string.IsNullOrEmpty(_savedFolder)) { Clock.Text="Folder unavailable"; return; }
            LocalSummary.CheckPath(_savedFolder, allowCloud: true);
            var full = System.IO.Path.GetFullPath(_savedFolder);
            if(!System.IO.Directory.Exists(full)) { Clock.Text="Folder unavailable"; return; }
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe"){UseShellExecute=false};
            psi.ArgumentList.Add(full);
            using var process=System.Diagnostics.Process.Start(psi);
        }
        catch(Exception ex) when(ex is System.IO.IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { Clock.Text="Folder unavailable"; }
    }

    internal MeetingIndicator(Action stop)
    {
        _stop = stop;
        InitializeComponent();
        if (SystemParameters.HighContrast)
        {
            Stop.Foreground = System.Windows.SystemColors.ControlTextBrush;
            Stop.Background = System.Windows.SystemColors.ControlBrush;
            Stop.BorderBrush = System.Windows.SystemColors.ControlTextBrush;
            Shadow.Visibility = Visibility.Collapsed;
            Surface.Background = System.Windows.SystemColors.WindowBrush;
            Surface.BorderBrush = System.Windows.SystemColors.WindowTextBrush;
            Foreground = System.Windows.SystemColors.WindowTextBrush;
        }
    }

    internal void WarnSilent(bool silent,int secondsLeft=0)
    {
        if(!_processing) Stage.Text=secondsLeft is >0 and <=60 ? $"Stopping in {secondsLeft}s" : silent ? "Check mic · REC" : "Recording meeting";
    }

    internal void SetTime(string time)
    {
        Clock.Text = time;
        Title = "Recording meeting · " + time;
    }

    internal Action<BarPlacement>? Moved { get; set; }

    internal void Place(BarPlacement? saved=null)
    {
        var screens=System.Windows.Forms.Screen.AllScreens;
        var screen=screens.FirstOrDefault(s=>s.DeviceName==saved?.Monitor);
        if(screen==null) saved=null;
        screen??=System.Windows.Forms.Screen.PrimaryScreen ?? (screens.Length>0 ? screens[0] : null);
        if(screen==null) return;
        var work=screen.WorkingArea;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        const uint flags=0x0015;
        SetWindowPos(handle,IntPtr.Zero,work.Left,work.Top,0,0,flags);
        var scale=GetDpiForWindow(handle)/96d;
        var point=BarPlacement.Position(work,(int)Math.Round(Width*scale),(int)Math.Round(Height*scale),scale,saved);
        SetWindowPos(handle,IntPtr.Zero,point.X,point.Y,0,0,flags);
    }

    private void Drag(object sender,MouseButtonEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed) return;
        DragMove();
        if(_finished || !IsVisible) return;
        var handle=new WindowInteropHelper(this).Handle;
        if(!GetWindowRect(handle,out var rect)) return;
        var screen=System.Windows.Forms.Screen.FromHandle(handle);
        var area=screen.WorkingArea;
        double x=(rect.Left-area.Left)/(double)Math.Max(1,area.Width-(rect.Right-rect.Left));
        double y=(rect.Top-area.Top)/(double)Math.Max(1,area.Height-(rect.Bottom-rect.Top));
        Moved?.Invoke(new(screen.DeviceName,Math.Clamp(x,0,1),Math.Clamp(y,0,1)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle,out WindowRect rect);

    internal Action? ToggleCaptions { get; set; }
    private void Caption_Click(object sender,RoutedEventArgs e)
    {
        if(!_processing) ToggleCaptions?.Invoke();
    }

    internal void PlaceCaptions(Window panel)
    {
        var handle=new WindowInteropHelper(this).Handle;
        if(!GetWindowRect(handle,out var rect)) return;
        var screen=System.Windows.Forms.Screen.FromHandle(handle);
        var dpi=GetDpiForWindow(handle)/96d;
        var area=screen.WorkingArea;
        var bounds=CaptionHistory.Position(area,System.Drawing.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom),panel.Width,panel.Height,dpi);
        var target=new WindowInteropHelper(panel).EnsureHandle();
        SetWindowPos(target,IntPtr.Zero,bounds.Left,bounds.Top,bounds.Width,bounds.Height,0x0014);
    }

    private void Stop_Click(object sender,RoutedEventArgs e) { if(!_processing) _stop(); }

    // Closing just the indicator would leave an invisible recording running.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_finished) e.Cancel = true;
    }

    internal void Finish()
    {
        _finished = true;
        Close();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window,IntPtr after,
        int x,int y,int width,int height,uint flags);
}
