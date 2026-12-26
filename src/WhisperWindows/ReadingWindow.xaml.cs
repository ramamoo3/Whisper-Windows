using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

namespace WhisperWindows;

public partial class ReadingWindow : Window
{
    internal ReadingWindow()
    {
        InitializeComponent();
        var work=SystemParameters.WorkArea;
        Width=Math.Min(1160,work.Width-48);
        Height=Math.Min(1000,work.Height-56);
    }

    internal void Display(FlowDocument document)
    {
        CloseFind();
        Article.Document=document;
        _turns=document.Blocks.OfType<Paragraph>().Where(p=>p.Tag is Notes.ReviewLine && p.Inlines.LastInline is Run)
            .Select(p=>(Run)p.Inlines.LastInline!).ToArray();
        FindSpeaker.ItemsSource=new[]{"All speakers"}.Concat(_turns.Select(Speaker).Distinct()).ToArray();
        FindSpeaker.SelectedIndex=0;
        JumpTranscript.IsEnabled=ShowFind.IsEnabled=_turns.Length>0;
        Article.ScrollToHome();
    }

    private Run[] _turns=[];
    private readonly List<(Run Turn,int Start,int Count)> _hits=[];
    private int _match;

    private static string Speaker(Run turn)
    {
        var row=(Notes.ReviewLine)turn.Tag;
        return row.Source+(row.Label.Length>0?" · "+row.Label:"");
    }

    private void Top_Click(object sender,RoutedEventArgs e)=>Article.ScrollToHome();
    private void JumpTranscript_Click(object sender,RoutedEventArgs e)=>_turns.FirstOrDefault()?.BringIntoView();
    private void CloseFind_Click(object sender,RoutedEventArgs e)=>CloseFind();
    private void CloseFind()
    {
        FindBar.Visibility=Visibility.Collapsed;
        Query.Clear();
        _hits.Clear();
    }

    private void ShowFind_Click(object sender,RoutedEventArgs e)
    {
        if(!ShowFind.IsEnabled || !Actions.IsEnabled) return;
        EndEdit();
        FindBar.Visibility=Visibility.Visible;
        Query.Focus();
        Query.SelectAll();
        SearchTurns();
    }

