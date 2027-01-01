using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace WhisperWindows;

public partial class MainWindow
{
    private readonly DispatcherTimer _animationClock = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch _sampleTime = new();
    private readonly Stopwatch _indicatorSampleTime = new();
    private readonly Stopwatch _activityTime = new();
    private FeedbackTheme _preset;
    private string _indicatorThemeSetting = "Default";
    private string _processingThemeSetting = "TheOG";
    private bool _previewProcessingOnly;
    private OverlayStyle _overlayStyle = OverlayStyle.Studio;
    private OverlayPosition _overlayPosition = OverlayPosition.Caret;
    private bool _initializingVisuals;
    // Set while the pointer is over an entry in an open list. Shown in the
    // preview only, never saved or used for a real recording.
    private OverlayStyle? _hoverStyle;
    private string? _hoverIndicator;
    private string? _hoverProcessing;
    private FeedbackTheme? _hoverTheme;
    private bool _previewIsLight;
    private bool _previewHc;
    private int _lastIndSec = -1;
    private bool? _lastIndListen;
    private Media.Brush _previewDotListen = Media.Brushes.Tomato;
    private Media.Brush _previewDotProcess = Media.Brushes.DeepSkyBlue;

    private static readonly Media.Brush LightPreviewWash = MakeRadialWash(0xC4, 0xFA, 0xF8, 0xFF, .18);
    private static readonly Media.Brush DarkPreviewWash = MakeRadialWash(0xCB, 0x14, 0x12, 0x20, .18);

    internal static readonly string[] OverlayStyleNames = Enum.GetNames<OverlayStyle>();
    internal static readonly string[] OverlayPositionNames = ["Near the text box", "Follow the cursor", "Bottom center"];
    internal static readonly string[] ThemeNames = ["Default", "Snow Globe", "Aurora", "Cyberpunk", "Psychedelic", "Point Cloud", "The OG"];
    internal static readonly string[] IndicatorThemeNames = ["Match app", "Default", "Snow Globe", "Aurora", "Cyberpunk", "Psychedelic", "Point Cloud", "The OG"];
    internal static readonly string[] ProcessingThemeNames = ["Match style", "Default dots", "Snow Globe", "Aurora", "Cyberpunk", "Psychedelic", "Point Cloud", "The OG"];

    private static Media.Brush MakeRadialWash(byte a, byte r, byte g, byte b, double stop)
    {
        var c = Media.Color.FromArgb(a, r, g, b);
        var brush = new Media.RadialGradientBrush
        {
            GradientStops = { new(c, stop), new(Media.Color.FromArgb(0, r, g, b), 1) }
        };
        brush.Freeze();
        return brush;
    }

    private static void SeedRibbon(VoiceRibbon ribbon, int steps, double stepSeconds, double baseLevel, double amp, double freq)
    {
        ribbon.Reset();
        for (int i = 0; i < steps; i++)
            ribbon.Update(RibbonPhase.Listening, i * stepSeconds, baseLevel + amp * Math.Pow(Math.Sin(i * freq), 2), true);
    }

    internal static FeedbackTheme ParseAnimation(string? name) =>
        name == "Orbit" ? FeedbackTheme.Cyberpunk : name == "Ember" ? FeedbackTheme.Psychedelic :
        Enum.TryParse<FeedbackTheme>(name, out var choice) && Enum.IsDefined(choice) ? choice : FeedbackTheme.Default;

    internal static bool IsValidIndicatorTheme(string? name) =>
        name == "Match" || (Enum.TryParse<FeedbackTheme>(name, out var choice) && Enum.IsDefined(choice));

    internal static string NormalizeIndicatorTheme(string? name) =>
        name == "Match" ? "Match" : ParseAnimation(name).ToString();

    internal static int IndicatorThemeIndex(string? name) =>
        name == "Match" ? 0 : (int)ParseAnimation(name) + 1;

    internal static string IndicatorThemeFromIndex(int index) =>
        index <= 0 ? "Match" : ((FeedbackTheme)Math.Clamp(index - 1, 0, ThemeNames.Length - 1)).ToString();

