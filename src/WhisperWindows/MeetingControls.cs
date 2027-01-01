using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;

namespace WhisperWindows;

public partial class MainWindow
{
    private Meeting? _meeting;
    private Task? _meetingTask;
    private bool _transcribing;
    private CancellationTokenSource? _work;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private MeetingIndicator? _floating;
    private readonly DispatcherTimer _savedTimer=new() { Interval=TimeSpan.FromSeconds(4) };

    private void CloseIndicator(object? sender=null,EventArgs? e=null)
    {
        _savedTimer.Stop();
        _savedTimer.Tick-=CloseIndicator;
        _floating?.Finish();
        _floating=null;
    }

    private void ShowProgress(string stage,string detail)
    {
        if(_closing) return;
        if(_floating==null)
        {
            _floating=new MeetingIndicator(()=>{}) { Icon=Icon, Moved=SaveBarPosition, BarScale=BarScale };
            _floating.Place(_settings.MeetingPosition);
            _floating.Processing(stage,detail);
            _floating.Show();
            DrawFeedback();
        }
        else _floating.Processing(stage,detail);
    }

    private void NotifySaved(string path,string? result)
    {
        if(_closing || result==null || _floating==null) { CloseIndicator(); return; }
        _floating.Saved(path,result);
        OfferSavedNote(path);
        _savedTimer.Tick+=CloseIndicator;
        _savedTimer.Start();
    }

    private bool _writingNotes;
    private void OfferSavedNote(string path)
    {
        if(!string.Equals(Path.GetDirectoryName(path),Path.TrimEndingDirectorySeparator(Folder),StringComparison.OrdinalIgnoreCase)) return;
        _floating?.OfferNote(()=>{
            if(_closing || _answer!=null || Tour.Visibility==Visibility.Visible) return;
            BringToFront();
            LibraryNav.IsChecked=true;
            LibraryFilter.SelectedIndex=0;
            Query.Clear();
            Search(path);
        });
    }
    private string? _voice;
    private MeetingBundle? _meetingModel; // null when the dictation model is shared
    private string _meetingPath="";
    private string _vadPath="";
    private string? _path;
    private DateTime _started;
    private string? _summaryModel;
    private Notes.Template _meetingTemplate;
    private bool _detailed;
    private string? SelectedSummary => _settings.Excerpts ? "" : _installed?.Name;
    internal static (bool Mic,bool PC) CaptureSources(int style) => (Notes.Template)style switch
    {
        Notes.Template.Podcast => (false,true),
        Notes.Template.Lecture or Notes.Template.Interview or Notes.Template.Personal => (true,false),
        _ => (true,true)
    };

    private static string SourceLabel(int style) => CaptureSources(style) switch
    {
        (true,true) => "Microphone + PC audio",
        (false,true) => "PC audio only · Microphone off",
        _ => "Microphone only · PC audio off"
    };

    private void UpdateSources()
    {
        (_settings.MeetingMic,_settings.MeetingPC)=CaptureSources(NoteStyle.SelectedIndex);
        _settings.DetectSpeakers=VoiceMode.SelectedIndex!=3;
        VoiceLimit.IsEnabled=_settings.DetectSpeakers && NoteStyle.SelectedIndex>=0;
        VoiceLimit.SelectedIndex=_settings.SpeakerLimitFor(NoteStyle.SelectedIndex);
        VoiceLimit.ToolTip=_settings.DetectSpeakers
            ? "The most voices to label in recordings and imports. Two hosts? Choose Up to 2. Saved for this preset only."
            : "Speaker labels are off. Turn them on under Settings → Meetings & memos.";
        Sources.Text=SourceLabel(NoteStyle.SelectedIndex);
    }

    private void VoiceLimit_Changed(object sender,SelectionChangedEventArgs e)
    {
        int preset=NoteStyle.SelectedIndex;
        if(_changingSources || preset<0 || VoiceLimit.SelectedIndex<0 ||
           VoiceLimit.SelectedIndex==_settings.SpeakerLimitFor(preset)) return;
        _settings.SetSpeakerLimit(preset,VoiceLimit.SelectedIndex);
        SaveSettings();
    }

