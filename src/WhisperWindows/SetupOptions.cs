using System.IO;
using System.Windows;
using Microsoft.Win32;
using Whisper.net;

namespace WhisperWindows;

internal static class SpeechLanguage
{
    internal static string Label(string code)
    {
        if(code=="auto") return "Detect automatically";
        if(code=="jw") return "Javanese";
        if(code=="yue") return "Cantonese";
        if(code=="haw") return "Hawaiian";
        try
        {
            var name=System.Globalization.CultureInfo.GetCultureInfo(code).EnglishName;
            return string.IsNullOrWhiteSpace(name) || name.StartsWith("Unknown",StringComparison.Ordinal) ? code : name;
        }
        catch(System.Globalization.CultureNotFoundException) { return code; }
    }

    internal static bool EnglishOnly(string? file)=>file?.Contains(".en.",StringComparison.OrdinalIgnoreCase)==true ||
        file?.Contains(".en-",StringComparison.OrdinalIgnoreCase)==true;

    internal static string Resolve(string? file,string? requested)=>EnglishOnly(file) ? "en" :
        string.IsNullOrWhiteSpace(requested) ? "auto" : requested.Trim().ToLowerInvariant();

    internal static WhisperProcessorBuilder Builder(WhisperFactory model,string language)=>
        language=="auto" ? model.CreateBuilder().WithLanguageDetection() : model.CreateBuilder().WithLanguage(language);
}

public partial class MainWindow
{
    private SpeechChoice Primary=>SpeechChoice.Find(_settings.Speech);
    private bool PrimaryParakeet=>Primary.Bundle==MeetingBundle.Parakeet;
    private bool PrimaryNano=>Primary.Bundle==MeetingBundle.Cohere;
    private MeetingBundle? MeetingModel=>MeetingChoice.Find(_settings.MeetingSpeech).Bundle;
    private bool PrimaryTiny=>Primary.Bundle==MeetingBundle.Tiny;
    // Nano and TinyASR need an exact language, so each has its own saved choice.
    private string TinyLanguage=>TinySpeech.Supports(_settings.TinyLanguage) ? _settings.TinyLanguage! :
        TinySpeech.Supports(_settings.CohereLanguage) ? _settings.CohereLanguage : "en";
    private string ExactLanguage(SpeechChoice speech)=>speech.Bundle==MeetingBundle.Tiny ? TinyLanguage : _settings.CohereLanguage;
    private string RecognitionLanguage=>PrimaryNano || PrimaryTiny ? ExactLanguage(Primary) : SpeechLanguage.Resolve(_settings.Speech,_settings.Language);
    private bool _settingLanguage;
    private static readonly Lazy<SpeechLocale[]> WhisperOptions=new(()=>
        WhisperFactory.GetSupportedLanguages().Select(code=>new SpeechLocale(code,SpeechLanguage.Label(code)))
            .OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
            .Prepend(new SpeechLocale("auto",SpeechLanguage.Label("auto"))).ToArray());
    private void UpdateLanguage()
    {
        _settingLanguage=true;
        try
        {
            var options=PrimaryNano ? CohereOptions : PrimaryTiny ? TinyOptions : WhisperOptions.Value;
            if(!PrimaryNano && !PrimaryTiny && !options.Any(x=>x.Code==PickerLanguage)) _settings.Language="auto";
            LanguagePicker.ItemsSource=options;
            LanguagePicker.SelectedValue=PickerLanguage;
        }
        finally { _settingLanguage=false; }
    }

