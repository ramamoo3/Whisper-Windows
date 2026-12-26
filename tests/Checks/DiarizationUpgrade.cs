using NAudio.Wave;
using WhisperWindows;

internal static class DiarizationUpgrade
{
    internal static void Checks(Action<bool,string> check)
    {
        const string a="Speaker 1",b="Speaker 2";
        var timeline=new SpeakerAnalysis.Timeline([new(0,70,a),new(3,6,b),new(28,32,b),new(55,60,a)]);
        check(timeline.Match(44,45)==a && timeline.Match(30,31)=="overlap" && timeline.Match(57,58)==a,
            "long speaker turns survive nested interruptions and duplicate same-voice evidence");
        check(SpeakerAnalysis.InPause([new(0,1,"unknown"),new(1.5,2,a)],1.3,0,2)=="unknown",
            "an unresolved voice competes on either side of a pause");

        List<SpeakerAnalysis.Turn> voices=[new(4,5,a),new(5,5.4,b),new(5.5,7,a)];
        var reply=Meeting.Attribute(new(0,2,"Yes.",[new(1.05,1.34,"Yes.")]),voices,4).Single();
        check(reply.Label==" · "+b && reply.Text=="Yes." && reply.Start==5.05,
            "a timed one-word reply uses its own clock inside a longer segment");
        var handoff=Meeting.Attribute(new(0,2,"Send it now.",[
            new(.05,.6,"Send"),new(.7,1.2," it"),new(1.21,1.39," now.")]),voices,4).ToArray();
        check(handoff.Select(x=>x.Label).SequenceEqual([" · "+a," · unknown"," · "+b]) &&
            string.Join(" ",handoff.Select(x=>x.Text))=="Send it now.",
            "ambiguous handoff cannot be silently assigned by word midpoint");
        check(SpeakerAnalysis.MatchWord(voices,4.6,5.02)==a &&
            SpeakerAnalysis.MatchWord(voices,4.6,5.3)=="unknown" &&
            SpeakerAnalysis.MatchWord([new(0,.5,a),new(.05,.45,b)],0,.5)=="overlap",
            "allow a clipped word edge but keep substantial changes and concurrent speech");
        var damaged=new SpeechSegment(0,2,"keep original",[new(0,.5,"keep"),new(double.NaN,2," original")]);
        check(Meeting.Attribute(damaged,voices,4).Single()==(4," · unknown","keep original") &&
            Meeting.Attribute(damaged,null,4).Single()==(4,"","keep original"),
            "malformed timings and disabled labels preserve the original transcript");
        var chunk=new SpeechChunk(0,new float[SpeechChunk.Rate*6],false,SpeechChunk.Rate*6);
        check(Meeting.SpeakerSlices([chunk],[new(0,6,a),new(1,2,b),new(3,4,"Speaker 3")]).Single()==chunk,
            "a nested interruption does not create a false pause for coarse recognition");

        // Synthetic unit vectors isolate the short-turn rule from the acoustic models.
        static List<SpeakerAnalysis.Sample> Samples(int second,float[] reply)=>
            [new(0,[1,0,0],3,[(0,3)]),new(0,[0,1,0],.9,[(4,4.9)]),
             new(second,[1,0,0],3,[(second,second+3)]),new(second,reply,.9,[(second+4,second+4.9)])];
        var evidence=Samples(16,[0,.8f,.6f]);
        check(SpeakerAnalysis.Cluster(evidence,0,default).Select(t=>t.Label).SequenceEqual([a,b,a,b]),
            "two independent short replies alongside an established voice can identify a second participant");
        check(SpeakerAnalysis.Cluster(evidence,1,default).All(t=>t.Label!=b) &&
            SpeakerAnalysis.Cluster(Samples(8,[0,.8f,.6f]),0,default).All(t=>t.Label!=b) &&
            SpeakerAnalysis.Cluster(Samples(16,[0,1,0]),0,default).All(t=>t.Label!=b) &&
            SpeakerAnalysis.Cluster(Samples(16,[0,0,1]),0,default).All(t=>t.Label!=b),
            "respect the participant limit and reject repeated audio, identical tones and inconsistent replies");
        RecurringVoices(check);
        MissingOpening(check).GetAwaiter().GetResult();
    }