    private FeedbackTheme IndicatorThemeFor(string name) => name == "Match" ? _preset : ParseAnimation(name);
    private static FeedbackTheme? ProcessingThemeFor(string name) => name == "Match" ? null : ParseAnimation(name);
    private FeedbackTheme EffectiveIndicatorTheme => IndicatorThemeFor(_indicatorThemeSetting);
    private FeedbackTheme? EffectiveProcessingOverride => ProcessingThemeFor(_processingThemeSetting);
    private OverlayStyle ShownStyle => _hoverStyle ?? _overlayStyle;
    private FeedbackTheme ShownIndicatorTheme => IndicatorThemeFor(_hoverIndicator ?? _indicatorThemeSetting);
    private FeedbackTheme? ShownProcessing => ProcessingThemeFor(_hoverProcessing ?? _processingThemeSetting);

    // Report the entry under the pointer or keyboard highlight while a list is
    // open, and null once it closes.
    private static void WatchHover(System.Windows.Controls.ComboBox picker, Action<int?> show)
    {
        int? last = null;
        void Track(object source)
        {
            if (!picker.IsDropDownOpen || source is not DependencyObject element ||
                ItemsControl.ContainerFromElement(picker, element) is not ComboBoxItem row) return;
            int index = picker.ItemContainerGenerator.IndexFromContainer(row);
            if (index >= 0 && index != last) show(last = index);
        }
        picker.AddHandler(MouseMoveEvent, new System.Windows.Input.MouseEventHandler((_, e) => Track(e.OriginalSource)), true);
        picker.AddHandler(GotKeyboardFocusEvent, new System.Windows.Input.KeyboardFocusChangedEventHandler((_, e) => Track(e.OriginalSource)), true);
        picker.DropDownClosed += (_, _) => { if (last != null) show(last = null); };
    }

    internal void HoverStyle(int? index)
    {
        _hoverStyle = index is { } i ? (OverlayStyle)i : null;
        RefreshBarPreview(false, index != null);
    }

    private void RefreshBarPreview(bool processingOnly, bool play)
    {
        _indicatorSampleTime.Reset();
        _previewProcessingOnly = false;
        ApplyOverlaySettings();
        if (play && !_layoutOnly) PreviewIndicator(processingOnly);
    }

    private void HoverTheme(int? index)
    {
        _hoverTheme = index is { } i ? (FeedbackTheme)i : null;
        _sampleTime.Reset();
        ShowSampleArt();
        if (index != null && !_layoutOnly) PreviewAnimation();
    }

    private void ShowSampleArt()
    {
        var theme = _hoverTheme ?? _preset;
        bool hc = SystemParameters.HighContrast;
        SampleArtFrame.Background = hc ? System.Windows.SystemColors.WindowBrush
            : theme != FeedbackTheme.Default ? FeedbackPalette.For(theme).Panel(false, 224)
            : FeedbackPalette.Paint(_previewIsLight ? 0xe9eef6 : 0x10131d, 232);
        SampleArtFrame.BorderThickness = new Thickness(hc ? 1 : 0.75);
        SampleArtFrame.BorderBrush = hc ? System.Windows.SystemColors.WindowTextBrush
            : theme != FeedbackTheme.Default ? FeedbackPalette.Paint(FeedbackPalette.For(theme).First, 24)
            : FeedbackPalette.Paint(_previewIsLight ? 0x162036 : 0xffffff, 14);
        SampleArt.Preset = theme;
        SeedRibbon(SampleArt, 11, 0.07, 0.17, 0.65, 0.78);
    }

    internal static OverlayStyle ParseOverlayStyle(string? name) =>
        Enum.TryParse<OverlayStyle>(name, out var choice) && Enum.IsDefined(choice) ? choice : OverlayStyle.Studio;

    internal static OverlayPosition ParseOverlayPosition(string? name) =>
        Enum.TryParse<OverlayPosition>(name, out var choice) && Enum.IsDefined(choice) ? choice : OverlayPosition.Caret;

    internal const int SmallestBar = 80, LargestBar = 200, BarStep = 10;
    internal static int ParseBarSize(int percent) =>
        (int)Math.Round(Math.Clamp(percent, SmallestBar, LargestBar) / (double)BarStep) * BarStep;
    private double BarScale => ParseBarSize((int)BarSizeChoice.Value) / 100d;

