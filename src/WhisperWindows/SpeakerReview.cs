using System.IO;
using System.Windows;
using System.Windows.Controls;
using ContextMenu=System.Windows.Controls.ContextMenu;
using MenuItem=System.Windows.Controls.MenuItem;

namespace WhisperWindows;

public partial class MainWindow
{
    private string? _reviewSnapshot;
    private bool _savingLabel;
    // True until the editor shows the text it just saved. A second edit made from
    // the older text would be refused as if the note had changed elsewhere.
    private bool _showingEdit;

    private void CloseReview()
    {
        RememberLimit.Visibility=Visibility.Collapsed;
        _reviewSnapshot=null;
        ReviewPanel.Visibility=Visibility.Collapsed;
        ReviewTurns.ItemsSource=null;
        SpeakerName.ItemsSource=null;
        Preview.Visibility=Visibility.Visible;
        if(Preview.Document.Tag is string) ReadNote.Visibility=Visibility.Visible;
    }

    private void DoneReview_Click(object sender,RoutedEventArgs e)
    {
        CloseReview();
        UpdateControls();
    }

    private async void Review_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _savingLabel || _work!=null || Files.SelectedItems.Count!=1 ||
            Files.SelectedItem is not Entry {Meeting:true} entry) return;
        if(ReaderBusy(entry.Path)) return;
        try
        {
            if (!CanRemove(Folder, entry)) { LibraryStatus.Text="Cannot open this note for editing. Check its folder."; return; }
            var snapshot=await File.ReadAllTextAsync(entry.Path,_shutdown.Token);
            if (CanUpdate && Files.SelectedItems.Count==1 && ReferenceEquals(entry,Files.SelectedItem) && !ReaderBusy(entry.Path))
                ShowTurns(snapshot,0);
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex) { if (!_closing) LibraryStatus.Text=ex.Message; }
    }

    private void ShowTurns(string snapshot,int index)
    {
        RememberLimit.Visibility=Visibility.Collapsed;
        var rows=Notes.Review(snapshot);
        if (rows.Count==0) { LibraryStatus.Text="No timestamped speech to edit."; return; }
        if(Files.SelectedItem is Entry item && _readerPath==item.Path) _reader?.Close();
        _reviewSnapshot=snapshot;
        ShowNote(snapshot,true);
        ReadNote.Visibility=Visibility.Collapsed;
        Preview.Visibility=Visibility.Collapsed;
        ReviewPanel.Visibility=Visibility.Visible;
        ReviewTurns.ItemsSource=rows;
        index=Math.Clamp(index,0,rows.Count-1);
        ReviewTurns.SelectedIndex=index;
        ReviewTurns.ScrollIntoView(rows[index]);
        UpdateControls();
    }

    private void Turn_Selected(object sender,SelectionChangedEventArgs e)
    {
        if (ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        ConfigureSpeaker(ReviewTurns.Items.Cast<Notes.ReviewLine>(),row,SpeakerName,AllTurns);
        ChangeScope(sender,e);
    }

    internal static void ConfigureSpeaker(IEnumerable<Notes.ReviewLine> rows,Notes.ReviewLine row,
        System.Windows.Controls.ComboBox names,System.Windows.Controls.CheckBox all,IEnumerable<string>? suggested=null)
    {
        var source=rows.Where(r=>r.Source==row.Source).ToArray();
        names.ItemsSource=source.Select(r=>r.Label).Where(s=>s.Length>0)
            .Concat(suggested ?? []).Append("unknown").Append("overlap").Distinct().ToArray();
        names.Text=row.Label;
        all.IsChecked=false;
        all.IsEnabled=row.Label is not ("" or "unknown" or "overlap");
        int count=source.Count(r=>r.Label==row.Label);
        all.Content=all.IsEnabled
            ? count==1 ? $"Rename speaker on {row.Source} (1 turn)" : $"All {count} matching turns on {row.Source}"
            : "This turn only";
    }

    private void ChangeScope(object sender,RoutedEventArgs e) =>
        ApplyLabel.Content=AllTurns.IsChecked==true ? "Save all" : "Save this turn";

    private async void History_Click(object sender,RoutedEventArgs e)
    {
        if(_savingLabel || _showingEdit || _reviewSnapshot is not string snapshot ||
           Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry) return;
        int index=ReviewTurns.SelectedIndex;
        _showingEdit=true;
        try
        {
            var result=await RestoreEdit(entry,snapshot,sender==RedoSpeaker);
            if(_closing || !ReferenceEquals(entry,Files.SelectedItem)) return;
            if(_reviewSnapshot==snapshot) ShowTurns(result.Text,index);
            else ShowNote(result.Text,true);
            LibraryStatus.Text=result.Status;
        }
        catch(Exception ex) { if(!_closing) LibraryStatus.Text=ex.Message; }
        finally { _showingEdit=false; UpdateControls(); }
    }

    // A correction is not consent to change future meetings. Only offer the
    // count after a real merge, and let the user choose the affected preset.
    internal static int MergedCount(IEnumerable<Notes.ReviewLine> rows,Notes.ReviewLine selected,string name,bool all)
    {
        if(!all || selected.Label==name || name is "" or "unknown" or "overlap" ||
            selected.Label is "" or "unknown" or "overlap") return 0;
        var voices=rows.Where(r=>r.Label is not ("" or "unknown" or "overlap"))
            .Select(r=>(r.Source,r.Label)).ToHashSet();
        return voices.Contains((selected.Source,name)) && voices.Contains((selected.Source,selected.Label))
            ? Meeting.ValidLimit(voices.Count-1) : 0;
    }

    private void RememberLimit_Click(object sender,RoutedEventArgs e)
    {
        if(_reviewSnapshot!=null) OfferSpeakerLimit(RememberLimit,message=>LibraryStatus.Text=message);
    }

    internal void OfferSpeakerLimit(System.Windows.Controls.Button button,Action<string> report)
    {
        if(button.Tag is not int count || !CanUpdate) return;
        var menu=new ContextMenu { PlacementTarget=button, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach(var (title,index) in Notes.Templates.Select((title,index)=>(title,index)))
        {
            var item=new MenuItem { Header=$"{title} · up to {count}", IsChecked=_settings.SpeakerLimitFor(index)==count };
            item.Click+=(_,_)=>{
                if(!CanUpdate || button.Visibility!=Visibility.Visible || button.Tag is not int current || current!=count) return;
                _settings.SetSpeakerLimit(index,count);
                if(NoteStyle.SelectedIndex==index) VoiceLimit.SelectedIndex=count;
                bool saved=SaveSettings();
                button.Visibility=Visibility.Collapsed;
                report(saved ? $"{title} · Up to {count} speakers. Set Speakers to Auto on Record to reset." :
                    "Speaker limit changed for this session. Settings could not be saved.");
            };
            menu.Items.Add(item);
        }
        button.ContextMenu=menu;
        menu.IsOpen=true;
    }

    private async void ApplyLabel_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _work!=null || _savingLabel || _showingEdit || _reviewSnapshot is not string snapshot ||
            Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        if (!CanRemove(Folder, entry)) { LibraryStatus.Text="Cannot edit this file in its current folder."; return; }
        int index=ReviewTurns.SelectedIndex;
        _showingEdit=true;
        try
        {
            string name=SpeakerName.Text.Trim();
            bool all=AllTurns.IsChecked==true;
            int count=MergedCount(ReviewTurns.Items.Cast<Notes.ReviewLine>(),row,name,all);
            var updated=Notes.Relabel(snapshot,row,name,all);
            var result=await CommitTranscript(entry,snapshot,updated,count>0 ? "Speakers merged. Check the summary and tasks." : "Speaker saved.");
            updated=result.Text;
            if (!_closing && !_deleting && Files.SelectedItems.Count==1 && ReferenceEquals(entry,Files.SelectedItem))
            {
                if (_reviewSnapshot==snapshot)
                {
                    ShowTurns(updated,index);
                    if(count>0)
                    {
                        RememberLimit.Tag=count;
                        RememberLimit.Content=$"Remember limit of {count}…";
                        RememberLimit.Visibility=Visibility.Visible;
                    }
                }
                else ShowNote(updated,true);
                LibraryStatus.Text=result.Status;
            }
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex) { if (!_closing) LibraryStatus.Text=ex.Message; }
        finally { _showingEdit=false; UpdateControls(); }
    }
}
