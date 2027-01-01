using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using NAudio.Wave;
using Whisper.net;

namespace WhisperWindows;

internal enum LanguageGroup { Mixed, English, European }
internal enum Priority { Balanced, Dictation, Meetings, Compact }

// Input is a snapshot of available resources, never the nameplate capacity of a GPU.
// One recognizer for every mode avoids loading a second copy for meeting transcripts.
internal sealed record PcPlan(SpeechChoice Speech, int Voice, Notes.Choice? Summary, string Reason, string? Blocker=null)
{
    // The reason for the speech model alone.
    internal string SpeechReason {get;init;}=Reason;

    internal static LanguageGroup Group(string? code)=>code?.Trim().ToLowerInvariant() switch
    {
        "en"=>LanguageGroup.English,
        "bg" or "hr" or "cs" or "da" or "nl" or "et" or "fi" or "fr" or "de" or "el" or "hu" or "it" or
        "lv" or "lt" or "mt" or "pl" or "pt" or "ro" or "sk" or "sl" or "es" or "sv" or "ru" or "uk"=>LanguageGroup.European,
        _=>LanguageGroup.Mixed
    };

    // Nano covers only part of the European group and can't detect a language,
    // so it needs the exact one.
    internal static bool Supports(SpeechChoice model,LanguageGroup language,string? code=null)=>
        language==LanguageGroup.English || (model.Bundle==MeetingBundle.Cohere ? MainWindow.NanoSpeaks(code) :
            model.Bundle==MeetingBundle.Tiny ? TinySpeech.Supports(code) :
            model.Whisper==null ? language==LanguageGroup.European && model.Bundle==MeetingBundle.Parakeet :
            !SpeechLanguage.EnglishOnly(model.Name));

    internal string Language(LanguageGroup language,string? current)=>Speech.Bundle==MeetingBundle.Parakeet ? "auto" :
        language==LanguageGroup.English ? "en" :
        Group(current)==language ? SpeechLanguage.Resolve(Speech.Name,current) : "auto";