    private void ApplyBarSize()
    {
        BarSizeLabel.Text = $"{BarSizeChoice.Value:0}%";
        _overlay.BarScale = BarScale;
        if (_floating != null) _floating.BarScale = BarScale;
    }

    private void InitAnimations(bool layoutOnly)
    {
        _initializingVisuals = true;
        _preset = ParseAnimation(_settings.Animation);
        _indicatorThemeSetting = NormalizeIndicatorTheme(_settings.IndicatorTheme);
        _processingThemeSetting = NormalizeIndicatorTheme(_settings.ProcessingTheme);
        _overlayStyle = ParseOverlayStyle(_settings.OverlayStyle);
        _overlayPosition = ParseOverlayPosition(_settings.OverlayPosition);
        AnimationChoice.ItemsSource = ThemeNames;
        AnimationChoice.SelectedIndex = (int)_preset;
        IndicatorThemeChoice.ItemsSource = IndicatorThemeNames;
        IndicatorThemeChoice.SelectedIndex = IndicatorThemeIndex(_indicatorThemeSetting);
        ProcessingThemeChoice.ItemsSource = ProcessingThemeNames;
        ProcessingThemeChoice.SelectedIndex = IndicatorThemeIndex(_processingThemeSetting);
        OverlayStyleChoice.ItemsSource = OverlayStyleNames;
        SetOverlayStyleSelection(_overlayStyle);
        OverlayPositionChoice.ItemsSource = OverlayPositionNames;
        SetOverlayPositionSelection(_overlayPosition);
        (BarSizeChoice.Minimum, BarSizeChoice.Maximum, BarSizeChoice.TickFrequency) = (SmallestBar, LargestBar, BarStep);
        BarSizeChoice.Value = ParseBarSize(_settings.BarSize);
        ApplyBarSize();
        _initializingVisuals = false;
        WatchHover(AnimationChoice, HoverTheme);
        WatchHover(OverlayStyleChoice, HoverStyle);
        WatchHover(IndicatorThemeChoice, index =>
        {
            _hoverIndicator = index is { } i ? IndicatorThemeFromIndex(i) : null;
            RefreshBarPreview(false, index != null);
        });
        WatchHover(ProcessingThemeChoice, index =>
        {
            _hoverProcessing = index is { } i ? IndicatorThemeFromIndex(i) : null;
            RefreshBarPreview(true, index != null);
        });

        ApplyAnimation();

        _animationClock.Tick += (_, _) => DrawFeedback();
        IsVisibleChanged += (_, _) => DrawFeedback();
        StateChanged += (_, _) => DrawFeedback();
        HomePage.IsVisibleChanged += (_, _) => DrawFeedback();
        Activity.IsVisibleChanged += (_, _) => DrawFeedback();
        SampleArt.IsVisibleChanged += (_, _) => DrawFeedback();
        OverlayPreviewFrame.IsVisibleChanged += (_, _) => DrawFeedback();
        OverlayStyleChoice.SelectionChanged += (_, _) =>
        {
            if (_initializingVisuals || OverlayStyleChoice.SelectedIndex < 0) return;
            _indicatorSampleTime.Reset();
            _previewProcessingOnly = false;
            _overlayStyle = (OverlayStyle)OverlayStyleChoice.SelectedIndex;
            ApplyOverlaySettings();
            if (_loadingPreferences || layoutOnly) return;
            PreviewIndicator();
            _settings.OverlayStyle = _overlayStyle.ToString();
            SaveSettings();
        };
        OverlayPositionChoice.SelectionChanged += (_, _) =>
        {
            if (_initializingVisuals || OverlayPositionChoice.SelectedIndex < 0) return;
            _overlayPosition = (OverlayPosition)OverlayPositionChoice.SelectedIndex;
            ApplyOverlaySettings();
            if (_loadingPreferences || layoutOnly) return;
            _settings.OverlayPosition = _overlayPosition.ToString();
            SaveSettings();
        };
        BarSizeChoice.ValueChanged += (_, _) =>
        {
            ApplyBarSize();
            if (_initializingVisuals || _loadingPreferences || layoutOnly) return;
            // Show the result at its real size. A recording bar that is open already does.
            if (_floating == null && !_overlay.Sampling) ShowBarSample();
            _settings.BarSize = (int)BarSizeChoice.Value;
            SaveSettingsBackground();
        };
        IndicatorThemeChoice.SelectionChanged += (_, _) =>
        {
            if (_initializingVisuals || IndicatorThemeChoice.SelectedIndex < 0) return;
            _indicatorSampleTime.Reset();
            _previewProcessingOnly = false;
            _indicatorThemeSetting = IndicatorThemeFromIndex(IndicatorThemeChoice.SelectedIndex);
            ApplyOverlaySettings();
            if (_loadingPreferences || layoutOnly) return;
            PreviewIndicator();
            _settings.IndicatorTheme = _indicatorThemeSetting;
            SaveSettings();
        };
        ProcessingThemeChoice.SelectionChanged += (_, _) =>
        {
            if (_initializingVisuals || ProcessingThemeChoice.SelectedIndex < 0) return;
            _indicatorSampleTime.Reset();
            _processingThemeSetting = IndicatorThemeFromIndex(ProcessingThemeChoice.SelectedIndex);
            ApplyOverlaySettings();
            if (_loadingPreferences || layoutOnly) return;
            PreviewIndicator(processingOnly: true);
            _settings.ProcessingTheme = _processingThemeSetting;
            SaveSettings();
        };
        AnimationChoice.SelectionChanged += (_, _) =>
        {
            if (AnimationChoice.SelectedIndex < 0) return;
            _preset = (FeedbackTheme)AnimationChoice.SelectedIndex;
            ApplyAnimation(triggerDraw: _loadingPreferences);
            if (_loadingPreferences) return;
            PreviewAnimation();
            if (layoutOnly) return;
            _settings.Animation = _preset.ToString();
            SaveSettings();
        };
    }

