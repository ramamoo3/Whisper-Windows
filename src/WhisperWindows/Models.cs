using System.IO;
using System.Security.Cryptography;
using System.Net.Http;
using Whisper.net;

namespace WhisperWindows;

internal record ModelFile(string Label, string Name, long Size, string Hash, string? Url = null, string? Role = null)
{
    internal static readonly ModelFile[] Speech = [
        new("Large v3 Turbo · 547 MiB", "ggml-large-v3-turbo-q5_0.bin",574041195,"394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2"),
        new("Small English · 465 MiB","ggml-small.en.bin",487614201,"c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d"),
        new("Base English · 141 MiB","ggml-base.en.bin",147964211,"a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002"),
        new("Tiny English · 74 MiB","ggml-tiny.en.bin",77704715,"921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f")
    ];
    internal static readonly ModelFile Voices = new("Speaker detection · 25 MiB","wespeaker_en_voxceleb_resnet34.onnx",26534404,
        "6928c40c3b5c695352998c261cb6f2250c4e52a991e324c0f63c2e10fe7c31f8",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/wespeaker_en_voxceleb_resnet34.onnx");
    internal static readonly ModelFile FastVoices = new("3D-Speaker CAM++ · 28 MiB","3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx",29596979,
        "98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx");
    internal static readonly ModelFile Segmentation = new("Speaker turns · 5.7 MiB","pyannote-segmentation-3.0.onnx",5992913,
        "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079",
        "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx");
    private static readonly HttpClient Downloads = new();

    internal async Task<bool> Valid(string path, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != Size) return false;
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
    }

    internal async Task<string> Ensure(string folder, IProgress<string> progress, CancellationToken token)
    {
        LocalSummary.CheckPath(folder);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Name);
        LocalSummary.CheckPath(path);
        if (await Valid(path, token)) return path;
        if(File.Exists(path)) throw new IOException($"An unverified file already exists at {path}. Move it before downloading.");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".download";
        LocalSummary.CheckPath(temp);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        token = timeout.Token;
        bool created=false;
        try
        {
            if(new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace<Size)
                throw new IOException($"Free at least {Size/1e9:0.00} GB on the model drive. The old model stays until setup succeeds.");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var input = await Downloads.GetStreamAsync(Url ?? "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + Name, token);
            await using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {
                created=true;
                var buffer = new byte[131072];
                long percent = -1;
                int count;
                while ((count = await input.ReadAsync(buffer,token)) > 0)
                {
                    if (output.Position + count > Size) throw new InvalidDataException("Unexpected download size.");
                    hash.AppendData(buffer,0,count);
                    await output.WriteAsync(buffer.AsMemory(0,count), token);
                    if (percent != output.Position * 100 / Size)
                    {
                        percent = output.Position * 100 / Size;
                        progress.Report($"Downloading {Label} · {percent}%");
                    }
                }
            }
            if (new FileInfo(temp).Length!=Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Model integrity check failed. Retry the download.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,path);
            return path;
        }
        finally { if(created && File.Exists(temp)) File.Delete(temp); }
    }

    internal static async Task PruneSpeech(string folder,ModelFile selected,CancellationToken token)
    {
        foreach(var other in Speech.Where(m=>m!=selected))
        {
            var old=Path.Combine(folder,other.Name);
            LocalSummary.CheckPath(old);
            if(await other.Valid(old,token)) File.Delete(old);
        }
    }
}

// A primary recognizer owns either one Whisper file or the entire Parakeet bundle.
internal sealed record SpeechChoice(ModelFile? Whisper)
{
    internal static readonly SpeechChoice[] All=[
        new(ModelFile.Speech[0]), new(Whisper:null), ..ModelFile.Speech.Skip(1).Select(m=>new SpeechChoice(m))];
    internal static SpeechChoice Find(string? name)=>All.FirstOrDefault(m=>m.Name==name)??All[0];
    public string Label=>Whisper==null ? "Parakeet v3 Q4 · CPU" : "Whisper "+Whisper.Label;
    internal string Name=>Whisper?.Name??MeetingBundle.Parakeet.Name;

