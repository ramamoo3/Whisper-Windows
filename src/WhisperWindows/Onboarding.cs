using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RadioButton = System.Windows.Controls.RadioButton;

namespace WhisperWindows;

public partial class MainWindow
{
    internal const int LanguageStep=0,CleanupStep=1,DictationStep=2,MeetingStep=3,ReadyStep=4;
    private int _step;
    private bool _openingTour;
    // The language was picked in the tour, not only carried over from a plan.
    private bool _toldLanguage;
    private SummaryOption? _tourPlainNotes;
    private bool FirstSetup => _modelTask == null && _settings.Speech == null;

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        CancelShortcutChange();
        OpenTour();
    }

    private const string OtherEuropean="european",AnyLanguage="auto";
    private static SpeechLocale[] TourLocales=>[..CohereOptions,
        new(OtherEuropean,"Another European language"),new(AnyLanguage,"Another language, or a mix")];
    private string TourCode=>TourLanguages.SelectedValue as string ?? AnyLanguage;
    private LanguageGroup TourGroup=>TourCode==OtherEuropean ? LanguageGroup.European : PcPlan.Group(TourCode);
    private int TourCleanupLevel=>TourCleanup.Children.OfType<RadioButton>().ToList().FindIndex(x=>x.IsChecked==true);

    internal static string TourLanguageFor(string? code)
    {
        code=code?.Trim().ToLowerInvariant();
        return NanoSpeaks(code) ? code! : PcPlan.Group(code)==LanguageGroup.European ? OtherEuropean : AnyLanguage;
    }

    internal void OpenTour()
    {
        _reviewingPlan=false;
        _tourLanguage=null;
        _toldLanguage=false;
        _openingTour=true;
        try
        {
            _overlay.HidePreviewIfActive();
            Shell.Visibility = Visibility.Collapsed;
            Tour.Visibility = Visibility.Visible;
            TourAdvanced.IsExpanded=false;
            TourLanguages.ItemsSource=TourLocales;
            TourLanguages.SelectedValue=FirstSetup ? TourLanguageFor(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) :
                PrimaryParakeet && PcPlan.Group(RecognitionLanguage)==LanguageGroup.Mixed ? OtherEuropean : TourLanguageFor(RecognitionLanguage);
            TourAsr.ItemsSource=MeetingAsr.ItemsSource;
            TourAsr.SelectedItem=MeetingAsr.SelectedItem;
            TourCohereLanguage.SelectedValue=_settings.CohereLanguage;
            TourTinyLanguage.SelectedValue=TinyLanguage;
            TourModel.SelectionChanged -= TourModelChanged;
            TourModel.ItemsSource = SpeechPicker.ItemsSource;
            TourModel.SelectedItem = SpeechPicker.SelectedItem;
            TourModel.SelectionChanged += TourModelChanged;
            TourNotes.ItemsSource=Notes.Templates;
            TourNotes.SelectedIndex=NoteStyle.SelectedIndex;
            TourVoice.ItemsSource=VoiceMode.ItemsSource;
            TourVoice.SelectedIndex=VoiceMode.SelectedIndex;
            TourPersist.IsChecked=_settings.Persist;
            TourFolder.Text=Folder;
            TourModelsPath.Text=Models;
            TourStartup.IsChecked=StartupCheckbox.IsChecked;
            ((RadioButton)TourCleanup.Children[_settings.CleanupLevel]).IsChecked=true;
            PopulateTourSummaries();
            TourReason.Text="These are your current choices.";
            if(FirstSetup) PickForThisPc();
        }
        finally { _openingTour=false; }
        ShowStep(LanguageStep);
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
            // A late GPU probe must never replace choices made in the tour.
            if(Tour.Visibility==Visibility.Visible && _setupCancel==null) ShowTourSummary();
        }
        catch(Exception) { }
    }

    // Choose the speech model for the selected language and this PC. Summaries,
    // speaker labels and folders keep their defaults unless they are changed.
    private void PickForThisPc()
    {
        var code=TourCode;
        bool exact=NanoSpeaks(code);
        if(exact) TourCohereLanguage.SelectedValue=code;
        if(TinySpeech.Supports(code)) TourTinyLanguage.SelectedValue=code;
        _tourLanguage=exact ? code : "auto";
        _toldLanguage=true;
        var plan=Suggest(TourGroup,Priority.Balanced,Snapshot(),Notes.FreeGB(),code);
        TourModel.SelectedItem=plan.Speech;
        TourReason.Text=plan.Blocker??plan.SpeechReason;
    }

    private void TourLanguage_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(_openingTour || TourLanguages.SelectedItem==null) return;
        var speech=TourModel.SelectedItem as SpeechChoice;
        if(FirstSetup || speech==null || !PcPlan.Supports(speech,TourGroup,TourCode)) PickForThisPc();
        else
        {
            bool exact=NanoSpeaks(TourCode);
            if(exact) TourCohereLanguage.SelectedValue=TourCode;
            if(TinySpeech.Supports(TourCode)) TourTinyLanguage.SelectedValue=TourCode;
            _tourLanguage=exact ? TourCode : "auto";
            _toldLanguage=true;
        }
        // Parakeet can't transcribe a language outside its European list.
        if((TourAsr.SelectedItem as MeetingChoice)?.Bundle==MeetingBundle.Parakeet && TourGroup==LanguageGroup.Mixed)
            TourAsr.SelectedIndex=0;
        ShowTourPick();
    }

    private void TourModelChanged(object sender, SelectionChangedEventArgs e)
    {
        TourReason.Text=(TourModel.SelectedItem as SpeechChoice)?.Detail??"";
        ShowTourPick();
    }

    private void ShowTourPick()
    {
        ShowTourLanguage();
        if(_openingTour) return;
        var speech=TourModel.SelectedItem as SpeechChoice;
        TourPick.Text=speech==null ? "Choose a speech model under Advanced choices." :
            $"Speech · {speech.Label.Split(" · ")[0]} · {TourDownload(speech)}";
        TourPickNotes.Text="Meeting notes · "+(TourSummary.SelectedItem as SummaryOption)?.Short;
        UpdateNotice();
    }

    private static string Size(long bytes)=>bytes>=1_000_000_000 ? $"{bytes/1e9:0.0} GB" : $"{bytes/1e6:0} MB";
    private string TourDownload(SpeechChoice speech)
    {
        var path=Path.Combine(TourModelsPath.Text,speech.Name);
        return File.Exists(path) || Directory.Exists(path) ? "already on this PC" : Size(speech.Bytes)+" download";
    }

    private void UpdateNotice()
    {
        if(_step!=ReadyStep)
        {
            TourNotice.Text=_step==LanguageStep && FirstSetup ? "Not sure? Choose Next. You can change everything later in Settings." :
                "You can change these choices later in Settings.";
            return;
        }
        var model=TourModel.SelectedItem as SpeechChoice;
        string preferred=_tourLanguage??_settings.Language??"auto";
        string nano=TourCohereLanguage.SelectedValue as string ?? "en";
        string primary=model?.Bundle==MeetingBundle.Cohere ? nano :
            model?.Bundle==MeetingBundle.Tiny ? TourTinyLanguage.SelectedValue as string ?? "en" : model?.Bundle!=null ? "auto" :
            SpeechLanguage.Resolve(model?.Name,preferred);
        var meeting=(TourAsr.SelectedItem as MeetingChoice)?.Bundle;
        string language=meeting==MeetingBundle.Parakeet ? "" : " · "+SpeechLanguage.Label(meeting==MeetingBundle.Cohere ? nano : preferred);
        string level=(string)((RadioButton)TourCleanup.Children[Math.Max(0,TourCleanupLevel)]).Content;
        TourNotice.Text=$"Speech · {model?.Label} · {SpeechLanguage.Label(primary)}\n"+
            (meeting==null ? "" : $"Meetings · {TourAsr.SelectedItem}{language}\n")+
            $"Notes · {TourSummary.SelectedItem} · Speaker labels {TourVoice.SelectedItem}\nText cleanup · {level}";
    }

    private sealed record SummaryOption(string Label,Notes.Choice? Choice=null,bool Excerpts=false)
    {
        internal string Short=>Excerpts ? "Key quotes from the transcript, no AI" : Choice==null ? "Transcript only" : Label;
        public override string ToString()=>Label;
    }

    private SummaryOption[] SummaryOptions() =>
    [
        new("Transcript only"),
        new("Source excerpts · no AI download",null,true),
        ..LocalSummary.Offered(_installed).OrderBy(m=>m.Tier switch {"Light"=>0,"Mid"=>1,"Powerful"=>2,_=>3})
            .Select(m=>new SummaryOption(m.CatalogLabel.Replace("llama.cpp · ","")+(m==_installed?" · installed":""),m))
    ];

    private void PopulateTourSummaries()
    {
        var choice=_settings.Excerpts ? null : _installed;
        var options=SummaryOptions();
        TourSummary.Items.Clear();
        foreach(var option in options) TourSummary.Items.Add(option);
        _tourPlainNotes=options.First(o=>o.Choice==null && o.Excerpts==(_settings.Excerpts || choice!=null));
        TourSummary.SelectedItem=options.FirstOrDefault(o=>o.Choice==choice && o.Excerpts==_settings.Excerpts) ?? _tourPlainNotes;
    }

    private void TourSummary_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(TourSummary.SelectedItem is SummaryOption {Choice:null} plain) _tourPlainNotes=plain;
        ShowTourSummary();
        ShowTourPick();
    }

    private void ShowTourSummary()
    {
        if(TourSummary.SelectedItem is not SummaryOption option) return;
        TourSummaryHint.Text=option.Choice is {} model
            ? (model.Fits(Notes.FreeGB()) ? "Likely to fit. " : "Memory may be tight. ")+model.Description+" "+
                (Available(model.Name)!=null ? "Uses your installed model." : DownloadHint)
            : option.Excerpts ? "Selects timestamped quotes without a model." : "Only the transcript will be saved.";
        var offer=option.Choice??_installed??SuggestedSummary();
        TourAi.Tag=offer;
        TourAi.IsChecked=option.Choice!=null;
        TourAiPanel.Visibility=_step==MeetingStep && offer!=null ? Visibility.Visible : Visibility.Collapsed;
        if(offer==null) return;
        TourAiHint.Text=$"{offer.Name.Replace("llama.cpp · ","")} · "+
            (Available(offer.Name)!=null ? "already on this PC" : Size(offer.Size)+" download")+
            (SummaryDevice is {Dedicated:true} ? "." : ". Can take several minutes without a graphics card.")+
            (option.Choice==null && _tourPlainNotes is {Excerpts:true} ? " Without it, notes show key quotes from the transcript." : "");
    }

    private void TourAi_Click(object sender,RoutedEventArgs e)
    {
        bool write=TourAi.IsChecked==true;
        var offer=TourAi.Tag as Notes.Choice;
        TourSummary.SelectedItem=write ? TourSummary.Items.Cast<SummaryOption>().FirstOrDefault(o=>o.Choice==offer) : _tourPlainNotes;
    }

    private void TourNotes_Changed(object sender,SelectionChangedEventArgs e)=>
        TourSources.Text=TourNotes.SelectedIndex<0 ? "Choose a preset to record." : SourceLabel(TourNotes.SelectedIndex);

    internal const string CleanupSample="Um, I, I can meet on Tuesday, sorry, no, Friday.";
    private void TourCleanup_Changed(object sender,RoutedEventArgs e)
    {
        int level=TourCleanup.Children.IndexOf((RadioButton)sender);
        if(level<0) return;
        TourSaid.Text=CleanupSample;
        TourCleaned.Text=TextRules.Cleanup(CleanupSample,level,"en");
        TourCleanupHint.Text=CleanupAdvice(level);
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
        if (_step is not (DictationStep or MeetingStep) || Tour.Visibility != Visibility.Visible) return;
        bool meeting = _step == MeetingStep;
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
        if (_step is DictationStep or MeetingStep)
            AssignShortcut(_step == MeetingStep ? DictationShortcut.MeetingDefault : DictationShortcut.Default);
    }

    internal void ShowStep(int step)
    {
        static Visibility On(bool shown)=>shown ? Visibility.Visible : Visibility.Collapsed;
        CancelShortcutChange();
        _step = step;
        bool review=_reviewingPlan && step==ReadyStep;
        TourShortcutPanel.Visibility=On(step is DictationStep or MeetingStep);
        UpdateTourShortcut();
        StepText.Text = review?"Recommend for my PC":$"Step {step + 1} of {ReadyStep + 1}";
        StepProgress.Visibility=review?Visibility.Hidden:Visibility.Visible;
        StepProgress.Maximum=ReadyStep+1;
        StepProgress.Value=step+1;
        TourBack.Visibility=On(step!=LanguageStep);
        SkipTour.Content=_reviewingPlan?"Cancel":"Skip tour";
        SkipTour.Visibility=On(step!=ReadyStep || _reviewingPlan);
        TourNext.Content=review ? "Apply setup" : step==ReadyStep ? "Apply & start" : "Next";
        TourAdvisor.Visibility=TourAdvanced.Visibility=On(step==LanguageStep);
        TourCleanupPanel.Visibility=On(step==CleanupStep);
        TourStartup.Visibility=On(step==ReadyStep && !review);
        bool download=TourModel.SelectedItem is SpeechChoice speech && TourDownload(speech)!="already on this PC";
        (TourIcon.Text,TourTitle.Text,TourBody.Text,TourTip.Text,TourDetail.Text) = step switch
        {
            LanguageStep => ("\uE720","Let’s get you set up",
                "Choose the language you speak. Whisper Windows picks settings that suit this PC. Your voice is processed here, not online.",
                "I mostly speak",""),
            CleanupStep => ("\uE8D2","Tidy up your words",
                "Choose how much to clean up in dictation and meetings. Light suits most people.",
                "Cleaning level",""),
            DictationStep => ("\uE765","Hold to talk, release to type",
                "Click where you want text. Hold the shortcut, speak, then let go. Your words appear where you clicked.",
                "Dictation shortcut",
                "A small bar shows when it’s listening. If your words don’t appear, press Ctrl + V to paste them."),
            MeetingStep => ("\uE716","Record a meeting",
                "Press the shortcut to start, and again to stop. Your transcript is saved in Library. Ask everyone before you record.",
                "Meeting shortcut",
                _settings.AutoCutoffMinutes is >0 and var limit ?
                    $"Recording stops and saves after {CutoffLabel(limit)}. Change this limit in Settings → Meetings & memos." :
                    "Use headphones on calls to prevent echo."),
            _ => ("\uE713","You’re ready",
                download ? "Choose Apply & start to download your speech model once. After that, it works offline." :
                    "Choose Apply & start to save your choices.",
                "Windows startup",
                "Closing the window keeps the app running near the clock, so your shortcuts still work. To exit, right-click its icon and choose Quit.")
        };
        if(review)
        {
            TourTitle.Text="Review your local setup";
            TourBody.Text="Apply to download missing models. Speaker detection files download on first use. Use Back to customize your choices.";
            TourTip.Text="Model storage";
            TourDetail.Text="Switching Whisper or AI models removes the previous model of that type. Source excerpts keep your installed summary model.";
        }
        TourDetail.Visibility=On(TourDetail.Text.Length>0);
        ShowTourSummary();
        ShowTourPick();
        if(TourScroll.ActualHeight>610) TourNext.Focus();
        TourScroll.ScrollToTop();
    }

    private void TourBack_Click(object sender,RoutedEventArgs e) => ShowStep(Math.Max(0,_step-1));
    private void TourNext_Click(object sender,RoutedEventArgs e)
    {
        if (_step < ReadyStep) ShowStep(_step+1);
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
        if(sender==SkipTour)
        {
            var picked=FirstSetup ? TourModel.SelectedItem as SpeechChoice : null;
            if(picked!=null) { SaveTourLanguage(picked); RefreshMeetingAsr(); }
            CloseTour(picked);
            return;
        }
        if(_modelTask is { IsCompleted:false }) { TourNotice.Text="Finishing speech setup. Try again shortly."; return; }
        var choice=(SummaryOption)TourSummary.SelectedItem;
        _setupTask=Configure(TourModelsPath.Text,TourModel.SelectedItem as SpeechChoice,choice.Choice,choice.Excerpts,true);
    }

    private void SaveTourLanguage(SpeechChoice? speech)
    {
        if(TourUsesNano && TourCohereLanguage.SelectedValue is string nano) _settings.CohereLanguage=nano;
        if(TourUsesTiny && TourTinyLanguage.SelectedValue is string tiny) _settings.TinyLanguage=tiny;
        // Parakeet, Nano and TinyASR don't use the other setting. A reviewed plan keeps
        // the saved choice for when the user switches back to another model.
        if(_tourLanguage!=null && (_toldLanguage || speech?.Bundle==null)) _settings.Language=_tourLanguage;
        if(_toldLanguage) PlanLanguage.SelectedIndex=(int)TourGroup;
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
