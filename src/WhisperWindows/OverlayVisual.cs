using System.Globalization;
using System.Windows;
using Media = System.Windows.Media;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WhisperWindows;

internal enum OverlayStyle { Frosted, Studio, Halo, Island, Classic, Helix, Stream }

internal enum OverlayPosition { Caret, Cursor, BottomCenter }

// Renders the Studio, Halo, Island, Helix, and Stream recording indicators with compact,
// recording-native geometry tinted by the active FeedbackTheme.
internal sealed class OverlayVisual : FrameworkElement
{
    private const int StudioBars = 14;
    private const int HelixColumns = 11;
    private const int StreamWidth = 224;
    private const int StreamHeight = 60;
    private const int StreamParticles = 960;
    private const double SampleInterval = 0.065;

    internal static bool IsCustom(OverlayStyle style) =>
        style is OverlayStyle.Studio or OverlayStyle.Halo or OverlayStyle.Island or OverlayStyle.Helix or OverlayStyle.Stream;

    private readonly double[] _bars = new double[StudioBars];
    private double _lastBarSample = -1;
    private double _lastSeconds;
    private RibbonPhase _phase;
    private double _phaseSeconds;
    private double _level;
    private double _limitSeconds = 180;
    private bool _silent;
    private bool _lightTheme;
    private bool _motion = true;
    private bool _seededForPreview;
    private bool _externalProcessing;
    private string _statusText = "";
    private OverlayStyle _style = OverlayStyle.Studio;
    private FeedbackTheme _theme = FeedbackTheme.Default;

    private static readonly Media.Typeface UiFace = new(new Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Media.Typeface BoldNum = new(new Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
        FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    // Cached static brushes, pens, and unit geometries (zero per-frame allocs at 40 Hz).
    private static readonly Media.SolidColorBrush StudioOuterBrush = Brush(234, 14, 15, 19);
    private static readonly Media.SolidColorBrush StudioDialWell = Brush(238, 9, 10, 13);
    private static readonly Media.SolidColorBrush StudioScreenFill = Brush(232, 8, 9, 12);
    private static readonly Media.SolidColorBrush HaloPillFill = Brush(232, 10, 11, 15);
    private static readonly Media.SolidColorBrush IslandPillFill = Brush(234, 9, 10, 14);
    private static readonly Media.SolidColorBrush MutedPillFill = Brush(232, 9, 10, 13);
    private static readonly Media.SolidColorBrush TrackDim = Brush(215, 34, 36, 44);
    private static readonly Media.SolidColorBrush HelixCoreDefault = Brush(234, 232, 236, 244);
    private static readonly Media.SolidColorBrush HelixCoreSilent = Brush(218, 235, 174, 76);
    private static readonly Media.Pen HelixFilamentDefault = Pen(64, 226, 232, 244, 0.75, true);
    private static readonly Media.Pen HelixFilamentSilent = Pen(54, 235, 174, 76, 0.75, true);
    private static readonly Media.RadialGradientBrush HelixGlowDefault = Freeze(new Media.RadialGradientBrush(
        Media.Color.FromArgb(88, 245, 247, 255), Media.Color.FromArgb(0, 245, 247, 255)));
    private static readonly Media.RadialGradientBrush HelixGlowSilent = Freeze(new Media.RadialGradientBrush(
        Media.Color.FromArgb(74, 235, 174, 76), Media.Color.FromArgb(0, 235, 174, 76)));
    private static readonly Media.Pen MutedRimDark = Pen(14, 255, 255, 255, 0.65);
    private static readonly Media.Pen MutedRimLight = Pen(20, 20, 24, 34, 0.75);
    private static readonly (float R, float G, float B)[] DefaultStreamPalette =
    [
        (0.92f, 0.43f, 0.46f), // muted coral-crimson
        (0.95f, 0.80f, 0.36f), // muted warm amber-gold
        (0.32f, 0.84f, 0.84f), // muted sea-cyan
        (0.49f, 0.50f, 0.94f)  // muted periwinkle-violet
    ];
    private static readonly StreamParticle[] StreamSeeds = BuildStreamSeeds();

    private readonly record struct StreamParticle(byte Band, float U, float Speed, float Radial, float Phase, float Bright, bool Streak);

    private static StreamParticle[] BuildStreamSeeds()
    {
        var arr = new StreamParticle[StreamParticles];
        uint rng = 0x51A7BEEFu;
        float Next()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng & 0x00FFFFFF) / 16777216f;
        }
        for (int i = 0; i < StreamParticles; i++)
        {
            byte band = (byte)(i & 3);
            float u = Next();
            float speed = 0.24f + Next() * 0.20f;
            float radial = (Next() - 0.5f) * 2f;
            float phase = Next() * MathF.Tau;
            float bright = 0.48f + Next() * 0.52f;
            bool streak = (i % 3) != 0;
            arr[i] = new StreamParticle(band, u, speed, radial, phase, bright, streak);
        }
        return arr;
    }
    private static readonly Media.SolidColorBrush TextWhite = Brush(230, 224, 228, 236);
    private static readonly Media.SolidColorBrush TextPureWhite = Brush(246, 248, 252, 255);
    private static readonly Media.SolidColorBrush TextDark = Brush(255, 14, 18, 28);
    private static readonly Media.SolidColorBrush TextMuted = Brush(168, 186, 194, 208);
    private static readonly Media.SolidColorBrush DefaultListen = Brush(236, 216, 84, 90);
    private static readonly Media.SolidColorBrush StudioBarDefault = Brush(196, 202, 208, 218);
    private static readonly Media.SolidColorBrush StudioBarDim = Brush(42, 188, 194, 208);

    private static readonly Media.Pen OuterPenDark = Pen(16, 255, 255, 255, 0.7);
    private static readonly Media.Pen OuterPenLight = Pen(20, 16, 20, 30, 0.75);
    private static readonly Media.Pen RimPenDark = Pen(14, 255, 255, 255, 0.65);
    private static readonly Media.Pen RimPenLight = Pen(18, 16, 20, 30, 0.7);
    private static readonly Media.Pen DialWellPen = Pen(12, 255, 255, 255, 0.6);
    private static readonly Media.Pen ScreenBorderPen = Pen(10, 255, 255, 255, 0.6);
    private static readonly Media.Pen SpinnerTrackPen = Pen(36, 255, 255, 255, 1.5);
    private static readonly Media.Pen HaloTrackPen = Pen(210, 30, 32, 40, 2.5);
    private static readonly Media.Pen IslandCheckWhitePen = Pen(TextPureWhite, 1.7, true);
    private static readonly Media.Pen IslandCheckDarkPen = Pen(TextDark, 1.7, true);
    private static readonly Media.Pen IslandSpinnerWhitePen = Pen(TextPureWhite, 1.5, true);
    private static readonly Media.Pen IslandSpinnerDarkPen = Pen(TextDark, 1.5, true);