    static async Task MissingOpening(Action<bool,string> check)
    {
        const int rate=SpeechChunk.Rate;
        var chunk=SpeechChunks.Split(new RepeatClip([.1f],18),(_,n,_)=>[(0,n)],default).Single();
        var pause=SpeechChunks.Split(new RepeatClip([.1f],18),
            (_,n,_)=>[(0,rate/4),(12*rate,n)],default).Single();
        check(chunk.VoicedOpening && !pause.VoicedOpening,
            "a brief sound before a long pause does not count as sustained opening speech");

        List<int> calls=[];
        var suffix=new SpeechSegment(12,15,"Then continue.",[new(12,12.3,"Then"),new(14,15," continue.")]);
        Task<List<SpeechSegment>> Decode(float[] audio,CancellationToken _)
        {
            calls.Add(audio.Length);
            return Task.FromResult<List<SpeechSegment>>([calls.Count switch {
                1=>suffix,
                2=>new(0,5.9,"First point.",[new(0,.5,"First"),new(5.5,5.9," point.")]),
                3=>new(.1,5.9,"Point made then",[new(.1,.4,"Point"),new(1,1.2," made"),new(5.5,5.9," then")]),
                _=>throw new Exception("Unbounded opening retry")
            }]);
        }
        var recovered=await ParakeetSpeech.WithOpening(chunk,Decode,default);
        check(calls.SequenceEqual([18*rate,6*rate,6*rate]) && recovered.Count==3 &&
            recovered[0].Text=="First" && recovered[1].Text=="Point made" && recovered[2]==suffix &&
            Math.Abs(recovered[1].Start-6.1)<.001 && recovered[1].Words[1].Start==7,
            "a late first word retries only the missed audio, retaining timestamps and removing boundary duplicates");
        calls.Clear();
        check((await ParakeetSpeech.WithOpening(pause,Decode,default)).Single()==suffix && calls.Count==1,
            "a naturally delayed start does not trigger an opening retry");
        calls.Clear();
        suffix=new(1,2,"Hello.",[new(1,2,"Hello.")]);
        check((await ParakeetSpeech.WithOpening(chunk,Decode,default)).Single()==suffix && calls.Count==1,
            "ordinary speech incurs no extra decode");
    }

    static void RecurringVoices(Action<bool,string> check)
    {
        // The third voice resembles the first. They never occur together,
        // so a shared window cannot prevent an incorrect merge.
        var samples=new List<SpeakerAnalysis.Sample>();
        for(int i=0;i<50;i++)
        {
            float variation=i%2==0 ? .15f : -.15f;
            void Add(int participant,float x,float y,float z)
            {
                int start=i*30+participant*10;
                float norm=MathF.Sqrt(x*x+y*y+z*z+variation*variation);
                samples.Add(new(start,[x/norm,y/norm,z/norm,variation/norm],4,[(start,start+4)]));
            }
            // An atypical first example is closer to the third speaker
            // than the rest of the first speaker's voice samples.
            Add(0,1,0,i==0 ? .32f : 0);
            Add(1,0,1,0);
            Add(2,.52f,0,.854f);
        }
        samples.Add(new(1500,[0,0,0,1],6,[(1500,1506)]));
        var turns=SpeakerAnalysis.Cluster(samples,0,default);
        check(turns.Select(t=>t.Label).SequenceEqual(
            Enumerable.Range(0,150).Select(i=>"Speaker "+(i%3+1)).Append("unknown")),
            "similar recurring speakers stay distinct and an isolated sound does not become a fourth person");
        check(SpeakerAnalysis.Cluster(samples,2,default).Where(t=>t.Label!="unknown")
            .Select(t=>t.Label).Distinct().Count()==2,"participant cap still applies on long calls");

        // A mostly silent recording must not discard a genuine brief participant.
        List<SpeakerAnalysis.Sample> sparse=[
            new(0,[1,0,0],6,[(0,6)]),new(10,[0,1,0],6,[(10,16)]),new(20,[0,0,1],6,[(20,26)])];
        for(int t=30;t<600;t+=10) sparse.Add(new(t,null,.3,[(t,t+.3)]));
        check(SpeakerAnalysis.Cluster(sparse,0,default)[2].Label=="Speaker 3",
            "intervals with no usable voice sample do not trigger stricter speaker filtering");
    }

