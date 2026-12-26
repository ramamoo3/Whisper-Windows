using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using ContextMenu=System.Windows.Controls.ContextMenu;
using MenuItem=System.Windows.Controls.MenuItem;
using RichTextBox=System.Windows.Controls.RichTextBox;
using MouseEventArgs=System.Windows.Input.MouseEventArgs;

namespace WhisperWindows;

// Only timed speech runs are editable. Always map by row and offset, even
// when a sentence occurs several times or both tracks have the same label.
internal static class TranscriptSelection
{
    internal static bool SelectWord(RichTextBox box,TextPointer? point)
    {
        if(point?.Paragraph is not { Tag:Notes.ReviewLine, Inlines.LastInline:Run speech } ||
            point.CompareTo(speech.ContentStart)<0 || point.CompareTo(speech.ContentEnd)>0) return false;
        int offset=speech.ContentStart.GetOffsetToPosition(point);
        foreach(Match m in Regex.Matches(speech.Text,@"[\p{L}\p{N}\p{M}_]+(?:[.'’&-][\p{L}\p{N}\p{M}_]+)*[+#]*"))
        {
            if(m.Index>offset) break;
            if(m.Index+m.Length<offset || !TextRules.Phrase(m.Value)) continue;
            box.Selection.Select(speech.ContentStart.GetPositionAtOffset(m.Index),
                speech.ContentStart.GetPositionAtOffset(m.Index+m.Length));
            return true;
        }
        return false;
    }

    internal static void SelectAtPointer(RichTextBox box,MouseEventArgs e)
    {
        var point=box.GetPositionFromPoint(e.GetPosition(box),false);
        if(point==null || !box.Selection.IsEmpty && box.Selection.Contains(point)) return;
        box.CaretPosition=point;
    }

    internal static void Attach(RichTextBox box,Action<bool> edit,Action<string> report,Action<ContextMenu>? extra=null)
    {
        var menu=new ContextMenu { PlacementTarget=box };
        menu.Items.Add(new MenuItem { Header="Copy", Command=ApplicationCommands.Copy, CommandTarget=box, InputGestureText="Ctrl+C" });
        menu.Items.Add(new MenuItem { Header="Select all", Command=ApplicationCommands.SelectAll, CommandTarget=box });
        int firstEdit=menu.Items.Count;
        menu.Items.Add(new Separator());
        Add(menu,"Edit speaker",()=>edit(false),"F2");
        Add(menu,"Correct text",()=>edit(true),"Ctrl+H");
        extra?.Invoke(menu);
        box.ContextMenu=menu;
        box.PreviewMouseRightButtonDown+=(_,e)=>SelectAtPointer(box,e);
        box.ContextMenuOpening+=(_,_)=>
        {
            bool editable=box.Selection.Start.Paragraph?.Tag is Notes.ReviewLine;
            foreach(var item in menu.Items.Cast<FrameworkElement>().Skip(firstEdit))
                item.Visibility=editable ? Visibility.Visible : Visibility.Collapsed;
        };

        // WPF's built-in rich-text copy bypasses the clipboard privacy flags.
        System.Windows.DataObject.AddCopyingHandler(box,(_,e)=>{ if(e.IsDragDrop) e.CancelCommand(); });
        CommandManager.AddPreviewExecutedHandler(box,async (_,e)=>
        {
            if(e.Command!=ApplicationCommands.Copy) return;
            e.Handled=true;
            if(box.Selection.IsEmpty) return;
            try
            {
                if(!await MainWindow.TryCopyAsync(box.Selection.Text,CancellationToken.None))
                    report("Could not verify the copied text. Try Copy again.");
            }
            catch(Exception) { report("Could not copy the selection."); }
        });
    }

    internal static void Add(ContextMenu menu,string title,Action click,string shortcut="")
    {
        var item=new MenuItem { Header=title,InputGestureText=shortcut };
        item.Click+=(_,_)=>click();
        menu.Items.Add(item);
    }

    // Also cover the editable TextBox inside a speaker ComboBox. During an
    // asynchronous cut, remove only the exact selection that was copied.
    internal static void ProtectEditor(UIElement container,Action<string> report)
    {
        System.Windows.DataObject.AddCopyingHandler(container,(_,e)=>{ if(e.IsDragDrop) e.CancelCommand(); });
        CommandManager.AddPreviewExecutedHandler(container,async (_,e)=>
        {
            if(e.Command!=ApplicationCommands.Copy && e.Command!=ApplicationCommands.Cut) return;
            e.Handled=true;
            if(e.OriginalSource is not System.Windows.Controls.TextBox field || field.SelectionLength==0) return;
            string selected=field.SelectedText;
            int start=field.SelectionStart;
            try
            {
                if(!await MainWindow.TryCopyAsync(selected,CancellationToken.None)) report("Could not verify the copied text.");
                else if(e.Command==ApplicationCommands.Cut && field.IsVisible && field.IsEnabled && field.IsKeyboardFocusWithin &&
                    field.SelectionStart==start && field.SelectedText==selected) field.SelectedText="";
            }
            catch(Exception) { report("Could not copy the selection."); }
        });
    }
}

