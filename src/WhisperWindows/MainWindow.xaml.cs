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
    internal static readonly TimeSpan RecordingLimit = TimeSpan.FromMinutes(3);

    private readonly string _data = ResolveDataFolder();
    private readonly List<Dictation> _history = [];
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Stopwatch _elapsed = new();
    private readonly DispatcherTimer _captureTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly RecordingOverlay _overlay = new();
    private readonly UserSettings _settings;
    private readonly WinForms.NotifyIcon _tray;
    private readonly WinForms.ContextMenuStrip _trayMenu;
    private readonly WinForms.ToolStripMenuItem _trayCopy;
    private readonly System.Drawing.Icon _trayIcon;
    private readonly System.Drawing.Icon _trayRecordingIcon;
    private readonly SettingsWriter _settingsWriter = new();
    private readonly DispatcherTimer _saveDebounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Task _bgSaveTask = Task.CompletedTask;
    private bool _savePending;
    private bool _firstLoadDone;
    private bool _recoveryPending;
    private readonly HashSet<string> _offeredRecordings=new(StringComparer.Ordinal);
    private bool _checkingRecovery;
    private string? _settingsNotice;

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
    private IDisposable? _model;
    private Capture? _capture;
    private Task<PasteTarget?>? _pasteTarget;
    private State _state = State.Preparing;
    private long _lastVisualUpdate;

    private static string ResolveDataFolder()
    {
#if DEBUG
        for (var root = new DirectoryInfo(AppContext.BaseDirectory); root != null; root = root.Parent)
            if (File.Exists(Path.Combine(root.FullName,"src","WhisperWindows","WhisperWindows.csproj")))
                return Path.Combine(root.FullName,"local-data");
#endif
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
        TranscriptSelection.Attach(Preview,OpenSelectedTurn,message=>LibraryStatus.Text=message);
        TranscriptSelection.ProtectEditor(ReviewPanel,message=>LibraryStatus.Text=message);
        if(!layoutOnly)
        {
            var work=SystemParameters.WorkArea;
            var size=InitialSize(work.Width,work.Height);
            MinWidth=Math.Min(MinWidth,size.Width);
            MinHeight=Math.Min(MinHeight,size.Height);
            Width=size.Width;
            Height=size.Height;
        }
        if(!layoutOnly) AppLog.Configure(_data);
        _settings = layoutOnly ? new UserSettings() : LoadSettingsFrom(_data, out _settingsNotice);
        _saveDebounce.Tick += (_, _) => FlushSaveBackground();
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
        VoiceLimit.ItemsSource=new[]{"Auto"}.Concat(Enumerable.Range(1,Meeting.MaximumSpeakers).Select(n=>$"Up to {n}")).ToArray();
        VoiceLimit.SelectedIndex=0;
        LibraryTemplate.ItemsSource=NoteStyle.ItemsSource=Notes.Templates;
        NoteStyle.SelectedIndex=Math.Clamp(_settings.Template,0,Notes.Templates.Length-1);
        LibraryTemplate.SelectedIndex=NoteStyle.SelectedIndex;
        CohereLanguage.ItemsSource=TourCohereLanguage.ItemsSource=CohereOptions;
        TourTinyLanguage.ItemsSource=TinyOptions;
        RefreshMeetingAsr();
        VoiceMode.ItemsSource=new[]{"Auto","Fast","Detailed","Off"};
        VoiceMode.SelectedIndex=_settings.DetectSpeakers ? Math.Clamp(_settings.VoiceMode,0,3) : 3;
        if(!_settings.MeetingMic && !_settings.MeetingPC)
        {
            NoteStyle.SelectedIndex=-1;
            Sources.Text="Choose a preset to record.";
        }
        else UpdateSources();
        _changingSources=false;
        InitAnimations(layoutOnly);
        // The theme gives these sections small corners. Match the cards around them.
        foreach(var section in new[]{HardwareGuide,ModelDownloads,AppDataSection,TourAdvanced})
        {
            section.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));
            section.Expanded+=(_,_)=>section.SetValue(Border.CornerRadiusProperty,new CornerRadius(12,12,0,0));
            section.Collapsed+=(_,_)=>section.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));
        }
        VersionText.Text = "Version " + Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0].Replace("-preview.", " Preview ");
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
            _trayRecordingIcon=null!;
            _trayCopy=null!;
            _trayMenu=null!;
            DirectTypeCheckbox.IsChecked=_settings.DirectType;
            ShowSpeechChoice(Primary);
            InitSummaries();
            SetActivePage(false);
            SetStatus(State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
            UpdateShortcutLabel();
            return;
        }
        _idleTimer.Tick+=(_,_)=>ReleaseIdleModel();
        InitNotes();
        HistoryList.ItemsSource = _history.Take(5).ToArray();
        _shortcutTimer.Tick += CheckReservedShortcut;
        _captureTimer.Tick += (_, _) => UpdateCapture();
        RefreshMicrophones();
        _updatingSettings = true;
        StartupCheckbox.IsChecked = _settings.StartAtLogin;
        DirectTypeCheckbox.IsChecked = _settings.DirectType;
        _updatingSettings = false;
        if (_settingsNotice != null) SettingsMessage.Text = _settingsNotice;
        UpdateShortcutLabel();
        SetActivePage(false);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "whisper-windows-neon.ico");
        Icon = BitmapFrame.Create(new Uri(iconPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        _trayIcon = new System.Drawing.Icon(iconPath);
        _trayRecordingIcon = CreateRecordingTrayIcon(_trayIcon);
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
        IsVisibleChanged += (_,_)=>CheckRecoveryWhenReady();
    }

    internal bool CanStartHidden => _settings.TourSeen;

    internal void StartInBackground()
    {
        if (_firstLoadDone) return;
        _firstLoadDone = true;
        _ = AppRelease.RemoveOldInstallers(Path.Combine(_data, "Temp"));
        _recoveryPending=true;
        _modelTask = PrepareModelAsync(null,null,background:true);
    }

    private async void FirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FirstLoad;
        if (_firstLoadDone)
        {
            ApplyGlass();
            return;
        }
        _firstLoadDone = true;
        _=AppRelease.RemoveOldInstallers(Path.Combine(_data,"Temp"));
        ApplyGlass();
        if (!_settings.TourSeen)
        {
            // Before the first speech load, use the same device preference and
            // candidate order as the factory. A failed probe stays CPU-safe.
            try
            {
                var preference=_settings.Device??SpeechDevice.Auto.Id;
                var devices=await Task.Run(()=>SpeechDevice.Discover(preference==SpeechDevice.Cpu.Id));
                _setupDevice=SpeechDevice.Candidates(devices,preference).First();
            }
            catch(Exception) { _setupDevice=SpeechDevice.Cpu; }
            if(!_closing) OpenTour();
        }
        else
        {
            _recoveryPending=true;
            _modelTask=LoadModelAsync();
        }
    }

    // Sign-in may prepare the app long before a window is shown. Recheck on
    // visibility and readiness so a first hotkey recording can finish first.
    private bool CanOfferRecovery=>_recoveryPending && !_closing && IsVisible &&
        _state==State.Ready && SpeechReady && _meeting==null && _work==null &&
        _answer==null && Tour.Visibility!=Visibility.Visible;

    private async void CheckRecoveryWhenReady()
    {
        if(_checkingRecovery || !CanOfferRecovery) return;
        _checkingRecovery=true;
        try { await CheckRecoverableMeetingsAsync(); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { if(!_closing) MeetingStatus.Text="Check temporary recording files. "+ex.Message; }
        finally { _checkingRecovery=false; }
    }

    private async Task CheckRecoverableMeetingsAsync()
    {
        var temp = Path.Combine(_data, "Temp");
        Meeting.RecoverySession[] sessions;
        try { sessions = await Task.Run(() => Meeting.FindRecoverableSessions(temp,_offeredRecordings)); }
        catch (Exception) { return; }
        if (!CanOfferRecovery) return;
        for(int i=0;i<sessions.Length;i++)
        {
            if(!CanOfferRecovery) return;
            var session=sessions[i];
            var when=session.StartedUtc.ToLocalTime().ToString("g");
            var dur=Clock(session.EstimatedDuration);
            var tracks=string.Join(" + ",session.Tracks.Select(t=>t.Label));
            string kind=session.Memo ? "voice memo" : "meeting";
            bool recover=await ConfirmAsync($"Recover unfinished {kind}?",
                $"Started   {when}\nLength   ~{dur}\nTracks   {tracks}\n\nTranscribe the saved audio now?",
                "Recover",cancel:"Other options");
            if(!CanOfferRecovery) return;
            _offeredRecordings.Add(session.SessionId);
            _recoveryPending=i+1<sessions.Length;
            if(recover)
            {
                _meetingTask = RecoverMeetingAsync(session);
                return;
            }
            if(await ConfirmAsync($"Keep this {kind} for later?",
                $"The audio from {when} will stay in Temp until you recover or delete it. You’ll be asked again next time you open the app.",
                "Delete",cancel:"Keep for later"))
                await Task.Run(()=>Meeting.DiscardRecovery(session));
        }
        _recoveryPending=false;
    }

    internal static string BuildDiagnosticsReport(
        string version, string speechModel, string deviceLabel, string summaryModel,
        string overlayStyle, string overlayPosition, string indicatorTheme, string processingTheme,
        bool directType, string? logPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Whisper Windows: {version}");
        sb.AppendLine($"OS: {Environment.OSVersion.VersionString} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"CPU Threads: {Environment.ProcessorCount} · Free RAM: {Notes.FreeGB():0.0} GB");
        sb.AppendLine($"Speech model: {speechModel} · Device: {deviceLabel}");
        sb.AppendLine($"Summary model: {summaryModel}");
        sb.AppendLine($"Indicator: {overlayStyle} · {overlayPosition} · Theme: {indicatorTheme} · Transcribing: {processingTheme}");
        sb.AppendLine($"DirectType: {directType}");
        if (!string.IsNullOrEmpty(logPath) && File.Exists(logPath))
        {
            try
            {
                var lines = File.ReadAllLines(logPath);
                var tail = lines.Length > 30 ? lines[^30..] : lines;
                if (tail.Length > 0)
                {
                    sb.AppendLine("--- Recent log (redacted) ---");
                    foreach (var line in tail) sb.AppendLine(AppLog.Redact(line));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return sb.ToString().TrimEnd();
    }

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";
        var speech = Primary.Name;
        var summary = _settings.Excerpts ? "Source excerpts" : (_settings.Summary ?? "None");
        var report = BuildDiagnosticsReport(version, speech, _backendLabel, summary,
            _settings.OverlayStyle, _settings.OverlayPosition, _settings.IndicatorTheme, _settings.ProcessingTheme,
            _settings.DirectType, AppLog.LogPath);
        try
        {
            TranscriptClipboard.SetText(report, excludeFromHistory: true);
            DiagnosticsStatus.Text = "Diagnostics copied to clipboard. No transcripts or audio included.";
        }
        catch (Exception ex)
        {
            DiagnosticsStatus.Text = "Could not copy diagnostics: " + ex.Message;
        }
    }

    internal static UserSettings LoadSettingsFrom(string dataDirectory, out string? notice)
    {
        notice = null;
        var path = Path.Combine(dataDirectory, "settings.json");
        var lastGood = Path.Combine(dataDirectory, "settings.lastgood.json");

        UserSettings? TryRead(string file)
        {
            if (!File.Exists(file)) return null;
            var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(file));
            if (settings is null) return null;
            settings.UpgradeShortcuts();
            settings.MigrateIndicatorOptions();
            if (!IdleChoices.Contains(settings.IdleMinutes)) settings.IdleMinutes = UserSettings.DefaultIdleMinutes;
            if (settings.Clean) { settings.CleanupLevel = 2; settings.Clean = false; }
            if (!Cutoffs.Contains(settings.AutoCutoffMinutes)) settings.AutoCutoffMinutes = 0;
            settings.CleanupLevel = Math.Clamp(settings.CleanupLevel, 0, 3);
            if (!TextRules.Valid(settings.Spellings)) settings.Spellings = [];
            settings.Snippets = VoiceSnippets.Load(settings.Snippets);
            // Early previews did not save the original default model.
            if (settings.TourSeen && settings.Speech == null && File.Exists(Path.Combine(
                settings.ModelFolder ?? Path.Combine(dataDirectory, "Models"), ModelFile.Speech[0].Name)))
                settings.Speech = ModelFile.Speech[0].Name;
            return settings;
        }

        // An antivirus or sync client can hold the file for a moment at sign-in.
        UserSettings? ReadPatiently(string file)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return TryRead(file); }
                catch (Exception ex) when (attempt < 4 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(150); }
            }
        }

        try
        {
            if (!File.Exists(path))
            {
                var recovered = TryRead(lastGood);
                if (recovered is not null)
                {
                    notice = "Settings file was missing; restored your last working settings.";
                    return recovered;
                }
                return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey };
            }
            var loaded = ReadPatiently(path);
            if (loaded is not null) return loaded;
        }
        catch (JsonException ex)
        {
            AppLog.Write("Settings", ex, "Corrupt settings.json; backing up.");
            try { File.Copy(path, path + ".corrupt.bak", overwrite: true); }
            catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException) { }
            try
            {
                var recovered = TryRead(lastGood);
                if (recovered is not null)
                {
                    notice = "Settings file was corrupted. Restored your last working settings.";
                    return recovered;
                }
            }
            catch (Exception recEx) when (recEx is JsonException or IOException or UnauthorizedAccessException) { }
            notice = "Settings file was corrupted. Defaults were loaded; a backup was saved as settings.json.corrupt.bak.";
            return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Starting with defaults would replace the real file at the next save.
            AppLog.Write("Settings", ex, "Could not read settings.json.");
            try
            {
                var recovered = TryRead(lastGood);
                if (recovered is not null)
                {
                    notice = "Another program is using the settings file. Your last working settings were loaded.";
                    return recovered;
                }
            }
            catch (Exception recEx) when (recEx is JsonException or IOException or UnauthorizedAccessException) { }
            notice = "Could not open the settings file. Defaults were loaded and changes won’t be saved. Close other programs that use it, then restart.";
            return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey, ReadFailed = true };
        }
        return new UserSettings { MeetingVirtualKey = DictationShortcut.MeetingKey };
    }

    internal static bool WriteSettingsBytes(string dataDirectory, byte[] jsonBytes, bool writeLastGood = true)
    {
        var path = Path.Combine(dataDirectory, "settings.json");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var lastGood = Path.Combine(dataDirectory, "settings.lastgood.json");
        var goodTemp = lastGood + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(dataDirectory);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(jsonBytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            if (writeLastGood)
            {
                // The live preferences have committed. A locked recovery copy
                // must not roll back model selection or privacy controls in memory.
                try
                {
                    using (var good = new FileStream(goodTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        good.Write(jsonBytes);
                        good.Flush(flushToDisk: true);
                    }
                    File.Move(goodTemp, lastGood, overwrite: true);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                { AppLog.Write("Settings",ex,"Could not refresh the settings recovery copy."); }
            }
            return true;
        }
        finally
        {
            foreach (var f in new[] { temp, goodTemp })
            {
                try { if (File.Exists(f)) File.Delete(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private bool SaveSettings()
    {
        if (_layoutOnly) return true;
        _saveDebounce.Stop();
        _savePending = false;
        if (_settings.ReadFailed)
        {
            SettingsMessage.Text = "Settings weren’t saved because the settings file could not be opened. Restart the app.";
            return false;
        }
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(_settings);
            return _settingsWriter.Write(_data, bytes, _settingsWriter.Reserve());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Settings", ex, "Could not save settings.json.");
            SettingsMessage.Text = "Settings could not be saved. " + ex.Message;
            return false;
        }
    }

    private void SaveSettingsBackground()
    {
        if (_layoutOnly) return;
        _savePending = true;
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    private void FlushSaveBackground()
    {
        _saveDebounce.Stop();
        if (_layoutOnly || !_savePending) return;
        _savePending = false;
        if (_settings.ReadFailed) return;
        byte[] bytes;
        try { bytes = JsonSerializer.SerializeToUtf8Bytes(_settings); }
        catch (Exception ex) { AppLog.Write("Settings", ex, "Could not serialize background settings save."); return; }
        var data = _data;
        var generation = _settingsWriter.Reserve();
        var prev = _bgSaveTask;
        _bgSaveTask = Task.Run(async () =>
        {
            try { await prev; } catch (Exception) { }
            try
            {
                _settingsWriter.Write(data, bytes, generation);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write("Settings", ex, "Background settings save failed.");
            }
        });
    }

    private static System.Drawing.Icon CreateRecordingTrayIcon(System.Drawing.Icon baseIcon)
    {
        try
        {
            using var bmp = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawIcon(baseIcon, new System.Drawing.Rectangle(0, 0, 32, 32));
                using var border = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(240, 14, 15, 20));
                using var dot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 224, 72, 78));
                g.FillEllipse(border, 17, 17, 14, 14);
                g.FillEllipse(dot, 19, 19, 10, 10);
            }
            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = System.Drawing.Icon.FromHandle(hIcon);
                return (System.Drawing.Icon)temp.Clone();
            }
            finally { DestroyIcon(hIcon); }
        }
        catch (Exception)
        {
            return (System.Drawing.Icon)baseIcon.Clone();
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

    private readonly KeepAwake _awake=new();

    // The region can use another calendar or other digits. File names must
    // sort by date and be readable by the Library on every PC.
    internal static string Stamp(DateTime time)=>time.ToString("yyyy-MM-dd HH-mm-ss",System.Globalization.CultureInfo.InvariantCulture);
    internal static string Clock(TimeSpan time)=>string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}");

    private void SetStatus(State state, string title, string detail)
    {
        _state = state;
        _awake.Set(state is State.Recording or State.Meeting or State.Processing);
        ResetIdleTimer();
        if(state==State.Ready) CheckRecoveryWhenReady();
        RefreshAnimationState();
        UpdateControls();
        StateBadge.Text = state switch
        {
            State.Meeting => _quickMemo?"Memo · recording":"Meeting · recording", State.Preparing => "Setting up", State.SetupError => "Setup needed", State.Recording => "Recording",
            State.Processing => "Processing", _ => _sleeping ? "Idle" : _backendLabel
        };
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            state is State.Recording or State.Meeting ? "SystemFillColorCriticalBrush" : "AccentFillColorDefaultBrush");
        MainStatus.Text = title;
        StatusDetail.Text = detail;
        RecordSurface.IsEnabled = !_closing && (state is State.Ready or State.SetupError || state == State.Recording && !_held);
        RecordGlyph.Text = state == State.Recording ? "\uE71A" : "\uE720";
        RecordButtonText.Text = state switch
        {
            State.Meeting => "Dictation paused", State.Recording => _held ? "Recording" : "Stop recording", State.SetupError => "Choose model",
            State.Preparing => "Preparing model", State.Processing => "Transcribing", _ => "Record here"
        };
        UpdateDictationHint();
        _tray?.Text = "Whisper Windows · " + StateBadge.Text;
        if (_tray != null)
        {
            var desired = state is State.Recording or State.Meeting ? _trayRecordingIcon : _trayIcon;
            if (_tray.Icon != desired) _tray.Icon = desired;
        }
    }

    private void SkipHistory_Changed(object sender,RoutedEventArgs e)=>UpdateDictationHint();
    private void UpdateDictationHint()
    {
        if(RecordButtonDetail==null) return;
        RecordButtonDetail.Text=_state switch
        {
            State.Ready or State.Recording when SkipHistory.IsChecked==true =>
                "Skipping history, auto-save and counts until you quit. The clipboard may still contain your text.",
            State.Recording => "Press Esc in this window to discard.",
            _ => ""
        };
    }

    private void RecordSurface_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        if (_state == State.SetupError)
        {
            SetActivePage(true);
            OpenSettingsGroup(GoSpeechPanel);
            SpeechPicker.BringIntoView();
            SpeechPicker.Focus();
        }
        else if (_state == State.Recording && !_held) StopCapture();
        else if (_state == State.Ready) BeginCapture(false);
    }

    private void BeginCapture(bool held)
    {
        if (_closing || _deleting || _answer != null || Tour.Visibility == Visibility.Visible || _state != State.Ready) return;
        LibraryAudio.Stop();
        _reader?.ReaderAudio.Stop();

        var foreground = held ? PasteTarget.ForegroundWindow : IntPtr.Zero;
        var target = foreground != IntPtr.Zero && foreground != _windowSource?.Handle
            ? PasteTarget.CaptureAsync(foreground) : null;
        Capture? capture = null;
        try
        {
            if (WaveIn.DeviceCount == 0) throw new InvalidOperationException("Connect or enable a microphone in Windows Sound settings.");
            var device = GetCurrentMicrophone();
            capture = new Capture(device,LivePreview.IsChecked==true && IsVisible && HomePage.IsVisible && WindowState!=WindowState.Minimized)
                { SkipHistory=SkipHistory.IsChecked==true };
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
        if (held) _overlay.ShowRecording(foreground, target);
        else _overlay.HidePreviewIfActive();
        _captureTimer.Start();
        if(capture.PreviewAudio!=null) StartDraft(capture.PreviewAudio);
    }

    private int GetCurrentMicrophone()
    {
        // The saved microphone may have been connected after the list was made.
        if (MicrophoneSelector.SelectedItem is not ComboBoxItem { Tag: >= 0 } && _settings.MicrophoneName is string saved &&
            Enumerable.Range(0, WaveIn.DeviceCount).Any(i => WaveIn.GetCapabilities(i).ProductName == saved))
            RefreshMicrophones();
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

    private void DiscardDictation_Click(object sender,RoutedEventArgs e)=>DiscardCapture();

    private void DiscardCapture()
    {
        if(_state!=State.Recording || _capture==null) return;
        _capture.Discard=true;
        StopCapture();
    }

    private void StopCapture()
    {
        var capture = _capture;
        if (_state != State.Recording || capture is null) return;
        StopDraft();
        _captureTimer.Stop();
        _elapsed.Stop();
        if(capture.Discard) SetStatus(State.Processing,"Discarding dictation","Stopping the microphone.");
        else
        {
            SetStatus(State.Processing, "Transcribing", "Processing your recording on this PC.");
            if (_overlay.IsVisible) _overlay.ShowTranscribing();
        }
        try { capture.Input.StopRecording(); }
        catch (Exception ex) { FinishCapture(capture, ex); }
    }

    private void FinishCapture(Capture capture, Exception? error)
    {
        if (_capture != capture) return;
        StopDraft();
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
            // Native decoders are single-consumer. Drain previews before final decode, even on error.
            await _draftWorker;
            if (_closing) return;
            if(capture.Discard)
            {
                SetStatus(State.Ready,"Dictation discarded","Nothing saved, copied or typed.");
                return;
            }
            var lostInput=error ?? capture.Error;
            if(lostInput!=null && (capture.Audio.Length<8000 || !capture.HasSignal))
                throw new InvalidOperationException("The microphone stopped. " + lostInput.Message, lostInput);
            // A disconnected device can fail to close. The words are in memory.
            try { capture.Complete(); }
            catch(Exception) when(lostInput!=null) { capture.Audio.Position=0; }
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
            await EnsureSpeech(token);
            var language = RecognitionLanguage;
            var prompt = TextRules.BuildWhisperPrompt(_settings.Spellings);
            var speechClock=Stopwatch.StartNew();
            var transcript = await Task.Run(async () =>
            {
                if(_model is ISpeechRecognizer recognizer)
                    return await recognizer.Dictate(capture.Audio,Path.Combine(Models,MeetingBundle.Vad.Name),token);
                capture.Audio.Position = 0;
                using var reader = new WaveFileReader(new IgnoreDisposeStream(capture.Audio));
                var sampleCount = Math.Max(1, (int)(reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign)));
                var raw = new float[sampleCount];
                int total = 0;
                if (reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm && reader.WaveFormat.BitsPerSample == 16 && reader.WaveFormat.Channels == 1)
                {
                    var pcmBytes = new byte[Math.Min(reader.Length, 32768)];
                    int readBytes;
                    while (total < raw.Length && (readBytes = reader.Read(pcmBytes, 0, Math.Min(pcmBytes.Length, (raw.Length - total) * 2))) > 1)
                    {
                        int chunk = readBytes / 2;
                        for (int i = 0; i < chunk; i++)
                            raw[total + i] = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(pcmBytes.AsSpan(i * 2, 2)) / 32768f;
                        total += chunk;
                    }
                }
                else
                {
                    var provider = Meeting.Mono(reader.ToSampleProvider(), reader.WaveFormat);
                    while (total < raw.Length)
                    {
                        int n = provider.Read(raw, total, raw.Length - total);
                        if (n == 0) break;
                        total += n;
                    }
                }
                // Match live preview and CPU model gain before the fixed trim
                // threshold so a quiet command isn't discarded in the final pass.
                if(!PreviewSignal.Audible(raw.AsSpan(0,total))) return "";
                SpeechChunks.Normalize(raw.AsSpan(0,total));
                var (samples, _) = Meeting.TrimSilence(raw, total);
                if (samples.Length < 1600) return "";
                var builder = SpeechLanguage.Builder((WhisperFactory)_model!,language)
                    .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8))
                    .WithNoContext();
                if (!string.IsNullOrEmpty(prompt)) builder.WithPrompt(prompt);
                using var processor = builder.Build();
                var segments = new List<string>();
                await foreach (var segment in processor.ProcessAsync(samples, token))
                    segments.Add(segment.Text);
                return TextRules.CollapseRepeatedSegments(segments);
            }, token);
            token.ThrowIfCancellationRequested();
            if (!TranscriptClipboard.HasWords(transcript))
            {
                SetStatus(State.Ready, "No words recognized", "Nothing copied. Check your microphone in Settings and try again.");
                _overlay.ShowResult(OverlayResult.NoSpeech);
                showResult = true;
                return;
            }

            if(!capture.SkipHistory && capture.Audio.Length>=64000 && _settings.CountUsage)
            {
                if(_speechCosts.Count>=5) _speechCosts.Dequeue();
                _speechCosts.Enqueue(speechClock.Elapsed.TotalSeconds*32000/capture.Audio.Length);
                ShowHardwareGuide();
            }
            var raw=transcript;
            var formatted=VoiceSnippets.Format(raw,_settings,PrimaryParakeet ? null : RecognitionLanguage);
            bool snippet=formatted.IsSnippet;
            transcript=formatted.Text;
            if (!snippet && !TranscriptClipboard.HasWords(transcript))
            {
                SetStatus(State.Ready,"No text left after edits","Nothing copied.");
                _overlay.ShowResult(OverlayResult.NoSpeech);
                showResult = true;
                return;
            }
            var saveError=await RememberDictation(transcript,raw,snippet,capture.SkipHistory,token);
            string cutShort=lostInput==null ? "" : "The microphone disconnected, so this may be incomplete. ";
            bool interrupted=false;
            if (_settings.DirectType && target != null && PasteTarget.CanTypeDirect(transcript))
            {
                var typed = await PasteTarget.TryTypeDirectAsync(target, token, transcript);
                token.ThrowIfCancellationRequested();
                if (typed == PasteOutcome.Sent)
                {
                    SetStatus(State.Ready, snippet ? "Snippet typed" : "Typed directly",
                        cutShort + (saveError == null ? "Your clipboard was left untouched." : "Could not save dictation. " + saveError));
                    _overlay.ShowResult(OverlayResult.PasteSent);
                    showResult = true;
                    return;
                }
                // Never replay the entire transcript after Windows accepted a prefix.
                interrupted=typed==PasteOutcome.Partial;
            }
            var snapshot = target != null && !interrupted ? TranscriptClipboard.CaptureSnapshot() : null;
            uint writeSeq = 0;
            var copied = await TranscriptClipboard.CopyAsync(transcript,
                s=>writeSeq=TranscriptClipboard.SetText(s,excludeFromHistory:true), System.Windows.Clipboard.GetText, token);
            var result = copied && !interrupted ? await PasteTarget.TryPasteAsync(target, token, transcript, writeSeq) : PasteOutcome.NoTarget;
            token.ThrowIfCancellationRequested();
            // Finding and checking the paste target can take over a second.
            if (copied && target != null)
                copied = await TranscriptClipboard.MatchesAsync(transcript, System.Windows.Clipboard.GetText, token);
            bool restored = false;
            if (copied && result == PasteOutcome.Sent && snapshot is { CanRestore: true } && writeSeq != 0)
            {
                await Task.Delay(220, token);
                restored = TranscriptClipboard.RestoreSnapshot(snapshot, writeSeq);
            }
            var title = !copied ? "Clipboard copy unconfirmed" : result == PasteOutcome.Sent ? "Paste sent" : "Copied to clipboard";
            if(snippet && copied) title=result==PasteOutcome.Sent ? "Snippet paste sent" : "Snippet copied";
            if(interrupted) title=copied ? "Typing interrupted · Full text copied" : "Typing interrupted · Check the clipboard";
            var detail = !copied ? (snippet ? "Go to Dictionary → Voice snippets and select Copy." :
                    capture.SkipHistory ? "History was skipped. Check the clipboard before dictating again." : "Go to Record → Recent dictations and select Copy.")
                : interrupted ? "Check the text field for partial input before pasting."
                : result == PasteOutcome.Sent
                    ? (restored ? "Previous clipboard restored."
                        : snapshot is { HadUnsupported: true } ? "Pasted. Non-text clipboard contents could not be restored automatically."
                        : "The transcript is also on the clipboard.")
                : result == PasteOutcome.Blocked ? "The paste shortcut could not be sent."
                : "No matching text field was available for automatic paste.";
            SetStatus(State.Ready, title, cutShort + (saveError == null ? detail : detail + " Could not save dictation. " + saveError));
            _overlay.ShowResult(!copied ? (capture.SkipHistory || snippet ? OverlayResult.CheckClipboard : OverlayResult.TranscriptReady)
                : result == PasteOutcome.Sent ? OverlayResult.PasteSent : OverlayResult.Copied);
            showResult = true;
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex)
        {
            if (!_closing) SetStatus(SpeechReady ? State.Ready : State.SetupError, "Dictation couldn’t finish", ex.Message);
        }
        finally
        {
            capture.Dispose();
            if (!showResult) _overlay.DismissWithoutResult();
        }
    }

    internal async Task<string?> RememberDictation(string transcript,string raw,bool snippet,bool skipHistory,CancellationToken token)
    {
        if(skipHistory) return null;
        string? error=null;
        if(!snippet)
        {
            var item=new Dictation(DateTime.Now,transcript,Guid.NewGuid());
            if(_settings.Persist)
            {
                try { await SaveDictation(item,token); item=item with { Saved=true }; }
                catch(Exception ex) when(ex is not OperationCanceledException) { error=ex.Message; }
            }
            _history.Insert(0,item);
            while(_history.Count>50) _history.RemoveAt(_history.Count-1);
            UpdateHistory();
        }
        TrackUsage(snippet?raw:transcript,_elapsed.Elapsed);
        return error;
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
            if(e.Key==Key.Escape) { if(!_savingLabel) _answer.TrySetResult(false); e.Handled=true; }
            return;
        }
        if(e.Key==Key.Escape && _state==State.Recording && HomePage.IsVisible && _capture!=null)
        {
            DiscardCapture();
            e.Handled=true;
            return;
        }
        if (_listening == null)
        {
            if(SettingsKey(e)) { e.Handled=true; return; }
            if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control && LibraryPage.IsVisible &&
                Tour.Visibility!=Visibility.Visible && Shell.IsEnabled)
            {
                Query.Focus();
                Query.SelectAll();
                e.Handled=true;
            }
            return;
        }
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
        bool meeting = tour ? _step == MeetingStep : _listening == MeetingKeys;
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
        if (Tour.Visibility == Visibility.Visible && _step is DictationStep or MeetingStep)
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
        DictionaryPage.Visibility=DocsPage.Visibility=AnalyticsPage.Visibility=Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Collapsed;
        LibraryNav.IsChecked = false;
        HomePage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        if(settings)
        {
            SettingsQuery.Clear();
            OpenSettingsGroup();
        }
        else PageTitle.Text = "Record";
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
            if (enabled) key.SetValue("Whisper Windows", $"\"{Environment.ProcessPath}\" --background");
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

    private void DirectTypeCheckbox_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingSettings || _settings is null) return;
        bool enabled = DirectTypeCheckbox.IsChecked == true;
        if (_settings.DirectType == enabled) return;
        _settings.DirectType = enabled;
        SaveSettings();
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

    internal static Task<bool> TryCopyAsync(string text, CancellationToken token) =>
        TranscriptClipboard.CopyAsync(text, TranscriptClipboard.SetTextDirect, System.Windows.Clipboard.GetText, token);

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        if(_answer!=null) { e.Cancel=true; if(!_savingLabel) _answer.TrySetResult(false); return; }
        e.Cancel = true;
        if (_state == State.Recording && !_held) StopCapture();
        _overlay.HidePreviewIfActive();
        if(ReaderBusy()) return;
        _reader?.Close();
        if (!_closing) Hide();
    }

    internal void HandleSessionEnding()
    {
        if (_closing) return;
        LibraryAudio.Stop();
        _reader?.ReaderAudio.Stop();
        _closing = true;
        _answer?.TrySetResult(false);
        _animationClock.Stop();
        _captureTimer.Stop();
        _overlay.HideRecording();
        _work?.Cancel();
        _search?.Cancel();
        _previewLoad?.Cancel();
        _update?.Cancel();
        _shutdown.Cancel();
        try { _capture?.Dispose(); } catch (Exception) { }
        // Submit a note that is still being typed. Disposing the recording
        // waits for it to reach the recovery files.
        try { _floating?.PersonalNotes(); } catch (Exception) { }
        try { _meeting?.PreserveAudio(); _meeting?.Dispose(); } catch (Exception) { }
        _awake.Dispose();
        if (_savePending) { try { SaveSettings(); } catch (Exception) { } }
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
        _idleTimer.Stop();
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
            StopDraft();
            var capture = _capture;
            _capture = null;
            try { capture?.Dispose(); } catch (Exception) { }

            _saveDebounce.Stop();
            if (_savePending) SaveSettings();
            static async Task AwaitSafe(Task? task)
            {
                if (task is null) return;
                try { await task; }
                catch (Exception) { }
            }
            var pending = new List<Task>
            {
                AwaitSafe(_processing),
                AwaitSafe(_draftWorker),
                AwaitSafe(_setupTask),
                AwaitSafe(_cleanupTask),
                AwaitSafe(_modelTask),
                AwaitSafe(_meetingTask),
                AwaitSafe(_updateTask),
                AwaitSafe(_deleteTask),
                AwaitSafe(_releasing),
                AwaitSafe(_readerEditTask),
                AwaitSafe(_bgSaveTask)
            };
            foreach (var saveTask in _saveTasks.ToArray()) pending.Add(AwaitSafe(saveTask));
            try { await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(8)); }
            catch (TimeoutException) { AppLog.Write("Quit", null, "Background shutdown tasks exceeded 8s timeout."); }
        }
        finally
        {
            // A native call may still be unwinding after the shutdown timeout.
            if(_draftWorker.IsCompleted && _processing is not { IsCompleted:false } && _meetingTask is not { IsCompleted:false } && _captionWorker.IsCompleted)
                try { _model?.Dispose(); } catch (Exception) { }
            if (_windowSource is not null)
            {
                if (_registeredShortcut != null) UnregisterHotKey(_windowSource.Handle, _hotkeyId);
                if (_registeredMeeting != null) UnregisterHotKey(_windowSource.Handle, _meetingHotkeyId);
            }
            _tray.Visible = false;
            _tray.Dispose();
            _trayMenu.Dispose();
            _trayRecordingIcon.Dispose();
            _trayIcon.Dispose();
            _overlay.Close();
            _shutdown.Dispose();
            _allowClose = true;
            Close();
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(IntPtr hIcon);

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
        internal string FileName => $"Whisper Dictation {Stamp(Recorded)} {Id:N}.md";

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

    internal sealed class UserSettings : System.Text.Json.Serialization.IJsonOnDeserializing
    {
        // Defaults stand in for a file that could not be opened. Not saved.
        internal bool ReadFailed { get; init; }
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
        public string Language {get;set;}="auto";
        // A meeting model folder name, or null to use the dictation model.
        public string? MeetingSpeech {get;set;}
        // Releases before 0.68 stored one switch for each meeting model.
        public bool Parakeet {get=>Uses(MeetingBundle.Parakeet);set=>Use(MeetingBundle.Parakeet,value);}
        public bool QwenAsr {get=>Uses(MeetingBundle.Qwen);set=>Use(MeetingBundle.Qwen,value);}
        public bool CohereAsr {get=>Uses(MeetingBundle.Cohere);set=>Use(MeetingBundle.Cohere,value);}
        private bool Uses(MeetingBundle model)=>MeetingSpeech==model.Name;
        private void Use(MeetingBundle model,bool on)
        {
            if(on) MeetingSpeech=model.Name;
            else if(Uses(model)) MeetingSpeech=null;
        }
        public string CohereLanguage {get;set;}="en";
        public string? TinyLanguage {get;set;}
        public string Device { get; set; } = "auto";
        public string? Summary { get; set; }
        public string Animation { get; set; } = "Default";
        public string Appearance { get; set; } = "System";
        public string OverlayStyle { get; set; } = "Studio";
        public string OverlayPosition { get; set; } = "BottomCenter";
        // Percent of the normal size, for the dictation and recording bars.
        public int BarSize { get; set; } = 100;
        public string IndicatorTheme { get; set; } = "Match";
        public string ProcessingTheme { get; set; } = "Match";
        public BarPlacement? MeetingPosition { get; set; }
        public bool CountUsage { get; set; } = true;
        public List<UsageDay> ActivityDays { get; set; } = [];
        public bool SpokenLists { get; set; }
        public bool SmartFormat { get; set; } = true;
        public bool SmartEdit { get; set; } = true;
        internal const int DefaultIdleMinutes=5;
        public int IdleMinutes {get;set;}=DefaultIdleMinutes;
        // The values above are for new installations. A saved profile that never
        // named one of these settings keeps what it had when it was written.
        // An explicit field, including zero, overwrites these values.
        void System.Text.Json.Serialization.IJsonOnDeserializing.OnDeserializing()
        {
            IdleMinutes=AutoCutoffMinutes=CleanupLevel=0;
            OverlayPosition="Caret";
            IndicatorTheme="Default";
            ProcessingTheme="TheOG";
            SmartFormat=SmartEdit=DirectType=Excerpts=false;
        }
        public bool FollowCursor {get;set;}
        public bool CompactIndicator {get;set;}

        internal void MigrateIndicatorOptions()
        {
            if (FollowCursor) OverlayPosition = "Cursor";
            if (CompactIndicator) { OverlayStyle = "Frosted"; IndicatorTheme = "TheOG"; }
            FollowCursor = CompactIndicator = false;
        }
        public int AutoCutoffMinutes {get;set;}=90;
        public int CleanupLevel { get; set; } = 1;
        public Dictionary<string,string> Spellings { get; set; } = [];
        public Dictionary<string,string> Snippets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Clean { get; set; }
        public bool MeetingMic { get; set; } = true;
        public int VoiceMode { get; set; }
        public Dictionary<int,int>? SpeakerLimits { get; set; }
        internal int SpeakerLimitFor(int preset) =>
            preset>=0 && preset<Notes.Templates.Length && SpeakerLimits?.TryGetValue(preset,out var saved)==true
                ? Meeting.ValidLimit(saved) : 0;
        internal void SetSpeakerLimit(int preset,int value)
        {
            if(preset<0 || preset>=Notes.Templates.Length) return;
            if(Meeting.ValidLimit(value)==0) SpeakerLimits?.Remove(preset);
            else (SpeakerLimits??=[])[preset]=value;
        }
        public int Template { get; set; }
        public bool Excerpts { get; set; } = true;
        public string? ModelFolder { get; set; }
        public string? ManagedId { get; set; }
        public bool DetectSpeakers { get; set; } = true;
        public bool MeetingPC { get; set; } = true;
        public bool Persist { get; set; }
        public bool StartAtLogin { get; set; }
        public bool DirectType { get; set; } = true;
    }

    private sealed class Capture : IDisposable
    {
        private readonly WaveFileWriter _writer;
        private readonly QuietSpeech _quiet=new();
        private float _level;
        private readonly long _started=Environment.TickCount64;
        private long _lastSignal;
        internal bool Silent=>MicSignal.Silent(Environment.TickCount64-_started,Interlocked.Read(ref _lastSignal),false);
        private bool _hasSignal;
        private bool _complete;
        private Exception? _error;
        public WaveInEvent Input { get; }
        public MemoryStream Audio { get; } = new(160_000);
        public float Level => Volatile.Read(ref _level);
        public bool HasSignal => Volatile.Read(ref _hasSignal);
        public Exception? Error => Volatile.Read(ref _error);

        internal CaptionAudio? PreviewAudio {get;}
        internal bool SkipHistory {get;init;}
        internal bool Discard {get;set;}
        public Capture(int device,bool preview)
        {
            Input = new WaveInEvent { DeviceNumber = device, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 60 };
            if(preview) PreviewAudio=new CaptionAudio(Input.WaveFormat);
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
                PreviewAudio?.Push(e.Buffer,e.BytesRecorded);
                double sum = 0;
                double peak = 0;
                for (var index = 0; index < count; index++)
                {
                    var sample = BitConverter.ToInt16(e.Buffer, index * 2) / 32768d;
                    sum += sample * sample;
                    peak = Math.Max(peak,Math.Abs(sample));
                }
                var rms = (float)Math.Sqrt(sum / count);
                if (rms >= 0.001f || _quiet.Push(rms,(float)peak))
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
