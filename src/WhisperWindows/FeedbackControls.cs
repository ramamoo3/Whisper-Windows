using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Media = System.Windows.Media;

namespace WhisperWindows;

public partial class MainWindow
{
    private readonly DispatcherTimer _animationClock = new(DispatcherPriority.Background)
        { Interval=TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch _sampleTime=new();
    private readonly Stopwatch _activityTime=new();
    private FeedbackTheme _preset;
    private const string SampleHelp="App colors, recording and transcription.";

    internal static readonly string[] ThemeNames=["Default","Snow Globe","Aurora","Cyberpunk","Psychedelic","Point Cloud","The OG"];

    internal static FeedbackTheme ParseAnimation(string? name) =>
        name=="Orbit" ? FeedbackTheme.Cyberpunk : name=="Ember" ? FeedbackTheme.Psychedelic :
        Enum.TryParse<FeedbackTheme>(name,out var choice) && Enum.IsDefined(choice) ? choice : FeedbackTheme.Default;

    private static readonly string[] Modes=["System","Light","Dark"];
    private int ThemeIndex => Math.Max(0,Array.IndexOf(Modes,_settings.Appearance))*ThemeNames.Length+(int)ParseAnimation(_settings.Animation);

    private void InitAnimations(bool layoutOnly)
    {
        _preset=ParseAnimation(_settings.Animation);
        AnimationChoice.ItemsSource=Modes.SelectMany(mode=>ThemeNames.Select(name=>name+" · "+mode)).ToArray();
        AnimationChoice.SelectedIndex=ThemeIndex;
        ApplyAppearance(_settings.Appearance);
        ApplyAnimation();
        _animationClock.Tick+=(_,_)=>DrawFeedback();
        IsVisibleChanged+=(_,_)=>DrawFeedback();
        StateChanged+=(_,_)=>DrawFeedback();
        HomePage.IsVisibleChanged+=(_,_)=>DrawFeedback();
        SampleArt.IsVisibleChanged+=(_,_)=>DrawFeedback();
        AnimationChoice.SelectionChanged+=(_,_)=>{
            if(AnimationChoice.SelectedIndex<0) return;
            int index=AnimationChoice.SelectedIndex;
            _preset=(FeedbackTheme)(index%ThemeNames.Length);
            var mode=Modes[index/ThemeNames.Length];
            ApplyAppearance(mode);
            ApplyAnimation();
            PreviewAnimation();
            if(layoutOnly) return;
            _settings.Appearance=mode;
            _settings.Animation=_preset.ToString();
            SaveSettings();
        };
    }

    private void ApplyAnimation()
    {
        HeroArt.Preset=SampleArt.Preset=ActivityArt.Preset=_preset;
        ApplyIndicator();
        SampleArt.Reset();
        for(int i=0;i<11;i++)
            SampleArt.Update(RibbonPhase.Listening,i*.07,.17+.65*Math.Pow(Math.Sin(i*.78),2),true);
        ApplyGlass();
        HeroArt.Update(RibbonPhase.Listening,.8,.46,false);
        _overlay.Ribbon.InvalidateVisual();
        Activity.Visibility=HasActivity ? Visibility.Visible : Visibility.Collapsed;
        DrawFeedback();
    }

    private bool HasActivity => _preset!=FeedbackTheme.Default && _state is State.Meeting or State.Processing or State.Recording;

    private void RefreshAnimationState()
    {
        _activityTime.Restart();
        if(!HasActivity) HeroArt.Update(RibbonPhase.Listening,.8,.46,false);
        Activity.Visibility=HasActivity ? Visibility.Visible : Visibility.Collapsed;
        ActivityLabel.Text=_state switch
        {
            State.Meeting=>"Recording meeting", State.Recording=>"Listening",
            State.Processing=>"Transcribing", _=>""
        };
        DrawFeedback();
    }

    private void PreviewAnimation_Click(object sender,RoutedEventArgs e) => PreviewAnimation();

    private void PreviewAnimation()
    {
        _sampleTime.Restart();
        DrawFeedback();
    }

    private void DrawFeedback()
    {
        if(_closing) { _animationClock.Stop(); return; }
        bool visible=IsVisible && WindowState!=WindowState.Minimized;
        bool motion=SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        double preview=_sampleTime.Elapsed.TotalSeconds;
        if(_sampleTime.IsRunning)
        {
            if(!visible || !SampleArt.IsVisible || preview>=5 || !motion)
            {
                _sampleTime.Reset();
                SampleArt.Update(RibbonPhase.Listening,0,.35,false);
                SampleHint.Text=SampleHelp;
            }
            else
            {
                bool listen=preview<2.7;
                SampleHint.Text=listen ? "Preview · Recording" : "Preview · Transcribing";
                SampleArt.Update(listen ? RibbonPhase.Listening : RibbonPhase.Processing,
                    listen ? preview : preview-2.7,.12+.74*Math.Pow(Math.Sin(preview*5),2),true);
            }
        }
        double seconds=_activityTime.Elapsed.TotalSeconds;
        bool metering=motion && _preset!=FeedbackTheme.Default;
        if(_meeting!=null && _meeting.MeterEnabled!=metering) _meeting.MeterEnabled=metering;
        double level=_state==State.Recording ? _capture?.Level??0 : _meeting?.Level??0;
        if(visible && HasActivity)
        {
            bool hero=HeroArt.IsVisible && HomePage.IsVisible;
            ActivityArt.Visibility=hero ? Visibility.Collapsed : Visibility.Visible;
            var art=hero ? HeroArt : ActivityArt;
            art.LightTheme=!hero && Foreground is Media.SolidColorBrush ink && ink.Color.R<128;
            art.Update(_state==State.Processing ? RibbonPhase.Processing : RibbonPhase.Listening,
                seconds,level,motion);
        }
        _floating?.DrawFeedback(_preset,seconds,motion,level);
        // The overlay already owns its clock. The floating recorder can outlive the visible main window.
        _animationClock.IsEnabled=!_closing && motion &&
            (_sampleTime.IsRunning || HasActivity && (visible || _floating?.IsVisible==true));
    }
}

public partial class MeetingIndicator
{
    internal void DrawFeedback(FeedbackTheme theme,double seconds,bool motion,double level=.32)
    {
        if(_savedFolder!=null) return;
        if(MeetingArt.Preset!=theme && !SystemParameters.HighContrast)
        {
            var colors=FeedbackPalette.For(theme);
            Surface.BorderBrush=FeedbackPalette.Paint(theme==FeedbackTheme.Default?0x444b5c:colors.First);
            Surface.Background=theme==FeedbackTheme.Default ? FeedbackPalette.Paint(0x1a1d26) : colors.Panel(false);
        }
        MeetingArt.Preset=theme;
        bool show=theme!=FeedbackTheme.Default && !SystemParameters.HighContrast;
        if(show!=(MeetingArt.Visibility==Visibility.Visible))
        {
            MeetingArt.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
            LightHost.Width=show ? 48 : 28;
            Halo.Visibility=show || _processing ? Visibility.Collapsed : Visibility.Visible;
            StageIcon.Visibility=!show && _processing ? Visibility.Visible : Visibility.Collapsed;
            RedDot.HorizontalAlignment=show ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Center;
            RedDot.VerticalAlignment=show ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        }
        if(!show) return;
        MeetingArt.Update(_processing ? RibbonPhase.Processing : RibbonPhase.Listening,seconds,level,motion);
    }
}
