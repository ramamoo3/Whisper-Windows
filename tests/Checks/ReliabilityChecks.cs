using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using NAudio.Wave;
using WhisperWindows;

// One check for each problem in docs/Fix-report-0.66.md.
internal static class ReliabilityChecks
{
    private static readonly WaveFormat Pcm=new(16000,16,1);

    // A device the test controls: it can speak, change format or be unplugged.
    private sealed class Device(WaveFormat format) : IWaveIn
    {
        public WaveFormat WaveFormat {get;set;}=format;
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        internal bool Started,Disposed;
        internal Action? Starting;
        internal void Speak(float level=.3f,int milliseconds=100)
        {
            var packet=new byte[WaveFormat.AverageBytesPerSecond*milliseconds/1000/WaveFormat.BlockAlign*WaveFormat.BlockAlign];
            if(WaveFormat.BitsPerSample==16) MemoryMarshal.Cast<byte,short>(packet.AsSpan()).Fill((short)(level*32767));
            else MemoryMarshal.Cast<byte,float>(packet.AsSpan()).Fill(level);
            DataAvailable?.Invoke(this,new(packet,packet.Length));
        }
        internal void Unplug()=>RecordingStopped?.Invoke(this,new(new IOException("Device removed")));
        public void StartRecording() { Starting?.Invoke(); Started=true; }
        // Like Windows audio, a device that never started doesn't report a stop.
        public void StopRecording() { if(Started) RecordingStopped?.Invoke(this,new()); }
        public void Dispose()=>Disposed=true;
    }

    internal static async Task Run(Action<bool,string> check)
    {
        CheckText(check);
        CheckSettings(check);
        await CheckRecording(check);
        await CheckPlayback(check);
        CheckVoices(check);
        await CheckNotes(check);
        await CheckCaution(check);
        using var awake=new KeepAwake();
        awake.Set(true);
        bool held=awake.Held;
        awake.Set(false);
        check(held && !awake.Held,"Windows accepts and releases the request to stay awake");
    }

    private static void CheckText(Action<bool,string> check)
    {
        check(Notes.RemoveFillers("Uh-huh, that works.")=="Uh-huh, that works." && Notes.RemoveFillers("Uh-oh, it broke.")=="Uh-oh, it broke." &&
            Notes.RemoveFillers("Um, yes, uh, that works.")=="yes, that works.","filler removal leaves hyphenated words whole");
        string Edit(string text)=>SpokenText.Apply(text,false,false,true);
        check(Edit("The price is 3.50 dollars scratch that we will call you")=="we will call you" &&
            Edit("Keep this. Drop example.com now scratch that done")=="Keep this. done" &&
            Edit("Is it ready? No scratch that Yes")=="Is it ready? Yes","scratch that removes a sentence containing a decimal or web address");
        string Format(string text)=>SpokenText.Apply(text,false,true,false);
        check(new[]{"Find us at example.com","Read more at example.com","See it at example.com","Email him at example.com"}.All(x=>Format(x)==x) &&
            Format("write to sam at example.com")=="Write to sam@example.com" && Format("use info at example.com").Contains("info@example.com"),
            "ordinary phrases before a web address do not become email addresses");
        var culture=CultureInfo.CurrentCulture;
        try
        {
            foreach(string region in new[]{"fa-IR","ar-SA","th-TH"})
            {
                CultureInfo.CurrentCulture=new(region);
                check(MainWindow.Stamp(new(2026,12,28,9,5,0))=="2026-12-28 09-05-00" && MainWindow.Clock(TimeSpan.FromSeconds(3661))=="01:01:01" &&
                    new MainWindow.Dictation(new(2026,12,28,9,5,0),"x",Guid.Empty).FileName.Contains("2026-12-28 09-05-00"),
                    "file names keep one date format in "+region);
            }
        }
        finally { CultureInfo.CurrentCulture=culture; }
        var late=Notes.ReadableTranscript("[23:59:50] Mic: Hello there.\n\n[24:00:30] Mic: Later words.\n");
        check(MainWindow.Clock(TimeSpan.FromHours(25.5))=="25:30:00" && Notes.Seconds("24:00:30")==86430 &&
            late.Contains("[24:00:30] Mic: Later words."),"times continue after 24 hours");
    }