    internal void SetOverlayStyleSelection(OverlayStyle style)
    {
        _overlayStyle = style;
        OverlayStyleChoice.SelectedIndex = (int)style;
    }

    internal void SetOverlayPositionSelection(OverlayPosition position)
    {
        _overlayPosition = position;
        OverlayPositionChoice.SelectedIndex = (int)position;
    }

    private void ApplyOverlaySettings()
    {
        if (OverlayPreviewFrame == null) return;
        var indicatorTheme = ShownIndicatorTheme;
        var style = ShownStyle;
        _overlay.IndicatorTheme = EffectiveIndicatorTheme;
        _overlay.ProcessingOverride = EffectiveProcessingOverride;
        _overlay.PositionMode = _overlayPosition;
        _overlay.StylePreset = _overlayStyle;

        bool hc = SystemParameters.HighContrast;
        bool light = TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush ink && ink.Color.R < 128;
        bool custom = OverlayVisual.IsCustom(style);
        _previewIsLight = light;
        _previewHc = hc;
        _previewDotListen = indicatorTheme != FeedbackTheme.Default ? FeedbackPalette.Paint(FeedbackPalette.For(indicatorTheme).First) : FeedbackPalette.Paint(0xec484e);
        _previewDotProcess = indicatorTheme != FeedbackTheme.Default ? FeedbackPalette.Paint(FeedbackPalette.For(indicatorTheme).Last) : Media.Brushes.DeepSkyBlue;

        if (!_sampleTime.IsRunning) ShowSampleArt();

        var (w, h, r) = RecordingOverlay.DimensionsFor(style);
        OverlayPreviewFrame.Width = w;
        OverlayPreviewFrame.Height = h;
        OverlayPreviewFrame.CornerRadius = new CornerRadius(r);
        OverlayPreviewCustom.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        if (custom) RecordingOverlay.LayoutProcessRibbon(OverlayPreviewProcessRibbon, style);
        else OverlayPreviewProcessRibbon.Visibility = Visibility.Collapsed;
        OverlayPreviewClassic.Visibility = custom ? Visibility.Collapsed : Visibility.Visible;
        OverlayPreviewClassic.Margin = style == OverlayStyle.Classic ? new Thickness(10, 0, 10, 0) : new Thickness(0);
        OverlayPreviewDot.Visibility = style == OverlayStyle.Classic ? Visibility.Visible : Visibility.Collapsed;
        OverlayPreviewDot.Margin = new Thickness(0);
        OverlayPreviewTextCol.Width = new GridLength(style == OverlayStyle.Classic ? 52 : 0);
        OverlayPreviewDotCol.Width = new GridLength(style == OverlayStyle.Classic ? 11 : 0);
        OverlayPreviewRibbon.Margin = style == OverlayStyle.Classic ? new Thickness(2, 4, 0, 4) : new Thickness(3, 1, 3, 1);
        System.Windows.Controls.Grid.SetColumn(OverlayPreviewTextHost, style == OverlayStyle.Classic ? 2 : 0);
        System.Windows.Controls.Grid.SetColumnSpan(OverlayPreviewTextHost, style == OverlayStyle.Classic ? 1 : 3);
        OverlayPreviewWash.Visibility = style == OverlayStyle.Frosted ? Visibility.Visible : Visibility.Collapsed;
        OverlayPreviewSheen.Visibility = style == OverlayStyle.Frosted && !hc ? Visibility.Visible : Visibility.Collapsed;
        OverlayPreviewTime.FontSize = style == OverlayStyle.Classic ? 11.5 : 10.5;
        OverlayPreviewRibbon.Preset = indicatorTheme;
        OverlayPreviewRibbon.LightTheme = light && (style == OverlayStyle.Frosted || indicatorTheme == FeedbackTheme.Default);
        if (!_indicatorSampleTime.IsRunning) ResetOverlayPreviewVisual(light, hc, custom, indicatorTheme);
        OverlayPreviewHint.Text = _overlayPosition switch
        {
            OverlayPosition.Caret => "Opens under the text box you are typing in, on any screen.",
            OverlayPosition.Cursor => "Follows your mouse pointer, on any screen.",
            _ => "Stays at the bottom center of your main screen."
        };
    }

