using WhisperWindows;

internal static class SpeechProbeChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(SpeechProbe.IsEnglish("409") && SpeechProbe.IsEnglish("0809;409") &&
            !SpeechProbe.IsEnglish("411") && !SpeechProbe.IsEnglish("bad-code"),"English desktop voice selects by token language");
        var exact=SpeechProbe.Score(SpeechProbe.Script.ToUpperInvariant().Replace(".","!"));
        check(exact is {Edits:0,Words:21},"synthetic word check ignores case and punctuation");
        var edits=SpeechProbe.Score(SpeechProbe.Script.Replace("morning","evening").Replace("the revised","the")+" Today");
        check(edits.Edits==3 && SpeechProbe.Score("").Edits==exact.Words,"word scoring counts replacement, omission and extra words");
        byte[] pcm=new byte[64000];
        pcm[1]=128;
        pcm[2]=255;
        pcm[3]=127;
        var samples=SpeechProbe.Samples(pcm);
        check(samples.Length==32000 && samples[0]==-1f && samples[1] is >0.99f and <1f,"in-memory SAPI sample conversion preserves polarity and level");
        var timing=new SpeechTiming(8,1,.5,"key",exact);
        var compared=timing.Compare("A",timing with {Probe=edits},"B");
        check(compared?.Contains("3 word edits")==true && timing.Describe("A",0,compared).Contains("0 word edits") &&
            timing.Compare("A",timing with {Probe=null},"B")==null &&
            timing.Compare("A",timing with {Sample="different"},"B")==null,
            "only like-for-like English checks compare edits, never against a user file");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        try { LocalVoice.EnglishSample(cancel.Token); throw new Exception("Failed to cancel"); }
        catch(OperationCanceledException) { check(true,"cancel a sample before opening an installed voice"); }
    }

    internal static async Task Live()
    {
        var input=await Task.Run(()=>LocalVoice.EnglishSample(default));
        var original=(float[])input.Clone();
        SpeechTiming? previous=null;
        string? last=null;
        foreach(var model in ModelFile.Speech.Skip(4))
        {
            var path=Path.GetFullPath(Path.Combine(".local-build/pc-guide-models",model.Name));
            if(!await model.Valid(path,default)) throw new Exception("Invalid "+model.Name);
            using var factory=SpeechDevice.Load(path,SpeechDevice.Discover(true),"cpu",default).Model;
            await Test(model.Name,factory);
        }
        using var parakeet=new ParakeetSpeech(Path.GetFullPath(".local-build/w3/Parakeet-v3-q4"));
        await Test("Parakeet",parakeet);
        async Task Test(string label,IDisposable model)
        {
            var timing=await MainWindow.TimeSpeech(model,input,"auto",default,null,true);
            var comparison=timing.Compare(label,previous,last);
            Console.WriteLine(timing.Describe(label,0,comparison));
            if(timing.Probe==null || timing.Probe.Edits>6 || previous!=null && comparison==null ||
                !input.SequenceEqual(original)) throw new Exception("Probe failed "+label);
            previous=timing;
            last=label;
        }
        Console.WriteLine("PASS in-memory English benchmark with native speech models");
    }
}
