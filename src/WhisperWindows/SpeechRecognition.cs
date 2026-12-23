using System.IO;
using NAudio.Wave;
using SherpaOnnx;
using Whisper.net;

namespace WhisperWindows;

internal readonly record struct SpeechWord(double Start,double End,string Text);
internal sealed record SpeechSegment(double Start,double End,string Text,List<SpeechWord> Words);
internal interface ISpeechRecognizer : IDisposable
{
    bool PreserveShortContext=>false;
    bool CoarseTiming=>false;
    Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token);
}

internal sealed class WhisperSpeech : ISpeechRecognizer
{
    public bool PreserveShortContext=>true;
    private readonly WhisperProcessor processor;
    internal WhisperSpeech(WhisperFactory factory,string language,bool timed,string? prompt=null)
    {
        var builder=SpeechLanguage.Builder(factory,language);
        if(!string.IsNullOrEmpty(prompt)) builder.WithPrompt(prompt);
        if(timed) builder.WithTokenTimestamps();
        processor=builder.Build();
    }

    public async Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        var result=new List<SpeechSegment>();
        await foreach(var segment in processor.ProcessAsync(samples,token))
        {
            var words=new List<SpeechWord>();
            foreach(var t in segment.Tokens)
            {
                if(string.IsNullOrEmpty(t.Text) || t.Text.StartsWith("<|") || t.Text.StartsWith("[_")) continue;
                if(words.Count==0 || char.IsWhiteSpace(t.Text[0]))
                    words.Add(new(t.Start*.01,t.End*.01,t.Text));
                else words[^1]=new(words[^1].Start,t.End*.01,words[^1].Text+t.Text);
            }
            result.Add(new(segment.Start.TotalSeconds,segment.End.TotalSeconds,segment.Text.Trim(),words));
        }
        return result;
    }

    public void Dispose()=>processor.Dispose();
}

internal sealed class ParakeetSpeech : ISpeechRecognizer
{
    private readonly OfflineRecognizer recognizer;
    internal ParakeetSpeech(string path)
    {
        var config=new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate=16000;
        config.FeatConfig.FeatureDim=128;
        config.ModelConfig.ModelType="nemo_transducer";
        config.ModelConfig.NumThreads=Math.Clamp(Environment.ProcessorCount/2,1,6);
        config.ModelConfig.Transducer.Encoder=Path.Combine(path,"encoder.onnx");
        config.ModelConfig.Transducer.Decoder=Path.Combine(path,"decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner=Path.Combine(path,"joiner.int8.onnx");
        config.ModelConfig.Tokens=Path.Combine(path,"tokens.txt");
        recognizer=new(config);
    }

    public Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var stream=recognizer.CreateStream();
        stream.AcceptWaveform(16000,samples);
        recognizer.Decode(stream);
        token.ThrowIfCancellationRequested();
        var result=stream.Result;
        var text=result.Text.Trim();
        if(text.Length==0) return Task.FromResult(new List<SpeechSegment>());
        var times=result.Timestamps;
        var pieces=result.Tokens;
        var duration=samples.Length/16000d;
        var words=new List<SpeechWord>();
        if(times.Length==pieces.Length)
        {
            for(int i=0;i<times.Length;i++)
            {
                var piece=pieces[i].Replace('▁',' ');
                if(piece.Length==0) continue;
                double start=Math.Clamp(times[i],0,duration);
                // TDT emits token onsets. Estimate the end without stretching a word
                // across a pause when punctuation is emitted with the next speaker.
                double end=Math.Clamp(i+1<times.Length ? times[i+1] : start+.16,start,Math.Min(duration,start+.4));
                if(words.Count==0 || char.IsWhiteSpace(piece[0])) words.Add(new(start,end,piece));
                else
                {
                    var previous=words[^1];
                    words[^1]=new(previous.Start,piece.All(char.IsPunctuation)?previous.End:end,previous.Text+piece);
                }
            }
        }
        return Task.FromResult(new List<SpeechSegment>{
            new(words.Count>0?words[0].Start:0,words.Count>0?words[^1].End:duration,text,words)});
    }

    internal async Task<string> Dictate(Stream wave,string vadPath,CancellationToken token)
    {
        using var reader=new WaveFileReader(wave);
        var source=reader.ToSampleProvider();
        // Keep short commands intact. A pause detector can miss a single word.
        if(reader.SampleCount<=20*SpeechChunk.Rate)
        {
            var audio=new float[reader.SampleCount];
            int count=source.Read(audio,0,audio.Length);
            if(count==0) return "";
            SpeechChunks.Normalize(audio.AsSpan(0,count));
            return string.Join(" ",(await Decode(audio,token)).Select(s=>s.Text));
        }
        using var vad=new SpeechChunks(vadPath);
        var parts=new List<string>();
        string tail="";
        foreach(var chunk in vad.Read(source,token))
        {
            if(chunk.Audio.Length==0) { tail=""; continue; }
            var segments=await Decode(chunk.Audio,token);
            int skip=chunk.Overlap ? Meeting.SharedWords(tail,Meeting.OverlapText(segments,0,1)) : 0;
            double cut=(chunk.Next-chunk.Start)/(double)SpeechChunk.Rate;
            tail=Meeting.OverlapText(segments,cut,cut+1);
            parts.AddRange(segments.SelectMany(s=>s.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries)).Skip(skip));
        }
        return string.Join(" ",parts);
    }

    internal bool Disposed {get;private set;}
    public void Dispose()
    {
        recognizer.Dispose();
        Disposed=true;
    }
}