    internal static PcPlan Choose(SpeechDevice device,double free,int threads,bool avx2,LanguageGroup languages,
        Priority goal,string? current=null,double? cost=null,string? code=null)
    {
        bool english=languages==LanguageGroup.English;
        bool light=!double.IsFinite(free) || free<5 || threads<4;
        bool compact=goal==Priority.Compact;
        bool slow=cost is >=.8 and <double.PositiveInfinity;
        bool gpu=device.Budget>=3_000_000_000 && free>=5;
        var small=ModelFile.Speech[4];
        var large=ModelFile.TheWhisper;
        bool roomy=avx2 && !light && threads>=6 && free>=6;
        // Nano peaked at 0.7 GB of memory and took 0.7 s for eight seconds of speech
        // when limited to four threads, so it also suits small PCs.
        bool nano=avx2 && threads>=4 && double.IsFinite(free) && free>=2 && (english || MainWindow.NanoSpeaks(code));
        bool parakeet=roomy && languages!=LanguageGroup.Mixed;
        // Keep a fast listed model. Suggest a listed one in place of a retired one.
        // TinyASR is always fast, but it misses more words, so speed alone doesn't keep it.
        var active=SpeechChoice.All.FirstOrDefault(m=>m.Name==current && m.Bundle!=MeetingBundle.Tiny);
        var measured=current==null ? null : SpeechChoice.Find(current);
        SpeechChoice speech;
        string reason;
        if(compact || light && !nano)
        {
            speech=new(small);
            reason=compact?"Smallest download. Expect more missed words.":"Base leaves more room for other apps.";
        }
        else if(goal==Priority.Balanced && cost is >0 and <=.25 && active!=null &&
            Supports(active,languages,code) && (active.Whisper!=null || roomy || nano && active.Bundle==MeetingBundle.Cohere))
        {
            speech=active;
            reason="Keep your current model. It’s fast on this PC.";
        }
        else if(slow && measured!=null && measured.Bytes<150_000_000 &&
            Supports(measured,languages,code) && goal!=Priority.Meetings)
        {
            // Do not suggest a larger model when even the smallest is struggling.
            speech=measured;
            reason="Already on a small model. Close busy apps and test again.";
        }
        else if(nano && !(slow && current==MeetingBundle.Cohere.Name))
        {
            speech=new(null,MeetingBundle.Cohere);
            reason=english ? "Fewest mistakes in our English test. Runs on CPU." :
                "Small and quick. Runs without a graphics card.";
        }
        else if(gpu && !(slow && current==large.Name) && (goal!=Priority.Dictation || !parakeet))
        {
            speech=new(large);
            reason="Your graphics card has room for this larger model.";
        }
        else if(parakeet && !(slow && current==MeetingBundle.Parakeet.Name))
        {
            speech=new(null,MeetingBundle.Parakeet);
            reason="Word timings help separate speakers. Language is automatic.";
        }
        else
        {
            speech=new(small);
            reason=slow && speech.Name!=current ? "Try a lighter model and retest the same clip." :
                "Smaller models need less processing time.";
        }

        string speechReason=reason;
        int voice=!compact && !light && goal!=Priority.Dictation && free>=8 && threads>=8 ? 2 : 1;
        Notes.Choice? notes=null;
        if(avx2 && !compact && !light && goal!=Priority.Dictation && (goal==Priority.Meetings || device.Budget>=3_500_000_000))
        {
            // A model's file size omits context and inference buffers. Leave at
            // least 1 GB of dedicated memory, as well as room for CPU fallback.
            var candidate=goal==Priority.Meetings ? LocalSummary.Recommended(free,device.Budget) : LocalSummary.Downloads[7];
            bool Fits(Notes.Choice n)=>n.Fits(free) &&
                (device.Index<0 || !device.Dedicated || (ulong)n.Size+1_000_000_000<=device.Budget);
            notes=new[]{candidate,LocalSummary.Downloads[7],LocalSummary.Downloads[0]}.FirstOrDefault(Fits);
            if(notes!=null && device.Budget<3_500_000_000) reason+=" AI notes may be slow.";
        }
        if(notes==null && goal==Priority.Balanced) reason+=" Excerpts skip AI generation.";
        if(notes==null && goal==Priority.Meetings) reason+=" AI notes need more resources.";
        string? blocker=!avx2 ? "This CPU lacks AVX2. The bundled runtime may be incompatible. Check compatibility before choosing a model manually." :
            free is >0 and <1 ? "Less than 1 GB of RAM is available. Close other apps and refresh." : null;
        return new(speech,voice,notes,reason,blocker) {SpeechReason=speechReason};
    }

    private long SpeechBytes=>Speech.Bytes;
    internal long ModelBytes =>
        SpeechBytes + MeetingBundle.Vad.Size +
        ModelFile.Segmentation.Size + (Voice==2?ModelFile.Voices:ModelFile.FastVoices).Size + (Summary?.Size??0);
    internal string Details=>$"{(Voice==2?"Detailed":"Fast")} speaker labels  ·  "+
        (Summary?.Name.Replace("llama.cpp · ","")??"Source excerpts")+"  ·  "+$"{ModelBytes/1e9:0.00} GB of models";

    // Never credit an old download toward a different candidate. The previous
    // weights remain on disk until the replacement is ready. Reserve 500 MB for
    // the bundled summary runtime, recording and temporary work.
    internal long RequiredBytes(string? installedSpeech,Notes.Choice? installedSummary)=>
        500_000_000+ModelBytes-(Speech.Name==installedSpeech ? SpeechBytes : 0)-
        (Summary==installedSummary ? Summary?.Size??0 : 0);

