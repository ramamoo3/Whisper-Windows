using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace WhisperWindows;

internal enum OverlayResult { PasteSent, Copied, TranscriptReady, TooShort, NoSignal, NoSpeech }

public partial class RecordingOverlay : Window
{
    private const double EntranceSeconds = .185;
    private const double ResultSeconds = .75;
    private const double QuietDismissSeconds = .185;
    private const uint PositionFlags = 0x0014; // NOZORDER | NOACTIVATE

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _elapsed = new();
    private IntPtr _hwnd;
    private float _level;
    private double _displayLevel;
    private double _phaseStarted;
    private double _reveal;
    private double _entranceFrom;
    private double _dismissFrom;
    private double _dismissSeconds;
    private bool _crossfadeReadout;
    private NativeRect _anchor;
    private NativeRect _lastFrame;
    private int _lastSecond;
    private RibbonPhase _phase;

    public RecordingOverlay()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(_hwnd, -20).ToInt64();
        SetWindowLongPtr(_hwnd, -20, new IntPtr(style | 0x080000A0)); // NOACTIVATE | TOOLWINDOW | TRANSPARENT
        HwndSource.FromHwnd(_hwnd)?.AddHook(WindowProc);
        ApplyBackdrop();
    }

    internal bool FollowPointer {get;set;}
    internal bool Compact {get;set;}

    internal void ConfigureFrame()
    {
        Scene.Width=Compact ? 92 : 158;
        Scene.Height=Compact ? 34 : 40;
        int radius=Compact ? 13 : 16;
        Scene.Clip=new Media.RectangleGeometry(new Rect(0,0,Scene.Width,Scene.Height),radius,radius);
        Edge.CornerRadius=new CornerRadius(radius);
        Readouts.Margin=Compact ? new Thickness(0) : new Thickness(12,0,12,0);
        Signal.Visibility=Compact ? Visibility.Collapsed : Visibility.Visible;
        Ribbon.Margin=Compact ? new Thickness(3,1,3,1) : new Thickness(2,5,0,5);
        System.Windows.Controls.Grid.SetColumn(Ribbon,Compact ? 0 : 1);
        System.Windows.Controls.Grid.SetColumnSpan(Ribbon,Compact ? 3 : 1);
        System.Windows.Controls.Grid.SetColumn(Digits,Compact ? 0 : 2);
        System.Windows.Controls.Grid.SetColumnSpan(Digits,Compact ? 3 : 1);
        ReadoutWash.Visibility=Compact && !SystemParameters.HighContrast ? Visibility.Visible : Visibility.Collapsed;
        Time.FontSize=Compact ? 11 : 14;
        PreviousReadout.FontSize=Outcome.FontSize=Compact ? 11 : 12;
    }

    public void ShowRecording()
    {
        var wasVisible = IsVisible;
        new WindowInteropHelper(this).EnsureHandle();
        ConfigureFrame();
        if(!FollowPointer) AnchorToPrimary();
        if (!wasVisible)
        {
            _lastFrame = default;
            _reveal = 0;
        }
        _entranceFrom = _reveal;
        _elapsed.Restart();
        _silent=false;
        _level = 0;
        _displayLevel = 0;
        _lastSecond = -1;
        ChangePhase(RibbonPhase.Listening);
        Outcome.Visibility = Visibility.Collapsed;
        Outcome.Opacity = 1;
        PreviousReadout.Opacity = 0;
        _crossfadeReadout = false;
        Ribbon.Reset();
        Time.Visibility = Visibility.Visible;
        // Prime the small frame while hidden so the first visible frame cannot flash at full size.
        Refresh();
        if (!wasVisible)
        {
            Show();
            _lastFrame = default;
            Refresh();
        }
        Announce(Time, "Recording");
        _timer.Start();
    }

    public void ShowTranscribing()
    {
        if (_phase != RibbonPhase.Listening) return;
        ChangePhase(RibbonPhase.Processing);
        SwapReadout("Transcribing");
        Refresh();
        Announce(Outcome, "Transcribing");
    }

    internal void ShowResult(OverlayResult result)
    {
        if (!IsVisible) return;
        BeginDismiss(result is OverlayResult.PasteSent or OverlayResult.Copied ? ResultSeconds : 2.0);
        var (label, name) = result switch
        {
            OverlayResult.PasteSent => ("Done", "Paste sent"),
            OverlayResult.Copied => ("Copied", "Copied to clipboard"),
            OverlayResult.TooShort => ("Too short", "Hold the shortcut longer. Nothing copied."),
            OverlayResult.NoSignal => ("Check mic", "No microphone signal. Nothing copied."),
            OverlayResult.NoSpeech => ("No words", "No words recognized. Nothing copied."),
            _ => ("See recent", "Copy unconfirmed. Open Record, then Recent dictations to retry.")
        };
        SwapReadout(label);
        Refresh();
        Announce(Outcome, name);
    }

    public void SetInputLevel(float level) => _level = Math.Clamp(level, 0, 1);

    internal void DismissWithoutResult()
    {
        if (!IsVisible || _phase == RibbonPhase.Complete) return;
        _crossfadeReadout = false;
        PreviousReadout.Opacity = 0;
        BeginDismiss(QuietDismissSeconds);
        Refresh();
    }

    public void HideRecording()
    {
        _timer.Stop();
        if (IsVisible) Hide();
    }

    private void Refresh()
    {
        var elapsed = _elapsed.Elapsed;
        var phaseSeconds = elapsed.TotalSeconds - _phaseStarted;
        var motion = SystemParameters.ClientAreaAnimation;
        var dismissing = _phase == RibbonPhase.Complete;
        var completion = dismissing ? Math.Clamp(phaseSeconds / _dismissSeconds, 0, 1) : 0;
        if (completion >= 1)
        {
            HideRecording();
            return;
        }

        // Ease the actual HWND bounds so the compositor's glass transitions with its contents.
        var arrival = Math.Clamp(elapsed.TotalSeconds / EntranceSeconds, 0, 1);
        var collapse = Math.Clamp((phaseSeconds - _dismissSeconds + QuietDismissSeconds) / QuietDismissSeconds, 0, 1);
        _reveal = !motion ? 1 : dismissing ? _dismissFrom * (1 - SmoothStep(collapse))
            : _entranceFrom + (1 - _entranceFrom) * (1 - Math.Pow(1 - arrival, 3));
        if(FollowPointer) AnchorToPointer();
        PresentFrame(_reveal);

        var second = (int)elapsed.TotalSeconds;
        var refreshedTimer = _phase == RibbonPhase.Listening && second != _lastSecond;
        if (refreshedTimer)
        {
            Time.Text = _silent ? "Check mic" : elapsed.ToString(@"mm\:ss");
            _lastSecond = second;
        }
        if(Compact) ReadoutWash.Width=_phase==RibbonPhase.Listening && !_silent ? 44 : 78;
        var blend = _crossfadeReadout && motion ? SmoothStep(Math.Clamp(phaseSeconds / .115, 0, 1)) : 1;
        PreviousReadout.Opacity = 1 - blend;
        Outcome.Opacity = blend;
        Readouts.Opacity = motion ? Math.Min(1, _reveal * 1.3) : 1;
        _displayLevel += (_level - _displayLevel) * (_level > _displayLevel ? .78 : .25);
        Ribbon.Update(_phase, Ribbon.Preset==FeedbackTheme.TheOG ? elapsed.TotalSeconds : phaseSeconds,
            _displayLevel, motion, completion);
    }

    private void SwapReadout(string text)
    {
        PreviousReadout.Text = Time.Visibility == Visibility.Visible ? Time.Text : Outcome.Text;
        _crossfadeReadout = true;
        Time.Visibility = Visibility.Collapsed;
        Outcome.Text = text;
        Outcome.Visibility = Visibility.Visible;
    }

    private void BeginDismiss(double duration)
    {
        _dismissFrom = _reveal;
        _dismissSeconds = duration;
        ChangePhase(RibbonPhase.Complete);
    }

    private static double SmoothStep(double t) => t * t * (3 - 2 * t);

    private void ChangePhase(RibbonPhase phase)
    {
        Signal.Fill = SystemParameters.HighContrast ? System.Windows.SystemColors.WindowTextBrush : phase switch
        {
            RibbonPhase.Listening => Media.Brushes.Tomato,
            RibbonPhase.Processing => Media.Brushes.DeepSkyBlue,
            _ => Media.Brushes.MediumSeaGreen
        };
        _phase = phase;
        _phaseStarted = _elapsed.Elapsed.TotalSeconds;
    }

    private static void Announce(UIElement readout, string status)
    {
        AutomationProperties.SetName(readout, status);
        UIElementAutomationPeer.CreatePeerForElement(readout)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private bool _silent;

    internal void WarnSilent(bool silent)
    {
        if(_silent==silent || _phase!=RibbonPhase.Listening) return;
        _silent=silent;
        _lastSecond=-1;
        Announce(Time,silent ? "No microphone signal. Check your mic." : "Recording");
    }

    // v0.5.5 placement, updated on each overlay tick so it follows across displays.
    internal static System.Drawing.Point BesidePointer(System.Drawing.Point mouse,System.Drawing.Rectangle screen,int width,int height)
    {
        int left=mouse.X+16+width<=screen.Right ? mouse.X+16 : mouse.X-width-12;
        int top=mouse.Y+17+height<=screen.Bottom ? mouse.Y+17 : mouse.Y-height-12;
        return new(Math.Clamp(left,screen.Left,Math.Max(screen.Left,screen.Right-width)),
            Math.Clamp(top,screen.Top,Math.Max(screen.Top,screen.Bottom-height)));
    }

    private void AnchorToPointer()
    {
        var mouse=System.Windows.Forms.Cursor.Position;
        var work=System.Windows.Forms.Screen.FromPoint(mouse).WorkingArea;
        if(!IsVisible) SetWindowPos(_hwnd,IntPtr.Zero,mouse.X,mouse.Y,0,0,PositionFlags | 1);
        double scale=GetDpiForWindow(_hwnd)/96d;
        int width=(int)Math.Round(Scene.Width*scale),height=(int)Math.Round(Scene.Height*scale);
        var point=BesidePointer(mouse,work,width,height);
        _anchor=new NativeRect(point.X,point.Y,point.X+width,point.Y+height);
    }

    private void AnchorToPrimary()
    {
        var work=(System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0]).WorkingArea;
        SetWindowPos(_hwnd,IntPtr.Zero,work.Left,work.Top,0,0,PositionFlags | 1);
        double scale=GetDpiForWindow(_hwnd)/96d;
        var width=(int)Math.Round(Scene.Width*scale);
        var height=(int)Math.Round(Scene.Height*scale);
        var point=BarPlacement.Position(work,width,height,scale,null);
        _anchor=new NativeRect(point.X,point.Y,point.X+width,point.Y+height);
    }

    private void PresentFrame(double reveal)
    {
        var fullWidth = _anchor.Right - _anchor.Left;
        var fullHeight = _anchor.Bottom - _anchor.Top;
        if (fullWidth <= 0 || fullHeight <= 0) return;
        var width = Math.Max(1, (int)Math.Round(fullWidth * (.045 + .955 * reveal)));
        var height = Math.Max(1, (int)Math.Round(fullHeight * (.10 + .90 * Math.Sqrt(reveal))));
        var left = _anchor.Left + (fullWidth - width) / 2;
        var top = _anchor.Top + (fullHeight - height) / 2;
        var frame = new NativeRect(left, top, left + width, top + height);
        if (frame == _lastFrame) return;
        if (SetWindowPos(_hwnd, IntPtr.Zero, left, top, width, height, PositionFlags))
            _lastFrame = frame;
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message is 0x0084 or 0x0021) // WM_NCHITTEST or WM_MOUSEACTIVATE
        {
            handled = true;
            return new IntPtr(message == 0x0084 ? -1 : 3); // HTTRANSPARENT or MA_NOACTIVATE
        }
        if (message is 0x001A or 0x0218 or 0x031A or 0x031E) // Settings, power, theme, or composition
            Dispatcher.InvokeAsync(ApplyBackdrop, DispatcherPriority.Loaded);
        return IntPtr.Zero;
    }

    internal void RefreshStyle()
    {
        if(_hwnd!=IntPtr.Zero) ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (_hwnd == IntPtr.Zero || HwndSource.FromHwnd(_hwnd)?.CompositionTarget is not { } target) return;
        var lightTheme = TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush ink && ink.Color.R < 128;
        var highContrast = SystemParameters.HighContrast;
        Edge.BorderBrush = highContrast ? System.Windows.SystemColors.WindowTextBrush
            : new Media.SolidColorBrush(Media.Color.FromArgb(56,150,160,180));
        Edge.Background = highContrast ? System.Windows.SystemColors.WindowBrush :
            new Media.SolidColorBrush(lightTheme ? Media.Color.FromArgb(228,248,250,255) : Media.Color.FromArgb(226,22,26,36));
        Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
            highContrast ? System.Windows.SystemColors.WindowTextBrush : lightTheme ? Media.Brushes.MidnightBlue : Media.Brushes.White);
        if(!highContrast && Ribbon.Preset!=FeedbackTheme.Default)
        {
            var colors=FeedbackPalette.For(Ribbon.Preset);
            Edge.Background=colors.Panel(false);
            Edge.BorderBrush=FeedbackPalette.Paint(colors.First);
            Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,Media.Brushes.White);
            lightTheme=false;
        }
        Ribbon.LightTheme = lightTheme;
        Ribbon.InvalidateVisual();
        if (OverlayBackdrop.Apply(_hwnd, lightTheme))
        {
            target.BackgroundColor = Media.Colors.Transparent;
            Background = Media.Brushes.Transparent;
        }
        else
        {
            if (TryFindResource("ApplicationBackgroundBrush") is Media.SolidColorBrush fallback)
                target.BackgroundColor = fallback.Color;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
}
