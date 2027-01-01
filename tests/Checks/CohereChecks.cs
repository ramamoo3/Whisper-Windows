using System.Diagnostics;
using NAudio.Wave;
using WhisperWindows;

internal static class CohereChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const int rate=SpeechChunk.Rate;
        check(CohereSpeech.Languages.SequenceEqual("ar de el en es fr it ja ko nl pl pt vi zh".Split()) &&
            CohereSpeech.Languages.All(CohereSpeech.Supports) &&
            new string?[]{null,"","auto","en-US","hi","en,es","zh "}.All(x=>!CohereSpeech.Supports(x)),
            "Cohere Nano requires one of 14 explicit language codes");
        bool rejected=false;
        try { using var bad=new CohereSpeech("","auto"); }
        catch(ArgumentException) { rejected=true; }
        check(rejected,"unsupported Cohere language rejected before native loading");
        var files=MeetingBundle.Cohere.Files;
        check(files.Select(x=>x.Name).Order().SequenceEqual(new[]{"encoder.onnx","encoder.onnx.data","decoder.onnx",
            "decoder.onnx.data","tokens.txt","LICENSE","NOTICE.md"}.Order()) && files.Sum(f=>f.Size)==517952194 &&
            files.All(f=>f.Hash.Length==64 && f.DownloadUrl.EndsWith("/9bff1a1247b6d156ed361deecbebbc644faeba79/"+f.Name,
                StringComparison.Ordinal)),"Cohere graphs, tensor files, tokens and attribution are pinned together");
        check(CohereSpeech.RetryLength(10*rate,59)==10*rate && CohereSpeech.RetryLength(10*rate,60)==15*rate &&
            CohereSpeech.RetryLength(20*rate,120)==30*rate && CohereSpeech.RetryLength(29*rate,175)==30*rate,
            "Cohere retries only at the native token limit and stays inside the graph context");

        var large=MeetingBundle.CohereLarge.Files;
        check(large.Length==2 && large[0].Name.StartsWith("cohere") && large[1].Name.StartsWith("mmproj") &&
            large.Sum(f=>f.Size)==2266061120 && large.All(f=>f.Hash.Length==64 &&
                f.DownloadUrl.EndsWith("/b26fe47af11efd31155c56ae45299a56840fcfb8/"+f.Name,StringComparison.Ordinal)),
            "Cohere Transcribe 2 weights and encoder are pinned together");
        static string Form(string language)
        {
            using var form=CohereLargeSpeech.Request([.1f,.2f],"private",language);
            return form.ReadAsStringAsync().Result;
        }
        static string Field(string form,string name)=>System.Text.RegularExpressions.Regex.Match(form,
            "name=\"?"+name+"\"?\r\n\r\n(.*?)\r\n--").Groups[1].Value;
        check(Field(Form("fr"),"language")=="fr" && Field(Form("auto"),"language")=="" && Field(Form("fr"),"model")=="private" &&
            Field(Form("fr"),"temperature")=="0" && Field(Form("fr"),"max_tokens")=="96","Cohere Transcribe 2 request fields");
        static string Parse(string text,int used)=>CohereLargeSpeech.Parse(System.Text.Json.JsonSerializer.SerializeToElement(
            new { text,usage=new { output_tokens=used } }),96);
        bool full=false;
        try { Parse("cut off",96); } catch(InvalidDataException) { full=true; }
        check(Parse(" two \n lines ",5)=="two lines" && Parse("",1)=="" && full &&
            CohereLargeSpeech.Budget(20*rate)==328 && CohereLargeSpeech.Budget(600*rate)==448,
            "Cohere Transcribe 2 reports a cut-off result instead of saving part of it");
    }

    internal static async Task Live(Action<bool,string> check,bool compareWhisper=false)
    {
        const int rate=SpeechChunk.Rate;
        string root=Path.GetFullPath(".local-build/w3");
        string nano=Path.Combine(root,MeetingBundle.Cohere.Name),parakeet=Path.Combine(root,MeetingBundle.Parakeet.Name);
        string input=Path.GetFullPath(".local-build/1-two-speakers-en.wav");
        var vad=Path.Combine(root,MeetingBundle.Vad.Name);
        string models=Path.GetFullPath("local-data/Models");
        var voice=Path.Combine(models,ModelFile.FastVoices.Name);
        var fixture=new ModelFile("Two speakers",Path.GetFileName(input),512044,
            "f1c877dc01595e28be7147bf2fe38e5268147a868bf3fdb5c37b97f5940e21f3");
        check(await MeetingBundle.Cohere.Valid(nano,default) && await MeetingBundle.Parakeet.Valid(parakeet,default) &&
            await fixture.Valid(input,default) && await MeetingBundle.Vad.Valid(vad,default) &&
            await ModelFile.FastVoices.Valid(voice,default) &&
            await ModelFile.Segmentation.Valid(Path.Combine(models,ModelFile.Segmentation.Name),default),
            "verified local Cohere, Parakeet, VAD, speaker and audio files");
        var vocabulary=File.ReadLines(Path.Combine(nano,"tokens.txt")).Select(line=>line.Split(' ')[0]).ToHashSet();
        check(CohereSpeech.Languages.All(code=>vocabulary.Contains($"<|{code}|>")),
            "pinned Nano vocabulary contains every supported language prompt");
        using var wav=new AudioFileReader(input);
        var audio=new float[rate*16];
        if(wav.Read(audio,0,audio.Length)!=audio.Length) throw new IOException("Expected 16 seconds");
        wav.Position=0;
        using var detector=new SpeechChunks(vad);
        var chunk=detector.Read(wav,default).Single().Audio;
        var expected=WaveThree.Words(WaveThree.First+" "+WaveThree.Second);
        foreach(bool cohere in new[]{true,false})
        {
            string name=cohere ? "Cohere Nano" : "Parakeet";
            var timer=Stopwatch.StartNew();
            using ISpeechRecognizer speech=cohere ? new CohereSpeech(nano,"en") : new ParakeetSpeech(parakeet);
            Console.WriteLine($"{name} CPU load {timer.Elapsed.TotalSeconds:F2}s");
            for(int i=0;i<2;i++)
            {
                timer.Restart();
                var result=await speech.Decode(chunk,default);
                timer.Stop();
                var words=WaveThree.Words(string.Join(" ",result.Select(x=>x.Text)));
                var edits=WaveThree.Errors(expected,words);
                Console.WriteLine($"{name} {chunk.Length/(double)rate:F2}s after VAD, pass {i+1} in {timer.Elapsed.TotalSeconds:F2}s · {edits}/{expected.Length} word edits");
                check(edits<=1 && words.Contains("pencil") && words.Contains("girl"),name+" recognizes first and last phrases");
                if(cohere) check(speech.CoarseTiming && result is [{Start:0,Words.Count:0}] && result[0].End==chunk.Length/(double)rate,
                    "Nano reports real chunk duration without inventing word times");
            }
            if(speech is ParakeetSpeech dictation)
            {
                // The 16s WAV has low background noise at both ends. Raw TDT
                // drops the first 15 words without the short-dictation trim.
                using var source=File.OpenRead(input);
                string normal=await dictation.Dictate(source,vad,default);
                check(WaveThree.Words(normal).SequenceEqual(expected),
                    "short Parakeet dictation preserves the opening and closing phrases");
                float gain=.0018f/audio.Max(x=>Math.Abs(x));
                using var quiet=new MemoryStream(Qwen3AsrRecognizer.Wave(audio.Select(x=>x*gain).ToArray()));
                var words=WaveThree.Words(await dictation.Dictate(quiet,vad,default));
                check(WaveThree.Errors(expected,words)<=1 && words.Contains("pencil") && words.Contains("girl"),
                    "quiet Parakeet dictation retains both edges at 0.0018 peak");
                continue;
            }
            var full=await speech.Decode(audio,default);
            check(WaveThree.Words(string.Join(" ",full.Select(x=>x.Text))).SequenceEqual(expected),
                "Nano retains both speakers with untrimmed leading silence");
            var shortClip=await speech.Decode(audio[rate..(rate*2)],default);
            check(shortClip is [{Start:0,End:1,Words.Count:0}] &&
                WaveThree.Words(shortClip[0].Text).SequenceEqual(["a","pencil"]),
                "one-second Nano clip keeps the complete phrase");
            check((await speech.Decode(new float[rate],default)).Count==0 && (await speech.Decode([],default)).Count==0,
                "silent input produces no Cohere caption");
            bool cancelled=false;
            try { await speech.Decode(audio,new(true)); }
            catch(OperationCanceledException) { cancelled=true; }
            check(cancelled,"cancel before Cohere decoding");

            using var meeting=new Meeting(input);
            var progress=new Progress<string>();
            var speakers=meeting.AnalyzeSpeakers(voice,progress,default,default,false);
            string temp=Path.Combine(root,$"cohere-{Guid.NewGuid():N}.md");
            try
            {
                await File.WriteAllTextAsync(temp,Notes.Divider);
                timer.Restart();
                bool unavailable=await meeting.Recognize(speech,vad,speakers,temp,progress,default,null,0);
                timer.Stop();
                var rows=File.ReadAllLines(temp).Where(x=>x.StartsWith("[")).ToArray();
                var edits=WaveThree.Errors(expected,WaveThree.Words(string.Join(" ",rows.Select(x=>x.Split(": ").Last()))));
                Console.WriteLine($"Nano VAD and transcription after speaker analysis in {timer.Elapsed.TotalSeconds:F2}s · {edits}/33 word edits · {rows.Length} rows");
                check(!unavailable && rows.Length==2 && edits<=1 &&
                    rows[0].Contains("Speaker 1:") && rows[0].Contains("pencil",StringComparison.OrdinalIgnoreCase) &&
                    rows[1].Contains("Speaker 2:") && rows[1].Contains("lodging",StringComparison.OrdinalIgnoreCase) &&
                    TimeSpan.Parse(rows[0][1..9]).TotalSeconds<2 && TimeSpan.Parse(rows[1][1..9]).TotalSeconds is >=6 and <=10,
                    "Nano import labels two automatically detected speakers on separate timed rows");
            }
            finally { File.Delete(temp); }
        }
        if(compareWhisper)
        {
            var devices=SpeechDevice.Discover(true);
            foreach(string file in new[]{"ggml-tiny.bin","ggml-base.bin","ggml-large-v3-turbo-q5_0.bin"})
            {
                string path=Path.Combine(file.Contains("turbo") ? models : ".local-build/pc-guide-models",file);
                check(await ModelFile.Speech.Single(m=>m.Name==file).Valid(path,default),"verified "+file);
                var timer=Stopwatch.StartNew();
                var engine=SpeechDevice.Load(path,devices,"cpu",default);
                using var factory=engine.Model;
                using var speech=new WhisperSpeech(factory,"en",true);
                check(engine.Active.Index<0,file+" uses CPU");
                Console.WriteLine($"{file} CPU load {timer.Elapsed.TotalSeconds:F2}s");
                for(int i=0;i<2;i++)
                {
                    timer.Restart();
                    var result=await speech.Decode(chunk,default);
                    timer.Stop();
                    var words=WaveThree.Words(string.Join(" ",result.Select(x=>x.Text)));
                    int edits=WaveThree.Errors(expected,words);
                    Console.WriteLine($"{file} {chunk.Length/(double)rate:F2}s after VAD, pass {i+1} in {timer.Elapsed.TotalSeconds:F2}s · {edits}/{expected.Length} word edits");
                    check(words.Length>0,file+" produced text");
                }
            }
        }
        check(await fixture.Valid(input,default),"Cohere import preserves source audio");
    }
}
