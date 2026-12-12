using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace WhisperWindows;

public partial class MainWindow
{
    private string PrivateRoot => Path.Combine(_data,"LocalOllama");
    private string DownloadHint => (LocalSummary.Executable(PrivateRoot)==null
        ? "Includes a separate 1.77 GB Ollama download. " : "")+"Private downloads go to "+PrivateRoot;
    private CancellationTokenSource? _setupCancel;
    private Task? _setupTask;
    private Notes.Choice? Available(string tag) => Summarizer.Items.OfType<Notes.Choice>()
        .FirstOrDefault(x=>x.Matches(tag));

    private bool SelectSummary(string? tag,string? id,bool excerpts)
    {
        var previous=(_settings.Summary,_settings.ManagedId,_settings.Excerpts);
        (_settings.Summary,_settings.ManagedId,_settings.Excerpts)=(tag,id,excerpts);
        if(!SaveSettings())
        {
            (_settings.Summary,_settings.ManagedId,_settings.Excerpts)=previous;
            _refreshing=true;
            Summarizer.SelectedItem=Available(previous.Summary??"") ?? Summarizer.Items[0];
            _refreshing=false;
            return false;
        }
        UseQuotes.IsChecked=excerpts;
        _refreshing=true;
        try
        {
            if(previous.ManagedId!=null && previous.ManagedId!=id && previous.Summary!=null)
            {
                if(Available(previous.Summary) is {} old) Summarizer.Items.Remove(old);
                if(!LocalSummary.Remove(PrivateRoot,previous.ManagedId,previous.Summary))
                    Advice.Text="Previous private files changed or are in use. They were kept.";
            }
            if(id!=null && Available(tag!)==null) Summarizer.Items.Add(Notes.Known(tag)!);
            Summarizer.SelectedItem=Available(tag??"") ?? Summarizer.Items[0];
        }
        finally { _refreshing=false; }
        return true;
    }

    private void DownloadSummary_Click(object sender,RoutedEventArgs e)
    {
        if(_setupCancel!=null) { _setupCancel.Cancel(); return; }
        if(Suggestions.SelectedItem is Notes.Choice model && !_refreshing)
            _setupTask=Configure(null,null,model,false,false);
    }

