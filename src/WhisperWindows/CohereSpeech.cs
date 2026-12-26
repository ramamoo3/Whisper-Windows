using System.IO;
using SherpaOnnx;

namespace WhisperWindows;

// Sherpa 2.0.4 exposes the text decoder of this Nano conversion. Its
// interface requires a language and provides no word alignment or detection.
internal sealed class CohereSpeech : ISpeechRecognizer
{
    internal static readonly string[] Languages=
        ["ar","de","el","en","es","fr","it","ja","ko","nl","pl","pt","vi","zh"];
    internal static bool Supports(string? language)=>language!=null && Languages.Contains(language);
    public bool CoarseTiming=>true;
    private const int Rate=SpeechChunk.Rate;
    private readonly OfflineRecognizer recognizer;

    internal CohereSpeech(string path,string language)
    {
        if(!Supports(language))
            throw new ArgumentException("Select a supported spoken language for Cohere Transcribe 2 Nano.",nameof(language));
        // MeetingBundle verifies each digest at setup. Catch files removed or
        // truncated during capture before handing external tensor data to ORT.
        foreach(var file in MeetingBundle.Cohere.Files)
        {
            var info=new FileInfo(Path.Combine(path,file.Name));
            LocalSummary.CheckPath(info.FullName);
            if(!info.Exists || info.Length!=file.Size)
                throw new IOException($"Missing or damaged Cohere Nano file ({file.Name}). Download the model again.");
        }
        var config=new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate=Rate;
        config.FeatConfig.FeatureDim=128;
        config.ModelConfig.NumThreads=Math.Clamp(Environment.ProcessorCount/2,1,4);
        config.ModelConfig.Provider="cpu";
        config.ModelConfig.CohereTranscribe.Encoder=Path.Combine(path,"encoder.onnx");
        config.ModelConfig.CohereTranscribe.Decoder=Path.Combine(path,"decoder.onnx");
        config.ModelConfig.CohereTranscribe.Language=language;
        config.ModelConfig.CohereTranscribe.UsePunct=1;
        config.ModelConfig.CohereTranscribe.UseItn=0; // Verbatim. Apply user cleanup separately.
        config.ModelConfig.Tokens=Path.Combine(path,"tokens.txt");
        recognizer=new(config);
    }

    private (string Text,int Count) Recognize(float[] audio,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream=recognizer.CreateStream();
        stream.AcceptWaveform(Rate,audio);
        recognizer.Decode(stream);
        token.ThrowIfCancellationRequested();
        var result=stream.Result;
        // Individual tokens can split a UTF-8 character. Only the assembled
        // text is suitable for display, export and indexing.
        return (result.Text.ReplaceLineEndings(" ").Trim(),result.Tokens?.Length??0);
    }

    // Sherpa 2.0.4 caps decoding at six tokens per second. An unusually
    // dense utterance can hit that limit, especially in Arabic, Greek and
    // Polish. Allow one bounded retry with a silent tail, never new speech.
    internal static int RetryLength(int length,int count)=>
        count>0 && count>=length*6/Rate ? Math.Min(30*Rate,length+Math.Max(Rate,length/2)) : length;

    public Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var segments=new List<SpeechSegment>();
        // SpeechChunks limits inputs to 20s, comfortably below the graph's
        // context limit. Never silently truncate a longer caller's input.
        if(samples.Length>30*Rate) throw new ArgumentException("Split long audio into shorter speech chunks.",nameof(samples));
        if(samples.Length<Rate/10 || !samples.AsSpan().ContainsAnyExcept(0f))
            return Task.FromResult(segments);
        double duration=samples.Length/(double)Rate;
        if(samples.Length<Rate) Array.Resize(ref samples,Rate);
        var (text,count)=Recognize(samples,token);
        int longer=RetryLength(samples.Length,count);
        if(text.Length!=0 && longer>samples.Length)
        {
            Array.Resize(ref samples,longer);
            var retry=Recognize(samples,token);
            if(retry.Text.Length>text.Length && retry.Text.StartsWith(text,StringComparison.Ordinal))
                text=retry.Text;
        }
        if(TranscriptClipboard.HasWords(text))
            segments.Add(new(0,duration,text,[]));
        return Task.FromResult(segments);
    }

    public void Dispose()=>recognizer.Dispose();
}