public partial class MainWindow
{
    private void Preview_KeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(Preview.Selection.Start.Paragraph?.Tag is not Notes.ReviewLine) return;
        if(e.Key==Key.F2) OpenSelectedTurn(false);
        else if(e.Key==Key.H && Keyboard.Modifiers==ModifierKeys.Control) OpenSelectedTurn(true);
        else return;
        e.Handled=true;
    }

    private void PreviewWord_Click(object sender,MouseButtonEventArgs e)
    {
        if(e.ClickCount!=2 || !TranscriptSelection.SelectWord(Preview,Preview.GetPositionFromPoint(e.GetPosition(Preview),false))) return;
        e.Handled=true;
        OpenSelectedTurn(true);
    }

    internal void OpenSelectedTurn(bool correcting)
    {
        if(_closing || _savingLabel || Preview.Document.Tag is not string text ||
           Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry) return;
        if(ReaderBusy()) return;
        var selection=Preview.Selection;
        if(selection.Start.Paragraph is not { Tag:Notes.ReviewLine row, Inlines.LastInline:Run speech } para ||
           selection.End.Paragraph!=para)
        { LibraryStatus.Text="Select words in just one turn."; return; }
        int start=speech.ContentStart.GetOffsetToPosition(selection.Start);
        int end=speech.ContentStart.GetOffsetToPosition(selection.End);
        if(correcting && (start<0 || end>speech.Text.Length))
        { LibraryStatus.Text="Select just the spoken words."; return; }
        var reader=PrepareReader(entry,text);
        if(!_layoutOnly)
        {
            if(!reader.IsVisible) reader.Show();
            if(reader.WindowState==WindowState.Minimized) reader.WindowState=WindowState.Normal;
            reader.Activate();
        }
        reader.EditAt(row,correcting ? start : 0,correcting ? end : 0,correcting);
    }
}

public partial class ReadingWindow
{
    // User-selected suggestions live only for this open note. A matching
    // speaker number in another recording carries no identity information.
    private string[] _otherNames=[];

    internal async Task SuggestNames(MainWindow.Entry source)
    {
        var current=_entry;
        if(_host==null || current==null || current.Path==source.Path || HasEditor) return;
        try
        {
            string text=await _host.ReadLibraryMeeting(source);
            if(!ReferenceEquals(current,_entry) || HasEditor) return;
            _otherNames=Notes.Review(text).Select(row=>row.Label)
                .Where(name=>name is not ("" or "unknown" or "overlap") &&
                    !Regex.IsMatch(name,@"^Speaker \d+$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToArray();
            Notice.Text=_otherNames.Length==0 ? "No named speakers in that note." :
                "Names available in Edit speaker until you close this note. Choose each assignment yourself.";
        }
        catch(Exception ex) { Notice.Text=ex.Message; }
    }

    internal void EditAt(Notes.ReviewLine row,int start,int end,bool correcting)
    {
        var run=_turns.FirstOrDefault(t=>row.Equals(t.Tag));
        if(run==null || start<0 || end<start || end>run.Text.Length) return;
        Article.Selection.Select(run.ContentStart.GetPositionAtOffset(start),run.ContentStart.GetPositionAtOffset(end));
        BeginEdit(correcting);
    }

    private void Article_Click(object sender,MouseButtonEventArgs e)
    {
        if(HasEditor || e.ClickCount!=2 ||
           !TranscriptSelection.SelectWord(Article,Article.GetPositionFromPoint(e.GetPosition(Article),false))) return;
        e.Handled=true;
        BeginEdit(true);
    }

    private void More_Click(object sender,RoutedEventArgs e)
    {
        var menu=new ContextMenu { PlacementTarget=More,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        AddTurnActions(menu);
        if(_host!=null)
        {
            var names=new MenuItem { Header="Suggest names from another note",
                ToolTip="Choose a meeting from the current Library results. Only names are suggested." };
            foreach(var source in _host.Files.Items.OfType<MainWindow.Entry>()
                .Where(x=>x.Meeting && x.Path!=_entry?.Path && x.Heading?.Memo!=true).Take(40))
            {
                var option=new MenuItem { Header=$"{source.DisplayName} · {source.DateLabel}" };
                option.Click+=async (_,_)=>await SuggestNames(source);
                names.Items.Add(option);
            }
            if(names.Items.Count>0) menu.Items.Add(names);
            if(_otherNames.Length>0) TranscriptSelection.Add(menu,"Clear suggested names",()=>
                { _otherNames=[]; Notice.Text="Suggested names cleared."; });
        }
        menu.IsOpen=true;
    }

    private void AddTurnActions(ContextMenu menu)
    {
        TranscriptSelection.Add(menu,"Review unassigned or overlapping speech",()=>
        {
            ShowFind_Click(this,new RoutedEventArgs());
            Query.Clear();
            FindSpeaker.SelectedIndex=1;
        });
        TranscriptSelection.Add(menu,"Split turn at cursor",()=>BeginStructure(true));
        TranscriptSelection.Add(menu,"Join with next turn",()=>BeginStructure(false));
    }
}
