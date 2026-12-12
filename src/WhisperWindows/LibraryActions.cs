using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using Microsoft.VisualBasic.FileIO;

namespace WhisperWindows;

public partial class MainWindow
{
    private bool _deleting;

    internal void ShowNote(string text,bool meeting)
    {
        var doc=new FlowDocument {PagePadding=new Thickness(0),FontFamily=Preview.FontFamily,TextAlignment=TextAlignment.Left,FontSize=14,LineHeight=22};
        if(!meeting) doc.Blocks.Add(new Paragraph(new Run(text)));
        else
        {
            var body=Notes.ForDisplay(text).Replace("\r\n","\n");
            bool transcript=false;
            foreach(var raw in body.Split('\n',StringSplitOptions.RemoveEmptyEntries))
            {
                var line=raw.Trim();
                if(line.Length==0) continue;
                var paragraph=new Paragraph { Margin=new Thickness(0,0,0,8) };
                if(!transcript && line.StartsWith('#'))
                {
                    paragraph.FontWeight=FontWeights.SemiBold;
                    paragraph.FontSize=line.StartsWith("# ") ? 20 : 17;
                    paragraph.Margin=new Thickness(0,10,0,6);
                    paragraph.Inlines.Add(new Run(line.TrimStart('#',' ')));
                    transcript=line=="## Transcript";
                }
                else if(transcript && line.StartsWith('[') && line.IndexOf(": ",StringComparison.Ordinal) is int i && i>10)
                {
                    paragraph.Inlines.Add(new Run(line[..i]){FontSize=12,FontWeight=FontWeights.SemiBold});
                    paragraph.Inlines.Add(new LineBreak());
                    paragraph.Inlines.Add(new Run(line[(i+2)..]));
                }
                else
                {
                    if(!transcript && line.StartsWith("- ")) line="•  "+line[2..];
                    if(!transcript && line.StartsWith('_') && line.EndsWith('_')) { line=line.Trim('_'); paragraph.FontSize=12; }
                    paragraph.Inlines.Add(new Run(line));
                }
                doc.Blocks.Add(paragraph);
            }
        }
        Preview.Document=doc;
        Preview.ScrollToHome();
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
        if(System.Windows.MessageBox.Show(this,prompt,chosen.Length==1?"Delete this note?":$"Delete {chosen.Length} notes?",
            MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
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
        if(failed>0 && !_closing) System.Windows.MessageBox.Show(this,$"{failed} selected items could not be removed. Refresh the Library and check file permissions.","Whisper Windows");
    }
}
