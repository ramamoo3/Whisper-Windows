using System.IO;

namespace WhisperWindows;

// Publish immutable, versioned directories by a single same-volume rename.
// A replacement uses a new version name. Never overwrite a user's changed files.
internal sealed record MeetingBundle(string Name, params ModelFile[] Files)
{
    internal string Label {get;init;}=Name;
    private const string QwenRoot="https://huggingface.co/ggml-org/Qwen3-ASR-1.7B-GGUF/resolve/3b2c29585c2180452ccb14d3b6b58127f352400d/";
    internal static readonly ModelFile AsrModel=new("Qwen3-ASR 1.7B Q8_0","Qwen3-ASR-1.7B-Q8_0.gguf",2165035232,
        "cd5f5ce9d7c9c03ff47d54d7f2726e63a39e61e3001640c5d08b6e4d3aed1e6d",QwenRoot+"Qwen3-ASR-1.7B-Q8_0.gguf","model");
    internal static readonly ModelFile Projector=new("Qwen3-ASR BF16 projector","mmproj-Qwen3-ASR-1.7B-BF16.gguf",641774016,
        "bcce9cc8214aa8b853e379df109f9c809d65857e2f20e26603d600a89f0e0ec2",QwenRoot+"mmproj-Qwen3-ASR-1.7B-BF16.gguf","mmproj");
    internal static readonly MeetingBundle Qwen=new("Qwen3-ASR-1.7B-Q8_0",AsrModel,Projector) { Label="Qwen3-ASR 1.7B Q8_0" };

    private const string CohereLargeRoot="https://huggingface.co/ggml-org/cohere-transcribe-2.0-GGUF/resolve/b26fe47af11efd31155c56ae45299a56840fcfb8/";
    internal static readonly MeetingBundle CohereLarge=new("Cohere-Transcribe-2-Q8_0",
        new("Cohere Transcribe 2","cohere-transcribe-2.0-Q8_0.gguf",160930880,
            "5f116bff673ecc27741874ee67d1a21e81afac19ea6bdf0444a49d91dbf1077b",CohereLargeRoot+"cohere-transcribe-2.0-Q8_0.gguf"),
        new("Cohere Transcribe 2 encoder","mmproj-cohere-transcribe-2.0-Q8_0.gguf",2105130240,
            "0e454afa0be67a1bd0b9bd9ee04ddd3edaec613a0ba709d0ef9b067000b94a7a",CohereLargeRoot+"mmproj-cohere-transcribe-2.0-Q8_0.gguf")) { Label="Cohere Transcribe 2" };

    private const string CohereRoot="https://huggingface.co/Sporer/sherpa-onnx-cohere-transcribe-2.0-nano-int8/resolve/9bff1a1247b6d156ed361deecbebbc644faeba79/";
    internal static readonly MeetingBundle Cohere=new("Cohere-2-Nano-int8",
        new("Cohere Nano · decoder.onnx","decoder.onnx",452998,
            "0550d6079c2e8e8dcf459efc915d31592a711d627bf4e480d1ae7bb74d160a4f",CohereRoot+"decoder.onnx"),
        new("Cohere Nano · decoder.onnx.data","decoder.onnx.data",143052800,
            "edcf36a57a2e885e1c1b0af3748481a068bc768226ec23b06d9307e14482a866",CohereRoot+"decoder.onnx.data"),
        new("Cohere Nano · encoder.onnx","encoder.onnx",2434985,
            "c4ef6ee9a3f15c99b3ee709de848e1336fc1cc4d64480ab2edae7abecf9bf76c",CohereRoot+"encoder.onnx"),
        new("Cohere Nano · encoder.onnx.data","encoder.onnx.data",371791872,
            "3598ea22525ec29c7a4f59b13833fd98c68efb9df9cb84702de1c848307ddece",CohereRoot+"encoder.onnx.data"),
        new("Cohere Nano · LICENSE","LICENSE",11358,
            "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30",CohereRoot+"LICENSE"),
        new("Cohere Nano · NOTICE.md","NOTICE.md",749,
            "032d6b7202b96d6f708662346551715ecb09d52557b560efaf6a09ece9ff9701",CohereRoot+"NOTICE.md"),
        new("Cohere Nano · tokens.txt","tokens.txt",207432,
            "21ab6cd6f8e45f78021764f2e904e66434ff3a82508463a7f0a218eada320899",CohereRoot+"tokens.txt")) { Label="Cohere Transcribe 2 Nano · CPU" };

