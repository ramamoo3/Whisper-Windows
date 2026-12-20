using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using Microsoft.VisualBasic.FileIO;

namespace WhisperWindows;

public partial class MainWindow
{
    private bool _deleting;

    private ReadingWindow? _reader;

    private void ClearPreview()
    {
        ReadNote.Visibility=Visibility.Collapsed;
        Preview.Document.Tag=null;
        Preview.Document.Blocks.Clear();
    }

    private void ReadNote_Click(object sender,RoutedEventArgs e)
    {
        if(Preview.Document.Tag is not string markdown || Files.SelectedItem is not Entry {Meeting:true} entry || _closing || _savingLabel) return;
        var reader=PrepareReader(entry,markdown);
        if(!reader.IsVisible) reader.Show();
        if(reader.WindowState==WindowState.Minimized) reader.WindowState=WindowState.Normal;
        reader.Activate();
    }

    internal ReadingWindow PrepareReader(Entry entry,string markdown)
    {
        if(_reader==null)
        {
            _reader=new ReadingWindow { Icon=Icon };
            if(!_layoutOnly) _reader.Owner=this;
            _reader.Closed+=(_,_)=>_reader=null;
        }
        _reader.OpenNote(this,entry,markdown);
        return _reader;
    }

    internal void ShowNote(string text,bool meeting)
    {
        Preview.Document=RenderNote(text,meeting,false);
        Preview.Document.Tag=meeting ? text : null;
        ReadNote.Visibility=meeting ? Visibility.Visible : Visibility.Collapsed;
        Preview.ScrollToHome();
    }

