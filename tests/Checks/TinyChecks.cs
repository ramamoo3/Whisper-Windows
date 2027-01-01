using System.Text.Json;
using WhisperWindows;

// TinyASR without its weights: the bundled engine, language packs and word joining.
internal static class TinyChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(TinySpeech.Engine.GetVersion()==TinySpeech.Engine.Version,"the bundled TinyASR engine loads and matches the app");
        string error="";
        try { TinySpeech.Engine.Load(new MemoryStream(new byte[4096],0,4096,false,true),new byte[4096]).Dispose(); }
        catch(IOException ex) { error=ex.Message; }
        check(error.StartsWith("TinyASR could not load its model. ") && error.Length>40,"a damaged TinyASR model is reported instead of crashing the app");

        var files=MeetingBundle.Tiny.Files;
        check(TinySpeech.Languages.Count()==8 && TinySpeech.Languages.All(l=>files.Any(f=>f.Name==TinySpeech.Pack(l))) &&
            files.Where(f=>f.Name!="LICENSE").All(f=>TinySpeech.Languages.Any(l=>TinySpeech.Pack(l)==f.Name)) &&
            files.All(f=>f.DownloadUrl.Contains("/a0af25f631486ab93cc7dcc692123e968d31830d/")) &&
            !TinySpeech.Supports("ja") && !TinySpeech.Supports("auto") && !TinySpeech.Supports(null),
            "every TinyASR language has a pinned download and no download goes unused");
        var choice=SpeechChoice.Find(MeetingBundle.Tiny.Name);
        check(SpeechChoice.All.Contains(choice) && choice.Bytes<100_000_000 && choice.Hint.Contains("Spoken language") &&
            !MeetingBundle.All.Contains(MeetingBundle.Tiny) && MeetingBundle.Downloads.Contains(MeetingBundle.Tiny),
            "TinyASR is offered for dictation");

        var words=new List<SpeechWord>();
        TinySpeech.Read("""[{"text":"Send","start":0.1,"end":0.4},{"text":"it","start":0.4,"end":9.0},{"text":",","start":0.5,"end":0.5,"join":true},{"text":" ","start":0.5,"end":0.5}]""",2,words);
        TinySpeech.Read("""[{"text":"please...","start":1.0,"end":1.5}]""",2,words);
        check(string.Concat(words.Select(w=>w.Text))==" Send it, please..." && words[1].End==2 && words.Count==4,
            "TinyASR words keep their spacing and stay inside the audio");
        TinySpeech.TrimEllipsis(words);
        check(words[^1].Text==" please" && words.Count==4,"TinyASR's mark for an unfinished sentence is removed");
        words=[new(0,1," ...")];
        TinySpeech.TrimEllipsis(words);
        TinySpeech.TrimEllipsis(words);
        check(words.Count==0,"a lone ellipsis is not a word");

        foreach(var language in new[]{LanguageGroup.English,LanguageGroup.European})
            check(PcPlan.Choose(SpeechDevice.Cpu,16,8,true,language,Priority.Balanced,choice.Name,.05,"de").Speech.Bundle==MeetingBundle.Cohere,
                $"speed alone doesn't keep the less accurate TinyASR for {language}");
        check(PcPlan.Supports(choice,LanguageGroup.European,"uk") && PcPlan.Supports(choice,LanguageGroup.English) &&
            !PcPlan.Supports(choice,LanguageGroup.European,"pl") && !PcPlan.Supports(choice,LanguageGroup.Mixed,"ja"),
            "the tour replaces TinyASR when it can't handle the chosen language");

        var source=new MainWindow.UserSettings { TinyLanguage="uk" };
        var target=new MainWindow.UserSettings();
        var backup=MainWindow.Portable.From(source).Export();
        MainWindow.Portable.Read(backup).Apply(target);
        bool rejected=false;
        try { MainWindow.Portable.Read(backup.Replace("\"uk\"","\"ja\"")); } catch(InvalidDataException) { rejected=true; }
        check(target.TinyLanguage=="uk" && rejected && !MainWindow.Portable.From(new()).Export().Contains("TinyLanguage") &&
            JsonSerializer.Deserialize<MainWindow.UserSettings>(JsonSerializer.Serialize(source))!.TinyLanguage=="uk",
            "the TinyASR language survives a restart and a backup");
    }

    // Needs the downloaded packs. Odd input must never take the app down with it.
    internal static async Task Live(Action<bool,string> check)
    {
        var root=Environment.GetEnvironmentVariable("WHISPER_TEST_MODELS")??throw new IOException("Set WHISPER_TEST_MODELS.");
        string path=Path.Combine(root,MeetingBundle.Tiny.Name),vad=Path.Combine(root,MeetingBundle.Vad.Name);
        await MeetingBundle.Tiny.Verify(path,default);
        var random=new Random(7);
        float[] Noise(int count,float level)=>[..Enumerable.Range(0,count).Select(_=>(random.NextSingle()*2-1)*level)];
        var spoiled=Noise(48000,.3f);
        for(int i=0;i<spoiled.Length;i+=97) spoiled[i]=i%2==0 ? float.NaN : float.PositiveInfinity;
        float[][] odd=[[],[.5f],Noise(1599,.5f),Noise(1601,.5f),new float[16000],Noise(16000,1e-6f),Noise(320_000,1),
            [..Enumerable.Repeat(1f,32000)],[..Noise(16000,1).Select(x=>x*1e6f)],spoiled,Noise(65*16000,.05f)];
        foreach(var language in TinySpeech.Languages)
        {
            using var speech=new TinySpeech(path,language,vad);
            foreach(var audio in odd)
                foreach(var part in await ((ISpeechRecognizer)speech).Decode(audio,default))
                    if(part.Start<0 || part.End>audio.Length/16000d+.01 || part.Words.Count==0) throw new Exception("Words outside the audio");
            check(true,"TinyASR survives silence, noise and damaged audio in "+language);
        }
        var shared=new TinySpeech(path,"en",vad);
        var work=Enumerable.Range(0,4).Select(_=>Task.Run(async ()=>{
            for(int i=0;i<4;i++) try { await shared.Decode(Noise(48000,.2f),default); } catch(ObjectDisposedException) { return; }
        })).ToArray();
        await Task.Delay(150);
        shared.Dispose();
        await Task.WhenAll(work);
        check(true,"closing TinyASR while it is working waits for the running recognition");
    }
}
