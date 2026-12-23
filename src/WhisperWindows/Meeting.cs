using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WhisperWindows;

internal sealed class Meeting : IDisposable
{
    internal static readonly WaveFormat StorageFormat = new(16000, 16, 1);

    internal sealed record TrackMeta(string SessionId, string Label, int SampleRate, int Channels, int BitsPerSample, DateTime StartedUtc, int Template, int VoiceMode);

    internal sealed record RecoveryTrack(string Label, string PcmPath, string MetaPath, int SampleRate, int Channels, int BitsPerSample);

    internal sealed record RecoverySession(string SessionId, DateTime StartedUtc, int Template, int VoiceMode, RecoveryTrack[] Tracks)
    {
        internal TimeSpan EstimatedDuration => Tracks.Length == 0 ? TimeSpan.Zero : Tracks.Max(t =>
        {
            long bytes = File.Exists(t.PcmPath) ? new FileInfo(t.PcmPath).Length : 0;
            double bps = t.SampleRate * (double)t.Channels * (t.BitsPerSample / 8.0);
            return bps > 0 ? TimeSpan.FromSeconds(bytes / bps) : TimeSpan.Zero;
        });
    }

    private readonly Stopwatch clock = new();
    private readonly List<Track> tracks = [];
    private readonly WaveStream? imported;
    private readonly TimeSpan? recoveredDuration;
    public TimeSpan Elapsed => imported?.TotalTime ?? recoveredDuration ?? clock.Elapsed;
    internal bool SilentMic => tracks.Count>0 && tracks[0].Label=="Mic" && tracks[0].Silent;
    internal IOException? CloseError { get; private set; }

    internal void PreserveAudio()
    {
        foreach (var track in tracks) track.KeepAudio = true;
    }

    // Meter just the existing input buffers. A silent loopback may stop delivering callbacks.
    internal bool MeterEnabled
    {
        get=>tracks.Count>0 && tracks[0].MeterEnabled;
        set { foreach(var track in tracks) track.MeterEnabled=value; }
    }
    internal float Level
    {
        get
        {
            float level=0;
            foreach(var track in tracks) level=Math.Max(level,track.Level);
            return level;
        }
    }

    internal static float Peak(ReadOnlySpan<byte> buffer,WaveFormat format)
    {
        bool pcm=format.Encoding==WaveFormatEncoding.Pcm && format.BitsPerSample==16;
        if(!pcm && (format.BitsPerSample!=32 || format.Encoding!=WaveFormatEncoding.IeeeFloat &&
            !(format is WaveFormatExtensible ext && ext.SubFormat==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT))) return 0;
        int size=pcm?2:4;
        if(format.BlockAlign<size*format.Channels || format.BlockAlign<=0) return 0;
        int frames=buffer.Length/format.BlockAlign;
        float peak=0;
        for(int frame=0;frame<frames;frame+=Math.Max(1,frames/96))
        for(int ch=0;ch<format.Channels;ch++)
        {
            var sample=buffer[(frame*format.BlockAlign+ch*size)..];
            float v=pcm?BitConverter.ToInt16(sample)/32768f:BitConverter.ToSingle(sample);
            if(float.IsFinite(v)) peak=Math.Max(peak,Math.Abs(v));
        }
        return Math.Min(1,MathF.Sqrt(peak*2));
    }

