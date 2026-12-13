using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using RadioButton = System.Windows.Controls.RadioButton;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Utils;
using NAudio.Wave;
using Whisper.net;
using TextBox = System.Windows.Controls.TextBox;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using WinForms = System.Windows.Forms;

namespace WhisperWindows;

public partial class MainWindow : Window
{
    private const int HotkeyMessage = 0x0312;
    private static readonly TimeSpan RecordingLimit = TimeSpan.FromMinutes(3);

    private readonly string _data = ResolveDataFolder();
    private readonly ObservableCollection<Dictation> _history = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Stopwatch _elapsed = new();
    private readonly DispatcherTimer _captureTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly RecordingOverlay _overlay = new();
    private readonly UserSettings _settings;
    private readonly WinForms.NotifyIcon _tray;
    private readonly WinForms.ContextMenuStrip _trayMenu;
    private readonly WinForms.ToolStripMenuItem _trayCopy;
    private readonly System.Drawing.Icon _trayIcon;

    private HwndSource? _windowSource;
    private DictationShortcut? _registeredShortcut;
    private int _hotkeyId = 1;
    private DictationShortcut? _registeredMeeting;
    private int _meetingHotkeyId = 3;
    private TextBox? _listening;
    private readonly DispatcherTimer _shortcutTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private int _lastShortcutKey;
    private static readonly int[] TriggerKeys = Enumerable.Range(1,254).Where(DictationShortcut.IsTriggerKey).ToArray();
    private bool _updatingSettings;
    private bool _held;
    private bool _closing;
    private bool _allowClose;
    private Task? _modelTask;
    private Task? _processing;
    private WhisperFactory? _model;
    private Capture? _capture;
    private Task<PasteTarget?>? _pasteTarget;
    private State _state = State.Preparing;
    private long _lastVisualUpdate;

