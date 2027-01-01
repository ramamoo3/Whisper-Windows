using System.Windows;
using System.IO;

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

    internal void OpenTour()
    {
        _reviewingPlan=false;
        _tourLanguage=null;
        TourLanguages.SelectedIndex=(int)PcPlan.Group(RecognitionLanguage);
        _overlay.HidePreviewIfActive();
        Shell.Visibility = Visibility.Collapsed;
        Tour.Visibility = Visibility.Visible;
        TourAsr.ItemsSource=MeetingAsr.ItemsSource;
        TourAsr.SelectedItem=MeetingAsr.SelectedItem;
        TourCohereLanguage.SelectedValue=_settings.CohereLanguage;
        TourModel.ItemsSource = SpeechPicker.ItemsSource;
        TourModel.SelectedItem = SpeechPicker.SelectedItem;
        TourModel.SelectionChanged -= TourModelChanged;
        TourModel.SelectionChanged += TourModelChanged;
        TourNotes.ItemsSource=Notes.Templates;
        TourNotes.SelectedIndex=NoteStyle.SelectedIndex;
        TourVoice.ItemsSource=VoiceMode.ItemsSource;
        TourVoice.SelectedIndex=VoiceMode.SelectedIndex;
        TourPersist.IsChecked=_settings.Persist;
        TourFolder.Text=Folder;
        TourModelsPath.Text=Models;
        TourStartup.IsChecked=StartupCheckbox.IsChecked;
        TourSummary.Items.Clear();
        PopulateTourModels();
        ShowStep(0);
        if(!_layoutOnly && DevicePicker.Items.Count==0 && _settings.Device!=SpeechDevice.Cpu.Id)
            _=DiscoverTourGpuAsync();
    }

    private async Task DiscoverTourGpuAsync()
    {
        try
        {
            var devices=await Task.Run(()=>SpeechDevice.Discover(false),_shutdown.Token);
            if(_closing || DevicePicker.Items.Count>0) return;
            _settingDevice=true;
            try
            {
                DevicePicker.ItemsSource=devices;
                DevicePicker.SelectedItem=devices.FirstOrDefault(d=>d.Id==_settings.Device) ?? SpeechDevice.Auto;
            }
            finally { _settingDevice=false; }
            if(Tour.Visibility==Visibility.Visible && _setupCancel==null)
            {
                // A late GPU probe must never replace choices made in the tour.
                if(_step==5) ShowStep(5);
            }
        }
        catch(Exception) { }
    }

    private void TourModelChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ShowTourLanguage();
        if (_step == 0) UpdateNotice();
    }

    private void UpdateNotice()
    {
        var model=TourModel.SelectedItem as SpeechChoice;
        string preferred=_tourLanguage??_settings.Language??"auto";
        string nano=TourCohereLanguage.SelectedValue as string ?? "en";
        string primary=model?.Bundle==MeetingBundle.Cohere ? nano : model?.Bundle!=null ? "auto" :
            SpeechLanguage.Resolve(model?.Name,preferred);
        var meeting=(TourAsr.SelectedItem as MeetingChoice)?.Bundle;
        string language=meeting==null || meeting==MeetingBundle.Parakeet ? "" : " · "+SpeechLanguage.Label(
            meeting==MeetingBundle.Cohere || model?.Bundle==MeetingBundle.Cohere ? nano : preferred);
        TourNotice.Text = _step==6 ? $"Speech · {model?.Label} · {SpeechLanguage.Label(primary)}\nMeetings · {TourAsr.SelectedItem}{language} · Speaker labels {TourVoice.SelectedItem}\nNotes · {TourSummary.SelectedItem}"
            : _step==0 && FirstSetup ? "Skip uses the selected speech model. You can replay setup in Settings."
            : "You can change these choices in Settings or replay the tour.";
    }

    private sealed record SummaryOption(string Label,Notes.Choice? Choice=null,bool Excerpts=false)
    {
        public override string ToString()=>Label;
    }

    private SummaryOption[] SummaryOptions() =>
    [
        new("Transcript only"),
        new("Source excerpts · no AI download",null,true),
        ..LocalSummary.Offered(_installed).OrderBy(m=>m.Tier switch {"Light"=>0,"Mid"=>1,"Powerful"=>2,_=>3})
            .Select(m=>new SummaryOption(m.CatalogLabel.Replace("llama.cpp · ","")+(m==_installed?" · installed":""),m))
    ];

    private void PopulateTourModels()
    {
        var choice=_settings.Excerpts ? null : _installed;
        bool excerpts=_settings.Excerpts;
        if(FirstSetup && !_settings.TourSeen && !excerpts && choice==null)
        {
            choice=BalancedSummary();
            excerpts=choice==null;
        }
        foreach(var option in SummaryOptions())
        {
            TourSummary.Items.Add(option);
            if(option.Choice==choice && option.Excerpts==excerpts) TourSummary.SelectedItem=option;
        }
    }

    private void TourOptions_Changed(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(_step==3)
        {
            TourSources.Text=TourNotes.SelectedIndex<0 ? "Choose a preset to record." : SourceLabel(TourNotes.SelectedIndex);
            TourTip.Text=TourNotes.SelectedIndex switch
            {
                1=>"Meeting · decisions and follow-ups",
                2=>"Podcast · discussion topics",
                3=>"Lecture · concepts and examples",
                4=>"Interview · questions and answers",
                5=>"Personal notes · ideas and reminders",
                6=>"General · main points",
                _=>"Automatic · match the conversation"
            };
        }
        if(_step==5 && TourSummary.SelectedItem is SummaryOption option)
            TourDetail.Text=option.Choice is {} model
                ? (model.Fits(Notes.FreeGB()) ? "Likely to fit. " : "Memory may be tight. ")+model.Description+" "+
                    (Available(model.Name)!=null ? "Uses your installed model." : DownloadHint)
                : option.Excerpts ? "Selects timestamped quotes without a model." : "Only the transcript will be saved.";
    }

    private void TourFolder_Click(object sender,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.OpenFolderDialog{Title="Save new notes here",InitialDirectory=TourFolder.Text};
        if(picker.ShowDialog(this)!=true) return;
        try { LocalSummary.CheckPath(picker.FolderName,allowCloud:true); }
        catch(IOException ex) { TourNotice.Text=ex.Message; return; }
        TourFolder.Text=picker.FolderName;
    }

    private void UpdateTourShortcut()
    {
        if (_step is not (1 or 2) || Tour.Visibility != Visibility.Visible) return;
        bool meeting = _step == 2;
        var selected = meeting ? _settings.MeetingShortcut : _settings.Shortcut;
        var standard = meeting ? DictationShortcut.MeetingDefault : DictationShortcut.Default;
        var active = meeting ? _registeredMeeting : _registeredShortcut;
        TourKeys.Text = selected.Display();
        System.Windows.Automation.AutomationProperties.SetName(TourKeys, meeting ? "Meeting shortcut" : "Quick dictation shortcut");
        TourReset.Visibility = selected == standard && active != null ? Visibility.Collapsed : Visibility.Visible;
        TourReset.ToolTip = "Use " + standard.Display();
        TourKeyHint.Text = active == null ? "Click the field and press another combination."
            : "Choose Next to keep this shortcut, or click the field and press new keys.";
        TourKeyWarning.Visibility = active == null ? Visibility.Visible : Visibility.Collapsed;
        TourKeyWarning.Text = active == null ? "Shortcut unavailable. You can still record with the button." : "";
    }

    private void TourReset_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        if (_step is 1 or 2)
            AssignShortcut(_step == 2 ? DictationShortcut.MeetingDefault : DictationShortcut.Default);
    }

    internal void ShowStep(int step)
    {
        CancelShortcutChange();
        _step = step;
        TourScroll.ScrollToTop();
        TourShortcutPanel.Visibility = step is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTourShortcut();
        bool review=_reviewingPlan && step==6;
        StepText.Text = review?"Recommend for my PC":$"Step {step + 1} of 7";
        StepProgress.Visibility=review?Visibility.Hidden:Visibility.Visible;
        StepProgress.Value = step + 1;
        TourBack.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
        SkipTour.Content=_reviewingPlan?"Cancel":"Skip tour";
        SkipTour.Visibility = step == 6 && !_reviewingPlan ? Visibility.Collapsed : Visibility.Visible;
        TourAdvisor.Visibility=TourAsrOptions.Visibility=TourModel.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        TourNext.Content = step < 6 ? "Next" : "Apply & start";
        ShowTourLanguage();
        TourRecording.Visibility=step==3 ? Visibility.Visible : Visibility.Collapsed;
        TourStorage.Visibility=step==4 ? Visibility.Visible : Visibility.Collapsed;
        TourSummary.Visibility=step==5 ? Visibility.Visible : Visibility.Collapsed;
        TourStartup.Visibility=step==6 && !review ? Visibility.Visible : Visibility.Collapsed;
        (TourIcon.Text,TourTitle.Text,TourBody.Text,TourTip.Text,TourDetail.Text) = step switch
        {
            0 => ("\uE720","Your voice, processed on this PC",
                "Choose one model for dictation, live captions and meeting transcripts.",
                "Choose your speech model",
                "Get a suggestion or pick a model yourself. Change speakers and summaries in later steps."),
            1 => ("\uE765","Hold to talk, release to type",
                "Click where you want text. Hold the shortcut to see the recording indicator near your text box (changeable in Settings). Release to transcribe. If the app cannot paste safely, the text stays on your clipboard.",
                "Quick dictation · hold to speak",
                "Use Record here to copy without pasting. Change your keys later under Settings → Shortcuts."),
            2 => ("\uE720","Record a meeting",
                "Ask everyone first. Use the shortcut or the red button to record. A movable timer stays visible until you stop.",
                "Meeting · press to start or stop",
                "Press again or click Stop on the timer. Use headphones on calls. Import audio transcribes a saved file without recording."),
            3 => ("\uE720","Choose how to record",
                "Automatic, Meeting and General record the mic and PC. Automatic adapts notes to the transcript. Podcast captures PC sound, including notifications. Lecture, Interview and Personal notes use the mic.",
                "Your recording defaults",
                "Auto estimates speakers using an installed model or Fast. Detailed analyzes more audio and takes longer. Off skips labels. The first recording with analysis downloads 31–34 MiB."),
            4 => ("\uE8B7","Choose where files go",
                "Library searches the selected notes folder. Existing notes stay where they are. Speech, speaker and summary models move together with llama.cpp.",
                "Local folders",
                $"App data · {_data}\nSettings and temporary audio stay here."),
            5 => ("\uE8F1","Choose meeting summaries",
                "The app includes llama.cpp. Apply setup to download the selected model. Switching removes the previous model once the new one is ready.",
                "Balanced choice · "+(BalancedSummary()?.Name.Replace("llama.cpp · ","")??"Source excerpts"),""),
            _ => ("\uE713","Ready to start",
                "Launch at sign-in to keep shortcuts available. Closing the window leaves Whisper Windows in the tray. Choose Quit there to exit.",
                "Windows startup","Recording always requires a button or shortcut. Review speaker labels and action items in Library.")
        };
        if(review)
        {
            TourTitle.Text="Review your local setup";
            TourBody.Text="Apply to download missing models. Speaker detection files download on first use. Use Back to customize your choices.";
            TourTip.Text="Model storage";
            TourDetail.Text="Switching Whisper or AI models removes the previous model of that type. Source excerpts keep your installed summary model.";
            TourNext.Content="Apply setup";
        }
        TourOptions_Changed(this,null!);
        UpdateNotice();
        if(TourScroll.ActualHeight>610) TourNext.Focus();
        TourScroll.ScrollToTop();
    }

    private void TourBack_Click(object sender,RoutedEventArgs e) => ShowStep(Math.Max(0,_step-1));
    private void TourNext_Click(object sender,RoutedEventArgs e)
    {
        if (_step < 6) ShowStep(_step+1);
        else TourFinish_Click(sender,e);
    }

    private void TourFinish_Click(object sender,RoutedEventArgs e)
    {
        if(_setupCancel!=null) { _setupCancel.Cancel(); return; }
        if(sender==SkipTour && _reviewingPlan)
        {
            CancelShortcutChange();
            TourModel.SelectionChanged-=TourModelChanged;
            Tour.Visibility=Visibility.Collapsed;
            Shell.Visibility=Visibility.Visible;
            _reviewingPlan=false;
            ReviewPlan.Focus();
            return;
        }
        if(sender==SkipTour) { CloseTour(FirstSetup ? TourModel.SelectedItem as SpeechChoice : null); return; }
        if(_modelTask is { IsCompleted:false }) { TourNotice.Text="Finishing speech setup. Try again shortly."; return; }
        var choice=(SummaryOption)TourSummary.SelectedItem;
        _setupTask=Configure(TourModelsPath.Text,TourModel.SelectedItem as SpeechChoice,choice.Choice,choice.Excerpts,true);
    }

    private void CloseTour(SpeechChoice? speech)
    {
        CancelShortcutChange();
        TourModel.SelectionChanged -= TourModelChanged;
        Tour.Visibility = Visibility.Collapsed;
        Shell.Visibility = Visibility.Visible;
        _settings.TourSeen = true;
        SaveSettings();
        if (_modelTask == null || speech!=null) _modelTask = LoadModelAsync(speech);
        if (SettingsPage.IsVisible) ReplayTour.Focus();
        else HomeNavButton.Focus();
    }
}
