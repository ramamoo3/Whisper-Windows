using System.Diagnostics;
using System.Text.RegularExpressions;
using NAudio.Wave;
using WhisperWindows;

internal static class WaveThree
{
    private sealed class Reporter(Action<string> report):IProgress<string>
    {
        public void Report(string value)=>report(value);
    }

    const string Root=".local-build/w3/";
    internal const string First="A pencil with black lead writes best. The lamp shone with a steady green flame.";
    internal const string Second="Clothes and lodging are free to new men. The glow deepened in the eyes of the sweet girl.";
    internal static string[] Words(string s)=>Regex.Matches(s.ToLowerInvariant(),"[a-z]+").Select(m=>m.Value).ToArray();
    internal static int Errors(string[] expected,string[] actual)
    {
        int[] d=Enumerable.Range(0,actual.Length+1).ToArray();
        foreach(var word in expected)
        {
            int diagonal=d[0]++;
            for(int i=1;i<d.Length;i++)
            {
                int old=d[i];
                d[i]=Math.Min(diagonal+(word==actual[i-1]?0:1),1+Math.Min(old,d[i-1]));
                diagonal=old;
            }
        }
        return d[^1];
    }

    internal static async Task Checks(string sandbox,Action<bool,string> check)
    {
        var bundle=new MeetingBundle("fixture",
            new ModelFile("a","one",3,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("one"u8))),
            new ModelFile("b","two",3,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("two"u8))));
        string original=Path.Combine(sandbox,"original"),target=Path.Combine(sandbox,"destination");
        string seed=Directory.CreateDirectory(Path.Combine(sandbox,"seed")).FullName;
        string published=Path.Combine(target,bundle.Name);
        File.WriteAllText(Path.Combine(seed,"one"),"one");
        File.WriteAllText(Path.Combine(seed,"two"),"bad");
        try { await bundle.Install(original,null,default,seed); throw new Exception("Accepted damaged model"); }
        catch(IOException) { check(!Directory.EnumerateFileSystemEntries(original).Any(),"failed bundle leaves no published or staged files"); }
        File.WriteAllText(Path.Combine(seed,"two"),"two");
        try { await bundle.Install(original,null,new CancellationToken(true),seed); throw new Exception("Ignored cancellation"); }
        catch(OperationCanceledException) { check(!Directory.EnumerateFileSystemEntries(original).Any(),"cancelled install removes staging directory"); }
        foreach(bool cancel in new[]{false,true})
        {
            using var pending=new CancellationTokenSource();
            using var http=new HttpClient(new RangeStubHandler((request,_)=>new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content=new StringContent(request.RequestUri!.AbsolutePath.EndsWith("/one") ? "one" : "tw")
            }));
            bool wrotePartial=false;
            var report=new Reporter(value=>{
                if(!value.StartsWith("Downloading b ")) return;
                wrotePartial=File.Exists(Path.Combine(Directory.GetDirectories(original).Single(),"two.part"));
                if(cancel) { pending.Cancel(); pending.Token.ThrowIfCancellationRequested(); }
            });
            try { await bundle.Install(original,report,pending.Token,client:http); throw new Exception("Unexpected download success"); }
            catch(Exception ex) when(cancel ? ex is OperationCanceledException : ex is IOException)
            {
                check(wrotePartial && !Directory.EnumerateFileSystemEntries(original).Any(),
                    (cancel?"cancelled":"truncated")+" second bundle member removes partial and completed staged files");
            }
        }
        var path=await bundle.Install(original,null,default,seed);
        check(await bundle.Valid(path,default),"atomic multi-file publication");
        var replacement=bundle with {Name="fixture-v2"};
        File.WriteAllText(Path.Combine(seed,"two"),"bad");
        try { await replacement.Install(original,null,default,seed); throw new Exception("Accepted corrupt replacement"); }
        catch(IOException) { check(await bundle.Valid(path,default) && Directory.GetDirectories(original).Length==1,
            "failed replacement preserves previous version"); }
        try { await MainWindow.Relocate(original,target,[],()=>false,default,bundle:bundle); throw new Exception("Commit should fail"); }
        catch(IOException) { check(await bundle.Valid(path,default) && !Directory.Exists(published),"bundle relocation rollback"); }
        await MainWindow.Relocate(original,target,[],()=>true,default,bundle:bundle);
        check(await bundle.Valid(published,default) && !Directory.Exists(path),"verified bundle relocation and pruning");
        File.WriteAllText(Path.Combine(published,"two"),"bad");
        await bundle.Prune(published);
        check(!await bundle.Valid(published,default) && File.Exists(Path.Combine(published,"one")),"changed bundle protected");
        File.WriteAllText(Path.Combine(published,"two"),"two");
        File.WriteAllText(Path.Combine(published,"personal"),"keep");
        await bundle.Prune(published);
        check(Directory.GetFiles(published).Single().EndsWith("personal"),"prune preserves unrelated files");
        check(MeetingBundle.Parakeet.Files.Length==4 && MeetingBundle.Parakeet.Files[0].Url!.EndsWith("/q4/encoder.onnx") &&
            MeetingBundle.Parakeet.Files.Append(MeetingBundle.Vad).All(f=>f.Size>0 && Regex.IsMatch(f.Hash,"^[a-f0-9]{64}$") &&
                Regex.IsMatch(f.Url!,@"/[0-9a-f]{40}/")),"Q4 encoder and immutable model revisions");
        check(ModelFile.Speech.All(m=>SpeechChoice.Find(m.Name).Whisper==m) &&
            SpeechChoice.Find(null).Whisper==ModelFile.TheWhisper,"primary model upgrade preserves every earlier Whisper choice");
        var shared=SpeechChoice.Find(MeetingBundle.Parakeet.Name);
        check(shared.Whisper==null && SpeechChoice.All.Count(c=>c.Name==shared.Name)==1 &&
            SpeechChoice.All.Concat(SpeechChoice.Retired).All(c=>c.Name!=MeetingBundle.Qwen.Name && c.Name!=MeetingBundle.CohereLarge.Name),
            "shared Parakeet is selectable and server models remain a meeting override");
        SpeechModelChecks.Run(sandbox,check);
        var settings=new MainWindow.UserSettings { Parakeet=true };
        var restored=new MainWindow.UserSettings();
        check(!restored.Parakeet,"Whisper remains selected for existing users");
        MainWindow.Portable.Read(MainWindow.Portable.From(settings).Export()).Apply(restored);
        check(restored.Parakeet,"portable meeting recognizer preference");

        float[] quiet=[.001f,-.001f],noise=[.000001f],loud=[1,-1];
        SpeechChunks.Normalize(quiet);
        SpeechChunks.Normalize(noise);
        SpeechChunks.Normalize(loud);
        check(quiet[0]>.002f && quiet[0]<=.128f && noise[0]==.000001f && loud[0]==1,"bounded quiet gain, noise floor and clipping protection");
        const int rate=16000;
        var natural=SpeechChunks.Split(new RepeatClip([.1f],40),(_,n,_)=>n>20*rate ?
            [(0,16*rate),(18*rate,n)] : [(0,n)],default).ToList();
        check(natural[0].Next==17*rate && natural[1].Start==17*rate && !natural[1].Overlap,"split at midpoint of silence with absolute offsets");
        long end=0;
        int cuts=0;
        foreach(var chunk in SpeechChunks.Split(new RepeatClip([.1f],3600),(_,n,_)=>[(0,n)],default))
        {
            if(chunk.Start!=end || chunk.Audio.Length>20*rate || chunk.Overlap!=(cuts>0))
                throw new Exception("Continuous audio drift");
            end=chunk.Next;
            cuts++;
        }
        check(end==3600L*rate && cuts>180,"one hour of continuous speech has zero sample drift");
        var scripted=new[]{"We agreed to ship the","ship the report next Friday.","Next Friday we review it"};
        var stitched=scripted[0];
        foreach(var line in scripted.Skip(1))
            stitched+=" "+string.Join(" ",line.Split(' ').Skip(Meeting.SharedWords(stitched,line)));
        check(stitched=="We agreed to ship the report next Friday. we review it","no missing or duplicated boundary words");
        var segment=new SpeechSegment(0,2,"First second",[new(0,.8,"First"),new(1,2," second")]);
        check(Meeting.OverlapText([segment],0,1)=="First" && Meeting.OverlapText([segment],1,2)=="second",
            "overlap matching excludes words outside the replay");
        var attributed=Meeting.Attribute(segment,[new(19,20,"Speaker 1"),new(20,21,"Speaker 2")],19).ToList();
        check(attributed.Count==2 && attributed[1].Start==20 && attributed[1].Label.EndsWith("Speaker 2"),"word offsets route to the correct speaker after a cut");
    }

    internal static void LiveVad(Action<bool,string> check)
    {
        using var vad=new SpeechChunks(Root+MeetingBundle.Vad.Name);
        check(vad.Read(new RepeatClip([0],65),default).All(c=>c.Audio.Length==0),"Silero silence never reaches recognition");
        using var source=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var audio=new float[16*16000];
        source.Read(audio,0,audio.Length);
        float scale=.0018f/audio.Max(x=>Math.Abs(x));
        var chunks=vad.Read(new RepeatClip(audio.Select(x=>x*scale).ToArray(),128),default).ToList();
        check(chunks.All(c=>c.Audio.Any(x=>Math.Abs(x)>.002f) && c.Audio.All(x=>Math.Abs(x)<=1)) &&
            chunks[^1].Next==128*16000,"Silero retains quiet speech and exact file duration");
    }

    internal static async Task VerifyAssets(Action<bool,string> check)
    {
        var manifest=MeetingBundle.Parakeet;
        var source=Path.GetFullPath(Root+manifest.Name);
        check(await MeetingBundle.Vad.Valid(Root+MeetingBundle.Vad.Name,default) && await manifest.Valid(source,default),
            "live Silero and Parakeet digests");
        using ISpeechRecognizer asr=new ParakeetSpeech(source);
        using var reader=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        using var vad=new SpeechChunks(Root+MeetingBundle.Vad.Name);
        var chunk=vad.Read(reader,default,asr.PreserveShortContext).Single();
        var segments=await asr.Decode(chunk.Audio,default);
        var words=segments.SelectMany(s=>s.Words).ToList();
        var turns=new List<SpeakerAnalysis.Turn>{new(0,8,"Speaker 1"),new(8,16,"Speaker 2")};
        var labels=segments.SelectMany(s=>Meeting.Attribute(s,turns,chunk.Offset)).ToArray();
        Console.WriteLine($"Timed words {words.Count} of {Words(First+" "+Second).Length}");
        check(words.Count==Words(First+" "+Second).Length && words.All(w=>w.Start>=0 && w.Start<=w.End && w.End+chunk.Offset<=16)
            && words.Zip(words.Skip(1)).All(pair=>pair.First.Start<=pair.Second.Start),"ordered Parakeet word times");
        check(words.Single(w=>w.Text.Trim().Equals("flame.",StringComparison.OrdinalIgnoreCase)).End+chunk.Offset<8,
            "punctuation does not extend across the speaker pause");
        check(labels.Length==2 && labels[0].Label.EndsWith("Speaker 1") && labels[1].Label.EndsWith("Speaker 2") &&
            Words(labels[0].Text).SequenceEqual(Words(First)) && Words(labels[1].Text).SequenceEqual(Words(Second)),
            "Parakeet word-level speaker handoff");
        Console.WriteLine($"First word starts {labels[0].Start:F2}s, second speaker starts {labels[1].Start:F2}s");
    }

    internal static async Task Benchmark(bool parakeet)
    {
        const int repeats=8;
        using var source=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var clip=new float[16000*16];
        if(source.Read(clip,0,clip.Length)!=clip.Length) throw new IOException("Expected a 16-second fixture");
        float scale=.0018f/clip.Max(x=>Math.Abs(x));
        string path=Root+"cpu-"+(parakeet?"parakeet":"whisper");
        var turns=new List<SpeakerAnalysis.Turn>();
        using(var output=new WaveFileWriter(path+".wav",source.WaveFormat))
        {
            for(int i=0;i<repeats;i++)
            {
                var audio=i%4==3 ? clip.Select(x=>x*scale).ToArray() : clip;
                output.WriteSamples(audio,0,audio.Length);
                turns.Add(new(16*i,16*i+8,"Speaker 1"));
                turns.Add(new(16*i+8,16*i+16,"Speaker 2"));
            }
        }
        File.WriteAllText(path+".md",Notes.Divider);
        using var meeting=new Meeting(Path.GetFullPath(path+".wav"));
        var watch=Stopwatch.StartNew();
        using var factory=parakeet?null:SpeechDevice.Load("local-data/Models/"+ModelFile.Speech[0].Name,
            SpeechDevice.Discover(true),"cpu",default).Model;
        using ISpeechRecognizer asr=parakeet ? new ParakeetSpeech(Root+MeetingBundle.Parakeet.Name) :
            new WhisperSpeech(factory!,"auto",true);
        await meeting.Recognize(asr,Root+MeetingBundle.Vad.Name,new(["File"],[turns],false),
            path+".md",new Progress<string>(),default,null,0);
        watch.Stop();
        var lines=File.ReadAllLines(path+".md").Where(s=>s.StartsWith("[")).ToArray();
        var actual=Words(string.Join(" ",lines.Select(s=>s.Split(": ").Last())));
        var expected=Words(string.Join(" ",Enumerable.Repeat(First+" "+Second,repeats)));
        int errors=Errors(expected,actual);
        var aligned=Enumerable.Range(0,repeats*2).Count(i=>lines.Any(line=>
            line.Contains($"Speaker {i%2+1}:") && Math.Abs(TimeSpan.Parse(line[1..9]).TotalSeconds-i*8)<=2 &&
            line.Contains(i%2==0?"pencil":"lodging",StringComparison.OrdinalIgnoreCase)));
        using var process=Process.GetCurrentProcess();
        Console.WriteLine($"{path} {watch.Elapsed.TotalSeconds:F2}s RTF={watch.Elapsed.TotalSeconds/(16*repeats):F3} "+
            $"peak={process.PeakWorkingSet64/1048576} MiB WER={errors}/{expected.Length} ({100d*errors/expected.Length:F2}%) aligned={aligned}/16");
        if(actual.Length==0) throw new Exception("No speech decoded");
        if(parakeet && (errors!=0 || aligned!=16))
            throw new Exception("Scripted Parakeet word or speaker regression");
    }
}