    private void ResetOverlayPreviewVisual(bool light, bool hc, bool custom, FeedbackTheme indicatorTheme)
    {
        OverlayPreviewProcessRibbon.Visibility = Visibility.Collapsed;
        OverlayPreviewCustom.ExternalProcessingVisual = false;
        if (custom)
        {
            OverlayPreviewFrame.Background = Media.Brushes.Transparent;
            OverlayPreviewFrame.BorderThickness = new Thickness(0);
            OverlayPreviewCustom.StylePreset = ShownStyle;
            OverlayPreviewCustom.ThemePreset = indicatorTheme;
            OverlayPreviewCustom.LightTheme = light;
            OverlayPreviewCustom.SetPreviewState(RibbonPhase.Listening, 14, 14, 0.62, "", false, RecordingLimit.TotalSeconds);
            return;
        }

        if (ShownStyle == OverlayStyle.Frosted)
        {
            bool darkGlass = light && !hc && indicatorTheme is not (FeedbackTheme.Default or FeedbackTheme.TheOG);
            OverlayPreviewFrame.Background = hc ? System.Windows.SystemColors.WindowBrush
                : darkGlass ? FeedbackPalette.For(indicatorTheme).Panel(false, 220)
                : FeedbackPalette.Paint(light ? 0xf2f5fb : 0x161820, light ? (byte)214 : (byte)208);
            OverlayPreviewFrame.BorderBrush = hc ? System.Windows.SystemColors.WindowTextBrush
                : darkGlass ? FeedbackPalette.Paint(FeedbackPalette.For(indicatorTheme).First, 26)
                : FeedbackPalette.Paint(light ? 0x162036 : 0xffffff, 16);
            OverlayPreviewFrame.BorderThickness = new Thickness(hc ? 1 : 0.75);
            OverlayPreviewTime.Foreground = hc ? System.Windows.SystemColors.WindowTextBrush
                : darkGlass || !light ? Media.Brushes.White : FeedbackPalette.Paint(0x161b2a);
            OverlayPreviewWash.Fill = hc ? System.Windows.SystemColors.WindowBrush
                : darkGlass || !light ? DarkPreviewWash : LightPreviewWash;
            OverlayPreviewRibbon.LightTheme = light && !darkGlass;
        }
        else
        {
            var colors = FeedbackPalette.For(indicatorTheme);
            bool themed = indicatorTheme != FeedbackTheme.Default && !hc;
            OverlayPreviewFrame.Background = hc ? System.Windows.SystemColors.WindowBrush
                : themed ? colors.Panel(false, 228) : FeedbackPalette.Paint(light ? 0xf5f7fb : 0x11131a, 228);
            OverlayPreviewFrame.BorderBrush = hc ? System.Windows.SystemColors.WindowTextBrush
                : themed ? FeedbackPalette.Paint(colors.First, 26) : FeedbackPalette.Paint(light ? 0x162036 : 0xffffff, 16);
            OverlayPreviewFrame.BorderThickness = new Thickness(hc ? 1 : 0.75);
            OverlayPreviewTime.Foreground = hc ? System.Windows.SystemColors.WindowTextBrush
                : themed || !light ? Media.Brushes.White : FeedbackPalette.Paint(0x161b2a);
            OverlayPreviewDot.Fill = hc ? System.Windows.SystemColors.HighlightBrush : _previewDotListen;
        }
        OverlayPreviewTime.Text = "00:14";
        OverlayPreviewRibbon.Preset = indicatorTheme;
        OverlayPreviewRibbon.LightTheme = light && (ShownStyle == OverlayStyle.Frosted || indicatorTheme == FeedbackTheme.Default);
        SeedRibbon(OverlayPreviewRibbon, 9, 0.07, 0.2, 0.58, 0.72);
    }

