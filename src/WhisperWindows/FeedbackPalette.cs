using System.Windows;
using System.Windows.Media;
using Brush=System.Windows.Media.Brush;
using Color=System.Windows.Media.Color;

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
        FeedbackTheme.TheOG=>new(0x3de0fa,0xfd68ba,0x15122c),
        _=>new(0x86b7ff,0xcebafa,0x171921)
    };
    private static Color Tone(int c,byte a=255)=>Color.FromArgb(a,(byte)(c>>16),(byte)(c>>8),(byte)c);
    internal static SolidColorBrush Paint(int c,byte a=255)
    {
        var brush=new SolidColorBrush(Tone(c,a));
        brush.Freeze();
        return brush;
    }
    internal static int Mix(int a,int b,double f)
    {
        int Channel(int shift)=>(int)(((a>>shift)&255)*(1-f)+((b>>shift)&255)*f);
        return (Channel(16)<<16)|(Channel(8)<<8)|Channel(0);
    }
    internal Brush Panel(bool light)
    {
        int bg=light?0xffffff:Base;
        var brush=new LinearGradientBrush(Tone(Mix(bg,First,light?.06:.095)),Tone(Mix(bg,Last,.055)),28);
        brush.Freeze();
        return brush;
    }
}

public partial class MainWindow
{
    private static readonly string[] ColorKeys=["CardBackgroundFillColorDefaultBrush","CardStrokeColorDefaultBrush",
        "AccentFillColorDefaultBrush","SubtleFillColorSecondaryBrush","ControlFillColorDefaultBrush"];
    private bool ApplyPalette(bool light)
    {
        Resources["ConfirmSurface"]=SystemParameters.HighContrast ? System.Windows.SystemColors.WindowBrush : FeedbackPalette.Paint(light?0xFAFAFC:0x25262D);
        Resources["DeleteInk"]=SystemParameters.HighContrast ? Foreground : FeedbackPalette.Paint(light?0x993C45:0xE7A0A5);
        Resources["SaveInk"]=SystemParameters.HighContrast ? Foreground : FeedbackPalette.Paint(light?0x31755F:0x91CBBA);
        bool custom=_preset!=FeedbackTheme.Default && !SystemParameters.HighContrast;
        Stage.Visibility=custom ? Visibility.Visible : Visibility.Collapsed;
        LeftWave.Visibility=RightWave.Visibility=custom ? Visibility.Collapsed : Visibility.Visible;
        RecorderGrid.MaxWidth=custom?720:540;
        MeetingAction.Visibility=custom ? Visibility.Collapsed : Visibility.Visible;
        System.Windows.Controls.Grid.SetColumn(MeetingToggle,custom?0:1);
        System.Windows.Controls.Grid.SetColumnSpan(MeetingToggle,custom?3:1);
        System.Windows.Controls.Grid.SetRow(MeetingToggle,custom?1:0);
        MeetingToggle.Style=(Style)Resources[custom?"ThemedRecord":"RecordDisc"];
        if(!custom)
        {
            foreach(string key in ColorKeys) Resources.Remove(key);
            NavigationTint.Background=ContentSurface.Background=null;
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
        var navBrush=new LinearGradientBrush(
            FeedbackPalette.Paint(FeedbackPalette.Mix(bg,c.First,.15),217).Color,
            FeedbackPalette.Paint(FeedbackPalette.Mix(bg,c.Last,.14),231).Color,81);
        navBrush.Freeze();
        NavigationTint.Background=navBrush;
        ContentSurface.Background=FeedbackPalette.Paint(FeedbackPalette.Mix(bg,light?0xeeeeff:0x010209,.48));
        var stageBrush=new RadialGradientBrush
        {
            RadiusX=.64,RadiusY=.94,
            GradientStops={
                new(FeedbackPalette.Paint(FeedbackPalette.Mix(0x030611,c.First,.105)).Color,0),
                new(FeedbackPalette.Paint(FeedbackPalette.Mix(0x030611,c.Last,.07)).Color,.58),
                new(Color.FromRgb(4,6,16),1)}
        };
        stageBrush.Freeze();
        Stage.Background=stageBrush;
        return true;
    }
}
