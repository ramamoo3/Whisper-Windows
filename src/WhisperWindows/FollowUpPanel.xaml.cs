using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs=System.Windows.Input.KeyEventArgs;
using UserControl=System.Windows.Controls.UserControl;

namespace WhisperWindows;

public partial class FollowUpPanel : UserControl
{
    private sealed class Row(FollowUpList.Item item)
    {
        public string Text=>item.Text;
        public bool Done {get; set;}=item.Done;
    }
    private const string Privacy="Read-aloud and copied recaps skip your checklist. The note file includes it.";
    private readonly FollowUpList list;
    private readonly ObservableCollection<Row> rows;
    private readonly TaskCompletionSource<bool> answer;
    private readonly Func<string,Task> save;
    private readonly Func<string,Task<bool>> copy;
    private int page=12;

    internal FollowUpPanel(string note,TaskCompletionSource<bool> answer,Func<string,Task> save,Func<string,Task<bool>> copy)
    {
        list=new(note);
        rows=new(list.Tasks.Select(x=>new Row(x)));
        this.answer=answer;
        this.save=save;
        this.copy=copy;
        InitializeComponent();
        NoteName.Text=note[..note.IndexOf('\n')].TrimEnd('\r').TrimStart('#',' ');
        NoteName.ToolTip=NoteName.Text;
        Tasks.ItemsSource=rows;
        Refresh();
    }

    private FollowUpList.Item[] Snapshot()=>rows.Select(x=>new FollowUpList.Item(x.Text,x.Done)).ToArray();

    private void Refresh()
    {
        var available=list.Available(rows.Select(x=>x.Text)).Take(page+1).ToList();
        Suggested.Visibility=available.Count==0 ? Visibility.Collapsed : Visibility.Visible;
        Suggestions.ItemsSource=available.Take(page);
        More.Visibility=available.Count>page ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility=rows.Count==0 && available.Count==0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateState();
    }

    private void UpdateState()
    {
        Count.Text=rows.Count==0?"":$"{rows.Count(x=>x.Done)} of {rows.Count} done";
        Hint.Visibility=Input.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        Add.IsEnabled=!string.IsNullOrWhiteSpace(Input.Text);
        Save.IsEnabled=Add.IsEnabled || !Snapshot().SequenceEqual(list.Tasks);
        Message(Privacy);
    }

    private void Message(string message)
    {
        Status.Text=message;
        Status.ToolTip=message;
        Status.SetResourceReference(ForegroundProperty,message==Privacy ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
    }

    private bool AddTask(string text,bool typed)
    {
        text=text.Trim();
        if(!FollowUpList.Valid(text)) { Message($"Use one line of up to {FollowUpList.MaxLength} characters without comment markers."); return false; }
        if(rows.Any(row=>FollowUpList.Same(row.Text,text))) { Message("This task is already on your list."); return false; }
        if(rows.Count>=FollowUpList.Limit) { Message($"Keep at most {FollowUpList.Limit} tasks per note."); return false; }
        rows.Insert(0,new(new(text)));
        if(typed) Input.Clear();
        Refresh();
        if(typed) { Scroll.ScrollToTop(); Input.Focus(); }
        return true;
    }

    private void Input_Changed(object sender,TextChangedEventArgs e)=>UpdateState();
    private void Input_KeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter) return;
        e.Handled=true;
        if(Add.IsEnabled) AddTask(Input.Text,true);
    }
    private void Add_Click(object sender,RoutedEventArgs e)=>AddTask(Input.Text,true);
    private void Accept_Click(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is string text) AddTask(text,false);
    }
    private void More_Click(object sender,RoutedEventArgs e) { page+=12; Refresh(); }
    private void Remove_Click(object sender,RoutedEventArgs e)
    {
        if(((FrameworkElement)sender).DataContext is Row row) { rows.Remove(row); Refresh(); }
    }
    private void Toggle_Click(object sender,RoutedEventArgs e)
    {
        if(sender is System.Windows.Controls.CheckBox {DataContext:Row row} box)
        {
            row.Done=box.IsChecked==true;
            UpdateState();
        }
    }
    private void Cancel_Click(object sender,RoutedEventArgs e)=>answer.TrySetResult(false);
    private async void Save_Click(object sender,RoutedEventArgs e)
    {
        if(!IsEnabled || !Save.IsEnabled || answer.Task.IsCompleted) return;
        if(Add.IsEnabled && !AddTask(Input.Text,true)) return;
        try
        {
            IsEnabled=false;
            await save(list.Write(Snapshot()));
            answer.TrySetResult(true);
        }
        catch(Exception ex) { Message(ex.Message); IsEnabled=true; }
    }

    // Keep the same Windows clipboard exclusions as the recap editor.
    private void Input_Copying(object sender,DataObjectCopyingEventArgs e)
    {
        if(e.IsDragDrop) e.CancelCommand();
    }
    private async void Input_Executing(object sender,ExecutedRoutedEventArgs e)
    {
        if(e.Command!=ApplicationCommands.Cut && e.Command!=ApplicationCommands.Copy) return;
        e.Handled=true;
        string value=Input.SelectedText;
        int start=Input.SelectionStart;
        if(value.Length==0 || answer.Task.IsCompleted) return;
        try
        {
            if(!await copy(value)) Message("Couldn't copy. Try again.");
            else if(e.Command==ApplicationCommands.Cut && !answer.Task.IsCompleted && Input.SelectionStart==start && Input.SelectedText==value)
                Input.SelectedText="";
        }
        catch(Exception) { Message("Couldn't copy. Try again."); }
    }
}

public partial class MainWindow
{
    private async void FollowUps_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || _answer!=null || Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            Preview.Document.Tag is not string snapshot) return;
        if(!CanUpdate) { LibraryStatus.Text="Finish recording or processing before editing tasks."; return; }
        var parent=(Grid)Confirmation.Parent;
        var answer=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        FollowUpPanel? panel=null;
        try
        {
            async Task Save(string updated)
            {
                if(_closing || Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry current ||
                    current.Path!=entry.Path || Preview.Document.Tag as string!=snapshot)
                    throw new IOException("This note changed. Reopen it before saving tasks.");
                if(ReaderBusy(entry.Path)) throw new IOException("Finish the open edit in reading mode first.");
                await SaveNoteEdit(entry,snapshot,updated);
                if(_closing) return;
                if(_readerPath==entry.Path && _reader?.HasEditor!=true) _reader?.Close();
                if(Files.SelectedItem is Entry selected && selected.Path==entry.Path) ShowNote(updated,true);
                LibraryStatus.Text="Tasks saved in this note.";
                if(LibraryFilter.SelectedIndex==3) Search();
            }
            panel=new(snapshot,answer,Save,text=>TryCopyAsync(text,_shutdown.Token));
            _answer=answer;
            Shell.IsEnabled=false;
            parent.Children.Add(panel);
            // The input cannot take focus until the new panel has been laid out.
            panel.UpdateLayout();
            panel.Input.Focus();
            await answer.Task;
        }
        catch(Exception ex) { if(!_closing) LibraryStatus.Text=ex.Message; }
        finally
        {
            if(panel!=null) parent.Children.Remove(panel);
            if(_answer==answer) _answer=null;
            Shell.IsEnabled=true;
            if(!_closing) LibraryMore.Focus();
        }
    }
}