    internal PcPlan FitStorage(long disk,string? installedSpeech=null,Notes.Choice? installedSummary=null)
    {
        long Required(PcPlan p)=>p.RequiredBytes(installedSpeech,installedSummary);
        if(Blocker!=null || disk>=Required(this)) return this;
        var smaller=this with { Summary=null, Reason="Low disk space. Excerpts need no AI download." };
        if(disk>=Required(smaller)) return smaller;
        var best=smaller;
        if(ModelFile.Speech[4].Size<SpeechBytes)
        {
            const string small="Low disk space. This smaller model leaves room for recordings.";
            var next=smaller with {Speech=new(ModelFile.Speech[4]),Reason=small,SpeechReason=small};
            if(Required(next)<Required(best)) best=next;
            if(disk>=Required(next)) return next;
        }
        var missing=(long)Math.Ceiling((Required(best)-disk)/1e6);
        return best with {Blocker=$"Free about {missing:N0} MB on the model drive and refresh. This includes a 500 MB working reserve."};
    }
}

// Keep only two timings and an in-memory sample match. Never retain a file name,
// audio or transcript. Compare runs only on the exact same decoded excerpt.
internal sealed record SpeechTiming(double Seconds,double First,double Repeat,string Sample,SpeechProbe? Probe=null)
{
    internal double Cost=>Repeat/Seconds;
    internal string Describe(string label,double wake,string? comparison)
    {
        var load=wake>=.05 ? $" · reload {wake:0.0}s" : "";
        var source=Probe==null ? "File test" : "Synthetic English";
        return $"{label} · {source} · {Seconds:0.0}s of audio{load}\n"+
            $"First pass {First:0.00}s · Repeat {Repeat:0.00}s ({1/Cost:0.0}× real time)"+
            (Probe==null?"":$"\n{Probe.Result} on repeat. Real voices may differ.")+
            (comparison==null?"":$"\n{comparison}");
    }

    internal string? Compare(string label,SpeechTiming? previous,string? previousLabel)
    {
        if(previous==null || previousLabel==null || previousLabel==label || previous.Sample!=Sample ||
            (previous.Probe==null)!=(Probe==null)) return null;
        return $"Same clip · {previousLabel} took {previous.Repeat:0.00}s on repeat"+
            (previous.Probe==null ? "." : $" · {previous.Probe.Result}.");
    }
}

public partial class MainWindow
{
    private SpeechTiming? _sampleCost;
    private SpeechTiming? _previousTest;
    private string? _previousLabel;
    private string? _sampleDescription;
    private CancellationTokenSource? _testing;
    private bool _quickTest;
    private float[]? _syntheticSample;
    private PcPlan? _displayedPlan;
    private bool _reviewingPlan;
    private string? _tourLanguage;

