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
    private bool _refreshing;
    private bool _ollamaOnline;
    private bool AutoStartSummary => _settings.ManagedId==null && OllamaStartup.ShouldStart(_settings.AutoOllama,_settings.Excerpts,_settings.Summary);

    private void LaunchOllama_Click(object sender,RoutedEventArgs e) => _=RefreshModels(true);
    private void AutoOllama_Click(object sender,RoutedEventArgs e)
    {
        if(_setupCancel!=null) return;
        _settings.AutoOllama=AutoOllama.IsChecked==true;
        if(!SaveSettings()) Advice.Text="Startup preference applies to this session only.";
        if(AutoStartSummary && !_ollamaOnline) _=RefreshModels(true);
    }

    private void InitNotes()
    {
        FolderLabel.Text = Folder;
        ModelsPath.Text = Models;
        DataPath.Text = _data;
        PrivatePath.Text="Private summary downloads · "+PrivateRoot;
        AudioPath.Text = Path.Combine(_data,"Temp");
        UpdateStorageHint();
        Cleanup.IsChecked = _settings.Clean;
        LibraryPersist.IsChecked = Persist.IsChecked = _settings.Persist;
        Theme.ItemsSource = new[] { "System","Light","Dark" };
        Theme.SelectedItem = _settings.Appearance;
        SpeechPicker.ItemsSource = ModelFile.Speech;
        SpeechPicker.SelectedItem = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? ModelFile.Speech[0];
        _ = RefreshModels(AutoStartSummary);
    }

    private void Help_Click(object sender,RoutedEventArgs e) =>
        System.Windows.MessageBox.Show(this,((Button)sender).ToolTip.ToString(),"Whisper Windows");

    private void Preferences_Click(object sender,RoutedEventArgs e)
    {
        _settings.Clean = Cleanup.IsChecked == true;
        _settings.Persist = (sender == LibraryPersist ? LibraryPersist : Persist).IsChecked == true;
        LibraryPersist.IsChecked = Persist.IsChecked = _settings.Persist;
        UpdateStorageHint();
        if (!SaveSettings() && sender == LibraryPersist)
            LibraryStatus.Text = "Auto-save preference changed for this session only.";
    }

    private void Theme_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (Theme.SelectedItem is not string value) return;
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

    private void Switch_Click(object sender,RoutedEventArgs e)
    {
        if (_state is State.Ready or State.SetupError && SpeechPicker.SelectedItem is ModelFile model)
            _modelTask = LoadModelAsync(model);
    }

    private void Models_Click(object sender,RoutedEventArgs e) => _ = RefreshModels();
    private void Suggestion_Changed(object sender,SelectionChangedEventArgs e) => ShowSuggestion();
    private void ShowSuggestion()
    {
        if (Suggestions.SelectedItem is not Notes.Choice choice) return;
        var free = Notes.FreeGB();
        var fit = !choice.Fits(free) ? "May need more memory" :
            choice.Tier=="High-end" && GpuCapacity<8_000_000_000 ? "CPU processing may be slow" : "Likely to fit";
        SuggestionDetail.Text = $"{choice.Description} {fit} · {choice.EstimatedGB:0.0} GB estimated, {free:0.0} GB RAM available.";
        bool installed=Available(choice.Name)!=null;
        if(_setupCancel==null)
        {
            GetSummary.Content=installed ? "Use installed" : "Download & use";
            InstallHint.Text=installed ? "Already available on this PC." : DownloadHint;
        }
    }

    private ulong GpuCapacity=>DevicePicker.Items.OfType<SpeechDevice>().Where(d=>d.Dedicated).Select(d=>d.Bytes).DefaultIfEmpty().Max();

    private async Task RefreshModels(bool start=false)
    {
        if (_refreshing || _closing || _setupCancel!=null) return;
        _refreshing = true;
        RefreshOllama.IsEnabled=LaunchOllama.IsEnabled=false;
        AutoOllama.IsEnabled=UseQuotes.IsEnabled=false;
        _ollamaOnline=false;
        Summarizer.IsEnabled = false;
        ReplayTour.IsEnabled=false;
        Advice.Text = "Checking Ollama on this PC…";
        var free = Notes.FreeGB();
        var selection = Suggestions.SelectedItem as Notes.Choice;
        Suggestions.ItemsSource = Notes.Catalog;
        var gpu=GpuCapacity;
        Suggestions.SelectedItem = selection ?? Notes.Suggest(free,gpu);
        ShowSuggestion();
        void ResetList()
        {
            Summarizer.Items.Clear();
            Summarizer.Items.Add("Off · transcript only");
            Summarizer.SelectedIndex=0;
            if(LocalSummary.Owned(PrivateRoot,_settings.ManagedId,_settings.Summary) && LocalSummary.Executable(PrivateRoot)!=null)
            {
                Summarizer.Items.Add(Notes.Known(_settings.Summary)!);
                Summarizer.SelectedIndex=1;
            }
        }
        if(Summarizer.Items.Count==0) ResetList();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            timeout.CancelAfter(15000);
            var models=await OllamaStartup.Connect(Notes.Installed,start ? () =>
            {
                Advice.Text="Starting Ollama on this PC…";
                OllamaStartup.Launch();
            } : null,timeout.Token);
            _ollamaOnline=true;
            ResetList();
            models=models.OrderByDescending(m=>m.Name==_settings.Summary).ToList();
            var failed = 0;
            foreach (var item in models)
            {
                try
                {
                    if (Available(item.Name)!=null || !await Notes.IsLocalChat(item.Name, timeout.Token)) continue;
                    Summarizer.Items.Add(item);
                    if (item.Name == _settings.Summary) Summarizer.SelectedItem = item;
                }
                catch (Exception) when (!timeout.IsCancellationRequested) { failed++; }
            }
            var count = Summarizer.Items.Count-1;
            Advice.Text = "Ollama connected · "+(count switch
            {
                0 => "No local chat models found. Get a model below, then refresh.",
                1 => "One local chat model available.",
                _ => $"{count} local chat models available."
            }) + (failed > 0 ? $" Could not check {failed}. Refresh to retry." : "");
        }
        catch (Exception ex)
        {
            if(!_ollamaOnline) ResetList();
            Advice.Text=ex switch
            {
                FileNotFoundException or TimeoutException => ex.Message,
                OperationCanceledException => "Checking models timed out. Select Refresh to retry.",
                System.Net.Http.HttpRequestException http when OllamaStartup.Refused(http) =>
                    "Ollama is offline. Start it here or use source excerpts.",
                _ => "Couldn't check Ollama on this PC. Open Ollama and select Refresh."
            };
        }
        finally
        {
            gpu=GpuCapacity;
            var candidate=Notes.Suggest(free,gpu);
            if(_ollamaOnline) Advice.Text+=candidate.Fits(free) ? $" Suggested · {candidate.Name} based on available RAM"+(gpu>0?$" and {gpu/1e9:0.#} GB dedicated GPU capacity.":".")
                : " Low available memory. Try source excerpts.";
            if (_settings.ManagedId!=null && Summarizer.SelectedIndex>0)
                Advice.Text="Private model ready · Ollama runs only while writing notes.";
            else if(!_ollamaOnline && OllamaStartup.Find()==null)
                Advice.Text="Choose More models to download Ollama and a model, or use source excerpts.";
            if (UseQuotes.IsChecked!=true && _settings.Summary is string saved && Summarizer.SelectedIndex == 0)
                Advice.Text += _ollamaOnline ? $" Saved model {saved} unavailable." : $" Saved choice · {saved}.";
            LaunchOllama.Visibility=_ollamaOnline || _settings.Excerpts || OllamaStartup.Find()==null ? Visibility.Collapsed : Visibility.Visible;
            RefreshOllama.IsEnabled=LaunchOllama.IsEnabled=UseQuotes.IsEnabled=true;
            AutoOllama.IsEnabled=!_settings.Excerpts;
            _refreshing = false;
            Summarizer.IsEnabled = true;
            ShowSuggestion();
            if(Tour.Visibility==Visibility.Visible) PopulateTourModels();
            UpdateControls();
        }
    }

    private void Summary_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_refreshing || Summarizer.SelectedIndex > 0 && Summarizer.SelectedItem is string) return;
        var selected=(Summarizer.SelectedItem as Notes.Choice)?.Name;
        SelectSummary(selected,selected==_settings.Summary ? _settings.ManagedId : null,false);
        ShowSuggestion();
        UpdateControls();
    }

    private void Browse_Click(object sender,RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFolderDialog {Title="Save new meeting notes and dictations here",InitialDirectory=Folder};
        if (picker.ShowDialog(this) != true) return;
        _search?.Cancel();
        FolderLabel.Text = _settings.Folder = picker.FolderName;
        SaveSettings();
        CloseReview();
        Preview.Document.Blocks.Clear();
        Files.ItemsSource = null;
    }

    private void UpdateStorageHint() => StorageHint.Text = _settings.Persist
        ? "New dictations and meeting notes are saved here as Markdown files."
        : "Quick dictations stay in this session. Choose Save in Library to keep one.";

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
            if (!_closing && LibraryPage.IsVisible) Search();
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

    private void Library_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        HomePage.Visibility = SettingsPage.Visibility = Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Visible;
        PageTitle.Text = "Library";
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

    private void LibraryFilter_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (IsLoaded && LibraryPage.IsVisible) Search();
    }

    internal static List<Entry> LibraryEntries(string folder,Dictation[] session,string query,int filter,CancellationToken token)
    {
        var result = new List<Entry>();
        if (filter != 1)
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
                if (filter == 1 && !meeting || filter == 2 && meeting) continue;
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
            var filter = LibraryFilter.SelectedIndex;
            var entries = await Task.Run(() => LibraryEntries(folder,session,query,filter,token),token);
            token.ThrowIfCancellationRequested();
            var selected = (Files.SelectedItem as Entry)?.Path;
            Files.ItemsSource = entries;
            LibraryResults.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            LibraryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyTitle.Text = query.Length == 0 && filter == 0 ? "Your library is empty" : "No matching notes";
            EmptyHelp.Text = query.Length == 0 && filter == 0 ? "Select Save on a recent dictation to keep it here. Auto-save applies to new dictations only."
                : "Try another word or select All notes.";
            LibraryStatus.Text = entries.Count switch { 0 => "", 1 => "1 note", _ => $"{entries.Count} notes · newest first" };
            if (entries.Any(e=>e.Session!=null)) LibraryStatus.Text += " · Session only · Last 8 dictations, cleared on quit. Save to keep one.";
            if (entries.Count > 0) Files.SelectedIndex = Math.Max(0,entries.FindIndex(entry=>entry.Path==selected));
            else Preview.Document.Blocks.Clear();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
        finally { if (_search == pending) _search = null; }
    }

    private async void File_Selected(object sender,SelectionChangedEventArgs e)
    {
        CloseReview();
        Preview.Document.Blocks.Clear();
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
            return;
        }
        try
        {
            var text = await File.ReadAllTextAsync(item.Path,_shutdown.Token);
            if (Files.SelectedItems.Count==1 && ReferenceEquals(Files.SelectedItem,item)) ShowNote(text,item.Meeting);
        }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
    }
}
