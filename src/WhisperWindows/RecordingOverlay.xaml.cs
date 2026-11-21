using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace WhisperWindows;

internal enum OverlayResult { PasteSent, Copied, TranscriptReady }

public partial class RecordingOverlay : Window
{
    private static readonly Media.Brush LightReadout = ReadoutBrush("#C4FAF8FF");
    private static readonly Media.Brush DarkReadout = ReadoutBrush("#CB141220");
    private const double EntranceSeconds = .185;
    private const double ResultSeconds = .265;
    private const double QuietDismissSeconds = .185;
    private const uint PositionFlags = 0x0014; // NOZORDER | NOACTIVATE

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(16) };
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

    public void ShowRecording()
    {
        var wasVisible = IsVisible;
        new WindowInteropHelper(this).EnsureHandle();
        if (!wasVisible)
        {
            AnchorToPointer();
            _lastFrame = default;
            _reveal = 0;
        }
        _entranceFrom = _reveal;
        _elapsed.Restart();
        _level = 0;
        _displayLevel = 0;
        _lastSecond = -1;
        ChangePhase(RibbonPhase.Listening);
        Outcome.Visibility = Visibility.Collapsed;
        Outcome.Opacity = 1;
        PreviousReadout.Opacity = 0;
        _crossfadeReadout = false;
        ReadoutWash.Width = 44;
        ReadoutWash.Opacity = 1;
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
        SwapReadout("Transcribing", 82);
        Refresh();
        Announce(Outcome, "Transcribing");
    }

    internal void ShowResult(OverlayResult result)
    {
        if (!IsVisible) return;
        BeginDismiss(ResultSeconds);
        var (label, name) = result switch
        {
            OverlayResult.PasteSent => ("Done", "Paste sent"),
            OverlayResult.Copied => ("Copied", "Copied to clipboard"),
            _ => ("Ready", "Transcript ready in history")
        };
        SwapReadout(label, 58);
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
        var collapse = Math.Clamp((completion - .12) / .88, 0, 1);
        _reveal = !motion ? 1 : dismissing ? _dismissFrom * (1 - SmoothStep(collapse))
            : _entranceFrom + (1 - _entranceFrom) * (1 - Math.Pow(1 - arrival, 3));
        if (!dismissing && IsVisible && PointerOverFrame()) AnchorToPointer();
        PresentFrame(_reveal);

        var second = (int)elapsed.TotalSeconds;
        var refreshedTimer = _phase == RibbonPhase.Listening && second != _lastSecond;
        if (refreshedTimer)
        {
            Time.Text = elapsed.ToString(@"mm\:ss");
            _lastSecond = second;
        }
        var blend = _crossfadeReadout && motion ? SmoothStep(Math.Clamp(phaseSeconds / .115, 0, 1)) : 1;
        PreviousReadout.Opacity = 1 - blend;
        Outcome.Opacity = blend;
        Readouts.Opacity = motion ? Math.Min(1, _reveal * 1.3) : 1;
        ReflectionOffset.X = motion ? dismissing ? 22 * collapse : -22 * (1 - arrival) : 0;
        Reflection.Opacity = SystemParameters.HighContrast ? 0 : motion && dismissing ? .30 * (1 - collapse)
            : motion ? .30 + .24 * Math.Sin(Math.PI * arrival) : .30;
        _displayLevel += (_level - _displayLevel) * (_level > _displayLevel ? .78 : .25);
        Ribbon.Update(_phase, elapsed.TotalSeconds, completion, motion ? _displayLevel : .33, motion);
    }

    private void SwapReadout(string text, double washWidth)
    {
        PreviousReadout.Text = Time.Visibility == Visibility.Visible ? Time.Text : Outcome.Text;
        _crossfadeReadout = true;
        Time.Visibility = Visibility.Collapsed;
        Outcome.Text = text;
        Outcome.Visibility = Visibility.Visible;
        ReadoutWash.Width = washWidth;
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
        _phase = phase;
        _phaseStarted = _elapsed.Elapsed.TotalSeconds;
    }

    private static void Announce(UIElement readout, string status)
    {
        AutomationProperties.SetName(readout, status);
        UIElementAutomationPeer.CreatePeerForElement(readout)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static Media.Brush ReadoutBrush(string value)
    {
        var color = (Media.Color)Media.ColorConverter.ConvertFromString(value);
        var brush = new Media.RadialGradientBrush
        {
            GradientStops = new Media.GradientStopCollection
            {
                new(color, .18), new(Media.Color.FromArgb(0, color.R, color.G, color.B), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    private void AnchorToPointer()
    {
        var mouse = System.Windows.Forms.Cursor.Position;
        var screen = System.Windows.Forms.Screen.FromPoint(mouse).WorkingArea;
        // Move the hidden HWND onto the destination monitor before computing physical pixel sizes.
        if (!IsVisible) SetWindowPos(_hwnd, IntPtr.Zero, mouse.X, mouse.Y, 0, 0, PositionFlags | 1);
        var dpi = GetDpiForWindow(_hwnd);
        var scale = dpi == 0 ? 1 : dpi / 96d;
        var width = (int)Math.Round(Scene.Width * scale);
        var height = (int)Math.Round(Scene.Height * scale);
        var left = mouse.X + 16 + width <= screen.Right ? mouse.X + 16 : mouse.X - width - 12;
        var top = mouse.Y + 17 + height <= screen.Bottom ? mouse.Y + 17 : mouse.Y - height - 12;
        left = Math.Clamp(left, screen.Left, Math.Max(screen.Left, screen.Right - width));
        top = Math.Clamp(top, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        _anchor = new NativeRect(left, top, left + width, top + height);
    }

    private bool PointerOverFrame()
    {
        var pointer = System.Windows.Forms.Cursor.Position;
        return pointer.X >= _lastFrame.Left && pointer.X < _lastFrame.Right &&
            pointer.Y >= _lastFrame.Top && pointer.Y < _lastFrame.Bottom;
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

    private void ApplyBackdrop()
    {
        if (_hwnd == IntPtr.Zero || HwndSource.FromHwnd(_hwnd)?.CompositionTarget is not { } target) return;
        var lightTheme = TryFindResource("ApplicationBackgroundBrush") is Media.SolidColorBrush brush &&
            brush.Color.R + brush.Color.G + brush.Color.B > 384;
        var highContrast = SystemParameters.HighContrast;
        Edge.BorderThickness = highContrast ? new Thickness(1) : new Thickness(0);
        Edge.BorderBrush = highContrast ? System.Windows.SystemColors.WindowTextBrush : null;
        Edge.Opacity = highContrast ? .9 : 1;
        ReadoutWash.Fill = highContrast ? System.Windows.SystemColors.WindowBrush
            : lightTheme ? LightReadout : DarkReadout;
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
