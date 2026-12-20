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
        Article.Document=document;
        Article.ScrollToHome();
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
            EndEdit();
            Notice.Text=result.Status;
            Article.Document=_host.RenderNote(_snapshot,true,true);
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
        if(e.Key!=Key.Escape) return;
        e.Handled=true;
        if(_row!=null) EndEdit(); else Close();
    }
}
