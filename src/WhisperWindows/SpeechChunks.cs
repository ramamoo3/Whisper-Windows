using NAudio.Wave;
using SherpaOnnx;

namespace WhisperWindows;

internal sealed record SpeechChunk(long Start,float[] Audio,bool Overlap,long Next)
{
    internal const int Rate=16000;
    internal double Offset=>Start/(double)Rate;
    internal bool VoicedOpening { get; init; }
}

internal sealed class SpeechChunks : IDisposable
{
    const int Rate=SpeechChunk.Rate, Max=20*Rate, Pad=Rate/2;
    private readonly VoiceActivityDetector detector;

    internal SpeechChunks(string path)
    {
        var config=new VadModelConfig();
        config.SampleRate=Rate;
        config.NumThreads=1;
        config.SileroVad.Model=path;
        config.SileroVad.WindowSize=512;
        config.SileroVad.MinSpeechDuration=.12f;
        config.SileroVad.MinSilenceDuration=.28f;
        config.SileroVad.MaxSpeechDuration=25;
        detector=new(config,30);
    }

    public void Dispose()=>detector.Dispose();

    // Keep the sample clock independent of detection, trimming and overlap.
    internal IEnumerable<SpeechChunk> Read(ISampleProvider source,CancellationToken token,bool preserveShortContext=false)=>
        Split(source,Detect,token,preserveShortContext);

    internal static IEnumerable<SpeechChunk> Split(ISampleProvider source,
        Func<float[],int,CancellationToken,List<(int Start,int End)>> detect,CancellationToken token,bool preserveShortContext=false)
    {
        var buffer=new float[Max+Rate/2]; // look ahead for speech starting near the cut
        int used=0;
        long origin=0;
        bool overlap=false;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            while(used<buffer.Length)
            {
                int n=source.Read(buffer,used,buffer.Length-used);
                if(n==0) break;
                used+=n;
            }
            if(used==0) yield break;
            var spans=detect(buffer,used,token);
            int advance=Math.Min(Max,used);
            bool split=false;
            if(used>Max)
            {
                // Prefer the widest natural pause near the target. The extra
                // half second lets Silero confirm an onset just before 20 s.
                int best=0;
                for(int i=0;i<=spans.Count;i++)
                {
                    int a=i==0 ? 0 : spans[i-1].End;
                    int b=i==spans.Count ? used : spans[i].Start;
                    int cut=Math.Clamp((a+b)/2,15*Rate,Max);
                    int room=Math.Min(cut-a,b-cut);
                    if(room>=Rate/10 && room>best) { advance=cut; best=room; }
                }
                if(best==0) { advance=Max-Rate; split=true; }
            }
            int stop=split?Max:advance;
            var included=spans.Where(s=>s.Start<stop).ToArray();
            int first=included.Length==0?0:Math.Max(0,included[0].Start-Pad);
            int last=included.Length==0?0:Math.Min(stop,included[^1].End+Pad);
            // Preserve the original time origin and Whisper context on short imports.
            if(preserveShortContext && used<=Max && included.Length>0 && origin==0) { first=0; last=used; }
            // Keep silence in place. Only detected speech receives gain.
            var audio=buffer[first..last];
            foreach(var span in included)
                Normalize(audio.AsSpan(span.Start-first,Math.Min(span.End,last)-span.Start));
            // Only the VAD can tell a missed opening from a long quiet lead-in.
            int voiced=0;
            foreach(var span in included)
                voiced+=Math.Max(0,Math.Min(span.End,Math.Min(last,first+4*Rate))-span.Start);
            yield return new(origin+first,audio,overlap,origin+advance) { VoicedOpening=voiced>=2*Rate };
            if(advance==used) yield break;
            overlap=split;
            used-=advance;
            Array.Copy(buffer,advance,buffer,0,used);
            origin+=advance;
        }
    }

    private List<(int Start,int End)> Detect(float[] samples,int count,CancellationToken token)
    {
        var spans=new List<(int,int)>();
        detector.Reset();
        var frame=new float[512];
        for(int i=0;i<count;i+=frame.Length)
        {
            token.ThrowIfCancellationRequested();
            Array.Clear(frame);
            Array.Copy(samples,i,frame,0,Math.Min(frame.Length,count-i));
            // Probe quiet frames without modifying the source or boosting background in ASR.
            Normalize(frame);
            detector.AcceptWaveform(frame);
        }
        detector.Flush();
        while(!detector.IsEmpty())
        {
            var span=detector.Front();
            int start=(int)Math.Clamp(span.Start,0,count);
            int end=(int)Math.Clamp(span.Start+span.Samples.Length,0,count);
            if(end>start) spans.Add((start,end));
            detector.Pop();
        }
        return spans;
    }

    internal static void Normalize(Span<float> samples)
    {
        float peak=0;
        double energy=0;
        foreach(var x in samples)
        {
            peak=Math.Max(peak,Math.Abs(x));
            if(peak>=.08f) return; // most spoken clips need no gain
            energy+=x*x;
        }
        // Avoid boosting near-silence or altering normal speech. Cap the
        // multiplier even when RMS is extremely low relative to the peak.
        if(peak<.00006f || energy<samples.Length*1e-10) return;
        float gain=Math.Min(128,Math.Min(.95f/peak,(float)(.035/Math.Sqrt(energy/samples.Length))));
        if(gain<=1) return;
        for(int i=0;i<samples.Length;i++) samples[i]*=gain;
    }
}