    public Meeting(string file)
    {
        LocalSummary.CheckPath(file, allowCloud: true);
        if (!File.Exists(file))
            throw new IOException("Choose an existing local audio file.");
        imported=Path.GetExtension(file).Equals(".wav",StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(file) : new MediaFoundationReader(file);
        if(imported.Length==0) { imported.Dispose(); throw new InvalidDataException("This audio file is empty."); }
    }
    private ISampleProvider ReadSource(int index)
    {
        if(imported==null) return tracks[index].Read();
        imported.Position=0;
        return Mono(imported.ToSampleProvider(),imported.WaveFormat);
    }

    internal void EnableCaptions(bool enabled)
    {
        foreach(var track in tracks)
            track.Live=enabled ? new CaptionAudio(track.Format, clock) : null;
    }

    internal float[] CaptionChunk()
    {
        var mix=new float[16000*6];
        int size=0;
        foreach(var track in tracks)
            if(track.Live is { } live) size=Math.Max(size,live.Mix(mix));
        return size==mix.Length ? mix : mix[..size];
    }

    private sealed class DownmixMonoProvider(ISampleProvider source) : ISampleProvider
    {
        private readonly int channels = source.WaveFormat.Channels;
        private float[] scratch = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            int needed = checked(count * channels);
            if (scratch.Length < needed) scratch = new float[needed];
            int read = source.Read(scratch, 0, needed);
            int frames = read / channels;
            float inv = 1f / channels;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                int baseIdx = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    float s = scratch[baseIdx + c];
                    if (float.IsFinite(s)) sum += s;
                }
                buffer[offset + f] = Math.Clamp(sum * inv, -1f, 1f);
            }
            return frames;
        }
    }

    internal static ISampleProvider Mono(ISampleProvider source,WaveFormat format)
    {
        if(format.Channels==2) source=source.ToMono();
        else if(format.Channels>2) source=new DownmixMonoProvider(source);
        return format.SampleRate==16000 ? source : new WdlResamplingSampleProvider(source,16000);
    }

    internal static (float[] Samples,int OffsetSamples) TrimSilence(float[] audio,int length,float threshold=0.002f,int padSamples=3200)
    {
        int count=Math.Clamp(length,0,audio.Length);
        if(count==0 || !audio.AsSpan(0,count).ContainsAnyExceptInRange(-threshold,threshold)) return ([],0);
        int first=0;
        while(first<count && (!float.IsFinite(audio[first]) || MathF.Abs(audio[first])<=threshold)) first++;
        if(first==count) return ([],0);
        int last=count-1;
        while(last>first && (!float.IsFinite(audio[last]) || MathF.Abs(audio[last])<=threshold)) last--;
        int start=Math.Max(0,first-padSamples);
        int end=Math.Min(count,last+1+padSamples);
        if(start==0 && end==audio.Length) return (audio,0);
        return (audio[start..end],start);
    }

    internal static int FindQuietSplit(float[] audio,int length,int minSamples=16000*22,int maxSamples=16000*29+8000)
    {
        int limit=Math.Min(length,Math.Min(audio.Length,maxSamples));
        if(limit<=minSamples) return Math.Min(length,audio.Length);
        const int window=640,step=160;
        if(limit-minSamples<window) return limit;
        double bestEnergy=double.MaxValue;
        int bestSplit=limit;
        for(int pos=minSamples;pos+window<=limit;pos+=step)
        {
            double energy=0;
            for(int k=0;k<window;k++)
            {
                float s=audio[pos+k];
                energy+=s*s;
            }
            if(energy<=bestEnergy)
            {
                bestEnergy=energy;
                bestSplit=pos+window/2;
            }
        }
        return bestSplit;
    }
    public string? Error => tracks.Select(t => t.Error).FirstOrDefault(e => e != null);

    public Meeting(string folder,int? device,bool playback,int template=0,int voiceMode=0) : this(folder,
        device is int index ? new WaveInEvent { DeviceNumber = index, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 } : null,
        playback ? () => new WasapiLoopbackCapture() : null, template, voiceMode) { }

    internal Meeting(string folder,IWaveIn? mic,Func<IWaveIn>? playback,int template=0,int voiceMode=0)
    {
        try
        {
            if (mic == null && playback == null) throw new ArgumentException("Choose a meeting audio source.");
            string sessionId = Guid.NewGuid().ToString("N");
            DateTime startedUtc = DateTime.UtcNow;
            if (mic != null) tracks.Add(new Track(folder, "Mic", mic, clock, sessionId, startedUtc, template, voiceMode));
            if (playback != null) tracks.Add(new Track(folder, "PC", playback(), clock, sessionId, startedUtc, template, voiceMode));
            clock.Start();
            foreach (var track in tracks) track.Start();
        }
        catch { Dispose(); throw; }
    }

    internal Meeting(RecoverySession session)
    {
        try
        {
            recoveredDuration = session.EstimatedDuration;
            foreach (var rt in session.Tracks)
                tracks.Add(Track.FromRecovery(rt, clock));
        }
        catch { Dispose(); throw; }
    }

    internal static RecoverySession[] FindRecoverableSessions(string tempFolder)
    {
        if (!Directory.Exists(tempFolder)) return [];
        var grouped = new Dictionary<string, (DateTime StartedUtc, int Template, int VoiceMode, List<RecoveryTrack> Tracks)>(StringComparer.Ordinal);
        foreach (var metaPath in Directory.EnumerateFiles(tempFolder, "*.pcm.meta.json"))
        {
            try
            {
                LocalSummary.CheckPath(metaPath);
                var meta = JsonSerializer.Deserialize<TrackMeta>(File.ReadAllText(metaPath));
                if (meta is null || string.IsNullOrWhiteSpace(meta.SessionId) || string.IsNullOrWhiteSpace(meta.Label) ||
                    meta.SampleRate is < 8000 or > 192000 || meta.Channels is < 1 or > 8 || meta.BitsPerSample is not (16 or 32))
                    continue;
                var pcmPath = metaPath[..^".meta.json".Length];
                LocalSummary.CheckPath(pcmPath);
                var info = new FileInfo(pcmPath);
                if (!info.Exists || info.Length == 0) continue;
                if (!grouped.TryGetValue(meta.SessionId, out var entry))
                    grouped[meta.SessionId] = entry = (meta.StartedUtc, meta.Template, meta.VoiceMode, []);
                entry.Tracks.Add(new RecoveryTrack(meta.Label, pcmPath, metaPath, meta.SampleRate, meta.Channels, meta.BitsPerSample));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return grouped
            .Where(kv => kv.Value.Tracks.Count > 0)
            .OrderBy(kv => kv.Value.StartedUtc)
            .Select(kv => new RecoverySession(kv.Key, kv.Value.StartedUtc, kv.Value.Template, kv.Value.VoiceMode,
                kv.Value.Tracks.OrderBy(t => t.Label == "Mic" ? 0 : 1).ToArray()))
            .ToArray();
    }

    internal static void DiscardRecovery(RecoverySession session)
    {
        foreach (var rt in session.Tracks)
        {
            try { if (File.Exists(rt.PcmPath)) File.Delete(rt.PcmPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { if (File.Exists(rt.MetaPath)) File.Delete(rt.MetaPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public async Task Stop()
    {
        await Task.WhenAll(tracks.Select(t => t.Stop()));
        clock.Stop();
    }

    internal sealed record Speakers(string[] Names,List<SpeakerAnalysis.Turn>?[] Turns,bool Unavailable);

    internal Speakers AnalyzeSpeakers(string? voicePath,IProgress<string> progress,CancellationToken token,
        int limit,CancellationToken skip,bool detailed)
    {
        var names=imported==null ? tracks.Select(t=>t.Label).ToArray() : new[]{"File"};
        var turns=new List<SpeakerAnalysis.Turn>?[names.Length];
        bool labelsUnavailable=false;
        if (voicePath!=null)
        {
            try
            {
                using var analysisToken=CancellationTokenSource.CreateLinkedTokenSource(token,skip);
                var segmentation=Path.Combine(Path.GetDirectoryName(voicePath)!,ModelFile.Segmentation.Name);
                if (!File.Exists(voicePath) || !File.Exists(segmentation)) throw new FileNotFoundException("Missing speaker model.");
                analysisToken.Token.ThrowIfCancellationRequested();
                using var analysis=new SpeakerAnalysis(voicePath,segmentation);
                for (int i=0;i<names.Length;i++)
                {
                    var label=names[i];
                    progress.Report($"Finding speakers · {label}…");
                    turns[i]=analysis.Analyze(ReadSource(i),limit,seconds=>
                        progress.Report($"Finding speakers · {label} · {Math.Min(100,seconds*100/Math.Max(1,Elapsed.TotalSeconds)):0}%"),analysisToken.Token,detailed);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !token.IsCancellationRequested)
            {
                Array.Clear(turns);
                labelsUnavailable=true;
            }
        }
        token.ThrowIfCancellationRequested();
        return new(names,turns,labelsUnavailable);
    }

    internal async Task<bool> RunQwen(string weights,string? runtime,string language,LocalSummary.ServerOptions options,
        string vadPath,Speakers speakers,string path,IProgress<string> progress,CancellationToken token,
        TextRules? rules,int cleanup,Action<string>? detected=null)
    {
        await MeetingBundle.Qwen.Verify(weights,token);
        using(var vad=new SpeechChunks(vadPath))
        {
            bool speech=Enumerable.Range(0,speakers.Names.Length)
                .Any(i=>vad.Read(ReadSource(i),token).Any(chunk=>chunk.Audio.Length>0));
            if(!speech) return speakers.Unavailable;
        }
        // A failed GPU attempt may already have decoded several chunks.
        // Publish only a complete attempt, preserving the original header.
        var header=await File.ReadAllBytesAsync(path,token);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await LocalSummary.WithServer(runtime,server=>LocalSummary.Host(server,
                Path.Combine(weights,MeetingBundle.AsrModel.Name),Path.Combine(weights,MeetingBundle.Projector.Name),false,
                async (client,alias,cpu)=>{
                    await File.WriteAllBytesAsync(temp,header,token);
                    await RunRecognition(()=>new Qwen3AsrRecognizer(client,alias,language,cpu,detected),
                        vadPath,speakers,temp,progress,token,rules,cleanup);
                },token,options),token);
            var current=await File.ReadAllBytesAsync(path,token);
            if(!header.SequenceEqual(current))
                throw new IOException("The meeting changed during transcription. Your edits were kept. Retry the import.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
            return speakers.Unavailable;
        }
        finally { File.Delete(temp); }
    }

    // A timestamp-free recognizer must hear separate audio to assign separate
    // speakers. Only split on a gap between consecutive, distinct voices.
    internal static IEnumerable<SpeechChunk> SpeakerSlices(IEnumerable<SpeechChunk> chunks,List<SpeakerAnalysis.Turn>? turns)
    {
        int cursor=0;
        foreach(var chunk in chunks)
        {
            int begin=0;
            if(turns!=null && chunk.Audio.Length>0)
            {
                while(cursor<turns.Count && turns[cursor].End<=chunk.Offset) cursor++;
                for(int i=cursor;i+1<turns.Count;i++)
                {
                    var a=turns[i];
                    var b=turns[i+1];
                    if(b.Start>=chunk.Offset+chunk.Audio.Length/(double)SpeechChunk.Rate) break;
                    if(a.Label==b.Label || b.Start-a.End<.28 || !a.Label.StartsWith("Speaker ") ||
                        !b.Label.StartsWith("Speaker ")) continue;
                    int cut=(int)(Math.Round((a.End+b.Start)*SpeechChunk.Rate/2)-chunk.Start);
                    if(cut-begin<8000 || chunk.Audio.Length-cut<8000) continue;
                    yield return new(chunk.Start+begin,chunk.Audio[begin..cut],begin==0 && chunk.Overlap,chunk.Start+cut);
                    begin=cut;
                }
            }
            yield return begin==0 ? chunk : new(chunk.Start+begin,chunk.Audio[begin..],false,chunk.Next);
        }
    }

    internal async Task<bool> RunRecognition(Func<ISpeechRecognizer> create,string vadPath,Speakers speakers,
        string path,IProgress<string> progress,CancellationToken token,TextRules? rules,int cleanup)
    {
        token.ThrowIfCancellationRequested();
        using var recognizer=create();
        return await Recognize(recognizer,vadPath,speakers,path,progress,token,rules,cleanup);
    }

    internal async Task<bool> Recognize(ISpeechRecognizer recognizer,string vadPath,Speakers speakers,string path,
        IProgress<string> progress,CancellationToken token,TextRules? rules,int cleanup)
    {
        var (names,turns,labelsUnavailable)=speakers;
        token.ThrowIfCancellationRequested();
        progress.Report("Transcribing…");
        using var vad=new SpeechChunks(vadPath);
        await using var output=new StreamWriter(path,append:true);
        var tracks=Enumerable.Range(0,names.Length).Select(i=>{
            var chunks=vad.Read(ReadSource(i),token,recognizer.PreserveShortContext);
            return (recognizer.CoarseTiming ? SpeakerSlices(chunks,turns[i]) : chunks).GetEnumerator();
        }).ToArray();
        var rows=new List<(double Time,string Text)>();
        var next=new long[names.Length];
        var tails=new string[names.Length];
        var repeats=new (string Key,string Label,double End,int Count)[names.Length];
        try
        {
            while(next.Min()!=long.MaxValue)
            {
                token.ThrowIfCancellationRequested();
                int i=Array.IndexOf(next,next.Min());
                if(!tracks[i].MoveNext()) next[i]=long.MaxValue;
                else
                {
                    var chunk=tracks[i].Current;
                    double replay=(next[i]+SpeechChunk.Rate-chunk.Start)/(double)SpeechChunk.Rate;
                    next[i]=chunk.Next;
                    if(chunk.Audio.Length>0)
                    {
                        var segments=await recognizer.Decode(chunk.Audio,token);
                        var parts=segments.SelectMany(s=>Attribute(s,turns[i],chunk.Offset)
                            .Select(p=>(p.Start,p.Label,p.Text,End:chunk.Offset+s.End)));
                        // Only compare text that falls inside the one-second replay.
                        // A later repetition elsewhere in the same turn is legitimate.
                        int skip=chunk.Overlap ? SharedWords(tails[i]??"",OverlapText(segments,0,replay)) : 0;
                        double cut=(chunk.Next-chunk.Start)/(double)SpeechChunk.Rate;
                        tails[i]=OverlapText(segments,cut,cut+1);
                        foreach(var part in parts)
                        {
                            string text=part.Text;
                            if(skip>0)
                            {
                                var words=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                                text=string.Join(" ",words.Skip(skip));
                                skip=Math.Max(0,skip-words.Length);
                            }
                            if(text.Length==0) continue;
                            // Suppress Whisper loops only within consecutive turns
                            // of the same speaker, after removing the replay prefix.
                            if(recognizer is WhisperSpeech)
                            {
                                text=TextRules.CollapseRepeatedSentences(text);
                                var key=TextRules.NormalizeRepeatKey(text);
                                var last=repeats[i];
                                int count=last.Key==key && last.Label==part.Label && part.Start-last.End<=2
                                    ? last.Count+1 : 1;
                                repeats[i]=(key,part.Label,part.End,count);
                                if(count>1 && TextRules.IsRepeatedLoop(key,count)) continue;
                            }
                            var speech=TextRules.Cleanup(text,cleanup);
                            if(cleanup!=0 && !TranscriptClipboard.HasWords(speech)) continue;
                            if(rules!=null) speech=rules.Correct(speech);
                            var time=TimeSpan.FromSeconds(Math.Max(0,part.Start));
                            rows.Add((part.Start,$"[{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}] {names[i]}{part.Label}: {speech}"));
                        }
                    }
                    else tails[i]="";
                }
                // Tracks may have different silence boundaries. Flush only settled rows.
                double through=next.Min()/(double)SpeechChunk.Rate;
                foreach(var row in rows.Where(r=>r.Time<through).OrderBy(r=>r.Time))
                    await output.WriteLineAsync(row.Text+"\n");
                rows.RemoveAll(r=>r.Time<through);
                await output.FlushAsync(token);
                progress.Report($"Transcribing · {Math.Min(100,through*100/Math.Max(1,Elapsed.TotalSeconds)):0}%");
            }
        }
        finally { foreach(var track in tracks) track.Dispose(); }
        return labelsUnavailable;
    }

    internal static string OverlapText(IEnumerable<SpeechSegment> segments,double start,double end)
    {
        var pieces=new List<string>();
        foreach(var segment in segments)
        {
            if(segment.End<=start || segment.Start>=end) continue;
            if(segment.Words.Count>0 && string.Concat(segment.Words.Select(w=>w.Text)).Trim()==segment.Text)
                pieces.Add(string.Concat(segment.Words.Where(w=>w.End>start && w.Start<end).Select(w=>w.Text)).Trim());
            else pieces.Add(segment.Text);
        }
        return string.Join(" ",pieces);
    }

    internal static int SharedWords(string previous,string current)
    {
        static string[] Words(string text)=>text.Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Select(w=>w.Trim('.',',','!','?',':',';','"').ToLowerInvariant()).ToArray();
        var left=Words(previous);
        var right=Words(current);
        for(int n=Math.Min(10,Math.Min(left.Length,right.Length));n>0;n--)
            if(left.AsSpan(left.Length-n).SequenceEqual(right.AsSpan(0,n))) return n;
        return 0;
    }

    internal static IEnumerable<(double Start,string Label,string Text)> Attribute(
        SpeechSegment segment,List<SpeakerAnalysis.Turn>? turns,double offset)
    {
        double start=offset+segment.Start,end=offset+segment.End;
        var text=segment.Text.Trim();
        if(text.Length==0) yield break;
        if(turns==null) { yield return (start,"",text); yield break; }
        var label=SpeakerAnalysis.Match(turns,start,end);
        var words=segment.Words.Select(w=>new SpeechWord(offset+w.Start,offset+w.End,w.Text)).ToList();
        if (words.Count<2 || string.Concat(words.Select(w=>w.Text)).Trim()!=text ||
            words.Any(w=>w.Start<start-.05 || w.End>end+.05 || w.End<w.Start) ||
            words.Zip(words.Skip(1)).Any(p=>p.Second.Start<p.First.Start))
        {
            yield return (start," · "+label,text);
            yield break;
        }
        var parts=new List<(double Start,string Label,string Text)>();
        foreach(var word in words)
        {
            var voice=SpeakerAnalysis.MatchWord(turns,word.Start,word.End);
            if (voice=="unknown" && word.End>=word.Start)
                voice=SpeakerAnalysis.InPause(turns,(word.Start+word.End)/2,start,end);
            if (parts.Count>0 && parts[^1].Label==voice)
                parts[^1]=(parts[^1].Start,voice,parts[^1].Text+word.Text);
            else parts.Add((word.Start,voice,word.Text));
        }
        if (parts.All(p=>p.Label==label) && label.StartsWith("Speaker "))
        {
            yield return (start," · "+label,text);
            yield break;
        }
        foreach(var p in parts)
            if (!string.IsNullOrWhiteSpace(p.Text)) yield return (p.Start," · "+p.Label,p.Text.Trim());
    }

    public void Dispose()
    {
        // Always close both temporary files, even if one device fails to release.
        // Never throw from Dispose so cleanup cannot abort saving or mask exceptions.
        try { imported?.Dispose(); } catch (Exception) { }
        Exception? firstError = null;
        foreach (var track in tracks)
        {
            try { track.Dispose(); }
            catch (Exception ex) { firstError ??= ex; }
        }
        tracks.Clear();
        if (firstError != null) CloseError = new IOException("Error closing meeting audio.", firstError);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint controlCode,
        IntPtr inBuffer, uint inSize, IntPtr outBuffer, uint outSize, out uint returned, IntPtr overlapped);

    // Each endpoint writes to its own temporary file as 16 kHz mono int16 (~115 MB/hr, 12x smaller
    // than 48 kHz stereo float32) plus a small .meta.json sidecar for crash recovery.
    private sealed class Track : IDisposable
    {
        private const uint FsctlSetSparse = 0x000900C4;
        private readonly object gate = new();
        private readonly IWaveIn? input;
        private readonly string label;
        public string Label => label;
        private readonly Stopwatch clock;
        private readonly string filePath;
        private readonly string metaPath;
        private readonly FileStream file;
        private readonly WaveFormat storedFormat;
        private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private byte[] pcmOut = [];
        private double resampleAcc;
        private double resampleWeight;
        private double resamplePos;
        internal WaveFormat Format => storedFormat;
        internal volatile CaptionAudio? Live;
        internal volatile bool MeterEnabled;
        internal volatile bool KeepAudio;
        private volatile float level;
        private long sampleTime;
        private long lastSignal;
        private long lastPacketMs;
        internal bool Silent=>MicSignal.Silent(clock.ElapsedMilliseconds,Interlocked.Read(ref lastSignal),true);
        internal float Level=>Environment.TickCount64-Interlocked.Read(ref sampleTime)<230 ? level : 0;
        private volatile bool stopping;
        private bool accepting = true;
        private bool disposed;
        private volatile string? error;
        public string? Error => error;

        public Track(string folder, string label, IWaveIn input, Stopwatch clock,
            string sessionId, DateTime startedUtc, int template, int voiceMode)
        {
            this.input = input;
            this.label = label;
            this.clock = clock;
            storedFormat = StorageFormat;
            filePath = Path.Combine(folder, Guid.NewGuid() + ".pcm");
            metaPath = filePath + ".meta.json";
            try
            {
                Directory.CreateDirectory(folder);
                file = new FileStream(filePath,FileMode.CreateNew,
                    FileAccess.ReadWrite,FileShare.None,65536,FileOptions.None);
                // Best-effort sparse allocation prevents multi-GB zero-fills across silent loopback gaps.
                try { DeviceIoControl(file.SafeFileHandle, FsctlSetSparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero); }
                catch (Exception) { }
                WriteSidecar(metaPath, new TrackMeta(sessionId, label, storedFormat.SampleRate, storedFormat.Channels, storedFormat.BitsPerSample, startedUtc, template, voiceMode));
                input.DataAvailable += Write;
                input.RecordingStopped += End;
            }
            catch
            {
                file?.Dispose();
                try { if (File.Exists(filePath)) File.Delete(filePath); } catch (Exception) { }
                try { if (File.Exists(metaPath)) File.Delete(metaPath); } catch (Exception) { }
                input.Dispose();
                throw;
            }
        }

        private Track(RecoveryTrack rt, Stopwatch clock)
        {
            input = null;
            label = rt.Label;
            this.clock = clock;
            filePath = rt.PcmPath;
            metaPath = rt.MetaPath;
            storedFormat = rt.BitsPerSample == 16
                ? new WaveFormat(rt.SampleRate, 16, rt.Channels)
                : WaveFormat.CreateIeeeFloatWaveFormat(rt.SampleRate, rt.Channels);
            file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.None);
            accepting = false;
            stopping = true;
            stopped.TrySetResult();
        }

        internal static Track FromRecovery(RecoveryTrack rt, Stopwatch clock) => new(rt, clock);

        private static void WriteSidecar(string path, TrackMeta meta)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(meta);
                using (var s = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    s.Write(bytes);
                    s.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
        }

        public void Start() => input?.StartRecording();

        private int ConvertToPcm16Mono(ReadOnlySpan<byte> raw, WaveFormat fmt, out byte[] target)
        {
            if (fmt.Encoding == WaveFormatEncoding.Pcm && fmt.BitsPerSample == 16 && fmt.Channels == 1 && fmt.SampleRate == 16000)
            {
                target = [];
                return -1; // Signal caller to use raw buffer directly with zero copy.
            }
            bool isPcm16 = fmt.Encoding == WaveFormatEncoding.Pcm && fmt.BitsPerSample == 16;
            bool isFloat = fmt.BitsPerSample == 32 && (fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                fmt is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
            if ((!isPcm16 && !isFloat) || fmt.BlockAlign <= 0 || fmt.Channels <= 0 || fmt.SampleRate <= 0)
            {
                target = [];
                return 0;
            }
            int sampleBytes = isPcm16 ? 2 : 4;
            int frames = raw.Length / fmt.BlockAlign;
            double step = fmt.SampleRate / 16000.0;
            int maxOutSamples = (int)Math.Ceiling(frames / step) + 2;
            int neededBytes = maxOutSamples * 2;
            if (pcmOut.Length < neededBytes) pcmOut = new byte[Math.Max(neededBytes, 4096)];
            target = pcmOut;
            int outPos = 0;
            float invCh = 1f / fmt.Channels;

            for (int f = 0; f < frames; f++)
            {
                int frameBase = f * fmt.BlockAlign;
                float sum = 0;
                for (int c = 0; c < fmt.Channels; c++)
                {
                    var span = raw[(frameBase + c * sampleBytes)..];
                    float v = isPcm16 ? BinaryPrimitives.ReadInt16LittleEndian(span) / 32768f : BinaryPrimitives.ReadSingleLittleEndian(span);
                    if (float.IsFinite(v)) sum += v;
                }
                float mono = Math.Clamp(sum * invCh, -1f, 1f);
                double rem = 1.0;
                while (rem > 0)
                {
                    double take = Math.Min(rem, step - resamplePos);
                    resampleAcc += mono * take;
                    resampleWeight += take;
                    resamplePos += take;
                    rem -= take;
                    if (resamplePos >= step - 1e-9)
                    {
                        double avg = resampleWeight > 0 ? resampleAcc / resampleWeight : 0;
                        short pcm = (short)Math.Clamp(Math.Round(avg * 32767.0), short.MinValue, short.MaxValue);
                        BinaryPrimitives.WriteInt16LittleEndian(target.AsSpan(outPos, 2), pcm);
                        outPos += 2;
                        resampleAcc = 0;
                        resampleWeight = 0;
                        resamplePos = 0;
                    }
                }
            }
            return outPos;
        }

        private void Write(object? sender,WaveInEventArgs args)
        {
            if (error != null) return;
            lock (gate)
            {
                if (!accepting || disposed || error != null) return;
                try
                {
                    var srcFormat = input!.WaveFormat;
                    int converted = ConvertToPcm16Mono(args.Buffer.AsSpan(0, args.BytesRecorded), srcFormat, out var outBuf);
                    byte[] writeBuf = converted < 0 ? args.Buffer : outBuf;
                    int writeLen = converted < 0 ? args.BytesRecorded : converted;
                    if (writeLen > 0)
                    {
                        long nowMs = clock.ElapsedMilliseconds;
                        bool hadGap = lastPacketMs > 0 && nowMs - lastPacketMs > 250;
                        long offset = (long)(clock.Elapsed.TotalSeconds * storedFormat.SampleRate) * storedFormat.BlockAlign - writeLen;
                        if (hadGap && offset - file.Position > storedFormat.AverageBytesPerSecond / 4) file.Position = offset;
                        file.Write(writeBuf, 0, writeLen);
                        lastPacketMs = Math.Max(1, nowMs);
                        Live?.Push(writeBuf, writeLen);
                    }
                    if(MeterEnabled || label=="Mic")
                    {
                        level=Peak(args.Buffer.AsSpan(0,args.BytesRecorded),srcFormat);
                        if(label=="Mic" && level>=.045f) Interlocked.Exchange(ref lastSignal,Math.Max(1,clock.ElapsedMilliseconds));
                        Interlocked.Exchange(ref sampleTime,Environment.TickCount64);
                    }
                }
                catch (Exception ex) { error = ex.Message; }
            }
        }

        private void End(object? sender,StoppedEventArgs args)
        {
            if (!stopping || args.Exception != null) error ??= args.Exception?.Message ?? label + " disconnected.";
            stopped.TrySetResult();
        }

        public async Task Stop()
        {
            stopping = true;
            if (input is null) return;
            try
            {
                if (!stopped.Task.IsCompleted) input.StopRecording();
                await stopped.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
            catch (TimeoutException)
            {
                error ??= label + " stop timed out.";
            }
            catch (Exception ex)
            {
                error ??= ex.Message;
            }
            finally
            {
                lock (gate)
                {
                    accepting = false;
                    if (!disposed) try { file.Flush(); } catch (Exception) { }
                }
            }
        }

        public ISampleProvider Read()
        {
            lock (gate)
            {
                file.Position = 0;
                return Mono(new RawSourceWaveStream(file, storedFormat).ToSampleProvider(), storedFormat);
            }
        }

        public void Dispose()
        {
            stopping = true;
            Exception? inputError = null;
            if (input != null)
            {
                input.DataAvailable -= Write;
                input.RecordingStopped -= End;
                try { input.Dispose(); }
                catch (Exception ex) { inputError = ex; }
            }
            lock (gate)
            {
                accepting = false;
                if (!disposed)
                {
                    disposed = true;
                    file.Dispose();
                }
            }
            if (!KeepAudio)
            {
                try { if (File.Exists(filePath)) File.Delete(filePath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                try { if (File.Exists(metaPath)) File.Delete(metaPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (inputError != null) throw inputError;
        }
    }
}