    private void Options_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_changingSources || NoteStyle.SelectedIndex<0 || VoiceMode.SelectedIndex<0) return;
        _settings.VoiceMode=VoiceMode.SelectedIndex;
        _settings.Template=NoteStyle.SelectedIndex;
        UpdateSources();
        SaveSettings();
    }
    private async Task<string> WriteNotes(string path,string model,Notes.Template template,CancellationToken token,string? expected=null)
    {
        var stage=model.Length==0 ? "Selecting excerpts" : "Summarizing";
        if(!_layoutOnly) ShowProgress(stage,"Transcript saved");
        if(model.Length==0)
        {
            await Notes.Summarize(path,"",token,template,true,expected:expected);
            return "Excerpts saved";
        }
        OfferSavedNote(path);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
        string detail="Loading local model";
        void Report()
        {
            if(_closing || _work?.Token!=token || token.IsCancellationRequested) return;
            string clock=Clock(watch.Elapsed);
            MeetingStatus.Text=$"{detail} · {clock} · Transcript in Library";
            _floating?.Processing(stage,clock+" · "+detail.Split('·').Last().Trim());
        }
        var progress=new Progress<string>(s=>
        {
            if(!_writingNotes || _work?.Token!=token) return;
            detail=s;
            Report();
        });
        _writingNotes=true;
        UpdateControls();
        timer.Tick+=(_,_)=>Report();
        timer.Start();
        Report();
        try { return await GenerateSummary(path,model,template,token,progress,expected); }
        finally
        {
            timer.Stop();
            _writingNotes=false;
            if(!_closing) UpdateControls();
        }
    }

    private async Task<string> GenerateSummary(string path,string model,Notes.Template template,CancellationToken token,IProgress<string> progress,string? expected)
    {
        bool prose=false;
        async Task Compose()
        {
            // Model startup may take a while after the user selected a note.
            LocalSummary.CheckPath(path,allowCloud:true);
            prose=await Notes.Summarize(path,model,token,template,model.Length==0,progress,expected:expected);
        }
        if(_settings.ManagedId is string id && model.Length>0)
        {
            _captions?.Close();
            await _captionWorker;
            await ReleaseSpeech();
            token.ThrowIfCancellationRequested();
            var device=SummaryBackend;
            bool started=false;
            try
            {
                await Task.Run(()=>LocalSummary.Summarize(SummaryRoot(model,id),id,model,()=>{
                    started=true;
                    return Compose();
                },token,new LocalSummary.ServerOptions(device)),token);
            }
            catch(Exception ex) when(!started && !token.IsCancellationRequested &&
                ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception or System.Net.Http.HttpRequestException)
            {
                // Startup failed before generation. Never retry a failed file commit.
                LocalSummary.CheckPath(path,allowCloud:true);
                await Notes.Summarize(path,"",token,template,true,progress,startupFailed:true,expected:expected);
            }
        }
        else await Compose();
        return prose ? "Summary saved" : "Excerpts saved";
    }

    private void Import_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _savingLabel || Tour.Visibility==Visibility.Visible || _state!=State.Ready || _work!=null) return;
        var dialog=new Microsoft.Win32.OpenFileDialog {Title="Import a recording",Filter="Audio files|*.wav;*.mp3;*.m4a;*.flac",CheckFileExists=true};
        if(dialog.ShowDialog(this)==true && !_closing && !_deleting && !_savingLabel && Tour.Visibility!=Visibility.Visible && _state==State.Ready && _work==null)
            _meetingTask=StartMeeting(dialog.FileName);
    }

    private void SpeechChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        PrimaryHint.Text=(SpeechPicker.SelectedItem as SpeechChoice)?.Hint;
        UpdateControls();
    }

    private bool _changingSources;
    private CancellationTokenSource? _skipSpeakers;
    private void UpdateControls()
    {
        bool idle = !_closing && !_deleting && _work == null && _state is State.Ready or State.SetupError;
        IdleTimeout.IsEnabled=idle;
        DictationKeys.IsEnabled = MeetingKeys.IsEnabled = idle;
        ReplayTour.IsEnabled = idle;
        UpdateModelStorageControls();
        SkipHistory.IsEnabled=LivePreview.IsEnabled=idle;
        SkipHistory.Visibility=LivePreview.Visibility=_state==State.Recording ? Visibility.Collapsed : Visibility.Visible;
        DiscardDictation.Visibility=_state==State.Recording ? Visibility.Visible : Visibility.Collapsed;
        LibraryAudio.IsEnabled=idle || !_closing && _writingNotes;
        if(_reader!=null) _reader.ReaderAudio.IsEnabled=LibraryAudio.IsEnabled;
        ReviewPlan.IsEnabled=idle && NoteStyle.SelectedIndex>=0;
        TestSpeed.IsEnabled=_testing!=null ? !_quickTest : idle && _state==State.Ready;
        QuickTest.IsEnabled=_testing!=null ? _quickTest : idle && _state==State.Ready;
        MeetingAsr.IsEnabled=SpeechPicker.IsEnabled = idle;
        CohereLanguage.IsEnabled=idle;
        bool current = _state != State.SetupError && SpeechPicker.SelectedItem is SpeechChoice choice && choice.Name == _settings.Speech;
        SwitchModel.Content = _speechDownload!=null ? "Cancel" : current ? "In use" : "Download & use";
        SwitchModel.IsEnabled = _speechDownload!=null || idle && !current && SpeechPicker.SelectedItem != null;
        LanguagePicker.IsEnabled=idle && (MeetingUsesLanguage || !PrimaryParakeet && !SpeechLanguage.EnglishOnly(_settings.Speech));
        DevicePicker.IsEnabled = idle && DevicePicker.Items.Count > 0;
        BrowseButton.IsEnabled = !_closing && !_deleting;
        MeetingToggle.IsEnabled = !_closing && (_state == State.Meeting || idle && _state == State.Ready && NoteStyle.SelectedIndex>=0);
        MeetingToggle.Tag = _state == State.Meeting ? "stop" : "record";
        MeetingAction.Text = _state switch
        {
            State.Meeting => _quickMemo ? "Stop memo" : "Stop meeting",
            State.Preparing => "Preparing…",
            State.SetupError => "Speech model required",
            State.Processing => "Processing…",
            State.Recording => "Dictation in progress",
            _ => "Record meeting"
        };
        ImportAudio.IsEnabled=RecordMemo.IsEnabled=idle && _state==State.Ready;
        RecordMemo.Visibility=_state==State.Meeting ? Visibility.Collapsed : Visibility.Visible;
        bool memoActive=_quickMemo && _state is State.Preparing or State.Meeting or State.Processing;
        MeetingHeading.Text=memoActive?"Voice memo":"Meeting";
        MeetingOptions.Visibility=memoActive?Visibility.Collapsed:Visibility.Visible;
        ImportAudio.Visibility=_state==State.Meeting ? Visibility.Collapsed : Visibility.Visible;
        BrowseModels.IsEnabled=!_closing && !_deleting;
        if(idle && _nextFolder!=null && !_moveScheduled)
        {
            _moveScheduled=true;
            Dispatcher.InvokeAsync(ApplyQueuedMove,System.Windows.Threading.DispatcherPriority.Background);
        }
        GetSummary.IsEnabled=_setupCancel!=null || idle && DifferentSummary;
        Suggestions.IsEnabled=idle;
        MeetingOptions.IsEnabled = idle;
        FloatButton.Visibility = _state == State.Meeting ? Visibility.Visible : Visibility.Collapsed;
        DeleteNotes.Content=Files.SelectedItems.Count>1 ? $"Delete ({Files.SelectedItems.Count})" : "Delete";
        Restore.IsEnabled=Teach.IsEnabled=CopyHistory.IsEnabled=idle;
        DeleteNotes.IsEnabled=DeleteNote.IsEnabled=idle && !_savingLabel && Files.SelectedItems.Count>0;
        // Library keeps one-note deletion under More. History and multiple selections need the button.
        DeleteNotes.Visibility=HistoryNav.IsChecked==true || Files.SelectedItems.Count>1 ? Visibility.Visible : Visibility.Collapsed;
        DeleteNote.Visibility=Files.SelectedItems.Count==1 ? Visibility.Visible : Visibility.Collapsed;
        ReviewSpeakers.IsEnabled=ApplyLabel.IsEnabled=idle && !_savingLabel && !_showingEdit;
        UndoSpeaker.IsEnabled=ApplyLabel.IsEnabled && _reviewSnapshot!=null &&
            Files.SelectedItem is Entry undo && CanRestoreEdit(undo,_reviewSnapshot,false);
        RedoSpeaker.IsEnabled=ApplyLabel.IsEnabled && _reviewSnapshot!=null &&
            Files.SelectedItem is Entry redo && CanRestoreEdit(redo,_reviewSnapshot,true);
        ReviewSpeakers.Visibility=Files.SelectedItems.Count==1 && Files.SelectedItem is Entry { Meeting:true } && ReviewPanel.Visibility!=Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        LibraryTemplate.IsEnabled=idle;
        FollowUps.IsEnabled=NameNote.IsEnabled=idle && !_savingLabel;
        CopyRecap.IsEnabled=LibraryAudio.IsEnabled && !_savingLabel;
        LibraryTemplate.Visibility=RetrySummary.Visibility = Files.SelectedItems.Count==1 && Files.SelectedItem is Entry { Meeting: true } ? Visibility.Visible : Visibility.Collapsed;
        RetrySummary.IsEnabled = idle && !_savingLabel && Files.SelectedItem is Entry {Meeting:true} && SelectedSummary!=null;
        RetrySummary.Content=_settings.Excerpts ? "Highlights" : "Summarize";
        RetrySummary.ToolTip = "Select a local model or source excerpts in Settings. Edited drafts and your transcript are kept.";
    }

    private void SaveBarPosition(BarPlacement point)
    {
        if(_captions!=null) _floating?.PlaceCaptions(_captions);
        if(_settings.MeetingPosition==point) return;
        _settings.MeetingPosition=point;
        SaveSettings();
    }

    private void Float_Click(object sender,RoutedEventArgs e)
    {
        if (_floating == null) return;
        _floating.WindowState = WindowState.Normal;
        _floating.Place(_settings.MeetingPosition);
        _floating.Activate();
    }

    private void StopMeeting()
    {
        if (_state == State.Meeting && _meeting != null) _meetingTask = FinishMeeting();
    }

    private int _cutoffMinutes;
    internal static bool AtCutoff(int minutes,TimeSpan elapsed)=>minutes>0 && elapsed>=TimeSpan.FromMinutes(minutes);

    private void TickMeeting(object? sender,EventArgs e)
    {
        if (_meeting == null || _state != State.Meeting) return;
        if(AtCutoff(_cutoffMinutes,_meeting.Elapsed))
        {
            StopMeeting();
            return;
        }
        var title = (_quickMemo ? "Memo · Mic only" : "Recording")+" · "+Clock(_meeting.Elapsed);
        _floating?.SetTime(Clock(_meeting.Elapsed));
        _tray.Text = "Whisper Windows · " + title;
        bool silent=_meeting.SilentMic,noPlayback=!silent && _meeting.SilentPC;
        string? lost=_meeting.LostSource;
        _floating?.Warn(lost!=null ? lost+" lost" : silent ? "Check mic" : noPlayback ? "Check PC audio" : null,
            _cutoffMinutes*60-(int)_meeting.Elapsed.TotalSeconds);
        MeetingStatus.Text = title + (lost!=null ? $" · {(lost=="Mic"?"Microphone":"PC audio")} disconnected. Still recording {(lost=="Mic"?"PC audio":"your microphone")}." :
            silent ? " · No mic signal. Check the mute switch or input device." :
            noPlayback ? " · No PC audio. Check that the call plays through the Windows default device." : _cutoffMinutes>0 ? $" · Auto-stop after {CutoffLabel(_cutoffMinutes)}." : " · Stop to save and transcribe.");
        if (_meeting.MustStop) _meetingTask = FinishMeeting();
    }

    private void Meeting_Click(object sender,RoutedEventArgs e) => ToggleMeeting();

    // A recording and its recovery must use the same speaker model. Auto
    // prefers Fast, which does about half the work of Detailed.
    internal static (ModelFile File,bool Detailed) ChooseVoices(int mode,bool fast,bool detailed,bool capable)=>mode switch
    {
        2=>(ModelFile.Voices,true),
        0 when detailed && !fast=>(ModelFile.Voices,capable),
        _=>(ModelFile.FastVoices,false)
    };
    private (ModelFile File,bool Detailed) InstalledVoices(int mode)=>ChooseVoices(mode,
        File.Exists(Path.Combine(Models,ModelFile.FastVoices.Name)),File.Exists(Path.Combine(Models,ModelFile.Voices.Name)),
        Notes.FreeGB()>=8 && Environment.ProcessorCount>=8);

    private bool _quickMemo;
    private void Memo_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || _deleting || _savingLabel || _answer!=null || _work!=null ||
           Tour.Visibility==Visibility.Visible || _state!=State.Ready) return;
        _meetingTask=StartMeeting(quickMemo:true);
    }

    private void ToggleMeeting()
    {
        if (_closing || _deleting || _savingLabel || _answer!=null || Tour.Visibility==Visibility.Visible) return;
        if (_state == State.Meeting) StopMeeting();
        else if (_state == State.Preparing && _work != null) _work.Cancel();
        else if (_state == State.Ready && NoteStyle.SelectedIndex<0) ShowPage(false);
        else if (_state == State.Ready && _work == null) _meetingTask = StartMeeting();
    }

    private void Cancel_Click(object sender,RoutedEventArgs e)
    {
        if (_skipSpeakers!=null) _skipSpeakers.Cancel();
        else _work?.Cancel();
    }

    private async Task PrepareRecognition(IProgress<string> setupProgress,CancellationToken token,bool primaryOnly=false)
    {
        _vadPath=await MeetingBundle.Vad.Ensure(Models,setupProgress,token);
        // Never load a second copy of the model dictation already uses.
        _meetingModel=primaryOnly || MeetingModel==Primary.Bundle ? null : MeetingModel;
        _meetingPath=_meetingModel==null ? "" : await _meetingModel.Install(Models,setupProgress,token);
    }

    internal record CapturePlan(Notes.Template Template,bool Mic,bool PC,int VoiceMode,string? Summary,int SpeakerLimit=0)
    {
        internal Meeting OpenImport(string path)=>new(path,SpeakerLimit);
        internal Meeting OpenCapture(string folder,int? device,bool memo)=>
            new(folder,device,PC,(int)Template,VoiceMode,memo,SpeakerLimit);

        internal static CapturePlan Choose(bool memo,UserSettings settings,int selected,string? summary) =>
            memo ? new(Notes.Template.Personal,true,false,3,summary==null?null:"") :
                new((Notes.Template)Math.Max(0,selected),settings.MeetingMic,settings.MeetingPC,
                    settings.DetectSpeakers?settings.VoiceMode:3,summary,
                    settings.DetectSpeakers && settings.VoiceMode!=3 ? settings.SpeakerLimitFor(selected) : 0);
    }

    private async Task StartMeeting(string? import=null,bool quickMemo=false)
    {
        CloseIndicator();
        _quickMemo=quickMemo;
        var plan=CapturePlan.Choose(quickMemo,_settings,NoteStyle.SelectedIndex,SelectedSummary);
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Preparing,quickMemo?"Preparing memo":import==null?"Preparing meeting":"Opening recording",import==null?"Recording starts when the timer appears.":"The source file stays on your PC.");
        CancelWork.Visibility = Visibility.Visible;
        MeetingStatus.Text = "Checking audio settings…";
        (var voiceFile,_detailed)=InstalledVoices(VoiceMode.SelectedIndex);
        if (plan.VoiceMode!=3 && (!File.Exists(Path.Combine(Models,voiceFile.Name)) || !File.Exists(Path.Combine(Models,ModelFile.Segmentation.Name)))) ShowPage(false);
        try
        {
            var setupProgress = new Progress<string>(s => { if (_work == pending) MeetingStatus.Text = s; });
            await PrepareRecognition(setupProgress,pending.Token,quickMemo);
            if(import==null) await EnsureSpeech(pending.Token);
            _voice = plan.VoiceMode!=3
                ? await voiceFile.Ensure(Models, setupProgress, pending.Token) : null;
            pending.Token.ThrowIfCancellationRequested();
            if (_voice!=null) await ModelFile.Segmentation.Ensure(Models, setupProgress, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            var folder = Folder;
            _started=DateTime.Now;
            _path = Path.Combine(folder,$"Whisper Meeting {Stamp(_started)} {Guid.NewGuid():N}.md");
            _summaryModel = plan.Summary;
            _meetingTemplate=plan.Template;
            int? device = import==null && plan.Mic ? GetCurrentMicrophone() : null;
            _meeting = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                using (new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) { }
                pending.Token.ThrowIfCancellationRequested();
                return import!=null ? plan.OpenImport(import) : plan.OpenCapture(Path.Combine(_data,"Temp"),device,quickMemo);
            },pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if(import!=null)
            {
                await FinishMeeting(true);
                return;
            }
            _cutoffMinutes=_settings.AutoCutoffMinutes;
            SetStatus(State.Meeting,quickMemo?"Recording memo":"Recording meeting",device == null ? "PC audio only · Microphone off" : plan.PC ? "Microphone and PC audio · Dictation paused" : "Microphone only · Dictation paused");
            _floating = new MeetingIndicator(StopMeeting,()=>_meeting?.Elapsed??TimeSpan.Zero,quickMemo)
                { Icon=Icon, Moved=SaveBarPosition, BarScale=BarScale, ToggleCaptions=ToggleLive,
                    AnnotationsChanged=items=>{ _=_meeting?.SaveAnnotations(items); } };
            _floating.SizeChanged+=(_,_)=>{ if(_captions!=null) _floating?.PlaceCaptions(_captions); };
            _floating.Place(_settings.MeetingPosition);
            _floating.Show();
            DrawFeedback();
            _timer.Tick += TickMeeting;
            _timer.Start();
            MeetingStatus.Text = quickMemo?"Microphone only · Stop to save in Library.":"Recording · Stop to save and transcribe.";
        }
        catch (Exception ex)
        {
            _timer.Stop();
            _timer.Tick-=TickMeeting;
            var interrupted=_meeting;
            _meeting = null;
            bool keep=interrupted!=null && import==null && ex is not OperationCanceledException;
            if(keep)
            {
                // Windows can fail to show the indicator after capture has
                // already started. Don't throw away those first packets.
                try
                {
                    await interrupted!.Stop();
                    keep=interrupted.PreserveIfSignal(default);
                }
                catch(Exception) { interrupted!.PreserveAudio(); }
            }
            interrupted?.Dispose();
            try { _floating?.Finish(); }
            catch(InvalidOperationException) { /* The indicator may have failed to open. */ }
            _floating = null;
            _quickMemo=false;
            MeetingStatus.Text = ex is OperationCanceledException ? "Setup cancelled." : ex.Message +
                (keep ? " Recording interrupted. Check Temp for recovery audio." :
                 import==null ? " Check your audio devices, or turn off speaker labels in Settings → Meetings & memos." : " Check the file and its Windows audio codec.");
            if(SpeechReady) SetStatus(State.Ready,"Ready to dictate",MeetingStatus.Text);
            else SetStatus(State.SetupError,"Retry speech setup",MeetingStatus.Text);
            if (!_closing && ex is not OperationCanceledException) ShowPage(false);
        }
        finally
        {
            _work = null;
            CancelWork.Visibility = Visibility.Collapsed;
            UpdateControls();
            CheckRecoveryWhenReady();
        }
    }

    private async Task RecoverMeetingAsync(Meeting.RecoverySession session)
    {
        CloseIndicator();
        _quickMemo=session.Memo && session.Template==(int)Notes.Template.Personal && session.VoiceMode==3 &&
            session.Tracks is [{ Label:"Mic" }];
        var folder = Folder;
        _started = session.StartedUtc.ToLocalTime();
        _path = Path.Combine(folder, $"Whisper Meeting {Stamp(_started)} {Guid.NewGuid():N}.md");
        _summaryModel = _quickMemo && SelectedSummary!=null ? "" : SelectedSummary;
        _meetingTemplate = (Notes.Template)Math.Clamp(session.Template, 0, Notes.Templates.Length - 1);
        (var voiceFile,_detailed)=InstalledVoices(session.VoiceMode);
        var candidateVoice = Path.Combine(Models, voiceFile.Name);
        var candidateSeg = Path.Combine(Models, ModelFile.Segmentation.Name);
        _voice = session.VoiceMode != 3 && File.Exists(candidateVoice) && File.Exists(candidateSeg) ? candidateVoice : null;
        try
        {
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            _work=pending;
            SetStatus(State.Preparing,"Recovering meeting","Checking speech models…");
            await PrepareRecognition(new Progress<string>(s=>{ if(_work==pending) MeetingStatus.Text=s; }),pending.Token,_quickMemo);
            _meeting = new Meeting(session);
            await FinishMeeting(imported: false, recovered: true);
        }
        catch (Exception ex)
        {
            try { _meeting?.PreserveAudio(); _meeting?.Dispose(); } catch (Exception) { }
            _meeting = null;
            EndWork("Could not recover meeting audio: " + ex.Message);
        }
    }

    private async Task FinishMeeting(bool imported=false, bool recovered=false)
    {
        _captions?.Close();
        var session = _meeting!;
        string personal=recovered ? session.RecoveredNotes : imported ? "" : _floating?.PersonalNotes()??"";
        _meeting = null;
        _timer.Stop();
        _timer.Tick -= TickMeeting;
        ShowProgress(imported ? "Reading audio" : "Finishing recording","Preparing transcript");
        var path = _path!;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Processing,"Saving meeting","Keep Whisper Windows running until transcription finishes.");
        MeetingStatus.Text = imported ? "Reading local file…" : "Finishing recording…";
        var saved = false;
        string? result=null;
        var message = "";
        _transcribing = true;
        try
        {
            try
            {
                try { if (!imported && !recovered) await session.Stop(); }
                finally { await _captionWorker; }
                ShowProgress("Transcribing", imported ? "Imported audio" : recovered ? "Recovered audio" : "Recording stopped");
                if (session.Error != null) message = "Audio interrupted: " + session.Error + " ";
                (FileStream Stream, string Path) CreateTranscriptFile(string targetPath)
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        return (new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), targetPath);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        var fallbackDir = Path.Combine(_data, "Notes");
                        Directory.CreateDirectory(fallbackDir);
                        var fallbackPath = Path.Combine(fallbackDir, Path.GetFileName(targetPath));
                        message += "Saved to default Notes folder because the chosen folder was unavailable. ";
                        return (new FileStream(fallbackPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), fallbackPath);
                    }
                }
                var created = CreateTranscriptFile(path);
                path = created.Path;
                await using (var header=new StreamWriter(created.Stream))
                    await header.WriteAsync($"# {(_quickMemo?"Memo":"Meeting")} · {_started:g}\n{message}"+personal+Notes.Divider+"\n");
                using var skip=new CancellationTokenSource();
                if (_voice!=null)
                {
                    _skipSpeakers=skip;
                    CancelWork.Content="Skip speaker detection";
                    CancelWork.Visibility=Visibility.Visible;
                }
                if (imported && _voice==null)
                {
                    CancelWork.Content="Cancel import";
                    CancelWork.Visibility=Visibility.Visible;
                }
                var progress = new Progress<string>(s =>
                {
                    if (_work!=pending || saved) return;
                    var parts=s.Split('·');
                    _floating?.Processing(parts[0].Trim(),parts.Length>1 ? parts[^1].Trim() : "Processing audio");
                    if (_skipSpeakers!=null && s.StartsWith("Transcribing"))
                    {
                        _skipSpeakers=null;
                        CancelWork.Content="Cancel import";
                        CancelWork.Visibility=imported ? Visibility.Visible : Visibility.Collapsed;
                    }
                    MeetingStatus.Text=s;
                });
                try
                {
                    var rules=new TextRules(_settings.Spellings);
                    var prompt=TextRules.BuildWhisperPrompt(_settings.Spellings);
                    int cleanup=_settings.CleanupLevel;
                    // Segmentation runs on CPU. Avoid hashing and reloading the same
                    // recognizer on every recording if there is ample host RAM.
                    var engine=_meetingModel;
                    bool separate=engine!=null;
                    if(separate || _voice!=null && Notes.FreeGB()<8) await ReleaseSpeech();
                    var speakers=await Task.Run(()=>session.AnalyzeSpeakers(_voice,progress,pending.Token,skip.Token,_detailed),pending.Token);
                    if(!separate) await EnsureSpeech(pending.Token);
                    string cohereLanguage=_settings.CohereLanguage;
                    var language=_quickMemo ? RecognitionLanguage : PickerLanguage;
                    var backend=SummaryBackend;
                    if(await Task.Run(()=>engine==MeetingBundle.Qwen ?
                        session.RunQwen(_meetingPath,language,new(backend),_vadPath,speakers,path,progress,pending.Token,rules,cleanup) :
                        engine==MeetingBundle.CohereLarge ?
                        session.RunCohere(_meetingPath,CohereSpeech.Supports(language) ? language : "auto",new(backend),
                            _vadPath,speakers,path,progress,pending.Token,rules,cleanup) :
                        !separate && _model is ISpeechRecognizer shared ?
                        session.Recognize(shared,_vadPath,speakers,path,progress,pending.Token,rules,cleanup) :
                        session.RunRecognition(
                        ()=>engine==MeetingBundle.Cohere ? new CohereSpeech(_meetingPath,cohereLanguage) :
                            engine==MeetingBundle.Parakeet ? new ParakeetSpeech(_meetingPath) :
                            new WhisperSpeech((Whisper.net.WhisperFactory)_model!,language,speakers.Turns[0]!=null,prompt),
                        _vadPath,speakers,path,progress,pending.Token,rules,cleanup),pending.Token))
                        message += skip.IsCancellationRequested ? "Speaker detection skipped. " : "Speaker detection failed. Using audio source labels. ";
                }
                finally { _skipSpeakers=null; CancelWork.Visibility=Visibility.Collapsed; }
                var warning=await Task.Run(()=>session.CheckTranscript(path,personal.Length>0,pending.Token),pending.Token);
                if(warning!=null)
                {
                    // Some words are missing, but the rest is still worth
                    // summarizing. The audio stays available for a retry.
                    message+=warning+" ";
                    if(!session.PartialTranscript) return;
                }
                saved = true;
                if(!imported) TrackUsage(null,session.Elapsed);
                result="Transcript saved";
            }
            catch
            {
                if (!imported && !saved) session.PreserveAudio();
                throw;
            }
            finally
            {
                _transcribing = false;
                await Task.Run(() => session.Dispose());
            }
            try { await Task.Run(()=>Notes.CompactRecording(path,pending.Token),pending.Token); }
            catch(IOException) { message+="Kept original timing. "; }
            if (_summaryModel != null)
            {
                CancelWork.Content = "Skip summary";
                CancelWork.Visibility = Visibility.Visible;
                ActivityLabel.Text="Writing notes";
                MeetingStatus.Text = "Transcript saved · Writing local summary…";
                if(_summaryModel.Length>0)
                {
                    // Make the new recording usable before the local model
                    // loads. Library regeneration does not replace old notes
                    // with this intermediate draft.
                    await Notes.Summarize(path,"",pending.Token,_meetingTemplate,true);
                    result="Excerpts saved";
                    if(!_closing && LibraryNav.IsChecked==true) Search();
                }
                result=await WriteNotes(path,_summaryModel,_meetingTemplate,pending.Token);
                message += result+" in Library.";
            }
            else message += "Transcript saved in Library. Check the summarizer in Settings for notes.";
        }
        catch (Exception ex)
        {
            if (saved && ex is OperationCanceledException)
                message+=(result??"Transcript saved")+". Summary skipped.";
            else if (imported && !saved && ex is OperationCanceledException)
                message+="Import cancelled. Any partial transcript is in Library. The original file is unchanged.";
            else if(imported && !saved)
                message+="Import incomplete. The original file is unchanged. Check Library for partial text. "+ex.Message;
            else message += (saved ? "Transcript saved. Retry summary in Library. " : "Meeting incomplete. Temporary audio was kept in Temp. ") + ex.Message;
        }
        finally { _transcribing=false; await RestoreAfterMeeting(); EndWork(message); NotifySaved(path,result); }
    }

    private void Retry_Click(object sender,RoutedEventArgs e)
    {
        if(!CanUpdate || Tour.Visibility==Visibility.Visible) return;
        if (Files.SelectedItems.Count==1 && Files.SelectedItem is Entry {Meeting:true} item && SelectedSummary is string model)
        {
            if(ReaderBusy(item.Path)) return;
            try { CheckLibraryRead(Folder,item.Path); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { LibraryStatus.Text=ex.Message; return; }
            _meetingTask = RetryAsync(item.Path,model);
        }
    }

    internal string SummaryRefreshLabel=>_settings.Excerpts ? "Refresh excerpts" : "Refresh summary";

    internal Task<string> RefreshFromReader(Entry entry,string snapshot,int template)
    {
        if(!CanUpdate || _readerPath!=entry.Path || !CanRemove(Folder,entry) || Tour.Visibility==Visibility.Visible)
            throw new IOException("Finish other work and reopen this meeting before refreshing.");
        if(SelectedSummary is not string model)
            throw new IOException("Select a local model or Source excerpts in Settings → Meetings & memos.");
        CheckLibraryRead(Folder,entry.Path);
        var task=RetryAsync(entry.Path,model,snapshot,(Notes.Template)Math.Max(0,template));
        _meetingTask=task;
        return task;
    }

    internal void CancelReaderRefresh(ReadingWindow reader)
    {
        if(reader==_reader && _work!=null) _work.Cancel();
    }

    private async Task<string> RetryAsync(string path,string model,string? expected=null,Notes.Template? template=null)
    {
        CloseIndicator();
        if(expected==null && _readerPath==path) _reader?.Close();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        if(expected==null) ShowPage(false);
        SetStatus(State.Processing,"Writing local summary","Your transcript is already saved.");
        ActivityLabel.Text="Writing notes";
        CancelWork.Content = "Cancel summary";
        CancelWork.Visibility = Visibility.Visible;
        string message="Transcript unchanged.";
        string? result=null;
        try
        {
            result=await WriteNotes(path,model,template ?? (Notes.Template)LibraryTemplate.SelectedIndex,pending.Token,expected);
            message=result+" in Library.";
        }
        catch (Exception ex) { message = "Transcript unchanged. " + ex.Message; }
        finally { await RestoreAfterMeeting(); EndWork(message); NotifySaved(path,result); }
        return message;
    }

    private void EndWork(string message)
    {
        _quickMemo=false;
        _work = null;
        CancelWork.Visibility = Visibility.Collapsed;
        CancelWork.Content = "Cancel";
        MeetingStatus.Text = message;
        if(!SpeechReady) SetStatus(State.SetupError,"Retry speech setup",DeviceStatus.Text);
        else SetStatus(State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
        if (!_closing && LibraryPage.IsVisible) Search();
    }
}
