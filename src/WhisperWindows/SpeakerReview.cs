using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WhisperWindows;

public partial class MainWindow
{
    private string? _reviewSnapshot;
    private bool _savingLabel;
    private Task? _labelTask;

    private void CloseReview()
    {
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
        AllTurns.IsChecked=false;
        AllTurns.IsEnabled=row.Label is not ("" or "unknown" or "overlap");
        AllTurns.Content=AllTurns.IsEnabled ? $"All {row.Label} turns on {row.Source}" : "This turn only";
    }

    private async void ApplyLabel_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _work!=null || _savingLabel || _reviewSnapshot is not string snapshot ||
            Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        if (!CanRemove(Folder, entry)) { LibraryStatus.Text="Cannot edit this file in its current folder."; return; }
        int index=ReviewTurns.SelectedIndex;
        var temp=entry.Path+"."+Guid.NewGuid()+".tmp";
        var token=_shutdown.Token;
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _labelTask=done.Task;
        _savingLabel=true;
        UpdateControls();
        try
        {
            var updated=Notes.Relabel(snapshot,row,SpeakerName.Text.Trim(),AllTurns.IsChecked==true);
            try
            {
                await File.WriteAllTextAsync(temp,updated,token);
                if (snapshot!=await File.ReadAllTextAsync(entry.Path,token))
                    throw new IOException("Note changed. Reopen it before editing.");
                token.ThrowIfCancellationRequested();
                File.Move(temp,entry.Path,true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (!_closing && !_deleting && Files.SelectedItems.Count==1 && ReferenceEquals(entry,Files.SelectedItem))
            {
                if (_reviewSnapshot==snapshot) ShowTurns(updated,index);
                else ShowNote(updated,true);
                LibraryStatus.Text="Saved speaker labels. Transcript wording and highlights are unchanged.";
            }
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex) { if (!_closing) LibraryStatus.Text=ex.Message; }
        finally
        {
            _savingLabel=false;
            done.TrySetResult();
            if (_labelTask==done.Task) _labelTask=null;
            UpdateControls();
        }
    }
}
