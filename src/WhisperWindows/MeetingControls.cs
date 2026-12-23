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
            _floating=new MeetingIndicator(()=>{}) { Icon=Icon, Moved=SaveBarPosition };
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
        _savedTimer.Tick+=CloseIndicator;
        _savedTimer.Start();
    }
    private string? _voice;
    private string? _parakeet,_qwenWeights;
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
        Sources.Text=SourceLabel(NoteStyle.SelectedIndex);
    }

    private void Options_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_changingSources || NoteStyle.SelectedIndex<0 || VoiceMode.SelectedIndex<0) return;
        _settings.VoiceMode=VoiceMode.SelectedIndex;
        _settings.Template=NoteStyle.SelectedIndex;
        UpdateSources();
        SaveSettings();
    }
    private async Task<string> WriteNotes(string path,string model,Notes.Template template,CancellationToken token)
    {
        var stage=model.Length==0 ? "Selecting excerpts" : "Summarizing";
        ShowProgress(stage,"Transcript saved");
        var progress=new Progress<string>(s=>
        {
            if(_work?.Token!=token) return;
            MeetingStatus.Text=s;
            _floating?.Processing(stage,s.Split('·').Last().Trim());
        });
        bool prose=false;
        async Task Compose() => prose=await Notes.Summarize(path,model,token,template,model.Length==0,progress);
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
                await Notes.Summarize(path,"",token,template,true,progress);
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
        PrimaryHint.Text=SpeechPicker.SelectedItem is SpeechChoice {Whisper:null}
            ? "25 European languages · CPU · 700 MB including voice detection."
            : "Switching Whisper models replaces the previous download.";
        UpdateControls();
    }

    private bool _changingSources;
    private CancellationTokenSource? _skipSpeakers;
    private void UpdateControls()
    {
        bool idle = !_closing && !_deleting && _work == null && _state is State.Ready or State.SetupError;
        DictationKeys.IsEnabled = MeetingKeys.IsEnabled = idle;
        ReplayTour.IsEnabled = idle;
        MeetingAsr.IsEnabled=SpeechPicker.IsEnabled = idle;
        bool current = _state != State.SetupError && SpeechPicker.SelectedItem is SpeechChoice choice && choice.Name == _settings.Speech;
        SwitchModel.Content = _speechDownload!=null ? "Cancel" : current ? "In use" : "Download & use";
        SwitchModel.IsEnabled = _speechDownload!=null || idle && !current && SpeechPicker.SelectedItem != null;
        LanguagePicker.IsEnabled=idle && (_settings.QwenAsr || !PrimaryParakeet && !SpeechLanguage.EnglishOnly(_settings.Speech));
        DevicePicker.IsEnabled = idle && DevicePicker.Items.Count > 0;
        BrowseButton.IsEnabled = !_closing && !_deleting;
        MeetingToggle.IsEnabled = !_closing && (_state == State.Meeting || idle && _state == State.Ready && NoteStyle.SelectedIndex>=0);
        MeetingToggle.Tag = _state == State.Meeting ? "stop" : "record";
        MeetingAction.Text = _state switch
        {
            State.Meeting => "Stop meeting",
            State.Preparing => "Preparing…",
            State.SetupError => "Speech model required",
            State.Processing => "Processing…",
            State.Recording => "Dictation in progress",
            _ => "Record meeting"
        };
        ImportAudio.IsEnabled=idle && _state==State.Ready;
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
        DeleteNotes.IsEnabled=idle && !_savingLabel && Files.SelectedItems.Count>0;
        ReviewSpeakers.IsEnabled=ApplyLabel.IsEnabled=idle && !_savingLabel;
        ReviewSpeakers.Visibility=Files.SelectedItems.Count==1 && Files.SelectedItem is Entry { Meeting:true } && ReviewPanel.Visibility!=Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        LibraryTemplate.IsEnabled=idle;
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
        var title = $"Recording · {_meeting.Elapsed:hh\\:mm\\:ss}";
        _floating?.SetTime(_meeting.Elapsed.ToString(@"hh\:mm\:ss"));
        _tray.Text = "Whisper Windows · " + title;
        bool silent=_meeting.SilentMic;
        _floating?.WarnSilent(silent,_cutoffMinutes*60-(int)_meeting.Elapsed.TotalSeconds);
        MeetingStatus.Text = title + (silent ? " · No mic signal. Check the mute switch or input device." : _cutoffMinutes>0 ? $" · Auto-stop after {CutoffLabel(_cutoffMinutes)}." : " · Stop to save and transcribe.");
        if (_meeting.Error != null) _meetingTask = FinishMeeting();
    }

    private void Meeting_Click(object sender,RoutedEventArgs e) => ToggleMeeting();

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

    private async Task PrepareRecognition(IProgress<string> setupProgress,CancellationToken token)
    {
        _vadPath=await MeetingBundle.Vad.Ensure(Models,setupProgress,token);
        _qwenWeights=_settings.QwenAsr ? await MeetingBundle.Qwen.Install(Models,setupProgress,token) : null;
        _parakeet=_qwenWeights==null && _settings.Parakeet && !PrimaryParakeet ? await MeetingBundle.Parakeet.Install(Models,setupProgress,token) : null;
    }

    private async Task StartMeeting(string? import=null)
    {
        CloseIndicator();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Preparing,import==null?"Preparing meeting":"Opening recording",import==null?"Recording starts when the timer appears.":"The source file stays on your PC.");
        CancelWork.Visibility = Visibility.Visible;
        MeetingStatus.Text = "Checking audio settings…";
        _detailed=VoiceMode.SelectedIndex==2 || VoiceMode.SelectedIndex==0 &&
            File.Exists(Path.Combine(Models,ModelFile.Voices.Name)) && Notes.FreeGB()>=8 && Environment.ProcessorCount>=8;
        var voiceFile=_detailed || VoiceMode.SelectedIndex==0 && File.Exists(Path.Combine(Models,ModelFile.Voices.Name)) &&
            !File.Exists(Path.Combine(Models,ModelFile.FastVoices.Name)) ? ModelFile.Voices : ModelFile.FastVoices;
        if (_settings.DetectSpeakers && (!File.Exists(Path.Combine(Models,voiceFile.Name)) || !File.Exists(Path.Combine(Models,ModelFile.Segmentation.Name)))) ShowPage(false);
        try
        {
            var setupProgress = new Progress<string>(s => { if (_work == pending) MeetingStatus.Text = s; });
            await PrepareRecognition(setupProgress,pending.Token);
            if(import==null) await WakeSpeech(pending.Token);
            _voice = _settings.DetectSpeakers
                ? await voiceFile.Ensure(Models, setupProgress, pending.Token) : null;
            pending.Token.ThrowIfCancellationRequested();
            if (_voice!=null) await ModelFile.Segmentation.Ensure(Models, setupProgress, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            var folder = Folder;
            _started=DateTime.Now;
            _path = Path.Combine(folder,$"Whisper Meeting {_started:yyyy-MM-dd HH-mm-ss} {Guid.NewGuid():N}.md");
            _summaryModel = SelectedSummary;
            _meetingTemplate=(Notes.Template)Math.Max(0,NoteStyle.SelectedIndex);
            int? device = import==null && _settings.MeetingMic ? GetCurrentMicrophone() : null;
            var playback = _settings.MeetingPC;
            _meeting = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                using (new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) { }
                pending.Token.ThrowIfCancellationRequested();
                return import!=null ? new Meeting(import) : new Meeting(Path.Combine(_data,"Temp"),device,playback,(int)_meetingTemplate,_settings.VoiceMode);
            },pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if(import!=null)
            {
                await FinishMeeting(true);
                return;
            }
            _cutoffMinutes=_settings.AutoCutoffMinutes;
            SetStatus(State.Meeting,"Recording meeting",device == null ? "PC audio only · Microphone off" : playback ? "Microphone and PC audio · Dictation paused" : "Microphone only · Dictation paused");
            _floating = new MeetingIndicator(StopMeeting) { Icon=Icon, Moved=SaveBarPosition, ToggleCaptions=ToggleLive };
            _floating.Place(_settings.MeetingPosition);
            _floating.Show();
            DrawFeedback();
            _timer.Tick += TickMeeting;
            _timer.Start();
            MeetingStatus.Text = "Recording · Stop to save and transcribe.";
        }
        catch (Exception ex)
        {
            _floating?.Finish();
            _floating = null;
            try { _meeting?.Dispose(); } catch (IOException) { /* Preserve the startup error. */ }
            _meeting = null;
            MeetingStatus.Text = ex is OperationCanceledException ? "Setup cancelled." : ex.Message + (import==null ? " Check your audio devices or set Voice analysis to Off." : " Check the file and its Windows audio codec.");
            SetStatus(State.Ready,"Ready to dictate","Meeting recording did not start.");
            if (!_closing && ex is not OperationCanceledException) ShowPage(false);
        }
        finally
        {
            _work = null;
            CancelWork.Visibility = Visibility.Collapsed;
            UpdateControls();
        }
    }

    private async Task RecoverMeetingAsync(Meeting.RecoverySession session)
    {
        CloseIndicator();
        var folder = Folder;
        _started = session.StartedUtc.ToLocalTime();
        _path = Path.Combine(folder, $"Whisper Meeting {_started:yyyy-MM-dd HH-mm-ss} {Guid.NewGuid():N}.md");
        _summaryModel = SelectedSummary;
        _meetingTemplate = (Notes.Template)Math.Clamp(session.Template, 0, Notes.Templates.Length - 1);
        _detailed = session.VoiceMode == 2;
        var voiceFile = _detailed || session.VoiceMode == 0 && File.Exists(Path.Combine(Models, ModelFile.Voices.Name)) && !File.Exists(Path.Combine(Models, ModelFile.FastVoices.Name))
            ? ModelFile.Voices : ModelFile.FastVoices;
        var candidateVoice = Path.Combine(Models, voiceFile.Name);
        var candidateSeg = Path.Combine(Models, ModelFile.Segmentation.Name);
        _voice = session.VoiceMode != 3 && File.Exists(candidateVoice) && File.Exists(candidateSeg) ? candidateVoice : null;
        try
        {
            using var pending=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            _work=pending;
            SetStatus(State.Preparing,"Recovering meeting","Checking speech models…");
            await PrepareRecognition(new Progress<string>(s=>{ if(_work==pending) MeetingStatus.Text=s; }),pending.Token);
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
                    await header.WriteAsync($"# Meeting · {_started:g}\n{message}"+Notes.Divider+"\n");
                using var skip=new CancellationTokenSource();
                const int limit=0;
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
                    if(_voice!=null || _parakeet!=null || _qwenWeights!=null) await ReleaseSpeech();
                    var speakers=await Task.Run(()=>session.AnalyzeSpeakers(_voice,progress,pending.Token,limit,skip.Token,_detailed),pending.Token);
                    if(_parakeet==null && _qwenWeights==null) await WakeSpeech(pending.Token);
                    var language=PickerLanguage;
                    var backend=SummaryBackend;
                    var runtime=_qwenWeights!=null && _settings.ManagedId is string id &&
                        LocalSummary.Owned(ActiveRoot,id,_settings.Summary,true) ? Path.Combine(ActiveRoot,id) : null;
                    if(await Task.Run(()=>_qwenWeights!=null ?
                        session.RunQwen(_qwenWeights,runtime,language,new(backend),_vadPath,speakers,path,progress,pending.Token,rules,cleanup) :
                        _parakeet==null && _model is ParakeetSpeech shared ?
                        session.Recognize(shared,_vadPath,speakers,path,progress,pending.Token,rules,cleanup) :
                        session.RunRecognition(
                        ()=>_parakeet!=null ? new ParakeetSpeech(_parakeet) :
                            new WhisperSpeech((Whisper.net.WhisperFactory)_model!,language,speakers.Turns[0]!=null,prompt),
                        _vadPath,speakers,path,progress,pending.Token,rules,cleanup),pending.Token))
                        message += skip.IsCancellationRequested ? "Speaker detection skipped. " : "Speaker detection failed. Using audio source labels. ";
                }
                finally { _skipSpeakers=null; CancelWork.Visibility=Visibility.Collapsed; }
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
                result=await WriteNotes(path,_summaryModel,_meetingTemplate,pending.Token);
                message += result+" in Library.";
            }
            else message += "Transcript saved in Library. Check the summarizer in Settings for notes.";
        }
        catch (Exception ex)
        {
            if (imported && !saved && ex is OperationCanceledException)
                message+="Import cancelled. Any partial transcript is in Library. The original file is unchanged.";
            else message += (saved ? "Transcript saved. Retry summary in Library. " : "Meeting incomplete. Temporary audio was kept in Temp. ") + ex.Message;
        }
        finally { _transcribing=false; await RestoreSpeech(); EndWork(message); NotifySaved(path,result); }
    }

    private void Retry_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || _savingLabel || _work != null || _state != State.Ready || Tour.Visibility == Visibility.Visible) return;
        if (Files.SelectedItem is Entry {Meeting:true} item && SelectedSummary is string model)
            _meetingTask = RetryAsync(item.Path,model);
    }

    private async Task RetryAsync(string path,string model)
    {
        CloseIndicator();
        if (_reader != null) _reader.Close();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        ShowPage(false);
        SetStatus(State.Processing,"Writing local summary","Your transcript is already saved.");
        ActivityLabel.Text="Writing notes";
        CancelWork.Content = "Cancel summary";
        CancelWork.Visibility = Visibility.Visible;
        string message="Transcript unchanged.";
        string? result=null;
        try
        {
            result=await WriteNotes(path,model,(Notes.Template)LibraryTemplate.SelectedIndex,pending.Token);
            message=result+" in Library.";
        }
        catch (Exception ex) { message = "Transcript unchanged. " + ex.Message; }
        finally { await RestoreSpeech(); EndWork(message); NotifySaved(path,result); }
    }

    private void EndWork(string message)
    {
        _work = null;
        CancelWork.Visibility = Visibility.Collapsed;
        CancelWork.Content = "Cancel";
        MeetingStatus.Text = message;
        if(_model==null && !_sleeping) SetStatus(State.SetupError,"Retry speech setup",DeviceStatus.Text);
        else SetStatus(State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
        if (!_closing && LibraryPage.IsVisible) Search();
    }
}
