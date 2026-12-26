using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using MenuItem=System.Windows.Controls.MenuItem;
using ContextMenu=System.Windows.Controls.ContextMenu;

namespace WhisperWindows;

public partial class SummaryPlayer : System.Windows.Controls.UserControl
{
    private static SummaryPlayer? active;
    // Voice preferences are shared by the two views for this session only.
    private static string? voiceName;
    private static int speed;
    private SummarySpeech.Section[] sections=[];
    private string[] parts=[];
    private int section, part;
    private int menuVersion;
    private bool single;
    private ISummaryVoice? engine;
    private bool paused;
    private readonly DispatcherTimer timer=new() { Interval=TimeSpan.FromMilliseconds(100) };
    internal Func<ISummaryVoice> CreateEngine {get;set;}=()=>new LocalVoice();

    public SummaryPlayer()
    {
        InitializeComponent();
        timer.Tick+=(_,_)=>Poll();
        IsVisibleChanged+=(_,_)=>{ if(!IsVisible) Stop(); };
        IsEnabledChanged+=(_,_)=>{ if(!IsEnabled) Stop(); };
        Unloaded+=(_,_)=>Stop();
    }

    internal void SetNote(string? note)
    {
        Stop();
        sections=note==null?[]:SummarySpeech.Sections(note);
        Failure.Visibility=Visibility.Collapsed;
        Visibility=sections.Length>0?Visibility.Visible:Visibility.Collapsed;
        ShowState();
    }

    private void Listen_Click(object sender,RoutedEventArgs e)
    {
        if(sections.Length==0 || !IsEnabled) return;
        if(active!=this) { Play(0,false); return; }
        try
        {
            if(paused)
            {
                if(engine==null) SpeakPart();
                else engine.Resume();
                paused=false;
                timer.Start();
            }
            else
            {
                timer.Stop();
                engine!.Pause();
                paused=true;
            }
            ShowState();
        }
        catch(Exception) { ReportFailure(); }
    }

    private void Play(int index,bool justOne)
    {
        if(!IsEnabled || index<0 || index>=sections.Length) return;
        Failure.Visibility=Visibility.Collapsed;
        active?.Stop();
        active=this;
        single=justOne;
        BeginSection(index);
    }

    private void BeginSection(int index)
    {
        try
        {
            section=index;
            parts=sections[index].Parts();
            part=0;
            if(!paused)
            {
                SpeakPart();
                timer.Start();
            }
            ShowState();
        }
        catch(Exception) { ReportFailure(); }
    }

    private void SpeakPart()
    {
        engine??=CreateEngine();
        engine.Start(parts[part],voiceName,speed);
    }

    private void ShowState()
    {
        bool playing=active==this;
        ListenLabel.Text=!playing?"Read summary aloud":paused?"Resume":"Pause";
        SoundIcon.Text=!playing?"\uE767":paused?"\uE768":"\uE769";
        AutomationProperties.SetName(Listen,ListenLabel.Text);
        Listen.ToolTip=playing?ListenLabel.Text+" reading":"Listen to all summary sections with an installed Windows voice";
        ChooseSection.Visibility=!playing && sections.Length>1?Visibility.Visible:Visibility.Collapsed;
        StopButton.Visibility=Position.Visibility=playing?Visibility.Visible:Visibility.Collapsed;
        Previous.Visibility=Next.Visibility=playing && !single && sections.Length>1?Visibility.Visible:Visibility.Collapsed;
        Previous.IsEnabled=section>0;
        Next.IsEnabled=section+1<sections.Length;
        if(!playing) { Position.Text=""; return; }
        var count=single || sections.Length==1 ? "" : $"{section+1} of {sections.Length} · ";
        var chunk=parts.Length>1 ? $" · Part {part+1} of {parts.Length}" : "";
        Position.Text=count+sections[section].Title+chunk;
        Position.ToolTip=Position.Text;
    }

    private void Previous_Click(object sender,RoutedEventArgs e)=>Skip(-1);
    private void Next_Click(object sender,RoutedEventArgs e)=>Skip(1);
    private void Skip(int delta)
    {
        if(active!=this || single || section+delta<0 || section+delta>=sections.Length) return;
        timer.Stop();
        // Discard outstanding audio. Skipping while paused only queues the new
        // section. Nothing is sent to SAPI until the listener resumes.
        DisposeEngine();
        BeginSection(section+delta);
    }

    private void ChooseSection_Click(object sender,RoutedEventArgs e)=>SectionMenu().IsOpen=true;

    internal ContextMenu SectionMenu()
    {
        var menu=new ContextMenu { PlacementTarget=ChooseSection,
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        int version=++menuVersion;
        menu.Items.Add(new MenuItem {Header="Read one section",IsEnabled=false});
        foreach(int index in Enumerable.Range(0,sections.Length))
        {
            var item=new MenuItem {Header=sections[index].Title};
            item.Click+=(_,_)=>{
                if(version==menuVersion && active!=this && IsEnabled) Play(index,true);
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private void Options_Click(object sender,RoutedEventArgs e)
    {
        Failure.Visibility=Visibility.Collapsed;
        try
        {
            using var available=engine==null?CreateEngine():null;
            var voices=(engine??available!).Voices;
            var menu=new ContextMenu {PlacementTarget=Options,
                Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
            menu.Items.Add(new MenuItem {Header="Reading speed",IsEnabled=false});
            foreach(var (name,rate) in new[]{("Slower",-2),("Normal",0),("Faster",2),("Fastest",4)})
            {
                var item=new MenuItem {Header=name,IsChecked=speed==rate};
                item.Click+=(_,_)=>{
                    speed=rate;
                    try { active?.engine?.SetRate(rate); }
                    catch(Exception) { active?.ReportFailure(); }
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem {Header="Installed voices",IsEnabled=false});
            string current=voices.Contains(voiceName)?voiceName!:voices[0];
            foreach(string name in voices)
            {
                var item=new MenuItem {Header=name,IsChecked=name==current,IsEnabled=active==null};
                item.Click+=(_,_)=>voiceName=name;
                menu.Items.Add(item);
            }
            if(active!=null) menu.Items.Add(new MenuItem {Header="Stop to change voice",IsEnabled=false});
            menu.IsOpen=true;
        }
        catch(Exception) { ReportFailure(); }
    }

    internal void Poll()
    {
        try
        {
            if(active!=this || paused || engine?.Done!=true) return;
            if(part+1<parts.Length)
            {
                part++;
                SpeakPart();
                ShowState();
            }
            else if(!single && section+1<sections.Length) BeginSection(section+1);
            else Stop();
        }
        catch(Exception) { ReportFailure(); }
    }

    private void ReportFailure()
    {
        Stop();
        Failure.Text="Couldn’t read aloud. Check your audio output and install a Microsoft desktop voice in Windows Speech settings.";
        Failure.Visibility=Visibility.Visible;
    }

    private void Stop_Click(object sender,RoutedEventArgs e)=>Stop();
    internal void Stop()
    {
        menuVersion++;
        timer.Stop();
        if(active==this) active=null;
        DisposeEngine();
        paused=false;
        single=false;
        parts=[];
        section=part=0;
        ShowState();
    }

    private void DisposeEngine()
    {
        var previous=engine;
        engine=null;
        try { previous?.Dispose(); } catch(Exception) { }
    }
}