    private void TestOverlayLive_Click(object sender, RoutedEventArgs e) => ShowBarSample();

    private void ShowBarSample()
    {
        if (_layoutOnly || _closing || _state is State.Recording or State.Processing || _answer != null || Tour.Visibility == Visibility.Visible) return;
        _overlay.IndicatorTheme = EffectiveIndicatorTheme;
        _overlay.ProcessingOverride = EffectiveProcessingOverride;
        _overlay.PreviewLive(_overlayStyle, _overlayPosition);
    }

    private void ApplyAnimation(bool triggerDraw = true)
    {
        HeroArt.Preset = ActivityArt.Preset = _preset;
        ApplyGlass();
        HeroArt.Update(RibbonPhase.Listening, .8, .46, false);
        Activity.Visibility = HasActivity ? Visibility.Visible : Visibility.Collapsed;
        if (triggerDraw) DrawFeedback();
    }

    private bool HasActivity => _preset != FeedbackTheme.Default && _state is State.Meeting or State.Processing or State.Recording;

    private void RefreshAnimationState()
    {
        if (HasActivity) _activityTime.Restart();
        else _activityTime.Reset();
        if (!HasActivity) HeroArt.Update(RibbonPhase.Listening, .8, .46, false);
        Activity.Visibility = HasActivity ? Visibility.Visible : Visibility.Collapsed;
        ActivityLabel.Text = _state switch
        {
            State.Meeting => _quickMemo?"Recording memo":"Recording meeting", State.Recording => "Listening",
            State.Processing => "Transcribing", _ => ""
        };
        DrawFeedback();
    }

    private void PreviewAnimation_Hover(object sender, System.Windows.Input.MouseEventArgs e) { if (!_sampleTime.IsRunning) PreviewAnimation(); }
    private void PreviewIndicator_Hover(object sender, System.Windows.Input.MouseEventArgs e) { if (!_indicatorSampleTime.IsRunning) PreviewIndicator(); }

    private void PreviewAnimation()
    {
        _sampleTime.Restart();
        DrawFeedback();
    }

    private void PreviewIndicator(bool processingOnly = false)
    {
        _previewProcessingOnly = processingOnly;
        _lastIndSec = -1;
        _lastIndListen = null;
        _indicatorSampleTime.Restart();
        DrawFeedback();
    }

    // WPF leaves IsVisible true for children scrolled outside a viewport.
    // The Record and Settings pages only scroll vertically.
    internal static bool InViewport(double top, double height, double viewportHeight) =>
        height > 0 && viewportHeight > 0 && top < viewportHeight && top + height > 0;

    private static bool OnScreen(FrameworkElement element, ScrollViewer viewport) =>
        element.IsVisible && viewport.IsVisible &&
        InViewport(element.TranslatePoint(new System.Windows.Point(), viewport).Y, element.ActualHeight, viewport.ActualHeight);

    internal static bool AnimateActivity(bool motion, bool active, bool mainArt, bool floatingArt) =>
        motion && active && (mainArt || floatingArt);