    private void BrowseModels_Click(object sender,RoutedEventArgs e)
    {
        bool tour=Tour.Visibility==Visibility.Visible;
        var picker=new OpenFolderDialog{Title="Choose a parent folder for Whisper Windows Models",InitialDirectory=tour?TourModelsPath.Text:Models};
        if(picker.ShowDialog(this)!=true) return;
        string folder=picker.FolderName;
        if(!folder.Equals(Path.Combine(_data,"Models"),StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(folder).Equals("Whisper Windows Models",StringComparison.OrdinalIgnoreCase))
            folder=Path.Combine(folder,"Whisper Windows Models");
        if(tour) TourModelsPath.Text=folder;
        else if(_state is State.Ready or State.SetupError && _setupCancel==null)
            _setupTask=Configure(folder,null,null,false,false);
    }

    internal static async Task Relocate(string source,string target,IEnumerable<ModelFile> models,Func<bool> commit,CancellationToken token)
    {
        LocalSummary.CheckPath(source);
        LocalSummary.CheckPath(target);
        Directory.CreateDirectory(target);
        using(var probe=new FileStream(Path.Combine(target,Guid.NewGuid().ToString("N")),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {}
        var created=new List<string>();
        var originals=new List<string>();
        try
        {
            foreach(var model in models)
            {
                token.ThrowIfCancellationRequested();
                var from=Path.Combine(source,model.Name);
                var to=Path.Combine(target,model.Name);
                LocalSummary.CheckPath(from);
                LocalSummary.CheckPath(to);
                if(File.Exists(to)) throw new IOException("Choose an empty model folder. A model with this name already exists.");
                if(!await model.Valid(from,token)) continue;
                await using(var input=File.OpenRead(from))
                await using(var output=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                {
                    created.Add(to);
                    await input.CopyToAsync(output,token);
                }
                if(!await model.Valid(to,token)) throw new IOException("Could not verify the copied model.");
                originals.Add(from);
            }
            token.ThrowIfCancellationRequested();
            if(!commit()) throw new IOException("Could not save the new model folder.");
        }
        catch
        {
            foreach(var path in created) File.Delete(path);
            throw;
        }
        foreach(var path in originals) File.Delete(path);
    }

    private async Task Configure(string? folder,ModelFile? speech,Notes.Choice? choice,bool excerpts,bool tour)
    {
        if(_setupCancel!=null || _closing) return;
        var before=_state;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _setupCancel=pending;
        var token=pending.Token;
        string? staged=null;
        bool reloadAfterMove=false;
        var label=tour ? TourNotice : choice!=null ? InstallHint : MoveStatus;
        var progress=new Progress<string>(s=>{if(_setupCancel==pending) label.Text=s;});
        TourNext.IsEnabled=TourBack.IsEnabled=TourStartup.IsEnabled=false;
        SkipTour.Content="Cancel";
        SkipTour.Visibility=Visibility.Visible;
        GetSummary.Content="Cancel";
        SetStatus(State.Preparing,"Setting up","Your existing models stay available until setup succeeds.");
        bool complete=false;
        try
        {
            if(tour && TourNotes.SelectedIndex<0) throw new IOException("Choose a Notes option on the recording step.");
            if(folder!=null && !folder.Equals(Models,StringComparison.OrdinalIgnoreCase))
            {
                if(_model!=null)
                {
                    var loaded=_model;
                    _model=null;
                    reloadAfterMove=true;
                    await Task.Run(loaded.Dispose);
                }
                label.Text="Checking and moving speech models…";
                await Relocate(Models,folder,[..ModelFile.Speech,ModelFile.FastVoices,ModelFile.Voices,ModelFile.Segmentation],()=>
                {
                    var old=_settings.ModelFolder;
                    _settings.ModelFolder=folder;
                    if(SaveSettings())
                    {
                        ModelsPath.Text=folder;
                        reloadAfterMove=_modelTask!=null;
                        return true;
                    }
                    _settings.ModelFolder=old;
                    return false;
                },token);
                label.Text="Model folder updated.";
            }
            if(tour || choice!=null)
            {
                var existing=choice==null ? null : Available(choice.Name);
                if(choice!=null && existing==null)
                {
                    label.Text="Preparing private download…";
                    staged=await Task.Run(()=>LocalSummary.Download(PrivateRoot,choice.Name,progress,token),token);
                }
                token.ThrowIfCancellationRequested();
                var name=existing?.Name ?? choice?.Name;
                if(!SelectSummary(name,staged ?? (name==_settings.Summary ? _settings.ManagedId : null),excerpts))
                    throw new IOException("Could not save summary preferences.");
                staged=null;
                Advice.Text=excerpts ? "Using source excerpts." : name==null ? "Summaries off." : name+" ready.";
            }
            if(tour)
            {
                if(TourFolder.Text!=Folder)
                {
                    _search?.Cancel();
                    FolderLabel.Text=_settings.Folder=TourFolder.Text;
                    CloseReview();
                    Preview.Document.Blocks.Clear();
                    Files.ItemsSource=null;
                }
                Persist.IsChecked=LibraryPersist.IsChecked=_settings.Persist=TourPersist.IsChecked==true;
                UpdateStorageHint();
                NoteStyle.SelectedIndex=TourNotes.SelectedIndex;
                VoiceMode.SelectedIndex=TourVoice.SelectedIndex;
                StartupCheckbox.IsChecked=TourStartup.IsChecked;
                if(_settings.StartAtLogin!=TourStartup.IsChecked) throw new IOException("Could not update launch at sign-in.");
                if(!SaveSettings()) throw new IOException("Could not save preferences.");
            }
            complete=true;
        }
        catch(Exception ex)
        {
            if(staged!=null) LocalSummary.Remove(PrivateRoot,staged,choice!.Name);
            label.Text=ex is OperationCanceledException ? "Setup cancelled or timed out. Retry or choose another model." : ex.Message;
        }
        finally
        {
            _setupCancel=null;
            TourNext.IsEnabled=TourBack.IsEnabled=TourStartup.IsEnabled=true;
            SkipTour.Content="Skip tour";
            SkipTour.Visibility=_step==6?Visibility.Collapsed:Visibility.Visible;
            GetSummary.Content=Suggestions.SelectedItem is Notes.Choice item && Available(item.Name)!=null ? "Use installed" : "Download & use";
            if(!_closing)
            {
                if(complete && choice!=null && _settings.ManagedId!=null)
                    Advice.Text="Private model ready · Ollama runs only while writing notes.";
                SetStatus(before,before==State.Ready?"Ready to dictate":"Speech setup","Hold your shortcut to dictate.");
                if(complete && tour) CloseTour(speech);
                else if(reloadAfterMove) _modelTask=LoadModelAsync();
                if(complete) ShowSuggestion();
            }
        }
    }
}
