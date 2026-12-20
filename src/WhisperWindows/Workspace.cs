using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Media = System.Windows.Media;

namespace WhisperWindows;

public partial class MainWindow
{
    private string Folder => _settings.Folder ?? Path.Combine(_data,"Notes");
    private CancellationTokenSource? _search;
    private string PrivateReady => $"Active · {_settings.Summary}";

    private void NoteToolbar_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        var width=e.NewSize.Width;
        NoteToolbar.Tag=width<860 ? "Compact" : "Full";
        LibraryPersist.Content=width<860 ? "Auto-save" : "Auto-save new dictations";
        NotesFolderButton.Content=width<610 ? "Folder" : width<660 ? "Open folder" : "Open notes folder";
        ReviewSpeakers.Content=width<610 ? "Speakers" : "Edit speakers";
    }

    private void InitNotes()
    {
        FolderLabel.Text = Folder;
        ModelsPath.Text = Models;
        DataPath.Text = _data;
        PrivatePath.Text="Private summary downloads · "+ActiveRoot;
        AudioPath.Text = Path.Combine(_data,"Temp");
        UpdateStorageHint();
        InitTextOptions();
        HardwareGuide.IsExpanded=false;
        ShowHardwareGuide();
        SpeechPicker.ItemsSource = SpeechChoice.All;
        SpeechPicker.SelectedItem = SpeechChoice.Find(_settings.Speech);
        InitSummaries();
    }

    private TaskCompletionSource<bool>? _answer;
    internal async Task<bool> ConfirmAsync(string title,string message,string action)
    {
        if(_answer!=null || _closing) return false;
        var previous=System.Windows.Input.Keyboard.FocusedElement;
        _answer=new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConfirmTitle.Text=title;
        ConfirmDetails.Text=message;
        ConfirmAccept.Content=action;
        ConfirmAccept.SetResourceReference(ForegroundProperty,action=="Delete" ? "DeleteInk" : "TextFillColorPrimaryBrush");
        Shell.IsEnabled=false;
        Confirmation.Visibility=Visibility.Visible;
        ConfirmCancel.Focus();
        try { return await _answer.Task; }
        finally
        {
            Confirmation.Visibility=Visibility.Collapsed;
            ConfirmDetails.Text="";
            Shell.IsEnabled=true;
            _answer=null;
            if(!_closing && previous is UIElement { IsVisible:true } control) control.Focus();
        }
    }

    private void ConfirmCancel_Click(object sender,RoutedEventArgs e)=>_answer?.TrySetResult(false);
    private void ConfirmAccept_Click(object sender,RoutedEventArgs e)=>_answer?.TrySetResult(true);

    private void Help_Click(object sender,RoutedEventArgs e)
    {
        var tip=sender==AnalysisHelp ? AnalysisTip : VoiceTip;
        var message=((Button)sender).Tag.ToString();
        tip.Visibility=tip.Text==message && tip.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        tip.Text=message;
        if(tip.Visibility==Visibility.Visible) tip.BringIntoView();
    }

    private void Preferences_Click(object sender,RoutedEventArgs e)
    {
        _settings.SpokenLists=SpokenLists.IsChecked==true;
        _settings.SmartFormat=SmartFormat.IsChecked==true;
        _settings.SmartEdit=SmartEdit.IsChecked==true;
        _settings.Persist = (sender == LibraryPersist ? LibraryPersist : Persist).IsChecked == true;
        LibraryPersist.IsChecked = Persist.IsChecked = _settings.Persist;
        UpdateStorageHint();
        if (!SaveSettings() && sender == LibraryPersist)
            LibraryStatus.Text = "Auto-save preference changed for this session only.";
    }

    private void ApplyAppearance(string value)
    {
        if (_layoutOnly) return;
#pragma warning disable WPF0001
        System.Windows.Application.Current.ThemeMode = value switch
        {
            "Light" => System.Windows.ThemeMode.Light, "Dark" => System.Windows.ThemeMode.Dark,
            _ => System.Windows.ThemeMode.System
        };
#pragma warning restore WPF0001
    }

    private void ApplyGlass()
    {
        var dark = TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush ink && ink.Color.R > 128;
        bool themed=ApplyPalette(!dark);
        if (_windowSource?.CompositionTarget is not { } target) return;
        var glass = OverlayBackdrop.ApplyWindow(_windowSource.Handle,dark);
        if (SystemParameters.HighContrast)
        {
            NavigationTint.Background = ContentSurface.Background = System.Windows.SystemColors.WindowBrush;
        }
        else if(!themed)
        {
            NavigationTint.Background = new Media.SolidColorBrush(dark
                ? Media.Color.FromArgb(100, 26, 34, 48) : Media.Color.FromArgb(124, 249, 251, 255));
            ContentSurface.Background = new Media.SolidColorBrush(dark
                ? Media.Color.FromRgb(23, 25, 31) : Media.Color.FromRgb(235, 238, 243));
        }
        if (glass)
        {
            Background = System.Windows.Media.Brushes.Transparent;
            target.BackgroundColor = System.Windows.Media.Colors.Transparent;
        }
        else
        {
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
            target.BackgroundColor = dark ? System.Windows.Media.Color.FromRgb(32,32,32)
                : System.Windows.Media.Color.FromRgb(245,245,245);
        }
    }

    private void SectionPicker_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(sender is not System.Windows.Controls.ComboBox {SelectedIndex: >0} picker) return;
        var target=picker.SelectedIndex switch
        {
            2=>InputSection, 3=>SpeechSection, 4=>DeviceSection, 5=>CleanupSection,
            6=>MeetingSection, 7=>StorageSection, 8=>BackupSection, _=>null
        };
        picker.SelectedIndex=0;
        double offset=target==null ? 0 : target.TranslatePoint(new System.Windows.Point(),SettingsPage).Y+SettingsPage.VerticalOffset-16;
        SettingsPage.ScrollToVerticalOffset(Math.Max(0,offset));
    }

    private void Switch_Click(object sender,RoutedEventArgs e)
    {
        if(_speechDownload!=null) { _speechDownload.Cancel(); return; }
        if (_state is State.Ready or State.SetupError && SpeechPicker.SelectedItem is SpeechChoice model)
            _modelTask = LoadModelAsync(model);
    }

    private void InitSummaries()
    {
        _installed=LocalSummary.Owned(ActiveRoot,_settings.ManagedId,_settings.Summary,true) ? Notes.Known(_settings.Summary) : null;
        Suggestions.ItemsSource=SummaryOptions();
        SelectActiveOption();
    }

    private void SelectActiveOption()
    {
        var options=Suggestions.Items.Cast<SummaryOption>();
        Suggestions.SelectedItem=options.First(x=>x.Choice==_installed && x.Excerpts==(_installed==null && _settings.Excerpts));
        Advice.Text=_installed!=null ? PrivateReady : _settings.Excerpts ? "Active · Source excerpts" :
            _settings.Summary!=null ? "Choose a new local model below." : "Active · Transcript only";
        ShowSuggestion();
    }

    private void Suggestion_Changed(object sender,SelectionChangedEventArgs e) => ShowSuggestion();

    private bool DifferentSummary => Suggestions.SelectedItem is SummaryOption choice &&
        (choice.Choice!=_installed || choice.Excerpts!=_settings.Excerpts);

    private void ShowSuggestion()
    {
        if (_setupCancel!=null || Suggestions.SelectedItem is not SummaryOption option) return;
        var model=option.Choice;
        GetSummary.Content=!DifferentSummary ? "In use" : model!=null ? "Download & use" : "Apply";
        GetSummary.IsEnabled=DifferentSummary && _state is State.Ready or State.SetupError;
        var free=Notes.FreeGB();
        SuggestionDetail.Text=model==null ? (option.Excerpts ? "Save timestamped quotes without AI." : "Save only the transcript.") :
            $"{model.Description} {(model.Fits(free)?"Likely to fit":"Low memory")} · {model.EstimatedGB:0.0} GB estimated, {free:0.0} GB available.";
        InstallHint.ToolTip=DownloadHint;
        InstallHint.Text=DifferentSummary && _installed!=null ? "Applying this choice removes the previous summary model after setup succeeds." :
            model==null ? (LocalSummary.Recommended(free,GpuCapacity).Fits(free)
                ? "Suggested · "+LocalSummary.Recommended(free,GpuCapacity).Name : "Low memory · Try source excerpts") : "";
    }

    internal static string AsrRecommendation(ulong gpu,double ram)=>gpu>=6_000_000_000 && ram>=6
        ? "Qwen3-ASR is a good fit for the selected GPU."
        : ram>=16 ? "Qwen3-ASR can run on CPU with slower transcription." : "Try Parakeet for European languages or Whisper for wider coverage.";

    private string AsrAdvice(int choice)
    {
        string detail=choice switch {
            1=>"25 European languages · CPU · 698 MB.",
            2=>"30 languages + 22 Chinese dialects · strong accent coverage · 2.8 GB download · 4–5 GB VRAM recommended.",
            _=>"One speech model handles all three tasks."
        };
        if(choice==0) return detail;
        if(choice==1 && PrimaryParakeet) return "Parakeet already handles dictation and captions. One copy is loaded.";
        return detail+(choice==2 ? " "+AsrRecommendation(GpuCapacity,Notes.FreeGB()) : " Only one speech model runs at a time.");
    }

    private SpeechDevice? _setupDevice;
    private SpeechDevice? SummaryDevice => _activeSpeech ?? _setupDevice;
    private ulong GpuCapacity => SummaryDevice?.CurrentBudget() ?? 0;
    private string SummaryBackend => SummaryDevice is {Index:>=0} active ? active.Backend : "none";

    private void Browse_Click(object sender,RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFolderDialog {Title="Save new meeting notes and dictations here",InitialDirectory=Folder};
        if (picker.ShowDialog(this) != true) return;
        _search?.Cancel();
        var old=_settings.Folder;
        _settings.Folder=picker.FolderName;
        if(!SaveSettings()) { _settings.Folder=old; StorageError.Text="Could not save the new folder."; return; }
        FolderLabel.Text=Folder;
        StorageError.Text="New recordings will use this folder. Existing notes stay where they are.";
        CloseReview();
        ClearPreview();
        Files.ItemsSource = null;
    }

    private void UpdateStorageHint() => StorageHint.Text = _settings.Persist
        ? "New dictations and meeting notes are saved here as Markdown files."
        : "Quick dictations stay in this session. Choose Save in History to keep one.";

    private void OpenNotes_Click(object sender,RoutedEventArgs e) => OpenStorageFolder(Folder, LibraryStatus);

    private void Storage_Click(object sender,RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) OpenStorageFolder(path, StorageError);
    }

    private static async void OpenStorageFolder(string path,System.Windows.Controls.TextBlock status)
    {
        status.Text = "";
        try
        {
            await Task.Run(() =>
            {
                if (!Path.IsPathFullyQualified(path)) throw new IOException("Choose a valid folder first.");
                Directory.CreateDirectory(path);
                using var folder = Process.Start(new ProcessStartInfo(path) {UseShellExecute=true});
            });
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private async Task SaveDictation(Dictation item,CancellationToken token)
    {
        var folder = Folder;
        await Task.Run(() => item.WriteAsync(folder,token),token);
    }

    private async void SaveRecent_Click(object sender,RoutedEventArgs e)
    {
        if (_closing || _deleting || sender is not Button button) return;
        var item = sender == SaveSession ? (Files.SelectedItem as Entry)?.Session : button.DataContext as Dictation;
        if (item == null || item.Saved || !_saving.Add(item.Id)) return;
        button.IsEnabled = false;
        try
        {
            await SaveDictation(item,_shutdown.Token);
            int index = _history.IndexOf(item);
            if (index >= 0) _history[index] = item with { Saved = true };
            if (!_closing) UpdateHistory();
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex)
        {
            var error = "Could not save dictation. " + ex.Message;
            if (LibraryPage.IsVisible) LibraryStatus.Text = error;
            else StatusDetail.Text = error;
        }
        finally
        {
            _saving.Remove(item.Id);
            if (sender == SaveSession || _history.Contains(item)) button.IsEnabled = true;
        }
    }

    private string? _copyText;
    private async void CopyHistory_Click(object sender,RoutedEventArgs e)
    {
        if(_copyText is not string text || _closing) return;
        var copied=await TryCopyAsync(text,CancellationToken.None);
        if(ReferenceEquals(_copyText,text))
            LibraryStatus.Text=copied ? "Dictation copied." : "Could not confirm the copy. Try again.";
    }

    private void Library_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        HomePage.Visibility = SettingsPage.Visibility = Visibility.Collapsed;
        DictionaryPage.Visibility=KeysPage.Visibility=DocsPage.Visibility=AnalyticsPage.Visibility=Visibility.Collapsed;
        bool history=sender==HistoryNav;
        _search?.Cancel();
        Files.ItemsSource=null;
        ClearPreview();
        LibraryStatus.Text="";
        LibraryResults.Visibility=LibraryEmpty.Visibility=Visibility.Collapsed;
        LibraryPersist.Visibility=history ? Visibility.Visible : Visibility.Collapsed;
        EmptyAction.Content=history ? "View recent dictations" : "Go to Record";
        Query.ToolTip=history ? "Search dictations" : "Search meeting notes";
        System.Windows.Automation.AutomationProperties.SetName(Files,history ? "Dictations" : "Meeting notes");
        Query.Clear();
        LibraryPage.Visibility = Visibility.Visible;
        PageTitle.Text = history ? "History" : "Library";
        Search();
        Query.Focus();
    }

    private readonly HashSet<Guid> _saving = [];
    internal sealed record Entry(string Path,string Title,bool Meeting,Dictation? Session=null)
    {
        public string Kind => Meeting ? "Meeting" : "Quick dictation";
        public string Glyph => Meeting ? "\uE716" : "\uE720";
        public string Storage => "Session only";
        public Visibility SessionVisibility => Session == null ? Visibility.Collapsed : Visibility.Visible;
        public string DateLabel => DateTime.TryParseExact(Title[(Title.IndexOf(' ')+1)..], "yyyy-MM-dd HH-mm-ss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
            ? $"{time:MMM d} · {time:t}" : Title;
    }

    internal static List<Entry> LibraryEntries(string folder,Dictation[] session,string query,bool history,CancellationToken token)
    {
        var result = new List<Entry>();
        if (history)
            foreach (var item in session.Where(d=>!d.Saved))
            {
                var title = $"Dictation {item.Recorded:yyyy-MM-dd HH-mm-ss}";
                if (title.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                    item.Transcript.Contains(query,StringComparison.OrdinalIgnoreCase))
                    result.Add(new Entry(Path.Combine(folder,item.FileName),title,false,item));
            }
        var pendingPaths = result.Select(e=>e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
        {
            foreach (var path in Directory.EnumerateFiles(folder,"Whisper *.md"))
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetFileNameWithoutExtension(path);
                var split = name.LastIndexOf(' ');
                if (split <= 8 || !Guid.TryParseExact(name[(split+1)..],"N",out _)) continue;
                var title = name[8..split];
                bool meeting = title.StartsWith("Meeting ",StringComparison.Ordinal);
                if (history ? !title.StartsWith("Dictation ",StringComparison.Ordinal) : !meeting) continue;
                if (pendingPaths.Contains(path)) continue;
                if (!title.Contains(query,StringComparison.OrdinalIgnoreCase) &&
                    !File.ReadLines(path).Any(line =>
                    {
                        token.ThrowIfCancellationRequested();
                        return line.Contains(query,StringComparison.OrdinalIgnoreCase);
                    })) continue;
                result.Add(new Entry(path,title,meeting));
            }
        }
        return result.OrderByDescending(x=>x.Title[(x.Title.IndexOf(' ')+1)..],StringComparer.Ordinal).ToList();
    }

    private void Refresh_Click(object sender,RoutedEventArgs e) => Search();
    private void Search_Changed(object sender,TextChangedEventArgs e) => Search();
    private async void Search()
    {
        if (_deleting) return;
        _search?.Cancel();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _search = pending;
        var token = pending.Token;
        var folder = Folder;
        var query = Query.Text.Trim();
        try
        {
            await Task.Delay(200,token);
            var session = _history.ToArray();
            bool history=HistoryNav.IsChecked==true;
            var entries = await Task.Run(() => LibraryEntries(folder,session,query,history,token),token);
            token.ThrowIfCancellationRequested();
            var selected = (Files.SelectedItem as Entry)?.Path;
            Files.ItemsSource = entries;
            LibraryResults.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            LibraryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            string kind=history ? "dictation" : "meeting";
            EmptyTitle.Text=query.Length==0 ? $"No {kind}s yet" : $"No matching {kind}s";
            EmptyHelp.Text=query.Length>0 ? "Try another search." : history
                ? "Find saved dictations and the last 50 from this session. Enable auto-save to keep new ones after quitting."
                : "Record a meeting or import audio to see its transcript and notes here.";
            LibraryStatus.Text=entries.Count switch { 0=>"", 1=>$"1 {kind}", _=>$"{entries.Count} {kind}s · newest first" };
            if (entries.Any(e=>e.Session!=null)) LibraryStatus.Text += " · Save session items before quitting.";
            if (entries.Count > 0) Files.SelectedIndex = Math.Max(0,entries.FindIndex(entry=>entry.Path==selected));
            else ClearPreview();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
        finally { if (_search == pending) _search = null; }
    }

    private async void File_Selected(object sender,SelectionChangedEventArgs e)
    {
        CloseReview();
        Teach.Visibility=CopyHistory.Visibility=Visibility.Collapsed;
        _copyText=null;
        ClearPreview();
        UpdateControls();
        SaveSession.Visibility = Files.SelectedItems.Count==1 && Files.SelectedItem is Entry {Session: not null} ? Visibility.Visible : Visibility.Collapsed;
        if (Files.SelectedItems.Count>1)
        {
            ShowNote($"{Files.SelectedItems.Count} notes selected. Choose Delete to remove them, or select one to read it.",false);
            return;
        }
        if (Files.SelectedItem is not Entry item) return;
        if (item.Session != null)
        {
            ShowNote(item.Session.Transcript,false);
            _copyText=item.Session.Transcript;
            Teach.Visibility=CopyHistory.Visibility=Visibility.Visible;
            return;
        }
        try
        {
            var text = await File.ReadAllTextAsync(item.Path,_shutdown.Token);
            if (Files.SelectedItems.Count==1 && ReferenceEquals(Files.SelectedItem,item))
            {
                ShowNote(text,item.Meeting);
                if(!item.Meeting) { _copyText=text; Teach.Visibility=CopyHistory.Visibility=Visibility.Visible; }
            }
        }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
    }
}