    internal async Task<string> Ensure(string root,IProgress<string> progress,CancellationToken token)
    {
        if(Whisper!=null) return await Whisper.Ensure(root,progress,token);
        await MeetingBundle.Vad.Ensure(root,progress,token);
        return await MeetingBundle.Parakeet.Install(root,progress,token);
    }

    internal (IDisposable Model,SpeechDevice Active,string Warning) Load(string path,List<SpeechDevice> devices,
        string preference,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(Whisper!=null)
        {
            var result=SpeechDevice.Load(path,devices,preference,token);
            return (result.Model,result.Active,result.Warning);
        }
        // The selected accelerator still applies to Qwen and summaries.
        return (new ParakeetSpeech(path),SpeechDevice.Candidates(devices,preference).First(),"");
    }
}

public partial class MainWindow
{
    private string Models => _settings.ModelFolder ?? Path.Combine(_data,"Models");

    private SpeechDevice? _activeSpeech;
    private readonly Queue<double> _speechCosts=new();

    internal static (string Meeting,string Speed) SpeechAdvice(SpeechDevice device,double free,int threads,double? cost)
    {
        bool gpu=device.Index>=0 && device.Dedicated && device.Bytes>=4_000_000_000;
        bool light=free<5 || threads<4;
        var speech=light ? "Tiny English" : gpu && free>=8 ? "Large v3 Turbo" :
            free>=8 && threads>=8 ? "Small English" : "Base English";
        var voices=!light && free>=8 && threads>=8 ? "Detailed" : "Fast";
        var summary=LocalSummary.Recommended(free,device.Budget);
        string notes=light || !summary.Fits(free) ? "Source excerpts" : summary.Name.Replace("llama.cpp · ","");
        var speed=cost switch
        {
            <=.25=>"Your current model is responding quickly. Keep it for dictation.",
            >=.8=>"Transcription is taking nearly as long as speech or longer. Try Tiny English.",
            _=>gpu && !light ? "Try Base English for shorter waits, or keep the meeting model for both." :
                "Try Tiny English for the shortest wait."
        };
        return ($"{speech} · {voices} voice analysis · {notes}",speed);
    }

    private void HardwareGuide_Expanded(object sender,System.Windows.RoutedEventArgs e)=>ShowHardwareGuide();

    private void ShowHardwareGuide()
    {
        if(!HardwareGuide.IsExpanded || HardwareInfo==null) return;
        if(_activeSpeech is not { } device)
        {
            HardwareInfo.Text="Waiting for the speech model to load.";
            MeetingAdvice.Text=SpeedAdvice.Text="Suggestions appear once the device is active.";
            return;
        }
        double free=Notes.FreeGB();
        double? median=_speechCosts.Count>=3 ? _speechCosts.Order().ElementAt(_speechCosts.Count/2) : null;
        device=device with {Available=device.CurrentBudget()};
        string backend=device.Index<0 ? "CPU" : device.Dedicated && device.Bytes>0 ?
            $"GPU · {device.Bytes/1073741824d:0.#} GiB dedicated · {device.Budget/1073741824d:0.#} GiB available" : "GPU · shared or unknown memory";
        HardwareInfo.Text=$"{backend} · {free:0.0} GB RAM available · {Environment.ProcessorCount} logical processors";
        AsrHint.Text=AsrAdvice(MeetingAsr.SelectedIndex);
        (MeetingAdvice.Text,SpeedAdvice.Text)=SpeechAdvice(device,free,Environment.ProcessorCount,median);
        if(PrimaryParakeet)
            SpeedAdvice.Text="Parakeet runs on CPU for 25 European languages. Try Whisper Turbo for other languages.";
        if(median!=null) SpeedAdvice.Text+=$" Recent median · {median:0.00} s processing per second of speech.";
    }

    private readonly System.Windows.Threading.DispatcherTimer _idleTimer=new();
    private Task _releasing=Task.CompletedTask;
    private bool _sleeping;

    private void ResetIdleTimer()
    {
        _idleTimer.Stop();
        if(_closing || _state!=State.Ready || _model==null || _settings.IdleMinutes<=0 ||
            !IdleChoices.Contains(_settings.IdleMinutes)) return;
        _idleTimer.Interval=TimeSpan.FromMinutes(_settings.IdleMinutes);
        _idleTimer.Start();
    }