    private static readonly Media.LinearGradientBrush StudioSheen = Freeze(new Media.LinearGradientBrush(
        Media.Color.FromArgb(8, 255, 255, 255), Media.Color.FromArgb(0, 255, 255, 255), 90));
    private static readonly Media.PathGeometry StudioSpinnerGeo = ArcGeometry(new Point(0, 0), 4.6, 0, 120);
    private static readonly Media.PathGeometry IslandSpinnerGeo = ArcGeometry(new Point(0, 0), 3.6, 0, 190);
    private static readonly Media.PathGeometry StudioCheckGeo = BuildCheckGeometry(0.85);
    private static readonly Media.PathGeometry IslandCheckGeo = BuildCheckGeometry(0.68);

    // Dynamic palette caches keyed by active theme + phase + silent + lightTheme.
    private (FeedbackTheme Theme, RibbonPhase Phase, bool Silent, bool Light) _paletteKey;
    private Media.SolidColorBrush _accentBrush = DefaultListen;
    private Media.SolidColorBrush _badgeInkBrush = TextPureWhite;
    private bool _darkBadgeInk;
    private Media.RadialGradientBrush _bloomBrush = Freeze(new Media.RadialGradientBrush(
        Media.Color.FromArgb(100, 236, 72, 78), Media.Color.FromArgb(0, 236, 72, 78)));
    private Media.RadialGradientBrush _dotHaloBrush = Freeze(new Media.RadialGradientBrush(
        Media.Color.FromArgb(72, 236, 72, 78), Media.Color.FromArgb(0, 236, 72, 78)));
    private Media.Pen _ringPen = Pen(255, 236, 72, 78, 2.8, true);
    private Media.Pen _ringGlowPen = Pen(46, 236, 72, 78, 5.4, true);
    private Media.Pen _needlePen = Pen(240, 236, 72, 78, 1.35);
    private Media.Pen _spinnerPen = Pen(255, 74, 178, 255, 1.9, true);
    private Media.Pen _checkPen = Pen(255, 56, 206, 144, 1.9, true);
    private Media.Pen _themeBorderPen = OuterPenDark;
    private Media.Brush _barFillBrush = StudioBarDefault;
    private Media.SolidColorBrush _helixCoreBrush = HelixCoreDefault;
    private Media.RadialGradientBrush _helixGlowBrush = HelixGlowDefault;
    private Media.Pen _helixFilamentPen = HelixFilamentDefault;
    // Shared STA UI-thread scratch buffers so thumbnails and previews stay tiny.
    private static readonly float[] StreamR = new float[StreamWidth * StreamHeight];
    private static readonly float[] StreamG = new float[StreamWidth * StreamHeight];
    private static readonly float[] StreamB = new float[StreamWidth * StreamHeight];
    private static readonly float[] StreamA = new float[StreamWidth * StreamHeight];
    private static readonly int[] StreamPixels = new int[StreamWidth * StreamHeight];
    private System.Windows.Media.Imaging.WriteableBitmap? _streamBitmap;
    private (float R, float G, float B)[] _streamPalette = DefaultStreamPalette;

    // Reusable transforms and per-instance caches.
    private readonly Media.TranslateTransform _translate = new();
    private readonly Media.RotateTransform _rotate = new();
    private readonly Media.TransformGroup _spinGroup;
    private Rect _cachedScreenRect;
    private Media.RectangleGeometry? _cachedScreenClip;
    private (Rect Track, double Radius, double Start, double Len) _arcKey;
    private Media.StreamGeometry? _cachedArc;
    private readonly Dictionary<(string Text, int Face, double Size, uint Color), Media.FormattedText> _staticText = new();
    private readonly Dictionary<(string Text, int Face, double Size, uint Color), Media.FormattedText> _dynamicText = new();
    private double _dpi = 1;
    private int _lastCompactSec = -1;
    private string _lastCompactStr = "0:00";
    private int _lastHaloSec = -1;
    private string _lastHaloStr = "0s";
    private int _lastRemSec = -1;
    private string _lastRemStr = "~3m";
    private int _lastRawSec = -1;
    private string _lastRawStr = "0";

    public OverlayVisual()
    {
        _spinGroup = new Media.TransformGroup { Children = { _rotate, _translate } };
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpi = newDpi.PixelsPerDip > 0 ? newDpi.PixelsPerDip : 1;
        _staticText.Clear();
        _dynamicText.Clear();
        InvalidateVisual();
    }

    internal OverlayStyle StylePreset
    {
        get => _style;
        set { if (_style != value) { _style = value; InvalidateVisual(); } }
    }

    internal FeedbackTheme ThemePreset
    {
        get => _theme;
        set { if (_theme != value) { _theme = value; InvalidateVisual(); } }
    }

    internal bool LightTheme
    {
        get => _lightTheme;
        set { if (_lightTheme != value) { _lightTheme = value; InvalidateVisual(); } }
    }

    internal bool ExternalProcessingVisual
    {
        get => _externalProcessing;
        set { if (_externalProcessing != value) { _externalProcessing = value; InvalidateVisual(); } }
    }

    internal void Reset()
    {
        Array.Clear(_bars);
        _lastBarSample = -1;
        _lastSeconds = 0;
        _level = 0;
        _silent = false;
        _seededForPreview = false;
        _statusText = "";
    }

    internal void SeedPreview()
    {
        for (int i = 0; i < StudioBars; i++)
        {
            double wave = 0.22 + 0.72 * Math.Pow(Math.Sin(i * 0.64 + 0.35), 2) * (0.58 + 0.42 * Math.Sin(i * 0.31 + 0.5));
            _bars[i] = Math.Clamp(wave, 0.14, 0.94);
        }
        _lastBarSample = _lastSeconds;
        _seededForPreview = true;
    }

    internal void SetPreviewState(RibbonPhase phase, double elapsedSeconds, double phaseSeconds, double level,
        string statusText, bool motion, double limitSeconds = 180)
    {
        bool wasListening = _phase == RibbonPhase.Listening;
        _phase = phase;
        _lastSeconds = Math.Max(0, elapsedSeconds);
        _phaseSeconds = Math.Max(0, phaseSeconds);
        _level = Math.Clamp(level, 0, 1);
        _silent = false;
        _statusText = statusText;
        _motion = motion;
        _limitSeconds = Math.Max(1, limitSeconds);

        if (phase == RibbonPhase.Listening && (!_seededForPreview || !wasListening))
            SeedPreview();
        if (phase == RibbonPhase.Listening && motion && (_lastBarSample < 0 || elapsedSeconds - _lastBarSample >= SampleInterval))
        {
            Array.Copy(_bars, 1, _bars, 0, StudioBars - 1);
            _bars[^1] = Math.Clamp(0.14 + Math.Sqrt(_level) * 0.82, 0.14, 0.96);
            _lastBarSample = elapsedSeconds;
        }
        InvalidateVisual();
    }

    internal void Update(RibbonPhase phase, double elapsedSeconds, double phaseSeconds, double level,
        bool silent, string statusText, bool motion, double limitSeconds = 180)
    {
        if (phase == RibbonPhase.Listening && (_phase != RibbonPhase.Listening || elapsedSeconds < _lastSeconds))
            Reset();
        _seededForPreview = false;
        _phase = phase;
        _lastSeconds = Math.Max(0, elapsedSeconds);
        _phaseSeconds = Math.Max(0, phaseSeconds);
        _level = Math.Clamp(level, 0, 1);
        _silent = silent;
        _statusText = statusText;
        _motion = motion;
        _limitSeconds = Math.Max(1, limitSeconds);

        if (phase == RibbonPhase.Listening && (_lastBarSample < 0 || elapsedSeconds - _lastBarSample >= SampleInterval))
        {
            Array.Copy(_bars, 1, _bars, 0, StudioBars - 1);
            double shaped = motion ? Math.Clamp(0.10 + Math.Sqrt(_level) * 0.86, 0.10, 0.98) : 0.36;
            _bars[^1] = shaped;
            _lastBarSample = elapsedSeconds;
        }
        InvalidateVisual();
    }