    internal static void QuietFixture(SpeakerAnalysis detector,bool detailed,Action<bool,string> check)
    {
        using var wav=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var samples=new float[16*16000];
        if(wav.Read(samples,0,samples.Length)!=samples.Length) throw new IOException("Expected the 16-second clip.");
        float gain=.0018f/samples.Max(x=>Math.Abs(x));
        var quiet=samples.Select(x=>x*gain).ToArray();
        var turns=detector.Analyze(new RepeatClip(quiet,0),0,_=>{},default,detailed);
        var labels=new[]{2,5,10,13}.Select(t=>SpeakerAnalysis.Match(turns,t,t+.3)).ToArray();
        check(labels.SequenceEqual(["Speaker 1","Speaker 1","Speaker 2","Speaker 2"]),
            "quiet two-speaker recording retains all four anchor labels · "+(detailed?"Detailed":"Fast"));
        check(detector.Analyze(new RepeatClip([.000001f],16),0,_=>{},default,detailed).Count==0,
            "near-silence produces no speakers");
        // Opt in to combining both native paths. The standalone speaker test
        // stays runnable without installing any meeting recognizer.
        if(Environment.GetEnvironmentVariable("WHISPER_VERIFY_HANDOFF")=="1")
            VerifyHandoff(detector,detailed,samples,quiet,turns,check).GetAwaiter().GetResult();
    }

    static async Task VerifyHandoff(SpeakerAnalysis detector,bool detailed,float[] normal,float[] quiet,
        List<SpeakerAnalysis.Turn> turns,Action<bool,string> check)
    {
        var root=Path.GetFullPath(".local-build/w3");
        var manifest=MeetingBundle.Parakeet;
        var vadPath=Path.Combine(root,MeetingBundle.Vad.Name);
        var asrPath=Path.Combine(root,manifest.Name);
        check(await manifest.Valid(asrPath,default) && await MeetingBundle.Vad.Valid(vadPath,default),
            "verified local recognizer and VAD for quiet speaker test");
        using var asr=new ParakeetSpeech(asrPath);
        using var vad=new SpeechChunks(vadPath);
        var expected=WaveThree.Words(WaveThree.First+" "+WaveThree.Second);
        var original=detector.Analyze(new RepeatClip(normal,0),0,_=>{},default,detailed);
        foreach(var (name,audio,evidence) in new[]{("normal",normal,original),("quiet",quiet,turns)})
        {
            var chunk=vad.Read(new RepeatClip(audio,0),default).Single();
            var segments=await asr.Decode(chunk.Audio,default);
            var rows=segments.SelectMany(s=>Meeting.Attribute(s,evidence,chunk.Offset)).ToList();
            var actual=WaveThree.Words(string.Join(" ",segments.Select(r=>r.Text)));
            int errors=WaveThree.Errors(expected,actual);
            // The quiet clip can lose an article in recognition. Measure ASR
            // edits separately from word movements introduced by attribution.
            Console.WriteLine($"{name} handoff: {errors}/{expected.Length} recognition errors; "+
                string.Join(" / ",rows.Select(r=>r.Label+" "+r.Text)));
            check(errors<=(name=="normal" ? 0 : 1) && rows.Count==2 &&
                actual.SequenceEqual(WaveThree.Words(string.Join(" ",rows.Select(r=>r.Text)))) &&
                rows[0].Label==" · Speaker 1" && rows[1].Label==" · Speaker 2" &&
                WaveThree.Errors(WaveThree.Words(WaveThree.First),WaveThree.Words(rows[0].Text))+
                WaveThree.Errors(WaveThree.Words(WaveThree.Second),WaveThree.Words(rows[1].Text))==errors,
                "automatic speaker assignment preserves all recognized words on the "+name+" fixture");
        }
    }
}
