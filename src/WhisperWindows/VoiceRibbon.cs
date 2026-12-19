using System.Windows;
using Media = System.Windows.Media;

namespace WhisperWindows;

internal enum RibbonPhase { Listening, Processing, Complete }

public sealed partial class VoiceRibbon : FrameworkElement
{
    private const int Count = 11;
    private readonly double[] _levels = new double[Count];
    private static readonly Media.Brush[] Light = Palette(0x245AC0,0x8035AD);
    private static readonly Media.Brush[] Dark = Palette(0x58DBF9,0xD6A3FF);
    private RibbonPhase _phase;
    private double _seconds;
    private double _completion;
    private double _lastSample;
    private bool _motion;
    internal bool LightTheme { get; set; }

    private static Media.Brush[] Palette(int start,int end)
    {
        var colors = new Media.Brush[Count];
        for (var i=0;i<Count;i++)
        {
            byte Channel(int shift) => (byte)((((start >> shift)&255)*(Count-1-i) +
                ((end >> shift)&255)*i)/(Count-1));
            colors[i] = new Media.SolidColorBrush(Media.Color.FromRgb(Channel(16),Channel(8),Channel(0)));
            colors[i].Freeze();
        }
        return colors;
    }

    internal void Reset()
    {
        Array.Clear(_levels);
        _lastSample = -1;
    }

    private OriginalRibbon? _original;

    internal void Update(RibbonPhase phase, double seconds, double level, bool motion, double completion=0)
    {
        if (Preset!=FeedbackTheme.Default ? (_phase!=phase || seconds<_seconds) :
            (phase==RibbonPhase.Listening && (_phase!=RibbonPhase.Listening || seconds<_seconds)))
            Reset();
        // Fast attack and softer decay keep the art from jittering on syllables.
        if (Preset == FeedbackTheme.TheOG)
            (_original ??= new OriginalRibbon()).Update(phase,seconds,completion,motion ? level : .33,motion);
        else if (Preset != FeedbackTheme.Default)
        {
            double target=Math.Clamp(level,0,1);
            _energy = !motion ? .35 : _phase!=phase || seconds<=_seconds ? target :
                _energy+(target-_energy)*(1-Math.Exp((target>_energy?28:9)*(_seconds-seconds)));
        }
        bool staticUnchanged = !motion && !_motion && _phase == phase && _completion == Math.Clamp(completion, 0, 1)
            && Preset != FeedbackTheme.Default && Math.Abs(_energy - Math.Clamp(level, 0, 1)) < 0.001 && Math.Abs(_seconds - seconds) < 0.001;
        _phase = phase;
        _seconds = seconds;
        _completion = Math.Clamp(completion, 0, 1);
        _motion = motion;
        // The bars carry the last half-second of actual microphone levels.
        if (phase == RibbonPhase.Listening && seconds - _lastSample >= .05)
        {
            Array.Copy(_levels,1,_levels,0,Count-1);
            _levels[^1] = level;
            _lastSample = seconds;
        }
        if (!staticUnchanged) InvalidateVisual();
    }

    protected override void OnRender(Media.DrawingContext drawing)
    {
        if (Preset != FeedbackTheme.Default && !SystemParameters.HighContrast)
        {
            if (Preset == FeedbackTheme.TheOG)
                _original?.Draw(drawing,ActualWidth,ActualHeight);
            else DrawTheme(drawing);
            return;
        }
        var palette = LightTheme ? Light : Dark;
        var step = ActualWidth / Count;
        var width = Math.Min(3.2,step*.74);
        for (var i=0;i<Count;i++)
        {
            var amount = !_motion ? .3 : _phase switch
            {
                RibbonPhase.Listening => _levels[i],
                RibbonPhase.Processing => .12 + .52 * Math.Pow(.5 + .5*Math.Cos(i*.68 - _seconds*7),2),
                _ => _levels[i]*Math.Max(0,1-_seconds*4)
            };
            var envelope = .52 + .48 * Math.Sin(Math.PI*i/(Count-1));
            var height = width + Math.Max(0,ActualHeight-width)*amount*envelope;
            var brush = SystemParameters.HighContrast ? System.Windows.SystemColors.WindowTextBrush : palette[i];
            drawing.DrawRoundedRectangle(brush,null,
                new Rect((i+.5)*step-width/2,(ActualHeight-height)/2,width,height),width/2,width/2);
        }
    }
}
