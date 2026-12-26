using System.Runtime.InteropServices;
using NAudio.Wave;
using WhisperWindows;

internal static class PreviewChecks
{
    private static byte[] Packet(int samples,short level)
    {
        var pcm=new byte[samples*2];
        MemoryMarshal.Cast<byte,short>(pcm.AsSpan()).Fill(level);
        return pcm;
    }

    internal static async Task Run(Action<bool,string> check)
    {
        long now=100;
        var ring=new CaptionAudio(Meeting.StorageFormat,()=>now);
        var voice=Packet(1600,16384);
        now+=500;
        ring.Push(voice,voice.Length);
        now+=800;
        ring.Push(voice,voice.Length);
        now+=1700;
        var mix=new float[6*16000];
        int n=ring.Mix(mix);
        check(n==20800 && mix[6399]==0 && mix[6400]==.5f && mix[7999]==.5f && mix[8000]==0 &&
            mix[19199]==0 && mix[19200]==.5f && mix[20799]==.5f && mix[20800]==0,
            "caption loopback stays at its onset across leading, middle and trailing silence");
        now+=3000;
        check(ring.Mix(mix)==0,"an entirely silent packet window drains without ghost audio");
        now+=100;
        ring.Push(voice,voice.Length);
        check(ring.Mix(mix)==1600 && mix[0]==.5f && mix[1599]==.5f,"audio after a silent caption window starts on the new timeline");

        var rolling=new CaptionAudio(Meeting.StorageFormat);
        var whole=Packet(6*16000,8192);
        rolling.Push(whole,whole.Length);
        rolling.Push(voice,voice.Length);
        Array.Clear(mix);
        check(rolling.Mix(mix,false)==96000 && mix[0]==.25f && mix[^1601]==.25f && mix[^1600]==.5f && mix[^1]==.5f,
            "wrapped PCM preview preserves exact order and levels");
        var input=new DraftAudio(rolling);
        check(input.Next()!=null && input.Next()==null,"no repeated decode when a microphone stalls");
        rolling.Push(new byte[32000],32000);
        check(input.Next()==null,"fresh silence cannot trigger re-decoding prior speech");
        rolling.Push(voice,voice.Length);
        check(input.Next() is {Length:96000} audio && audio[^1]==.5f,"new speech resumes rolling preview");

        var boundary=new float[48000];
        Array.Fill(boundary,.25f,0,40000);
        Array.Fill(boundary,.5f,44500,3500);
        var phrases=new CaptionPhrases();
        var first=phrases.Take(boundary);
        var last=phrases.Take([]);
        check(first.Length is >40000 and <44500 && first.Concat(last).SequenceEqual(boundary) &&
            phrases.Take([]).Length==0,"defer a partial caption word at a real pause and drain it exactly once");
        Array.Fill(boundary,.25f);
        check(phrases.Take(boundary)==boundary,"continuous caption audio is not deferred indefinitely");
        var guarded=PreviewSignal.PadParakeet(boundary);
        check(guarded.Length==boundary.Length+8000 &&
            guarded.AsSpan(4000,boundary.Length).SequenceEqual(boundary) &&
            ReferenceEquals(PreviewSignal.PadParakeet(guarded),guarded),
            "guard hot Parakeet edges once without losing any speech samples");

        var pace=new DraftPace(TimeSpan.FromSeconds(2));
        check(pace.Delay==TimeSpan.FromSeconds(1.5) && pace.Continue(TimeSpan.FromSeconds(23)) &&
            pace.Delay>=TimeSpan.FromMilliseconds(400) && pace.Continue(TimeSpan.FromMilliseconds(350)) &&
            pace.Delay==TimeSpan.FromMilliseconds(1650),"recover from a single cold draft without a burst of queued requests");
        check(pace.Continue(TimeSpan.FromSeconds(4)) && !pace.Continue(TimeSpan.FromSeconds(4)),"sustained slow draft pauses after two overruns");

        var random=new Random(42);
        var noise=new float[96000];
        check(!PreviewSignal.Audible(noise),"silence does not activate speech preview");
        float fan=0;
        for(int i=0;i<noise.Length;i++)
        {
            fan=.94f*fan+(random.NextSingle()-.5f)*.00018f;
            noise[i]=Math.Clamp(fan+.00048f*MathF.Sin(i*MathF.Tau*60/16000),-.0018f,.0018f);
        }
        check(!PreviewSignal.Audible(noise),"quiet steady fan noise and mains hum stay below the speech gate");
        Array.Clear(noise);
        noise[9000]=.0018f;
        check(!PreviewSignal.Audible(noise),"one soft click is not a command");

        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var fake=new FakeRecognizer();
        int polls=0,updates=0;
        try
        {
            await MainWindow.RunDraft(fake,rolling,"auto",null,_=>{ updates++; return Task.CompletedTask; },
                TimeSpan.FromMilliseconds(10),cancel.Token,()=>{
                    if(++polls==5) rolling.Push(voice,voice.Length);
                    if(polls==6) cancel.Cancel();
                    return polls>=3;
                });
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested) { }
        check(polls==6 && fake.Decodes==2 && updates==1,
            "hidden page skips inference and unchanged text avoids redundant screen reader announcements");
    }

