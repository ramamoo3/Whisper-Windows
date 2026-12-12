using WhisperWindows;
using Whisper.net;
using Whisper.net.LibraryLoader;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

static void Check(bool ok,string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var integrated = new SpeechDevice("i","Integrated",0,false,16000000000,"Vulkan0");
var dedicated = new SpeechDevice("d","Dedicated",1,true,8000000000,"Vulkan1");
SpeechDevice[] hybrid = [SpeechDevice.Auto, integrated, dedicated, SpeechDevice.Cpu];
Check(SpeechDevice.Candidates(hybrid,"auto").SequenceEqual([dedicated,integrated,SpeechDevice.Cpu]),
    "dedicated GPU ahead of integrated even when integrated is device zero");
Check(SpeechDevice.Candidates(hybrid,"i").First() == integrated,"manual integrated GPU override");
Check(SpeechDevice.Candidates(hybrid,"cpu").Single() == SpeechDevice.Cpu,"manual CPU override");
Check(SpeechDevice.Candidates([integrated],"missing").First() == integrated,"missing saved GPU");
Check(SpeechDevice.Candidates([],"auto").Single() == SpeechDevice.Cpu,"no GPU available");
var legacy = new MainWindow.UserSettings { TriggerVirtualKey = 0x78 };
legacy.UpgradeShortcuts();
Check(legacy.Shortcut == DictationShortcut.Default && legacy.MeetingShortcut == DictationShortcut.MeetingDefault,
    "upgrade old F9 default to separate period and comma shortcuts");
legacy.TriggerVirtualKey = 0x78;
legacy.UpgradeShortcuts();
Check(legacy.Shortcut.Key == 0x78,"explicit F9 choice survives later launches");
var custom = new MainWindow.UserSettings { TriggerVirtualKey = 0x47, TriggerModifiers = ShortcutModifiers.Alt };
custom.UpgradeShortcuts();
Check(custom.Shortcut == new DictationShortcut(0x47,ShortcutModifiers.Alt),"preserve custom shortcuts");

Check(Notes.Clean("Um, let's meet Tuesday, I mean Wednesday.") == "let's meet Wednesday.","correction");
Check(Notes.Clean("The museum has aluminum.") == "The museum has aluminum.","word boundaries");
var emptyActions = """{"attendees":[],"summary":["Plan"],"action_items":[]}""";
var evidence = Notes.Format(emptyActions,"Mic: I will send the report Friday.\nPC: I will send the report Friday.");
Check(evidence.Contains("Possible commitments") && evidence.Split("Friday").Length == 2,"missing action review and deduplication");
Check(Notes.Format(emptyActions,"No tasks today.").EndsWith("- Not stated"),"no invented actions");
var note = "# Meeting\nMy notes: budget approved.\n"+Notes.Divider+"[00:00:01] Mic: Hello.";
var draft = Notes.WithDraft(note,"First draft");
var revised = Notes.WithDraft(draft,"New draft");
Check(revised.Contains("budget approved") && revised.EndsWith(note[note.IndexOf(Notes.Divider)..])
    && !revised.Contains("First draft") && revised.Contains("New draft"),"regenerate without losing notes or duplicating unchanged draft");
Check(Notes.WithDraft(draft.Replace("First draft","My corrections"),"Revision").Contains("My corrections"),
    "edited summary survives regeneration");
var input = string.Concat(Enumerable.Repeat("One meeting line.\n",4000));
var seen = "";
await Notes.Reduce(input,(s,final) => {
    if (!final) seen += s;
    return Task.FromResult("short");
});
Check(seen == input,"long input coverage");
var folder = Path.GetFullPath(".local-build/checks");
Directory.CreateDirectory(folder);
var file = Path.Combine(folder,"test.md");
for(int i=0;i<100;i++)
{
    using var session = new Meeting(folder,new Fake(new WaveFormat(16000,16,1),new byte[3200]),null);
    await session.Stop();
}
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"100 capture cycles cleaned up");
var broken = new Meeting(folder, new Fake(new WaveFormat(16000,16,1),new byte[1600],true),
    () => new Fake(new WaveFormat(16000,16,1),new byte[1600]));
await broken.Stop();
Check(Directory.EnumerateFiles(folder,"*.pcm").Count() == 2,"both tracks present until processing ends");
try
{
    broken.Dispose();
    throw new Exception("Expected simulated device failure");
}
catch (IOException ex) when (ex.InnerException is InvalidOperationException) { }
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"both tracks deleted after device disposal error");
if (args.Length < 3) return;
Check(await ModelFile.Speech.Single(m=>m.Name==Path.GetFileName(args[0])).Valid(args[0],default),"Whisper checksum");
Check(await ModelFile.Voices.Valid(args[1],default),"speaker checksum");
using var audio = new AudioFileReader(args[2]);
var mic = new WdlResamplingSampleProvider(audio,16000).ToWaveProvider16();
byte[] Read(IWaveProvider wave)
{
    var data = new byte[wave.WaveFormat.AverageBytesPerSecond*15];
    return data[..wave.Read(data,0,data.Length)];
}
var bytes = Read(mic);
// Repeat after the old three-minute cutoff, with silence in between.
var delayed = new byte[7*28*32000+bytes.Length];
bytes.CopyTo(delayed,0);
bytes.CopyTo(delayed,delayed.Length-bytes.Length);
audio.Position=0;
var pc = new WdlResamplingSampleProvider(audio,48000).ToStereo().ToWaveProvider();
var stereo = Read(pc);
RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
using var factory = WhisperFactory.FromPath(args[0]);
File.WriteAllText(file,"# Meeting\n"+Notes.Divider);
using (var session = new Meeting(folder,new Fake(mic.WaveFormat,delayed),()=>new Fake(pc.WaveFormat,stereo)))
{
    await session.Stop();
    await session.Transcribe(factory,args[1],file,new Progress<string>(),default);
}
var result = File.ReadAllText(file);
Console.WriteLine(result);
Check(result.Contains("[00:03:16] Mic · Speaker 1"), "same voice after 196 seconds");
Check(result.Contains("Mic · Speaker 1") && result.Contains("PC · Speaker 1") && result.Contains("Friday"),"dual audio transcription and voice extraction");
Check(!Directory.EnumerateFiles(folder,"*.pcm").Any(),"audio released");
if (args.Length > 3)
{
    await Notes.Summarize(file,args[3],default);
    var summary = File.ReadAllText(file);
    Console.WriteLine(summary);
    Check(summary.Split("## Action items")[1].Split(Notes.Divider)[0].Contains("Friday"),"deadline in action items");
    Check(summary.Contains("## Summary") && summary.EndsWith(result[result.IndexOf(Notes.Divider)..]),"local summary and preserved transcript");
}

sealed class Fake(WaveFormat format,byte[] data,bool failOnDispose=false) : IWaveIn
{
    public WaveFormat WaveFormat {get;set;} = format;
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    public void StartRecording() => DataAvailable?.Invoke(this,new WaveInEventArgs(data,data.Length));
    public void StopRecording() => RecordingStopped?.Invoke(this,new StoppedEventArgs());
    public void Dispose() { if (failOnDispose) throw new InvalidOperationException("Simulated device error"); }
}
