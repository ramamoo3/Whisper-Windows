using System.Collections.Concurrent;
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
    private CancellationTokenSource? _previewLoad;
    private readonly List<Task> _saveTasks = [];
    private string PrivateReady => $"Active · {_settings.Summary}";

    private void NoteToolbar_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        var width=e.NewSize.Width;
        NoteToolbar.Tag=width<860 ? "Compact" : "Full";
        LibraryPersist.Content=width<860 ? "Auto-save" : "Auto-save new dictations";
        NotesFolderButton.Content=width<610 ? "Folder" : width<660 ? "Open folder" : "Open notes folder";
    }

    private void LibraryMore_Click(object sender,RoutedEventArgs e)
    {
        var menu=LibraryMore.ContextMenu;
        menu.PlacementTarget=LibraryMore;
        // Line up the right edges so the menu stays inside the window.
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Custom;
        menu.CustomPopupPlacementCallback=(popup,button,_)=>
            [new(new System.Windows.Point(button.Width-popup.Width,button.Height),System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        menu.IsOpen=true;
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
        Theme.ItemsSource = new[] { "System","Light","Dark" };
        Theme.SelectedItem = _settings.Appearance;
        HardwareGuide.IsExpanded=false;
        ShowHardwareGuide();
        SpeechPicker.ItemsSource = SpeechChoice.All;
        SpeechPicker.SelectedItem = SpeechChoice.Find(_settings.Speech);
        InitSummaries();
    }

    private TaskCompletionSource<bool>? _answer;
    internal void ShowConfirmation(string title,string message,string action,string? input,bool multiline,double height)
    {
        ConfirmTitle.Text=title;
        ConfirmDetails.Text=message;
        if(input!=null)
        {
            ConfirmBox.MaxWidth=multiline?620:440;
            ConfirmInput.AcceptsReturn=multiline;
            ConfirmInput.MaxLength=multiline?0:72;
            ConfirmInput.Height=multiline?Math.Clamp(height-275,120,380):36;
            ConfirmInput.VerticalContentAlignment=multiline?VerticalAlignment.Top:VerticalAlignment.Center;
            ConfirmInput.Text=input;
            ConfirmInput.Visibility=Visibility.Visible;
        }
        ConfirmAccept.Content=action;
        ConfirmAccept.SetResourceReference(ForegroundProperty,action=="Delete" ? "DeleteInk" : "TextFillColorPrimaryBrush");
        Shell.IsEnabled=false;
        Confirmation.Visibility=Visibility.Visible;
    }

    internal void HideConfirmation()
    {
        Confirmation.Visibility=Visibility.Collapsed;
        ConfirmBox.MaxWidth=440;
        ConfirmInput.Visibility=Visibility.Collapsed;
        ConfirmInput.Text="";
        ConfirmDetails.Text="";
        Shell.IsEnabled=true;
    }

    internal async Task<bool> ConfirmAsync(string title,string message,string action,string? input=null,Action<string>? accepted=null,bool multiline=false,string cancel="Cancel")
    {
        if(_answer!=null || _closing) return false;
        var previous=System.Windows.Input.Keyboard.FocusedElement;
        _answer=new(TaskCreationOptions.RunContinuationsAsynchronously);
        ShowConfirmation(title,message,action,input,multiline,ActualHeight);
        ConfirmCancel.Content=cancel;
        if(input==null) ConfirmCancel.Focus();
        else { ConfirmInput.Focus(); if(!multiline) ConfirmInput.SelectAll(); }
        try
        {
            var ok=await _answer.Task;
            if(ok && input!=null) accepted?.Invoke(ConfirmInput.Text.Trim());
            return ok;
        }
        finally
        {
            HideConfirmation();
            ConfirmCancel.Content="Cancel";
            _answer=null;
            if(!_closing && previous is UIElement { IsVisible:true } control) control.Focus();
        }
    }

    private void ConfirmCancel_Click(object sender,RoutedEventArgs e)=>_answer?.TrySetResult(false);
    private void ConfirmAccept_Click(object sender,RoutedEventArgs e)=>_answer?.TrySetResult(true);

    private void Help_Click(object sender,RoutedEventArgs e)
    {
        bool show=AnalysisTip.Visibility!=Visibility.Visible;
        AnalysisTip.Text=AnalysisHelp.Tag.ToString();
        AnalysisTip.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
        if(show) AnalysisTip.BringIntoView();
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

    private void Theme_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_layoutOnly || Theme.SelectedItem is not string value) return;
#pragma warning disable WPF0001
        System.Windows.Application.Current.ThemeMode = value switch
        {
            "Light" => System.Windows.ThemeMode.Light, "Dark" => System.Windows.ThemeMode.Dark,
            _ => System.Windows.ThemeMode.System
        };
#pragma warning restore WPF0001
        ApplyGlass();
        if (_settings.Appearance == value) return;
        _settings.Appearance = value;
        SaveSettings();
    }

    private void ApplyGlass()
    {
        var dark = TryFindResource("TextFillColorPrimaryBrush") is Media.SolidColorBrush ink && ink.Color.R > 128;
        bool themed=ApplyPalette(!dark);
        ApplyOverlaySettings();
        if (_windowSource?.CompositionTarget is not { } target) return;
        var glass = OverlayBackdrop.ApplyWindow(_windowSource.Handle,dark);
        if (SystemParameters.HighContrast)
        {
            NavigationTint.Background = ContentSurface.Background = System.Windows.SystemColors.WindowBrush;
        }
        else if(!themed)
        {
            var nav = new Media.SolidColorBrush(dark
                ? Media.Color.FromArgb(148, 22, 26, 36) : Media.Color.FromArgb(164, 248, 250, 254));
            nav.Freeze();
            var contentBg = new Media.SolidColorBrush(dark
                ? Media.Color.FromArgb(208, 21, 23, 29) : Media.Color.FromArgb(216, 244, 246, 250));
            contentBg.Freeze();
            NavigationTint.Background = nav;
            ContentSurface.Background = contentBg;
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

    private (Button Link,StackPanel Panel)[] SettingGroups=>[
        (GoSpeechPanel,SpeechPanel),(GoMeetingPanel,MeetingPanel),(GoDictationPanel,DictationPanel),(GoPerformancePanel,PerformancePanel),
        (GoPrivacyPanel,PrivacyPanel),(GoStoragePanel,StoragePanel),(GoAppearancePanel,AppearancePanel),(GoGeneralPanel,GeneralPanel)];
    private Button? _previousSetting;
    private Dictionary<Button,string>? _settingLabels;

    // People search for the words they saw on screen. Collect those labels so
    // that a new or renamed setting is always found.
    private static IEnumerable<string> VisibleLabels(DependencyObject parent)
    {
        foreach(var item in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if(item is ContentControl {Content:string text} and not Button and not ComboBoxItem) yield return text;
            else if(item is TextBlock {Text:{Length:>0} heading} block && block.FontWeight==FontWeights.SemiBold && heading.Length<=48)
                yield return heading;
            foreach(var label in VisibleLabels(item)) yield return label;
        }
    }

    private void SettingsLink_Click(object sender,RoutedEventArgs e)=>OpenSettingsGroup((Button)sender);

    internal void OpenSettingsGroup(Button? link=null)
    {
        foreach(var row in SettingGroups)
            row.Panel.Visibility=row.Link==link ? Visibility.Visible : Visibility.Collapsed;
        SettingsIndex.Visibility=FindSettings.Visibility=link==null?Visibility.Visible:Visibility.Collapsed;
        BackSettings.Visibility=SettingsHeading.Visibility=link==null?Visibility.Collapsed:Visibility.Visible;
        SettingsHeading.Text=link?.Content?.ToString()??"";
        if(link!=null) _previousSetting=link;
        if(link==GoPrivacyPanel) UsageToggle.IsChecked=_settings.CountUsage;
        if(link==GoSpeechPanel) ShowHardwareGuide();
        SettingsPage.ScrollToTop();
        if(link!=null && SettingsPage.IsVisible) BackSettings.Focus();
    }

    private void BackSettings_Click(object sender,RoutedEventArgs e)
    {
        OpenSettingsGroup();
        if(_previousSetting?.Visibility==Visibility.Visible) _previousSetting.Focus();
        else SettingsQuery.Focus();
    }

    private void SettingsQuery_Changed(object sender,TextChangedEventArgs e)
    {
        if(SettingsIndex==null) return;
        string[] terms=SettingsQuery.Text.Split(' ',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        SettingsPlaceholder.Visibility=SettingsQuery.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        int visible=0;
        var labels=_settingLabels??=SettingGroups.ToDictionary(row=>row.Link,row=>string.Join(' ',VisibleLabels(row.Panel).Distinct()));
        foreach(var (link,_) in SettingGroups)
        {
            string keywords=$"{link.Content} {System.Windows.Automation.AutomationProperties.GetHelpText(link)} {link.CommandParameter} {labels[link]}";
            bool show=terms.All(term=>keywords.Contains(term,StringComparison.OrdinalIgnoreCase));
            link.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            if(show) visible++;
        }
        SettingsEmpty.Visibility=visible==0?Visibility.Visible:Visibility.Collapsed;
        SettingsEmpty.Text=terms.Any(t=>t.Length>=3 && ("shortcuts".StartsWith(t,StringComparison.OrdinalIgnoreCase) ||
            "hotkeys".StartsWith(t,StringComparison.OrdinalIgnoreCase) || "keyboard".StartsWith(t,StringComparison.OrdinalIgnoreCase)))
            ? "Change your keys under Shortcuts at the bottom left." : "No matching settings. Try another word.";
        SettingsPage.ScrollToTop();
    }

    private bool SettingsKey(System.Windows.Input.KeyEventArgs e)
    {
        if(!SettingsPage.IsVisible || !Shell.IsEnabled || Tour.Visibility==Visibility.Visible) return false;
        var key=e.Key==System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        var modifiers=System.Windows.Input.Keyboard.Modifiers;
        if(key==System.Windows.Input.Key.Left && modifiers==System.Windows.Input.ModifierKeys.Alt && BackSettings.IsVisible)
            BackSettings_Click(this,e);
        else if(key==System.Windows.Input.Key.F && modifiers==System.Windows.Input.ModifierKeys.Control)
        {
            OpenSettingsGroup();
            SettingsQuery.Focus();
            SettingsQuery.SelectAll();
        }
        else if(SettingsQuery.IsKeyboardFocused && key==System.Windows.Input.Key.Escape) SettingsQuery.Clear();
        else if(SettingsQuery.IsKeyboardFocused && key==System.Windows.Input.Key.Enter)
        {
            var link=SettingGroups.FirstOrDefault(row=>row.Link.IsVisible).Link;
            if(link!=null) OpenSettingsGroup(link);
        }
        else return false;
        return true;
    }

    private void UsageToggle_Click(object sender,RoutedEventArgs e)
    {
        UsageEnabled.IsChecked=UsageToggle.IsChecked;
        CountUsage_Click(sender,e);
        if(_settings.CountUsage!=UsageToggle.IsChecked) SettingsMessage.Text=UsageMessage.Text;
        UsageToggle.IsChecked=_settings.CountUsage;
    }

    private void Switch_Click(object sender,RoutedEventArgs e)
    {
        if(_speechDownload!=null) { _speechDownload.Cancel(); return; }
        if (_state is State.Ready or State.SetupError && SpeechPicker.SelectedItem is SpeechChoice model)
            _modelTask = LoadModelAsync(model);
    }

    internal static bool CurrentSummaryCheck(string root,string? id,string? tag,string currentRoot,UserSettings settings)=>
        settings.ManagedId==id && settings.Summary==tag && string.Equals(root,currentRoot,StringComparison.OrdinalIgnoreCase);

    private void InitSummaries()
    {
        var root=ActiveRoot;
        var id=_settings.ManagedId;
        var tag=_settings.Summary;
        // Fast receipt check on UI thread; verify ~89 MiB llama runtime hashes asynchronously.
        _installed=LocalSummary.Owned(root,id,tag,false) ? Notes.Known(tag) : null;
        Suggestions.ItemsSource=SummaryOptions();
        SelectActiveOption();
        if(_installed!=null && !_layoutOnly)
        {
            _ = Task.Run(()=>LocalSummary.Owned(root,id,tag,true)).ContinueWith(t=>{
                if(t.IsCanceled || t.IsFaulted || t.Result) return;
                Dispatcher.InvokeAsync(()=>{
                    // Migration preserves the model ID and name, but can remove
                    // the old directory while this background check is running.
                    if(_closing || !CurrentSummaryCheck(root,id,tag,ActiveRoot,_settings)) return;
                    _installed=null;
                    Suggestions.ItemsSource=SummaryOptions();
                    SelectActiveOption();
                });
            },TaskScheduler.Default);
        }
    }

    private Notes.Choice? ActiveSummaryChoice => _settings.Excerpts ? null : _installed;

    private void SelectActiveOption()
    {
        var options=Suggestions.Items.Cast<SummaryOption>();
        var active=ActiveSummaryChoice;
        Suggestions.SelectedItem=options.First(x=>x.Choice==active && x.Excerpts==_settings.Excerpts);
        Advice.Text=_settings.Excerpts ? "Active · Source excerpts" : _installed!=null ? PrivateReady :
            _settings.Summary!=null ? "Choose a new local model below." : "Active · Transcript only";
        ShowSuggestion();
    }

    private void Suggestion_Changed(object sender,SelectionChangedEventArgs e) => ShowSuggestion();

    private bool DifferentSummary => Suggestions.SelectedItem is SummaryOption choice &&
        (choice.Choice!=ActiveSummaryChoice || choice.Excerpts!=_settings.Excerpts);

    private void ShowSuggestion()
    {
        if (_setupCancel!=null || Suggestions.SelectedItem is not SummaryOption option) return;
        var model=option.Choice;
        GetSummary.Content=!DifferentSummary ? "In use" : model!=null && model!=_installed ? "Download & use" : "Apply";
        GetSummary.IsEnabled=DifferentSummary && _state is State.Ready or State.SetupError;
        var free=Notes.FreeGB();
        SuggestionDetail.Text=model==null ? (option.Excerpts ? "Save timestamped quotes without AI." : "Save only the transcript.") :
            $"{model.Description} {(model.Fits(free)?"Likely to fit":"Low memory")} · {model.EstimatedGB:0.0} GB estimated, {free:0.0} GB available.";
        InstallHint.ToolTip=DownloadHint;
        InstallHint.Text=DifferentSummary && _installed!=null ? "Applying this choice removes the previous summary model after setup succeeds." :
            model==null ? "Balanced choice · "+(BalancedSummary()?.Name.Replace("llama.cpp · ","")??"Source excerpts") : "";
    }

    private string AsrAdvice(int choice)
    {
        string detail=choice switch {
            1=>"25 European languages · CPU · 698 MB.",
            2=>"30 languages + 22 Chinese dialects · 2.8 GB · chunk timing.",
            3=>"Choose the audio language · 14 languages · 518 MB · chunk timing.",
            _=>"One speech model for dictation, captions and transcripts."
        };
        if(choice==0) return detail;
        if(choice==1 && PrimaryParakeet) return "Dictation, captions and meetings share one Parakeet model.";
        return detail;
    }

    private SpeechDevice? _setupDevice;
    private SpeechDevice? SummaryDevice => _activeSpeech ?? _setupDevice;
    private ulong GpuCapacity => SummaryDevice?.CurrentBudget() ?? 0;
    private string SummaryBackend => SummaryDevice is {Index:>=0} active ? active.Backend : "none";

    private void Browse_Click(object sender,RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFolderDialog {Title="Save new meeting notes and dictations here",InitialDirectory=Folder};
        if (picker.ShowDialog(this) != true) return;
        if(ReaderBusy()) return;
        try { LocalSummary.CheckPath(picker.FolderName, allowCloud: true); }
        catch (IOException ex) { StorageError.Text = ex.Message; return; }
        _search?.Cancel();
        _reader?.Close();
        var old=_settings.Folder;
        _settings.Folder=picker.FolderName;
        if(!SaveSettings()) { _settings.Folder=old; StorageError.Text="Could not save the new folder."; return; }
        _edits.Clear();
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
                LocalSummary.CheckPath(path, allowCloud: true);
                var full = Path.GetFullPath(path);
                Directory.CreateDirectory(full);
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add(full);
                using var folder = Process.Start(psi);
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
        bool savedOk = false;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _saveTasks.Add(done.Task);
        try
        {
            await SaveDictation(item,_shutdown.Token);
            savedOk = true;
            int index = _history.IndexOf(item);
            if (index >= 0) _history[index] = item with { Saved = true };
            if (sender == SaveSession) SaveSession.Visibility = Visibility.Collapsed;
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
            done.TrySetResult();
            _saveTasks.Remove(done.Task);
            // SaveSession serves every selected dictation, so always enable it.
            if (sender == SaveSession || !savedOk && _history.Contains(item)) button.IsEnabled = true;
        }
    }

    private string? _copyText;
    private async void CopyHistory_Click(object sender,RoutedEventArgs e)
    {
        if(_copyText is not string text || _closing) return;
        try
        {
            var copied=await TryCopyAsync(text,_shutdown.Token);
            if(!_closing && ReferenceEquals(_copyText,text))
                LibraryStatus.Text=copied ? "Dictation copied." : "Could not confirm the copy. Try again.";
        }
        catch(OperationCanceledException) when(_closing) { }
        catch(Exception ex) { if(!_closing) LibraryStatus.Text=ex.Message; }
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
        LibraryFilter.Visibility=LibraryMore.Visibility=history ? Visibility.Collapsed : Visibility.Visible;
        RefreshHistory.Visibility=NotesFolderButton.Visibility=LibraryPersist.Visibility;
        UpdateControls();
        EmptyAction.Content=history ? "View recent dictations" : "Go to Record";
        Query.ToolTip=history ? "Search dictations · Ctrl+F" : "Search titles, tasks, notes and transcripts · Ctrl+F";
        System.Windows.Automation.AutomationProperties.SetName(Files,history ? "Dictations" : "Meeting notes");
        Query.Clear();
        LibraryPage.Visibility = Visibility.Visible;
        PageTitle.Text = history ? "History" : "Library";
        Search();
        Query.Focus();
    }

    private readonly HashSet<Guid> _saving = [];
    internal enum NoteFilter { All, Meetings, Memos, OpenTasks }
    internal sealed record Entry(string Path,string Title,bool Meeting,Dictation? Session=null)
    {
        internal NoteHeading? Heading {get;init;}
        internal int PendingTasks {get;init;}
        public string TaskLabel=>PendingTasks==1 ? "1 open task" : $"{PendingTasks} open tasks";
        public Visibility TaskVisibility=>PendingTasks==0 ? Visibility.Collapsed : Visibility.Visible;
        public string Kind => Meeting ? Heading?.Memo==true?"Voice memo":"Meeting" : "Quick dictation";
        public string DisplayName => Heading?.Name is { Length:>0 } name ? name : Kind;
        public string Glyph => Meeting ? Heading?.Memo==true?"\uE720":"\uE716" : "\uE720";
        public string Storage => "Session only";
        public Visibility SessionVisibility => Session == null ? Visibility.Collapsed : Visibility.Visible;
        public string DateLabel => DateTime.TryParseExact(Title[(Title.IndexOf(' ')+1)..], "yyyy-MM-dd HH-mm-ss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
            ? $"{time:MMM d} · {time:t}" : Title;
    }

    private sealed record CachedNote(long ModifiedTicks,long Length,string Content);
    private static readonly ConcurrentDictionary<string,CachedNote> SearchCache = new(StringComparer.OrdinalIgnoreCase);

    // A selection can outlive a folder change or a file replacement. Verify
    // it again before opening a preview or regenerating the selected note.
    internal static void CheckLibraryRead(string folder,string path)
    {
        if(!Path.IsPathFullyQualified(path) || path.AsSpan(2).Contains(':') ||
            !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Reopen this note from the current notes folder.");
        LocalSummary.CheckPath(path,allowCloud:true);
    }

    internal static List<Entry> LibraryEntries(string folder,Dictation[] session,string query,bool history,CancellationToken token,
        NoteFilter filter=NoteFilter.All)
    {
        if (!string.IsNullOrWhiteSpace(folder))
        {
            try { folder = Path.GetFullPath(folder); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { folder = ""; }
            if(folder.Length>0) LocalSummary.CheckPath(folder,allowCloud:true);
        }
        var result = new List<Entry>();
        if (history)
            foreach (var item in session.Where(d=>!d.Saved))
            {
                var title = $"Dictation {Stamp(item.Recorded)}";
                if (title.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                    item.Transcript.Contains(query,StringComparison.OrdinalIgnoreCase))
                    result.Add(new Entry(Path.Combine(folder,item.FileName),title,false,item));
            }
        var pendingPaths = result.Select(e=>e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder))
        {
            // Check the folder once per scan. Normal files need no extra
            // disk round trips. Validate reparse tags before any content read.
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("Whisper *.md"))
            {
                token.ThrowIfCancellationRequested();
                var path=file.FullName;
                if((file.Attributes&FileAttributes.ReparsePoint)!=0)
                {
                    try { CheckLibraryRead(folder,path); }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                    {
                        SearchCache.TryRemove(path,out _);
                        continue;
                    }
                }
                seenPaths.Add(path);
                var name = Path.GetFileNameWithoutExtension(path);
                var split = name.LastIndexOf(' ');
                if (split <= 8 || !Guid.TryParseExact(name[(split+1)..],"N",out _)) continue;
                var title = name[8..split];
                bool meeting = title.StartsWith("Meeting ",StringComparison.Ordinal);
                if (history ? !title.StartsWith("Dictation ",StringComparison.Ordinal) : !meeting) continue;
                if (pendingPaths.Contains(path)) continue;
                int open=0;
                NoteHeading? heading=meeting ? NoteHeading.Read(path,filter==NoteFilter.OpenTasks,token,out open) : null;
                if(meeting && (filter==NoteFilter.Meetings && heading?.Memo==true ||
                    filter==NoteFilter.Memos && heading?.Memo!=true || filter==NoteFilter.OpenTasks && open==0)) continue;
                if (!title.Contains(query,StringComparison.OrdinalIgnoreCase) &&
                    !(heading?.Memo==true && "Voice memo".Contains(query,StringComparison.OrdinalIgnoreCase)) &&
                    heading?.Name.Contains(query,StringComparison.OrdinalIgnoreCase)!=true)
                {
                    bool matched;
                    try
                    {
                        var info = new FileInfo(path);
                        long modifiedTicks = info.LastWriteTimeUtc.Ticks;
                        long fileLength = info.Length;
                        if (!SearchCache.TryGetValue(path, out var cached) ||
                            cached.ModifiedTicks != modifiedTicks || cached.Length != fileLength)
                        {
                            var text=File.ReadAllText(path);
                            token.ThrowIfCancellationRequested();
                            cached = new CachedNote(modifiedTicks, fileLength, text);
                            // Repeated keystrokes should not retain the full
                            // contents of an arbitrarily large notes folder.
                            if(text.Length<=131072 && SearchCache.Count<64) SearchCache[path] = cached;
                            else SearchCache.TryRemove(path,out _);
                        }
                        matched = cached.Content.Contains(query,StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        SearchCache.TryRemove(path, out _);
                        continue;
                    }
                    if (!matched) continue;
                }
                result.Add(new Entry(path,title,meeting){Heading=heading,PendingTasks=open});
            }
        }
        if (!SearchCache.IsEmpty && !string.IsNullOrWhiteSpace(folder))
        {
            var folderPrefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var key in SearchCache.Keys)
                if (key.StartsWith(folderPrefix,StringComparison.OrdinalIgnoreCase) && !seenPaths.Contains(key))
                    SearchCache.TryRemove(key, out _);
        }
        return result.OrderByDescending(x=>x.Title[(x.Title.IndexOf(' ')+1)..],StringComparer.Ordinal).ToList();
    }

    private void Refresh_Click(object sender,RoutedEventArgs e) => Search();
    private void LibraryFilter_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(LibraryPage?.Visibility==Visibility.Visible && LibraryNav.IsChecked==true && Query!=null) Search();
    }
    private void Search_Changed(object sender,TextChangedEventArgs e) => Search();
    private async void Search(string? focusPath=null)
    {
        if (_deleting) return;
        _search?.Cancel();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _search = pending;
        var token = pending.Token;
        var folder = Folder;
        var query = Query.Text.Trim();
        if(query.Length==0) SearchCache.Clear();
        try
        {
            await Task.Delay(200,token);
            var session = _history.ToArray();
            bool history=HistoryNav.IsChecked==true;
            var filter=history ? NoteFilter.All : (NoteFilter)LibraryFilter.SelectedIndex;
            var entries = await Task.Run(() => LibraryEntries(folder,session,query,history,token,filter),token);
            token.ThrowIfCancellationRequested();
            var selected = focusPath??(Files.SelectedItem as Entry)?.Path;
            Files.ItemsSource = entries;
            LibraryResults.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            LibraryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            string kind=history ? "dictation" : filter==NoteFilter.Memos ? "voice memo" : filter==NoteFilter.Meetings ? "meeting" : "note";
            EmptyTitle.Text=query.Length==0 ? $"No {kind}s yet" : $"No matching {kind}s";
            EmptyHelp.Text=query.Length>0 ? "Try another search." : history
                ? "Find saved dictations and the last 50 from this session. Enable auto-save to keep new ones after quitting."
                : "Record a meeting, make a voice memo or import audio to see notes here.";
            LibraryStatus.Text=entries.Count switch { 0=>"", 1=>$"1 {kind}", _=>$"{entries.Count} {kind}s · newest first" };
            if(filter==NoteFilter.OpenTasks)
            {
                int pendingTasks=entries.Sum(entry=>entry.PendingTasks);
                EmptyTitle.Text=query.Length==0 ? "No open tasks" : "No matching notes with open tasks";
                EmptyHelp.Text=query.Length==0 ? "Select All notes, open a note and choose Tasks from the ⋯ menu to add a follow-up." : "Try another search or select All notes.";
                if(pendingTasks>0) LibraryStatus.Text+=$" · {pendingTasks} open {(pendingTasks==1?"task":"tasks")}";
            }
            else if(filter!=NoteFilter.All && entries.Count==0) EmptyHelp.Text="Try another search or select All notes.";
            if (entries.Any(e=>e.Session!=null)) LibraryStatus.Text += " · Save session items before quitting.";
            int target=entries.FindIndex(entry=>entry.Path==selected);
            if(focusPath!=null && target<0)
            {
                Files.SelectedIndex=-1;
                ClearPreview();
                LibraryStatus.Text="This note is outside the current Library. Choose Open folder on the recorder.";
            }
            else if (entries.Count > 0)
            {
                Files.SelectedIndex=Math.Max(0,target);
                if(focusPath!=null) Files.ScrollIntoView(Files.SelectedItem);
            }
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
        if(item.Meeting) LibraryTemplate.SelectedIndex=item.Heading?.Memo==true ? (int)Notes.Template.Personal : Math.Max(0,NoteStyle.SelectedIndex);
        if (item.Session != null)
        {
            ShowNote(item.Session.Transcript,false);
            _copyText=item.Session.Transcript;
            Teach.Visibility=CopyHistory.Visibility=Visibility.Visible;
            return;
        }
        _previewLoad?.Cancel();
        using var loadCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _previewLoad = loadCts;
        try
        {
            CheckLibraryRead(Folder,item.Path);
            var text = await File.ReadAllTextAsync(item.Path, loadCts.Token);
            if (Files.SelectedItems.Count==1 && ReferenceEquals(Files.SelectedItem,item))
            {
                ShowNote(text,item.Meeting);
                if(!item.Meeting) { _copyText=text; Teach.Visibility=CopyHistory.Visibility=Visibility.Visible; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_closing && Files.SelectedItems.Count==1 && ReferenceEquals(Files.SelectedItem,item))
                LibraryStatus.Text = ex.Message;
        }
        finally { if (_previewLoad == loadCts) _previewLoad = null; }
    }
}
