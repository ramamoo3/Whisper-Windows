using System.IO;
using System.Security.Cryptography;
using System.Net.Http;
using Whisper.net;
using Whisper.net.LibraryLoader;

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
    private string Models => Path.Combine(_data,"Models");

    private async Task LoadModelAsync(ModelFile? selected = null)
    {
        var token = _shutdown.Token;
        var previous = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? ModelFile.Speech[0];
        selected ??= previous;
        SetStatus(State.Preparing,"Checking speech model",selected.Label);
        ModelDetail.Text = selected.Label;
        var progress = new Progress<string>(s => ModelDetail.Text = StatusDetail.Text = s);
        try
        {
            var path = await selected.Ensure(Models,progress,token);
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
            ModelDetail.Text = "Loading " + selected.Label;
            await Task.Run(() =>
            {
                _model?.Dispose();
                _model = null;
                try { _model = WhisperFactory.FromPath(path); }
                catch
                {
                    if (previous != selected && File.Exists(Path.Combine(Models,previous.Name)))
                        _model = WhisperFactory.FromPath(Path.Combine(Models,previous.Name));
                    throw;
                }
            },token);
            _settings.Speech = selected.Name;
            SpeechPicker.SelectedItem = selected;
            ModelDetail.Text = $"{selected.Label} · {RuntimeOptions.LoadedLibrary}";
            if (SaveSettings())
            {
                // Stay in Preparing until pruning completes so a second switch cannot race deletion.
                foreach (var other in ModelFile.Speech.Where(m => m != selected))
                {
                    var old = Path.Combine(Models,other.Name);
                    if (await other.Valid(old,token)) File.Delete(old);
                }
            }
            SetStatus(State.Ready,"Ready to dictate","Hold your shortcut in a text field, then release to transcribe.");
        }
        catch (OperationCanceledException) when (_closing) { }
        catch (Exception ex)
        {
            ModelDetail.Text = ex.Message;
            SpeechPicker.SelectedItem = ModelFile.Speech.FirstOrDefault(m => m.Name == _settings.Speech) ?? previous;
            SetStatus(_model == null ? State.SetupError : State.Ready,"Check speech model settings",ex.Message);
        }
    }
}
