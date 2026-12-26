using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace WhisperWindows;

// Use window objects as keys. A native handle could be reused after a close.
// The session changes only app-owned top-level windows and never persists.
internal sealed class ScreenPrivacySession<T>(Func<bool> supported,Func<T,uint?> read,Func<T,uint,bool> write)
    where T : notnull
{
    private const uint Exclude=0x11;
    private readonly HashSet<T> seen=[];
    private readonly HashSet<T> failed=[];
    private readonly Dictionary<T,uint> restore=[];

    internal bool Requested { get; private set; }
    internal bool Unavailable { get; private set; }
    internal bool Warning=>Unavailable || failed.Count>0;

    internal string Status=>Unavailable
        ? "Screen privacy unavailable. Windows 10 version 2004 or later and desktop composition are required."
        : failed.Count>0
        ? Requested
            ? "Windows could not confirm exclusion for every app window. Content may be visible. Check your share preview."
            : "Windows could not restore sharing for every window. Close and reopen the affected windows or quit the app."
        : Requested
        ? "Requested for this session. Check your share preview. Some apps, pop-ups and dialogs may still show content."
        : "For this session. Check your share preview. Some apps, pop-ups and dialogs may still show content.";

    internal void Set(bool enabled)
    {
        Unavailable=enabled && !supported();
        Requested=enabled && !Unavailable;
        seen.Clear();
        failed.Clear();
        if(Requested) return;
        foreach(var (window,previous) in restore.ToArray())
        {
            var current=read(window);
            // Leave a subsequent independent change alone. If Windows can't
            // confirm restoration, keep the previous value for a manual retry.
            if(current==null || (current==Exclude && (!write(window,previous) || read(window)!=previous)))
                failed.Add(window);
            else
                restore.Remove(window);
        }
    }

    internal void Opened(T window)
    {
        if(!Requested || !seen.Add(window)) return;
        var current=read(window);
        if(current==Exclude) return;
        // Never replace an unknown policy or claim success on write alone.
        if(current is not (0 or 1) || !write(window,Exclude))
        {
            failed.Add(window);
            return;
        }
        restore[window]=current.Value;
        if(read(window)!=Exclude) failed.Add(window);
    }

    internal void Closed(T window)
    {
        seen.Remove(window);
        failed.Remove(window);
        restore.Remove(window);
    }
}

internal static class ScreenPrivacy
{
    // Older Windows interprets 0x11 as WDA_MONITOR. Do not silently downgrade.
    internal static bool Supported()=>OperatingSystem.IsWindowsVersionAtLeast(10,0,19041) &&
        DwmIsCompositionEnabled(out var enabled)>=0 && enabled;

    internal static uint? Read(Window window)=>
        GetWindowDisplayAffinity(new WindowInteropHelper(window).Handle,out var value) ? value : null;

    internal static bool Write(Window window,uint value)=>
        SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle,value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled(out bool enabled);
    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(nint hwnd,out uint affinity);
    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint hwnd,uint affinity);
}

public partial class MainWindow
{
    private ScreenPrivacySession<Window>? _screenPrivacy;

    private void ScreenPrivacy_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || sender is not ToggleButton button) return;
        _screenPrivacy??=new(ScreenPrivacy.Supported,ScreenPrivacy.Read,ScreenPrivacy.Write);
        _screenPrivacy.Set(button.IsChecked==true);
        ScreenPrivacyToggle.IsChecked=_screenPrivacy.Requested;
        // The dictation overlay is constructed once, often long before its
        // first native handle exists. Do not force a handle just for privacy.
        _overlay.SourceInitialized-=PrivacyOverlayReady;
        if(_screenPrivacy.Requested)
        {
            _overlay.SourceInitialized+=PrivacyOverlayReady;
            foreach(Window window in System.Windows.Application.Current.Windows)
                if(window.Dispatcher==Dispatcher && new WindowInteropHelper(window).Handle!=0)
                    TrackPrivacyWindow(window);
        }
        ShowPrivacyStatus(true);
    }

    private void PrivacyOverlayReady(object? sender,EventArgs e)=>PrivacyWindowReady(_overlay);

    internal void PrivacyWindowReady(Window window)
    {
        if(_screenPrivacy is not {Requested:true} || _closing) return;
        bool previousWarning=_screenPrivacy.Warning;
        TrackPrivacyWindow(window);
        ShowPrivacyStatus(!previousWarning);
    }

    private void TrackPrivacyWindow(Window window)
    {
        window.Closed-=PrivacyWindowClosed;
        window.Closed+=PrivacyWindowClosed;
        _screenPrivacy!.Opened(window);
    }

    private void PrivacyWindowClosed(object? sender,EventArgs e)
    {
        if(sender is not Window window || _screenPrivacy==null) return;
        window.Closed-=PrivacyWindowClosed;
        _screenPrivacy.Closed(window);
        if(!_closing) ShowPrivacyStatus(false);
    }

    private void ShowPrivacyStatus(bool notify)
    {
        var session=_screenPrivacy!;
        ScreenPrivacyToggle.Tag=session.Warning ? "Warning" : null;
        ScreenPrivacyStatus.Text=session.Status;
        if(!notify || !session.Warning || _layoutOnly) return;
        // New captions or a reader can fail after the main window is hidden.
        // Keep this notification free of titles, note text and filenames.
        try { _tray.ShowBalloonTip(5000,"Check screen privacy",session.Status,System.Windows.Forms.ToolTipIcon.Warning); }
        catch(System.ComponentModel.Win32Exception) { }
    }
}

// Apply before the first render. The initial click covers already open
// windows, including ones hidden to the tray.
public partial class ReadingWindow
{
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (System.Windows.Application.Current?.MainWindow as MainWindow)?.PrivacyWindowReady(this);
    }
}

public partial class CaptionWindow
{
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (System.Windows.Application.Current?.MainWindow as MainWindow)?.PrivacyWindowReady(this);
    }
}

public partial class MeetingIndicator
{
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (System.Windows.Application.Current?.MainWindow as MainWindow)?.PrivacyWindowReady(this);
    }
}
