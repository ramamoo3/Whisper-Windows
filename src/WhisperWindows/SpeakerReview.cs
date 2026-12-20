using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WhisperWindows;

public partial class MainWindow
{
    private string? _reviewSnapshot;
    private bool _savingLabel;

    private void CloseReview()
    {
        _reviewSnapshot=null;
        ReviewPanel.Visibility=Visibility.Collapsed;
        ReviewTurns.ItemsSource=null;
        SpeakerName.ItemsSource=null;
        Preview.Visibility=Visibility.Visible;
    }

    private void DoneReview_Click(object sender,RoutedEventArgs e)
    {
        CloseReview();
        UpdateControls();
    }

    private async void Review_Click(object sender,RoutedEventArgs e)
    {
        if (Files.SelectedItem is not Entry {Meeting:true} entry) return;
        try
        {
            var snapshot=await File.ReadAllTextAsync(entry.Path,_shutdown.Token);
            if (ReferenceEquals(entry,Files.SelectedItem)) ShowTurns(snapshot,0);
        }
        catch (Exception ex) { LibraryStatus.Text=ex.Message; }
    }

    private void ShowTurns(string snapshot,int index)
    {
        var rows=Notes.Review(snapshot);
        if (rows.Count==0) { LibraryStatus.Text="No timestamped speech to edit."; return; }
        _reviewSnapshot=snapshot;
        ShowNote(snapshot,true);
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
        AllTurns.Content=AllTurns.IsEnabled ? $"Rename all matching turns on {row.Source}" : "This turn only";
    }

    private async void ApplyLabel_Click(object sender,RoutedEventArgs e)
    {
        if (_savingLabel || _reviewSnapshot is not string snapshot ||
            Files.SelectedItem is not Entry {Meeting:true} entry ||
            ReviewTurns.SelectedItem is not Notes.ReviewLine row) return;
        int index=ReviewTurns.SelectedIndex;
        try
        {
            var updated=Notes.Relabel(snapshot,row,SpeakerName.Text.Trim(),AllTurns.IsChecked==true);
            await SaveNoteEdit(entry,snapshot,updated);
            if (ReferenceEquals(entry,Files.SelectedItem))
            {
                if (_reviewSnapshot==snapshot) ShowTurns(updated,index);
                else ShowNote(updated,true);
                LibraryStatus.Text="Speaker saved. Edited summaries stay unchanged.";
            }
        }
        catch (Exception ex) { LibraryStatus.Text=ex.Message; }
    }
}
