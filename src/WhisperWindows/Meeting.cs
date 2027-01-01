using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WhisperWindows;

internal sealed class Meeting : IDisposable
{
    internal static readonly WaveFormat StorageFormat = new(16000, 16, 1);
    internal const int MaximumSpeakers=24;
    internal static int ValidLimit(int value)=>value is >=1 and <=MaximumSpeakers ? value : 0;
    internal int SpeakerLimit { get; }

    internal sealed record TrackMeta(string SessionId, string Label, int SampleRate, int Channels, int BitsPerSample, DateTime StartedUtc, int Template, int VoiceMode, bool Memo=false,
        MeetingAnnotations.Item[]? Annotations=null,int Revision=0,int SpeakerLimit=0);

    internal sealed record RecoveryTrack(string Label, string PcmPath, string MetaPath, int SampleRate, int Channels, int BitsPerSample);

    internal sealed record RecoverySession(string SessionId, DateTime StartedUtc, int Template, int VoiceMode, RecoveryTrack[] Tracks, bool Memo=false,
        MeetingAnnotations.Item[]? Annotations=null,int SpeakerLimit=0)
    {
        internal TimeSpan EstimatedDuration => Tracks.Length == 0 ? TimeSpan.Zero : Tracks.Max(t =>
        {
            long bytes = File.Exists(t.PcmPath) ? new FileInfo(t.PcmPath).Length : 0;
            double bps = t.SampleRate * (double)t.Channels * (t.BitsPerSample / 8.0);
            return bps > 0 ? TimeSpan.FromSeconds(bytes / bps) : TimeSpan.Zero;
        });
    }

    private readonly Stopwatch clock = new();
    private readonly Func<TimeSpan>? captureTime;
    private readonly List<Track> tracks = [];
    private readonly object noteLock=new();
    private int revision;
    private Task checkpoint=Task.CompletedTask;
    private bool closed;
    internal string RecoveredNotes {get;}="";

    // An idle loopback endpoint might not deliver its first packet until
    // after the microphone has already captured minutes of speech.
    internal static long WritePosition(bool loopback,long lastMs,long nowMs,long elapsedBytes,long written,int packet)
    {
        long start=elapsedBytes-packet;
        bool gap=lastMs>0 ? nowMs-lastMs>250 : loopback;
        return gap && start-written>StorageFormat.AverageBytesPerSecond/4 ? start : written;
    }

