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
    Task<List<SpeechSegment>> DecodeChunk(SpeechChunk chunk,CancellationToken token)=>Decode(chunk.Audio,token);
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

    public Task<List<SpeechSegment>> DecodeChunk(SpeechChunk chunk,CancellationToken token)=>
        WithOpening(chunk,Decode,token);

    internal static async Task<List<SpeechSegment>> WithOpening(SpeechChunk chunk,
        Func<float[],CancellationToken,Task<List<SpeechSegment>>> decode,CancellationToken token)
    {
        var result=await decode(chunk.Audio,token);
        // A TDT decode can begin well into a voiced chunk after a handoff.
        // Retry only the missing prefix once. Keep the original suffix intact.
        if(!chunk.VoicedOpening || result is not [var suffix] || suffix.Words.Count==0 ||
            !double.IsFinite(suffix.Start) || suffix.Start<5 || suffix.Start>=chunk.Audio.Length/(double)SpeechChunk.Rate)
            return result;
        int end=(int)(suffix.Start*SpeechChunk.Rate);
        int windows=end<=10*SpeechChunk.Rate ? 1 : 2;
        for(int i=0;i<windows;i++)
        {
            int start=i*end/windows,stop=(i+1)*end/windows;
            token.ThrowIfCancellationRequested();
            var retry=await decode(chunk.Audio[start..stop],token);
            if(retry is not [var prefix] || prefix.Start>2 || prefix.Words.Count<2 ||
                string.Concat(prefix.Words.Select(w=>w.Text)).Trim()!=prefix.Text) break;
            double offset=start/(double)SpeechChunk.Rate;
            var words=prefix.Words.Select(w=>new SpeechWord(offset+w.Start,offset+w.End,w.Text)).ToList();
            result.Insert(result.Count-1,new(offset+prefix.Start,offset+prefix.End,prefix.Text,words));
        }
        // A word straddling the split can be emitted by both windows.
        // Prefer the later copy, never removing words from the original.
        for(int i=result.Count-2;i>=0;i--)
        {
            var left=result[i];
            var right=result[i+1];
            if(right.Start-left.End>.5 || Meeting.SharedWords(left.Words[^1].Text,right.Words[0].Text)!=1) continue;
            left.Words.RemoveAt(left.Words.Count-1);
            result[i]=left with { End=left.Words[^1].End,Text=string.Concat(left.Words.Select(w=>w.Text)).Trim() };
        }
        return result;
    }

    internal bool Disposed {get;private set;}
    public void Dispose()
    {
        recognizer.Dispose();
        Disposed=true;
    }
}

internal static class DictationSpeech
{
    internal static async Task<string> Dictate(this ISpeechRecognizer recognizer,Stream wave,string vadPath,CancellationToken token)
    {
        using var reader=new WaveFileReader(wave);
        var source=reader.ToSampleProvider();
        // Keep short commands intact. A pause detector can miss a single word.
        if(reader.SampleCount<=20*SpeechChunk.Rate)
        {
            var audio=new float[reader.SampleCount];
            int count=source.Read(audio,0,audio.Length);
            if(count==0) return "";
            if(count!=audio.Length) Array.Resize(ref audio,count);
            SpeechChunks.Normalize(audio);
            // Long near-silent edges can cause TDT to skip the opening phrase.
            // Keep half a second on both sides, normalize quiet microphones first,
            // and never discard a command that falls below the trim threshold.
            if(audio.Length>=2*SpeechChunk.Rate)
            {
                var (trimmed,_)=Meeting.TrimSilence(audio,count,.0005f,SpeechChunk.Rate/2);
                if(trimmed.Length!=0) audio=trimmed;
            }
            return string.Join(" ",(await recognizer.Decode(audio,token)).Select(s=>s.Text));
        }
        using var vad=new SpeechChunks(vadPath);
        var parts=new List<string>();
        string tail="";
        foreach(var chunk in vad.Read(source,token))
        {
            if(chunk.Audio.Length==0) { tail=""; continue; }
            var segments=await recognizer.DecodeChunk(chunk,token);
            int skip=chunk.Overlap ? Meeting.SharedWords(tail,Meeting.OverlapText(segments,0,1)) : 0;
            double cut=(chunk.Next-chunk.Start)/(double)SpeechChunk.Rate;
            tail=Meeting.OverlapText(segments,cut,cut+1);
            parts.AddRange(segments.SelectMany(s=>s.Text.Split(' ',StringSplitOptions.RemoveEmptyEntries)).Skip(skip));
        }
        return string.Join(" ",parts);
    }
}
