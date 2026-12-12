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
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Name);
        if (await Valid(path, token)) return path;
        var temp = path + ".download";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        token = timeout.Token;
        try
        {
            using var input = await Downloads.GetStreamAsync(Url ?? "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/" + Name, token);
            await using (var output = new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None,131072,true))
            {
                var buffer = new byte[131072];
                long percent = -1;
                int count;
                while ((count = await input.ReadAsync(buffer,token)) > 0)
                {
                    if (output.Position + count > Size) throw new InvalidDataException("Unexpected download size.");
                    await output.WriteAsync(buffer.AsMemory(0,count), token);
                    if (percent != output.Position * 100 / Size)
                    {
                        percent = output.Position * 100 / Size;
                        progress.Report($"Downloading {Label} · {percent}%");
                    }
                }
            }
            if (!await Valid(temp,token)) throw new InvalidDataException("Model integrity check failed. Retry the download.");
            File.Move(temp,path,true);
            return path;
        }
        finally { File.Delete(temp); }
    }
}

public partial class MainWindow
{
    private string Models => _settings.ModelFolder ?? Path.Combine(_data,"Models");

    private string _backendLabel = "Dictation";
    private bool _settingDevice;
    private bool _initialLoad = true;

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
        selected ??= previous;
        SetStatus(State.Preparing,"Checking speech model",selected.Label);
        ModelDetail.Text = selected.Label;
        var progress = new Progress<string>(s => ModelDetail.Text = StatusDetail.Text = s);
        try
        {
            var path = await selected.Ensure(Models,progress,token);
            DeviceStatus.Text = "Loading speech engine…";
            ModelDetail.Text = "Loading " + selected.Label;
            var devices = await Task.Run(()=>SpeechDevice.Discover(preference==SpeechDevice.Cpu.Id),token);
            _settingDevice = true;
            try
            {
                DevicePicker.ItemsSource = devices;
                if (_initialLoad) Suggestions.SelectedItem=Notes.Suggest(Notes.FreeGB(),GpuCapacity);
                DevicePicker.SelectedItem = devices.FirstOrDefault(d => d.Id == preference) ?? SpeechDevice.Auto;
            }
            finally { _settingDevice = false; }
            var result = await Task.Run(() =>
            {
                _model?.Dispose();
                _model = null;
                try { return SpeechDevice.Load(path,devices,preference,token); }
                catch (Exception) when (!token.IsCancellationRequested && previous != selected &&
                    File.Exists(Path.Combine(Models,previous.Name)))
                {
                    _model = SpeechDevice.Load(Path.Combine(Models,previous.Name),devices,_settings.Device ?? SpeechDevice.Auto.Id,token).Model;
                    throw;
                }
            },token);
            _model = result.Model;
            bool retryGpuOnRestart=_settings.Device==SpeechDevice.Cpu.Id && preference==SpeechDevice.Auto.Id && result.Active.Index<0;
            _settings.Device = preference;
            _settings.Speech = selected.Name;
            SpeechPicker.SelectedItem = selected;
            _backendLabel = result.Active.Index >= 0 ? "Dictation · GPU" : "Dictation · CPU";
            DeviceStatus.Text = result.Active.Index >= 0
                ? $"{result.Warning}Active GPU · {result.Active.Name} ({result.Active.Backend})"
                : result.Warning.Length > 0 ? result.Warning : "Active device · CPU";
            if (retryGpuOnRestart) DeviceStatus.Text="CPU session · Quit from the tray and reopen to scan for a GPU.";
            ModelDetail.Text = $"{selected.Label} · {result.Active.Backend}";
            if (SaveSettings() && (selected != previous || _initialLoad))
            {
                // Stay in Preparing until pruning completes so a second switch cannot race deletion.
                foreach (var other in ModelFile.Speech.Where(m => m != selected))
                {
                    var old = Path.Combine(Models,other.Name);
                    if (await other.Valid(old,token)) File.Delete(old);
                }
            }
            _initialLoad = false;
            SetStatus(State.Ready,"Ready to dictate",result.Warning.Length > 0
                ? DeviceStatus.Text : "Hold your shortcut in a text field, then release to transcribe.");
        }
        catch (OperationCanceledException) when (_closing) { }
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
    }
}