    private void ReleaseIdleModel()
    {
        _idleTimer.Stop();
        if(_closing || _state!=State.Ready || _model==null || _settings.IdleMinutes<=0) return;
        _=ReleaseSpeech();
        StateBadge.Text="Idle";
        DeviceStatus.Text="Speech model unloaded · Reloads automatically on use";
    }

    // UI thread owns the active speech model. Callers drain all processors before detaching it.
    private Task ReleaseSpeech()
    {
        _idleTimer.Stop();
        if(_model==null) return _releasing;
        var loaded=_model;
        _model=null;
        _sleeping=true;
        return _releasing=Task.Run(loaded.Dispose);
    }

    private async Task RestoreSpeech()
    {
        if(_closing || !_sleeping) return;
        DeviceStatus.Text="Restoring speech model…";
        try { await WakeSpeech(_shutdown.Token); }
        catch(Exception ex)
        {
            _sleeping=false;
            DeviceStatus.Text="Speech model unavailable. Retry setup. "+ex.Message;
        }
    }

    // Called only in Processing or Preparing. Dictation captures audio immediately,
    // even on a cold start. Meetings need the factory before enabling captions.
    private async Task WakeSpeech(CancellationToken token)
    {
        if(!_sleeping) return;
        await _releasing;
        var selected=SpeechChoice.Find(_settings.Speech);
        var devices=DevicePicker.Items.OfType<SpeechDevice>().ToList();
        var path=Path.Combine(Models,selected.Name);
        DeviceStatus.Text="Reloading speech model…";
        var result=await Task.Run(async ()=>{
            if(selected.Whisper==null) await MeetingBundle.Parakeet.Verify(path,token);
            else if(!await selected.Whisper.Valid(path,token)) throw new IOException("Check the speech model in Settings.");
            return selected.Load(path,devices,_settings.Device,token);
        },token);
        _model=result.Model;
        _sleeping=false;
        _activeSpeech=result.Active;
        _backendLabel=selected.Whisper==null || result.Active.Index<0 ? "CPU" : "GPU";
        DeviceStatus.Text=selected.Whisper==null ? ParakeetStatus : result.Warning+"Active device · "+result.Active.Name;
        ShowHardwareGuide();
    }

    private const string ParakeetStatus="Parakeet runs on CPU. The device above applies to Qwen and summaries.";
    private string _backendLabel = "Ready";
    private bool _settingDevice;
    private bool _initialLoad = true;
    private CancellationTokenSource? _speechDownload;

