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

    private void InitNotes()
    {
        FolderLabel.Text = Folder;
        Cleanup.IsChecked = _settings.Clean;
        Persist.IsChecked = _settings.Persist;
        Theme.ItemsSource = new[] { "System","Light","Dark" };
        Theme.SelectedItem = _settings.Appearance;
        SpeechPicker.ItemsSource = ModelFile.Speech;
        SpeechPicker.SelectedItem = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? ModelFile.Speech[0];
        _ = RefreshModels();
    }

    private void Help_Click(object sender,RoutedEventArgs e) =>
        System.Windows.MessageBox.Show(this,((Button)sender).ToolTip.ToString(),"Whisper Windows");

    private void Preferences_Click(object sender,RoutedEventArgs e)
    {
        _settings.Clean = Cleanup.IsChecked == true;
        _settings.Persist = Persist.IsChecked == true;
        SaveSettings();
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
        if (_windowSource?.CompositionTarget is not { } target) return;
        var dark = Foreground is Media.SolidColorBrush ink && ink.Color.R > 128;
        var glass = OverlayBackdrop.ApplyWindow(_windowSource.Handle,dark);
        if (SystemParameters.HighContrast)
        {
            NavigationTint.Background = ContentSurface.Background = System.Windows.SystemColors.WindowBrush;
        }
        else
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
    private async void CopyInstall_Click(object sender,RoutedEventArgs e)
    {
        if (Suggestions.SelectedItem is not Notes.Choice model) return;
        var command = "ollama pull " + model.Name;
        InstallHint.Text = await TryCopyAsync(command,CancellationToken.None)
            ? $"Copied {command}. Run it in PowerShell to download." : $"Run {command} in PowerShell.";
    }

    private async Task RefreshModels()
    {
        if (_refreshing) return;
        _refreshing = true;
        Summarizer.IsEnabled = false;
        Advice.Text = "Checking Ollama on this PC…";
        var free = Notes.FreeGB();
        var options = new Notes.Choice[] {
            new("gemma4:e2b",7500000000), new("qwen2.5:3b",1900000000), new("gemma3:1b",806000000)
        };
        Suggestions.ItemsSource = options;
        Suggestions.SelectedItem = options.FirstOrDefault(x=>x.Fits(free)) ?? options.Last();
        InstallHint.Text = options.Any(x=>x.Fits(free))
            ? $"Estimated to fit available RAM ({free:0.0} GB): " + string.Join(", ", options.Where(x=>x.Fits(free)).Select(x=>x.Name))
            : "Free memory before running a summary model.";
        Summarizer.Items.Clear();
        Summarizer.Items.Add("Off · transcript only");
        Summarizer.SelectedIndex = 0;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            timeout.CancelAfter(15000);
            var models = await Notes.Installed(timeout.Token);
            var failed = 0;
            foreach (var item in models)
            {
                try
                {
                    if (!await Notes.IsLocalChat(item.Name, timeout.Token)) continue;
                    Summarizer.Items.Add(item);
                    if (item.Name == _settings.Summary) Summarizer.SelectedItem = item;
                }
                catch (Exception) when (!timeout.IsCancellationRequested) { failed++; }
            }
            var count = Summarizer.Items.Count-1;
            Advice.Text = (count switch
            {
                0 => "No local chat models found. Get a model below, then refresh.",
                1 => "One local chat model available.",
                _ => $"{count} local chat models available."
            }) + (failed > 0 ? $" Could not check {failed}. Refresh to retry." : "");
        }
        catch (Exception)
        {
            Advice.Text = "Ollama unavailable on this PC. Recording and transcription still work. Install or start Ollama, then select Refresh.";
        }
        finally
        {
            if (_settings.Summary is string saved && Summarizer.SelectedIndex == 0)
                Advice.Text += $" Saved model {saved} unavailable. Summaries are off.";
            _refreshing = false;
            Summarizer.IsEnabled = true;
            UpdateControls();
        }
    }

    private void Summary_Changed(object sender,SelectionChangedEventArgs e)
    {
        if (_refreshing || Summarizer.SelectedIndex > 0 && Summarizer.SelectedItem is string) return;
        _settings.Summary = (Summarizer.SelectedItem as Notes.Choice)?.Name;
        SaveSettings();
        UpdateControls();
    }

    private void Browse_Click(object sender,RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFolderDialog {Title="Save new meeting notes and dictations here",InitialDirectory=Folder};
        if (picker.ShowDialog(this) != true) return;
        _search?.Cancel();
        FolderLabel.Text = _settings.Folder = picker.FolderName;
        SaveSettings();
        Preview.Clear();
        Files.ItemsSource = null;
    }

    private void OpenNotes_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Process.Start(new ProcessStartInfo(Folder) {UseShellExecute=true});
        }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
    }

    private static string NewPath(string folder,string kind) =>
        Path.Combine(folder,$"Whisper {kind} {DateTime.Now:yyyy-MM-dd HH-mm-ss} {Guid.NewGuid():N}.md");

    private async Task SaveDictation(string text,CancellationToken token)
    {
        var folder = Folder;
        await Task.Run(async () =>
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(NewPath(folder,"Dictation"),text,token);
        },token);
        if (LibraryPage.IsVisible) Search();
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

    private sealed record Entry(string Path,string Title,bool Meeting)
    {
        public string Kind => Meeting ? "Meeting" : "Dictation";
        public string DateLabel => DateTime.TryParseExact(Title[(Title.IndexOf(' ')+1)..], "yyyy-MM-dd HH-mm-ss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
            ? $"{time:MMM d, yyyy} · {time:t}" : Title;
    }

    private void Refresh_Click(object sender,RoutedEventArgs e) => Search();
    private void Search_Changed(object sender,TextChangedEventArgs e) => Search();
    private async void Search()
    {
        _search?.Cancel();
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _search = pending;
        var token = pending.Token;
        var folder = Folder;
        var query = Query.Text.Trim();
        try
        {
            await Task.Delay(200,token);
            var entries = await Task.Run(() =>
            {
                var result = new List<Entry>();
                if (!Directory.Exists(folder)) return result;
                foreach (var path in Directory.EnumerateFiles(folder,"Whisper *.md"))
                {
                    token.ThrowIfCancellationRequested();
                    var name = Path.GetFileNameWithoutExtension(path);
                    var split = name.LastIndexOf(' ');
                    if (split <= 8 || !Guid.TryParseExact(name[(split+1)..],"N",out _)) continue;
                    var title = name[8..split];
                    if (!title.Contains(query,StringComparison.OrdinalIgnoreCase) &&
                        !File.ReadLines(path).Any(line =>
                        {
                            token.ThrowIfCancellationRequested();
                            return line.Contains(query,StringComparison.OrdinalIgnoreCase);
                        })) continue;
                    result.Add(new Entry(path,title,title.StartsWith("Meeting ")));
                }
                return result.OrderByDescending(x=>x.Title[(x.Title.IndexOf(' ')+1)..]).ToList();
            },token);
            token.ThrowIfCancellationRequested();
            Files.ItemsSource = entries;
            LibraryResults.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            LibraryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyTitle.Text = query.Length == 0 ? "Your library is empty" : "No matching notes";
            EmptyHelp.Text = query.Length == 0 ? "Record a meeting or turn on Save dictations to the library in Settings."
                : "Try another word or clear the search to see all notes.";
            LibraryStatus.Text = entries.Count switch { 0 => "", 1 => "1 note", _ => $"{entries.Count} notes · newest first" };
            if (entries.Count > 0) Files.SelectedIndex = 0;
            else Preview.Clear();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
        finally { if (_search == pending) _search = null; }
    }

    private async void File_Selected(object sender,SelectionChangedEventArgs e)
    {
        Preview.Clear();
        UpdateControls();
        if (Files.SelectedItem is not Entry item) return;
        try
        {
            var text = await File.ReadAllTextAsync(item.Path,_shutdown.Token);
            if (ReferenceEquals(Files.SelectedItem,item)) Preview.Text = text;
        }
        catch (Exception ex) { LibraryStatus.Text = ex.Message; }
    }
}