    internal FlowDocument RenderNote(string text,bool meeting,bool reading)
    {
        var doc=new FlowDocument {PagePadding=new Thickness(0),FontFamily=Preview.FontFamily,TextAlignment=TextAlignment.Left,FontSize=reading?18:14,LineHeight=reading?30:22};
        if(!meeting) doc.Blocks.Add(new Paragraph(new Run(text)));
        else
        {
            var body=Notes.ForDisplay(text).Replace("\r\n","\n");
            var turns=reading ? Notes.Review(text) : null;
            int next=0;
            bool transcript=false;
            foreach(var raw in body.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var line=raw.Trim();
                if(line.Length==0) continue;
                var paragraph=new Paragraph { Margin=new Thickness(0,0,0,8) };
                if(!transcript && line.StartsWith('#'))
                {
                    paragraph.FontWeight=FontWeights.SemiBold;
                    bool title=line.StartsWith("# ");
                    paragraph.FontSize=reading ? (title?32:23) : (title?20:17);
                    paragraph.LineHeight=paragraph.FontSize*1.42;
                    paragraph.Margin=new Thickness(0,title?0:reading?22:10,0,reading?10:6);
                    paragraph.Inlines.Add(new Run(line.TrimStart('#',' ')));
                    transcript=line=="## Transcript";
                }
                else if(transcript && line.StartsWith('[') && line.IndexOf(": ",StringComparison.Ordinal) is int i && i>10)
                {
                    var speaker=new Run(line[..i]){FontSize=reading?14:12,FontWeight=FontWeights.SemiBold};
                    speaker.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"TextFillColorSecondaryBrush");
                    paragraph.Margin=new Thickness(0,0,0,reading?16:8);
                    paragraph.Inlines.Add(speaker);
                    paragraph.Inlines.Add(new LineBreak());
                    var words=new Run(line[(i+2)..]);
                    if(turns!=null && next<turns.Count && turns[next].Display.Trim()==line)
                    {
                        paragraph.Tag=turns[next++];
                        words.Tag=paragraph.Tag;
                    }
                    paragraph.Inlines.Add(words);
                }
                else
                {
                    if(!transcript && line.StartsWith("- "))
                    {
                        line="•  "+line[2..];
                        paragraph.Padding=new Thickness(18,0,0,0);
                        paragraph.TextIndent=-18;
                    }
                    if(!transcript && line.StartsWith('_') && line.EndsWith('_')) { line=line.Trim('_'); paragraph.FontSize=reading?14:12; paragraph.FontStyle=FontStyles.Italic; }
                    if(transcript) paragraph.Inlines.Add(new Run(line));
                    else AddInlineText(paragraph,line);
                }
                doc.Blocks.Add(paragraph);
            }
        }
        return doc;
    }

    // Treat notes as plain data. Style emphasis and code without loading external resources.
    private static void AddInlineText(Paragraph paragraph,string line)
    {
        int index=0;
        foreach(Match m in Regex.Matches(line,@"\*\*([^*\n]+)\*\*|\x60([^\x60\n]+)\x60|\*([^*\n]+)\*"))
        {
            if(m.Index>index) paragraph.Inlines.Add(new Run(line[index..m.Index]));
            if(m.Groups[1].Success) paragraph.Inlines.Add(new Bold(new Run(m.Groups[1].Value)));
            else if(m.Groups[2].Success) paragraph.Inlines.Add(new Run(m.Groups[2].Value){FontFamily=new System.Windows.Media.FontFamily("Consolas")});
            else paragraph.Inlines.Add(new Italic(new Run(m.Groups[3].Value)));
            index=m.Index+m.Length;
        }
        if(index<line.Length) paragraph.Inlines.Add(new Run(line[index..]));
    }

    internal async Task<(string Text,string Status)> EditInReader(Entry entry,string snapshot,Notes.ReviewLine row,
        string value,bool all,string? heard,int offset)
    {
        if(_reader==null) throw new IOException("Reopen the note before editing.");
        var updated=heard==null ? Notes.Relabel(snapshot,row,value,all) : Notes.CorrectTurn(snapshot,row,offset,heard,value);
        await SaveNoteEdit(entry,snapshot,updated);
        if(Files.SelectedItem is Entry visible && visible.Path==entry.Path)
        {
            CloseReview();
            ShowNote(updated,true);
        }
        if(heard==null) return (updated,"Speaker updated.");
        var words=new Dictionary<string,string>(_settings.Spellings,StringComparer.OrdinalIgnoreCase);
        words.Remove(heard);
        words.Add(heard,value);
        if(!TextRules.Valid(words) || !SaveRules(words,"Learned from a meeting."))
            return (updated,"Text saved. Check available space or remove an entry in Dictionary to learn this spelling.");
        return (updated,"Text corrected and added to Dictionary. The summary is unchanged.");
    }

    private async Task SaveNoteEdit(Entry entry,string snapshot,string updated)
    {
        if(!CanUpdate) throw new IOException("Finish recording or saving before editing.");
        if(!entry.Meeting || entry.Session!=null || !CanRemove(Folder,entry))
            throw new IOException("Reopen this meeting from the current notes folder before editing.");
        string temp=entry.Path+"."+Guid.NewGuid().ToString("N")+".tmp";
        _savingLabel=true;
        UpdateControls();
        try
        {
            await File.WriteAllTextAsync(temp,updated,_shutdown.Token);
            if(snapshot!=await File.ReadAllTextAsync(entry.Path,_shutdown.Token))
                throw new IOException("This note changed on disk. Reopen it to see the latest copy.");
            _shutdown.Token.ThrowIfCancellationRequested();
            File.Move(temp,entry.Path,true);
        }
        finally { _savingLabel=false; UpdateControls(); File.Delete(temp); }
    }

    internal static bool CanRemove(string folder,Entry entry)
    {
        if(entry.Session!=null) return !entry.Session.Saved;
        LocalSummary.CheckPath(entry.Path);
        var file=new FileInfo(entry.Path);
        return file.Exists && string.Equals(file.DirectoryName,Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),StringComparison.OrdinalIgnoreCase)
            && !file.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && Regex.IsMatch(file.Name,@"\AWhisper (Meeting|Dictation) \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2} [a-fA-F0-9]{32}\.md\z");
    }

    private async void DeleteNotes_Click(object sender,RoutedEventArgs e)
    {
        if(_deleting || !DeleteNotes.IsEnabled || _saving.Count!=0) return;
        var chosen=Files.SelectedItems.Cast<Entry>().ToArray();
        if(chosen.Length==0) return;
        var folder=Folder;
        var saved=chosen.Count(x=>x.Session==null);
        var prompt=string.Join("\n",chosen.Take(4).Select(x=>x.Kind+" · "+x.DateLabel));
        if(chosen.Length>4) prompt+=$"\n… and {chosen.Length-4} more";
        if(saved>0) prompt+="\n\nSaved notes go to the Windows Recycle Bin where available. Some drives may delete them permanently.";
        if(saved!=chosen.Length) prompt+="\n\nSession-only dictations cannot be recovered.";
        if(!await ConfirmAsync(chosen.Length==1?"Delete this note?":$"Delete {chosen.Length} notes?",prompt,"Delete")) return;
        if(_closing || _work!=null || _savingLabel || _saving.Count!=0 || Folder!=folder) return;
        _deleting=true;
        _search?.Cancel();
        CloseReview();
        Files.IsEnabled=SaveSession.IsEnabled=false;
        UpdateControls();
        int failed=0;
        try
        {
            var removed=new List<Entry>();
            // Windows shell file operations require an STA. Keep the dispatcher responsive.
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread=new Thread(()=>
            {
                try
                {
                    foreach(var entry in chosen)
                    {
                        try
                        {
                            if(!CanRemove(folder,entry)) continue;
                            if(entry.Session==null) FileSystem.DeleteFile(entry.Path,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
                            removed.Add(entry);
                        }
                        catch(OperationCanceledException) { break; }
                        catch(Exception) { /* Report the unremoved count below. */ }
                    }
                }
                finally {done.SetResult();}
            }) {IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            await done.Task;
            failed=chosen.Length-removed.Count;
            var names=removed.Select(x=>Path.GetFileName(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach(var item in _history.Where(x=>names.Contains(x.FileName)).ToArray()) _history.Remove(item);
            Files.UnselectAll();
        }
        catch(Exception ex) { LibraryStatus.Text=ex.Message; }
        finally
        {
            _deleting=false;
            Files.IsEnabled=SaveSession.IsEnabled=true;
            UpdateControls();
            UpdateHistory();
        }
        if(failed>0 && !_closing) LibraryStatus.Text=$"{failed} items could not be removed. Check file permissions.";
    }
}