    private const string DecoderRoot="https://huggingface.co/csukuangfj/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/resolve/47ae16ffe8296c615b38407145d645adf5f9e8c0/";
    internal static readonly ModelFile Vad=new("Silero VAD","silero_vad.onnx",2204103,
        "f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31",
        "https://raw.githubusercontent.com/snakers4/silero-vad/446da2ad95fc90d67a3b12e12ea3f5410b9b3ec4/src/silero_vad/data/silero_vad.onnx");
    internal static readonly MeetingBundle Parakeet=new("Parakeet-v3-q4",
        new("Parakeet Q4 encoder","encoder.onnx",679469428,
            "7ba528101e57769816216e35cbb3fb4fdeaac18b01eed54cc4e97d8fc01e43b5",
            "https://huggingface.co/fyychs/parakeet-tdt-0.6b-v3-nbits-sherpa-onnx/resolve/7eb0fe10eb354833cebfde598eafa669dc231753/q4/encoder.onnx"),
        new("Parakeet decoder","decoder.int8.onnx",11845274,
            "0222a86147299d4dee90edf95b6d13827edb42ad8b7c9cf0b2582f030937c0b5",DecoderRoot+"decoder.int8.onnx"),
        new("Parakeet joiner","joiner.int8.onnx",6355277,
            "cbd02f3696e9944970111fb439d9c3fd365a80374565f13f2b9c7007d253fc98",DecoderRoot+"joiner.int8.onnx"),
        new("Parakeet tokens","tokens.txt",93939,
            "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d",DecoderRoot+"tokens.txt")) { Label="Parakeet v3 Q4 · CPU" };

    private const string TinyRoot="https://huggingface.co/TelegramMessenger/TinyASR/resolve/a0af25f631486ab93cc7dcc692123e968d31830d/";
    internal static readonly MeetingBundle Tiny=new("TinyASR-int4",
        new("TinyASR · English, Russian and Ukrainian","en-ru-uk.tzf.gz",33400935,
            "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53",TinyRoot+"models/en-ru-uk.tzf.gz"),
        new("TinyASR · Spanish, Italian and Portuguese","en-es-it-pt.tzf.gz",32201841,
            "7f2dcfcf16abd076769291aff538afa48ae08697c1ec69b90c7b9896f28b2e20",TinyRoot+"models/en-es-it-pt.tzf.gz"),
        new("TinyASR · French and German","fr-de.tzf.gz",32274593,
            "bad824503ae2250abab9004e36e863746e540209e01200a2294314e185a6b226",TinyRoot+"models/fr-de.tzf.gz"),
        new("TinyASR · LICENSE","LICENSE",11357,
            "58d1e17ffe5109a7ae296caafcadfdbe6a7d176f0bc4ab01e12a689b0499d8bd",TinyRoot+"LICENSE")) { Label="TinyASR · CPU" };
    internal static readonly MeetingBundle[] All=[Parakeet,Cohere,CohereLarge,Qwen];
    // TinyASR is offered for dictation. Meetings can share it, but not pick it alone.
    internal static readonly MeetingBundle[] Downloads=[..All,Tiny];

    internal async Task<bool> Valid(string path,CancellationToken token)
    {
        LocalSummary.CheckPath(path);
        if(!Directory.Exists(path)) return false;
        foreach(var file in Files)
        {
            var item=Path.Combine(path,file.Name);
            LocalSummary.CheckPath(item);
            if(!await file.Valid(item,token)) return false;
        }
        return true;
    }

    // Hashing a large model takes several seconds and delays recording. Check each
    // copy in full once per run, and again if a file's size or date changes.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string,string),string> Checked=new();
    private string Stamp(string path)=>string.Join('|',Files.Select(file=>{
        var info=new FileInfo(Path.Combine(path,file.Name));
        LocalSummary.CheckPath(info.FullName);
        return info.Exists ? info.Length+" "+info.LastWriteTimeUtc.Ticks : "missing";
    }));

