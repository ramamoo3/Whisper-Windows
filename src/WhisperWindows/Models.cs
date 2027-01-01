using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Net.Http;
using Whisper.net;

namespace WhisperWindows;

internal record ModelFile(string Label, string Name, long Size, string Hash, string? Url = null, string? Role = null)
{
    internal const string WhisperRevision = "5359861c739e955e79d9a303bcbc70fb988958b1";
    internal static readonly ModelFile[] Speech = [
        new("Large v3 Turbo · 547 MiB", "ggml-large-v3-turbo-q5_0.bin",574041195,"394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2"),
        new("Small English · 465 MiB","ggml-small.en.bin",487614201,"c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d"),
        new("Base English · 141 MiB","ggml-base.en.bin",147964211,"a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002"),
        new("Tiny English · 74 MiB","ggml-tiny.en.bin",77704715,"921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f"),
        new("Base multilingual · 141 MiB","ggml-base.bin",147951465,"60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe"),
        new("Tiny multilingual · 74 MiB","ggml-tiny.bin",77691713,"be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21")
    ];
    internal static readonly ModelFile TheWhisper=new("TheWhisper Large v3 Turbo · 547 MiB","thewhisper-large-v3-turbo-q5_0.bin",574040862,
        "fee6d43e3197c50f5561dd01fac580cf4636f22da77139cdfdc3abffa27d89d3",
        "https://huggingface.co/akabhinav32/thewhisper-large-v3-turbo-ggml-q5_0/resolve/23edfd6d5eaa275b68b95945aac82b7671e000d2/thewhisper-turbo-q5_0.ggml");
    internal static readonly ModelFile[] Whispers=[TheWhisper,..Speech];
    internal static readonly ModelFile Voices = new("Speaker detection · 25 MiB","wespeaker_en_voxceleb_resnet34.onnx",26534404,
        "6928c40c3b5c695352998c261cb6f2250c4e52a991e324c0f63c2e10fe7c31f8",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/wespeaker_en_voxceleb_resnet34.onnx");
    internal static readonly ModelFile FastVoices = new("3D-Speaker CAM++ · 28 MiB","3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx",29596979,
        "98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5",
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx");
    internal static readonly ModelFile Segmentation = new("Speaker turns · 5.7 MiB","pyannote-segmentation-3.0.onnx",5992913,
        "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079",
        "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/9403a6902bb58e3d5ae8c7e77c3422de279db2e0/model.onnx");
    private static readonly HttpClient Downloads = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal string DownloadUrl => Url ?? $"https://huggingface.co/ggerganov/whisper.cpp/resolve/{WhisperRevision}/{Name}";

    internal async Task<bool> Valid(string path, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != Size) return false;
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, token)).Equals(Hash,StringComparison.OrdinalIgnoreCase);
    }

    internal async Task<string> Ensure(string folder, IProgress<string> progress, CancellationToken token,
        HttpClient? client=null)
    {
        LocalSummary.CheckPath(folder);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Name);
        var part = path + ".part";
        LocalSummary.CheckPath(path);
        LocalSummary.CheckPath(part);
        if (await Valid(path, token))
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
            return path;
        }
        if (File.Exists(path)) throw new IOException($"An unverified file already exists at {path}. Move it before downloading.");
        await DownloadResumableAsync(client??Downloads, DownloadUrl, part, Size, Hash, Label, progress, token);
        token.ThrowIfCancellationRequested();
        File.Move(part, path);
        return path;
    }

    // Resumes deterministic .part files via HTTP Range requests and verifies full-file SHA-256
    // before moving into place. Transient drops keep .part; corrupt completed files are deleted.
    internal static async Task DownloadResumableAsync(
        HttpClient client, string url, string partPath, long expectedSize, string expectedHash,
        string label, IProgress<string> progress, CancellationToken token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            long existing = 0;
            if (File.Exists(partPath))
            {
                existing = new FileInfo(partPath).Length;
                if (existing > expectedSize)
                {
                    File.Delete(partPath);
                    existing = 0;
                }
                else if (existing == expectedSize)
                {
                    await using (var check = File.OpenRead(partPath))
                    {
                        if (Convert.ToHexString(await SHA256.HashDataAsync(check, token)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                            return;
                    }
                    File.Delete(partPath);
                    existing = 0;
                }
            }

            long needed = Math.Max(0, expectedSize - existing);
            var root = Path.GetPathRoot(partPath);
            if (!string.IsNullOrEmpty(root) && new DriveInfo(root).AvailableFreeSpace < needed)
                throw new IOException($"Free at least {needed / 1e9:0.00} GB on the model drive. The old model stays until setup succeeds.");

            using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
            stall.CancelAfter(TimeSpan.FromMinutes(3));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (existing > 0) request.Headers.Range = new RangeHeaderValue(existing, null);

            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0 && attempt == 0)
            {
                File.Delete(partPath);
                continue;
            }
            response.EnsureSuccessStatusCode();

            bool append = existing > 0 &&
                response.StatusCode == HttpStatusCode.PartialContent &&
                response.Content.Headers.ContentRange?.From == existing;
            if (!append) existing = 0;

            await using (var input = await response.Content.ReadAsStreamAsync(stall.Token))
            await using (var output = new FileStream(
                partPath, append ? FileMode.Open : FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
            {
                if (append) output.Seek(existing, SeekOrigin.Begin);
                var buffer = new byte[131072];
                long percent = -1;
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromMinutes(3));
                    int count = await input.ReadAsync(buffer, stall.Token);
                    if (count == 0) break;
                    if (output.Position + count > expectedSize)
                    {
                        output.Dispose();
                        File.Delete(partPath);
                        throw new InvalidDataException("Unexpected download size.");
                    }
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    long nextPercent = output.Position * 100 / expectedSize;
                    if (percent != nextPercent)
                    {
                        percent = nextPercent;
                        progress.Report($"Downloading {label} · {percent}%");
                    }
                }
            }

            if (new FileInfo(partPath).Length != expectedSize)
                throw new IOException("Download ended early. Retry to resume from where it stopped.");
            bool invalid = false;
            await using (var verify = File.OpenRead(partPath))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(verify, token));
                invalid = !actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
            }
            if (invalid)
            {
                File.Delete(partPath);
                throw new InvalidDataException("Model integrity check failed. Retry the download.");
            }
            return;
        }
        throw new IOException("Could not resume the download. Retry.");
    }

    internal static async Task PruneSpeech(string folder,ModelFile selected,CancellationToken token)
    {
        foreach(var other in Whispers.Where(m=>m!=selected))
        {
            var old=Path.Combine(folder,other.Name);
            LocalSummary.CheckPath(old);
            if(await other.Valid(old,token)) File.Delete(old);
            var part=old+".part";
            LocalSummary.CheckPath(part);
            if(File.Exists(part))
                try { File.Delete(part); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

// A primary recognizer owns either one Whisper file or an entire CPU bundle.
internal sealed record SpeechChoice(ModelFile? Whisper,MeetingBundle? Bundle=null)
{
    internal static readonly SpeechChoice[] All=[
        new(ModelFile.TheWhisper), new(null,MeetingBundle.Cohere), new(null,MeetingBundle.Parakeet),
        new(null,MeetingBundle.Tiny), new(ModelFile.Speech[0]), new(ModelFile.Speech[4])];
    // No longer offered. Anyone already using one keeps it until they switch.
    internal static readonly SpeechChoice[] Retired=
        [..ModelFile.Speech.Select(m=>new SpeechChoice(m)).Where(c=>!All.Contains(c))];
    internal static SpeechChoice Find(string? name)=>All.Concat(Retired).FirstOrDefault(m=>m.Name==name)??All[0];
    internal static SpeechChoice[] Offered(SpeechChoice current)=>All.Contains(current) ? All : [..All,current];
    public string Label=>Whisper==null ? Bundle!.Label : Whisper==ModelFile.TheWhisper ? Whisper.Label : "Whisper "+Whisper.Label;
    internal string Name=>Whisper?.Name??Bundle!.Name;
    internal long Bytes=>Whisper?.Size??Bundle!.Files.Sum(f=>f.Size);
    internal string Hint=>Detail+(Bundle==MeetingBundle.Cohere || Bundle==MeetingBundle.Tiny ? " Set Spoken language after switching." : "");
    internal string Detail=>this switch
    {
        {Bundle:{} b} when b==MeetingBundle.Cohere=>"14 languages · CPU · 520 MB including voice detection.",
        {Bundle:{} b} when b==MeetingBundle.Tiny=>"8 languages · CPU · 100 MB including voice detection. Fastest, but misses more words.",
        {Bundle:not null}=>"25 European languages · CPU · 700 MB including voice detection.",
        {Whisper:{} w} when w==ModelFile.TheWhisper=>"39 languages. Whisper Large v3 Turbo covers more. Switching Whisper models replaces the previous download.",
        _=>"Switching Whisper models replaces the previous download."
    };

    internal async Task<string> Ensure(string root,IProgress<string> progress,CancellationToken token)
    {
        if(Whisper!=null) return await Whisper.Ensure(root,progress,token);
        await MeetingBundle.Vad.Ensure(root,progress,token);
        return await Bundle!.Install(root,progress,token);
    }

    // Startup, idle wake, device changes and folder moves are local-only.
    // Only an explicit setup choice may fetch missing speech weights.
    internal async Task<string> VerifyInstalled(string root,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path=Path.Combine(root,Name);
        LocalSummary.CheckPath(path);
        const string missing="Speech model missing. Choose a model and select Download & use in Settings → Speech.";
        if(Whisper!=null)
        {
            if(!File.Exists(path)) throw new FileNotFoundException(missing);
            if(!await Whisper.Valid(path,token))
                throw new IOException($"Could not verify {Name}. Move it aside before downloading again.");
        }
        else
        {
            var vad=Path.Combine(root,MeetingBundle.Vad.Name);
            LocalSummary.CheckPath(vad);
            if(!Directory.Exists(path) || !File.Exists(vad)) throw new FileNotFoundException(missing);
            await Bundle!.Verify(path,token);
            if(!await MeetingBundle.Vad.Valid(vad,token))
                throw new IOException("Could not verify silero_vad.onnx. Move it aside before downloading again.");
        }
        return path;
    }

    internal (IDisposable Model,SpeechDevice Active,string Warning) Load(string path,List<SpeechDevice> devices,
        string preference,CancellationToken token,string language="en")
    {
        token.ThrowIfCancellationRequested();
        if(Whisper!=null)
        {
            var result=SpeechDevice.Load(path,devices,preference,token);
            return (result.Model,result.Active,result.Warning);
        }
        // The selected accelerator still applies to meeting models and summaries.
        return (Bundle==MeetingBundle.Cohere ? new CohereSpeech(path,language) :
            Bundle==MeetingBundle.Tiny ? new TinySpeech(path,language,Path.Combine(Path.GetDirectoryName(path)!,MeetingBundle.Vad.Name)) :
            new ParakeetSpeech(path),
            SpeechDevice.Candidates(devices,preference).First(),"");
    }
}

public partial class MainWindow
{
    private string Models => _settings.ModelFolder ?? Path.Combine(_data,"Models");

    private SpeechDevice? _activeSpeech;
    private readonly Queue<double> _speechCosts=new();


    private readonly System.Windows.Threading.DispatcherTimer _idleTimer=new();
    private Task _releasing=Task.CompletedTask;
    private bool _sleeping;
    private bool SpeechReady=>_model!=null || _sleeping;
    private const string StandbyMessage="Speech model unloaded · Reloads automatically on use";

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
        DeviceStatus.Text=StandbyMessage;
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

    private void ApplyIdlePreference()
    {
        ResetIdleTimer();
        if(!_closing && _sleeping && _state==State.Ready && _work==null && _settings.IdleMinutes==0)
            _modelTask=WarmSpeechAsync();
    }

    private async Task WarmSpeechAsync()
    {
        SetStatus(State.Preparing,"Loading speech model","Preparing Always ready mode…");
        await RestoreSpeech();
        if(_closing) return;
        if(SpeechReady) SetStatus(State.Ready,"Ready to dictate","Speech model loaded.");
        else SetStatus(State.SetupError,"Retry speech setup",DeviceStatus.Text);
    }

    private Task RestoreSpeech()=>EnsureSpeech(_shutdown.Token,required:false);

    // Preview failures can retry on release. A failed final wake needs a
    // working setup button instead of an endlessly failing "Ready" state.
    private async Task EnsureSpeech(CancellationToken token,bool required=true)
    {
        if(_closing || !_sleeping) return;
        try { await WakeSpeech(token); }
        catch(OperationCanceledException)
        {
            if(!_closing) DeviceStatus.Text=StandbyMessage;
            if(required) throw;
        }
        catch(Exception ex)
        {
            _sleeping=false;
            DeviceStatus.Text="Speech model unavailable. Select Choose model. "+ex.Message;
            if(required) throw;
        }
    }

    private Task RestoreAfterMeeting()
    {
        // An AI summary or separate final recognizer already released the
        // primary model. Let the next capture wake it instead of immediately
        // occupying the same memory again when idle release is enabled.
        if(_settings.IdleMinutes==0) return RestoreSpeech();
        if(!_closing && _sleeping) DeviceStatus.Text=StandbyMessage;
        return Task.CompletedTask;
    }

    // Dictation captures audio immediately, even on a cold start. A live
    // draft can start the reload, and the final pass waits for that worker.
    // Meetings need the factory before enabling captions.
    private async Task WakeSpeech(CancellationToken token)
    {
        if(!_sleeping) return;
        await _releasing;
        var selected=SpeechChoice.Find(_settings.Speech);
        var devices=DevicePicker.Items.OfType<SpeechDevice>().ToList();
        var root=Models;
        var language=ExactLanguage(selected);
        DeviceStatus.Text="Reloading speech model…";
        var result=await Task.Run(async ()=>{
            var path=await selected.VerifyInstalled(root,token);
            return selected.Load(path,devices,_settings.Device,token,language);
        },token);
        _model=result.Model;
        _sleeping=false;
        _activeSpeech=result.Active;
        _backendLabel=selected.Whisper==null || result.Active.Index<0 ? "CPU" : "GPU";
        DeviceStatus.Text=selected.Whisper==null ? CpuStatus : result.Warning+"Active device · "+result.Active.Name;
        ShowHardwareGuide();
    }

    private const string CpuStatus="This model runs on CPU. The device above is for Cohere Transcribe 2 and summaries.";
    private string _backendLabel = "Ready";
    private bool _settingDevice;
    private bool _legacyMigrated;
    private CancellationTokenSource? _speechDownload;

    private void Device_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_settingDevice || _closing || _state is not (State.Ready or State.SetupError) ||
            DevicePicker.SelectedItem is not SpeechDevice choice || choice.Id == _settings.Device) return;
        _modelTask = LoadModelAsync(preference:choice.Id);
    }

    private void ShowSpeechChoice(SpeechChoice choice)
    {
        if(!SpeechPicker.Items.Contains(choice)) SpeechPicker.ItemsSource=SpeechChoice.Offered(choice);
        SpeechPicker.SelectedItem=choice;
    }

    private Task LoadModelAsync(SpeechChoice? selected = null, string? preference = null)=>
        PrepareModelAsync(selected,preference,background:false);

    private async Task PrepareModelAsync(SpeechChoice? selected,string? preference,bool background)
    {
        var token = _shutdown.Token;
        preference ??= _settings.Device ?? SpeechDevice.Auto.Id;
        var previous = SpeechChoice.Find(_settings.Speech);
        var original=(Device:_settings.Device ?? SpeechDevice.Auto.Id,_settings.Speech);
        bool downloadRequested=!background && selected!=null;
        selected ??= previous;
        SetStatus(State.Preparing,"Checking speech model",selected.Label);
        ModelDetail.Text = selected.Label;
        var progress = new Progress<string>(s => ModelDetail.Text = StatusDetail.Text = s);
        var candidate=Path.Combine(Models,selected.Name);
        bool downloaded=false;
        try
        {
            await _releasing;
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
            string path;
            var root=Models;
            if(!downloadRequested)
                path=await Task.Run(()=>selected.VerifyInstalled(root,token),token);
            else
            {
                bool existed=File.Exists(candidate);
                using var download=CancellationTokenSource.CreateLinkedTokenSource(token);
                _speechDownload=download;
                UpdateControls();
                try { path=await selected.Ensure(root,progress,download.Token); }
                finally { _speechDownload=null; UpdateControls(); }
                downloaded=selected.Whisper!=null && !existed;
            }
            bool standby=background && _settings.IdleMinutes>0 && _settings.Speech==selected.Name;
            DeviceStatus.Text = standby ? "Checking speech device…" : "Loading speech engine…";
            ModelDetail.Text = standby ? selected.Label : "Loading " + selected.Label;
            var devices = await Task.Run(()=>SpeechDevice.Discover(preference==SpeechDevice.Cpu.Id),token);
            _settingDevice = true;
            try
            {
                DevicePicker.ItemsSource = devices;
                DevicePicker.SelectedItem = devices.FirstOrDefault(d => d.Id == preference) ?? SpeechDevice.Auto;
            }
            finally { _settingDevice = false; }
            if(standby)
            {
                // Sign-in verifies the configured installation and enumerates
                // devices. Defer the large CPU/GPU allocation to first use.
                token.ThrowIfCancellationRequested();
                _activeSpeech=SpeechDevice.Candidates(devices,preference).First();
                RefreshMeetingAsr();
                _sleeping=true;
                DeviceStatus.Text=StandbyMessage;
                SetStatus(State.Ready,"Ready to dictate","Speech loads on first use.");
                return;
            }
            var existingModel = _model;
            var language=ExactLanguage(selected);
            var previousLanguage=ExactLanguage(previous);
            _model = null;
            bool canFallback = !_sleeping && (previous != selected || preference != original.Device) &&
                Path.Exists(Path.Combine(Models, previous.Name));
            var result = await Task.Run(() =>
            {
                existingModel?.Dispose();
                try { return (Loaded: ((IDisposable Model, SpeechDevice Active, string Warning)?)selected.Load(path,devices,preference,token,language), Fallback: (IDisposable?)null, Error: (Exception?)null); }
                catch (Exception ex) when (!token.IsCancellationRequested && canFallback)
                {
                    IDisposable? restored = null;
                    try { restored = previous.Load(Path.Combine(Models,previous.Name),devices,original.Device,token,previousLanguage).Model; }
                    catch (Exception) { }
                    return (Loaded: ((IDisposable Model, SpeechDevice Active, string Warning)?)null, Fallback: restored, Error: ex);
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
                    _model=await Task.Run(()=>previous.Load(Path.Combine(Models,previous.Name),devices,original.Device,token,previousLanguage).Model,token);
                throw new IOException("Could not save the new speech model. Check folder permissions.");
            }
            _sleeping=false;
            downloaded=false;
            ShowSpeechChoice(selected);
            _activeSpeech=loaded.Active;
            RefreshMeetingAsr();
            _speechCosts.Clear();
            _sampleCost=null;
            ShowHardwareGuide();
            _backendLabel = loaded.Active.Index >= 0 ? "GPU" : "CPU";
            DeviceStatus.Text = loaded.Active.Index >= 0
                ? $"{loaded.Warning}Active GPU · {loaded.Active.Name} ({loaded.Active.Backend})"
                : loaded.Warning.Length > 0 ? loaded.Warning : "Active device · CPU";
            if (retryGpuOnRestart) DeviceStatus.Text="CPU session · Quit from the tray and reopen to scan for a GPU.";
            ModelDetail.Text = $"{selected.Label} · {loaded.Active.Backend}";
            if(selected.Whisper==null)
            {
                _backendLabel="CPU";
                DeviceStatus.Text=CpuStatus;
                ModelDetail.Text=selected.Label;
            }
            else if (selected != previous)
            {
                // Stay in Preparing until pruning completes so a second switch cannot race deletion.
                try { await ModelFile.PruneSpeech(Models,selected.Whisper,token); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                { ModelDetail.Text+=" · Previous model could not be removed. Check the model folder."; }
            }
            SetStatus(State.Ready,"Ready to dictate",loaded.Warning.Length > 0
                ? DeviceStatus.Text : "Hold your shortcut in a text field, then release to transcribe.");
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (OperationCanceledException)
        {
            ShowSpeechChoice(previous);
            ModelDetail.Text="Download cancelled or timed out. No speech model was replaced.";
            SetStatus(SpeechReady ? State.Ready : State.SetupError,"Speech setup stopped",ModelDetail.Text);
        }
        catch (Exception ex)
        {
            ModelDetail.Text = ex.Message;
            DeviceStatus.Text = "Could not apply the requested speech settings.";
            _settingDevice = true;
            try { DevicePicker.SelectedItem = DevicePicker.Items.OfType<SpeechDevice>().FirstOrDefault(d=>d.Id==_settings.Device) ?? SpeechDevice.Auto; }
            finally { _settingDevice = false; }
            ShowSpeechChoice(previous);
            SetStatus(SpeechReady ? State.Ready : State.SetupError,"Check speech model settings",ex.Message);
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