    private void SpeakerChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)=>SearchTurns();
    private void QueryChanged(object sender,System.Windows.Controls.TextChangedEventArgs e)=>SearchTurns();
    private void FindNext_Click(object sender,RoutedEventArgs e)=>SelectHit(_match+1);
    private void FindPrevious_Click(object sender,RoutedEventArgs e)=>SelectHit(_match-1);
    private void SearchTurns()
    {
        if(FindBar.Visibility!=Visibility.Visible) return;
        var query=Query.Text.Trim();
        _hits.Clear();
        foreach(var run in _turns)
        {
            if(FindSpeaker.SelectedIndex>0 && Speaker(run)!=FindSpeaker.SelectedItem as string) continue;
            var text=run.Text;
            if(query.Length==0) { _hits.Add((run,0,text.Length)); continue; }
            int from=0;
            while(text.IndexOf(query,from,StringComparison.OrdinalIgnoreCase) is int pos && pos>=0)
            {
                _hits.Add((run,pos,query.Length));
                from=pos+query.Length;
            }
        }
        FindPrevious.IsEnabled=FindNext.IsEnabled=_hits.Count>1;
        if(_hits.Count==0) { ResultCount.Text="No matches"; Article.Selection.Select(Article.CaretPosition,Article.CaretPosition); }
        else SelectHit(0);
    }

    private void SelectHit(int index)
    {
        if(_hits.Count==0) return;
        _match=(index+_hits.Count)%_hits.Count;
        var (turn,start,count)=_hits[_match];
        Article.Selection.Select(turn.ContentStart.GetPositionAtOffset(start),turn.ContentStart.GetPositionAtOffset(start+count));
        ((Paragraph)turn.Parent).BringIntoView();
        ResultCount.Text=$"{_match+1} of {_hits.Count}";
    }

    private MainWindow? _host;
    private MainWindow.Entry? _entry;
    private string _snapshot="";
    private Notes.ReviewLine? _row;
    private string? _heard;
    private int _offset;

    internal void OpenNote(MainWindow host,MainWindow.Entry entry,string text)
    {
        _host=host;
        _entry=entry;
        _snapshot=text;
        ReaderAudio.SetNote(text);
        EndEdit();
        Display(host.RenderNote(text,true,true));
    }

    private void EndEdit()
    {
        Editing.Visibility=Visibility.Collapsed;
        _row=null;
        _heard=null;
        Notice.Text="";
        NewText.Clear();
    }
    private void EditSpeaker_Click(object sender,RoutedEventArgs e)=>BeginEdit(false);
    private void Correct_Click(object sender,RoutedEventArgs e)=>BeginEdit(true);
    internal void BeginEdit(bool correcting)
    {
        CloseFind();
        EndEdit();
        var selection=Article.Selection;
        var para=selection.Start.Paragraph;
        if(para?.Tag is not Notes.ReviewLine row || selection.End.Paragraph!=para || para.Inlines.LastInline is not Run speech)
        {
            Notice.Text=correcting?"Highlight a word or phrase in one transcript line first.":"Click a transcript turn first.";
            return;
        }
        if(correcting)
        {
            _heard=selection.Text.Trim();
            if(!TextRules.Phrase(_heard) || selection.Start.CompareTo(speech.ElementStart)<0)
            { Notice.Text="Select just the misheard words in one transcript line."; return; }
            _offset=new TextRange(speech.ContentStart,selection.Start).Text.Length+selection.Text.Length-selection.Text.TrimStart().Length;
        }
        _row=row;
        EditLabel.Text=correcting?$"Replace “{_heard}” and learn this spelling":$"Speaker · {row.Source} · {row.Display[1..9]}";
        ApplyEdit.Content=correcting?"Replace & learn":"Save speaker";
        EveryTurn.IsChecked=!correcting && row.Label is not ("" or "unknown" or "overlap");
        EveryTurn.Visibility=!correcting && row.Label is not ("" or "unknown" or "overlap")?Visibility.Visible:Visibility.Collapsed;
        EveryTurn.Content="Rename all matching turns on "+row.Source;
        NewText.MaxLength=correcting?64:48;
        NewText.Text=correcting?_heard:row.Label;
        Editing.Visibility=Visibility.Visible;
        NewText.Focus();
        NewText.SelectAll();
        para.BringIntoView();
    }

    private async void Apply_Click(object sender,RoutedEventArgs e)
    {
        if(_row==null || _entry==null || _host==null || !Editing.IsEnabled) return;
        var scroll=Article.VerticalOffset;
        Editing.IsEnabled=Actions.IsEnabled=false;
        try
        {
            var result=await _host.EditInReader(_entry,_snapshot,_row,NewText.Text.Trim(),EveryTurn.IsChecked==true,_heard,_offset);
            _snapshot=result.Text;
            ReaderAudio.SetNote(_snapshot);
            EndEdit();
            Notice.Text=result.Status;
            Display(_host.RenderNote(_snapshot,true,true));
            Article.UpdateLayout();
            Article.ScrollToVerticalOffset(scroll);
        }
        catch(Exception ex) { Notice.Text=ex.Message; }
        finally { Editing.IsEnabled=Actions.IsEnabled=true; }
    }

    private void Cancel_Click(object sender,RoutedEventArgs e)=>EndEdit();
    private void Done_Click(object sender,RoutedEventArgs e)=>Close();

    private void Reader_KeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
        {
            ShowFind_Click(sender,e);
            e.Handled=true;
            return;
        }
        if(FindBar.Visibility==Visibility.Visible)
        {
            if(e.Key==Key.Escape) CloseFind();
            else if(e.Key==Key.F3 || e.Key==Key.Enter && Query.IsKeyboardFocused)
                SelectHit(_match+(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?-1:1));
            else return;
            e.Handled=true;
            return;
        }
        if(e.Key!=Key.Escape) return;
        e.Handled=true;
        if(_row!=null) EndEdit(); else Close();
    }
}
