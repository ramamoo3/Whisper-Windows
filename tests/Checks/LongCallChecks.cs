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

    internal static async Task Run(string input,string mode,string engine)
    {
        if(mode is not ("fast" or "detailed" or "off") || engine is not ("parakeet" or "nano" or "turbo" or "labels"))
            throw new ArgumentException("Expected fast/detailed/off and parakeet/nano/turbo/labels.");
        var dir=Path.GetFullPath(".local-build/long-call");
        Directory.CreateDirectory(dir);
        string stem=Path.Combine(dir,$"{mode}-{engine}-{Guid.NewGuid():N}");
        var note=stem+".md";
        var models=Path.GetFullPath("local-data/Models");
        var speech=Path.GetFullPath(".local-build/w3");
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
        var labels=meeting.AnalyzeSpeakers(mode=="off"?null:voice,meter,default,0,default,mode=="detailed");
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
        var bundle=engine=="nano"?MeetingBundle.Cohere:MeetingBundle.Parakeet;
        var path=Path.Combine(speech,bundle.Name);
        var turbo=Path.Combine(models,ModelFile.Speech[0].Name);
        if(engine!="turbo") await bundle.Verify(path,default);
        else if(!await ModelFile.Speech[0].Valid(turbo,default)) throw new IOException("Verified Turbo required");
        await File.WriteAllTextAsync(note,"# Meeting"+Environment.NewLine+Notes.Divider);
        var speechClock=Stopwatch.StartNew();
        using(var factory=engine=="turbo"?SpeechDevice.Load(turbo,SpeechDevice.Discover(),"auto",default).Model:null)
        {
            if(await meeting.RunRecognition(()=>engine switch {
                "nano"=>new CohereSpeech(path,"en"),
                "turbo"=>new WhisperSpeech(factory!,"en",mode!="off"),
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