    private void DrawFeedback()
    {
        if (_closing) { _animationClock.Stop(); return; }
        bool visible = IsVisible && WindowState != WindowState.Minimized;
        bool motion = SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

        double preview = _sampleTime.Elapsed.TotalSeconds;
        if (_sampleTime.IsRunning)
        {
            if (!visible || !OnScreen(SampleArt, SettingsPage) || preview >= 5 || !motion)
            {
                _sampleTime.Reset();
                ShowSampleArt();
            }
            else
            {
                bool listen = preview < 2.7;
                SampleArt.Update(listen ? RibbonPhase.Listening : RibbonPhase.Processing,
                    listen ? preview : preview - 2.7, .12 + .74 * Math.Pow(Math.Sin(preview * 5), 2), true);
            }
        }

        double indPreview = _indicatorSampleTime.Elapsed.TotalSeconds;
        if (_indicatorSampleTime.IsRunning)
        {
            var indicatorTheme = ShownIndicatorTheme;
            var procOverride = ShownProcessing;
            var style = ShownStyle;
            bool customOverlay = OverlayVisual.IsCustom(style);
            double duration = _previewProcessingOnly ? 3.6 : 5.0;
            if (!visible || !OnScreen(OverlayPreviewFrame, SettingsPage) || indPreview >= duration || !motion)
            {
                _indicatorSampleTime.Reset();
                _previewProcessingOnly = false;
                _lastIndSec = -1;
                _lastIndListen = null;
                ResetOverlayPreviewVisual(_previewIsLight, _previewHc, customOverlay, indicatorTheme);
            }
            else
            {
                bool listen = !_previewProcessingOnly && indPreview < 1.8;
                double phaseSec = _previewProcessingOnly ? indPreview : (listen ? indPreview : indPreview - 1.8);
                if (_lastIndListen != listen)
                {
                    _lastIndListen = listen;
                    if (!customOverlay)
                    {
                        OverlayPreviewDot.Fill = listen ? _previewDotListen : _previewDotProcess;
                        if (!listen) OverlayPreviewTime.Text = "Working…";
                    }
                }
                if (customOverlay)
                {
                    bool useExternal = !listen && procOverride.HasValue && !_previewHc;
                    OverlayPreviewCustom.ExternalProcessingVisual = useExternal;
                    OverlayPreviewCustom.ThemePreset = indicatorTheme;
                    string status = listen || style is OverlayStyle.Helix or OverlayStyle.Stream
                        ? ""
                        : (style == OverlayStyle.Halo ? "Working…" : "Transcribing");
                    OverlayPreviewCustom.SetPreviewState(
                        listen ? RibbonPhase.Listening : RibbonPhase.Processing,
                        listen ? 14 + indPreview : phaseSec,
                        phaseSec,
                        .20 + .72 * Math.Pow(Math.Sin(indPreview * 4.6), 2),
                        status,
                        true,
                        RecordingLimit.TotalSeconds);
                    if (useExternal)
                    {
                        RecordingOverlay.LayoutProcessRibbon(OverlayPreviewProcessRibbon, style);
                        OverlayPreviewProcessRibbon.Preset = procOverride!.Value;
                        OverlayPreviewProcessRibbon.LightTheme = false;
                        OverlayPreviewProcessRibbon.Visibility = Visibility.Visible;
                        OverlayPreviewProcessRibbon.Update(RibbonPhase.Processing, phaseSec, .45, true);
                    }
                    else
                    {
                        OverlayPreviewProcessRibbon.Visibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    int sec = 14 + (int)indPreview;
                    if (listen && sec != _lastIndSec)
                    {
                        _lastIndSec = sec;
                        OverlayPreviewTime.Text = $"00:{sec:00}";
                    }
                    var activePreset = !listen && procOverride is { } pt ? pt : indicatorTheme;
                    OverlayPreviewRibbon.Preset = activePreset;
                    if (style == OverlayStyle.Frosted && _previewIsLight && !_previewHc)
                    {
                        bool darkGlass = activePreset is not (FeedbackTheme.Default or FeedbackTheme.TheOG);
                        OverlayPreviewRibbon.LightTheme = !darkGlass;
                        OverlayPreviewFrame.Background = darkGlass
                            ? FeedbackPalette.For(activePreset).Panel(false, 220)
                            : FeedbackPalette.Paint(0xf2f5fb, 214);
                        OverlayPreviewFrame.BorderBrush = darkGlass
                            ? FeedbackPalette.Paint(FeedbackPalette.For(activePreset).First, 26)
                            : FeedbackPalette.Paint(0x162036, 16);
                        OverlayPreviewTime.Foreground = darkGlass ? Media.Brushes.White : FeedbackPalette.Paint(0x161b2a);
                        OverlayPreviewWash.Fill = darkGlass ? DarkPreviewWash : LightPreviewWash;
                    }
                    else
                    {
                        OverlayPreviewRibbon.LightTheme = _previewIsLight && (style == OverlayStyle.Frosted || indicatorTheme == FeedbackTheme.Default);
                    }
                    OverlayPreviewRibbon.Update(listen ? RibbonPhase.Listening : RibbonPhase.Processing,
                        phaseSec, .15 + .72 * Math.Pow(Math.Sin(indPreview * 5), 2), true);
                }
            }
        }

        double seconds = _activityTime.Elapsed.TotalSeconds;
        // A minimized WPF window remains IsVisible. The Library also hides
        // the title-bar waveform. Resume via visibility/state events rather
        // than waking the dispatcher 25 times a second to check again.
        _floating?.ObserveFeedback(this);
        bool recorder = _floating is { IsVisible: true, WindowState: not WindowState.Minimized };
        bool main = visible && HasActivity && Activity.IsVisible;
        bool animate = AnimateActivity(motion, HasActivity, main, recorder);
        if (_meeting != null && _meeting.MeterEnabled != animate) _meeting.MeterEnabled = animate;
        double level = !animate ? 0 : _state == State.Recording ? _capture?.Level ?? 0 : _meeting?.Level ?? 0;
        if (main)
        {
            bool hero = OnScreen(HeroArt, HomePage);
            ActivityArt.Visibility = hero ? Visibility.Collapsed : Visibility.Visible;
            var art = hero ? HeroArt : ActivityArt;
            art.LightTheme = !hero && Foreground is Media.SolidColorBrush ink && ink.Color.R < 128;
            art.Update(_state == State.Processing ? RibbonPhase.Processing : RibbonPhase.Listening,
                seconds, level, motion);
        }
        if (recorder) _floating!.DrawFeedback(_preset, seconds, motion, level);
        _animationClock.IsEnabled = !_closing && motion &&
            (_sampleTime.IsRunning || _indicatorSampleTime.IsRunning || animate);
    }

    internal void RecorderVisibilityChanged(MeetingIndicator sender)
    {
        if (sender == _floating) DrawFeedback();
    }
}

public partial class MeetingIndicator
{
    private bool _watchingFeedback;
    internal void ObserveFeedback(MainWindow host)
    {
        if (_watchingFeedback) return;
        _watchingFeedback = true;
        StateChanged += (_, _) => host.RecorderVisibilityChanged(this);
        IsVisibleChanged += (_, _) => host.RecorderVisibilityChanged(this);
    }