    private sealed class FakeRecognizer : ISpeechRecognizer
    {
        internal int Decodes;
        public Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Decodes++;
            return Task.FromResult<List<SpeechSegment>>([new(0,1,"A draft",[])]);
        }
        public void Dispose() { }
    }

    internal static async Task Live(Action<bool,string> check)
    {
        using var wav=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var original=new float[16*16000];
        if(wav.Read(original,0,original.Length)!=original.Length) throw new Exception("Incomplete fixture");
        var gain=.0018f/original.Max(s=>MathF.Abs(s));
        var quiet=original.Select(s=>MathF.Round(s*gain*32768f)/32768f).ToArray();
        check(PreviewSignal.Audible(quiet) && Meeting.TrimSilence(quiet,quiet.Length).Samples.Length==0,
            "soft speech at 0.0018 peak can reach recognition despite the previous silence threshold");
        SpeechChunks.Normalize(quiet);
        var (samples,_)=Meeting.TrimSilence(quiet,quiet.Length);
        var expected=WaveThree.Words(WaveThree.First+" "+WaveThree.Second);
        var model=ModelFile.Speech.Single(f=>f.Name=="ggml-base.bin");
        var path=Path.GetFullPath(Path.Combine(".local-build/pc-guide-models",model.Name));
        if(!await model.Valid(path,default)) throw new Exception("Missing verified multilingual Base model");
        using(var whisper=SpeechDevice.Load(path,SpeechDevice.Discover(true),"cpu",default).Model)
        using(var processor=SpeechLanguage.Builder(whisper,"en").WithNoContext().WithThreads(4).Build())
        {
            var text=new List<string>();
            await foreach(var segment in processor.ProcessAsync(samples,default)) text.Add(segment.Text);
            var words=WaveThree.Words(string.Join(" ",text));
            int errors=WaveThree.Errors(expected,words);
            Console.WriteLine($"Quiet Whisper Base CPU: {errors}/{expected.Length} word edits");
            check(words.Contains("pencil") && words.Contains("eyes") && errors<=8,"soft command reaches both ends of native Whisper dictation");
        }

        string root=Path.GetFullPath(".local-build/w3/Parakeet-v3-q4");
        if(!await MeetingBundle.Parakeet.Valid(root,default)) throw new Exception("Missing verified Parakeet");
        using var cpu=new ParakeetSpeech(root);
        int baseline=int.MaxValue;
        foreach(bool split in new[]{false,true})
        {
            var phrases=new CaptionPhrases();
            var pieces=new List<string>();
            for(int i=0;i<original.Length+48000;i+=48000)
            {
                float[] packet=i<original.Length ? original[i..Math.Min(i+48000,original.Length)] : [];
                var audio=split?phrases.Take(packet):packet;
                if(!PreviewSignal.Audible(audio)) continue;
                if(split)
                {
                    SpeechChunks.Normalize(audio);
                    audio=PreviewSignal.PadParakeet(audio);
                }
                pieces.AddRange((await cpu.Decode(audio,default)).Select(s=>s.Text));
            }
            var words=WaveThree.Words(string.Join(" ",pieces));
            int errors=WaveThree.Errors(expected,words);
            Console.WriteLine($"Parakeet CPU {(split?"pause-aware":"fixed")} captions: {errors}/{expected.Length} word edits, {string.Join(" / ",pieces)}");
            if(!split) baseline=errors;
            else check(words.Contains("pencil") && words.Contains("lamp") && words.Contains("eyes") &&
                errors<=baseline && errors<=3,"caption recognizer retains speech on both sides of chunk boundaries");
        }
    }
}
