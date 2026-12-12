using System.Windows;

namespace WhisperWindows;

public partial class MainWindow
{
    private int _step;
    private bool FirstSetup => _modelTask == null && _settings.Speech == null;

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        CancelShortcutChange();
        OpenTour();
    }

    private void OpenTour()
    {
        Shell.Visibility = Visibility.Collapsed;
        Tour.Visibility = Visibility.Visible;
        TourModel.ItemsSource = ModelFile.Speech;
        TourModel.SelectedItem = SpeechPicker.SelectedItem ?? ModelFile.Speech[0];
        TourModel.SelectionChanged += TourModelChanged;
        ShowStep(0);
    }

    private void TourModelChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_step == 0) UpdateNotice();
    }

    private void UpdateNotice()
    {
        TourNotice.Text = FirstSetup && TourModel.SelectedItem is ModelFile model
            ? $"Finish or skip to download {model.Label}. You can switch models later in Settings."
            : "You can replay this walkthrough from Settings at any time.";
    }

    private void ShowStep(int step)
    {
        _step = step;
        StepText.Text = $"Step {step + 1} of 4";
        StepProgress.Value = step + 1;
        TourBack.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
        SkipTour.Visibility = step == 3 ? Visibility.Collapsed : Visibility.Visible;
        TourModel.Visibility = step == 0 && FirstSetup ? Visibility.Visible : Visibility.Collapsed;
        TourNext.Content = step < 3 ? "Next" : FirstSetup ? "Download & start" : "Done";
        (TourIcon.Text,TourTitle.Text,TourBody.Text,TourTip.Text,TourDetail.Text) = step switch
        {
            0 => ("\uE720","Your voice, processed on this PC",
                "Dictate into a text field or record a meeting. Whisper transcribes English locally. Recording starts only when you ask.",
                FirstSetup ? "Choose your speech model" : "Your speech model",
                FirstSetup ? "Large v3 Turbo is the default. For a smaller download, choose Base or Tiny. Once downloaded, speech recognition works offline."
                    : $"{((ModelFile)TourModel.SelectedItem).Label}. Change it in Settings. Switching removes the previous Whisper model after setup succeeds."),
            1 => ("\uE765","Hold to talk, release to type",
                "Click where you want text. Hold the shortcut to see the voice meter by your pointer. Release to transcribe. If the app cannot paste safely, the text stays on your clipboard.",
                _registeredShortcut == null ? "Shortcut unavailable. Choose another in Settings." : _settings.Shortcut.Display(),
                "Use Record here to copy without pasting. In Settings you can change your microphone, remove fillers or save dictations to the Library."),
            2 => ("\uE720","Record a meeting",
                "Ask everyone first. Press the red circle to start. A movable timer appears above other windows. Press the square to finish and transcribe.",
                _registeredMeeting == null ? "Meeting shortcut unavailable. Choose another in Settings." : $"Press {_settings.MeetingShortcut.Display()} to start or stop",
                "PC audio includes all sounds and notifications. Headphones reduce echo. Speaker labels are estimates and need a one-time 25 MiB download. Use Win+Tab to move the floating window."),
            _ => ("\uE8F1","Find your notes and add summaries",
                "Open Library to search saved transcripts. Settings lets you choose the folder, appearance and summary model. Closing the window keeps the app in the tray.",
                "AI summaries are optional",
                "Use Settings → Meeting summaries to select a local Ollama chat model. Ollama and chat models are separate installs. Without them, you still get transcripts and can summarize later.")
        };
        UpdateNotice();
        TourNext.Focus();
    }

    private void TourBack_Click(object sender,RoutedEventArgs e) => ShowStep(Math.Max(0,_step-1));
    private void TourNext_Click(object sender,RoutedEventArgs e)
    {
        if (_step < 3) ShowStep(_step+1);
        else TourFinish_Click(sender,e);
    }

    private void TourFinish_Click(object sender,RoutedEventArgs e)
    {
        TourModel.SelectionChanged -= TourModelChanged;
        Tour.Visibility = Visibility.Collapsed;
        Shell.Visibility = Visibility.Visible;
        _settings.TourSeen = true;
        SaveSettings();
        if (_modelTask == null) _modelTask = LoadModelAsync(TourModel.SelectedItem as ModelFile);
        if (SettingsPage.IsVisible) ReplayTour.Focus();
        else HomeNavButton.Focus();
    }
}
