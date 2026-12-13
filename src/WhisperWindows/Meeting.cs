using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Whisper.net;

namespace WhisperWindows;

internal sealed class Meeting : IDisposable
{
    private readonly Stopwatch clock = new();
    private readonly List<Track> tracks = [];
    private readonly WaveStream? imported;
    public TimeSpan Elapsed => imported?.TotalTime ?? clock.Elapsed;
    internal bool SilentMic => tracks.Count>0 && tracks[0].Label=="Mic" && tracks[0].Silent;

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
        for(int ch=0;ch<Math.Min((int)format.Channels,2);ch++)
        {
            var sample=buffer[(frame*format.BlockAlign+ch*size)..];
            float v=pcm?BitConverter.ToInt16(sample)/32768f:BitConverter.ToSingle(sample);
            if(float.IsFinite(v)) peak=Math.Max(peak,Math.Abs(v));
        }
        return Math.Min(1,MathF.Sqrt(peak*2));
    }

    public Meeting(string file)
    {
        if (!Path.IsPathFullyQualified(file) || new Uri(file).IsUnc || !File.Exists(file))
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
            track.Live=enabled ? new CaptionAudio(track.Format) : null;
    }

    internal float[] CaptionChunk()
    {
        var mix=new float[16000*6];
        int size=0;
        foreach(var track in tracks)
            if(track.Live is { } live) size=Math.Max(size,live.Mix(mix));
        return size==mix.Length ? mix : mix[..size];
    }

    internal static ISampleProvider Mono(ISampleProvider source,WaveFormat format)
    {
        if(format.Channels==2) source=source.ToMono();
        else if(format.Channels>2)
        {
            var mono=new MultiplexingSampleProvider([source],1);
            mono.ConnectInputToOutput(0,0);
            source=mono;
        }
        return format.SampleRate==16000 ? source : new WdlResamplingSampleProvider(source,16000);
    }
    public string? Error => tracks.Select(t => t.Error).FirstOrDefault(e => e != null);

    public Meeting(string folder,int? device,bool playback) : this(folder,
        device is int index ? new WaveInEvent { DeviceNumber = index, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 } : null,
        playback ? () => new WasapiLoopbackCapture() : null) { }

    internal Meeting(string folder,IWaveIn? mic,Func<IWaveIn>? playback)
    {
        try
        {
            if (mic == null && playback == null) throw new ArgumentException("Choose a meeting audio source.");
            if (mic != null) tracks.Add(new Track(folder, "Mic", mic, clock));
            if (playback != null) tracks.Add(new Track(folder,"PC",playback(),clock));
            clock.Start();
            foreach (var track in tracks) track.Start();
        }
        catch { Dispose(); throw; }
    }

    public async Task Stop()
    {
        await Task.WhenAll(tracks.Select(t => t.Stop()));
        clock.Stop();
    }

    public async Task<bool> Transcribe(WhisperFactory model, string? voicePath, string path,
        IProgress<string> progress, CancellationToken token,int limit=0,CancellationToken skip=default,bool detailed=false,TextRules? rules=null,int cleanup=0)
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
        var builder=model.CreateBuilder().WithLanguage("en");
        if (turns[0]!=null) builder.WithTokenTimestamps();
        using var processor=builder.Build();
        await using var output = new StreamWriter(path,append:true);
        var sources = Enumerable.Range(0,names.Length).Select(ReadSource).ToArray();
        var buffer = new float[16000 * 28];
        for (var block = 0; ; block++)
        {
            token.ThrowIfCancellationRequested();
            var rows = new List<(TimeSpan Time,string Text)>();
            var any = false;
            for (var i = 0; i < sources.Length; i++)
            {
                var count = sources[i].Read(buffer,0,buffer.Length);
                if (count == 0) continue;
                any = true;
                if (count < 1600 || !buffer.AsSpan(0,count).ContainsAnyExceptInRange(-.002f,.002f)) continue;
                // The processor finishes enumerating before the next read reuses the buffer.
                var samples = count == buffer.Length ? buffer : buffer[..count];
                await foreach (var segment in processor.ProcessAsync(samples,token))
                {
                    var text = segment.Text.Trim();
                    if (text.Length == 0) continue;
                    foreach(var part in Attribute(segment,turns[i],block*28d))
                    {
                        var time=TimeSpan.FromSeconds(part.Start);
                        var speech=TextRules.Cleanup(part.Text,cleanup);
                        if(cleanup!=0 && !TranscriptClipboard.HasWords(speech)) continue;
                        if(rules!=null) speech=rules.Correct(speech);
                        rows.Add((time,$@"[{time:hh\:mm\:ss}] {names[i]}{part.Label}: {speech}"));
                    }
                }
            }
            if (!any) break;
            foreach (var row in rows.OrderBy(r => r.Time)) await output.WriteLineAsync(row.Text + "\n");
            await output.FlushAsync(token);
            progress.Report($"Transcribing · {Math.Min(100, (block+1)*2800 / Math.Max(1,Elapsed.TotalSeconds)):0}%");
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
        imported?.Dispose();
        Exception? firstError = null;
        foreach (var track in tracks)
        {
            try { track.Dispose(); }
            catch (Exception ex) { firstError ??= ex; }
        }
        tracks.Clear();
        if (firstError != null) throw new IOException("Error closing meeting audio.",firstError);
    }

    // Each endpoint writes to its own temporary file. Loopback can omit silent
    // intervals entirely, so align resumed packets to a common monotonic clock.
    private sealed class Track : IDisposable
    {
        private readonly IWaveIn input;
        private readonly string label;
        public string Label => label;
        private readonly Stopwatch clock;
        private readonly FileStream file;
        private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal WaveFormat Format=>input.WaveFormat;
        internal volatile CaptionAudio? Live;
        internal volatile bool MeterEnabled;
        private volatile float level;
        private long sampleTime;
        private long lastSignal;
        internal bool Silent=>MicSignal.Silent(clock.ElapsedMilliseconds,Interlocked.Read(ref lastSignal),true);
        internal float Level=>Environment.TickCount64-Interlocked.Read(ref sampleTime)<230 ? level : 0;
        private volatile bool stopping;
        private volatile string? error;
        public string? Error => error;

        public Track(string folder,string label,IWaveIn input,Stopwatch clock)
        {
            this.input = input;
            this.label = label;
            this.clock = clock;
            try
            {
                Directory.CreateDirectory(folder);
                file = new FileStream(Path.Combine(folder,Guid.NewGuid()+".pcm"),FileMode.CreateNew,
                    FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
                input.DataAvailable += Write;
                input.RecordingStopped += End;
            }
            catch { file?.Dispose(); input.Dispose(); throw; }
        }
        public void Start() => input.StartRecording();

        private void Write(object? sender,WaveInEventArgs args)
        {
            if (error != null) return;
            try
            {
                var format = input.WaveFormat;
                long offset = (long)(clock.Elapsed.TotalSeconds * format.SampleRate) * format.BlockAlign - args.BytesRecorded;
                if (offset - file.Position > format.AverageBytesPerSecond / 4) file.Position = offset;
                file.Write(args.Buffer,0,args.BytesRecorded);
                Live?.Push(args.Buffer,args.BytesRecorded);
                if(MeterEnabled || label=="Mic")
                {
                    level=Peak(args.Buffer.AsSpan(0,args.BytesRecorded),format);
                    if(label=="Mic" && level>=.045f) Interlocked.Exchange(ref lastSignal,clock.ElapsedMilliseconds);
                    Interlocked.Exchange(ref sampleTime,Environment.TickCount64);
                }
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private void End(object? sender,StoppedEventArgs args)
        {
            if (!stopping || args.Exception != null) error ??= args.Exception?.Message ?? label + " disconnected.";
            stopped.TrySetResult();
        }

        public async Task Stop()
        {
            stopping = true;
            if (!stopped.Task.IsCompleted) input.StopRecording();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }

        public ISampleProvider Read()
        {
            file.Position = 0;
            var format = input.WaveFormat;
            return Mono(new RawSourceWaveStream(file,format).ToSampleProvider(),format);
        }

        public void Dispose()
        {
            stopping = true;
            input.DataAvailable -= Write;
            input.RecordingStopped -= End;
            try { input.Dispose(); }
            finally { file.Dispose(); }
        }
    }
}
