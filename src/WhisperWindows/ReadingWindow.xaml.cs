using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Text.RegularExpressions;

namespace WhisperWindows;

public partial class ReadingWindow : Window
{
    internal ReadingWindow()
    {
        InitializeComponent();
        TranscriptSelection.Attach(Article,BeginEdit,message=>Notice.Text=message,AddTurnActions);
        TranscriptSelection.ProtectEditor(Editing,message=>{ EditError.Text=message; EditError.Visibility=Visibility.Visible; });
        var work=SystemParameters.WorkArea;
        Width=Math.Min(1160,work.Width-48);
        Height=Math.Min(1000,work.Height-56);
    }

    internal void Display(FlowDocument document)
    {
        EndEdit();
        CloseFind();
        Article.Document=document;
        _turns=document.Blocks.OfType<Paragraph>().Where(p=>p.Tag is Notes.ReviewLine && p.Inlines.LastInline is Run)
            .Select(p=>(Run)p.Inlines.LastInline!).ToArray();
        FindSpeaker.ItemsSource=new[]{"All speakers","Unassigned or overlapping","Numbers and unclear words"}.Concat(_turns.Select(Speaker).Distinct()).ToArray();
        FindSpeaker.SelectedIndex=0;
        RefreshActions();
        JumpTranscript.IsEnabled=ShowFind.IsEnabled=EditSpeaker.IsEnabled=CorrectText.IsEnabled=More.IsEnabled=_turns.Length>0;
        Article.ScrollToHome();
    }

    private Run[] _turns=[];
    private readonly List<(Run Turn,int Start,int Count)> _hits=[];
    private int _match;
    // Older notes have no calibrated confidence data. Review only explicit
    // uncertainty markers and numeric details that are worth checking.
    private static readonly Regex ReviewWords=new(@"(?<!\w)(?:\d+(?:[.,:/-]\d+)*%?|inaudible|unintelligible|unclear|indistinct)(?!\w)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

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
        CompactReader();
        Query.Clear();
        _hits.Clear();
    }

    private void ShowFind_Click(object sender,RoutedEventArgs e)
    {
        if(!ShowFind.IsEnabled || !Actions.IsEnabled) return;
        EndEdit();
        FindBar.Visibility=Visibility.Visible;
        CompactReader();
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
            if(FindSpeaker.SelectedIndex==1 && ((Notes.ReviewLine)run.Tag).Label is not ("" or "unknown" or "overlap")) continue;
            if(FindSpeaker.SelectedIndex>2 && Speaker(run)!=FindSpeaker.SelectedItem as string) continue;
            var text=run.Text;
            if(FindSpeaker.SelectedIndex==2)
            {
                foreach(Match hit in ReviewWords.Matches(text))
                    if(hit.Value.Contains(query,StringComparison.OrdinalIgnoreCase)) _hits.Add((run,hit.Index,hit.Length));
                continue;
            }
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
    private string? _structureEdit;
    private Paragraph? _anchor;
    private Thickness _anchorMargin;
    private bool _busy;
    private bool _refreshing;
    private int _template;
    private IEnumerable<Notes.ReviewLine> Rows=>_turns.Select(run=>(Notes.ReviewLine)run.Tag);
    internal bool HasEditor=>_row!=null || _busy;

    internal void OpenNote(MainWindow host,MainWindow.Entry entry,string text)
    {
        if(_entry?.Path!=entry.Path) _otherNames=[];
        _host=host;
        _entry=entry;
        _template=host.LibraryTemplate.SelectedIndex;
        _snapshot=text;
        ReaderAudio.SetNote(text);
        Display(host.RenderNote(text,true,true));
    }

    private void RefreshActions()
    {
        UndoEdit.IsEnabled=_entry!=null && _host?.CanRestoreEdit(_entry,_snapshot,false)==true;
        RedoEdit.IsEnabled=_entry!=null && _host?.CanRestoreEdit(_entry,_snapshot,true)==true;
        ReviewHint.Visibility=Notes.NeedsSummaryReview(_snapshot) ? Visibility.Visible : Visibility.Collapsed;
        RefreshDraft.Content=_host?.SummaryRefreshLabel ?? "Refresh summary";
        RememberLimit.Visibility=Visibility.Collapsed;
    }

    private void EndEdit()
    {
        Editing.Visibility=Visibility.Collapsed;
        if(_anchor!=null) _anchor.Margin=_anchorMargin;
        _anchor=null;
        EditError.Visibility=EditHelp.Visibility=Visibility.Collapsed;
        Notice.Visibility=Visibility.Visible;
        _row=null;
        _structureEdit=_heard=null;
        Notice.Text="";
        NewText.Clear();
        Actions.IsEnabled=ReviewHint.IsEnabled=FindBar.IsEnabled=!_busy;
        Article.IsHitTestVisible=true;
        Article.Focusable=true;
    }

    private void EditSpeaker_Click(object sender,RoutedEventArgs e)=>BeginEdit(false);
    private void Correct_Click(object sender,RoutedEventArgs e)=>BeginEdit(true);

    internal void BeginEdit(bool correcting)
    {
        if(_busy) return;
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
            if(selection.IsEmpty) TranscriptSelection.SelectWord(Article,selection.Start);
            var heard=selection.Text.Trim();
            if(!Notes.CorrectionText(heard) || selection.Start.CompareTo(speech.ElementStart)<0)
            { Notice.Text="Select complete words in one transcript line, up to 64 characters."; return; }
            _offset=new TextRange(speech.ContentStart,selection.Start).Text.Length+selection.Text.Length-selection.Text.TrimStart().Length;
            _heard=heard;
            int count=Notes.CountMatches(_snapshot,heard);
            Bulk.Content=$"Replace all in meeting ({count})";
            Bulk.IsEnabled=count>1;
            LearnChoice.IsEnabled=TextRules.Phrase(heard);
            Scope.SelectedIndex=0;
            NewText.Text=heard;
        }
        else MainWindow.ConfigureSpeaker(Rows,row,SpeakerName,EveryTurn,_otherNames);
        _row=row;
        EditLabel.Text=correcting ? $"Correct “{_heard}”" : $"Assign speaker  ·  {row.Source}  ·  {row.Display[1..9]}";
        ApplyEdit.Content=correcting ? "Replace" : "Save";
        Scope.Visibility=NewText.Visibility=correcting ? Visibility.Visible : Visibility.Collapsed;
        SpeakerName.Visibility=EveryTurn.Visibility=correcting ? Visibility.Collapsed : Visibility.Visible;
        ShowEditor(para);
        if(correcting) { NewText.Focus(); NewText.SelectAll(); }
        else SpeakerName.Focus();
    }

