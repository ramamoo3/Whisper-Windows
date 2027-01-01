using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using WhisperWindows;

// Explicit local fixture only. Keep transcripts, voice activity and labels inside .local-build.
internal static class LongCallChecks
{
    private sealed class Meter : IProgress<string>
    {
        private long next;
        public void Report(string value)
        {
            if(Environment.TickCount64<next) return;
            next=Environment.TickCount64+15000;
            Console.WriteLine(value);
        }
    }

    // Cut a 16 kHz mono WAV at the supplied times and dictate each clip alone,
    // the way a shortcut press does. Writes the joined text beside the cuts.
    internal static async Task Clips(string input,string cuts,string engine)
    {
        var root=Environment.GetEnvironmentVariable("WHISPER_TEST_MODELS")??throw new IOException("Set WHISPER_TEST_MODELS.");
        float[] audio;
        using(var reader=new NAudio.Wave.WaveFileReader(input))
        {
            if(reader.WaveFormat.SampleRate!=16000 || reader.WaveFormat.Channels!=1) throw new IOException("Expected 16 kHz mono.");
            audio=new float[reader.SampleCount];
            NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader).Read(audio,0,audio.Length);
        }
        var times=JsonSerializer.Deserialize<double[]>(await File.ReadAllTextAsync(cuts))!;
        string vad=Path.Combine(root,MeetingBundle.Vad.Name);
        IDisposable model=engine switch
        {
            "nano"=>new CohereSpeech(Path.Combine(root,MeetingBundle.Cohere.Name),"en"),
            "tiny"=>new TinySpeech(Path.Combine(root,MeetingBundle.Tiny.Name),"en",vad),
            "thewhisper" or "turbo"=>SpeechDevice.Load(Path.Combine(root,(engine=="turbo"?ModelFile.Speech[0]:ModelFile.TheWhisper).Name),
                SpeechDevice.Discover(),"auto",default).Model,
            _=>throw new ArgumentException("Expected nano/tiny/thewhisper/turbo.")
        };
        var text=new List<string>();
        var cost=new List<double>();
        int empty=0;
        using(model)
            for(int i=0;i+1<times.Length;i++)
            {
                var clip=audio[(int)(times[i]*16000)..Math.Min(audio.Length,(int)(times[i+1]*16000))];
                var clock=Stopwatch.StartNew();
                string result;
                if(model is ISpeechRecognizer speech)
                {
                    using var wave=new MemoryStream(Qwen3AsrRecognizer.Wave(clip));
                    result=await speech.Dictate(wave,vad,default);
                }
                else
                {
                    SpeechChunks.Normalize(clip);
                    var (samples,_)=Meeting.TrimSilence(clip,clip.Length);
                    using var processor=SpeechLanguage.Builder((Whisper.net.WhisperFactory)model,"en")
                        .WithThreads(Math.Clamp(Environment.ProcessorCount/2,2,8)).WithNoContext().Build();
                    var segments=new List<string>();
                    if(samples.Length>=1600) await foreach(var segment in processor.ProcessAsync(samples,default)) segments.Add(segment.Text);
                    result=TextRules.CollapseRepeatedSegments(segments);
                }
                cost.Add(clock.Elapsed.TotalSeconds);
                if(!TranscriptClipboard.HasWords(result)) empty++;
                text.Add(result);
            }
        await File.WriteAllLinesAsync(Path.ChangeExtension(cuts,engine+".txt"),text.Select(t=>t.ReplaceLineEndings(" ")));
        var order=cost.Skip(1).Order().ToArray();
        Console.WriteLine($"{engine} · {text.Count} clips · first {cost[0]:F2}s · median {order[order.Length/2]:F2}s · slowest 5% over {order[order.Length*95/100]:F2}s · no words {empty}");
    }

    internal static async Task Run(string input,string mode,string engine)
    {
        if(mode is not ("fast" or "detailed" or "off") || engine is not ("parakeet" or "nano" or "tiny" or "turbo" or "thewhisper" or "cohere" or "qwen" or "labels"))
            throw new ArgumentException("Expected fast/detailed/off and parakeet/nano/tiny/turbo/thewhisper/cohere/qwen/labels.");
        var dir=Path.GetFullPath(".local-build/long-call");
        Directory.CreateDirectory(dir);
        string stem=Path.Combine(dir,$"{mode}-{engine}-{Guid.NewGuid():N}");
        var note=stem+".md";
        // Point this at an installed app's models folder to test without copying
        // speech weights. Speaker models still come from the local test folder.
        var installed=Environment.GetEnvironmentVariable("WHISPER_TEST_MODELS");
        var models=Path.GetFullPath("local-data/Models");
        var speech=installed??Path.GetFullPath(".local-build/w3");
        static string Digest(string source)
        {
            using var stream=File.OpenRead(source);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        var original=Digest(input);
        using var meeting=new Meeting(input);
        var clock=Stopwatch.StartNew();
        var meter=new Meter();
        var vf=mode=="detailed"?ModelFile.Voices:ModelFile.FastVoices;
        string voice=Path.Combine(models,vf.Name);
        if(mode!="off" && (!await vf.Valid(voice,default) ||
            !await ModelFile.Segmentation.Valid(Path.Combine(models,ModelFile.Segmentation.Name),default)))
            throw new IOException("Verified local speaker models required.");
        Console.WriteLine($"Input SHA256 {original} duration {meeting.Elapsed} output {Path.GetFileName(stem)}");
        var labels=meeting.AnalyzeSpeakers(mode=="off"?null:voice,meter,default,default,mode=="detailed");
        if(labels.Unavailable) throw new Exception("Speaker analysis failed");
        var turns=labels.Turns[0]??[];
        await File.WriteAllTextAsync(stem+".json",JsonSerializer.Serialize(turns));
        int speakers=turns.Select(t=>t.Label).Distinct().Count(label=>label.StartsWith("Speaker ",StringComparison.Ordinal));
        Console.WriteLine($"Speaker analysis {clock.Elapsed.TotalSeconds:F1}s, {turns.Count} turns, {speakers} numbered speakers");
        if(engine=="labels")
        {
            if(Digest(input)!=original) throw new Exception("Speaker analysis changed source audio");
            Console.WriteLine("PASS speaker analysis complete and source audio unchanged");
            return;
        }
        var vad=Path.Combine(speech,MeetingBundle.Vad.Name);
        if(!await MeetingBundle.Vad.Valid(vad,default)) throw new IOException("Missing verified Silero VAD");
        var bundle=engine switch {
            "nano"=>MeetingBundle.Cohere,"tiny"=>MeetingBundle.Tiny,"cohere"=>MeetingBundle.CohereLarge,
            "qwen"=>MeetingBundle.Qwen,_=>MeetingBundle.Parakeet };
        var path=Path.Combine(speech,bundle.Name);
        bool whisper=engine is "turbo" or "thewhisper";
        var file=engine=="thewhisper" ? ModelFile.TheWhisper : ModelFile.Speech[0];
        var turbo=Path.Combine(installed??models,file.Name);
        if(!whisper) await bundle.Verify(path,default);
        else if(!await file.Valid(turbo,default)) throw new IOException("Verified Whisper model required");
        await File.WriteAllTextAsync(note,"# Meeting"+Environment.NewLine+Notes.Divider);
        var speechClock=Stopwatch.StartNew();
        LocalSummary.ServerOptions gpu=new(null);
        if(engine is "cohere" or "qwen")
        {
            bool failed=engine=="cohere" ?
                await meeting.RunCohere(path,"en",gpu,vad,labels,note,meter,default,null,0) :
                await meeting.RunQwen(path,"en",gpu,vad,labels,note,meter,default,null,0);
            if(failed) throw new Exception("Speaker labels unexpectedly unavailable");
        }
        else using(var factory=whisper?SpeechDevice.Load(turbo,SpeechDevice.Discover(),"auto",default).Model:null)
        {
            if(await meeting.RunRecognition(()=>engine switch {
                "nano"=>new CohereSpeech(path,"en"),
                "tiny"=>new TinySpeech(path,"en",vad),
                "turbo" or "thewhisper"=>new WhisperSpeech(factory!,"en",mode!="off"),
                _=>new ParakeetSpeech(path)
            },vad,labels,note,meter,default,null,0)) throw new Exception("Speaker labels unexpectedly unavailable");
        }
        Console.WriteLine($"Recognition {speechClock.Elapsed.TotalSeconds:F1}s");
        await Notes.CompactRecording(note,default);
        var compact=await File.ReadAllTextAsync(note);
        var rows=Notes.Review(compact);
        var transcript=compact[compact.IndexOf(Notes.Divider,StringComparison.Ordinal)..];
        var timer=Stopwatch.StartNew();
        await Notes.Summarize(note,"",default,Notes.Template.Meeting,true);
        var saved=await File.ReadAllTextAsync(note);
        Console.WriteLine($"Excerpts {timer.ElapsedMilliseconds}ms, {rows.Count} rows, {clock.Elapsed.TotalSeconds:F1}s total, peak working set {Process.GetCurrentProcess().PeakWorkingSet64/1048576} MiB");
        if(rows.Count==0 || !saved.EndsWith(transcript,StringComparison.Ordinal) || Digest(input)!=original ||
           !saved.Contains("## Source excerpts") || SummarySpeech.Extract(saved).Length==0)
            throw new Exception("Source, transcript or summary preservation failed");
        Console.WriteLine("PASS input preserved, readable saved summary and intact transcript");
    }
}