    internal async Task Verify(string path,CancellationToken token)
    {
        var key=(Name,Path.GetFullPath(path).ToUpperInvariant());
        string stamp=Stamp(path);
        if(Checked.TryGetValue(key,out var earlier) && earlier==stamp) return;
        foreach(var file in Files)
        {
            var item=Path.Combine(path,file.Name);
            LocalSummary.CheckPath(item);
            if(!await file.Valid(item,token))
                throw new IOException($"Missing or damaged {file.Label} ({file.Name}). Move {path} aside and retry the download, or choose Whisper in Settings.");
        }
        Checked[key]=stamp;
    }

    internal async Task<string> Install(string root,IProgress<string>? progress,CancellationToken token,string? source=null,
        System.Net.Http.HttpClient? client=null)
    {
        if(source==null) ArgumentNullException.ThrowIfNull(progress);
        token.ThrowIfCancellationRequested();
        string target=Path.Combine(root,Name);
        LocalSummary.CheckPath(target);
        if(Directory.Exists(target))
        {
            if(source==null)
            {
                await Verify(target,token);
                return target;
            }
            throw new IOException($"Check existing model folder {target}. Choose an empty location or move the folder first.");
        }
        var stage=target+"."+Guid.NewGuid().ToString("N")+".download";
        Directory.CreateDirectory(stage);
        try
        {
            foreach(var file in Files)
            {
                token.ThrowIfCancellationRequested();
                if(source==null) await file.Ensure(stage,progress!,token,client);
                else
                {
                    var input=Path.Combine(source,file.Name);
                    LocalSummary.CheckPath(input);
                    await using var reader=File.OpenRead(input);
                    await using var writer=new FileStream(Path.Combine(stage,file.Name),FileMode.CreateNew,FileAccess.Write);
                    await reader.CopyToAsync(writer,token);
                }
            }
            if(!await Valid(stage,token)) throw new IOException("Meeting model verification failed.");
            token.ThrowIfCancellationRequested();
            Directory.Move(stage,target);
            return target;
        }
        catch
        {
            LocalSummary.CheckPath(stage);
            // A retry gets a fresh GUID. Unlike a direct Whisper download,
            // partial files inside this private stage can never be resumed.
            foreach(var file in Files)
            {
                var item=Path.Combine(stage,file.Name);
                File.Delete(item);
                if(source==null) File.Delete(item+".part");
            }
            if(!Directory.EnumerateFileSystemEntries(stage).Any()) Directory.Delete(stage);
            throw;
        }
    }

    internal async Task Prune(string path)
    {
        if(!await Valid(path,default)) return;
        foreach(var file in Files) File.Delete(Path.Combine(path,file.Name));
        if(!Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
    }
}

// Final transcripts can use their own model. No bundle means the dictation model.
internal sealed record MeetingChoice(string Label,string Hint,MeetingBundle? Bundle=null)
{
    internal static readonly MeetingChoice[] All=[
        new("Same as dictation","One speech model for dictation, captions and transcripts."),
        new(MeetingBundle.CohereLarge.Label,"14 languages · 2.3 GB · Best with a graphics card · chunk timing.",MeetingBundle.CohereLarge),
        new(MeetingBundle.Cohere.Label,"Choose the audio language · 14 languages · 518 MB · chunk timing.",MeetingBundle.Cohere),
        new(MeetingBundle.Parakeet.Label,"25 European languages · CPU · 698 MB.",MeetingBundle.Parakeet)];
    // No longer offered. Anyone already using it keeps it until they switch.
    private static readonly MeetingChoice Qwen=
        new(MeetingBundle.Qwen.Label,"30 languages + 22 Chinese dialects · 2.8 GB · chunk timing.",MeetingBundle.Qwen);
    internal static MeetingChoice Find(string? name)=>All.Append(Qwen).FirstOrDefault(c=>c.Bundle?.Name==name)??All[0];
    internal static MeetingChoice[] Offered(MeetingChoice current)=>All.Contains(current) ? All : [..All,current];
    public override string ToString()=>Label;
}