    private void HardwareGuide_Expanded(object sender,RoutedEventArgs e)=>ShowHardwareGuide();
    private void PlanChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)=>ShowHardwareGuide();
    private void RefreshPlan_Click(object sender,RoutedEventArgs e)=>ShowHardwareGuide();
    private bool HasSample=>_sampleCost!=null && _previousLabel==TimingLabel;
    private double? RecentCost=>HasSample ? _sampleCost!.Cost : (_settings.CountUsage && _speechCosts.Count>=3 ?
        _speechCosts.Order().ElementAt(_speechCosts.Count/2) : null);

    private PcPlan Suggest(LanguageGroup language,Priority goal,SpeechDevice device,double free,string? code=null)
    {
        var plan=PcPlan.Choose(device,free,Environment.ProcessorCount,System.Runtime.Intrinsics.X86.Avx2.IsSupported,
            language,goal,_settings.Speech,RecentCost,code);
        if(_layoutOnly) return plan;
        try
        {
            var root=Path.GetPathRoot(Models);
            if(root==null || !Path.IsPathFullyQualified(root) || root.StartsWith(@"\\")) return plan;
            var drive=new DriveInfo(root);
            if(drive.DriveType!=DriveType.Fixed) return plan;
            return plan.FitStorage(drive.AvailableFreeSpace,_model!=null || _sleeping ? _settings.Speech : null,_installed);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException) { return plan; }
    }

    // The AI model to offer on this PC. Source excerpts stay the default, so a
    // PC without a graphics card can still get a suggestion it can run.
    private Notes.Choice? SuggestedSummary()
    {
        var device=Snapshot();
        double free=Notes.FreeGB();
        return new[]{Priority.Balanced,Priority.Meetings}
            .Select(goal=>Suggest(PcPlan.Group(RecognitionLanguage),goal,device,free))
            .FirstOrDefault(plan=>plan is {Blocker:null,Summary:not null})?.Summary;
    }

    private SpeechDevice Snapshot()
    {
        var target=SummaryDevice??SpeechDevice.Cpu;
        return target with {Available=target.CurrentBudget()};
    }

    private void ShowHardwareGuide()
    {
        if(HardwareGuide?.IsExpanded!=true || SpeedAdvice==null) return;
        if(PlanLanguage.SelectedIndex<0) PlanLanguage.SelectedIndex=(int)PcPlan.Group(RecognitionLanguage);
        if(PlanGoal.SelectedIndex<0) PlanGoal.SelectedIndex=0;
        var device=Snapshot();
        double free=Notes.FreeGB();
        var language=(LanguageGroup)PlanLanguage.SelectedIndex;
        var plan=Suggest(language,(Priority)PlanGoal.SelectedIndex,device,free);
        _displayedPlan=plan;
        string gpu=device.Index<0 ? "CPU" : !device.Dedicated ? "Shared graphics" :
            $"{device.Name} · {device.Budget/1e9:0.0} GB VRAM free";
        HardwareInfo.Text=$"{gpu} · {free:0.0} GB RAM free · {Environment.ProcessorCount} logical processors";
        var code=plan.Language(language,_settings.Language);
        string codeHint=code=="auto" || SpeechLanguage.EnglishOnly(plan.Speech.Name) ? "" : $" · {code}";
        PlanSpeech.Text=plan.Blocker==null ? "All speech · "+plan.Speech.Label+codeHint : "Check your PC before setup";
        MeetingAdvice.Text=plan.Blocker==null ? plan.Details : "";
        MeetingAdvice.Visibility=plan.Blocker==null ? Visibility.Visible : Visibility.Collapsed;
        ReviewHost.IsEnabled=plan.Blocker==null;
        PlanReason.Text=plan.Blocker??plan.Reason;
        if(plan.Blocker==null && MeetingModel!=null)
            PlanReason.Text+=" Replaces the separate meeting recognizer.";
        if(NoteStyle.SelectedIndex<0) PlanReason.Text+=" Select a recording preset before reviewing setup.";
        if(_testing!=null) return;
        SpeedAdvice.Text=HasSample ? _sampleDescription :
            RecentCost is >0 and var cost ? $"{TimingLabel} · Recent dictation median · {1/cost:0.0}× real time." :
            _settings.Speech==null ? "Choose a speech model before testing." :
            $"Test {TimingLabel} with synthetic English or up to 12s of your own audio. No microphone or upload.";
    }

    private string TimingLabel=>SpeechChoice.Find(_settings.Speech).Label.Split(" · ")[0]+
        (Primary.Bundle!=null || _activeSpeech is not {Index:>=0} ? " (CPU)" : " (GPU)");

    private void StagePlan(PcPlan plan,LanguageGroup language)
    {
        TourModel.SelectedItem=plan.Speech;
        TourVoice.SelectedIndex=plan.Voice;
        TourAsr.SelectedIndex=0;
        TourSummary.SelectedItem=TourSummary.Items.Cast<SummaryOption>().First(o=>o.Choice==plan.Summary &&
            o.Excerpts==(plan.Summary==null));
        _tourLanguage=plan.Language(language,_settings.Language);
        _toldLanguage=false;
        if(plan.Speech.Bundle==MeetingBundle.Cohere) TourCohereLanguage.SelectedValue=_tourLanguage;
        if(plan.Speech.Bundle==MeetingBundle.Tiny)
            TourTinyLanguage.SelectedValue=TinySpeech.Supports(_tourLanguage) ? _tourLanguage : TinyLanguage;
    }

    private void RecommendTour_Click(object sender,RoutedEventArgs e)
    {
        TourAsr.SelectedIndex=0;
        PickForThisPc();
        ShowTourPick();
    }

    private void ReviewPlan_Click(object sender,RoutedEventArgs e)
    {
        if(_displayedPlan is not {} plan || !ReplayTour.IsEnabled || plan.Blocker!=null) return;
        // Recheck live budgets before staging. Do not silently substitute a
        // different model if another app started consuming memory meanwhile.
        ShowHardwareGuide();
        if(plan!=_displayedPlan)
        {
            if(_displayedPlan?.Blocker==null) PlanReason.Text="Available resources changed. Check the new recommendation before reviewing.";
            return;
        }
        OpenTour();
        _reviewingPlan=true;
        var language=(LanguageGroup)PlanLanguage.SelectedIndex;
        _openingTour=true;
        if(TourGroup!=language) TourLanguages.SelectedValue=language switch
            {LanguageGroup.English=>"en",LanguageGroup.European=>OtherEuropean,_=>AnyLanguage};
        _openingTour=false;
        StagePlan(plan,language);
        ShowStep(ReadyStep);
    }

    // Two independent processors, one decoded sample. Keep the cold first pass
    // visible without using its startup cost to steer model recommendations.
    internal static Task<SpeechTiming> SampleSpeed(IDisposable model,string file,string language,CancellationToken token,
        Action? repeatStarted=null)
    {
        token.ThrowIfCancellationRequested();
        LocalSummary.CheckPath(file);
        using var reader=AudioFile.Open(file);
        var source=Meeting.Mono(reader.ToSampleProvider(),reader.WaveFormat);
        var buffer=new float[12*16000];
        int total=0;
        while(total<buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int n=source.Read(buffer,total,buffer.Length-total);
            if(n==0) break;
            total+=n;
        }
        var (samples,_)=Meeting.TrimSilence(buffer,total);
        return TimeSpeech(model,samples,language,token,repeatStarted,false);
    }

    internal static async Task<SpeechTiming> TimeSpeech(IDisposable model,float[] input,string language,CancellationToken token,
        Action? repeatStarted,bool synthetic)
    {
        token.ThrowIfCancellationRequested();
        const string missing="Choose a file with at least two seconds of clear speech at the start.";
        if(input.Length<32000) throw new InvalidDataException(missing);
        string key=Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(input.AsSpan())));
        var samples=input;
        if(model is ISpeechRecognizer)
        {
            samples=(float[])input.Clone();
            SpeechChunks.Normalize(samples);
        }
        SpeechProbe? probe=null;
        async Task<double> Decode(bool score)
        {
            token.ThrowIfCancellationRequested();
            var clock=Stopwatch.StartNew();
            bool words=false;
            List<string>? parts=score ? [] : null;
            void Observe(string text)
            {
                words|=TranscriptClipboard.HasWords(text);
                parts?.Add(text);
            }
            if(model is ISpeechRecognizer recognizer)
            {
                foreach(var segment in await recognizer.Decode(samples,token)) Observe(segment.Text);
            }
            else
            {
                using var processor=SpeechLanguage.Builder((WhisperFactory)model,language)
                    .WithThreads(Math.Clamp(Environment.ProcessorCount/2,2,8)).WithNoContext().Build();
                await foreach(var segment in processor.ProcessAsync(samples,token)) Observe(segment.Text);
            }
            clock.Stop();
            token.ThrowIfCancellationRequested();
            if(!words) throw new InvalidDataException(synthetic ? "No speech recognized. Check your model or try a local recording." : missing);
            if(parts!=null) probe=SpeechProbe.Score(string.Join(' ',parts));
            return clock.Elapsed.TotalSeconds;
        }
        double first=await Decode(false);
        repeatStarted?.Invoke();
        double repeat=await Decode(synthetic);
        return new SpeechTiming(samples.Length/16000d,first,repeat,key,probe);
    }

    private void TestSpeed_Click(object sender,RoutedEventArgs e)
    {
        if(_testing!=null) { _testing.Cancel(); SpeedAdvice.Text="Stopping speed test…"; return; }
        if(sender==QuickTest)
        {
            if(!PrimaryParakeet && RecognitionLanguage is not ("auto" or "en"))
            {
                SpeedAdvice.Text="Use Test with audio file for your selected language. The sample requires English or automatic detection.";
                return;
            }
            if(!_closing && _state==State.Ready && _work==null && !_deleting && Tour.Visibility!=Visibility.Visible)
                _processing=TimeSample(null);
            return;
        }
        var picker=new Microsoft.Win32.OpenFileDialog {Title="Choose a local speech sample",Filter="Audio|*.wav;*.mp3;*.m4a;*.flac",AddToRecent=false};
        if(picker.ShowDialog(this)==true && !_closing && _state==State.Ready && _work==null &&
            !_deleting && Tour.Visibility!=Visibility.Visible) _processing=TimeSample(picker.FileName);
    }

    private async Task TimeSample(string? file)
    {
        using var source=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _testing=source;
        _quickTest=file==null;
        var button=_quickTest ? QuickTest : TestSpeed;
        var original=button.Content;
        button.Content="Cancel test";
        SpeedAdvice.Text=_sleeping?"Reloading the active model…":"First pass · Timing the active model locally…";
        SetStatus(State.Processing,"Testing speech speed","No audio or transcript will be saved.");
        try
        {
            if(file==null && _syntheticSample==null)
            {
                SpeedAdvice.Text="Creating the English sample with a local Windows voice…";
                _syntheticSample=await Task.Run(()=>LocalVoice.EnglishSample(source.Token),source.Token);
                source.Token.ThrowIfCancellationRequested();
            }
            bool reload=_sleeping;
            var clock=Stopwatch.StartNew();
            await EnsureSpeech(_shutdown.Token);
            double wake=reload ? clock.Elapsed.TotalSeconds : 0;
            source.Token.ThrowIfCancellationRequested();
            SpeedAdvice.Text="First pass · Timing the active model locally…";
            var model=_model??throw new IOException("Speech engine unavailable.");
            var language=RecognitionLanguage;
            void Notify()=>Dispatcher.InvokeAsync(()=>
            {
                if(_testing==source && !source.IsCancellationRequested) SpeedAdvice.Text="Repeat pass · Checking speed on the same audio…";
            });
            var timing=await Task.Run(()=>file==null
                ? TimeSpeech(model,_syntheticSample!,language,source.Token,Notify,true)
                : SampleSpeed(model,file,language,source.Token,Notify),source.Token);
            source.Token.ThrowIfCancellationRequested();
            string label=TimingLabel;
            _sampleDescription=timing.Describe(label,wake,timing.Compare(label,_previousTest,_previousLabel));
            _previousTest=_sampleCost=timing;
            _previousLabel=label;
            _testing=null;
            SpeedAdvice.Text=_sampleDescription;
            ShowHardwareGuide();
        }
        catch(OperationCanceledException) { SpeedAdvice.Text="Test cancelled."; }
        catch(InvalidDataException ex) { SpeedAdvice.Text=ex.Message; }
        catch(Exception) { SpeedAdvice.Text=file==null ? "Could not test the sample. Check the active speech model." :
            "Could not test this file. Check the model and use a local WAV, MP3, M4A or FLAC."; }
        finally
        {
            _testing=null;
            button.Content=original;
            if(!_closing) SetStatus(SpeechReady?State.Ready:State.SetupError,SpeechReady?"Ready to dictate":"Check speech setup",
                SpeedAdvice.Text==_sampleDescription ? "Speed test complete. See Settings → Speech." : SpeedAdvice.Text);
        }
    }
}
