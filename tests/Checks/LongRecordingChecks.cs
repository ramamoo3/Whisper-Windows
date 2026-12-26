using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.Wave;
using WhisperWindows;

// Optional disk-backed soak test. Events carry actual 100 ms audio packets,
// but the clock advances without waiting for the endpoints or opening a mic.
internal static class LongRecordingChecks
{
    private sealed class Replay(WaveFormat format,byte[] packet) : IWaveIn
    {
        private readonly WaveInEventArgs data=new(packet,packet.Length);
        public WaveFormat WaveFormat {get;set;}=format;
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        private bool recording;
        public void StartRecording()=>recording=true;
        internal void Emit()
        {
            if(!recording) throw new InvalidOperationException("Replay source is stopped");
            DataAvailable?.Invoke(this,data);
        }
        public void StopRecording()
        {
            recording=false;
            RecordingStopped?.Invoke(this,new StoppedEventArgs());
        }
        public void Dispose()=>recording=false;
    }

    internal static async Task Run(Action<bool,string> check)
    {
        const int seconds=65*60+12;
        const int packetMs=100;
        const int packets=seconds*10;
        const long bytes=seconds*32000L;
        const int micGap=10_800;
        var dir=Directory.CreateTempSubdirectory("LongRecording-");
        try
        {
            var drive=new DriveInfo(Path.GetPathRoot(dir.FullName)!);
            if(drive.AvailableFreeSpace<2*bytes+512L*1024*1024)
                throw new IOException("Recording test needs space for two 125 MB tracks and a 512 MiB reserve");
            var watch=Stopwatch.StartNew();
            byte[] mono=new byte[3200];
            MemoryMarshal.Cast<byte,short>(mono.AsSpan()).Fill(1234);
            byte[] stereo=new byte[38400];
            MemoryMarshal.Cast<byte,float>(stereo.AsSpan()).Fill(.25f);
            var mic=new Replay(new WaveFormat(16000,16,1),mono);
            var pc=new Replay(WaveFormat.CreateIeeeFloatWaveFormat(48000,2),stereo);
            TimeSpan elapsed=TimeSpan.Zero;
            int pcPackets=0;
            using(var recording=new Meeting(dir.FullName,mic,()=>pc,template:1,voiceMode:2,captureTime:()=>elapsed,speakerLimit:2))
            {
                recording.PreserveAudio();
                var notes=new MeetingAnnotations();
                for(int i=0;i<packets;i++)
                {
                    elapsed=TimeSpan.FromMilliseconds((i+1)*packetMs);
                    if(i<micGap || i>=micGap+28) mic.Emit();
                    // First PC audio is delayed until 33.3 seconds. Alternating
                    // bursts and long silent gaps exercise repeated sparse seeks.
                    if(i>=333 && (i%300<30 || i==333 || i>=packets-10))
                    {
                        pc.Emit();
                        pcPackets++;
                    }
                    if(i==150)
                    {
                        notes.Mark(elapsed);
                        await recording.SaveAnnotations(notes.Snapshot());
                    }
                    if(i==36_009)
                    {
                        notes.Add(elapsed,"After one hour");
                        await recording.SaveAnnotations(notes.Snapshot());
                    }
                    if(recording.Error!=null) throw new IOException(recording.Error);
                }
                await recording.Stop();
                check(recording.Error==null && recording.Elapsed.TotalSeconds==seconds &&
                    MainWindow.AtCutoff(60,recording.Elapsed) && !MainWindow.AtCutoff(90,recording.Elapsed),
                    "65-minute dual-source capture retains elapsed time and cutoff boundaries");
            }
            var saved=Meeting.FindRecoverableSessions(dir.FullName).Single();
            check(saved.Template==1 && saved.VoiceMode==2 && saved.SpeakerLimit==2 && saved.Tracks.Length==2 &&
                saved.Tracks[0].Label=="Mic" && saved.Tracks[1].Label=="PC" && saved.EstimatedDuration.TotalSeconds==seconds,
                "recover both audio sources in order with the same recording duration");
            check(saved.Tracks.All(t=>new FileInfo(t.PcmPath).Length==bytes &&
                t.SampleRate==16000 && t.Channels==1 && t.BitsPerSample==16),
                "both on-disk tracks use 16 kHz mono and end on the same sample");
            static short Sample(FileStream stream,int packet,int offset=0)
            {
                stream.Position=packet*3200L+offset*2;
                Span<byte> two=stackalloc byte[2];
                stream.ReadExactly(two);
                return BinaryPrimitives.ReadInt16LittleEndian(two);
            }
            using(var f=File.OpenRead(saved.Tracks[0].PcmPath))
                check(Sample(f,0)==1234 && Sample(f,micGap-1,1599)==1234 &&
                    Sample(f,micGap)==0 && Sample(f,micGap+27,1599)==0 && Sample(f,micGap+28)==1234 &&
                    Sample(f,packets-1,1599)==1234,"mic gap is silent without shifting later audio");
            using(var f=File.OpenRead(saved.Tracks[1].PcmPath))
                check(Sample(f,0)==0 && Sample(f,332,1599)==0 && Sample(f,333)==8192 &&
                    Sample(f,334)==0 && Sample(f,35_999,1599)==0 && Sample(f,36_000)==8192 &&
                    Sample(f,36_029,1599)==8192 && Sample(f,36_030)==0 && Sample(f,packets-1,1599)==8192,
                    "PC onset and silence stay sample-aligned past the one-hour mark");
            bool failed=false;
            using(var busy=File.Open(saved.Tracks[1].PcmPath,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                try { using var attempt=new Meeting(saved); attempt.PreserveAudio(); }
                catch(IOException) { failed=true; }
            }
            check(failed && saved.Tracks.All(t=>File.Exists(t.PcmPath) && File.Exists(t.MetaPath)),
                "a busy second recovery file leaves both recordings and checkpoints available for retry");
            using(var retry=new Meeting(Meeting.FindRecoverableSessions(dir.FullName).Single()))
                check(retry.SpeakerLimit==2 && retry.Elapsed==elapsed && retry.RecoveredNotes.Contains("[00:00:15] Bookmark") &&
                    retry.RecoveredNotes.Contains("[01:00:01] After one hour"),"successful retry restores both annotations across the hour");
            check(!dir.EnumerateFileSystemInfos().Any(),"successful recovery clears both audio and sidecar pairs");
            Console.WriteLine($"Replayed {seconds}s in {watch.Elapsed.TotalSeconds:F2}s. {packets-28} mic packets, {pcPackets} PC packets. {2*bytes:N0} logical PCM bytes.");
        }
        finally
        {
            foreach(var session in Meeting.FindRecoverableSessions(dir.FullName)) Meeting.DiscardRecovery(session);
            dir.Delete();
        }
    }
}
