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
    internal static Color Tone(int c,byte a=255)=>Color.FromArgb(a,(byte)(c>>16),(byte)(c>>8),(byte)c);
    internal static SolidColorBrush Paint(int c,byte a=255)
    {
        var brush=new SolidColorBrush(Tone(c,a));
        brush.Freeze();
        return brush;
    }
    internal static int Mix(int a,int b,double f)
    {
        int Channel(int shift)=>(int)Math.Round(((a>>shift)&255)*(1-f)+((b>>shift)&255)*f);
        return (Channel(16)<<16)|(Channel(8)<<8)|Channel(0);
    }
    internal Brush Panel(bool light,byte alpha=255)
    {
        int bg=light?0xfafbfe:Base;
        var brush=new LinearGradientBrush(
            Tone(Mix(bg,First,light?.045:.08),alpha),
            Tone(Mix(bg,Last,light?.035:.055),alpha),28);
        brush.Freeze();
        return brush;
    }
}

public partial class MainWindow
{
    private static readonly string[] ColorKeys=["CardBackgroundFillColorDefaultBrush","CardStrokeColorDefaultBrush",
        "AccentFillColorDefaultBrush","SubtleFillColorSecondaryBrush","ControlFillColorDefaultBrush",
        "AccentButtonBackground","AccentButtonBackgroundPointerOver","AccentButtonBackgroundPressed",
        "AccentButtonForeground","AccentButtonForegroundPointerOver","AccentButtonForegroundPressed",
        "AccentButtonBorderBrush"];
    private bool ApplyPalette(bool light)
    {
        Resources["ConfirmSurface"]=SystemParameters.HighContrast ? System.Windows.SystemColors.WindowBrush : FeedbackPalette.Paint(light?0xFAFAFC:0x22242C,light?(byte)242:(byte)240);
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
            HeroArt.LightTheme=light;
            return false;
        }

        var c=FeedbackPalette.For(_preset);
        int bg=light?0xf6f8fc:c.Base;
        // Soften neon accents while preserving luminance so buttons stay calm and readable.
        int lum=(((c.First>>16)&255)*30+((c.First>>8)&255)*59+(c.First&255)*11)/100;
        int neutral=(lum<<16)|(lum<<8)|lum;
        int accent=light?FeedbackPalette.Mix(c.First,0x0c1428,.56):FeedbackPalette.Mix(c.First,neutral,.26);
        int accentHover=light?FeedbackPalette.Mix(accent,0x000000,.10):FeedbackPalette.Mix(accent,0xffffff,.12);
        int accentPress=light?FeedbackPalette.Mix(accent,0x000000,.18):FeedbackPalette.Mix(accent,0x000000,.12);
        var accentInk=FeedbackPalette.Paint(light?0xffffff:0x0e131e);
        Resources[ColorKeys[0]]=c.Panel(light,light?(byte)216:(byte)214);
        Resources[ColorKeys[1]]=FeedbackPalette.Paint(accent,light?(byte)30:(byte)36);
        Resources[ColorKeys[2]]=FeedbackPalette.Paint(accent);
        Resources[ColorKeys[3]]=FeedbackPalette.Paint(accent,light?(byte)28:(byte)32);
        Resources[ColorKeys[4]]=FeedbackPalette.Paint(accent,light?(byte)16:(byte)20);
        Resources[ColorKeys[5]]=FeedbackPalette.Paint(accent);
        Resources[ColorKeys[6]]=FeedbackPalette.Paint(accentHover);
        Resources[ColorKeys[7]]=FeedbackPalette.Paint(accentPress);
        Resources[ColorKeys[8]]=accentInk;
        Resources[ColorKeys[9]]=accentInk;
        Resources[ColorKeys[10]]=accentInk;
        Resources[ColorKeys[11]]=FeedbackPalette.Paint(accent,light?(byte)90:(byte)72);
        // Keep the navigation rail visibly translucent while the main surface uses cohesive frosted glass.
        var navBrush=new LinearGradientBrush(
            FeedbackPalette.Tone(FeedbackPalette.Mix(bg,c.First,.12),light?(byte)176:(byte)158),
            FeedbackPalette.Tone(FeedbackPalette.Mix(bg,c.Last,.11),light?(byte)190:(byte)172),81);
        navBrush.Freeze();
        NavigationTint.Background=navBrush;
        ContentSurface.Background=FeedbackPalette.Paint(FeedbackPalette.Mix(bg,light?0xeef1fa:0x060912,.38),light?(byte)218:(byte)214);
        if(light)
        {
            var lightStage=new RadialGradientBrush
            {
                RadiusX=.72,RadiusY=.96,
                GradientStops={
                    new(FeedbackPalette.Tone(FeedbackPalette.Mix(0xf4f7fc,c.First,.22),220),0),
                    new(FeedbackPalette.Tone(FeedbackPalette.Mix(0xeaf0fa,c.Last,.16),215),.58),
                    new(FeedbackPalette.Tone(FeedbackPalette.Mix(0xe4eaf6,c.Base,.08),220),1)}
            };
            lightStage.Freeze();
            Stage.Background=lightStage;
            Stage.BorderBrush=FeedbackPalette.Paint(accent,38);
            Stage.BorderThickness=new Thickness(1);
        }
        else
        {
            var stageBrush=new RadialGradientBrush
            {
                RadiusX=.64,RadiusY=.94,
                GradientStops={
                    new(FeedbackPalette.Tone(FeedbackPalette.Mix(0x090d18,c.First,.14)),0),
                    new(FeedbackPalette.Tone(FeedbackPalette.Mix(0x080b15,c.Last,.09)),.58),
                    new(Color.FromRgb(10,13,24),1)}
            };
            stageBrush.Freeze();
            Stage.Background=stageBrush;
            Stage.BorderBrush=FeedbackPalette.Paint(0xffffff,24);
            Stage.BorderThickness=new Thickness(1);
        }
        HeroArt.LightTheme=light;
        return true;
    }
}
