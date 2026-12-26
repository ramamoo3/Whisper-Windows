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
        try
        {
            if (!CanRemove(Folder, entry)) { LibraryStatus.Text="Cannot open this note for editing. Check its folder."; return; }
            var snapshot=await File.ReadAllTextAsync(entry.Path,_shutdown.Token);
            if (!_closing && !_deleting && _work==null && Files.SelectedItems.Count==1 && ReferenceEquals(entry,Files.SelectedItem))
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
        _reader?.Close();
        _reviewSnapshot=snapshot;
        ShowNote(snapshot,true);
        ReadNote.Visibility=Visibility.Collapsed;
        Preview.Visibility=Visibility.Collapsed;
        ReviewPanel.Visibility=Visibility.Visible;
        ReviewTurns.ItemsSource=rows;
        ReviewTurns.SelectedIndex=index;
        ReviewTurns.ScrollIntoView(rows[index]);
        UpdateControls();
    }

    private void Turn_Selected(object sender,SelectionChangedEventArgs e)
    {
        if (ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        SpeakerName.ItemsSource=ReviewTurns.Items.Cast<Notes.ReviewLine>()
            .Where(r=>r.Source==row.Source && r.Label.Length>0).Select(r=>r.Label)
            .Append("unknown").Append("overlap").Distinct().ToArray();
        SpeakerName.Text=row.Label;
        AllTurns.IsChecked=row.Label is not ("" or "unknown" or "overlap");
        AllTurns.IsEnabled=row.Label is not ("" or "unknown" or "overlap");
        AllTurns.Content=AllTurns.IsEnabled ? $"All matching turns on {row.Source}" : "This turn only";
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
        if(RememberLimit.Tag is not int count || _reviewSnapshot==null || _savingLabel || _work!=null) return;
        var menu=new ContextMenu { PlacementTarget=RememberLimit, Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach(var (title,index) in Notes.Templates.Select((title,index)=>(title,index)))
        {
            var item=new MenuItem { Header=$"{title} · up to {count}", IsChecked=_settings.SpeakerLimitFor(index)==count };
            item.Click+=(_,_)=>{
                if(_closing || _work!=null || _reviewSnapshot==null) return;
                _settings.SetSpeakerLimit(index,count);
                if(NoteStyle.SelectedIndex==index) VoiceLimit.SelectedIndex=count;
                bool saved=SaveSettings();
                RememberLimit.Visibility=Visibility.Collapsed;
                LibraryStatus.Text=saved ? $"{title} · Up to {count} speakers. Choose Auto on Record to reset." :
                    "Speaker limit changed for this session. Settings could not be saved.";
            };
            menu.Items.Add(item);
        }
        RememberLimit.ContextMenu=menu;
        menu.IsOpen=true;
    }

    private async void ApplyLabel_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _work!=null || _savingLabel || _reviewSnapshot is not string snapshot ||
            Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        if (!CanRemove(Folder, entry)) { LibraryStatus.Text="Cannot edit this file in its current folder."; return; }
        int index=ReviewTurns.SelectedIndex;
        try
        {
            string name=SpeakerName.Text.Trim();
            bool all=AllTurns.IsChecked==true;
            int count=MergedCount(ReviewTurns.Items.Cast<Notes.ReviewLine>(),row,name,all);
            var updated=Notes.Relabel(snapshot,row,name,all);
            await SaveNoteEdit(entry,snapshot,updated);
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
                LibraryStatus.Text=count>0 ? "Speakers merged. Check the summary and tasks." : "Speaker saved. Edited summaries stay unchanged.";
            }
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex) { if (!_closing) LibraryStatus.Text=ex.Message; }
    }
}