    internal void DrawFeedback(FeedbackTheme theme, double seconds, bool motion, double level = .32)
    {
        if (_savedFolder != null) return;
        if (MeetingArt.Preset != theme && !SystemParameters.HighContrast)
        {
            var colors = FeedbackPalette.For(theme);
            Surface.BorderThickness = new Thickness(0.75);
            Surface.BorderBrush = FeedbackPalette.Paint(theme == FeedbackTheme.Default ? 0xffffff : colors.First, theme == FeedbackTheme.Default ? (byte)18 : (byte)26);
            Surface.Background = theme == FeedbackTheme.Default ? FeedbackPalette.Paint(0x111319) : colors.Panel(false);
        }
        MeetingArt.Preset = theme;
        bool show = theme != FeedbackTheme.Default && !SystemParameters.HighContrast;
        if (show != (MeetingArt.Visibility == Visibility.Visible))
        {
            MeetingArt.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            LightHost.Width = show ? 46 : 24;
            Halo.Visibility = show || _processing ? Visibility.Collapsed : Visibility.Visible;
            ShowStageIcon();
            RedDot.HorizontalAlignment = show ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Center;
            RedDot.VerticalAlignment = show ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            Fit();
        }
        if (!show) return;
        MeetingArt.Update(_processing ? RibbonPhase.Processing : RibbonPhase.Listening, seconds, level, motion);
    }
}
