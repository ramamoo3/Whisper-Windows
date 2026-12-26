using NAudio.Wave;
using WhisperWindows;

internal static class RecordingIntegrityChecks
{
    internal static async Task Run(Action<bool,string> check)
    {
        var folder=Directory.CreateTempSubdirectory("WhisperIntegrity-");
        string note=Path.Combine(folder.FullName,"note.md");
        string import=Path.Combine(folder.FullName,"input.wav");
        var silent=new byte[3200];
        var signal=new byte[96000];
        signal[^2]=1; // near-silent, after the first buffer
        var format=new WaveFormat(16000,16,1);
        var personal=new MeetingAnnotations();
        personal.Add(TimeSpan.FromSeconds(1),"Private follow-up");
        string header="# Meeting\n"+personal.Markdown()+Notes.Divider+"\n";
        Meeting.RecoverySession[] Recoverable()=>Meeting.FindRecoverableSessions(folder.FullName);
        try
        {
            bool rejected=false;
            try { using var unsupported=new Meeting(folder.FullName,new Fake(new WaveFormat(48000,24,2),silent),null); }
            catch(NotSupportedException ex) { rejected=ex.Message.Contains("Mic"); }
            check(rejected && !folder.EnumerateFiles().Any(),"reject unsupported bit depth before capture without leaving metadata");
            using(var badFrame=new Meeting(folder.FullName,new Fake(format,new byte[3]),null))
            {
                await badFrame.Stop();
                check(badFrame.Error?.Contains("incomplete audio frame")==true,"a malformed device packet reports a recording error");
            }

            File.WriteAllText(note,header);
            using(var quiet=new Meeting(folder.FullName,new Fake(format,silent),null))
            {
                await quiet.Stop();
                check(quiet.CheckTranscript(note,true,default)?.Contains("No audio signal")==true &&
                    File.ReadAllText(note)==header,"a silent recording keeps annotations and never claims a transcript");
            }
            check(!folder.EnumerateFiles("*.pcm*").Any(),"digital silence does not leave recovery audio");

            using(var failed=new Meeting(folder.FullName,new Fake(format,signal),null))
            {
                await failed.SaveAnnotations(personal.Snapshot());
                await failed.Stop();
                check(failed.CheckTranscript(note,true,default)?.Contains("recovery")==true,
                    "empty recognition preserves a quiet nonzero recording even when VAD missed speech");
            }
            var session=Recoverable().Single();
            using(var retry=new Meeting(session))
            {
                File.WriteAllText(note,header+"[00:00:02] Mic · Speaker 1: …\n");
                check(retry.CheckTranscript(note,true,default)!=null && retry.RecoveredNotes==personal.Markdown(),
                    "speaker and timestamp digits do not disguise empty recognition during recovery");
            }
            using(var retry=new Meeting(Recoverable().Single()))
            {
                File.WriteAllText(note,header+"[00:00:02] Mic · Speaker 1: Yes.\n");
                check(retry.CheckTranscript(note,true,default)==null,"a valid single-word answer permits cleanup");
            }
            check(!Recoverable().Any(),"successful recovery cleans up the retained audio");

            using(var both=new Meeting(folder.FullName,new Fake(format,signal),()=>new Fake(format,signal)))
            {
                await both.Stop();
                both.MarkSpeechDetected("Mic");
                check(both.CheckTranscript(note,true,default)==null,"an idle playback source needs no transcript");
                both.MarkSpeechDetected("PC");
                check(both.CheckTranscript(note,true,default)?.Contains("Partial transcript")==true,
                    "failed playback recognition cannot hide behind a valid microphone row");
            }
            var partial=Recoverable().Single();
            check(partial.Tracks.Length==2,"a partial transcript keeps both source tracks for retry");
            Meeting.DiscardRecovery(partial);

            using(var writer=new WaveFileWriter(import,format)) writer.Write(signal,0,signal.Length);
            var original=File.ReadAllBytes(import);
            var preferences=new MainWindow.UserSettings();
            preferences.SetSpeakerLimit((int)Notes.Template.Podcast,2);
            var plan=MainWindow.CapturePlan.Choose(false,preferences,(int)Notes.Template.Podcast,"");
            using(var file=plan.OpenImport(import))
            {
                check(file.SpeakerLimit==2,"production import inherits the limit of the active preset");
                check(file.CheckTranscript(note,true,default)?.Contains("original file is unchanged")==true,
                    "an import requires actual words from File");
                File.AppendAllText(note,"[00:00:03] File: Sí.\n");
                check(file.CheckTranscript(note,true,default)==null,"imported words can be saved");
            }
            check(original.SequenceEqual(File.ReadAllBytes(import)),"empty import result leaves original audio intact");
        }
        finally
        {
            foreach(var session in Recoverable()) Meeting.DiscardRecovery(session);
            File.Delete(note);
            File.Delete(import);
            folder.Delete();
        }
    }
}
