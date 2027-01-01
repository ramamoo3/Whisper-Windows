using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DockPanel = System.Windows.Controls.DockPanel;
using Dock = System.Windows.Controls.Dock;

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
    private readonly MeetingAnnotations _notes=new();
    private readonly Func<TimeSpan> _elapsed;
    private TimeSpan? _typingAt;

    internal void Processing(string stage,string detail)
    {
        SetEditor(false);
        if(!_processing || Stage.Text!=stage) _stageWidth=0;
        _processing=true;
        MarkButton.Visibility=NoteButton.Visibility=Visibility.Collapsed;
        CaptionButton.Visibility=Stop.Visibility=Halo.Visibility=RedDot.Visibility=Clock.Visibility=Visibility.Collapsed;
        Stage.Visibility=Detail.Visibility=Visibility.Visible;
        Stage.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        Stage.Text=stage;
        Detail.Text=detail;
        _progress=detail.EndsWith('%') && double.TryParse(detail[..^1],System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture,out double percent) ? Math.Clamp(percent/100,0,1) : null;
        ShowStageIcon();
        Title=stage+" · "+detail;
        Fit();
    }

    private double? _progress;
    private void ShowStageIcon()
    {
        bool art=MeetingArt.Visibility==Visibility.Visible,ring=_processing && !art && _progress!=null;
        StageIcon.Visibility=_processing && !art && !ring ? Visibility.Visible : Visibility.Collapsed;
        Ring.Visibility=ring ? Visibility.Visible : Visibility.Collapsed;
        // Dash lengths are multiples of the stroke thickness.
        double around=Math.PI*(Ring.Width-RingFill.StrokeThickness)/RingFill.StrokeThickness;
        if(ring) RingFill.StrokeDashArray=new([around*_progress!.Value,around*2]);
    }

    internal void Saved(string path,string result)
    {
        Processing(result,_memo?"Memo · Library":"Meeting · Library");
        Detail.Visibility=MeetingArt.Visibility=Visibility.Collapsed;
        LightHost.Width=24;
        StageIcon.Text="\uE73E";
        ShowStageIcon();
        OpenSaved.Visibility=Visibility.Visible;
        _savedFolder=System.IO.Path.GetDirectoryName(path);
        OpenSaved.ToolTip="Open folder · "+_savedFolder;
        _stageWidth=0;
        Fit();
    }

    private Action? _readNote;
    internal void OfferNote(Action readNote)
    {
        _readNote=readNote;
        OpenNote.Visibility=Visibility.Visible;
        Fit();
    }
    private void FolderProblem()
    {
        Detail.Text="Folder unavailable";
        Detail.Visibility=Visibility.Visible;
        Fit();
    }
    private void OpenNote_Click(object sender,RoutedEventArgs e)=>_readNote?.Invoke();

    private void OpenSaved_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            if(string.IsNullOrEmpty(_savedFolder)) { FolderProblem(); return; }
            LocalSummary.CheckPath(_savedFolder, allowCloud: true);
            var full = System.IO.Path.GetFullPath(_savedFolder);
            if(!System.IO.Directory.Exists(full)) { FolderProblem(); return; }
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe"){UseShellExecute=false};
            psi.ArgumentList.Add(full);
            using var process=System.Diagnostics.Process.Start(psi);
        }
        catch(Exception ex) when(ex is System.IO.IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { FolderProblem(); }
    }

    private readonly bool _memo;
    private string RecordingLabel=>_memo?"Memo · Mic only":"Recording meeting";
    internal MeetingIndicator(Action stop,Func<TimeSpan>? elapsed=null,bool memo=false)
    {
        _stop = stop;
        _elapsed=elapsed??(()=>TimeSpan.Zero);
        InitializeComponent();
        _memo=memo;
        Title=Stage.Text=RecordingLabel;
        Stage.Visibility=memo ? Visibility.Visible : Visibility.Collapsed;
        if (SystemParameters.HighContrast)
        {
            Stop.Foreground = System.Windows.SystemColors.ControlTextBrush;
            Stop.Background = System.Windows.SystemColors.ControlBrush;
            Stop.BorderBrush = System.Windows.SystemColors.ControlTextBrush;
            Shadow.Visibility = Visibility.Collapsed;
            Surface.Background = System.Windows.SystemColors.WindowBrush;
            Surface.BorderBrush = System.Windows.SystemColors.WindowTextBrush;
            NoteInput.Background = System.Windows.SystemColors.WindowBrush;
            NoteInput.BorderBrush = System.Windows.SystemColors.WindowTextBrush;
            RingFill.Stroke = System.Windows.SystemColors.HighlightBrush;
            Foreground = System.Windows.SystemColors.WindowTextBrush;
        }
        StateChanged+=(_,_)=>Fit();
        Fit();
    }

    private void Mark_Click(object sender,RoutedEventArgs e)
    {
        if(_processing) return;
        _notes.Mark(_elapsed());
        UpdateNotes();
    }

    private void Note_Click(object sender,RoutedEventArgs e)
    {
        if(!_processing) SetEditor(Editor.Visibility!=Visibility.Visible);
    }

    private void SetEditor(bool open)
    {
        if(open==(Editor.Visibility==Visibility.Visible)) return;
        // Open toward available space and keep the recording controls under
        // the pointer. The monitor work area and Win32 bounds are in pixels.
        var handle=new WindowInteropHelper(this).Handle;
        if(open && handle!=IntPtr.Zero && GetWindowRect(handle,out var rect))
            DockPanel.SetDock(Editor,rect.Top-System.Windows.Forms.Screen.FromHandle(handle).WorkingArea.Top>=
                Editor.Height*_barScale*GetDpiForWindow(handle)/96d ? Dock.Top : Dock.Bottom);
        Editor.Visibility=open ? Visibility.Visible : Visibility.Collapsed;
        Fit();
        NoteButton.ToolTip=open ? "Hide notes (Esc)" : "Write a timestamped note";
        if(open) NoteInput.Focus();
        else if(NoteInput.IsKeyboardFocused) NoteButton.Focus();
    }

    private void Note_Changed(object sender,System.Windows.Controls.TextChangedEventArgs e)
    {
        AddNote.IsEnabled=!string.IsNullOrWhiteSpace(NoteInput.Text);
        if(AddNote.IsEnabled) _typingAt??=_elapsed();
        else _typingAt=null;
    }

    private void Note_KeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key==Key.Enter) SaveEntry();
        else if(e.Key==Key.Escape) SetEditor(false);
        else return;
        e.Handled=true;
    }

    private void SaveEntry()
    {
        if(_processing || !_typingAt.HasValue) return;
        _notes.Add(_typingAt.Value,NoteInput.Text);
        NoteInput.Clear();
        UpdateNotes();
    }

    private void AddNote_Click(object sender,RoutedEventArgs e)
    {
        SaveEntry();
        NoteInput.Focus();
    }

    private void UndoNote_Click(object sender,RoutedEventArgs e)
    {
        if(_processing) return;
        _notes.Undo();
        UpdateNotes();
        NoteInput.Focus();
    }

    internal Action<MeetingAnnotations.Item[]>? AnnotationsChanged {get;init;}
    private void UpdateNotes()
    {
        AnnotationsChanged?.Invoke(_notes.Snapshot());
        NoteCount.Text=_notes.Count==0 ? "" : _notes.Count>99 ? " 99+" : " "+_notes.Count;
        System.Windows.Automation.AutomationProperties.SetName(NoteButton,$"Toggle personal notes, {_notes.Count} saved on stop");
        LastNote.Text=_notes.Count==0 ? "Enter to add · Esc to hide" : _notes.Last;
        UndoNote.Visibility=_notes.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        Fit();
    }

    internal string PersonalNotes()
    {
        // Capture unfinished text on shortcut, device failure and auto-stop.
        SaveEntry();
        return _notes.Markdown();
    }

    internal void Warn(string? problem,int secondsLeft=0)
    {
        if(_processing) return;
        string? notice=secondsLeft is >0 and <=60 ? $"Stopping in {secondsLeft}s" : problem;
        if(Stage.Text==(notice ?? RecordingLabel)) return;
        Stage.Text=notice ?? RecordingLabel;
        Stage.Visibility=notice!=null || _memo ? Visibility.Visible : Visibility.Collapsed;
        if(notice==null || SystemParameters.HighContrast) Stage.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        else Stage.Foreground=FeedbackPalette.Paint(0xffcf86);
        Fit();
    }

    internal void SetTime(string time)
    {
        bool resize=Clock.Text.Length!=time.Length;
        Clock.Text = time;
        if(resize) Fit();
        Title = RecordingLabel+" · " + time;
    }

    internal Action<BarPlacement>? Moved { get; set; }

    internal void Place(BarPlacement? saved=null)
    {
        var screens=System.Windows.Forms.Screen.AllScreens;
        var screen=screens.FirstOrDefault(s=>s.DeviceName==saved?.Monitor);
        if(screen==null) saved=null;
        _anchor=saved;
        screen??=System.Windows.Forms.Screen.PrimaryScreen ?? (screens.Length>0 ? screens[0] : null);
        if(screen==null) return;
        var work=screen.WorkingArea;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        SetWindowPos(handle,IntPtr.Zero,work.Left,work.Top,0,0,0x0015);
        Fit();
    }

    private BarPlacement? _anchor;
    private bool _dragging;
    private double _stageWidth;
    private double OpenHeight=>Editor.Visibility==Visibility.Visible ? Editor.Height*_barScale : 0;
    private double _barScale=1;

    // 1 is the normal size. Everything in the bar grows together, including an open note editor.
    internal double BarScale
    {
        get=>_barScale;
        set
        {
            if(_barScale==value || Content is not FrameworkElement content) return;
            _barScale=value;
            content.LayoutTransform=new System.Windows.Media.ScaleTransform(value,value);
            _stageWidth=0;
            Fit();
        }
    }

    // Wrap the bar around what it shows. It grows from wherever it was put:
    // centered bars stay centered and bars against an edge stay there.
    private void Fit()
    {
        if(_finished || WindowState==WindowState.Minimized || Content is not FrameworkElement content) return;
        content.UpdateLayout(); // Pass changes inside the bar up to its root first.
        content.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
        double width=Math.Ceiling(content.DesiredSize.Width),height=Math.Ceiling(content.DesiredSize.Height);
        content.InvalidateMeasure();
        // A percentage or turn count changes every second. Ignore small
        // differences within a stage so the edges don't twitch.
        if(_processing && width<_stageWidth && _stageWidth-width<=24*_barScale) width=_stageWidth;
        if(_processing) _stageWidth=width;
        var handle=new WindowInteropHelper(this).Handle;
        if(handle==IntPtr.Zero) { Width=width; Height=height; return; }
        double scale=GetDpiForWindow(handle)/96d;
        int w=(int)Math.Ceiling(width*scale),h=(int)Math.Ceiling(height*scale),open=(int)Math.Round(OpenHeight*scale);
        var area=System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var point=BarPlacement.Position(area,w,h-open,scale,_anchor);
        if(open>0 && DockPanel.GetDock(Editor)==Dock.Top) point.Y-=open;
        if(GetWindowRect(handle,out var now) && now.Right-now.Left==w && now.Bottom-now.Top==h &&
            (_dragging || now.Left==point.X && now.Top==point.Y)) return;
        SetWindowPos(handle,IntPtr.Zero,point.X,point.Y,w,h,_dragging ? 0x0016u : 0x0014u);
    }

    private void Drag(object sender,MouseButtonEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed) return;
        _dragging=true;
        try { DragMove(); }
        finally { _dragging=false; }
        if(_finished || !IsVisible) return;
        var handle=new WindowInteropHelper(this).Handle;
        if(!GetWindowRect(handle,out var rect)) return;
        var screen=System.Windows.Forms.Screen.FromHandle(handle);
        var area=screen.WorkingArea;
        // Remember where the bar itself is, without an open note editor.
        int open=(int)Math.Round(OpenHeight*GetDpiForWindow(handle)/96d);
        int top=rect.Top+(DockPanel.GetDock(Editor)==Dock.Top ? open : 0);
        double x=(rect.Left-area.Left)/(double)Math.Max(1,area.Width-(rect.Right-rect.Left));
        double y=(top-area.Top)/(double)Math.Max(1,area.Height-(rect.Bottom-rect.Top-open));
        _anchor=new(screen.DeviceName,Math.Clamp(x,0,1),Math.Clamp(y,0,1));
        Fit();
        Moved?.Invoke(_anchor);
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
