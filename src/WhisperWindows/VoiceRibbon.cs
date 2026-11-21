using System.Windows;
using Media = System.Windows.Media;
using Point = System.Windows.Point;

namespace WhisperWindows;

internal enum RibbonPhase { Listening, Processing, Complete }

public sealed class VoiceRibbon : FrameworkElement
{
    private static readonly Media.Color Violet = Media.Color.FromRgb(160, 66, 248);
    private static readonly Media.Color Blue = Media.Color.FromRgb(47, 104, 255);
    private static readonly Media.Color Cyan = Media.Color.FromRgb(61, 224, 250);
    private static readonly Media.Color Pink = Media.Color.FromRgb(253, 104, 186);
    private static readonly Media.Color Red = Media.Color.FromRgb(255, 88, 84);
    private static readonly Media.Color Amber = Media.Color.FromRgb(255, 206, 88);
    private static readonly Media.Color Glint = Media.Color.FromRgb(231, 241, 255);
    private const int Samples = 32;

    private readonly Media.Brush _mist = CreateMist();
    private readonly RibbonInk[] _layers =
    [
        new(Violet, Pink, 140),
        new(Blue, Cyan, 186),
        new(Violet, Cyan, 153),
        new(Amber, Red, 157)
    ];
    private readonly Media.GradientStop _glintStart = new(WithAlpha(Glint, 0), .32);
    private readonly Media.GradientStop _glintCenter = new(WithAlpha(Glint, 160), .48);
    private readonly Media.GradientStop _glintEnd = new(WithAlpha(Glint, 0), .64);
    private readonly Media.Pen _sheen;

    private RibbonPhase _phase;
    private double _seconds;
    private double _waveTime;
    private double _completion;
    private double _level;
    private bool _animate;
    private bool _initialized;

    public VoiceRibbon()
    {
        var shimmer = new Media.LinearGradientBrush
        {
            StartPoint = new Point(0, .5),
            EndPoint = new Point(1, .5),
            GradientStops = new Media.GradientStopCollection { _glintStart, _glintCenter, _glintEnd }
        };
        _sheen = new Media.Pen(shimmer, .75);
    }

    internal void Update(RibbonPhase phase, double seconds, double completion, double level, bool animate)
    {
        if (_initialized && !_animate && !animate && _phase == phase && _level == level) return;
        if (!_initialized || seconds < _seconds) _waveTime = 0;
        else _waveTime += Math.Clamp(seconds - _seconds, 0, .1) *
            (phase == RibbonPhase.Listening ? .85 + .8 * level : 1.15);
        _initialized = true;
        _phase = phase;
        _seconds = seconds;
        _completion = completion;
        _level = level;
        _animate = animate;
        InvalidateVisual();
    }

    protected override void OnRender(Media.DrawingContext drawing)
    {
        base.OnRender(drawing);
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var completed = _phase == RibbonPhase.Complete;
        var processing = _phase == RibbonPhase.Processing;
        var tone = _animate ? _waveTime : .5;
        var release = _animate ? 1 - _completion : 1;
        var pulse = _animate ? .5 + .5 * Math.Sin(_seconds * 8.5) : .5;
        var amplitude = height * (completed ? .07 + .25 * release
            : processing ? .075 + .10 * pulse : .055 + .39 * _level);
        var spread = completed ? .25 + .75 * release : 1;
        var left = width * (1 - spread) * .5;
        var span = width - 2 * left;
        var contrast = SystemParameters.HighContrast;

        drawing.PushOpacity(completed ? release : 1);
        if (!contrast)
            drawing.DrawEllipse(_mist, null, new Point(width / 2, height / 2), span * .46, height * .46);

        var shine = completed ? .18 + .64 * _completion
            : .5 + .30 * Math.Sin(tone * (processing ? 6.2 : 2.6));
        _glintStart.Offset = shine - .17;
        _glintCenter.Offset = shine;
        _glintEnd.Offset = shine + .17;
        for (var layer = 0; layer < _layers.Length; layer++)
        {
            var geometry = CreateRibbon(left, span, height / 2, amplitude, tone, processing, layer);
            if (contrast)
            {
                drawing.DrawGeometry(System.Windows.SystemColors.HighlightBrush, null, geometry);
                continue;
            }
            var ink = _layers[layer];
            drawing.DrawGeometry(null, ink.Halo, geometry);
            drawing.DrawGeometry(ink.Fill, ink.Rim, geometry);
            if (layer is 1 or 3) drawing.DrawGeometry(null, _sheen, geometry);
        }
        drawing.Pop();
    }

    private static Media.StreamGeometry CreateRibbon(double left, double width, double baseline,
        double amplitude, double seconds, bool processing, int layer)
    {
        Span<Point> upper = stackalloc Point[Samples + 1];
        Span<Point> lower = stackalloc Point[Samples + 1];
        var offset = layer * 1.76;
        var drift = seconds * 3.5 * (1 + layer * .20);
        var direction = layer is 1 or 3 ? -1 : 1;
        for (var i = 0; i <= Samples; i++)
        {
            var u = (double)i / Samples;
            var envelope = Math.Pow(Math.Sin(Math.PI * u), 1.55 + layer * .14);
            var main = Math.Sin(u * (6.5 + .35 * layer) + direction * drift + offset);
            var overtone = Math.Sin(u * 11.5 - drift * .72 + offset);
            var layerOffset = processing ? 0 : (layer - 1.5) * 1.45;
            var center = baseline + envelope * (layerOffset + amplitude * (1 - layer * .11) * (.72 * main + .17 * overtone));
            var widthPulse = .72 + .28 * Math.Cos(u * 7.4 + drift * .72 + offset);
            var thickness = envelope * widthPulse * (1.1 + amplitude * (.26 - layer * .03));
            var x = left + width * u;
            upper[i] = new Point(x, center - thickness);
            lower[i] = new Point(x, center + thickness);
        }
        var geometry = new Media.StreamGeometry();
        using (var stream = geometry.Open())
        {
            stream.BeginFigure(upper[0], true, true);
            for (var i = 1; i <= Samples; i++) stream.LineTo(upper[i], true, false);
            for (var i = Samples; i >= 0; i--) stream.LineTo(lower[i], true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Media.RadialGradientBrush CreateMist()
    {
        var brush = new Media.RadialGradientBrush(WithAlpha(Violet, 54), WithAlpha(Violet, 0));
        brush.Freeze();
        return brush;
    }

    private static Media.LinearGradientBrush HorizontalFade(Media.Color start, Media.Color end, byte alpha)
    {
        var brush = new Media.LinearGradientBrush
        {
            StartPoint = new Point(0, .5),
            EndPoint = new Point(1, .5),
            GradientStops = new Media.GradientStopCollection
            {
                new(WithAlpha(start, 0), 0), new(WithAlpha(start, alpha), .27),
                new(WithAlpha(end, alpha), .73), new(WithAlpha(end, 0), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    private static Media.Pen GlowPen(Media.Color start, Media.Color end, byte alpha, double width)
    {
        var pen = new Media.Pen(HorizontalFade(start, end, alpha), width)
        {
            LineJoin = Media.PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }

    private static Media.Color WithAlpha(Media.Color color, byte alpha) =>
        Media.Color.FromArgb(alpha, color.R, color.G, color.B);

    private sealed class RibbonInk(Media.Color start, Media.Color end, byte opacity)
    {
        public Media.Brush Fill { get; } = HorizontalFade(start, end, opacity);
        public Media.Pen Rim { get; } = GlowPen(start, end, 160, .85);
        public Media.Pen Halo { get; } = GlowPen(start, end, 32, 3.8);
    }
}