    private void Scope_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(EditHelp==null) return;
        EditHelp.Text=Scope.SelectedIndex switch
        {
            1=>"All speakers and sources, ignoring case. Dictionary stays unchanged.",
            2 when _heard!=null && _host?.ExistingRule(_heard) is string saved=>
                $"Dictionary already uses “{saved}”. To change the rule, open Dictionary.",
            2=>"Replace this occurrence and teach Dictionary for future dictations and meetings.",
            _=>""
        };
        EditHelp.Visibility=EditHelp.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        EditError.Visibility=Visibility.Collapsed;
    }

    internal void BeginStructure(bool split)
    {
        if(HasEditor) return;
        EndEdit();
        var pos=Article.Selection.Start;
        if(pos.Paragraph is not { Tag:Notes.ReviewLine row, Inlines.LastInline:Run speech } para)
        { Notice.Text="Click a transcript turn first."; return; }
        try
        {
            if(split && (!Article.Selection.IsEmpty || pos.CompareTo(speech.ContentStart)<0))
                throw new ArgumentException("Place the cursor between two words to split the turn.");
            _structureEdit=split ? Notes.SplitTurn(_snapshot,row,speech.ContentStart.GetOffsetToPosition(pos)) :
                Notes.JoinNext(_snapshot,row);
        }
        catch(Exception ex) { Notice.Text=ex.Message; return; }
        _row=row;
        NewText.Visibility=SpeakerName.Visibility=Scope.Visibility=EveryTurn.Visibility=Visibility.Collapsed;
        EditLabel.Text=split ? "Split this turn here?" : "Join this turn with the next one?";
        EditHelp.Text=split ? "Both turns keep the original start time. You can assign each to a different speaker." :
            "The combined turn keeps the first timestamp. Review any summary citations.";
        EditHelp.Visibility=Visibility.Visible;
        ApplyEdit.Content=split ? "Split" : "Join";
        ShowEditor(para);
        CancelEdit.Focus();
    }

    private void ShowEditor(Paragraph para)
    {
        Actions.IsEnabled=ReviewHint.IsEnabled=FindBar.IsEnabled=false;
        RememberLimit.Visibility=Visibility.Collapsed;
        Article.IsHitTestVisible=false;
        Article.Focusable=false;
        _anchor=para;
        _anchorMargin=para.Margin;
        para.BringIntoView();
        Editing.Visibility=Visibility.Visible;
        UpdateLayout();
        PlaceEditor();
    }

    private void CompactReader()
    {
        bool searching=FindBar.Visibility==Visibility.Visible && ReaderPage.ActualHeight<480;
        PlaybackRow.Visibility=searching ? Visibility.Collapsed : Visibility.Visible;
        BackToTop.Visibility=ReaderPage.ActualWidth<530 ? Visibility.Collapsed : Visibility.Visible;
    }
    private void Editor_Resized(object sender,SizeChangedEventArgs e)
    {
        CompactReader();
        bool compact=ReaderPage.ActualWidth<500;
        System.Windows.Controls.Grid.SetRow(EditButtons,compact ? 1 : 0);
        System.Windows.Controls.Grid.SetColumn(EditButtons,compact ? 0 : 1);
        EditButtons.Margin=new Thickness(0,compact ? 6 : 0,0,0);
        PlaceEditor();
    }
    // Anchor the editor to the chosen words, flipping above near the bottom.
    private void PlaceEditor()
    {
        if(_row==null || ReaderPage.ActualHeight<=0 || Editing.ActualHeight<=0) return;
        double limit=Math.Max(0,ReaderPage.ActualHeight-Editing.ActualHeight-12);
        if(_anchor?.Inlines.LastInline is not Run run) return;
        var rect=run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
        var y=rect.IsEmpty ? limit/2 : Article.TranslatePoint(rect.BottomLeft,ReaderPage).Y+6;
        var margin=_anchorMargin;
        if(y>limit)
        {
            var start=Article.Selection.Start.GetCharacterRect(LogicalDirection.Forward);
            y=start.IsEmpty ? limit/2 : Article.TranslatePoint(start.TopLeft,ReaderPage).Y-Editing.ActualHeight-6;
        }
        else margin.Bottom+=Editing.ActualHeight+6;
        if(_anchor.Margin!=margin) _anchor.Margin=margin;
        Editing.RenderTransform=new System.Windows.Media.TranslateTransform(0,Math.Round(Math.Clamp(y,0,limit)));
    }

    private async void Apply_Click(object sender,RoutedEventArgs e)
    {
        if(_row==null || _entry==null || _host==null || _busy) return;
        int merged=0;
        await ChangeAsync(()=>
        {
            string updated,status;
            TranscriptHistory.Spelling? rule=null;
            if(_structureEdit!=null)
            {
                updated=_structureEdit;
                status="Transcript updated.";
            }
            else if(_heard!=null)
            {
                var value=NewText.Text.Trim();
                bool all=Scope.SelectedIndex==1;
                updated=all ? Notes.ReplaceAll(_snapshot,_row,_offset,_heard,value) :
                    Notes.CorrectTurn(_snapshot,_row,_offset,_heard,value);
                if(Scope.SelectedIndex==2)
                {
                    if(!TextRules.Phrase(_heard) || !TextRules.Phrase(value))
                        throw new ArgumentException("Dictionary cannot learn this punctuation. Choose Replace once.");
                    rule=new(_heard,value);
                }
                status=all ? "Replaced all matches in this meeting." : "Replaced once.";
            }
            else
            {
                string name=SpeakerName.Text.Trim();
                bool all=EveryTurn.IsChecked==true && _row.Label is not ("" or "unknown" or "overlap");
                updated=Notes.Relabel(_snapshot,_row,name,all);
                merged=MainWindow.MergedCount(Rows,_row,name,all);
                status=merged>0 ? "Speakers merged." : all ? "Speaker renamed." : "Speaker updated for this turn.";
            }
            return _host.CommitTranscript(_entry,_snapshot,updated,status,rule);
        });
        if(merged>0 && _row==null)
        {
            RememberLimit.Tag=merged;
            RememberLimit.Content=$"Remember limit of {merged}…";
            RememberLimit.Visibility=Visibility.Visible;
        }
    }

    private void RememberLimit_Click(object sender,RoutedEventArgs e)=>
        _host?.OfferSpeakerLimit(RememberLimit,message=>Notice.Text=message);

    private async void Refresh_Click(object sender,RoutedEventArgs e)
    {
        if(_host==null || _entry==null) return;
        if(_refreshing) { _host.CancelReaderRefresh(this); return; }
        if(HasEditor) return;
        _refreshing=true;
        RefreshDraft.Content="Cancel";
        ReviewMessage.Text="Updating notes locally…";
        ReaderAudio.Stop();
        try
        {
            await ChangeAsync(async ()=>
            {
                var task=_host.RefreshFromReader(_entry,_snapshot,_template);
                ReviewHint.IsEnabled=true;
                var message=await task;
                ReviewHint.IsEnabled=false;
                var text=await _host.ReadLibraryMeeting(_entry);
                return (text,message);
            });
        }
        finally
        {
            _refreshing=false;
            ReviewMessage.Text="Transcript edited. Review the summary before sharing.";
            RefreshDraft.Content=_host.SummaryRefreshLabel;
        }
    }

    private async void History_Click(object sender,RoutedEventArgs e)
    {
        if(HasEditor || _entry==null || _host==null) return;
        await ChangeAsync(()=>_host.RestoreEdit(_entry,_snapshot,sender==RedoEdit));
    }

    private async Task ChangeAsync(Func<Task<(string Text,string Status)>> change)
    {
        if(_busy || _host==null || _entry==null) return;
        var scroll=Article.VerticalOffset;
        var filter=FindBar.Visibility==Visibility.Visible ? FindSpeaker.SelectedItem as string : null;
        var search=Query.Text;
        var index=_match;
        var turn=Array.FindIndex(_turns,t=>t.Parent==Article.Selection.Start.Paragraph);
        _busy=true;
        Editing.IsEnabled=Actions.IsEnabled=ReviewHint.IsEnabled=FindBar.IsEnabled=false;
        try
        {
            var result=await change();
            _snapshot=result.Text;
            _host.RefreshPreview(_entry,_snapshot);
            ReaderAudio.SetNote(_snapshot);
            Display(_host.RenderNote(_snapshot,true,true));
            Notice.Text=result.Status;
            if(filter!=null)
            {
                FindBar.Visibility=Visibility.Visible;
                CompactReader();
                if(FindSpeaker.Items.Contains(filter)) FindSpeaker.SelectedItem=filter;
                Query.Text=search;
                SearchTurns();
                if(_hits.Count>0) SelectHit(Math.Min(index,_hits.Count-1));
            }
            if(filter==null || _hits.Count==0)
            {
                if(turn>=0 && _turns.Length>0) Article.CaretPosition=_turns[Math.Min(turn,_turns.Length-1)].ContentStart;
                Article.UpdateLayout();
                Article.ScrollToVerticalOffset(scroll);
            }
            Article.Focus();
        }
        catch(Exception ex)
        {
            Notice.Text=ex.Message;
            if(_row!=null)
            {
                EditError.Text=ex.Message;
                EditError.Visibility=Visibility.Visible;
                Notice.Visibility=Visibility.Collapsed;
            }
        }
        finally
        {
            _busy=false;
            Editing.IsEnabled=true;
            Actions.IsEnabled=ReviewHint.IsEnabled=FindBar.IsEnabled=_row==null;
        }
    }

    private void Cancel_Click(object sender,RoutedEventArgs e) { EndEdit(); Article.Focus(); }
    private void Done_Click(object sender,RoutedEventArgs e)=>Close();

    private void Reader_KeyDown(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(HandleShortcut(e.Key,Keyboard.Modifiers)) e.Handled=true;
    }

    internal bool HandleShortcut(Key key,ModifierKeys modifiers)
    {
        if(_busy) return false;
        if(_row!=null)
        {
            if(Scope.IsDropDownOpen || SpeakerName.IsDropDownOpen) return false;
            if(key==Key.Escape) Cancel_Click(this,new());
            else if(key==Key.Enter && (NewText.IsKeyboardFocusWithin || SpeakerName.IsKeyboardFocusWithin)) Apply_Click(this,new());
            else return false;
            return true;
        }
        if(key==Key.F && modifiers==ModifierKeys.Control)
        {
            ShowFind_Click(this,new());
            return true;
        }
        if(modifiers==ModifierKeys.Control && key==Key.H) BeginEdit(true);
        else if(key==Key.F2 && modifiers==ModifierKeys.None) BeginEdit(false);
        else if(!Query.IsKeyboardFocusWithin && modifiers==ModifierKeys.Control && key is Key.Z or Key.Y)
        {
            var button=key==Key.Z ? UndoEdit : RedoEdit;
            if(button.IsEnabled) History_Click(button,new());
        }
        else if(FindBar.Visibility==Visibility.Visible)
        {
            if(key==Key.Escape) { CloseFind(); Article.Focus(); }
            else if(key==Key.F3 || key==Key.Enter && Query.IsKeyboardFocused)
                SelectHit(_match+(modifiers.HasFlag(ModifierKeys.Shift)?-1:1));
            else return false;
        }
        else if(key==Key.Escape) Close();
        else return false;
        return true;
    }
}
