using System.IO;
using System.Security.Cryptography;
using System.Net.Http;
using Whisper.net;

namespace WhisperWindows;

internal record ModelFile(string Label, string Name, long Size, string Hash, string? Url = null)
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
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        stall.CancelAfter(TimeSpan.FromMinutes(3));
        bool created=false;
        try
        {
            if(new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace<Size)
                throw new IOException($"Free at least {Size/1e9:0.00} GB on the model drive. The old model stays until setup succeeds.");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var input = await Downloads.GetStreamAsync(Url ?? "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + Name, stall.Token);
            await using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
            {
                created=true;
                var buffer = new byte[131072];
                long percent = -1;
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromMinutes(3));
                    int count = await input.ReadAsync(buffer, stall.Token);
                    if (count == 0) break;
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
        finally
        {
            if(created && File.Exists(temp))
                try { File.Delete(temp); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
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
        var summary=LocalSummary.Recommended(free,gpu?device.Bytes:0);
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
        if(!HardwareGuide.IsExpanded) return;
        if(_activeSpeech is not { } device)
        {
            HardwareInfo.Text="Waiting for the speech model to load.";
            MeetingAdvice.Text=SpeedAdvice.Text="Suggestions appear once the device is active.";
            return;
        }
        double free=Notes.FreeGB();
        double? median=_speechCosts.Count>=3 ? _speechCosts.Order().ElementAt(_speechCosts.Count/2) : null;
        string backend=device.Index<0 ? "CPU" : device.Dedicated && device.Bytes>0 ?
            $"GPU · {device.Bytes/1073741824d:0.#} GiB dedicated" : "GPU · shared or unknown memory";
        HardwareInfo.Text=$"{backend} · {free:0.0} GB RAM available · {Environment.ProcessorCount} logical processors";
        (MeetingAdvice.Text,SpeedAdvice.Text)=SpeechAdvice(device,free,Environment.ProcessorCount,median);
        if(median!=null) SpeedAdvice.Text+=$" Recent median · {median:0.00} s processing per second of speech.";
    }

    private string _backendLabel = "Ready";
    private bool _settingDevice;
    private bool _initialLoad = true;
    private bool _legacyMigrated;
    private CancellationTokenSource? _speechDownload;

    private void Device_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingDevice || _closing || _state is not (State.Ready or State.SetupError) ||
            DevicePicker.SelectedItem is not SpeechDevice choice || choice.Id == _settings.Device) return;
        _modelTask = LoadModelAsync(preference:choice.Id);
    }

    private async Task LoadModelAsync(ModelFile? selected = null, string? preference = null)
    {
        var token = _shutdown.Token;
        preference ??= _settings.Device ?? SpeechDevice.Auto.Id;
        var previous = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? ModelFile.Speech[0];
        var original=(Device:_settings.Device ?? SpeechDevice.Auto.Id,_settings.Speech);
        selected ??= previous;
        SetStatus(State.Preparing,"Checking speech model",selected.Label);
        ModelDetail.Text = selected.Label;
        var progress = new Progress<string>(s => ModelDetail.Text = StatusDetail.Text = s);
        var candidate=Path.Combine(Models,selected.Name);
        bool downloaded=false;
        try
        {
            if(!_legacyMigrated && _settings.ManagedId is string id && LocalSummary.IsLlama(_settings.Summary) && ActiveRoot!=PrivateRoot)
            {
                _legacyMigrated=true;
                try
                {
                    ModelDetail.Text="Moving llama.cpp into the model folder…";
                    await Relocate(Models,Models,[],()=>true,token,ActiveRoot,id,_settings.Summary);
                    PrivatePath.Text="Private summary downloads · "+ActiveRoot;
                }
                catch(OperationCanceledException) when(_closing) { throw; }
                catch(Exception ex)
                {
                    MoveStatus.Text="Legacy summary folder was kept in place: "+ex.Message;
                }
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
            downloaded=!existed;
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
            var existingModel = _model;
            _model = null;
            bool canFallback = (previous != selected || preference != original.Device) &&
                File.Exists(Path.Combine(Models, previous.Name));
            var result = await Task.Run(() =>
            {
                existingModel?.Dispose();
                try { return (Loaded: ((WhisperFactory Model, SpeechDevice Active, string Warning)?)SpeechDevice.Load(path,devices,preference,token), Fallback: (WhisperFactory?)null, Error: (Exception?)null); }
                catch (Exception ex) when (!token.IsCancellationRequested && canFallback)
                {
                    WhisperFactory? restored = null;
                    try { restored = SpeechDevice.Load(Path.Combine(Models,previous.Name),devices,original.Device,token).Model; }
                    catch (Exception) { }
                    return (Loaded: ((WhisperFactory Model, SpeechDevice Active, string Warning)?)null, Fallback: restored, Error: ex);
                }
            },token);
            if (token.IsCancellationRequested || _closing)
            {
                result.Loaded?.Model.Dispose();
                result.Fallback?.Dispose();
                return;
            }
            if (result.Error != null || result.Loaded is not { } loaded)
            {
                _model = result.Fallback;
                throw result.Error ?? new IOException("Could not load speech model.");
            }
            _model = loaded.Model;
            bool retryGpuOnRestart=_settings.Device==SpeechDevice.Cpu.Id && preference==SpeechDevice.Auto.Id && loaded.Active.Index<0;
            _settings.Device = preference;
            _settings.Speech = selected.Name;
            if(!SaveSettings())
            {
                (_settings.Device,_settings.Speech)=original;
                var failed = _model;
                _model=null;
                await Task.Run(() => failed.Dispose());
                if(canFallback && !token.IsCancellationRequested)
                    _model=await Task.Run(()=>SpeechDevice.Load(Path.Combine(Models,previous.Name),devices,original.Device,token).Model,token);
                throw new IOException("Could not save the new speech model. Check folder permissions.");
            }
            downloaded=false;
            SpeechPicker.SelectedItem = selected;
            _activeSpeech=loaded.Active;
            _speechCosts.Clear();
            ShowHardwareGuide();
            _backendLabel = loaded.Active.Index >= 0 ? "GPU" : "CPU";
            DeviceStatus.Text = loaded.Active.Index >= 0
                ? $"{loaded.Warning}Active GPU · {loaded.Active.Name} ({loaded.Active.Backend})"
                : loaded.Warning.Length > 0 ? loaded.Warning : "Active device · CPU";
            if (retryGpuOnRestart) DeviceStatus.Text="CPU session · Quit from the tray and reopen to scan for a GPU.";
            ModelDetail.Text = $"{selected.Label} · {loaded.Active.Backend}";
            if (selected != previous || _initialLoad)
            {
                // Stay in Preparing until pruning completes so a second switch cannot race deletion.
                try { await ModelFile.PruneSpeech(Models,selected,token); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                { ModelDetail.Text+=" · Previous model could not be removed. Check the model folder."; }
            }
            _initialLoad = false;
            SetStatus(State.Ready,"Ready to dictate",loaded.Warning.Length > 0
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
            SpeechPicker.SelectedItem = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? previous;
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