    private void Device_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingDevice || _closing || _state is not (State.Ready or State.SetupError) ||
            DevicePicker.SelectedItem is not SpeechDevice choice || choice.Id == _settings.Device) return;
        _modelTask = LoadModelAsync(preference:choice.Id);
    }

    private async Task LoadModelAsync(SpeechChoice? selected = null, string? preference = null)
    {
        var token = _shutdown.Token;
        preference ??= _settings.Device ?? SpeechDevice.Auto.Id;
        var previous = SpeechChoice.Find(_settings.Speech);
        var original=(Device:_settings.Device ?? SpeechDevice.Auto.Id,_settings.Speech);
        selected ??= previous;
        SetStatus(State.Preparing,"Checking speech model",selected.Label);
        ModelDetail.Text = selected.Label;
        var progress = new Progress<string>(s => ModelDetail.Text = StatusDetail.Text = s);
        var candidate=Path.Combine(Models,selected.Name);
        bool downloaded=false;
        try
        {
            await _releasing;
            if(_initialLoad && _settings.ManagedId is string id && LocalSummary.IsLlama(_settings.Summary) && ActiveRoot!=PrivateRoot)
            {
                ModelDetail.Text="Moving llama.cpp into the model folder…";
                await Relocate(Models,Models,[],()=>true,token,ActiveRoot,id,_settings.Summary);
                PrivatePath.Text="Private summary downloads · "+ActiveRoot;
            }
            bool existed=File.Exists(candidate);
            string path;
            using(var download=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                _speechDownload=download;
                UpdateControls();
                try { path=await selected.Ensure(Models,progress,download.Token); }
                finally { _speechDownload=null; UpdateControls(); }
            }
            downloaded=selected.Whisper!=null && !existed;
            DeviceStatus.Text = "Loading speech engine…";
            ModelDetail.Text = "Loading " + selected.Label;
            var devices = await Task.Run(()=>SpeechDevice.Discover(preference==SpeechDevice.Cpu.Id),token);
            _settingDevice = true;
            try
            {
                DevicePicker.ItemsSource = devices;
                DevicePicker.SelectedItem = devices.FirstOrDefault(d => d.Id == preference) ?? SpeechDevice.Auto;
            }
            finally { _settingDevice = false; }
            var result = await Task.Run(() =>
            {
                _model?.Dispose();
                _model = null;
                try { return selected.Load(path,devices,preference,token); }
                catch (Exception) when (!token.IsCancellationRequested && previous != selected &&
                    Path.Exists(Path.Combine(Models,previous.Name)))
                {
                    _model = previous.Load(Path.Combine(Models,previous.Name),devices,_settings.Device ?? SpeechDevice.Auto.Id,token).Model;
                    throw;
                }
            },token);
            _model = result.Model;
            _sleeping=false;
            bool retryGpuOnRestart=_settings.Device==SpeechDevice.Cpu.Id && preference==SpeechDevice.Auto.Id && result.Active.Index<0;
            _settings.Device = preference;
            _settings.Speech = selected.Name;
            if(!SaveSettings())
            {
                (_settings.Device,_settings.Speech)=original;
                _model.Dispose();
                _model=null;
                if(Path.Exists(Path.Combine(Models,previous.Name)))
                    _model=await Task.Run(()=>previous.Load(Path.Combine(Models,previous.Name),devices,original.Device,token).Model,token);
                throw new IOException("Could not save the new speech model. Check folder permissions.");
            }
            downloaded=false;
            SpeechPicker.SelectedItem = selected;
            _activeSpeech=result.Active;
            RefreshMeetingAsr();
            _speechCosts.Clear();
            ShowHardwareGuide();
            _backendLabel = result.Active.Index >= 0 ? "GPU" : "CPU";
            DeviceStatus.Text = result.Active.Index >= 0
                ? $"{result.Warning}Active GPU · {result.Active.Name} ({result.Active.Backend})"
                : result.Warning.Length > 0 ? result.Warning : "Active device · CPU";
            if (retryGpuOnRestart) DeviceStatus.Text="CPU session · Quit from the tray and reopen to scan for a GPU.";
            ModelDetail.Text = $"{selected.Label} · {result.Active.Backend}";
            if(selected.Whisper==null)
            {
                _backendLabel="CPU";
                DeviceStatus.Text=ParakeetStatus;
                ModelDetail.Text=selected.Label;
            }
            else if (selected != previous || _initialLoad)
            {
                // Stay in Preparing until pruning completes so a second switch cannot race deletion.
                try { await ModelFile.PruneSpeech(Models,selected.Whisper,token); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                { ModelDetail.Text+=" · Previous model could not be removed. Check the model folder."; }
            }
            _initialLoad = false;
            SetStatus(State.Ready,"Ready to dictate",result.Warning.Length > 0
                ? DeviceStatus.Text : "Hold your shortcut in a text field, then release to transcribe.");
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (OperationCanceledException)
        {
            SpeechPicker.SelectedItem=previous;
            ModelDetail.Text="Download cancelled or timed out. No speech model was replaced.";
            SetStatus(_model==null ? State.SetupError : State.Ready,"Speech setup stopped",ModelDetail.Text);
        }
        catch (Exception ex)
        {
            ModelDetail.Text = ex.Message;
            DeviceStatus.Text = "Could not apply the requested speech settings.";
            _settingDevice = true;
            try { DevicePicker.SelectedItem = DevicePicker.Items.OfType<SpeechDevice>().FirstOrDefault(d=>d.Id==_settings.Device) ?? SpeechDevice.Auto; }
            finally { _settingDevice = false; }
            SpeechPicker.SelectedItem = previous;
            SetStatus(_model == null ? State.SetupError : State.Ready,"Check speech model settings",ex.Message);
        }
        finally
        {
            if(downloaded)
            {
                try { File.Delete(candidate); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                { ModelDetail.Text+=" · Could not remove the unused download."; }
            }
        }
    }
}