    private void SyncThemePalette()
    {
        var key = (_theme, _phase, _silent, _lightTheme);
        if (_paletteKey == key) return;
        _paletteKey = key;

        bool custom = _theme != FeedbackTheme.Default;
        var pal = FeedbackPalette.For(_theme);
        Media.Color accent = _silent && _phase == RibbonPhase.Listening ? Media.Color.FromRgb(230, 168, 72)
            : _phase switch
            {
                RibbonPhase.Listening => custom ? FeedbackPalette.Tone(pal.First) : Media.Color.FromRgb(216, 84, 90),
                RibbonPhase.Processing => custom ? FeedbackPalette.Tone(pal.Last) : Media.Color.FromRgb(86, 168, 232),
                _ => Media.Color.FromRgb(68, 190, 140)
            };

        _accentBrush = Freeze(new Media.SolidColorBrush(accent));
        double luma = (accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114) / 255.0;
        _darkBadgeInk = luma > 0.62;
        _badgeInkBrush = _darkBadgeInk ? TextDark : TextPureWhite;
        _bloomBrush = Freeze(new Media.RadialGradientBrush(
            Media.Color.FromArgb(72, accent.R, accent.G, accent.B),
            Media.Color.FromArgb(0, accent.R, accent.G, accent.B)));
        _dotHaloBrush = Freeze(new Media.RadialGradientBrush(
            Media.Color.FromArgb(54, accent.R, accent.G, accent.B),
            Media.Color.FromArgb(0, accent.R, accent.G, accent.B)));
        _ringPen = Pen(236, accent.R, accent.G, accent.B, 2.5, true);
        _ringGlowPen = Pen(28, accent.R, accent.G, accent.B, 5.0, true);
        _needlePen = Pen(182, accent.R, accent.G, accent.B, 1.15);
        _spinnerPen = Pen(232, accent.R, accent.G, accent.B, 1.75, true);
        _checkPen = Pen(232, accent.R, accent.G, accent.B, 1.75, true);
        _themeBorderPen = custom ? Pen(26, accent.R, accent.G, accent.B, 0.7) : OuterPenDark;
        _barFillBrush = custom
            ? Freeze(new Media.LinearGradientBrush(FeedbackPalette.Tone(pal.First), FeedbackPalette.Tone(pal.Last), 0))
            : StudioBarDefault;

        if (_silent && _phase == RibbonPhase.Listening)
        {
            _helixCoreBrush = HelixCoreSilent;
            _helixGlowBrush = HelixGlowSilent;
            _helixFilamentPen = HelixFilamentSilent;
        }
        else if (!custom)
        {
            _helixCoreBrush = HelixCoreDefault;
            _helixGlowBrush = HelixGlowDefault;
            _helixFilamentPen = HelixFilamentDefault;
        }
        else
        {
            // Keep muted softness while picking up a hint of the selected indicator theme.
            byte hr = (byte)(accent.R * 0.62 + 255 * 0.38);
            byte hg = (byte)(accent.G * 0.62 + 255 * 0.38);
            byte hb = (byte)(accent.B * 0.62 + 255 * 0.38);
            _helixCoreBrush = Brush(245, hr, hg, hb);
            _helixGlowBrush = Freeze(new Media.RadialGradientBrush(
                Media.Color.FromArgb(104, accent.R, accent.G, accent.B),
                Media.Color.FromArgb(0, accent.R, accent.G, accent.B)));
            _helixFilamentPen = Pen(84, hr, hg, hb, 0.8, true);
        }

        if (!custom)
        {
            _streamPalette = DefaultStreamPalette;
        }
        else
        {
            var c0 = FeedbackPalette.Tone(pal.First);
            var c3 = FeedbackPalette.Tone(pal.Last);
            static (float R, float G, float B) Mix(Media.Color a, Media.Color b, float t) =>
                (((a.R + (b.R - a.R) * t) / 255f) * 0.82f + 0.14f,
                 ((a.G + (b.G - a.G) * t) / 255f) * 0.82f + 0.14f,
                 ((a.B + (b.B - a.B) * t) / 255f) * 0.82f + 0.14f);
            _streamPalette = [Mix(c0, c3, 0f), Mix(c0, c3, 0.34f), Mix(c0, c3, 0.68f), Mix(c0, c3, 1f)];
        }
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Media.SolidColorBrush Brush(byte a, byte r, byte g, byte b) =>
        Freeze(new Media.SolidColorBrush(Media.Color.FromArgb(a, r, g, b)));

    private static Media.Pen Pen(byte a, byte r, byte g, byte b, double thickness, bool roundCaps = false)
    {
        var pen = new Media.Pen(Brush(a, r, g, b), thickness);
        if (roundCaps)
        {
            pen.StartLineCap = Media.PenLineCap.Round;
            pen.EndLineCap = Media.PenLineCap.Round;
            pen.LineJoin = Media.PenLineJoin.Round;
        }
        pen.Freeze();
        return pen;
    }

    private static Media.Pen Pen(Media.Brush brush, double thickness, bool roundCaps = false)
    {
        var pen = new Media.Pen(brush, thickness);
        if (roundCaps)
        {
            pen.StartLineCap = Media.PenLineCap.Round;
            pen.EndLineCap = Media.PenLineCap.Round;
            pen.LineJoin = Media.PenLineJoin.Round;
        }
        pen.Freeze();
        return pen;
    }

    private Media.FormattedText GetText(string text, int faceKind, double size, Media.SolidColorBrush brush, bool isStatic = false)
    {
        if (_dpi <= 0) _dpi = Math.Max(1, Media.VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var cache = isStatic ? _staticText : _dynamicText;
        if (!isStatic && cache.Count > 16) cache.Clear();
        var c = brush.Color;
        uint keyColor = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        var key = (text, faceKind, size, keyColor);
        if (cache.TryGetValue(key, out var cached)) return cached;
        var ft = new Media.FormattedText(text, CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight, faceKind == 1 ? BoldNum : UiFace, size, brush, _dpi);
        cache[key] = ft;
        return ft;
    }

    private string CompactTime(double seconds)
    {
        int s = Math.Max(0, (int)seconds);
        if (s != _lastCompactSec)
        {
            _lastCompactSec = s;
            _lastCompactStr = $"{s / 60}:{s % 60:00}";
        }
        return _lastCompactStr;
    }

    private string HaloSeconds(double seconds)
    {
        int s = Math.Max(0, (int)seconds);
        if (s != _lastHaloSec)
        {
            _lastHaloSec = s;
            _lastHaloStr = s < 60 ? s.ToString(CultureInfo.InvariantCulture) + "s" : CompactTime(s);
        }
        return _lastHaloStr;
    }

    private string RawSeconds(double seconds)
    {
        int s = Math.Max(0, (int)seconds);
        if (s != _lastRawSec)
        {
            _lastRawSec = s;
            _lastRawStr = s < 60 ? s.ToString(CultureInfo.InvariantCulture) : CompactTime(s);
        }
        return _lastRawStr;
    }

    private string RemainingLabel(double seconds)
    {
        int s = Math.Max(0, (int)Math.Ceiling(seconds));
        if (s != _lastRemSec)
        {
            _lastRemSec = s;
            _lastRemStr = s >= 60 ? $"~{(int)Math.Ceiling(s / 60.0)}m" : $"~{s}s";
        }
        return _lastRemStr;
    }

    private void PushSpin(Media.DrawingContext dc, double cx, double cy, double angle)
    {
        _rotate.Angle = angle;
        _translate.X = cx;
        _translate.Y = cy;
        dc.PushTransform(_spinGroup);
    }

    private void PushShift(Media.DrawingContext dc, double cx, double cy)
    {
        _translate.X = cx;
        _translate.Y = cy;
        dc.PushTransform(_translate);
    }

    protected override void OnRender(Media.DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 4 || h <= 4) return;
        SyncThemePalette();
        switch (_style)
        {
            case OverlayStyle.Studio: DrawStudio(dc, w, h); break;
            case OverlayStyle.Halo: DrawHalo(dc, w, h); break;
            case OverlayStyle.Island: DrawIsland(dc, w, h); break;
            case OverlayStyle.Helix: DrawHelix(dc, w, h); break;
            case OverlayStyle.Stream: DrawStream(dc, w, h); break;
        }
    }

    private void DrawHelix(Media.DrawingContext dc, double w, double h)
    {
        bool hc = SystemParameters.HighContrast;
        var winBrush = System.Windows.SystemColors.WindowBrush;
        var inkBrush = System.Windows.SystemColors.WindowTextBrush;
        var hiBrush = System.Windows.SystemColors.HighlightBrush;
        bool custom = _theme != FeedbackTheme.Default;

        var rimPen = hc ? Pen(inkBrush, 1.1) : (custom ? _themeBorderPen : (_lightTheme ? MutedRimLight : MutedRimDark));
        dc.DrawRoundedRectangle(hc ? winBrush : MutedPillFill, rimPen, new Rect(0.5, 0.5, w - 1, h - 1), h / 2, h / 2);

        if (_phase == RibbonPhase.Processing && _externalProcessing)
            return;

        double padX = Math.Max(8, w * 0.13);
        double span = Math.Max(16, w - padX * 2);
        double step = span / (HelixColumns - 1);
        double midY = h / 2;
        double maxHalf = Math.Max(4, midY - 4.8);

        double time = _phase == RibbonPhase.Processing ? _phaseSeconds : _lastSeconds;
        double speed = _phase == RibbonPhase.Processing ? 5.2 : (_silent ? 1.8 : 3.0);
        double phaseShift = _phase == RibbonPhase.Processing ? 0.62 : 0.56;
        double ampBase = _phase switch
        {
            RibbonPhase.Listening when _silent => Math.Min(maxHalf, 1.9),
            RibbonPhase.Listening => _motion ? Math.Clamp(2.8 + Math.Sqrt(_level) * (maxHalf - 2.6), 2.8, maxHalf) : maxHalf * 0.68,
            RibbonPhase.Processing => Math.Min(maxHalf, maxHalf * 0.62),
            _ => Math.Max(0, maxHalf * 0.45 * Math.Clamp(1.0 - _phaseSeconds * 2.6, 0, 1))
        };

        double completeOpacity = _phase == RibbonPhase.Complete && _motion
            ? Math.Clamp(1.0 - _phaseSeconds * 1.9, 0.15, 1.0)
            : 1.0;
        if (completeOpacity < 0.999) dc.PushOpacity(completeOpacity);

        var filamentPen = hc ? Pen(inkBrush, 0.9) : _helixFilamentPen;
        var coreBrush = hc ? hiBrush : _helixCoreBrush;

        for (int i = 0; i < HelixColumns; i++)
        {
            double u = i / (double)(HelixColumns - 1);
            double x = padX + i * step;
            double taper = 0.78 + 0.22 * Math.Sin(Math.PI * u);
            double wave = _motion
                ? Math.Sin(time * speed - i * phaseShift)
                : Math.Sin(0.85 - i * 0.62);
            double sep = wave * ampBase * taper;
            double y0 = midY - sep;
            double y1 = midY + sep;

            if (Math.Abs(sep) > 1.35)
                dc.DrawLine(filamentPen, new Point(x, y0), new Point(x, y1));

            double nodeScale = 1.0 - Math.Min(1.0, Math.Abs(sep) / maxHalf) * 0.16;
            double dotR = (1.18 + (Math.Abs(sep) < 1.35 ? 0.28 : 0)) * nodeScale;
            if (!hc)
            {
                double glowR = dotR * 3.0;
                dc.DrawEllipse(_helixGlowBrush, null, new Point(x, y0), glowR, glowR);
                if (Math.Abs(sep) > 0.75)
                    dc.DrawEllipse(_helixGlowBrush, null, new Point(x, y1), glowR, glowR);
            }
            dc.DrawEllipse(coreBrush, null, new Point(x, y0), dotR, dotR);
            if (Math.Abs(sep) > 0.75)
                dc.DrawEllipse(coreBrush, null, new Point(x, y1), dotR, dotR);
        }

        if (completeOpacity < 0.999) dc.Pop();
    }

    private void DrawStream(Media.DrawingContext dc, double w, double h)
    {
        bool hc = SystemParameters.HighContrast;
        var winBrush = System.Windows.SystemColors.WindowBrush;
        var inkBrush = System.Windows.SystemColors.WindowTextBrush;
        var hiBrush = System.Windows.SystemColors.HighlightBrush;
        bool custom = _theme != FeedbackTheme.Default;

        var rimPen = hc ? Pen(inkBrush, 1.1) : (custom ? _themeBorderPen : (_lightTheme ? MutedRimLight : MutedRimDark));
        dc.DrawRoundedRectangle(hc ? winBrush : MutedPillFill, rimPen, new Rect(0.5, 0.5, w - 1, h - 1), h / 2, h / 2);

        if (_phase == RibbonPhase.Processing && _externalProcessing)
            return;

        if (hc)
        {
            // Accessible vector fallback in High Contrast mode.
            double padX = 11, midY = h / 2;
            for (int b = 0; b < 4; b++)
            {
                double lane = (b - 1.5) / 1.5;
                var p0 = new Point(padX, midY + lane * (h * 0.32));
                var p1 = new Point(w * 0.56, midY + lane * 3.2);
                var p2 = new Point(w - padX, midY + lane * 3.2);
                dc.DrawLine(Pen(b == 1 || b == 2 ? hiBrush : inkBrush, 1.2, true), p0, p1);
                dc.DrawLine(Pen(b == 1 || b == 2 ? hiBrush : inkBrush, 1.4, true), p1, p2);
            }
            return;
        }

        _streamBitmap ??= new System.Windows.Media.Imaging.WriteableBitmap(StreamWidth, StreamHeight, 96, 96, Media.PixelFormats.Pbgra32, null);
        RenderStreamField();

        double inset = 2.0;
        var dest = new Rect(inset, inset, Math.Max(4, w - inset * 2), Math.Max(4, h - inset * 2));
        double clipR = Math.Max(2, h / 2 - inset);
        if (_cachedScreenClip == null || _cachedScreenRect != dest)
        {
            _cachedScreenRect = dest;
            _cachedScreenClip = Freeze(new Media.RectangleGeometry(dest, clipR, clipR));
        }
        dc.PushClip(_cachedScreenClip);
        dc.DrawImage(_streamBitmap, dest);
        dc.Pop();
    }

    private void RenderStreamField()
    {
        Array.Clear(StreamR);
        Array.Clear(StreamG);
        Array.Clear(StreamB);
        Array.Clear(StreamA);

        bool silentListen = _silent && _phase == RibbonPhase.Listening;
        float t = _motion
            ? (float)((_phase == RibbonPhase.Processing ? _phaseSeconds * 1.45 + 3.0 : _lastSeconds) % 3600.0)
            : 1.35f;
        float level = _motion ? (float)Math.Sqrt(_level) : 0.62f;

        float spreadScale = _phase switch
        {
            RibbonPhase.Listening when silentListen => 0.42f,
            RibbonPhase.Listening => 0.72f + 0.36f * level,
            RibbonPhase.Processing => 0.62f,
            _ => Math.Clamp(1f - (float)_phaseSeconds * 2.2f, 0.08f, 1f)
        };
        float speedScale = _phase switch
        {
            RibbonPhase.Listening when silentListen => 0.48f,
            RibbonPhase.Listening => 0.85f + 0.55f * level,
            RibbonPhase.Processing => 1.55f,
            _ => 1.3f
        };
        float fadeAll = _phase == RibbonPhase.Complete && _motion
            ? Math.Clamp(1f - (float)_phaseSeconds * 1.8f, 0f, 1f)
            : (silentListen ? 0.68f : 1f);

        float neckX = 0.52f;
        float midY = StreamHeight * 0.5f;
        float wideHalf = StreamHeight * 0.46f * spreadScale;
        float neckHalf = StreamHeight * 0.145f * (_phase == RibbonPhase.Complete ? Math.Max(0.18f, spreadScale) : 1f);
        float innerNeckBand = neckHalf * 0.34f; // 4 bands span [-1..+1] * neckHalf cleanly without bleeding

        static void Splat(float[] rBuf, float[] gBuf, float[] bBuf, float[] aBuf,
            float fx, float fy, float r, float g, float b, float alpha)
        {
            int x0 = (int)fx;
            int y0 = (int)fy;
            if ((uint)x0 >= StreamWidth - 1 || (uint)y0 >= StreamHeight - 1) return;
            float dx = fx - x0;
            float dy = fy - y0;
            float w00 = (1f - dx) * (1f - dy) * alpha;
            float w10 = dx * (1f - dy) * alpha;
            float w01 = (1f - dx) * dy * alpha;
            float w11 = dx * dy * alpha;
            int p = y0 * StreamWidth + x0;
            rBuf[p] += r * w00; gBuf[p] += g * w00; bBuf[p] += b * w00; aBuf[p] += w00;
            rBuf[p + 1] += r * w10; gBuf[p + 1] += g * w10; bBuf[p + 1] += b * w10; aBuf[p + 1] += w10;
            p += StreamWidth;
            rBuf[p] += r * w01; gBuf[p] += g * w01; bBuf[p] += b * w01; aBuf[p] += w01;
            rBuf[p + 1] += r * w11; gBuf[p + 1] += g * w11; bBuf[p + 1] += b * w11; aBuf[p + 1] += w11;
        }

        for (int i = 0; i < StreamParticles; i++)
        {
            var pt = StreamSeeds[i];
            float u = (pt.U + t * pt.Speed * speedScale) % 1f;
            float bandNorm = (pt.Band - 1.5f) / 1.5f; // -1, -0.33, +0.33, +1

            float y;
            float dotAlpha;
            if (u < neckX)
            {
                float k = (neckX - u) / neckX; // 1 at far left, 0 at neck
                float flare = MathF.Pow(k, 1.55f);

                // Dramatic V-funnel parting around a clean dark pocket on the left, pinching smoothly into the neck.
                float pocket = 0.5f + 0.5f * MathF.Sin(k * 6.4f + t * 4.0f + pt.Phase * 0.12f);
                bool innerBand = pt.Band is 1 or 2;
                float bandSpread = innerBand
                    ? neckHalf + (wideHalf * 0.68f - neckHalf) * flare * (0.28f + 0.72f * pocket)
                    : neckHalf + (wideHalf - neckHalf) * flare * (0.86f + 0.14f * pocket);
                float scatter = pt.Radial * (innerNeckBand * 0.65f + flare * 3.8f);
                float braid = MathF.Sin(u * 13f - t * 4.6f + pt.Phase) * 1.15f * flare;
                y = midY + bandNorm * bandSpread + scatter + braid;
                dotAlpha = 0.58f + 0.42f * (1f - flare * 0.45f);
            }
            else
            {
                // Razor-clean, tightly packed 4-stripe parallel streamline shaft on the right.
                float rightT = (u - neckX) / (1f - neckX);
                float shimmer = MathF.Sin(rightT * 9f - t * 4.8f + pt.Phase) * 0.18f;
                y = midY + bandNorm * neckHalf + pt.Radial * innerNeckBand * 0.85f + shimmer;
                dotAlpha = 1.05f;
            }

            float edgeIn = u < 0.08f ? u / 0.08f : 1f;
            float edgeOut = u > 0.94f ? (1f - u) / 0.06f : 1f;
            float alpha = pt.Bright * edgeIn * edgeOut * dotAlpha * fadeAll * 1.08f;
            if (alpha <= 0.01f) continue;

            (float R, float G, float B) col = silentListen ? (0.94f, 0.68f, 0.28f) : _streamPalette[pt.Band];
            float px = 4f + u * (StreamWidth - 8f);
            Splat(StreamR, StreamG, StreamB, StreamA, px, y, col.R, col.G, col.B, alpha);
            // Tiny crisp trailing micro-streak for dense fiber-optic flow on the right & stipple tail on the left.
            float trail = u >= neckX ? 2.6f : 1.5f;
            Splat(StreamR, StreamG, StreamB, StreamA, px - trail, y, col.R, col.G, col.B, alpha * (u >= neckX ? 0.62f : 0.34f));
            if (u >= neckX && pt.Streak)
                Splat(StreamR, StreamG, StreamB, StreamA, px - 5.0f, y, col.R, col.G, col.B, alpha * 0.28f);
            else if (u < neckX && pt.Streak)
                Splat(StreamR, StreamG, StreamB, StreamA, px, y + 0.85f * (pt.Radial >= 0 ? 1f : -1f), col.R, col.G, col.B, alpha * 0.22f);
        }

        for (int p = 0; p < StreamWidth * StreamHeight; p++)
        {
            float a = StreamA[p];
            if (a <= 0.004f)
            {
                StreamPixels[p] = 0;
                continue;
            }
            // Tone-map accumulated density smoothly so the dense right neck glows without clipping flat white.
            float outA = 1f - MathF.Exp(-a * 1.35f);
            float lumGain = MathF.Min(1.22f, 0.88f + a * 0.14f);
            float invA = 1f / Math.Max(0.001f, a);
            int cr = Math.Min(255, (int)(Math.Min(1f, StreamR[p] * invA * lumGain) * outA * 255f));
            int cg = Math.Min(255, (int)(Math.Min(1f, StreamG[p] * invA * lumGain) * outA * 255f));
            int cb = Math.Min(255, (int)(Math.Min(1f, StreamB[p] * invA * lumGain) * outA * 255f));
            int ca = Math.Min(255, (int)(outA * 255f));
            StreamPixels[p] = (ca << 24) | (cr << 16) | (cg << 8) | cb;
        }
        _streamBitmap!.WritePixels(new Int32Rect(0, 0, StreamWidth, StreamHeight), StreamPixels, StreamWidth * 4, 0);
    }

    private void DrawStudio(Media.DrawingContext dc, double w, double h)
    {
        bool hc = SystemParameters.HighContrast;
        var winBrush = System.Windows.SystemColors.WindowBrush;
        var inkBrush = System.Windows.SystemColors.WindowTextBrush;
        var hiBrush = System.Windows.SystemColors.HighlightBrush;
        bool custom = _theme != FeedbackTheme.Default;

        double r = Math.Min(10, h / 2);
        var borderPen = hc ? Pen(inkBrush, 1.2) : (custom ? _themeBorderPen : (_lightTheme ? OuterPenLight : OuterPenDark));
        dc.DrawRoundedRectangle(hc ? winBrush : StudioOuterBrush, borderPen, new Rect(0.5, 0.5, w - 1, h - 1), r, r);
        if (!hc)
            dc.DrawRoundedRectangle(StudioSheen, null, new Rect(1.5, 1.5, w - 3, h * 0.44), Math.Max(2, r - 1), Math.Max(2, r - 1));

        double dialSize = Math.Max(14, h - 10);
        double dialCx = 6 + dialSize / 2;
        double dialCy = h / 2;
        dc.DrawEllipse(hc ? winBrush : StudioDialWell, hc ? Pen(inkBrush, 0.9) : DialWellPen,
            new Point(dialCx, dialCy), dialSize / 2, dialSize / 2);

        if (_phase == RibbonPhase.Listening)
        {
            double pulse = _motion ? 1.0 + Math.Sqrt(_level) * 0.42 : 1.0;
            if (!hc)
                dc.DrawEllipse(_dotHaloBrush, null, new Point(dialCx, dialCy), 6.5 * pulse, 6.5 * pulse);
            double coreR = 3.2 + (_motion ? Math.Sqrt(_level) * 0.7 : 0);
            dc.DrawEllipse(hc ? hiBrush : _accentBrush, null, new Point(dialCx, dialCy), coreR, coreR);
        }
        else if (_phase == RibbonPhase.Processing)
        {
            if (!_externalProcessing)
            {
                double angle = _motion ? _phaseSeconds * 300 : 40;
                dc.DrawEllipse(null, hc ? Pen(inkBrush, 1.2) : SpinnerTrackPen, new Point(dialCx, dialCy), 4.6, 4.6);
                PushSpin(dc, dialCx, dialCy, angle);
                dc.DrawGeometry(null, hc ? Pen(hiBrush, 1.9, true) : _spinnerPen, StudioSpinnerGeo);
                dc.Pop();
            }
        }
        else
        {
            PushShift(dc, dialCx, dialCy);
            dc.DrawGeometry(null, hc ? Pen(hiBrush, 1.9, true) : _checkPen, StudioCheckGeo);
            dc.Pop();
        }

        double screenX = dialCx + dialSize / 2 + 6;
        double screenY = 4.5;
        double screenW = Math.Max(24, w - screenX - 5);
        double screenH = Math.Max(12, h - 9);
        var screenRect = new Rect(screenX, screenY, screenW, screenH);
        dc.DrawRoundedRectangle(hc ? winBrush : StudioScreenFill, hc ? Pen(inkBrush, 0.9) : ScreenBorderPen, screenRect, 6.5, 6.5);

        if (_cachedScreenClip == null || _cachedScreenRect != screenRect)
        {
            _cachedScreenRect = screenRect;
            _cachedScreenClip = Freeze(new Media.RectangleGeometry(screenRect, 6.5, 6.5));
        }
        dc.PushClip(_cachedScreenClip);

        if (_phase == RibbonPhase.Listening)
        {
            string timeLabel = _silent ? "Mic" : CompactTime(_lastSeconds);
            var timeBrush = hc ? inkBrush : (_silent ? _accentBrush : TextWhite);
            var ft = GetText(timeLabel, 0, 9.6, timeBrush, isStatic: _silent);
            double waveLeft = screenX + 6;
            double waveRight = Math.Max(waveLeft + 16, screenRect.Right - (ft.Width + 10) - 3);
            double midY = screenY + screenH / 2;
            double maxBarH = Math.Max(4, screenH - 7);
            double step = (waveRight - waveLeft) / Math.Max(1, StudioBars - 1);
            double barW = Math.Max(1.4, Math.Min(2.0, step * 0.48));

            for (int i = 0; i < StudioBars; i++)
            {
                double x = waveLeft + i * step;
                double amp = _bars[i];
                double barH = Math.Max(2.2, maxBarH * Math.Max(0.08, amp));
                Media.Brush fill = hc ? inkBrush : (amp > 0.01 ? _barFillBrush : StudioBarDim);
                dc.DrawRoundedRectangle(fill, null, new Rect(x - barW / 2, midY - barH / 2, barW, barH), barW / 2, barW / 2);
            }

            dc.DrawLine(hc ? Pen(hiBrush, 1.4) : _needlePen,
                new Point(waveRight + 2.5, screenY + 2), new Point(waveRight + 2.5, screenY + screenH - 2));
            dc.DrawText(ft, new Point(screenRect.Right - ft.Width - 6, screenY + (screenH - ft.Height) / 2));
        }
        else
        {
            string label = string.IsNullOrEmpty(_statusText)
                ? (_phase == RibbonPhase.Processing ? "Transcribing" : "Done")
                : _statusText;
            var ft = GetText(label, 0, 10.2, hc ? inkBrush : TextWhite, isStatic: true);
            dc.DrawText(ft, new Point(screenX + (screenW - ft.Width) / 2, screenY + (screenH - ft.Height) / 2));
        }
        dc.Pop();
    }

    private void DrawHalo(Media.DrawingContext dc, double w, double h)
    {
        bool hc = SystemParameters.HighContrast;
        var winBrush = System.Windows.SystemColors.WindowBrush;
        var inkBrush = System.Windows.SystemColors.WindowTextBrush;
        var hiBrush = System.Windows.SystemColors.HighlightBrush;
        bool custom = _theme != FeedbackTheme.Default;

        double stroke = 2.8;
        double inset = stroke / 2 + 1.2;
        var trackRect = new Rect(inset, inset, Math.Max(8, w - inset * 2), Math.Max(8, h - inset * 2));
        double radius = Math.Min(trackRect.Width, trackRect.Height) / 2;

        var rimPen = hc ? Pen(inkBrush, 1.1) : (custom ? _themeBorderPen : (_lightTheme ? RimPenLight : RimPenDark));
        dc.DrawRoundedRectangle(hc ? winBrush : HaloPillFill, rimPen, new Rect(0.5, 0.5, w - 1, h - 1), h / 2, h / 2);
        dc.DrawRoundedRectangle(null, hc ? Pen(inkBrush, 1.2) : HaloTrackPen, trackRect, radius, radius);

        double startFrac = 0;
        double frac;
        if (_phase == RibbonPhase.Listening)
        {
            double withinMinute = (_lastSeconds % 60.0) / 60.0;
            bool fillPass = ((int)(_lastSeconds / 60.0) % 2) == 0;
            startFrac = fillPass ? 0 : withinMinute;
            frac = Math.Clamp(fillPass ? withinMinute : 1.0 - withinMinute, 0.04, 1.0);
        }
        else if (_phase == RibbonPhase.Processing)
        {
            startFrac = _motion ? (_phaseSeconds * 0.65) % 1.0 : 0;
            frac = _motion ? 0.34 : 0.65;
        }
        else
        {
            frac = 1.0;
        }

        // Quantize to ~120 steps (~2 px perimeter) so slow arcs reuse cached geometry.
        double qStart = Math.Round(startFrac * 120) / 120;
        double qLen = Math.Round(frac * 120) / 120;
        var progressGeo = GetStadiumArc(trackRect, radius, qStart, qLen);
        if (progressGeo != null)
        {
            if (hc)
            {
                dc.DrawGeometry(null, Pen(hiBrush, stroke, true), progressGeo);
            }
            else
            {
                dc.DrawGeometry(null, _ringGlowPen, progressGeo);
                dc.DrawGeometry(null, _ringPen, progressGeo);
            }
        }

        if (_phase == RibbonPhase.Processing && _externalProcessing)
        {
            // Keep clean recessed capsule frame so the custom Eclipse/ribbon sits cleanly on the left.
            string label = string.IsNullOrEmpty(_statusText) ? "Working…" : _statusText;
            var ft = GetText(label, 0, 10.2, hc ? inkBrush : TextWhite, isStatic: true);
            dc.DrawText(ft, new Point(Math.Max(29, 24 + (w - 28 - ft.Width) / 2), (h - ft.Height) / 2));
            return;
        }

        if (_phase == RibbonPhase.Listening && !_silent)
        {
            var ft = GetText(HaloSeconds(_lastSeconds), 1, 12.2, hc ? inkBrush : TextWhite);
            double dotR = 2.6 + (_motion ? Math.Sqrt(_level) * 0.6 : 0);
            double gap = 6;
            double startX = (w - (dotR * 2 + gap + ft.Width)) / 2;
            double midY = h / 2;
            if (!hc)
                dc.DrawEllipse(_dotHaloBrush, null, new Point(startX + dotR, midY), dotR + 2.5, dotR + 2.5);
            dc.DrawEllipse(hc ? hiBrush : _accentBrush, null, new Point(startX + dotR, midY), dotR, dotR);
            dc.DrawText(ft, new Point(startX + dotR * 2 + gap, (h - ft.Height) / 2));
        }
        else
        {
            string label = _silent && _phase == RibbonPhase.Listening ? "Check mic"
                : string.IsNullOrEmpty(_statusText)
                    ? (_phase == RibbonPhase.Processing ? "Working…" : "Done")
                    : _statusText;
            var ft = GetText(label, 0, 10.2, hc ? inkBrush : (_silent && _phase == RibbonPhase.Listening ? _accentBrush : TextWhite), isStatic: true);
            dc.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
        }
    }

    private void DrawIsland(Media.DrawingContext dc, double w, double h)
    {
        bool hc = SystemParameters.HighContrast;
        var winBrush = System.Windows.SystemColors.WindowBrush;
        var inkBrush = System.Windows.SystemColors.WindowTextBrush;
        var hiBrush = System.Windows.SystemColors.HighlightBrush;
        var hiTextBrush = System.Windows.SystemColors.HighlightTextBrush;
        bool custom = _theme != FeedbackTheme.Default;

        var accentBrush = hc ? hiBrush : _accentBrush;
        var badgeInk = hc ? hiTextBrush : _badgeInkBrush;
        var rimPen = hc ? Pen(inkBrush, 1.1) : (custom ? _themeBorderPen : (_lightTheme ? RimPenLight : RimPenDark));

        dc.DrawRoundedRectangle(hc ? winBrush : IslandPillFill, rimPen, new Rect(0.5, 0.5, w - 1, h - 1), h / 2, h / 2);

        if (_phase == RibbonPhase.Processing && _externalProcessing)
        {
            string label = string.IsNullOrEmpty(_statusText) ? "Transcribing" : _statusText;
            var ft = GetText(label, 0, 10.2, hc ? inkBrush : TextWhite, isStatic: true);
            dc.DrawText(ft, new Point(Math.Max(31, 26 + (w - 32 - ft.Width) / 2), (h - ft.Height) / 2));
            return;
        }

        double padL = 9, padR = 11;
        string rightLabel = _phase switch
        {
            RibbonPhase.Listening when _silent => "Mic",
            RibbonPhase.Listening => RemainingLabel(_limitSeconds - _lastSeconds),
            RibbonPhase.Processing => "…",
            _ => string.IsNullOrEmpty(_statusText) ? "Done" : _statusText
        };
        bool staticRight = _phase != RibbonPhase.Listening || _silent;
        var rightText = GetText(rightLabel, 0, 9.8, hc ? inkBrush : (_phase == RibbonPhase.Listening ? _accentBrush : TextMuted), staticRight);
        double rightX = Math.Max(padL + 30, w - padR - rightText.Width);
        dc.DrawText(rightText, new Point(rightX, (h - rightText.Height) / 2));

        double trackX = padL;
        double trackRight = Math.Max(trackX + 12, rightX - 7);
        double trackW = trackRight - trackX;
        double trackH = 3.0;
        double midY = h / 2;

        dc.DrawRoundedRectangle(hc ? inkBrush : TrackDim, null,
            new Rect(trackX, midY - trackH / 2, trackW, trackH), trackH / 2, trackH / 2);

        double frac = _phase switch
        {
            RibbonPhase.Listening => Math.Clamp(_lastSeconds / _limitSeconds, 0.0, 1.0),
            RibbonPhase.Processing => _motion ? 0.5 + 0.34 * Math.Sin(_phaseSeconds * 3.8) : 0.65,
            _ => 1.0
        };
        double railFrac = _phase == RibbonPhase.Listening
            ? Math.Clamp(0.06 + Math.Sqrt(frac) * 0.94, 0.06, 1.0)
            : Math.Clamp(frac, 0.06, 1.0);

        double badgeH = Math.Min(16.0, h - 10);
        Media.FormattedText? badgeFt = _phase == RibbonPhase.Listening ? GetText(RawSeconds(_lastSeconds), 1, 9.4, badgeInk) : null;
        double glyphSpace = badgeFt != null ? 13.5 : 0;
        double badgeW = badgeFt != null
            ? Math.Min(trackW, Math.Max(28, glyphSpace + badgeFt.Width + 6))
            : Math.Min(trackW, 20);
        double minCenter = trackX + badgeW / 2;
        double maxCenter = Math.Max(minCenter, trackRight - badgeW / 2);
        double thumbCenterX = Math.Clamp(trackX + badgeW / 2 + Math.Max(0, trackW - badgeW) * railFrac, minCenter, maxCenter);

        if (!hc)
        {
            double bloomScale = 1.0 + (_motion && _phase == RibbonPhase.Listening ? Math.Sqrt(_level) * 0.28 : 0);
            dc.DrawEllipse(_bloomBrush, null, new Point(thumbCenterX, midY), (badgeW * 0.72) * bloomScale, (badgeH * 0.95) * bloomScale);
        }

        double fillW = Math.Max(trackH, thumbCenterX - trackX);
        dc.DrawRoundedRectangle(accentBrush, null,
            new Rect(trackX, midY - trackH / 2, fillW, trackH), trackH / 2, trackH / 2);

        var badgeRect = new Rect(thumbCenterX - badgeW / 2, midY - badgeH / 2, badgeW, badgeH);
        dc.DrawRoundedRectangle(accentBrush, hc ? Pen(inkBrush, 0.8) : null, badgeRect, badgeH / 2, badgeH / 2);

        if (_phase == RibbonPhase.Listening)
        {
            double bx = badgeRect.Left + 5.2;
            double amp = _motion ? Math.Clamp(Math.Sqrt(_level), 0.25, 1.0) : 0.65;
            double h0 = 3.6 + 2.8 * amp;
            double h1 = 5.2 + 4.4 * amp;
            double h2 = 3.2 + 3.2 * amp;
            dc.DrawRoundedRectangle(badgeInk, null, new Rect(bx, midY - h0 / 2, 1.6, h0), 0.8, 0.8);
            dc.DrawRoundedRectangle(badgeInk, null, new Rect(bx + 2.7, midY - h1 / 2, 1.6, h1), 0.8, 0.8);
            dc.DrawRoundedRectangle(badgeInk, null, new Rect(bx + 5.4, midY - h2 / 2, 1.6, h2), 0.8, 0.8);
            if (badgeFt != null)
                dc.DrawText(badgeFt, new Point(badgeRect.Left + glyphSpace + 1.0, (h - badgeFt.Height) / 2));
        }
        else if (_phase == RibbonPhase.Processing)
        {
            double angle = _motion ? _phaseSeconds * 320 : 40;
            PushSpin(dc, thumbCenterX, midY, angle);
            var pen = hc ? Pen(hiTextBrush, 1.5, true) : (_darkBadgeInk ? IslandSpinnerDarkPen : IslandSpinnerWhitePen);
            dc.DrawGeometry(null, pen, IslandSpinnerGeo);
            dc.Pop();
        }
        else
        {
            PushShift(dc, thumbCenterX, midY);
            var pen = hc ? Pen(hiTextBrush, 1.7, true) : (_darkBadgeInk ? IslandCheckDarkPen : IslandCheckWhitePen);
            dc.DrawGeometry(null, pen, IslandCheckGeo);
            dc.Pop();
        }
    }

    private static Media.PathGeometry BuildCheckGeometry(double scale)
    {
        var check = new Media.PathGeometry();
        var fig = new Media.PathFigure { StartPoint = new Point(-4.8 * scale, 0.4 * scale) };
        fig.Segments.Add(new Media.LineSegment(new Point(-1.4 * scale, 3.8 * scale), true));
        fig.Segments.Add(new Media.LineSegment(new Point(5.2 * scale, -3.6 * scale), true));
        check.Figures.Add(fig);
        check.Freeze();
        return check;
    }

    private static Media.PathGeometry ArcGeometry(Point center, double radius, double startDeg, double endDeg)
    {
        double sRad = (startDeg - 90) * Math.PI / 180;
        double eRad = (endDeg - 90) * Math.PI / 180;
        var p0 = new Point(center.X + radius * Math.Cos(sRad), center.Y + radius * Math.Sin(sRad));
        var p1 = new Point(center.X + radius * Math.Cos(eRad), center.Y + radius * Math.Sin(eRad));
        var geo = new Media.PathGeometry();
        var fig = new Media.PathFigure { StartPoint = p0 };
        fig.Segments.Add(new Media.ArcSegment(p1, new Size(radius, radius), 0, endDeg - startDeg > 180, Media.SweepDirection.Clockwise, true));
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }

    private Media.StreamGeometry? GetStadiumArc(Rect r, double rad, double startFraction, double lengthFraction)
    {
        var key = (r, rad, startFraction, lengthFraction);
        if (_cachedArc != null && _arcKey == key) return _cachedArc;
        _arcKey = key;
        _cachedArc = BuildStadiumArc(r, rad, startFraction, lengthFraction);
        return _cachedArc;
    }

    private static Media.StreamGeometry? BuildStadiumArc(Rect r, double rad, double startFraction, double lengthFraction)
    {
        double halfStraight = Math.Max(0, (r.Width - rad * 2) / 2);
        double straight = halfStraight * 2;
        double vert = Math.Max(0, r.Height - rad * 2);
        double curve = Math.PI * rad / 2;
        double total = 2 * straight + 2 * vert + 4 * curve;
        if (total <= 0 || lengthFraction <= 0) return null;

        double len = Math.Clamp(lengthFraction, 0, 1) * total;
        double start = ((startFraction % 1) + 1) % 1 * total;

        Point Sample(double d)
        {
            d = ((d % total) + total) % total;
            if (d <= halfStraight) return new(r.Left + r.Width / 2 + d, r.Top);
            d -= halfStraight;
            if (d <= curve)
            {
                double a = -Math.PI / 2 + d / rad;
                return new(r.Right - rad + Math.Cos(a) * rad, r.Top + rad + Math.Sin(a) * rad);
            }
            d -= curve;
            if (d <= vert) return new(r.Right, r.Top + rad + d);
            d -= vert;
            if (d <= curve)
            {
                double a = d / rad;
                return new(r.Right - rad + Math.Cos(a) * rad, r.Bottom - rad + Math.Sin(a) * rad);
            }
            d -= curve;
            if (d <= straight) return new(r.Right - rad - d, r.Bottom);
            d -= straight;
            if (d <= curve)
            {
                double a = Math.PI / 2 + d / rad;
                return new(r.Left + rad + Math.Cos(a) * rad, r.Bottom - rad + Math.Sin(a) * rad);
            }
            d -= curve;
            if (d <= vert) return new(r.Left, r.Bottom - rad - d);
            d -= vert;
            if (d <= curve)
            {
                double a = Math.PI + d / rad;
                return new(r.Left + rad + Math.Cos(a) * rad, r.Top + rad + Math.Sin(a) * rad);
            }
            d -= curve;
            return new(r.Left + rad + d, r.Top);
        }

        int steps = Math.Max(16, (int)Math.Ceiling(len / 2.2));
        var geo = new Media.StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(Sample(start), false, false);
            for (int i = 1; i <= steps; i++)
                ctx.LineTo(Sample(start + len * i / steps), true, false);
        }
        geo.Freeze();
        return geo;
    }
}
