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
    private CancellationTokenSource? _work;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private MeetingIndicator? _floating;
    private string? _voice;
    private string? _path;
    private DateTime _started;
    private string? _summaryModel;
    private Notes.Template _meetingTemplate;
    private bool _detailed;
    private string? SelectedSummary => UseQuotes.IsChecked==true ? "" : (Summarizer.SelectedItem as Notes.Choice)?.Name;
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
    private void Quotes_Click(object sender,RoutedEventArgs e)
    {
        _settings.Excerpts=UseQuotes.IsChecked==true;
        AutoOllama.IsEnabled=!_settings.Excerpts;
        LaunchOllama.Visibility=_settings.Excerpts || _ollamaOnline || OllamaStartup.Find()==null ? Visibility.Collapsed : Visibility.Visible;
        if (!_settings.Excerpts && !_ollamaOnline) _=RefreshModels(AutoStartSummary);
        SaveSettings();
        UpdateControls();
    }
    private Task WriteNotes(string path,string model,Notes.Template template,CancellationToken token) =>
        _settings.ManagedId is string id && model.Length>0
            ? Task.Run(()=>LocalSummary.Summarize(PrivateRoot,id,model,()=>Notes.Summarize(path,model,token,template,false),token),token)
            : Notes.Summarize(path,model,token,template,model.Length==0,new Progress<string>(s=>
        {
            if(_work?.Token==token) MeetingStatus.Text=s;
        }));

    private void Import_Click(object sender,RoutedEventArgs e)
    {
        if (_state!=State.Ready || _work!=null) return;
        var dialog=new Microsoft.Win32.OpenFileDialog {Title="Import a recording",Filter="Audio files|*.wav;*.mp3;*.m4a;*.flac",CheckFileExists=true};
        if(dialog.ShowDialog(this)==true && _state==State.Ready && _work==null)
            _meetingTask=StartMeeting(dialog.FileName);
    }

    private void SpeechChoice_Changed(object sender, SelectionChangedEventArgs e) => UpdateControls();

    private bool _changingSources;
    private CancellationTokenSource? _skipSpeakers;
    private void UpdateControls()
    {
        bool idle = !_closing && !_deleting && _work == null && _state is State.Ready or State.SetupError;
        DictationKeys.IsEnabled = MeetingKeys.IsEnabled = idle;
        ReplayTour.IsEnabled = idle && !_refreshing;
        SpeechPicker.IsEnabled = idle;
        bool current = _state != State.SetupError && SpeechPicker.SelectedItem is ModelFile choice && choice.Name == _settings.Speech;
        SwitchModel.Content = current ? "In use" : "Download & use";
        SwitchModel.IsEnabled = idle && !current && SpeechPicker.SelectedItem != null;
        DevicePicker.IsEnabled = idle && DevicePicker.Items.Count > 0;
        BrowseButton.IsEnabled = idle;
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
        Summarizer.IsEnabled=idle && !_refreshing && UseQuotes.IsChecked!=true;
        BrowseModels.IsEnabled=idle;
        AutoOllama.IsEnabled=idle && !_refreshing && !_settings.Excerpts && _settings.ManagedId==null;
        AutoOllama.Visibility=_settings.ManagedId!=null || OllamaStartup.Find()==null ? Visibility.Collapsed : Visibility.Visible;
        LaunchOllama.Visibility=_settings.Excerpts || _ollamaOnline || OllamaStartup.Find()==null ? Visibility.Collapsed : Visibility.Visible;
        GetSummary.IsEnabled=_setupCancel!=null || idle && !_refreshing;
        Suggestions.IsEnabled=idle && !_refreshing;
        UseQuotes.IsEnabled=idle && !_refreshing;
        RefreshOllama.IsEnabled=LaunchOllama.IsEnabled=idle && !_refreshing;
        MeetingOptions.IsEnabled = idle;
        FloatButton.Visibility = _state == State.Meeting ? Visibility.Visible : Visibility.Collapsed;
        DeleteNotes.Content=Files.SelectedItems.Count>1 ? $"Delete ({Files.SelectedItems.Count})" : "Delete";
        DeleteNotes.IsEnabled=idle && !_savingLabel && Files.SelectedItems.Count>0;
        ReviewSpeakers.IsEnabled=ApplyLabel.IsEnabled=idle && !_savingLabel;
        ReviewSpeakers.Visibility=Files.SelectedItems.Count==1 && Files.SelectedItem is Entry { Meeting:true } && !ReviewPanel.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        LibraryTemplate.IsEnabled=idle;
        LibraryTemplate.Visibility=RetrySummary.Visibility = Files.SelectedItems.Count==1 && Files.SelectedItem is Entry { Meeting: true } ? Visibility.Visible : Visibility.Collapsed;
        RetrySummary.IsEnabled = idle && !_savingLabel && Files.SelectedItem is Entry {Meeting:true} && SelectedSummary!=null;
        RetrySummary.Content=UseQuotes.IsChecked==true ? "Extract highlights" : "Summarize meeting";
        RetrySummary.ToolTip = "Select a local model or source excerpts in Settings. Edited drafts and your transcript are kept.";
    }

    private void Float_Click(object sender,RoutedEventArgs e)
    {
        if (_floating == null) return;
        _floating.WindowState = WindowState.Normal;
        _floating.Place();
        _floating.Activate();
    }

    private void StopMeeting()
    {
        if (_state == State.Meeting && _meeting != null) _meetingTask = FinishMeeting();
    }

    private void TickMeeting(object? sender,EventArgs e)
    {
        if (_meeting == null || _state != State.Meeting) return;
        var title = $"Recording · {_meeting.Elapsed:hh\\:mm\\:ss}";
        _floating?.SetTime(_meeting.Elapsed.ToString(@"hh\:mm\:ss"));
        _tray.Text = "Whisper Windows · " + title;
        MeetingStatus.Text = title + " · Stop to save and transcribe.";
        if (_meeting.Error != null) _meetingTask = FinishMeeting();
    }

    private void Meeting_Click(object sender,RoutedEventArgs e) => ToggleMeeting();

    private void ToggleMeeting()
    {
        if (_deleting) return;
        if (_state == State.Meeting) StopMeeting();
        else if (_state == State.Preparing && _work != null) _work.Cancel();
        else if (_state == State.Ready && NoteStyle.SelectedIndex<0) ShowPage(false);
        else if (_state == State.Ready) _meetingTask = StartMeeting();
    }

    private void Cancel_Click(object sender,RoutedEventArgs e)
    {
        if (_skipSpeakers!=null) _skipSpeakers.Cancel();
        else _work?.Cancel();
    }

    private async Task StartMeeting(string? import=null)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Preparing,import==null?"Preparing meeting":"Opening recording",import==null?"Recording starts when the timer appears.":"The source file stays on your PC.");
        CancelWork.Visibility = Visibility.Visible;
        MeetingStatus.Text = "Checking audio settings…";
        _detailed=VoiceMode.SelectedIndex==2;
        var voiceFile=_detailed || VoiceMode.SelectedIndex==0 && File.Exists(Path.Combine(Models,ModelFile.Voices.Name)) && !File.Exists(Path.Combine(Models,ModelFile.FastVoices.Name)) ? ModelFile.Voices : ModelFile.FastVoices;
        if (_settings.DetectSpeakers && (!File.Exists(Path.Combine(Models,voiceFile.Name)) || !File.Exists(Path.Combine(Models,ModelFile.Segmentation.Name)))) ShowPage(false);
        try
        {
            _voice = _settings.DetectSpeakers
                ? await voiceFile.Ensure(Models,new Progress<string>(s => MeetingStatus.Text=s),pending.Token) : null;
            pending.Token.ThrowIfCancellationRequested();
            if (_voice!=null) await ModelFile.Segmentation.Ensure(Models,new Progress<string>(s=>MeetingStatus.Text=s),pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            var folder = Folder;
            _started=DateTime.Now;
            _path = Path.Combine(folder,$"Whisper Meeting {_started:yyyy-MM-dd HH-mm-ss} {Guid.NewGuid():N}.md");
            _summaryModel = SelectedSummary ?? (_refreshing ? _settings.Summary : null);
            _meetingTemplate=(Notes.Template)Math.Max(0,NoteStyle.SelectedIndex);
            int? device = import==null && _settings.MeetingMic ? GetCurrentMicrophone() : null;
            var playback = _settings.MeetingPC;
            _meeting = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                using (new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) { }
                pending.Token.ThrowIfCancellationRequested();
                return import!=null ? new Meeting(import) : new Meeting(Path.Combine(_data,"Temp"),device,playback);
            },pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if(import!=null)
            {
                await FinishMeeting(true);
                return;
            }
            SetStatus(State.Meeting,"Recording meeting",device == null ? "PC audio only · Microphone off" : playback ? "Microphone and PC audio · Dictation paused" : "Microphone only · Dictation paused");
            _floating = new MeetingIndicator(StopMeeting) { Icon = Icon };
            _floating.Place();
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

    private async Task FinishMeeting(bool imported=false)
    {
        var session = _meeting!;
        _meeting = null;
        _timer.Stop();
        _timer.Tick -= TickMeeting;
        _floating?.Finish();
        _floating = null;
        var path = _path!;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Processing,"Saving meeting","Keep Whisper Windows running until transcription finishes.");
        MeetingStatus.Text = imported ? "Reading local file…" : "Finishing recording…";
        var saved = false;
        var message = "";
        try
        {
            using (session)
            {
                if (!imported) await session.Stop();
                if (session.Error != null) message = "Audio interrupted: " + session.Error + " ";
                await using (var header=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read)))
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
                    if (_work!=pending) return;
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
                    if (await Task.Run(() => session.Transcribe(_model!,_voice,path,progress,pending.Token,limit,skip.Token,_detailed)))
                        message += skip.IsCancellationRequested ? "Speaker detection skipped. " : "Speaker detection failed. Using audio source labels. ";
                }
                finally { _skipSpeakers=null; CancelWork.Visibility=Visibility.Collapsed; }
                saved = true;
            }
            try { await Task.Run(()=>Notes.CompactRecording(path,pending.Token),pending.Token); }
            catch(IOException) { message+="Kept original timing. "; }
            if (_summaryModel != null)
            {
                CancelWork.Content = "Skip summary";
                CancelWork.Visibility = Visibility.Visible;
                ActivityLabel.Text="Writing notes";
                MeetingStatus.Text = "Transcript saved · Writing local summary…";
                await WriteNotes(path,_summaryModel,_meetingTemplate,pending.Token);
                message += "Meeting notes saved in Library.";
            }
            else message += "Transcript saved in Library. Check the summarizer in Settings for notes.";
        }
        catch (Exception ex)
        {
            if (imported && !saved && ex is OperationCanceledException)
                message+="Import cancelled. Any partial transcript is in Library. The original file is unchanged.";
            else message += (saved ? "Transcript saved. Retry summary in Library. " : "Meeting incomplete. Check Library. ") + ex.Message;
        }
        finally { EndWork(message); }
    }

    private void Retry_Click(object sender,RoutedEventArgs e)
    {
        if (Files.SelectedItem is Entry {Meeting:true} item && SelectedSummary is string model)
            _meetingTask = RetryAsync(item.Path,model);
    }

    private async Task RetryAsync(string path,string model)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        ShowPage(false);
        SetStatus(State.Processing,"Writing local summary","Your transcript is already saved.");
        ActivityLabel.Text="Writing notes";
        CancelWork.Content = "Cancel summary";
        CancelWork.Visibility = Visibility.Visible;
        var message = "Summary saved in Library.";
        try { await WriteNotes(path,model,(Notes.Template)LibraryTemplate.SelectedIndex,pending.Token); }
        catch (Exception ex) { message = "Transcript unchanged. " + ex.Message; }
        finally { EndWork(message); }
    }

    private void EndWork(string message)
    {
        _work = null;
        CancelWork.Visibility = Visibility.Collapsed;
        CancelWork.Content = "Cancel";
        MeetingStatus.Text = message;
        SetStatus(_model == null ? State.SetupError : State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
        if (!_closing && LibraryPage.IsVisible) Search();
    }
}
