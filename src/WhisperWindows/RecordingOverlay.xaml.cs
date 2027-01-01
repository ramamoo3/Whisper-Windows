using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Media = System.Windows.Media;
using WinForms = System.Windows.Forms;

namespace WhisperWindows;

internal enum OverlayResult { PasteSent, Copied, TranscriptReady, TooShort, NoSignal, NoSpeech, CheckClipboard }

public partial class RecordingOverlay : Window
{
    private static readonly Media.Brush LightReadout = ReadoutBrush("#C4FAF8FF");
    private static readonly Media.Brush DarkReadout = ReadoutBrush("#CB141220");
    private static readonly Media.Brush FrostedSheen = CreateFrostedSheen();
    private const double EntranceSeconds = .185;
    private const double ResultSeconds = .75;
    private const double QuietDismissSeconds = .185;
    private const uint PositionFlags = 0x0014; // NOZORDER | NOACTIVATE
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(25) };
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
    private bool _livePreview;
    private bool _silent;
    private OverlayStyle _style = OverlayStyle.Studio;
    private double _barScale = 1;
    private OverlayPosition _position = OverlayPosition.Caret;
    private FeedbackTheme _indicatorTheme = FeedbackTheme.Default;
    private FeedbackTheme? _processingOverride = FeedbackTheme.TheOG;
    private IntPtr _targetWindow;
    private Task<PasteTarget?>? _targetTask;
    private System.Drawing.Point? _cachedFallback;
    private System.Drawing.Rectangle? _cachedFallbackBounds;
    private NativeRect _anchor;
    private NativeRect _lastFrame;
    private System.Drawing.Rectangle _currentWork;
    private double _currentScale = 1;
    private System.Drawing.Point _followGoal;
    private double _lastProbeSeconds = -1;
    private readonly Dictionary<IntPtr, (System.Drawing.Rectangle Work, double Scale)> _monitorCache = new();
    private int _lastSecond;
    private RibbonPhase _phase;
    private string _statusText = "";
    private bool _inPreviewTransition;

    internal OverlayStyle StylePreset
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            ApplyStyleLayout();
            if (_hwnd != IntPtr.Zero) ApplyBackdrop();
            Reposition();
        }
    }

    // 1 is the normal size. The content is drawn once and stretched to fit.
    internal double BarScale
    {
        get => _barScale;
        set
        {
            if (_barScale == value) return;
            _barScale = value;
            ApplyStyleLayout();
            Reposition();
        }
    }

    // Playing the sample, and not yet finishing it.
    internal bool Sampling => _livePreview && IsVisible && _phase == RibbonPhase.Listening;

    private void Reposition()
    {
        if (!IsVisible) return;
        AnchorNow(snap: true);
        _lastFrame = default;
        PresentFrame(_reveal);
    }

    private (int Width, int Height) PixelSize(double dpi) =>
        ((int)Math.Round(Scene.Width * _barScale * dpi), (int)Math.Round(Scene.Height * _barScale * dpi));

    internal OverlayPosition PositionMode
    {
        get => _position;
        set
        {
            if (_position == value) return;
            _position = value;
            Reposition();
        }
    }

    internal FeedbackTheme IndicatorTheme
    {
        get => _indicatorTheme;
        set
        {
            if (_indicatorTheme == value) return;
            _indicatorTheme = value;
            Ribbon.Preset = _phase == RibbonPhase.Processing && _processingOverride is { } p ? p : _indicatorTheme;
            if (_hwnd != IntPtr.Zero) ApplyBackdrop();
        }
    }

    internal FeedbackTheme? ProcessingOverride
    {
        get => _processingOverride;
        set
        {
            if (_processingOverride == value) return;
            _processingOverride = value;
            if (_phase == RibbonPhase.Processing)
            {
                Ribbon.Preset = _processingOverride ?? _indicatorTheme;
                if (_hwnd != IntPtr.Zero) ApplyBackdrop();
            }
        }
    }

    internal static void LayoutProcessRibbon(VoiceRibbon ribbon, OverlayStyle style)
    {
        ribbon.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        ribbon.VerticalAlignment = VerticalAlignment.Center;
        switch (style)
        {
            case OverlayStyle.Studio:
                ribbon.Width = 22;
                ribbon.Height = 22;
                ribbon.Margin = new Thickness(6, 0, 0, 0);
                break;
            case OverlayStyle.Halo:
                ribbon.Width = 19;
                ribbon.Height = 19;
                ribbon.Margin = new Thickness(8, 0, 0, 0);
                break;
            case OverlayStyle.Island:
                ribbon.Width = 20;
                ribbon.Height = 20;
                ribbon.Margin = new Thickness(7, 0, 0, 0);
                break;
            case OverlayStyle.Helix:
                ribbon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                ribbon.Width = 20;
                ribbon.Height = 20;
                ribbon.Margin = new Thickness(0);
                break;
            case OverlayStyle.Stream:
                ribbon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                ribbon.Width = 22;
                ribbon.Height = 22;
                ribbon.Margin = new Thickness(0);
                break;
            default:
                ribbon.Visibility = Visibility.Collapsed;
                break;
        }
    }

    internal static (double Width, double Height, double Radius) DimensionsFor(OverlayStyle style) => style switch
    {
        OverlayStyle.Studio => (134, 32, 10),
        OverlayStyle.Halo => (98, 30, 15),
        OverlayStyle.Island => (130, 28, 14),
        OverlayStyle.Classic => (128, 30, 12),
        OverlayStyle.Helix => (92, 28, 14),
        OverlayStyle.Stream => (112, 30, 15),
        _ => (88, 30, 12)
    };

    internal static System.Drawing.Point ComputeAnchor(
        OverlayPosition mode,
        System.Drawing.Rectangle work,
        int width,
        int height,
        double scale,
        System.Drawing.Point? targetPoint)
    {
        if (mode == OverlayPosition.BottomCenter || targetPoint is not { } pt)
            return BarPlacement.Position(work, width, height, scale, null);

        int maxX = Math.Max(work.Left, work.Right - width);
        int maxY = Math.Max(work.Top, work.Bottom - height);
        int left = Math.Clamp(pt.X - width / 2, work.Left, maxX);

        int belowOffset = (int)Math.Round((mode == OverlayPosition.Caret ? 14 : 22) * scale);
        int aboveOffset = (int)Math.Round((mode == OverlayPosition.Caret ? 26 : 16) * scale);
        int top = pt.Y + belowOffset;
        if (top + height > work.Bottom)
            top = pt.Y - height - aboveOffset;
        top = Math.Clamp(top, work.Top, maxY);
        return new System.Drawing.Point(left, top);
    }

    public RecordingOverlay()
    {
        InitializeComponent();
        ApplyStyleLayout();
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

    private void ApplyStyleLayout()
    {
        var (w, h, r) = DimensionsFor(_style);
        bool custom = OverlayVisual.IsCustom(_style);
        // Windows rounds the glass behind these styles by a fixed amount, so their corners don't grow.
        if (!custom) r /= _barScale;
        Width = w * _barScale;
        Height = h * _barScale;
        Scene.Width = w;
        Scene.Height = h;
        SceneClip.Rect = new Rect(0, 0, w, h);
        SceneClip.RadiusX = SceneClip.RadiusY = r;

        bool frosted = _style == OverlayStyle.Frosted;

        Edge.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        Readouts.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        Reflection.Visibility = frosted ? Visibility.Visible : Visibility.Collapsed;
        ReadoutWash.Visibility = frosted ? Visibility.Visible : Visibility.Collapsed;
        CustomVisual.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;

        if (custom)
        {
            CustomVisual.StylePreset = _style;
            CustomVisual.ThemePreset = _indicatorTheme;
            LayoutProcessRibbon(CustomProcessRibbon, _style);
            CustomVisual.InvalidateVisual();
            return;
        }
        CustomProcessRibbon.Visibility = Visibility.Collapsed;

        Edge.CornerRadius = new CornerRadius(r);
        if (frosted)
        {
            Readouts.Margin = new Thickness(0);
            DotCol.Width = new GridLength(0);
            TextCol.Width = new GridLength(0);
            Signal.Visibility = Visibility.Collapsed;
            Ribbon.Margin = new Thickness(3, 1, 3, 1);
            Grid.SetColumn(TextHost, 0);
            Grid.SetColumnSpan(TextHost, 3);
            PreviousReadout.FontSize = 10.5;
            Time.FontSize = 10.5;
            Outcome.FontSize = 10.5;
        }
        else
        {
            Readouts.Margin = new Thickness(10, 0, 10, 0);
            DotCol.Width = new GridLength(11);
            TextCol.Width = new GridLength(66);
            Signal.Visibility = Visibility.Visible;
            Ribbon.Margin = new Thickness(2, 4, 0, 4);
            Grid.SetColumn(TextHost, 2);
            Grid.SetColumnSpan(TextHost, 1);
            PreviousReadout.FontSize = 10.5;
            Time.FontSize = 12;
            Outcome.FontSize = 10.5;
        }
    }

    internal void ShowRecording(IntPtr targetWindow, Task<PasteTarget?>? targetTask)
    {
        bool replacingPreview = _livePreview;
        _livePreview = false;
        _targetWindow = targetWindow;
        _targetTask = targetTask;
        _cachedFallback = null;
        _cachedFallbackBounds = null;
        _lastProbeSeconds = -1;
        StartOverlay(snapAnchor: replacingPreview);
    }

    internal void PreviewLive(OverlayStyle style, OverlayPosition position)
    {
        _style = style;
        _position = position;
        _livePreview = true;
        _targetWindow = IntPtr.Zero;
        _targetTask = null;
        _cachedFallback = null;
        _cachedFallbackBounds = null;
        _lastProbeSeconds = -1;
        StartOverlay(snapAnchor: true);
    }

    internal void HidePreviewIfActive()
    {
        if (_livePreview) HideRecording();
    }

    private void StartOverlay(bool snapAnchor)
    {
        bool wasVisible = IsVisible;
        bool hadHandle = _hwnd != IntPtr.Zero;
        new WindowInteropHelper(this).EnsureHandle();
        if (hadHandle)
        {
            ApplyStyleLayout();
            ApplyBackdrop();
        }
        if (!wasVisible || snapAnchor)
        {
            AnchorNow(snap: true);
            _lastFrame = default;
            _reveal = 0;
        }
        _entranceFrom = _reveal;
        _elapsed.Restart();
        _silent = false;
        _level = 0;
        _displayLevel = 0;
        _lastSecond = -1;
        _statusText = "";
        ChangePhase(RibbonPhase.Listening);
        Outcome.Visibility = Visibility.Collapsed;
        Outcome.Opacity = 1;
        PreviousReadout.Opacity = 0;
        Time.Text = "00:00";
        _crossfadeReadout = false;
        Ribbon.Preset = _indicatorTheme;
        Ribbon.Reset();
        CustomVisual.Reset();
        CustomProcessRibbon.Visibility = Visibility.Collapsed;
        CustomProcessRibbon.Reset();
        Time.Visibility = Visibility.Visible;
        // Prime the small frame while hidden so the first visible frame cannot flash at full size.
        PresentFrame(0);
        Refresh();
        if (!wasVisible) Show();
        Announce(_livePreview ? "Previewing recording indicator" : "Recording");
        _timer.Start();
    }

    public void ShowTranscribing()
    {
        if (_phase != RibbonPhase.Listening) return;
        if (!_inPreviewTransition) _livePreview = false;
        ChangePhase(RibbonPhase.Processing);
        _statusText = _style == OverlayStyle.Frosted || (_style == OverlayStyle.Halo && _processingOverride.HasValue)
            ? "Working…" : "Transcribing";
        SwapReadout(_statusText);
        Refresh();
        if (!_inPreviewTransition) Announce("Transcribing");
    }

    internal void ShowResult(OverlayResult result)
    {
        if (!IsVisible) return;
        bool isPreview = _inPreviewTransition;
        if (!isPreview) _livePreview = false;
        BeginDismiss(result is OverlayResult.PasteSent or OverlayResult.Copied ? ResultSeconds : 2.0);
        var (label, name) = result switch
        {
            OverlayResult.PasteSent => ("Done", "Paste sent"),
            OverlayResult.Copied => ("Copied", "Copied to clipboard"),
            OverlayResult.TooShort => ("Too short", "Hold the shortcut longer. Nothing copied."),
            OverlayResult.NoSignal => ("Check mic", "No microphone signal. Nothing copied."),
            OverlayResult.NoSpeech => ("No words", "No words recognized. Nothing copied."),
            OverlayResult.CheckClipboard => ("Check copy", "Copy unconfirmed. Check the clipboard."),
            _ => ("See recent", "Copy unconfirmed. Open Record, then Recent dictations to retry.")
        };
        _statusText = label;
        SwapReadout(label);
        Refresh();
        if (!isPreview) Announce(name);
    }

    public void SetInputLevel(float level) => _level = Math.Clamp(level, 0, 1);

    internal void DismissWithoutResult()
    {
        if (!IsVisible || _phase == RibbonPhase.Complete) return;
        _livePreview = false;
        _crossfadeReadout = false;
        PreviousReadout.Opacity = 0;
        BeginDismiss(QuietDismissSeconds);
        Refresh();
    }

    public void HideRecording()
    {
        _livePreview = false;
        _timer.Stop();
        if (IsVisible) Hide();
    }

    private void Refresh()
    {
        var elapsed = _elapsed.Elapsed;
        if (_livePreview)
        {
            if (_phase == RibbonPhase.Listening)
            {
                _level = (float)(0.22 + 0.66 * Math.Pow(Math.Sin(elapsed.TotalSeconds * 4.1), 2) * (0.65 + 0.35 * Math.Sin(elapsed.TotalSeconds * 1.9)));
                if (elapsed.TotalSeconds >= 2.2)
                {
                    _inPreviewTransition = true;
                    try { ShowTranscribing(); }
                    finally { _inPreviewTransition = false; }
                    return;
                }
            }
            else if (_phase == RibbonPhase.Processing && elapsed.TotalSeconds >= 3.2)
            {
                _inPreviewTransition = true;
                try { ShowResult(OverlayResult.PasteSent); }
                finally { _inPreviewTransition = false; }
                return;
            }
        }

        var phaseSeconds = elapsed.TotalSeconds - _phaseStarted;
        var motion = SystemParameters.ClientAreaAnimation;
        var dismissing = _phase == RibbonPhase.Complete;
        var completion = dismissing ? Math.Clamp(phaseSeconds / _dismissSeconds, 0, 1) : 0;
        if (completion >= 1)
        {
            HideRecording();
            return;
        }

        if (!dismissing && _position != OverlayPosition.BottomCenter && IsVisible)
            FollowTarget(motion, elapsed.TotalSeconds);

        // Ease the actual HWND bounds so the compositor's glass transitions with its contents.
        var arrival = Math.Clamp(elapsed.TotalSeconds / EntranceSeconds, 0, 1);
        var collapse = Math.Clamp((phaseSeconds - _dismissSeconds + QuietDismissSeconds) / QuietDismissSeconds, 0, 1);
        _reveal = !motion ? 1 : dismissing ? _dismissFrom * (1 - SmoothStep(collapse))
            : _entranceFrom + (1 - _entranceFrom) * (1 - Math.Pow(1 - arrival, 3));
        PresentFrame(_reveal);

        var second = (int)elapsed.TotalSeconds;
        if (_phase == RibbonPhase.Listening && second != _lastSecond)
        {
            Time.Text = _silent ? "Check mic" : elapsed.ToString(@"mm\:ss");
            _lastSecond = second;
        }

        _displayLevel += (_level - _displayLevel) * (_level > _displayLevel ? .78 : .25);
        if (OverlayVisual.IsCustom(_style))
        {
            bool useExternal = _phase == RibbonPhase.Processing && _processingOverride.HasValue && !SystemParameters.HighContrast;
            CustomVisual.ExternalProcessingVisual = useExternal;
            CustomVisual.ThemePreset = _indicatorTheme;
            CustomVisual.Update(_phase, elapsed.TotalSeconds, phaseSeconds, _displayLevel, _silent,
                _statusText, motion, MainWindow.RecordingLimit.TotalSeconds);
            if (useExternal)
            {
                CustomProcessRibbon.Preset = _processingOverride!.Value;
                CustomProcessRibbon.LightTheme = false;
                CustomProcessRibbon.Visibility = Visibility.Visible;
                CustomProcessRibbon.Update(RibbonPhase.Processing, phaseSeconds, _displayLevel, motion);
            }
            else if (CustomProcessRibbon.Visibility == Visibility.Visible)
            {
                CustomProcessRibbon.Visibility = Visibility.Collapsed;
            }
            return;
        }

        if (CustomProcessRibbon.Visibility == Visibility.Visible)
            CustomProcessRibbon.Visibility = Visibility.Collapsed;
        var activeRibbonTheme = _phase == RibbonPhase.Processing && _processingOverride is { } pt ? pt : _indicatorTheme;
        if (Ribbon.Preset != activeRibbonTheme) Ribbon.Preset = activeRibbonTheme;
        if (_style == OverlayStyle.Frosted && !SystemParameters.HighContrast &&
            TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush hostInk && hostInk.Color.R < 128)
        {
            bool darkGlass = activeRibbonTheme is not (FeedbackTheme.Default or FeedbackTheme.TheOG);
            Ribbon.LightTheme = !darkGlass;
            Edge.Background = darkGlass ? FeedbackPalette.For(activeRibbonTheme).Panel(false, 214) : FrostedSheen;
            Edge.BorderBrush = darkGlass
                ? FeedbackPalette.Paint(FeedbackPalette.For(activeRibbonTheme).First, 26)
                : FeedbackPalette.Paint(0x000000, 16);
            ReadoutWash.Fill = darkGlass ? DarkReadout : LightReadout;
            Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
                darkGlass ? Media.Brushes.White : FeedbackPalette.Paint(0x161B2A));
        }
        var blend = _crossfadeReadout && motion ? SmoothStep(Math.Clamp(phaseSeconds / .115, 0, 1)) : 1;
        PreviousReadout.Opacity = 1 - blend;
        Outcome.Opacity = blend;
        Readouts.Opacity = motion ? Math.Min(1, _reveal * 1.3) : 1;
        Ribbon.Update(_phase, Ribbon.Preset == FeedbackTheme.TheOG ? elapsed.TotalSeconds : phaseSeconds,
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

    private void Announce(string status)
    {
        LiveStatus.Text = status;
        AutomationProperties.SetName(LiveStatus, status);
        UIElementAutomationPeer.CreatePeerForElement(LiveStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void WarnSilent(bool silent)
    {
        if (_silent == silent || _phase != RibbonPhase.Listening) return;
        _silent = silent;
        _lastSecond = -1;
        if (!_livePreview)
            Announce(silent ? "No microphone signal. Check your mic." : "Recording");
        if (IsVisible) Refresh();
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        if (_hwnd != IntPtr.Zero) HwndSource.FromHwnd(_hwnd)?.RemoveHook(WindowProc);
        base.OnClosed(e);
    }

    private (System.Drawing.Rectangle Work, double Scale) MonitorMetricsFor(System.Drawing.Point point)
    {
        var monitor = MonitorFromPoint(new NativePoint(point.X, point.Y), MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero && _monitorCache.TryGetValue(monitor, out var cached))
            return cached;
        var work = WinForms.Screen.FromPoint(point).WorkingArea;
        double scale = 1;
        if (monitor != IntPtr.Zero && OperatingSystem.IsWindowsVersionAtLeast(8, 1) &&
            GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) == 0 && dpiX >= 72)
            scale = dpiX / 96d;
        var metrics = (work, scale);
        if (monitor != IntPtr.Zero) _monitorCache[monitor] = metrics;
        return metrics;
    }

    private (OverlayPosition Mode, System.Drawing.Point? Point, System.Drawing.Rectangle Work, double Scale) ResolveTarget()
    {
        if (_position == OverlayPosition.BottomCenter)
        {
            var primary = WinForms.Screen.PrimaryScreen;
            var fallbackWork = primary?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1280, 720);
            var center = new System.Drawing.Point(fallbackWork.Left + fallbackWork.Width / 2, fallbackWork.Top + fallbackWork.Height / 2);
            return (OverlayPosition.BottomCenter, null, fallbackWork, MonitorMetricsFor(center).Scale);
        }

        if (_position == OverlayPosition.Caret)
        {
            if (PasteTarget.TryGetCaretScreenPoint(out var caretPt, out var caretWindow) &&
                (_targetWindow == IntPtr.Zero || caretWindow == _targetWindow))
            {
                var (cw, cs) = MonitorMetricsFor(caretPt);
                return (OverlayPosition.Caret, caretPt, cw, cs);
            }

            if (_cachedFallback is null && _targetTask is { IsCompletedSuccessfully: true } done && done.Result is { CaretHint: { } hint } res)
            {
                _cachedFallback = hint;
                _cachedFallbackBounds = res.WindowBounds;
            }

            if (_cachedFallback is { } fb && _targetWindow != IntPtr.Zero && PasteTarget.ForegroundWindow == _targetWindow)
            {
                bool boundsValid = true;
                if (_cachedFallbackBounds is { } initial && PasteTarget.TryGetWindowBounds(_targetWindow, out var live))
                {
                    if (Math.Abs(live.Left - initial.Left) > 16 || Math.Abs(live.Top - initial.Top) > 16 ||
                        Math.Abs(live.Width - initial.Width) > 24 || Math.Abs(live.Height - initial.Height) > 24)
                    {
                        _cachedFallback = null;
                        _cachedFallbackBounds = null;
                        boundsValid = false;
                    }
                }
                if (boundsValid)
                {
                    var (fw, fs) = MonitorMetricsFor(fb);
                    return (OverlayPosition.Caret, fb, fw, fs);
                }
            }
        }

        var mouse = WinForms.Cursor.Position;
        var (mw, ms) = MonitorMetricsFor(mouse);
        return (OverlayPosition.Cursor, mouse, mw, ms);
    }

    private void AnchorNow(bool snap)
    {
        var (mode, point, work, scale) = ResolveTarget();
        var (width, height) = PixelSize(scale);
        var pos = ComputeAnchor(mode, work, width, height, scale, point);
        _currentWork = work;
        _currentScale = scale;
        _followGoal = pos;
        _lastProbeSeconds = _elapsed.Elapsed.TotalSeconds;
        if (snap) _anchor = new NativeRect(pos.X, pos.Y, pos.X + width, pos.Y + height);
    }

    private void FollowTarget(bool motion, double elapsedSeconds)
    {
        bool monitorChanged = false;
        // Throttle Win32 caret/cursor probing to ~10 Hz while lerping smoothly every tick.
        if (_lastProbeSeconds < 0 || elapsedSeconds - _lastProbeSeconds >= 0.10)
        {
            _lastProbeSeconds = elapsedSeconds;
            var (mode, point, work, scale) = ResolveTarget();
            monitorChanged = work != _currentWork || Math.Abs(scale - _currentScale) > 0.001;
            _currentWork = work;
            _currentScale = scale;
            var (w, h) = PixelSize(scale);
            _followGoal = ComputeAnchor(mode, work, w, h, scale, point);
        }
        var (width, height) = PixelSize(_currentScale);
        double dx = _followGoal.X - _anchor.Left;
        double dy = _followGoal.Y - _anchor.Top;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (!motion || monitorChanged || dist > 420 * _currentScale || dist <= 1.8)
        {
            _anchor = new NativeRect(_followGoal.X, _followGoal.Y, _followGoal.X + width, _followGoal.Y + height);
            return;
        }
        int nx = (int)Math.Round(_anchor.Left + dx * 0.28);
        int ny = (int)Math.Round(_anchor.Top + dy * 0.28);
        _anchor = new NativeRect(nx, ny, nx + width, ny + height);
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
        if (message is 0x001A or 0x007E or 0x0218 or 0x031A or 0x031E) // Settings, display, power, theme, or composition
        {
            _monitorCache.Clear();
            if (message != 0x007E)
                Dispatcher.InvokeAsync(ApplyBackdrop, DispatcherPriority.Loaded);
        }
        return IntPtr.Zero;
    }

    internal void RefreshStyle()
    {
        if (_hwnd != IntPtr.Zero) ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (_hwnd == IntPtr.Zero || HwndSource.FromHwnd(_hwnd)?.CompositionTarget is not { } target) return;
        var lightTheme = TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush ink && ink.Color.R < 128;
        var highContrast = SystemParameters.HighContrast;
        bool custom = OverlayVisual.IsCustom(_style);
        bool frosted = _style == OverlayStyle.Frosted;

        if (custom)
        {
            CustomVisual.LightTheme = lightTheme;
            CustomVisual.ThemePreset = _indicatorTheme;
            CustomVisual.InvalidateVisual();
            if (OverlayBackdrop.Apply(_hwnd, lightTheme, blur: false))
            {
                target.BackgroundColor = Media.Colors.Transparent;
                Background = Media.Brushes.Transparent;
            }
            else if (highContrast)
            {
                target.BackgroundColor = System.Windows.SystemColors.WindowColor;
                Background = System.Windows.SystemColors.WindowBrush;
            }
            else
            {
                if (TryFindResource("ApplicationBackgroundBrush") is Media.SolidColorBrush fallback)
                    target.BackgroundColor = fallback.Color;
                SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            }
            return;
        }

        if (highContrast)
        {
            Edge.BorderThickness = new Thickness(1);
            Edge.BorderBrush = System.Windows.SystemColors.WindowTextBrush;
            Edge.Background = System.Windows.SystemColors.WindowBrush;
            ReadoutWash.Fill = System.Windows.SystemColors.WindowBrush;
            Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, System.Windows.SystemColors.WindowTextBrush);
        }
        else if (frosted)
        {
            Edge.BorderThickness = new Thickness(0.75);
            Edge.BorderBrush = FeedbackPalette.Paint(lightTheme ? 0x000000 : 0xffffff, lightTheme ? (byte)16 : (byte)16);
            Edge.Background = FrostedSheen;
            ReadoutWash.Fill = lightTheme ? LightReadout : DarkReadout;
            Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
                lightTheme ? FeedbackPalette.Paint(0x161B2A) : Media.Brushes.White);
        }
        else
        {
            Edge.BorderThickness = new Thickness(0.75);
            if (Ribbon.Preset != FeedbackTheme.Default)
            {
                var colors = FeedbackPalette.For(Ribbon.Preset);
                Edge.Background = colors.Panel(false, 224);
                Edge.BorderBrush = FeedbackPalette.Paint(colors.First, 26);
                Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Media.Brushes.White);
                lightTheme = false;
            }
            else
            {
                Edge.BorderBrush = FeedbackPalette.Paint(lightTheme ? 0x162036 : 0xffffff, lightTheme ? (byte)18 : (byte)16);
                Edge.Background = FeedbackPalette.Paint(lightTheme ? 0xf6f8fc : 0x11131a, lightTheme ? (byte)214 : (byte)224);
                Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,
                    lightTheme ? FeedbackPalette.Paint(0x181F30) : Media.Brushes.White);
            }
        }

        Ribbon.LightTheme = lightTheme;
        Ribbon.InvalidateVisual();
        uint? tint = frosted
            ? (lightTheme ? 0x62FBF9F6u : 0x58241C16u)
            : (lightTheme ? 0x66F8F9FCu : 0x60201A16u);
        if (OverlayBackdrop.Apply(_hwnd, lightTheme, tint, blur: true))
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

    private static Media.Brush CreateFrostedSheen()
    {
        var brush = new Media.LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(.18, 1),
            GradientStops =
            {
                new(Media.Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 0),
                new(Media.Color.FromArgb(0x05, 0xFF, 0xFF, 0xFF), .36),
                new(Media.Color.FromArgb(0x00, 0x08, 0x0D, 0x16), .62),
                new(Media.Color.FromArgb(0x14, 0x08, 0x0D, 0x16), 1)
            }
        };
        brush.Freeze();
        return brush;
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);

    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
}
