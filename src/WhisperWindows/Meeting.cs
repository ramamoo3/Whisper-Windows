using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Whisper.net;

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

    public async Task<bool> Transcribe(WhisperFactory model, string? voicePath, string path,
        IProgress<string> progress, CancellationToken token,int limit=0,CancellationToken skip=default,bool detailed=false,TextRules? rules=null,int cleanup=0,string? prompt=null)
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
        progress.Report("Transcribing…");
        var builder=model.CreateBuilder().WithLanguage("en")
            .WithThreads(Math.Clamp(Environment.ProcessorCount/2,2,8));
        if (!string.IsNullOrEmpty(prompt)) builder.WithPrompt(prompt);
        if (turns.Any(t=>t!=null)) builder.WithTokenTimestamps();
        using var processor=builder.Build();
        await using var output = new StreamWriter(path,append:true);
        var sources = Enumerable.Range(0,names.Length).Select(ReadSource).ToArray();
        var samplePositions = new long[sources.Length];
        var buffers = Enumerable.Range(0,sources.Length).Select(_=>new float[16000 * 30]).ToArray();
        var buffered = new int[sources.Length];
        var eof = new bool[sources.Length];
        var lastKeys = Enumerable.Repeat("",sources.Length).ToArray();
        var lastCounts = new int[sources.Length];
        for (var block = 0; ; block++)
        {
            token.ThrowIfCancellationRequested();
            var rows = new List<(TimeSpan Time,string Text)>();
            var any = false;
            for (var i = 0; i < sources.Length; i++)
            {
                var buffer = buffers[i];
                if (!eof[i])
                {
                    while (buffered[i] < buffer.Length)
                    {
                        int n = sources[i].Read(buffer, buffered[i], buffer.Length - buffered[i]);
                        if (n == 0) { eof[i] = true; break; }
                        buffered[i] += n;
                    }
                }
                if (buffered[i] == 0) continue;
                any = true;
                int split = eof[i] ? buffered[i] : FindQuietSplit(buffer, buffered[i]);
                double blockStart = samplePositions[i] / 16000.0;
                samplePositions[i] += split;
                // Trim silence inside each chunk before running Whisper and shift segment
                // alignment by the trimmed lead so word timestamps stay exact.
                var (trimmed, trimOffset) = TrimSilence(buffer, split);
                if (trimmed.Length >= 1600)
                {
                    // The processor finishes enumerating before the tail is shifted in the buffer.
                    await foreach (var segment in processor.ProcessAsync(trimmed,token))
                    {
                        var text = TextRules.CollapseRepeatedSentences(segment.Text.Trim());
                        if (text.Length == 0) continue;
                        var repeatKey = TextRules.NormalizeRepeatKey(text);
                        if (repeatKey.Length > 0 && repeatKey == lastKeys[i]) lastCounts[i]++;
                        else { lastKeys[i] = repeatKey; lastCounts[i] = 1; }
                        if (lastCounts[i] > 1 && TextRules.IsRepeatedLoop(repeatKey, lastCounts[i])) continue;
                        foreach(var part in Attribute(segment,turns[i],blockStart+trimOffset/16000.0))
                        {
                            var time=TimeSpan.FromSeconds(Math.Max(0,part.Start));
                            var speech=TextRules.CollapseRepeatedSentences(TextRules.Cleanup(part.Text,cleanup));
                            if(cleanup!=0 && !TranscriptClipboard.HasWords(speech)) continue;
                            if(rules!=null) speech=rules.Correct(speech);
                            rows.Add((time,$"[{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}] {names[i]}{part.Label}: {speech}"));
                        }
                    }
                }
                int remaining = buffered[i] - split;
                if (remaining > 0) Array.Copy(buffer, split, buffer, 0, remaining);
                buffered[i] = remaining;
            }
            if (!any) break;
            foreach (var row in rows.OrderBy(r => r.Time)) await output.WriteAsync(row.Text + "\n\n");
            await output.FlushAsync(token);
            double processed = samplePositions.Length > 0 ? samplePositions.Max() / 16000.0 : (block + 1) * 30.0;
            progress.Report($"Transcribing · {Math.Min(100, processed * 100 / Math.Max(1, Elapsed.TotalSeconds)):0}%");
        }
        return labelsUnavailable;
    }

    internal static IEnumerable<(double Start,string Label,string Text)> Attribute(
        SegmentData segment,List<SpeakerAnalysis.Turn>? turns,double offset)
    {
        double start=offset+segment.Start.TotalSeconds,end=offset+segment.End.TotalSeconds;
        var text=segment.Text.Trim();
        if (turns==null) { yield return (start,"",text); yield break; }
        var label=SpeakerAnalysis.Match(turns,start,end);
        // Whisper timestamps are centiseconds. Only split at word boundaries
        // when the token text reconstructs the complete original utterance.
        var words=new List<(double Start,double End,string Text)>();
        foreach(var t in segment.Tokens)
        {
            if (string.IsNullOrEmpty(t.Text) || t.Text.StartsWith("<|") || t.Text.StartsWith("[_")) continue;
            if (words.Count==0 || char.IsWhiteSpace(t.Text[0]))
                words.Add((offset+t.Start*.01,offset+t.End*.01,t.Text));
            else words[^1]=(words[^1].Start,offset+t.End*.01,words[^1].Text+t.Text);
        }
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
            var voice=SpeakerAnalysis.Match(turns,word.Start,word.End);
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