    // Never block the audio callback on note I/O. Checkpoint only submitted
    // entries in the existing temporary files. Undo also writes a new revision.
    internal Task SaveAnnotations(MeetingAnnotations.Item[] items)
    {
        lock(noteLock)
        {
            if(closed || tracks.Count==0) return Task.CompletedTask;
            int version=++revision;
            checkpoint=checkpoint.ContinueWith(_=>{
                if(version!=Volatile.Read(ref revision)) return;
                foreach(var track in tracks) track.Checkpoint(items,version);
            },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
            return checkpoint;
        }
    }
    private readonly WaveStream? imported;
    private readonly TimeSpan? recoveredDuration;
    public TimeSpan Elapsed => imported?.TotalTime ?? recoveredDuration ?? captureTime?.Invoke() ?? clock.Elapsed;
    internal bool SilentMic => tracks.Count>0 && tracks[0].Label=="Mic" && tracks[0].Silent;
    // Nobody may be speaking on the call, so wait longer than for the mic.
    internal bool SilentPC => tracks.LastOrDefault() is {Label:"PC"} pc && pc.Silent;
    // Losing one device must not cost the user the other side of the call.
    // A disk error affects every source, so stop and keep what was written.
    internal bool MustStop => tracks.Count>0 && (tracks.All(t=>t.Error!=null) || tracks.Any(t=>t.StorageFailed));
    internal string? LostSource => MustStop ? null : tracks.FirstOrDefault(t=>t.Error!=null)?.Label;
    internal IOException? CloseError { get; private set; }

    internal void PreserveAudio()
    {
        foreach (var track in tracks) track.KeepAudio = true;
    }

    internal bool PreserveIfSignal(CancellationToken token)
    {
        if(!tracks.Any(t=>t.HasSignal(token))) return false;
        PreserveAudio();
        return true;
    }

    // A recognizer can return normally without emitting any words, including
    // when the VAD rejects the entire recording. Inspect the actual saved rows
    // before disposing the only copy of the audio. Personal notes don't count.
    private readonly HashSet<string> detectedSources=new(StringComparer.Ordinal);
    internal void MarkSpeechDetected(string source)=>detectedSources.Add(source);
    // "Um" is dropped on purpose. Only speech that produced no words at all
    // means that something was lost.
    internal static bool Unrecognized(IReadOnlyList<SpeechSegment> segments)=>
        !segments.Any(s=>TranscriptClipboard.HasWords(s.Text));
    internal bool PartialTranscript {get;private set;}
    internal string? CheckTranscript(string path,bool hasNotes,CancellationToken token)
    {
        PartialTranscript=false;
        var transcribed=new HashSet<string>(StringComparer.Ordinal);
        bool inTranscript=false;
        foreach(var line in File.ReadLines(path))
        {
            token.ThrowIfCancellationRequested();
            if(!inTranscript) { inTranscript=line=="## Transcript"; continue; }
            var match=Notes.MatchTrackLine(line);
            if(match.Success && TranscriptClipboard.HasWords(match.Groups["speech"].Value))
                transcribed.Add(match.Groups["source"].Value);
        }
        if(imported!=null)
            return transcribed.Contains("File") ? null : "No speech recognized. The original file is unchanged.";
        var missing=tracks.Where(t=>!transcribed.Contains(t.Label)).ToArray();
        if(missing.Length==0) return null;
        if(missing.Length<tracks.Count)
        {
            // A muted mic or idle PC is normal. A detector-positive track
            // that produced no words must not silently disappear.
            var lost=missing.FirstOrDefault(t=>detectedSources.Contains(t.Label));
            if(lost==null) return null;
            PreserveAudio();
            PartialTranscript=true;
            return $"Partial transcript. No words recognized on {lost.Label}. Audio kept in Temp for recovery on restart.";
        }
        string notes=hasNotes ? " Your annotations are in the note." : "";
        if(!PreserveIfSignal(token))
            return "No audio signal recorded. Check your input and playback devices."+notes;
        return "No speech recognized. Audio kept in Temp for recovery on restart."+notes;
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

    private static bool Pcm16(WaveFormat format)=>format.BitsPerSample==16 &&
        (format.Encoding==WaveFormatEncoding.Pcm ||
         format is WaveFormatExtensible ext && ext.SubFormat==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_PCM);
    private static bool Float32(WaveFormat format)=>format.BitsPerSample==32 &&
        (format.Encoding==WaveFormatEncoding.IeeeFloat ||
         format is WaveFormatExtensible ext && ext.SubFormat==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);

    internal static float Peak(ReadOnlySpan<byte> buffer,WaveFormat format)
    {
        bool pcm=Pcm16(format);
        if(!pcm && !Float32(format)) return 0;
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

    public Meeting(string file,int speakerLimit=0)
    {
        SpeakerLimit=ValidLimit(speakerLimit);
        LocalSummary.CheckPath(file, allowCloud: true);
        if (!File.Exists(file))
            throw new IOException("Choose an existing local audio file.");
        imported=AudioFile.Open(file);
        if(imported.Length==0) { imported.Dispose(); throw new InvalidDataException("This audio file is empty."); }
    }
    internal ISampleProvider ReadSource(int index)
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
        if(format.SampleRate==16000) return source;
        // Low-rate files stay on NAudio. Its filtering differs when it raises
        // the rate, and changing that made speaker labels less accurate.
        return format.SampleRate>16000 ? new SpeechResampler(source) : new WdlResamplingSampleProvider(source,16000);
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

    public Meeting(string folder,int? device,bool playback,int template=0,int voiceMode=0,bool memo=false,int speakerLimit=0) : this(folder,
        device is int index ? new WaveInEvent { DeviceNumber = index, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 } : null,
        playback ? () => new PlaybackCapture() : null, template, voiceMode,memo,speakerLimit:speakerLimit) { }

    internal Meeting(string folder,IWaveIn? mic,Func<IWaveIn>? playback,int template=0,int voiceMode=0,bool memo=false,
        Func<TimeSpan>? captureTime=null,int speakerLimit=0)
    {
        this.captureTime=captureTime;
        SpeakerLimit=memo || voiceMode==3 ? 0 : ValidLimit(speakerLimit);
        try
        {
            if (mic == null && playback == null) throw new ArgumentException("Choose a meeting audio source.");
            string sessionId = Guid.NewGuid().ToString("N");
            DateTime startedUtc = DateTime.UtcNow;
            Func<TimeSpan> now=captureTime??(()=>clock.Elapsed);
            if (mic != null) tracks.Add(new Track(folder, "Mic", mic, now, sessionId, startedUtc, template, voiceMode,memo,SpeakerLimit));
            if (playback != null) tracks.Add(new Track(folder, "PC", playback(), now, sessionId, startedUtc, template, voiceMode,memo,SpeakerLimit));
            clock.Start();
            foreach (var track in tracks) track.Start();
        }
        catch { Dispose(); throw; }
    }

    internal Meeting(RecoverySession session)
    {
        SpeakerLimit=session.Memo || session.VoiceMode==3 ? 0 : ValidLimit(session.SpeakerLimit);
        try
        {
            RecoveredNotes=MeetingAnnotations.Recover(session.Annotations);
            recoveredDuration = session.EstimatedDuration;
            foreach (var rt in session.Tracks)
                tracks.Add(Track.FromRecovery(rt, ()=>clock.Elapsed));
        }
        // An unreadable second source must never delete a successfully opened
        // first source. No transcript has been written at this point.
        catch { PreserveAudio(); Dispose(); throw; }
    }

    internal static RecoverySession[] FindRecoverableSessions(string tempFolder,IReadOnlySet<string>? offered=null)
    {
        if (!Directory.Exists(tempFolder)) return [];
        var grouped = new Dictionary<string, (TrackMeta Latest, List<RecoveryTrack> Tracks)>(StringComparer.Ordinal);
        foreach (var metaPath in Directory.EnumerateFiles(tempFolder, "*.pcm.meta.json"))
        {
            try
            {
                LocalSummary.CheckPath(metaPath);
                var meta = JsonSerializer.Deserialize<TrackMeta>(File.ReadAllText(metaPath));
                if (meta is null || string.IsNullOrWhiteSpace(meta.SessionId) || offered?.Contains(meta.SessionId)==true || string.IsNullOrWhiteSpace(meta.Label) ||
                    meta.SampleRate is < 8000 or > 192000 || meta.Channels is < 1 or > 8 || meta.BitsPerSample is not (16 or 32))
                    continue;
                var pcmPath = metaPath[..^".meta.json".Length];
                LocalSummary.CheckPath(pcmPath);
                var info = new FileInfo(pcmPath);
                if (!info.Exists || info.Length == 0) continue;
                if (!grouped.TryGetValue(meta.SessionId, out var entry))
                    grouped[meta.SessionId] = entry = (meta, []);
                if(meta.Revision>entry.Latest.Revision) grouped[meta.SessionId]=(meta,entry.Tracks);
                entry.Tracks.Add(new RecoveryTrack(meta.Label, pcmPath, metaPath, meta.SampleRate, meta.Channels, meta.BitsPerSample));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return grouped
            .Where(kv => kv.Value.Tracks.Count > 0)
            .OrderBy(kv => kv.Value.Latest.StartedUtc)
            .Select(kv => new RecoverySession(kv.Key, kv.Value.Latest.StartedUtc, kv.Value.Latest.Template, kv.Value.Latest.VoiceMode,
                kv.Value.Tracks.OrderBy(t => t.Label == "Mic" ? 0 : 1).ToArray(),kv.Value.Latest.Memo,kv.Value.Latest.Annotations,
                ValidLimit(kv.Value.Latest.SpeakerLimit)))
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
        Task done;
        lock(noteLock) { closed=true; done=checkpoint; }
        await done.ConfigureAwait(false);
    }

    internal sealed record Speakers(string[] Names,List<SpeakerAnalysis.Turn>?[] Turns,bool Unavailable);

    internal Speakers AnalyzeSpeakers(string? voicePath,IProgress<string> progress,CancellationToken token,
        CancellationToken skip,bool detailed)
    {
        int limit=SpeakerLimit;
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
                var constrained=limit>0 && names.Length>1 ? new List<SpeakerAnalysis.Sample>[names.Length] : null;
                for (int i=0;i<names.Length;i++)
                {
                    var label=names[i];
                    progress.Report($"Finding speakers · {label}…");
                    var samples=analysis.Collect(ReadSource(i),seconds=>
                        progress.Report($"Finding speakers · {label} · {Math.Min(100,seconds*100/Math.Max(1,Elapsed.TotalSeconds)):0}%"),analysisToken.Token,detailed);
                    if(constrained!=null) constrained[i]=samples;
                    turns[i]=SpeakerAnalysis.Cluster(samples,limit,analysisToken.Token);
                }
                if(constrained!=null) SpeakerAnalysis.LimitSources(constrained,turns,limit,analysisToken.Token);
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

    internal Task<bool> RunQwen(string weights,string language,LocalSummary.ServerOptions options,
        string vadPath,Speakers speakers,string path,IProgress<string> progress,CancellationToken token,
        TextRules? rules,int cleanup,Action<string>? detected=null)=>
        RunServer(MeetingBundle.Qwen,weights,(client,alias,cpu)=>new Qwen3AsrRecognizer(client,alias,language,cpu,detected),
            options,vadPath,speakers,path,progress,token,rules,cleanup);

    internal Task<bool> RunCohere(string weights,string language,LocalSummary.ServerOptions options,
        string vadPath,Speakers speakers,string path,IProgress<string> progress,CancellationToken token,
        TextRules? rules,int cleanup)=>
        RunServer(MeetingBundle.CohereLarge,weights,(client,alias,cpu)=>new CohereLargeSpeech(client,alias,language,cpu),
            options,vadPath,speakers,path,progress,token,rules,cleanup);

    // Server bundles list the text model first and its audio encoder second.
    private async Task<bool> RunServer(MeetingBundle bundle,string weights,
        Func<System.Net.Http.HttpClient,string,bool,ISpeechRecognizer> recognizer,LocalSummary.ServerOptions options,
        string vadPath,Speakers speakers,string path,IProgress<string> progress,CancellationToken token,
        TextRules? rules,int cleanup)
    {
        await bundle.Verify(weights,token);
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
            await LocalSummary.Host(
                Path.Combine(weights,bundle.Files[0].Name),Path.Combine(weights,bundle.Files[1].Name),false,
                async (client,alias,cpu)=>{
                    await File.WriteAllBytesAsync(temp,header,token);
                    await RunRecognition(()=>recognizer(client,alias,cpu),
                        vadPath,speakers,temp,progress,token,rules,cleanup);
                },token,options);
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
                double latestEnd=chunk.Offset;
                for(int i=cursor;i+1<turns.Count;i++)
                {
                    var a=turns[i];
                    var b=turns[i+1];
                    if(b.Start>=chunk.Offset+chunk.Audio.Length/(double)SpeechChunk.Rate) break;
                    // A short interruption may be nested inside an ongoing
                    // turn. Never cut through that voice to separate others.
                    latestEnd=Math.Max(latestEnd,a.End);
                    if(a.End<latestEnd) continue;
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
        detectedSources.Clear(); // Qwen may retry on CPU after a partial GPU pass.
        token.ThrowIfCancellationRequested();
        progress.Report("Transcribing…");
        using var vad=new SpeechChunks(vadPath);
        await using var output=new StreamWriter(path,append:true);
        var timelines=turns.Select(t=>t==null ? null : new SpeakerAnalysis.Timeline(t)).ToArray();
        var tracks=Enumerable.Range(0,names.Length).Select(i=>{
            var chunks=vad.Read(ReadSource(i),token,recognizer.PreserveShortContext);
            return (recognizer.CoarseTiming ? SpeakerSlices(chunks,turns[i]) : chunks).GetEnumerator();
        }).ToArray();
        var rows=new List<(double Time,string Text)>();
        var next=new long[names.Length];
        var tails=new string[names.Length];
        int english=0;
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
                        var segments=await recognizer.DecodeChunk(chunk,token);
                        if(Unrecognized(segments)) MarkSpeechDetected(names[i]);
                        var parts=segments.SelectMany(s=>AttributeTimed(s,timelines[i],chunk.Offset)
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
                            english=Math.Clamp(english+EnglishText.Score(text),-50,50);
                            var speech=TextRules.Cleanup(text,cleanup,null,english);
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
        SpeechSegment segment,List<SpeakerAnalysis.Turn>? turns,double offset)=>
        AttributeTimed(segment,turns==null ? null : new SpeakerAnalysis.Timeline(turns),offset);

    static IEnumerable<(double Start,string Label,string Text)> AttributeTimed(
        SpeechSegment segment,SpeakerAnalysis.Timeline? timeline,double offset)
    {
        double start=offset+segment.Start,end=offset+segment.End;
        var text=segment.Text.Trim();
        if(text.Length==0) yield break;
        if(timeline==null) { yield return (start,"",text); yield break; }
        var label=timeline.Match(start,end);
        var words=segment.Words;
        if (words.Count==0 || string.Concat(words.Select(w=>w.Text)).Trim()!=text ||
            words.Any(w=>!double.IsFinite(w.Start) || !double.IsFinite(w.End) ||
                w.Start<segment.Start-.05 || w.End>segment.End+.05 || w.End<w.Start) ||
            words.Zip(words.Skip(1)).Any(p=>p.Second.Start<p.First.Start))
        {
            yield return (start," · "+label,text);
            yield break;
        }
        // Include one-word answers. Leading and trailing silence can make
        // the segment as a whole ambiguous even when "Yes" is clearly timed.
        var phrase=new StringBuilder(text.Length);
        string? current=null;
        double since=start;
        foreach(var word in words)
        {
            var voice=timeline.MatchWord(offset+word.Start,offset+word.End,start,end);
            if(voice!=current)
            {
                if(current!=null)
                {
                    var previous=phrase.ToString().Trim();
                    if(previous.Length>0) yield return (since," · "+current,previous);
                    phrase.Clear();
                }
                since=offset+word.Start;
                current=voice;
            }
            phrase.Append(word.Text);
        }
        var tail=phrase.ToString().Trim();
        if(tail.Length>0)
            yield return (tail==text && current==label && label.StartsWith("Speaker ",StringComparison.Ordinal) ?
                start : since," · "+current,tail);
    }

    public void Dispose()
    {
        // Always close both temporary files, even if one device fails to release.
        // Never throw from Dispose so cleanup cannot abort saving or mask exceptions.
        try { imported?.Dispose(); } catch (Exception) { }
        Exception? firstError = null;
        Task done;
        lock(noteLock) { closed=true; done=checkpoint; }
        try { done.GetAwaiter().GetResult(); }
        catch(Exception ex) { firstError=ex; }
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
        private readonly Func<TimeSpan> elapsed;
        private readonly string filePath;
        private readonly string metaPath;
        private readonly TrackMeta? metadata;
        internal void Checkpoint(MeetingAnnotations.Item[] items,int version)
        {
            if(metadata==null) return;
            // Make short, still-buffered recordings discoverable on restart.
            // Only flush managed audio buffers under the lock. Sidecar I/O and
            // durable flushes stay outside the real-time capture critical section.
            lock(gate)
            {
                if(disposed) return;
                try { file.Flush(flushToDisk:false); }
                catch(IOException ex) { StorageFailed=true; error ??= ex.Message; }
            }
            WriteSidecar(metaPath,metadata with {Annotations=items,Revision=version});
        }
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
        internal bool Silent
        {
            get
            {
                long now=(long)elapsed().TotalMilliseconds,last=Interlocked.Read(ref lastSignal);
                return label=="Mic" ? MicSignal.Silent(now,last,true) : MicSignal.SilentPlayback(now,last);
            }
        }
        internal float Level=>Environment.TickCount64-Interlocked.Read(ref sampleTime)<230 ? level : 0;
        private volatile bool stopping;
        private bool accepting = true;
        private bool disposed;
        private volatile string? error;
        public string? Error => error;
        internal volatile bool StorageFailed;
        private WaveFormat? lastFormat;

        public Track(string folder, string label, IWaveIn input, Func<TimeSpan> elapsed,
            string sessionId, DateTime startedUtc, int template, int voiceMode,bool memo=false,int speakerLimit=0)
        {
            this.input = input;
            this.label = label;
            this.elapsed = elapsed;
            storedFormat = StorageFormat;
            filePath = Path.Combine(folder, Guid.NewGuid() + ".pcm");
            metaPath = filePath + ".meta.json";
            try
            {
                ValidateFormat(input.WaveFormat);
                Directory.CreateDirectory(folder);
                file = new FileStream(filePath,FileMode.CreateNew,
                    FileAccess.ReadWrite,FileShare.None,65536,FileOptions.None);
                // Best-effort sparse allocation prevents multi-GB zero-fills across silent loopback gaps.
                try { DeviceIoControl(file.SafeFileHandle, FsctlSetSparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero); }
                catch (Exception) { }
                metadata=new TrackMeta(sessionId, label, storedFormat.SampleRate, storedFormat.Channels, storedFormat.BitsPerSample, startedUtc, template, voiceMode,memo,SpeakerLimit:speakerLimit);
                WriteSidecar(metaPath,metadata);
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

        private Track(RecoveryTrack rt, Func<TimeSpan> elapsed)
        {
            input = null;
            label = rt.Label;
            this.elapsed = elapsed;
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

        internal static Track FromRecovery(RecoveryTrack rt, Func<TimeSpan> elapsed) => new(rt, elapsed);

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
                // An existing checkpoint survives an interrupted update. A
                // missing initial checkpoint makes all subsequent audio orphaned.
                if(meta.Revision==0)
                    throw new IOException("Could not create meeting recovery files. Check available space and folder permissions.",ex);
            }
        }

        public void Start() => input?.StartRecording();

        private void ValidateFormat(WaveFormat format)
        {
            if((!Pcm16(format) && !Float32(format)) || format.SampleRate<=0 || format.Channels<=0 ||
                format.BlockAlign!=format.Channels*(format.BitsPerSample/8))
                throw new NotSupportedException($"{label} audio format is unsupported. Choose a 16-bit PCM or 32-bit floating-point audio device.");
        }

        // Only scan on an otherwise empty transcript, after capture has
        // stopped. This also works for recordings recovered from disk.
        internal bool HasSignal(CancellationToken token)
        {
            lock(gate)
            {
                file.Position=0;
                byte[] buffer=new byte[65536];
                int read;
                while((read=file.Read(buffer))>0)
                {
                    token.ThrowIfCancellationRequested();
                    if(buffer.AsSpan(0,read).ContainsAnyExcept((byte)0)) return true;
                }
                return false;
            }
        }

        private int ConvertToPcm16Mono(ReadOnlySpan<byte> raw, WaveFormat fmt, out byte[] target)
        {
            ValidateFormat(fmt);
            if(raw.Length%fmt.BlockAlign!=0) throw new InvalidDataException($"{label} returned an incomplete audio frame.");
            bool isPcm16=Pcm16(fmt);
            if (isPcm16 && fmt.Channels == 1 && fmt.SampleRate == 16000)
            {
                target = [];
                return -1; // Signal caller to use raw buffer directly with zero copy.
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
                    // Following the user to another playback device can
                    // change the sample rate. Don't carry half a sample over.
                    if(!ReferenceEquals(srcFormat,lastFormat))
                    {
                        resampleAcc=resampleWeight=resamplePos=0;
                        lastFormat=srcFormat;
                    }
                    int converted = ConvertToPcm16Mono(args.Buffer.AsSpan(0, args.BytesRecorded), srcFormat, out var outBuf);
                    byte[] writeBuf = converted < 0 ? args.Buffer : outBuf;
                    int writeLen = converted < 0 ? args.BytesRecorded : converted;
                    if (writeLen > 0)
                    {
                        var now=elapsed();
                        long nowMs=now.Ticks/TimeSpan.TicksPerMillisecond;
                        long elapsedBytes=now.Ticks*storedFormat.SampleRate/TimeSpan.TicksPerSecond*storedFormat.BlockAlign;
                        long offset=WritePosition(label=="PC",lastPacketMs,nowMs,elapsedBytes,file.Position,writeLen);
                        if(offset!=file.Position) file.Position=offset;
                        file.Write(writeBuf, 0, writeLen);
                        lastPacketMs = Math.Max(1, nowMs);
                        Live?.Push(writeBuf, writeLen);
                    }
                    {
                        level=Peak(args.Buffer.AsSpan(0,args.BytesRecorded),srcFormat);
                        if(level>=(label=="Mic" ? .045f : .01f)) Interlocked.Exchange(ref lastSignal,Math.Max(1,(long)elapsed().TotalMilliseconds));
                        Interlocked.Exchange(ref sampleTime,Environment.TickCount64);
                    }
                }
                catch (Exception ex)
                {
                    StorageFailed=ex is IOException or UnauthorizedAccessException;
                    error = ex.Message;
                }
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
                    if (!disposed)
                    {
                        try { file.Flush(); }
                        catch(Exception ex) { error ??= label + " could not finish writing audio. " + ex.Message; }
                    }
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