    private static string ResolveDataFolder()
    {
        for (var root = new DirectoryInfo(AppContext.BaseDirectory); root != null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName,"src","WhisperWindows","WhisperWindows.csproj")))
                return Path.Combine(root.FullName,"local-data");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Whisper Windows");
    }

    // WPF reports the work area in logical units, already adjusted for Windows scaling and taskbar.
    internal static System.Windows.Size InitialSize(double width,double height) =>
        new(Math.Min(1120,Math.Max(720,width-48)), Math.Min(800,Math.Max(420,height-40)));

    public MainWindow() : this(false) { }

    // Offscreen layout checks must not initialize audio, hotkeys, tray or inference.
    private readonly bool _layoutOnly;
    internal MainWindow(bool layoutOnly)
    {
        _layoutOnly=layoutOnly;
        InitializeComponent();
        if(!layoutOnly)
        {
            var work=SystemParameters.WorkArea;
            var size=InitialSize(work.Width,work.Height);
            MinWidth=Math.Min(MinWidth,size.Width);
            MinHeight=Math.Min(MinHeight,size.Height);
            Width=size.Width;
            Height=size.Height;
        }
        _settings = layoutOnly ? new UserSettings() : LoadSettings();
        if(!layoutOnly && Environment.GetCommandLineArgs().Contains("--cpu-excerpts"))
        {
            _settings.Device=SpeechDevice.Cpu.Id;
            _settings.Excerpts=true;
            _settings.VoiceMode=1;
            SaveSettings();
        }
        // Preserve single-source privacy preferences from earlier previews.
        if (_settings.MeetingMic != _settings.MeetingPC)
            _settings.Template = !_settings.MeetingMic ? 2 : _settings.Template is 3 or 4 or 5 ? _settings.Template : 5;
        _changingSources=true;
        LibraryTemplate.ItemsSource=NoteStyle.ItemsSource=Notes.Templates;
        NoteStyle.SelectedIndex=Math.Clamp(_settings.Template,0,Notes.Templates.Length-1);
        LibraryTemplate.SelectedIndex=NoteStyle.SelectedIndex;
        VoiceMode.ItemsSource=new[]{"Auto","Fast","Detailed","Off"};
        VoiceMode.SelectedIndex=_settings.DetectSpeakers ? Math.Clamp(_settings.VoiceMode,0,3) : 3;
        if(!_settings.MeetingMic && !_settings.MeetingPC)
        {
            NoteStyle.SelectedIndex=-1;
            Sources.Text="Choose Notes to enable meeting audio.";
        }
        else UpdateSources();
        _changingSources=false;
        InitAnimations(layoutOnly);
        if(layoutOnly)
        {
            _activeSpeech=SpeechDevice.Cpu;
            Theme.ItemsSource=new[]{"System","Light","Dark"};
#pragma warning disable WPF0001
            Theme.SelectedItem=System.Windows.Application.Current.ThemeMode.ToString();
#pragma warning restore WPF0001
            InitTextOptions();
            _tray=null!;
            _trayIcon=null!;
            _trayCopy=null!;
            _trayMenu=null!;
            SpeechPicker.ItemsSource=ModelFile.Speech;
            SpeechPicker.SelectedIndex=0;
            InitSummaries();
            SetActivePage(false);
            SetStatus(State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
            UpdateShortcutLabel();
            return;
        }
        InitNotes();
        HistoryList.ItemsSource = _history.Take(5).ToArray();
        VersionText.Text = "Version " + Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0].Replace("-preview.", " Preview ");
        _shortcutTimer.Tick += CheckReservedShortcut;
        _captureTimer.Tick += (_, _) => UpdateCapture();
        RefreshMicrophones();
        StartupCheckbox.IsChecked = _settings.StartAtLogin;
        UpdateShortcutLabel();
        SetActivePage(false);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "whisper-windows-neon.ico");
        Icon = BitmapFrame.Create(new Uri(iconPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        _trayIcon = new System.Drawing.Icon(iconPath);
        _trayMenu = new WinForms.ContextMenuStrip();
        _trayMenu.Items.Add("Open dictation", null, (_, _) => ShowPage(false));
        _trayCopy = (WinForms.ToolStripMenuItem)_trayMenu.Items.Add("Copy latest dictation", null, async (_, _) =>
        {
            if (_history.Count != 0) await CopyAsync(_history[0].Transcript);
        });
        var trayStop = _trayMenu.Items.Add("Stop meeting and save", null, (_, _) => StopMeeting());
        _trayMenu.Opening += (_, _) => trayStop.Visible = _state == State.Meeting;
        _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
        ConfigureQuickMenu(_trayMenu);
        _trayMenu.Items.Add("Settings", null, (_, _) => ShowPage(true));
        _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
        _trayMenu.Items.Add("Quit Whisper Windows", null, async (_, _) => await QuitAsync());
        _trayMenu.Opening += (_, _) => _trayCopy.Enabled = _history.Count != 0;
        _tray = new WinForms.NotifyIcon { Icon = _trayIcon, Text = "Whisper Windows", Visible = true, ContextMenuStrip = _trayMenu };
        _tray.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowPage(false); };

        SourceInitialized += (_, _) =>
        {
            _windowSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _windowSource?.AddHook(WindowProc);
            ApplyGlass();
            TryRegisterShortcut(_settings.Shortcut, false);
            TryRegisterShortcut(_settings.MeetingShortcut, true);
            UpdateShortcutLabel();
        };
        Loaded += FirstLoad;
    }

    private void FirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoad;
        _=AppRelease.RemoveOldInstallers(Path.Combine(_data,"Temp"));
        ApplyGlass();
        if (!_settings.TourSeen) OpenTour();
        else _modelTask = LoadModelAsync();
    }

    private UserSettings LoadSettings()
    {
        var path = Path.Combine(_data, "settings.json");
        try
        {
            if (!File.Exists(path)) return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey };
            var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path));
            if (settings is not null)
            {
                settings.UpgradeShortcuts();
                if(settings.Clean) { settings.CleanupLevel=2; settings.Clean=false; }
                if(!Cutoffs.Contains(settings.AutoCutoffMinutes)) settings.AutoCutoffMinutes=0;
                settings.CleanupLevel=Math.Clamp(settings.CleanupLevel,0,3);
                if(!TextRules.Valid(settings.Spellings)) settings.Spellings=[];
                return settings;
            }
        }
        catch (JsonException)
        {
            try { File.Copy(path, path + ".corrupt.bak", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey };
    }

    private bool SaveSettings()
    {
        if(_layoutOnly) return true;
        var path = Path.Combine(_data, "settings.json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(_data);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, _settings);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SettingsMessage.Text = "Settings could not be saved. " + ex.Message;
            return false;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal Action ConfigureQuickMenu(WinForms.ContextMenuStrip menu)
    {
        var micMenu=new WinForms.ToolStripMenuItem("Microphone");
        var cleanupMenu=new WinForms.ToolStripMenuItem("Cleanup");
        menu.Items.Add(micMenu);
        menu.Items.Add(cleanupMenu);
        menu.Items.Add("Open notes folder",null,(_,_)=>OpenStorageFolder(Folder,LibraryStatus));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        foreach(RadioButton level in Cleanup.Children)
            cleanupMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem((string)level.Content,null,(_,_)=>level.IsChecked=true));
        void RefreshItems()
        {
            bool modal = _answer != null;
            micMenu.Enabled=!_closing && !_deleting && !modal && _state is State.Ready or State.SetupError;
            cleanupMenu.Enabled=!_closing && !_deleting && !modal;
            for(int i=0;i<cleanupMenu.DropDownItems.Count;i++)
                ((WinForms.ToolStripMenuItem)cleanupMenu.DropDownItems[i]).Checked=i==_settings.CleanupLevel;
            while(micMenu.DropDownItems.Count>0)
            {
                var old=micMenu.DropDownItems[0];
                micMenu.DropDownItems.RemoveAt(0);
                old.Dispose();
            }
            if(!micMenu.Enabled) return;
            if(!_layoutOnly) RefreshMicrophones();
            foreach(ComboBoxItem mic in MicrophoneSelector.Items)
            {
                var label=((string)mic.Content).Replace("&","&&");
                micMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem(label,null,(_,_)=>{
                    if(MicrophoneSelector.Items.Contains(mic)) MicrophoneSelector.SelectedItem=mic;
                }){Checked=mic==MicrophoneSelector.SelectedItem});
            }
        }
        menu.Opening+=(_,_)=>RefreshItems();
        return RefreshItems;
    }

    private void RefreshMicrophones()
    {
        _updatingSettings = true;
        try
        {
            MicrophoneSelector.Items.Clear();
            MicrophoneSelector.Items.Add(new ComboBoxItem { Content = "Windows default input", Tag = -1 });
            var selected = 0;
            for (var index = 0; index < WaveIn.DeviceCount; index++)
            {
                var name = WaveIn.GetCapabilities(index).ProductName;
                MicrophoneSelector.Items.Add(new ComboBoxItem { Content = name, Tag = index });
                if (_settings.MicrophoneName == name && (selected == 0 || index == _settings.MicrophoneIndex) ||
                    _settings.MicrophoneName is null && index == _settings.MicrophoneIndex)
                    selected = index + 1;
            }
            MicrophoneSelector.SelectedIndex = selected;
            MicrophoneSelector.ToolTip = selected == 0 && _settings.MicrophoneName is not null
                ? "The saved microphone is unavailable. Using the Windows default." : null;
        }
        catch (Exception ex)
        {
            MicrophoneSelector.SelectedIndex = 0;
            SettingsMessage.Text = ex.Message;
        }
        finally { _updatingSettings = false; }
    }

    private void SetStatus(State state, string title, string detail)
    {
        _state = state;
        RefreshAnimationState();
        UpdateControls();
        StateBadge.Text = state switch
        {
            State.Meeting => "Meeting · recording", State.Preparing => "Setting up", State.SetupError => "Setup needed", State.Recording => "Recording",
            State.Processing => "Processing", _ => _backendLabel
        };
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            state is State.Recording or State.Meeting ? "SystemFillColorCriticalBrush" : "AccentFillColorDefaultBrush");
        MainStatus.Text = title;
        StatusDetail.Text = detail;
        RecordSurface.IsEnabled = !_closing && (state is State.Ready or State.SetupError || state == State.Recording && !_held);
        RecordGlyph.Text = state == State.Recording ? "\uE71A" : "\uE720";
        RecordButtonText.Text = state switch
        {
            State.Meeting => "Dictation paused", State.Recording => _held ? "Recording" : "Stop recording", State.SetupError => "Retry setup",
            State.Preparing => "Preparing model", State.Processing => "Transcribing", _ => "Record here"
        };
        RecordButtonDetail.Text = state is State.Ready ? "Use the button to copy a transcript without pasting." : "";
        _tray?.Text = "Whisper Windows · " + StateBadge.Text;
    }

    private void RecordSurface_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        if (_state == State.SetupError) _modelTask = LoadModelAsync();
        else if (_state == State.Recording && !_held) StopCapture();
        else if (_state == State.Ready) BeginCapture(false);
    }

    private void BeginCapture(bool held)
    {
        if (_closing || _deleting || _answer != null || Tour.Visibility == Visibility.Visible || _state != State.Ready) return;

        var foreground = held ? PasteTarget.ForegroundWindow : IntPtr.Zero;
        var target = foreground != IntPtr.Zero && foreground != _windowSource?.Handle
            ? PasteTarget.CaptureAsync(foreground) : null;
        Capture? capture = null;
        try
        {
            if (WaveIn.DeviceCount == 0) throw new InvalidOperationException("Connect or enable a microphone in Windows Sound settings.");
            var device = GetCurrentMicrophone();
            capture = new Capture(device);
            capture.Input.RecordingStopped += (_, e) => Dispatcher.InvokeAsync(() => FinishCapture(capture, e.Exception));
            capture.Input.StartRecording();
            _capture = capture;
        }
        catch (Exception ex)
        {
            capture?.Dispose();
            SetStatus(State.Ready, "Couldn’t start the microphone", ex.Message);
            return;
        }

        _held = held;
        _pasteTarget = target;
        _elapsed.Restart();
        _lastVisualUpdate = -1000;
        SetStatus(State.Recording, "Listening · 00:00", held ? "Release the shortcut to transcribe." : "Select Stop recording when you’re done.");
        if (held) _overlay.ShowRecording();
        _captureTimer.Start();
    }

    private int GetCurrentMicrophone()
    {
        if (MicrophoneSelector.SelectedItem is not ComboBoxItem { Tag: int index } || index < 0)
            return -1;
        var name = (string) ((ComboBoxItem)MicrophoneSelector.SelectedItem).Content;
        if (index < WaveIn.DeviceCount && WaveIn.GetCapabilities(index).ProductName == name) return index;
        for (var candidate = 0; candidate < WaveIn.DeviceCount; candidate++)
            if (WaveIn.GetCapabilities(candidate).ProductName == name) return candidate;
        return -1;
    }

    private void UpdateCapture()
    {
        if (_capture is null || _state != State.Recording) return;
        _overlay.SetInputLevel(_capture.Level);
        if (_elapsed.ElapsedMilliseconds - _lastVisualUpdate >= 1000)
        {
            bool silent=_capture.Silent;
            if(_held) _overlay.WarnSilent(silent);
            StatusDetail.Text=silent ? "No microphone signal. Check your mute switch or input device." :
                _held ? "Release the shortcut to transcribe." : "Select Stop recording when you’re done.";
            MainStatus.Text = $"Listening · {_elapsed.Elapsed:mm\\:ss}";
            _lastVisualUpdate = _elapsed.ElapsedMilliseconds;
        }
        if (_elapsed.Elapsed >= RecordingLimit || _capture.Error is not null ||
            _held && !(_registeredShortcut?.IsHeld() ?? false))
            StopCapture();
    }

    private void StopCapture()
    {
        var capture = _capture;
        if (_state != State.Recording || capture is null) return;
        _captureTimer.Stop();
        _elapsed.Stop();
        SetStatus(State.Processing, "Transcribing", "Processing your recording on this PC.");
        if (_overlay.IsVisible) _overlay.ShowTranscribing();
        try { capture.Input.StopRecording(); }
        catch (Exception ex) { FinishCapture(capture, ex); }
    }

    private void FinishCapture(Capture capture, Exception? error)
    {
        if (_capture != capture) return;
        _capture = null;
        _captureTimer.Stop();
        _elapsed.Stop();
        if (_state == State.Recording)
        {
            SetStatus(State.Processing, "Transcribing", "Processing your recording on this PC.");
            if (_overlay.IsVisible) _overlay.ShowTranscribing();
        }
        _processing = CompleteCaptureAsync(capture, error, _pasteTarget);
    }

    private async Task CompleteCaptureAsync(Capture capture, Exception? error, Task<PasteTarget?>? target)
    {
        var showResult = false;
        try
        {
            if (_closing) return;
            if ((error ?? capture.Error) is Exception captureError)
                throw new InvalidOperationException("The microphone stopped. " + captureError.Message, captureError);
            capture.Complete();
            if (capture.Audio.Length < 8000)
            {
                SetStatus(State.Ready, "Recording was too short", "Hold the shortcut a little longer.");
                _overlay.ShowResult(OverlayResult.TooShort);
                showResult = true;
                return;
            }
            if (!capture.HasSignal)
            {
                SetStatus(State.Ready, "No microphone signal detected", "Check whether your microphone is muted.");
                _overlay.ShowResult(OverlayResult.NoSignal);
                showResult = true;
                return;
            }

            var token = _shutdown.Token;
            var speechClock=Stopwatch.StartNew();
            var transcript = await Task.Run(async () =>
            {
                capture.Audio.Position = 0;
                using var reader = new WaveFileReader(new IgnoreDisposeStream(capture.Audio));
                var provider = Meeting.Mono(reader.ToSampleProvider(), reader.WaveFormat);
                var raw = new float[Math.Max(1, (int)(reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign)))];
                int total = 0;
                while (total < raw.Length)
                {
                    int n = provider.Read(raw, total, raw.Length - total);
                    if (n == 0) break;
                    total += n;
                }
                var (samples, _) = Meeting.TrimSilence(raw, total);
                if (samples.Length < 1600) return "";
                var builder = _model!.CreateBuilder().WithLanguage("en")
                    .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8));
                if (samples.Length <= 16000 * 30) builder.WithNoContext();
                if (samples.Length < 16000 * 20)
                    builder.WithAudioContextSize(Math.Clamp((samples.Length / 320 + 127) / 64 * 64, 256, 1500));
                using var processor = builder.Build();
                var text = new StringBuilder();
                await foreach (var segment in processor.ProcessAsync(samples, token)) text.Append(segment.Text);
                return text.ToString().Trim();
            }, token);
            token.ThrowIfCancellationRequested();
            if (!TranscriptClipboard.HasWords(transcript))
            {
                SetStatus(State.Ready, "No words recognized", "Nothing copied. Check your microphone in Settings and try again.");
                _overlay.ShowResult(OverlayResult.NoSpeech);
                showResult = true;
                return;
            }

            if(capture.Audio.Length>=64000 && _settings.CountUsage)
            {
                if(_speechCosts.Count>=5) _speechCosts.Dequeue();
                _speechCosts.Enqueue(speechClock.Elapsed.TotalSeconds*32000/capture.Audio.Length);
                ShowHardwareGuide();
            }
            transcript=TextRules.Cleanup(transcript,_settings.CleanupLevel);
            transcript=SpokenText.Apply(transcript,_settings.SpokenLists,_settings.SmartFormat,_settings.SmartEdit);
            transcript=new TextRules(_settings.Spellings).Correct(transcript);
            if (!TranscriptClipboard.HasWords(transcript))
            {
                SetStatus(State.Ready,"No text left after edits","Nothing copied.");
                _overlay.ShowResult(OverlayResult.NoSpeech);
                showResult = true;
                return;
            }
            string? saveError = null;
            var item = new Dictation(DateTime.Now, transcript, Guid.NewGuid());
            if (_settings.Persist)
            {
                try { await SaveDictation(item, token); item = item with { Saved = true }; }
                catch (Exception ex) { saveError = ex.Message; }
            }
            _history.Insert(0, item);
            while (_history.Count > 50) _history.RemoveAt(_history.Count - 1);
            UpdateHistory();
            TrackUsage(transcript,_elapsed.Elapsed);
            var copied = await TryCopyAsync(transcript, token);
            var result = copied ? await PasteTarget.TryPasteAsync(target, token, transcript) : PasteOutcome.NoTarget;
            token.ThrowIfCancellationRequested();
            // Finding and checking the paste target can take over a second.
            if (copied && target != null)
                copied = await TranscriptClipboard.MatchesAsync(transcript, System.Windows.Clipboard.GetText, token);
            var title = !copied ? "Clipboard copy unconfirmed" : result == PasteOutcome.Sent ? "Paste sent" : "Copied to clipboard";
            var detail = !copied ? "Go to Record → Recent dictations and select Copy."
                : result == PasteOutcome.Sent ? "The transcript is also on the clipboard."
                : result == PasteOutcome.Blocked ? "The paste shortcut could not be sent."
                : "No matching text field was available for automatic paste.";
            SetStatus(State.Ready, title, saveError == null ? detail : detail + " Could not save dictation. " + saveError);
            _overlay.ShowResult(!copied ? OverlayResult.TranscriptReady
                : result == PasteOutcome.Sent ? OverlayResult.PasteSent : OverlayResult.Copied);
            showResult = true;
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex)
        {
            if (!_closing) SetStatus(State.Ready, "Dictation couldn’t finish", ex.Message);
        }
        finally
        {
            capture.Dispose();
            if (!showResult) _overlay.DismissWithoutResult();
        }
    }

    private bool TryRegisterShortcut(DictationShortcut shortcut, bool meeting)
    {
        if (_windowSource is null || !shortcut.IsValid) return false;
        ref var registered = ref (meeting ? ref _registeredMeeting : ref _registeredShortcut);
        ref var id = ref (meeting ? ref _meetingHotkeyId : ref _hotkeyId);
        if (registered == shortcut) return true;
        if (shortcut == (meeting ? _registeredShortcut : _registeredMeeting)) return false;
        // Swap between two IDs per action. A rejected binding leaves the working one active.
        var firstId = id>=3 ? 3 : 1; // A restored pair can swap the two registered actions.
        var nextId = id == firstId ? firstId + 1 : firstId;
        if (!RegisterHotKey(_windowSource.Handle, nextId, (uint)shortcut.Modifiers | DictationShortcut.NoRepeat, (uint)shortcut.Key))
            return false;
        if (registered != null) UnregisterHotKey(_windowSource.Handle, id);
        id = nextId;
        registered = shortcut;
        return true;
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message is 0x001A or 0x0218 or 0x031A)
            Dispatcher.InvokeAsync(ApplyGlass, DispatcherPriority.Background);
        if (message != HotkeyMessage) return IntPtr.Zero;
        var id = wParam.ToInt32();
        var shortcut = id == _hotkeyId ? _registeredShortcut : id == _meetingHotkeyId ? _registeredMeeting : null;
        if (shortcut is not { } binding) return IntPtr.Zero;
        handled = true;
        if (_closing || _answer!=null || (Tour.Visibility == Visibility.Visible && _listening != TourKeys)) return IntPtr.Zero;
        if (_listening != null)
        {
            AssignShortcut(binding);
            return IntPtr.Zero;
        }
        if (id == _meetingHotkeyId) ToggleMeeting();
        else if (binding.IsHeld()) BeginCapture(true);
        return IntPtr.Zero;
    }

    private void Shortcut_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ((TextBox)sender).Focus();
    }

    private void Shortcut_Focused(object sender, KeyboardFocusChangedEventArgs e)
    {
        _listening = (TextBox)sender;
        _shortcutTimer.Start();
        _listening.Text = "Press shortcut…";
        _lastShortcutKey = 0;
        if (_listening == TourKeys)
        {
            TourKeyWarning.Visibility = Visibility.Collapsed;
            TourKeyHint.Text = "Use Win, Ctrl or Alt with a key. Press Esc to cancel.";
            return;
        }
        ShortcutWarning.Visibility = Visibility.Collapsed;
        ShortcutHelp.Text = "Use Win, Ctrl or Alt with a key. Press Esc to cancel.";
    }

    // Another registered global chord can consume WPF's KeyDown. Check
    // only while this specific shortcut field has focus, never when idle.
    private void CheckReservedShortcut(object? sender,EventArgs e)
    {
        if (!IsActive || _listening?.IsKeyboardFocused != true)
        {
            _shortcutTimer.Stop();
            return;
        }
        var mods = DictationShortcut.HeldModifiers();
        if ((mods & ~ShortcutModifiers.Shift) == 0)
        {
            _lastShortcutKey = 0;
            if (_listening.Text != "Press shortcut…") _listening.Text = "Press shortcut…";
            return;
        }
        var key = Array.Find(TriggerKeys, PasteTarget.IsDown);
        if (key != 0 && key != _lastShortcutKey) AssignShortcut(new DictationShortcut(key,mods));
        _lastShortcutKey = key;
    }

    private void Shortcut_Blur(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_listening == sender) CancelShortcutChange();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if(_answer!=null)
        {
            if(e.Key==Key.Escape) { _answer.TrySetResult(false); e.Handled=true; }
            return;
        }
        if (_listening == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return;
        e.Handled = true;
        if (key == Key.Escape) { CancelShortcutChange(); return; }
        if (e.IsRepeat) return;
        var modifiers = DictationShortcut.HeldModifiers();
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.LeftShift or Key.RightShift)
        {
            _listening.Text = DictationShortcut.KeyLabel(modifiers);
            return;
        }
        AssignShortcut(new DictationShortcut(KeyInterop.VirtualKeyFromKey(key), modifiers));
    }

    private void AssignShortcut(DictationShortcut shortcut)
    {
        _lastShortcutKey = shortcut.Key;
        bool tour = Tour.Visibility == Visibility.Visible;
        bool meeting = tour ? _step == 2 : _listening == MeetingKeys;
        if (!shortcut.IsValid)
        {
            ShowShortcutWarning("Use Win, Ctrl or Alt with a letter, number, punctuation key or F1–F11.");
            return;
        }
        if (shortcut == (meeting ? _settings.Shortcut : _settings.MeetingShortcut))
        {
            ShowShortcutWarning(meeting ? "Already assigned to dictation. Try another shortcut."
                : "Already assigned to meetings. Try another shortcut.");
            return;
        }
        if (!TryRegisterShortcut(shortcut, meeting))
        {
            ShowShortcutWarning($"{shortcut.Display()} is reserved or in use. Choose another shortcut.");
            return;
        }
        if (meeting)
        {
            _settings.MeetingVirtualKey = shortcut.Key;
            _settings.MeetingModifiers = shortcut.Modifiers;
        }
        else
        {
            _settings.TriggerVirtualKey = shortcut.Key;
            _settings.TriggerModifiers = shortcut.Modifiers;
        }
        if (_listening != null) CancelShortcutChange();
        else UpdateShortcutLabel();
        var saved = SaveSettings();
        if (tour)
        {
            TourKeyHint.Text = saved ? "Shortcut saved. Choose Next to continue." : "Shortcut active for this session only.";
            TourNext.Focus();
        }
        else ShortcutHelp.Text = saved ? "Shortcut saved. Click either field to change it."
            : "Shortcut active for this session only. Settings could not be saved.";
    }

    private void ShowShortcutWarning(string text)
    {
        if (_listening != null) _listening.Text = "Try again…";
        if (Tour.Visibility == Visibility.Visible && _step is 1 or 2)
        {
            TourKeyWarning.Text = text;
            TourKeyWarning.Visibility = Visibility.Visible;
            return;
        }
        ShortcutWarning.Text = text;
        ShortcutWarning.Visibility = Visibility.Visible;
    }

    private void CancelShortcutChange()
    {
        if (_listening == null) return;
        _shortcutTimer.Stop();
        var field = _listening;
        _listening = null;
        if (field.IsKeyboardFocused) Keyboard.ClearFocus();
        UpdateShortcutLabel();
    }

    private void UpdateShortcutLabel()
    {
        UpdateTourShortcut();
        DictationKeys.Text = _settings.Shortcut.Display();
        MeetingKeys.Text = _settings.MeetingShortcut.Display();
        HotkeyHint.Text = _registeredShortcut == null ? "Shortcut unavailable" : DictationKeys.Text;
        MeetingHint.Text = _registeredMeeting == null ? "Shortcut unavailable" : MeetingKeys.Text;
        ShortcutHelp.Text = "Click a shortcut and press the new keys. Changes save automatically.";
        ShortcutWarning.Visibility = Visibility.Collapsed;
        if (_windowSource == null) return;
        if (_registeredShortcut == null || _registeredMeeting == null)
        {
            var missing = new List<string>();
            if (_registeredShortcut == null) missing.Add(DictationKeys.Text);
            if (_registeredMeeting == null) missing.Add(MeetingKeys.Text);
            ShortcutWarning.Text = "Unavailable shortcut · " + string.Join(" / ", missing) + ". Click to reassign.";
            ShortcutWarning.Visibility = Visibility.Visible;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => CancelShortcutChange();
    private void HomeNav_Click(object sender, RoutedEventArgs e) => SetActivePage(false);
    private void SettingsNav_Click(object sender, RoutedEventArgs e) => SetActivePage(true);

    private void SetActivePage(bool settings)
    {
        if (!settings) CancelShortcutChange();
        _search?.Cancel();
        DictionaryPage.Visibility=KeysPage.Visibility=DocsPage.Visibility=AnalyticsPage.Visibility=Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Collapsed;
        LibraryNav.IsChecked = false;
        HomePage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        if(settings) ShowHardwareGuide();
        PageTitle.Text = settings ? "Settings" : "Record";
        HomeNavButton.IsChecked = !settings;
        SettingsNavButton.IsChecked = settings;
    }

    internal void BringToFront()
    {
        if (_closing) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void RequestExternalQuit() => _ = QuitAsync();

    private void ShowPage(bool settings)
    {
        if (_closing) return;
        if (_answer == null) SetActivePage(settings);
        BringToFront();
    }

    private void RefreshMicrophones_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void MicrophoneSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSettings || _settings is null || MicrophoneSelector.SelectedItem is not ComboBoxItem { Tag: int index } item) return;
        _settings.MicrophoneIndex = index;
        _settings.MicrophoneName = index >= 0 ? (string)item.Content : null;
        MicrophoneSelector.ToolTip = null;
        SaveSettings();
    }

    private void StartupCheckbox_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSettings || _settings is null || _settings.StartAtLogin == StartupCheckbox.IsChecked) return;
        var enabled = StartupCheckbox.IsChecked == true;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (enabled) key.SetValue("Whisper Windows", $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue("Whisper Windows", throwOnMissingValue: false);
            _settings.StartAtLogin = enabled;
            SaveSettings();
        }
        catch (Exception ex)
        {
            _updatingSettings = true;
            StartupCheckbox.IsChecked = _settings.StartAtLogin;
            _updatingSettings = false;
            SettingsMessage.Text = ex.Message;
        }
    }

    private void UpdateHistory()
    {
        if (LibraryPage.IsVisible) Search();
        HistoryList.ItemsSource=_history.Take(5).ToArray();
        HistoryEmptyText.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistoryButton.IsEnabled = _history.Count != 0;
        ClearHistoryButton.Visibility = _history.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_closing || _deleting || _saving.Count != 0) return;
        _history.Clear();
        Candidates.ItemsSource=null;
        Heard.Clear(); Spelling.Clear(); LearnStatus.Text="";
        Files.ItemsSource=null;
        ClearPreview();
        UpdateHistory();
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_state is not State.Processing && sender is Button { Tag: string transcript }) await CopyAsync(transcript);
    }

    private async Task CopyAsync(string transcript)
    {
        var copied = await TryCopyAsync(transcript, CancellationToken.None);
        if (_state == State.Ready && !_closing)
            StatusDetail.Text = copied ? "Dictation copied to the clipboard." : "Could not verify clipboard text. Try Copy again.";
    }

    private static Task<bool> TryCopyAsync(string text, CancellationToken token) =>
        TranscriptClipboard.CopyAsync(text, TranscriptClipboard.SetTextDirect, System.Windows.Clipboard.GetText, token);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        if(_answer!=null) { e.Cancel=true; _answer.TrySetResult(false); return; }
        e.Cancel = true;
        if (_state == State.Recording && !_held) StopCapture();
        _reader?.Close();
        if (!_closing) Hide();
    }

    internal void HandleSessionEnding()
    {
        if (_closing) return;
        _closing = true;
        _answer?.TrySetResult(false);
        _animationClock.Stop();
        _captureTimer.Stop();
        _work?.Cancel();
        _search?.Cancel();
        _previewLoad?.Cancel();
        _update?.Cancel();
        _shutdown.Cancel();
        try { _capture?.Dispose(); } catch (Exception) { }
        try { _meeting?.PreserveAudio(); _meeting?.Dispose(); } catch (Exception) { }
        try { _tray.Visible = false; } catch (Exception) { }
    }

    private async Task QuitAsync()
    {
        if (_closing) return;
        if (_meeting != null || (_transcribing && _meetingTask is { IsCompleted:false }))
        {
            ShowPage(false);
            MeetingStatus.Text = "Stop recording and let the transcript finish before quitting. You can skip the summary.";
            return;
        }
        _answer?.TrySetResult(false);
        _closing = true;
        UpdateControls();
        try
        {
            CloseIndicator();
            _reader?.Close();
            _animationClock.Stop();
            CancelShortcutChange();
            _work?.Cancel();
            _search?.Cancel();
            _previewLoad?.Cancel();
            _update?.Cancel();
            _captureTimer.Stop();
            _overlay.HideRecording();
            _shutdown.Cancel();
            var capture = _capture;
            _capture = null;
            try { capture?.Dispose(); } catch (Exception) { }

            static async Task AwaitSafe(Task? task)
            {
                if (task is null) return;
                try { await task; }
                catch (Exception) { }
            }
            await AwaitSafe(_processing);
            await AwaitSafe(_setupTask);
            await AwaitSafe(_cleanupTask);
            await AwaitSafe(_modelTask);
            await AwaitSafe(_meetingTask);
            await AwaitSafe(_updateTask);
            await AwaitSafe(_deleteTask);
            await AwaitSafe(_labelTask);
            await AwaitSafe(_readerEditTask);
            foreach (var saveTask in _saveTasks.ToArray()) await AwaitSafe(saveTask);
        }
        finally
        {
            try { _model?.Dispose(); } catch (Exception) { }
            if (_windowSource is not null)
            {
                if (_registeredShortcut != null) UnregisterHotKey(_windowSource.Handle, _hotkeyId);
                if (_registeredMeeting != null) UnregisterHotKey(_windowSource.Handle, _meetingHotkeyId);
            }
            _tray.Visible = false;
            _tray.Dispose();
            _trayMenu.Dispose();
            _trayIcon.Dispose();
            _overlay.Close();
            _shutdown.Dispose();
            _allowClose = true;
            Close();
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    private enum State { Meeting, Preparing, SetupError, Ready, Recording, Processing }

    public sealed record Dictation(DateTime Recorded, string Transcript, Guid Id, bool Saved = false)
    {
        public string Timestamp => Recorded.ToString("t");
        public bool CanSave => !Saved;
        public string SaveLabel => Saved ? "Saved" : "Save";
        internal string FileName => $"Whisper Dictation {Recorded:yyyy-MM-dd HH-mm-ss} {Id:N}.md";

        internal async Task WriteAsync(string folder, CancellationToken token)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder,FileName);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temp,Transcript,token);
                token.ThrowIfCancellationRequested();
                File.Move(temp,path);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal sealed class UserSettings
    {
        public int MicrophoneIndex { get; set; } = -1;
        public string? MicrophoneName { get; set; }
        public int TriggerVirtualKey { get; set; } = DictationShortcut.DefaultKey;
        public ShortcutModifiers TriggerModifiers { get; set; } = DictationShortcut.DefaultModifiers;
        [System.Text.Json.Serialization.JsonIgnore]
        public DictationShortcut Shortcut => new(TriggerVirtualKey, TriggerModifiers);
        public int? MeetingVirtualKey { get; set; }
        public ShortcutModifiers MeetingModifiers { get; set; } = DictationShortcut.DefaultModifiers;
        [System.Text.Json.Serialization.JsonIgnore]
        public DictationShortcut MeetingShortcut => new(MeetingVirtualKey ?? DictationShortcut.MeetingKey, MeetingModifiers);

        public void UpgradeShortcuts()
        {
            // Previous versions had no meeting binding. Only migrate the old default once.
            if (!Shortcut.IsValid || (MeetingVirtualKey == null &&
                Shortcut == new DictationShortcut(0x78, DictationShortcut.DefaultModifiers)))
            {
                TriggerVirtualKey = DictationShortcut.DefaultKey;
                TriggerModifiers = DictationShortcut.DefaultModifiers;
            }
            if (!MeetingShortcut.IsValid)
            {
                MeetingVirtualKey = DictationShortcut.MeetingKey;
                MeetingModifiers = DictationShortcut.DefaultModifiers;
            }
            MeetingVirtualKey ??= DictationShortcut.MeetingKey;
        }

        public bool TourSeen { get; set; }
        public string? Folder { get; set; }
        public string? Speech { get; set; }
        public string Device { get; set; } = "auto";
        public string? Summary { get; set; }
        public string Animation { get; set; } = "Default";
        public string Appearance { get; set; } = "System";
        public BarPlacement? MeetingPosition { get; set; }
        public bool CountUsage { get; set; } = true;
        public List<UsageDay> ActivityDays { get; set; } = [];
        public bool SpokenLists { get; set; }
        public bool SmartFormat { get; set; }
        public bool SmartEdit { get; set; }
        public int AutoCutoffMinutes {get;set;}
        public int CleanupLevel { get; set; }
        public Dictionary<string,string> Spellings { get; set; } = [];
        public bool Clean { get; set; }
        public bool MeetingMic { get; set; } = true;
        public int VoiceMode { get; set; }
        public int Template { get; set; }
        public bool Excerpts { get; set; }
        public string? ModelFolder { get; set; }
        public string? ManagedId { get; set; }
        public bool DetectSpeakers { get; set; } = true;
        public bool MeetingPC { get; set; } = true;
        public bool Persist { get; set; }
        public bool StartAtLogin { get; set; }
    }

    private sealed class Capture : IDisposable
    {
        private readonly WaveFileWriter _writer;
        private float _level;
        private readonly long _started=Environment.TickCount64;
        private long _lastSignal;
        internal bool Silent=>MicSignal.Silent(Environment.TickCount64-_started,Interlocked.Read(ref _lastSignal),false);
        private bool _hasSignal;
        private bool _complete;
        private Exception? _error;
        public WaveInEvent Input { get; }
        public MemoryStream Audio { get; } = new();
        public float Level => Volatile.Read(ref _level);
        public bool HasSignal => Volatile.Read(ref _hasSignal);
        public Exception? Error => Volatile.Read(ref _error);

        public Capture(int device)
        {
            Input = new WaveInEvent { DeviceNumber = device, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 60 };
            _writer = new WaveFileWriter(new IgnoreDisposeStream(Audio), Input.WaveFormat);
            Input.DataAvailable += OnData;
        }

        private void OnData(object? sender, WaveInEventArgs e)
        {
            try
            {
                var count = e.BytesRecorded / 2;
                if (count == 0) return;
                if (Audio.Length >= 32000 * RecordingLimit.TotalSeconds) return;
                _writer.Write(e.Buffer, 0, e.BytesRecorded);
                double sum = 0;
                for (var index = 0; index < count; index++)
                {
                    var sample = BitConverter.ToInt16(e.Buffer, index * 2) / 32768d;
                    sum += sample * sample;
                }
                var rms = (float)Math.Sqrt(sum / count);
                if (rms >= 0.001f)
                {
                    Volatile.Write(ref _hasSignal,true);
                    Interlocked.Exchange(ref _lastSignal,Environment.TickCount64-_started);
                }
                // Compress the visual meter's range so normal speech moves the wave visibly.
                var displayLevel = MathF.Pow(Math.Clamp((rms - .0015f) / .115f, 0f, 1f), .58f);
                Volatile.Write(ref _level, displayLevel);
            }
            catch (Exception ex) { Volatile.Write(ref _error, ex); }
        }

        public void Complete()
        {
            if (_complete) return;
            _complete = true;
            try { Input.Dispose(); }
            finally { _writer.Dispose(); }
            // Finalizing the WAV leaves the stream past its header. Whisper reads from the current position.
            Audio.Position = 0;
        }

        public void Dispose()
        {
            try { Complete(); }
            catch (Exception ex) { Volatile.Write(ref _error, ex); }
            finally { Audio.Dispose(); }
        }
    }
}
