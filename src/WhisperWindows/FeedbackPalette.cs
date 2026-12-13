using System.Windows;
using System.Windows.Media;
using Brush=System.Windows.Media.Brush;
using Color=System.Windows.Media.Color;
using Point=System.Windows.Point;

namespace WhisperWindows;

internal readonly record struct FeedbackPalette(int First,int Last,int Base)
{
    internal static FeedbackPalette For(FeedbackTheme theme)=>theme switch
    {
        FeedbackTheme.SnowGlobe=>new(0x9cfcff,0x789bff,0x071429),
        FeedbackTheme.Aurora=>new(0x5ff7de,0xff689f,0x0b1421),
        FeedbackTheme.Cyberpunk=>new(0x00fafa,0xff158d,0x100922),
        FeedbackTheme.Psychedelic=>new(0xff9b52,0xe151ff,0x200e26),
        FeedbackTheme.PointCloud=>new(0xb6afff,0x467eff,0x0e0d20),
        _=>new(0x86b7ff,0xcebafa,0x171921)
    };
    private static Color Tone(int c,byte a=255)=>Color.FromArgb(a,(byte)(c>>16),(byte)(c>>8),(byte)c);
    internal static SolidColorBrush Paint(int c,byte a=255)=>new(Tone(c,a));
    internal static int Mix(int a,int b,double f)
    {
        int Channel(int shift)=>(int)(((a>>shift)&255)*(1-f)+((b>>shift)&255)*f);
        return (Channel(16)<<16)|(Channel(8)<<8)|Channel(0);
    }
    internal Brush Panel(bool light)
    {
        int bg=light?0xffffff:Base;
        return new LinearGradientBrush(Tone(Mix(bg,First,light?.06:.095)),Tone(Mix(bg,Last,.055)),28);
    }
    internal LinearGradientBrush Sweep(bool light=false,byte alpha=255)
    {
        int A(int c)=>light?Mix(c,0x151331,.54):c;
        return new LinearGradientBrush(Tone(A(First),alpha),Tone(A(Last),alpha),22);
    }
}

public partial class MainWindow
{
    private static readonly string[] ColorKeys=["CardBackgroundFillColorDefaultBrush","CardStrokeColorDefaultBrush",
        "AccentFillColorDefaultBrush","SubtleFillColorSecondaryBrush","ControlFillColorDefaultBrush"];
    private bool ApplyPalette(bool light)
    {
        bool custom=_preset!=FeedbackTheme.Default && !SystemParameters.HighContrast;
        Stage.Visibility=custom ? Visibility.Visible : Visibility.Collapsed;
        LeftWave.Visibility=RightWave.Visibility=custom ? Visibility.Collapsed : Visibility.Visible;
        RecorderGrid.MaxWidth=custom?720:540;
        MeetingToggle.Style=(Style)Resources[custom?"ArtDisc":"RecordDisc"];
        if(!custom)
        {
            foreach(string key in ColorKeys) Resources.Remove(key);
            NavigationTint.Background=ContentSurface.Background=null;
            RecordSurface.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
            PageTitle.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
            return false;
        }

        var c=FeedbackPalette.For(_preset);
        int bg=light?0xf8faff:c.Base;
        int accent=light?FeedbackPalette.Mix(c.First,0x090923,.62):c.First;
        Resources[ColorKeys[0]]=c.Panel(light);
        Resources[ColorKeys[1]]=FeedbackPalette.Paint(accent,49);
        Resources[ColorKeys[2]]=FeedbackPalette.Paint(accent);
        Resources[ColorKeys[3]]=FeedbackPalette.Paint(accent,38);
        Resources[ColorKeys[4]]=FeedbackPalette.Paint(accent,19);
        PageTitle.Foreground=c.Sweep(light);
        RecordSurface.Background=FeedbackPalette.Paint(accent);
        NavigationTint.Background=new LinearGradientBrush(
            FeedbackPalette.Paint(FeedbackPalette.Mix(bg,c.First,.15),217).Color,
            FeedbackPalette.Paint(FeedbackPalette.Mix(bg,c.Last,.14),231).Color,81);
        ContentSurface.Background=FeedbackPalette.Paint(FeedbackPalette.Mix(bg,light?0xeeeeff:0x010209,.48));
        Stage.Background=new LinearGradientBrush
        {
            StartPoint=new Point(0,0),EndPoint=new Point(1,.3),
            GradientStops={new(FeedbackPalette.Paint(FeedbackPalette.Mix(0x040411,c.First,.15)).Color,0),
                new(Color.FromRgb(3,4,12),.49),new(FeedbackPalette.Paint(FeedbackPalette.Mix(0x040411,c.Last,.18)).Color,1)}
        };
        Contours.Stroke=c.Sweep(false,112);
        Contours.Data=Wireframe(_preset);
        return true;
    }

    // These curves are static. Only the small central light field animates.
    private static Geometry Wireframe(FeedbackTheme theme)
    {
        var lines=new StreamGeometry();
        using(var pen=lines.Open())
        for(int side=0;side<2;side++)
        for(int i=0;i<16;i++)
        {
            double f=i/15.0;
            Point P(double x,double y)=>new(side==0?x:600-x,side==0?y:116-y);
            pen.BeginFigure(P(0,8+100*f),false,false);
            if(theme==FeedbackTheme.Cyberpunk)
            {
                pen.LineTo(P(60+65*f,8+100*f),true,false);
                pen.LineTo(P(110+65*f,43+30*f),true,false);
                pen.LineTo(P(188+f*18,43+30*f),true,false);
            }
            else
            {
                double bend=(int)theme*13;
                pen.BezierTo(P(66,146-bend-80*f),P(97,4+bend*f),P(134,42+30*f),true,true);
                pen.BezierTo(P(161,67+52*f),P(186,32+21*f),P(210,58),true,true);
            }
        }
        lines.Freeze();
        return lines;
    }
}
