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
    private string? _summaryModel;

    private void SpeechChoice_Changed(object sender, SelectionChangedEventArgs e) => UpdateControls();

    private void UpdateControls()
    {
        bool idle = !_closing && _work == null && _state is State.Ready or State.SetupError;
        DictationKeys.IsEnabled = MeetingKeys.IsEnabled = idle;
        ReplayTour.IsEnabled = idle;
        SpeechPicker.IsEnabled = idle;
        bool current = _state != State.SetupError && SpeechPicker.SelectedItem is ModelFile choice && choice.Name == _settings.Speech;
        SwitchModel.Content = current ? "In use" : "Download & use";
        SwitchModel.IsEnabled = idle && !current && SpeechPicker.SelectedItem != null;
        DevicePicker.IsEnabled = idle && DevicePicker.Items.Count > 0;
        BrowseButton.IsEnabled = idle;
        MeetingToggle.IsEnabled = !_closing && (_state == State.Meeting || idle && _state == State.Ready);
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
        SummaryLink.Content = Summarizer.SelectedItem is Notes.Choice ? "Summary on" : "Set up summaries";
        MeetingOptions.IsEnabled = idle;
        FloatButton.Visibility = _state == State.Meeting ? Visibility.Visible : Visibility.Collapsed;
        RetrySummary.Visibility = Files.SelectedItem is Entry { Meeting: true } ? Visibility.Visible : Visibility.Collapsed;
        RetrySummary.IsEnabled = idle && Files.SelectedItem is Entry {Meeting:true} && Summarizer.SelectedItem is Notes.Choice;
        RetrySummary.ToolTip = "Choose a local summarizer in Settings. Edited drafts and your transcript are kept.";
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
        if (_state == State.Meeting) StopMeeting();
        else if (_state == State.Preparing && _work != null) _work.Cancel();
        else if (_state == State.Ready) _meetingTask = StartMeeting();
    }

    private void Cancel_Click(object sender,RoutedEventArgs e) => _work?.Cancel();

    private async Task StartMeeting()
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        SetStatus(State.Preparing,"Preparing meeting","Recording starts when the timer appears.");
        CancelWork.Visibility = Visibility.Visible;
        MeetingStatus.Text = "Checking audio settings…";
        if (Detect.IsChecked == true && !File.Exists(Path.Combine(Models,ModelFile.Voices.Name))) ShowPage(false);
        try
        {
            _voice = Detect.IsChecked == true
                ? await ModelFile.Voices.Ensure(Models,new Progress<string>(s => MeetingStatus.Text=s),pending.Token) : null;
            pending.Token.ThrowIfCancellationRequested();
            var folder = Folder;
            _path = NewPath(folder,"Meeting");
            _summaryModel = (Summarizer.SelectedItem as Notes.Choice)?.Name;
            var device = GetCurrentMicrophone();
            var playback = Playback.IsChecked == true;
            _meeting = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                using (new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) { }
                pending.Token.ThrowIfCancellationRequested();
                return new Meeting(Path.Combine(_data,"Temp"),device,playback);
            },pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            SetStatus(State.Meeting,"Recording meeting",playback ? "Microphone and PC audio · Dictation paused" : "Microphone only · Dictation paused");
            _floating = new MeetingIndicator(StopMeeting) { Icon = Icon };
            _floating.Place();
            _floating.Show();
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
            MeetingStatus.Text = ex is OperationCanceledException ? "Setup cancelled." : ex.Message + " Try turning off speaker detection or PC audio.";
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

    private async Task FinishMeeting()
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
        MeetingStatus.Text = "Finishing recording…";
        var saved = false;
        var message = "";
        try
        {
            using (session)
            {
                await session.Stop();
                if (session.Error != null) message = "Audio interrupted: " + session.Error + " ";
                await File.WriteAllTextAsync(path,$"# Meeting · {DateTime.Now:g}\n{message}"+Notes.Divider+"\n");
                var progress = new Progress<string>(s => MeetingStatus.Text = s);
                if (await Task.Run(() => session.Transcribe(_model!,_voice,path,progress,pending.Token)))
                    message += "Speaker detection interrupted. Remaining text uses Mic or PC labels. ";
                saved = true;
            }
            if (_summaryModel != null)
            {
                CancelWork.Content = "Skip summary";
                CancelWork.Visibility = Visibility.Visible;
                MeetingStatus.Text = "Transcript saved · Writing local summary…";
                await Notes.Summarize(path,_summaryModel,pending.Token);
                message += "Meeting notes saved in Library.";
            }
            else message += "Transcript saved in Library. Check the summarizer in Settings for notes.";
        }
        catch (Exception ex)
        {
            message += (saved ? "Transcript saved. Retry summary in Library. " : "Meeting incomplete. Check Library. ") + ex.Message;
        }
        finally { EndWork(message); }
    }

    private void Retry_Click(object sender,RoutedEventArgs e)
    {
        if (Files.SelectedItem is Entry {Meeting:true} item && Summarizer.SelectedItem is Notes.Choice model)
            _meetingTask = RetryAsync(item.Path,model.Name);
    }

    private async Task RetryAsync(string path,string model)
    {
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _work = pending;
        ShowPage(false);
        SetStatus(State.Processing,"Writing local summary","Your transcript is already saved.");
        CancelWork.Content = "Cancel summary";
        CancelWork.Visibility = Visibility.Visible;
        var message = "Summary saved in Library.";
        try { await Notes.Summarize(path,model,pending.Token); }
        catch (Exception ex) { message = "Transcript unchanged. " + ex.Message; }
        finally { EndWork(message); }
    }

    private void EndWork(string message)
    {
        _work = null;
        CancelWork.Visibility = Visibility.Collapsed;
        CancelWork.Content = "Cancel";
        MeetingStatus.Text = message;
        SetStatus(_model == null ? State.SetupError : State.Ready,"Meeting mode off",message);
        if (!_closing && LibraryPage.IsVisible) Search();
    }
}