    private static void CheckSettings(Action<bool,string> check)
    {
        var folder=Directory.CreateTempSubdirectory("LockedSettings-");
        try
        {
            var saved=new MainWindow.UserSettings{CleanupLevel=3,Spellings=new(){{"cube flow","Kubeflow"}}};
            MainWindow.WriteSettingsBytes(folder.FullName,JsonSerializer.SerializeToUtf8Bytes(saved));
            string file=Path.Combine(folder.FullName,"settings.json");
            using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                var loaded=MainWindow.LoadSettingsFrom(folder.FullName,out var notice);
                check(loaded.CleanupLevel==3 && loaded.Spellings.Count==1 && notice?.Contains("Another program")==true,
                    "a locked settings file loads the last working settings with a notice");
            }
            var held=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None);
            var release=Task.Run(async ()=>{ await Task.Delay(250); held.Dispose(); });
            check(MainWindow.LoadSettingsFrom(folder.FullName,out var quiet).CleanupLevel==3 && quiet==null,
                "a briefly locked settings file is read once it is free");
            release.Wait();
            File.Delete(Path.Combine(folder.FullName,"settings.lastgood.json"));
            using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
                check(MainWindow.LoadSettingsFrom(folder.FullName,out _).ReadFailed,"settings that were never read are not saved over the real file");
        }
        finally { folder.Delete(true); }
        check(MainWindow.ChooseVoices(0,true,true,true)==(ModelFile.FastVoices,false) && MainWindow.ChooseVoices(0,false,true,true)==(ModelFile.Voices,true) &&
            MainWindow.ChooseVoices(0,false,true,false)==(ModelFile.Voices,false) && MainWindow.ChooseVoices(0,false,false,true)==(ModelFile.FastVoices,false) &&
            MainWindow.ChooseVoices(1,false,true,true)==(ModelFile.FastVoices,false) && MainWindow.ChooseVoices(2,true,false,false)==(ModelFile.Voices,true),
            "Auto prefers Fast, reuses a lone Detailed model and never overrides an explicit choice");
    }

    private static async Task CheckRecording(Action<bool,string> check)
    {
        var folder=Directory.CreateTempSubdirectory("LostDevice-");
        try
        {
            var now=TimeSpan.Zero;
            var mic=new Device(Pcm);
            var pc=new Device(Pcm);
            string note=Path.Combine(folder.FullName,"note.md");
            using(var call=new Meeting(folder.FullName,mic,()=>pc,captureTime:()=>now))
            {
                mic.Speak(); pc.Speak();
                mic.Unplug();
                check(!call.MustStop && call.LostSource=="Mic" && call.Error!=null,"losing the microphone keeps recording PC audio");
                for(int i=1;i<=20;i++) { now=TimeSpan.FromMilliseconds(i*100); pc.Speak(); }
                pc.Unplug();
                check(call.MustStop && call.LostSource==null,"losing every source ends the recording");
                await call.Stop();
                call.MarkSpeechDetected("PC");
                File.WriteAllText(note,"# Meeting\n"+Notes.Divider+"\n[00:00:01] Mic: Hello there.\n");
                check(call.CheckTranscript(note,false,default)?.StartsWith("Partial")==true && call.PartialTranscript,
                    "a partial transcript is reported as usable");
                call.MarkSpeechDetected("Mic");
                File.WriteAllText(note,"# Meeting\n"+Notes.Divider+"\n");
                check(call.CheckTranscript(note,false,default)?.StartsWith("No speech")==true && !call.PartialTranscript,"an empty transcript is not usable");
            }
            foreach(var session in Meeting.FindRecoverableSessions(folder.FullName)) Meeting.DiscardRecovery(session);
            static SpeechSegment Said(string text)=>new(0,1,text,[]);
            check(!Meeting.Unrecognized([Said("Um.")]) && Meeting.Unrecognized([]) && Meeting.Unrecognized([Said("…")]) && !Meeting.Unrecognized([Said("Yes.")]),
                "a filler sound is not lost speech");
            now=TimeSpan.Zero;
            var idle=new Device(Pcm);
            using var silent=new Meeting(folder.FullName,new Device(Pcm),()=>idle,captureTime:()=>now);
            now=TimeSpan.FromSeconds(59);
            bool early=silent.SilentPC;
            now=TimeSpan.FromSeconds(61);
            bool warned=silent.SilentPC;
            idle.Speak();
            bool heard=silent.SilentPC;
            now=TimeSpan.FromSeconds(200); idle.Speak(0);
            bool pause=silent.SilentPC;
            now=TimeSpan.FromSeconds(302); idle.Speak(0);
            check(!early && warned && !heard && !pause && silent.SilentPC,"silent PC audio is reported without flagging an ordinary pause");
            using var alone=new Meeting(folder.FullName,new Device(Pcm),null,captureTime:()=>now);
            check(!alone.SilentPC && !alone.MustStop,"a microphone recording has no PC audio warning");
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckPlayback(Action<bool,string> check)
    {
        var folder=Directory.CreateTempSubdirectory("Playback-");
        try
        {
            string? current="speakers";
            bool ready=true;
            var speakers=new Device(WaveFormat.CreateIeeeFloatWaveFormat(48000,2));
            var headset=new Device(new WaveFormat(44100,16,2));
            var opened=new List<string?>();
            IWaveIn Open()
            {
                opened.Add(current);
                return !ready ? throw new IOException("Not ready") : current=="speakers" ? speakers : headset;
            }
            var follow=new PlaybackCapture(()=>current,Open,TimeSpan.Zero);
            var now=TimeSpan.Zero;
            using var call=new Meeting(folder.FullName,null,()=>follow,captureTime:()=>now);
            void Play(Device device,int packets) { for(int i=0;i<packets;i++) { now+=TimeSpan.FromMilliseconds(100); device.Speak(); } }
            Play(speakers,10);
            follow.Check();
            check(opened.Count==1 && speakers.Started,"playback stays open while the device is unchanged");
            current="headset";
            ready=false;
            follow.Check();
            ready=true;
            now+=TimeSpan.FromMilliseconds(500);
            follow.Check();
            check(opened.Count==3 && speakers.Disposed && headset.Started,"playback moves to a new device once it is ready");
            Play(headset,10);
            speakers.Speak(); // A late packet in the previous format.
            headset.Unplug();
            check(call.Error==null && !call.MustStop,"an unplugged playback device does not end the recording");
            current=null;
            follow.Check();
            check(headset.Disposed,"an unplugged playback device is closed");
            current="speakers";
            follow.Check();
            Play(speakers,10);
            await call.Stop();
            check(call.Error==null,"a recording that changed device stops without an error");
            // Stop arrives while a new device is failing to start.
            PlaybackCapture? failing=null;
            string playing="first";
            var broken=new Device(Pcm) {Starting=()=>{ failing!.StopRecording(); throw new IOException("Not ready"); }};
            failing=new PlaybackCapture(()=>playing,()=>playing=="first" ? new Device(Pcm) : broken,TimeSpan.Zero);
            int stops=0;
            failing.RecordingStopped+=(_,_)=>stops++;
            failing.StartRecording();
            playing="second";
            failing.Check();
            check(stops==1,$"stopping while a device fails to start still finishes ({stops} stop events)");
            failing.Dispose();
            // A folder listing can report an old size while the file is open.
            var saved=folder.GetFiles("*.pcm").Single();
            saved.Refresh();
            double seconds=saved.Length/(double)Pcm.AverageBytesPerSecond;
            check(Math.Abs(seconds-3.5)<.06,$"audio from both devices is saved at its original time ({seconds:0.00} s)");
        }
        finally { folder.Delete(true); }
    }

    private static void CheckVoices(Action<bool,string> check)
    {
        static float[] Normal(float[] v) { float n=MathF.Sqrt(v.Sum(x=>x*x)); return v.Select(x=>x/n).ToArray(); }
        static float[] Voice(Random random) => Normal(Enumerable.Range(0,192).Select(_=>
            (float)(Math.Sqrt(-2*Math.Log(1-random.NextDouble()))*Math.Cos(2*Math.PI*random.NextDouble()))).ToArray());
        static float[] Near(Random random,float[] center,float similarity)
        {
            var other=Voice(random);
            float dot=other.Zip(center,(a,b)=>a*b).Sum();
            other=Normal(other.Select((x,i)=>x-dot*center[i]).ToArray());
            return Normal(center.Select((x,i)=>similarity*x+MathF.Sqrt(1-similarity*similarity)*other[i]).ToArray());
        }
        int Count(int people,int quiet,double noise,int limit,int seed)
        {
            var random=new Random(seed);
            var centers=Enumerable.Range(0,people).Select(_=>Voice(random)).ToArray();
            var who=Enumerable.Range(0,300).Select(w=>w%(people-quiet)).ToArray();
            for(int q=0;q<quiet;q++) who[30+q*40]=who[170+q*25]=people-quiet+q;
            var samples=who.Select((p,w)=>
            {
                double seconds=p>=people-quiet ? 4 : 7;
                bool noisy=p<people-quiet && random.NextDouble()<noise;
                return new SpeakerAnalysis.Sample(w*8,Near(random,centers[p],noisy ? .35f : .9f),seconds,[(w*8+1,w*8+1+seconds)]);
            }).ToList();
            return SpeakerAnalysis.Cluster(samples,limit,default).Select(t=>t.Label).Where(l=>l!="unknown").Distinct().Count();
        }
        check(Enumerable.Range(1,3).All(seed=>Count(14,4,0,14,seed)==14),"quiet people get a label when the limit leaves room");
        check(Enumerable.Range(1,3).All(seed=>Count(14,4,0,0,seed)==10),"Auto still needs sustained speech before adding a person");
        check(Enumerable.Range(1,3).All(seed=>Count(9,0,.15,14,seed)==9 && Count(2,0,.15,14,seed)==2),"a high limit never invents people");
        check(Enumerable.Range(1,3).All(seed=>Count(12,0,.3,12,seed)==12),"noisy fragments do not merge real people under a limit");
    }

    // Chooses every turn it is offered, or none.
    private sealed class Model(bool all) : HttpMessageHandler
    {
        internal readonly List<string> Inputs=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var root=body.RootElement;
            // Count generously so that the transcript needs several sections.
            if(request.RequestUri!.AbsolutePath=="/tokenize") return SummaryChecks.Tokens(root.GetProperty("content").GetString()!.Length/2+1);
            Inputs.Add(root.GetProperty("messages")[1].GetProperty("content").GetString()!);
            var schema=root.GetProperty("response_format").GetProperty("json_schema");
            object answer=new{};
            if(schema.GetProperty("name").GetString()=="meeting_section")
                answer=schema.GetProperty("schema").GetProperty("properties").EnumerateObject().ToDictionary(p=>p.Name,p=>(object)(
                    p.Value.TryGetProperty("items",out var items)
                        ? all ? items.GetProperty("enum").EnumerateArray().Take(p.Value.GetProperty("maxItems").GetInt32()).Select(x=>x.GetString()).ToArray() : []
                        : p.Value.GetProperty("enum")[0].GetString()!));
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new{choices=new[]{new{finish_reason="stop",
                message=new{content=JsonSerializer.Serialize(answer)}}}})};
        }
    }

    private static async Task<(string Draft,Model Model,string Note)> Write(Dictionary<int,string> lines,bool all=true,string third="Speaker 3",string fourth="Speaker 4")
    {
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".md");
        var model=new Model(all);
        using var client=new HttpClient(model){BaseAddress=new Uri("http://localhost/v1/")};
        var previous=Notes.PrivateClient.Value;
        Notes.PrivateClient.Value=client;
        try
        {
            string[] teams=["billing","search","mobile","storage"];
            await File.WriteAllTextAsync(file,"# Meeting · Monday\n"+Notes.Divider+string.Join("\n",Enumerable.Range(0,150).Select(i=>
                $"[{MainWindow.Clock(TimeSpan.FromSeconds(i*20))}] PC · {(i%12==2 ? third : i%12==3 ? fourth : "Speaker "+(i%12+1))}: "+(lines.GetValueOrDefault(i)??
                $"The {teams[i%4]} team walked through chart number {i} and compared the regional figures with the previous report in some detail."))));
            if(!await Notes.Summarize(file,LocalSummary.Downloads[0].Name,default,Notes.Template.Meeting)) throw new Exception("No draft");
            string note=await File.ReadAllTextAsync(file);
            return (note.Split(Notes.Divider)[0],model,note);
        }
        finally { Notes.PrivateClient.Value=previous; File.Delete(file); }
    }

    private static async Task CheckNotes(Action<bool,string> check)
    {
        var lines=new Dictionary<int,string>
        {
            [10]="We've decided to delay the launch.",
            [12]="Okay, let's go with option B for the pricing page.",
            [14]="We decided not to renew the contract.",
            [20]="Marcus, can you send the revised deck by Friday?",
            [21]="The search team is still waiting for the new index.",
            [30]="Sounds good. Yeah, I'll send the contract by Friday. Talk soon.",
            [32]="I'll take the pricing page and have it done tomorrow.",
            [40]="Someone needs to book the venue before the 26th.",
            [50]="I'll order the new badges for everybody today.",
            [51]="No, don't do that, facilities already did.",
            [54]="I'll draft the press statement. No later than Thursday.",
            [60]="I'm not comfortable losing the phone number on that form.",
        };
        var (draft,_,note)=await Write(lines);
        string Line(string text)=>draft.Split('\n').FirstOrDefault(l=>l.StartsWith("- ") && l.Contains(text))??"";
        check(draft.Contains("**agreed** · We've decided to delay the launch.") && draft.Contains("**agreed** · We decided not to renew the contract.") &&
            draft.Contains("**To confirm** · Okay, let's go with option B"),"a long meeting keeps several decisions from one section");
        check(Line("send the revised deck").Contains("**To confirm** · Marcus") && Line("send the revised deck").Contains("Owner: Marcus · Due: Friday") &&
            Line("send the contract").Contains("· Due: Friday") && Line("pricing page and have").Contains("Due: tomorrow") &&
            Line("book the venue").Contains("Owner: Unassigned · Due: the 26th") && Line("press statement")!="","a long meeting keeps several tasks with their owners and dates");
        check(!draft.Contains("new badges") && Line("phone number").Contains("**Concern**"),"a withdrawn promise is left out and a concern is kept");
        var tasks=new FollowUpList(note).Suggestions;
        check(tasks.Count>=4 && tasks.Any(t=>t.StartsWith("Marcus, can you send the revised deck")) && !tasks.Any(t=>t.Contains("To confirm")),
            "an accepted suggestion loses its marker");

        var named=await Write(lines,third:"Marcus");
        draft=named.Draft;
        check(Line("send the revised deck").Contains("Marcus, can you") && Line("send the revised deck").Contains("Owner: PC · Marcus ·") &&
            named.Model.Inputs.Count>0 && named.Model.Inputs.All(x=>!x.Contains("Marcus")),"a labelled name appears in the notes but never reaches the model");

        draft=(await Write(lines,all:false)).Draft;
        check(draft.Contains("**To confirm** · We've decided to delay the launch.") && draft.Contains("send the contract") && !draft.Contains("option B"),
            "explicit outcomes survive a model that selects nothing");
    }

    // Notes must not turn small talk into confirmed work or invent an owner.
    private static async Task CheckCaution(Action<bool,string> check)
    {
        var lines=new Dictionary<int,string>
        {
            [6]="Okay, I'll share my screen. Can everyone see it?",
            [8]="I'll check the chat in a second.",
            [16]="Thanks, can you send me the deck by Friday?",
            [18]="According to the plan we will freeze the schema Friday.",
            [22]="Remind me to ask Sam to send the invoice.",
            [28]="Ich will das Angebot prüfen und dann sehen wir weiter.",
            [34]="So we decided to drive up to Vermont and it was lovely.",
            [36]="Is the analyst position still open?",
            [44]="Can you please repeat that last number?",
            [46]="I'll also say the numbers look fine to me.",
            [48]="Okay, so I was looking at the dashboard yesterday.",
            [56]="We're not launching in Germany this quarter.",
            [58]="Hey Marcus, can you book the big room for Tuesday?",
            [70]="Good point. I'll update the pricing sheet. The rest can wait.",
            [72]="Could you draft the agenda for the offsite, Friday?",
        };
        var found=await Write(lines);
        string Line(string draft,string text)=>draft.Split('\n').FirstOrDefault(l=>l.StartsWith("- ") && l.Contains(text))??"";
        string In(string text)=>Line(found.Draft,text);
        var skipped=(await Write(lines,all:false)).Draft;
        var actions=found.Draft[found.Draft.IndexOf("## Action items",StringComparison.Ordinal)..];
        var wrong=new List<string>();
        void Want(bool ok,string what,string seen) { if(!ok) wrong.Add(what+" -> "+seen.Trim()); }
        Want(!actions.Contains("share my screen") && !actions.Contains("check the chat"),"sharing a screen or checking the chat is not a task",In("share my screen")+In("check the chat"));
        Want(In("send me the deck").Contains("Owner: Unassigned"),"Thanks is not an owner",In("send me the deck"));
        Want(!In("freeze the schema").Contains("Owner: According"),"According is not an owner",In("freeze the schema"));
        Want(!In("ask Sam to send").Contains("Owner: Sam"),"a reminder for the speaker does not belong to Sam",In("ask Sam to send"));
        Want(!actions.Contains("Owner: Ich"),"Ich is not an owner",Line(actions,"Angebot"));
        Want(!skipped.Contains("**agreed** · So we decided to drive"),"a decision the model skipped is not shown as agreed",Line(skipped,"Vermont")+skipped.Split("## Key")[0]);
        Want(!skipped.Contains("position still open"),"an ordinary question is not an open question",Line(skipped,"position"));
        Want(!actions.Contains("repeat that last number") && !actions.Contains("also say"),"conversation is not a task",Line(actions,"repeat that")+Line(actions,"also say"));
        Want(!found.Draft.Contains("** · Okay, so I was looking"),"a remark is not a decision",In("looking at the dashboard"));
        Want(found.Draft.Contains("**To confirm** · We're not launching"),"choosing not to launch is a decision","missing");
        Want(In("book the big room").Contains("Owner: Marcus ·"),"a greeting is not part of a name",In("book the big room"));
        Want(Line(skipped,"update the pricing sheet").Contains("**To confirm**"),"an undated promise inside a longer turn needs confirming",Line(skipped,"update the pricing sheet"));
        Want(!In("draft the agenda").Contains("Owner: Friday"),"Friday is not an owner",In("draft the agenda"));

        var twice=new Dictionary<int,string>
        {
            [3]="Priya, can you send me your numbers by Friday?",[9]="Marcus, can you send me your numbers by Friday?",
        };
        var both=(await Write(twice,third:"Marcus",fourth:"Priya")).Draft;
        Want(both.Contains("Priya, can you send me your numbers") && both.Contains("Marcus, can you send me your numbers"),
            "the same request to two labelled people is two tasks",Line(both,"send me your numbers"));
        check(wrong.Count==0,"notes keep small talk out and never invent an owner"+string.Concat(wrong.Select(w=>"\n   WRONG "+w)));
    }

    // Runs with the other window checks because WPF allows one app per process.
    internal static void CheckWindow()
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var folder=Directory.CreateTempSubdirectory("Closing-");
        try
        {
            var window=new MainWindow(true);
            var mic=new Device(Pcm);
            var call=new Meeting(folder.FullName,mic,null);
            for(int i=0;i<20;i++) mic.Speak();
            var bar=new MeetingIndicator(()=>{},()=>TimeSpan.FromSeconds(3)) {AnnotationsChanged=items=>{ _=call.SaveAnnotations(items); }};
            typeof(MainWindow).GetField("_meeting",flags)!.SetValue(window,call);
            typeof(MainWindow).GetField("_floating",flags)!.SetValue(window,bar);
            foreach(string text in new[]{"Check PC audio","PC audio lost","Check mic"})
            {
                bar.Warn(text);
                var content=(FrameworkElement)bar.Content;
                content.Measure(new(bar.Width,bar.Height));
                content.Arrange(new(0,0,bar.Width,bar.Height));
                content.UpdateLayout();
                bar.Stage.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
                double wanted=bar.Stage.DesiredSize.Width;
                double shown=bar.Stage.ActualWidth+bar.Stage.Margin.Left+bar.Stage.Margin.Right;
                if(bar.Stage.Text!=text || wanted<40 || wanted>shown+1)
                    throw new Exception($"The recorder cuts off \"{text}\" ({wanted:0} of {shown:0})");
            }
            bar.NoteInput.Text="Call the venue";
            window.HandleSessionEnding();
            if(Meeting.FindRecoverableSessions(folder.FullName) is not [var kept] ||
                !MeetingAnnotations.Recover(kept.Annotations).Contains("Call the venue"))
                throw new Exception("A note in progress was lost when Windows shut down");
        }
        finally { folder.Delete(true); }
    }

    internal static void CheckSettingsSearch(MainWindow window)
    {
        static IEnumerable<DependencyObject> Tree(DependencyObject item)
        {
            yield return item;
            foreach(var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>())
                foreach(var nested in Tree(child)) yield return nested;
        }
        var sections=new (System.Windows.Controls.Button Link,DependencyObject Panel)[]
        {
            (window.GoSpeechPanel,window.SpeechPanel),(window.GoShortcutsPanel,window.ShortcutsPanel),(window.GoDictationPanel,window.DictationPanel),
            (window.GoMeetingPanel,window.MeetingPanel),(window.GoAppearancePanel,window.AppearancePanel),(window.GoPrivacyPanel,window.PrivacyPanel),
            (window.GoGeneralPanel,window.GeneralPanel)
        };
        var style=window.FindResource("SettingInfo");
        int labels=0;
        foreach(var (link,panel) in sections)
            foreach(var setting in Tree(panel).OfType<System.Windows.Controls.ContentControl>().Where(x=>x.Style==style))
            {
                labels++;
                window.SettingsQuery.Text=(string)setting.Content;
                if(link.Visibility!=Visibility.Visible) throw new Exception("Settings search cannot find "+setting.Content);
            }
        if(labels<15) throw new Exception("Settings labels not found");
        // Words people used for the old groups, and words that appear on the new ones.
        foreach(var (words,link) in new (string[],System.Windows.Controls.Button)[]
        {
            (["shortcut","hotkey","keyboard"],window.GoShortcutsPanel),(["gpu","memory","microphone","recommend"],window.GoSpeechPanel),
            (["storage","folder","temporary audio","activity"],window.GoPrivacyPanel),(["speakers","summary"],window.GoMeetingPanel),
            (["theme","bar","position"],window.GoAppearancePanel),(["sign in","update","backup"],window.GoGeneralPanel)
        })
            foreach(var word in words)
            {
                window.SettingsQuery.Text=word;
                if(link.Visibility!=Visibility.Visible) throw new Exception($"Searching \"{word}\" does not lead to {link.Content}");
            }
        // The search box stays on screen inside a group and leads back to the list.
        window.SettingsQuery.Clear();
        window.OpenSettingsGroup(window.GoAppearancePanel);
        window.SettingsQuery.Text="shortcut";
        if(window.SettingsIndex.Visibility!=Visibility.Visible || window.AppearancePanel.Visibility==Visibility.Visible ||
            window.BackSettings.Visibility==Visibility.Visible || window.PageTitle.Text!="Settings")
            throw new Exception("Typing inside a group does not return to the list");
        window.SettingsQuery.Clear();
    }
}