    private void Language_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(_settingLanguage || _layoutOnly || LanguagePicker.SelectedValue is not string code ||
            !MeetingUsesLanguage && SpeechLanguage.EnglishOnly(_settings.Speech)) return;
        if(PrimaryNano) SetCohereLanguage(code);
        else if(PrimaryTiny) SetTinyLanguage(code);
        else _settings.Language=code;
        _sampleCost=null;
        _speechCosts.Clear();
        PlanLanguage.SelectedIndex=(int)PcPlan.Group(code);
        ShowHardwareGuide();
        if(!SaveSettings()) SettingsMessage.Text="Language changed for this session only.";
    }

    private sealed record SpeechLocale(string Code,string Name);
    private static readonly SpeechLocale[] CohereOptions=[
        new("en","English"),new("ar","Arabic"),new("zh","Chinese (Mandarin)"),new("nl","Dutch"),
        new("fr","French"),new("de","German"),new("el","Greek"),new("it","Italian"),new("ja","Japanese"),
        new("ko","Korean"),new("pl","Polish"),new("pt","Portuguese"),new("es","Spanish"),new("vi","Vietnamese")];
    private static readonly SpeechLocale[] TinyOptions=[
        new("en","English"),new("fr","French"),new("de","German"),new("it","Italian"),
        new("pt","Portuguese"),new("ru","Russian"),new("es","Spanish"),new("uk","Ukrainian")];
    internal static bool NanoSpeaks(string? code)=>CohereOptions.Any(x=>x.Code==code);

    private void CohereLanguage_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(_settingMeeting || CohereLanguage.SelectedItem is not SpeechLocale language) return;
        SetCohereLanguage(language.Code);
        if(!_layoutOnly && !SaveSettings()) SettingsMessage.Text="Language changed for this session only.";
    }
    private void SetCohereLanguage(string code)
    {
        if(_settings.CohereLanguage==code) return;
        _settings.CohereLanguage=code;
        RefreshMeetingAsr();
        if(PrimaryNano) ReloadLanguage();
    }
    private void SetTinyLanguage(string code)
    {
        if(TinyLanguage==code) return;
        _settings.TinyLanguage=code;
        ReloadLanguage();
    }
    // The language is fixed when these models load. Load again with the new one.
    private void ReloadLanguage()
    {
        if(_model==null) return;
        _=ReleaseSpeech();
        DeviceStatus.Text=StandbyMessage;
        ApplyIdlePreference();
    }
    private bool _settingMeeting;
    private bool MeetingUsesLanguage=>MeetingModel is {} model && (model==MeetingBundle.Qwen || model==MeetingBundle.CohereLarge);
    private string PickerLanguage=>PrimaryNano || PrimaryTiny ? ExactLanguage(Primary) :
        MeetingUsesLanguage ? SpeechLanguage.Resolve(null,_settings.Language) :
        PrimaryParakeet ? "auto" : RecognitionLanguage;

    private void RefreshMeetingAsr()
    {
        _settingMeeting=true;
        try
        {
            var choice=MeetingChoice.Find(_settings.MeetingSpeech);
            if(!MeetingAsr.Items.Contains(choice)) MeetingAsr.ItemsSource=MeetingChoice.Offered(choice);
            MeetingAsr.SelectedItem=choice;
            if(!CohereOptions.Any(x=>x.Code==_settings.CohereLanguage)) _settings.CohereLanguage="en";
            CohereLanguage.SelectedValue=_settings.CohereLanguage;
            CohereRow.Visibility=choice.Bundle==MeetingBundle.Cohere ? Visibility.Visible : Visibility.Collapsed;
            AsrHint.Text=AsrAdvice(choice);
            if(_activeSpeech!=null) UpdateLanguage();
        }
        finally { _settingMeeting=false; }
    }

    private void MeetingAsr_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(_settingMeeting || MeetingAsr.SelectedItem is not MeetingChoice choice) return;
        _settings.MeetingSpeech=choice.Bundle?.Name;
        RefreshMeetingAsr();
        UpdateControls();
        if(!_layoutOnly && !SaveSettings()) SettingsMessage.Text="Meeting model changed for this session only.";
    }

    private void TourAsr_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(TourAsr.SelectedItem is MeetingChoice choice) TourAsrHint.Text=AsrAdvice(choice);
        ShowTourLanguage();
    }

    private bool TourUsesNano=>TourModel.SelectedItem is SpeechChoice {Bundle:{} speech} && speech==MeetingBundle.Cohere ||
        TourAsr.SelectedItem is MeetingChoice {Bundle:{} meeting} && meeting==MeetingBundle.Cohere;
    private bool TourUsesTiny=>(TourModel.SelectedItem as SpeechChoice)?.Bundle==MeetingBundle.Tiny;
    // Ask only when the language chosen above doesn't already answer it.
    private void ShowTourLanguage()
    {
        TourCohereRow.Visibility=_step==LanguageStep && TourUsesNano &&
            TourCohereLanguage.SelectedValue as string!=TourCode ? Visibility.Visible : Visibility.Collapsed;
        TourTinyRow.Visibility=_step==LanguageStep && TourUsesTiny &&
            TourTinyLanguage.SelectedValue as string!=TourCode ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static string SummaryFolder(string models) => Path.Combine(models,"LocalSummaries");
    private string PrivateRoot => SummaryFolder(Models);
    private string SummaryRoot(string? tag,string? id)
    {
        if(id==null) return PrivateRoot;
        if(!LocalSummary.IsLlama(tag)) return PrivateRoot;
        var legacy=SummaryFolder(_data);
        return !Directory.Exists(Path.Combine(PrivateRoot,id)) && LocalSummary.Owned(legacy,id,tag) ? legacy : PrivateRoot;
    }
    private string ActiveRoot => SummaryRoot(_settings.Summary,_settings.ManagedId);
    private string DownloadHint => "Includes llama.cpp. Saved in "+(Tour.Visibility==Visibility.Visible ?
        SummaryFolder(TourModelsPath.Text) : PrivateRoot);
    private CancellationTokenSource? _setupCancel;
    private Task? _setupTask;
    private Notes.Choice? _installed;
    private Notes.Choice? Available(string tag)=>_installed?.Name==tag ? _installed : null;

    private bool SelectSummary(string? tag,string? id,bool excerpts)
    {
        var previous=(_settings.Summary,_settings.ManagedId,_settings.Excerpts);
        (_settings.Summary,_settings.ManagedId,_settings.Excerpts)=(tag,id,excerpts);
        if(!SaveSettings())
        {
            (_settings.Summary,_settings.ManagedId,_settings.Excerpts)=previous;
            return false;
        }
        PrivatePath.Text="Private summary downloads · "+ActiveRoot;
        if(previous.ManagedId!=null && previous.ManagedId!=id && LocalSummary.IsLlama(previous.Summary))
            _cleanupTask=CleanPrevious(_cleanupTask,SummaryRoot(previous.Summary,previous.ManagedId),previous.ManagedId,previous.Summary!);
        _installed=Notes.Known(tag);
        Suggestions.ItemsSource=SummaryOptions();
        SelectActiveOption();
        return true;
    }

    private Task _cleanupTask=Task.CompletedTask;
    private async Task CleanPrevious(Task earlier,string root,string id,string tag)
    {
        await earlier;
        if(!await LocalSummary.RemoveAsync(root,id,tag) && !_closing)
            Advice.Text="Previous private files changed or are in use. They were kept.";
    }

    private void DownloadSummary_Click(object sender,RoutedEventArgs e)
    {
        if(_setupCancel!=null) { _setupCancel.Cancel(); return; }
        if(Suggestions.SelectedItem is SummaryOption option && DifferentSummary)
            _setupTask=Configure(null,null,option.Choice,option.Excerpts,false);
    }

    private string? _nextFolder;
    private bool _moveScheduled;
    private void CancelMove_Click(object sender,RoutedEventArgs e)
    {
        _nextFolder=null;
        PendingMove.Visibility=Visibility.Collapsed;
    }

    private void ApplyQueuedMove()
    {
        _moveScheduled=false;
        if(_nextFolder is not string folder || _closing || _deleting || _work!=null ||
            Tour.Visibility==Visibility.Visible ||
            _state is not (State.Ready or State.SetupError) || _setupCancel!=null) return;
        _nextFolder=null;
        PendingMove.Visibility=Visibility.Collapsed;
        if(!folder.Equals(Models,StringComparison.OrdinalIgnoreCase))
            _setupTask=Configure(folder,null,null,false,false);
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
        else
        {
            _nextFolder=folder;
            MoveNotice.Text="Models will move when the current task finishes · "+folder;
            PendingMove.Visibility=Visibility.Visible;
            ApplyQueuedMove();
        }
    }

    internal static async Task Relocate(string source,string target,IEnumerable<ModelFile> models,Func<bool> commit,CancellationToken token,
        string? summaryRoot=null,string? id=null,string? tag=null,MeetingBundle? bundle=null)
    {
        LocalSummary.CheckPath(source);
        LocalSummary.CheckPath(target);
        Directory.CreateDirectory(target);
        using(var probe=new FileStream(Path.Combine(target,Guid.NewGuid().ToString("N")),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {}
        var created=new List<string>();
        var originals=new List<string>();
        var copied=false;
        var destination=SummaryFolder(target);
        static bool SameFolder(string a,string b)=>string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),StringComparison.OrdinalIgnoreCase);
        // A legacy summary can move under the current model folder without
        // moving any speech files. Never try to install a bundle over itself.
        bool moveSpeech=!SameFolder(source,target);
        MeetingBundle[] bundles=!moveSpeech ? [] : bundle==null ? MeetingBundle.Downloads : [bundle];
        var installed=new List<(MeetingBundle Bundle,string Original,string Copy)>();
        try
        {
            foreach(var model in moveSpeech ? models : Array.Empty<ModelFile>())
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
            foreach(var candidate in bundles)
            {
                var original=Path.Combine(source,candidate.Name);
                if(!Directory.Exists(original)) continue;
                await candidate.Verify(original,token);
                installed.Add((candidate,original,await candidate.Install(target,null,token,original)));
            }
            if(summaryRoot!=null && id!=null && LocalSummary.IsLlama(tag) &&
                !SameFolder(summaryRoot,destination))
            {
                await Task.Run(()=>LocalSummary.CopyLlama(summaryRoot,destination,id,tag!,token),token);
                copied=true;
            }
            token.ThrowIfCancellationRequested();
            if(!commit()) throw new IOException("Could not save the new model folder.");
        }
        catch
        {
            foreach(var item in installed) await item.Bundle.Prune(item.Copy);
            if(copied) await LocalSummary.RemoveAsync(destination,id!,tag!);
            foreach(var path in created)
                try { File.Delete(path); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
        foreach(var item in installed) await item.Bundle.Prune(item.Original);
        var removed=!copied || await LocalSummary.RemoveAsync(summaryRoot!,id!,tag!);
        bool originalsRemoved=true;
        foreach(var path in originals)
        {
            try { File.Delete(path); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { originalsRemoved=false; }
        }
        if(!removed || !originalsRemoved) throw new IOException("Models moved. Some previous files were changed or locked and were kept.");
    }

    internal static Task MoveConfiguredModels(UserSettings settings,string source,string target,
        IEnumerable<ModelFile> models,string summaryRoot,Func<bool> save,CancellationToken token)
    {
        var old=settings.ModelFolder;
        var id=settings.ManagedId;
        bool absent=false;
        if(LocalSummary.IsLlama(settings.Summary) && Guid.TryParseExact(id,"N",out _))
        {
            // A saved model name is not proof that its weights still exist.
            // Only skip a missing directory. Keep rejecting changed files,
            // access errors and unsafe paths through normal verification.
            var path=Path.Combine(summaryRoot,id!);
            LocalSummary.CheckPath(path);
            try { File.GetAttributes(path); }
            catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException) { absent=true; }
        }
        return Relocate(source,target,models,()=>
        {
            settings.ModelFolder=target;
            if(absent) settings.ManagedId=null;
            bool saved=false;
            try { return saved=save(); }
            finally
            {
                if(!saved)
                {
                    settings.ModelFolder=old;
                    settings.ManagedId=id;
                }
            }
        },token,summaryRoot,absent ? null : id,settings.Summary);
    }

    private async Task Configure(string? folder,SpeechChoice? speech,Notes.Choice? choice,bool excerpts,bool tour)
    {
        if(_setupCancel!=null || _closing) return;
        var before=_state;
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _setupCancel=pending;
        var token=pending.Token;
        string? staged=null;
        bool reloadAfterMove=false;
        var label=tour ? TourNotice : folder==null ? InstallHint : MoveStatus;
        var progress=new Progress<string>(s=>{if(_setupCancel==pending) label.Text=s;});
        TourNext.IsEnabled=TourBack.IsEnabled=TourStartup.IsEnabled=false;
        SkipTour.Content="Cancel";
        SkipTour.Visibility=Visibility.Visible;
        GetSummary.Content="Cancel";
        SetStatus(State.Preparing,"Setting up","Your existing models stay available until setup succeeds.");
        bool complete=false;
        try
        {
            await _cleanupTask;
            if(tour && TourFolder.Text!=Folder) LocalSummary.CheckPath(TourFolder.Text,allowCloud:true);
            if(tour && TourNotes.SelectedIndex<0) throw new IOException("Choose a recording preset in step 1, under Advanced choices.");
            if(folder!=null && !folder.Equals(Models,StringComparison.OrdinalIgnoreCase))
            {
                await _releasing;
                if(_model!=null)
                {
                    var loaded=_model;
                    _model=null;
                    reloadAfterMove=true;
                    await Task.Run(loaded.Dispose);
                }
                label.Text="Moving and verifying models and llama.cpp…";
                var previousId=_settings.ManagedId;
                try
                {
                    await MoveConfiguredModels(_settings,Models,folder,[..ModelFile.Whispers,ModelFile.FastVoices,
                        ModelFile.Voices,ModelFile.Segmentation,MeetingBundle.Vad],ActiveRoot,SaveSettings,token);
                }
                finally
                {
                    // The move can commit and then leave a locked original.
                    if(_settings.ModelFolder==folder)
                    {
                        ModelsPath.Text=folder;
                        PrivatePath.Text="Private summary downloads · "+ActiveRoot;
                        if(previousId!=null && _settings.ManagedId==null)
                        {
                            _installed=null;
                            Suggestions.ItemsSource=SummaryOptions();
                            SelectActiveOption();
                        }
                    }
                }
                label.Text=previousId!=null && _settings.ManagedId==null
                    ? "Models moved. The selected summary model was missing. Choose a model in Meetings & memos."
                    : "Model folder updated.";
            }
            if(tour || folder==null)
            {
                var existing=choice==null ? (tour && excerpts ? _installed : null) : Available(choice.Name);
                if(choice!=null && existing==null)
                {
                    label.Text="Preparing private download…";
                    var backend=SummaryBackend;
                    bool restore=_model!=null;
                    if(restore) await ReleaseSpeech();
                    try { staged=await Task.Run(()=>LocalSummary.InstallLlama(PrivateRoot,choice.Name,progress,token,backend),token); }
                    finally { if(restore) await RestoreSpeech(); }
                }
                token.ThrowIfCancellationRequested();
                var name=existing?.Name ?? choice?.Name;
                if(!SelectSummary(name,staged ?? (name==_settings.Summary ? _settings.ManagedId : null),excerpts))
                    throw new IOException("Could not save summary preferences.");
                staged=null;
                await _cleanupTask;
            }
            if(tour)
            {
                if(TourFolder.Text!=Folder)
                {
                    _search?.Cancel();
                    FolderLabel.Text=_settings.Folder=TourFolder.Text;
                    CloseReview();
                    ClearPreview();
                    Files.ItemsSource=null;
                }
                Persist.IsChecked=LibraryPersist.IsChecked=_settings.Persist=TourPersist.IsChecked==true;
                UpdateStorageHint();
                NoteStyle.SelectedIndex=TourNotes.SelectedIndex;
                VoiceMode.SelectedIndex=TourVoice.SelectedIndex;
                _settings.MeetingSpeech=(TourAsr.SelectedItem as MeetingChoice)?.Bundle?.Name;
                SaveTourLanguage(speech);
                RefreshMeetingAsr();
                if(TourCleanupLevel>=0) ((System.Windows.Controls.RadioButton)Cleanup.Children[TourCleanupLevel]).IsChecked=true;
                StartupCheckbox.IsChecked=TourStartup.IsChecked;
                if(_settings.StartAtLogin!=TourStartup.IsChecked) throw new IOException("Could not update launch at sign-in.");
                if(!SaveSettings()) throw new IOException("Could not save preferences.");
            }
            complete=true;
        }
        catch(Exception ex)
        {
            if(staged!=null) await LocalSummary.RemoveAsync(PrivateRoot,staged,choice!.Name);
            label.Text=ex is OperationCanceledException ? "Setup cancelled or timed out. Retry or choose another model." : ex.Message;
        }
        finally
        {
            _setupCancel=null;
            TourNext.IsEnabled=TourBack.IsEnabled=TourStartup.IsEnabled=true;
            SkipTour.Content=_reviewingPlan?"Cancel":"Skip tour";
            SkipTour.Visibility=_step==ReadyStep && !_reviewingPlan?Visibility.Collapsed:Visibility.Visible;
            if(!_closing)
            {
                var nextState = SpeechReady ? before : State.SetupError;
                SetStatus(nextState,nextState==State.Ready?"Ready to dictate":"Speech setup","Hold your shortcut to dictate.");
                if(complete && tour) CloseTour(speech);
                else if(reloadAfterMove && (_modelTask == null || _modelTask.IsCompleted)) _modelTask=LoadModelAsync();
                if(complete || folder!=null) ShowSuggestion();
                else GetSummary.Content="Retry";
            }
        }
    }
}
